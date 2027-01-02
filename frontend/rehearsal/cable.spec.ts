import { expect, test, type Page } from "@playwright/test";
import { readFileSync } from "node:fs";
import { Cable, close, finish, install, LONG, open, PACKAGE, pause, PREVIOUS, running, uninstall, vm } from "./machine.ts";

// Cada prueba sigue donde la dejó la anterior: es una sesión entera, de instalar a desinstalar.
test.describe.configure({ mode: "serial" });

const PROFILE = "--profile ~/ensayo/perfil.sqlite";
const DATA = "~/.local/share/obd-carscan";
/** Las únicas peticiones que puede recibir cada BMW, además de preguntarle al motor cuál de los dos es. */
const READS = {
  e90: /^(ef 1a80|12 22f150|[0-9a-f]{2} (1a80|1802ffff|17[0-9a-f]{4}|222000|221001|221010)|12 2c10([0-9a-f]{4})*)$/,
  f31: /^(df 22f150|12 1a80|[0-9a-f]{2} (22f150|19020c|190[46][0-9a-f]{6}ff|222000)|10 22f190|12 22(f101|[45][0-9a-f]{3}))$/,
};

/** Lo que puede oír el adaptador del Škoda: sus propias órdenes, que no salen de él, y las lecturas. */
const ADAPTER = {
  orders: /^(AT(Z|L0|S1|H1|CAF1|CFC1|SP6|AT1|STFF|RV|FCSD300000|FCSM1|(SH|FCSH|CRA)[0-9A-F]{3})|ST(I|DI|SN))$/,
  reads: /^(01([0-9A-F]{2}){1,6}|02[0-9A-F]{2}00|03|07|0A|090[24]|22F1(87|89|97)|19022D|1906[0-9A-F]{6}FF)$/,
  /** Las líneas con las que se cierra lo que ha oído mal: no son ni una cosa ni la otra, y las rechaza. */
  refused: /^(?!AT|ST).*X$/,
};

let page: Page;
let cable: Cable | null = null;
const everything: string[] = [];

const banner = () => page.getByRole("banner");
const state = (text: RegExp | string) => expect(banner()).toContainText(text, { timeout: 30_000 });
const go = (section: string) => page.getByRole("navigation", { name: "Secciones" }).getByRole("link", { name: section, exact: true }).click();
/** Las filas de la tabla de escaneos, con la cabecera. */
const savedScans = () => page.getByRole("table").filter({ hasText: "Descargar" }).getByRole("row");
const step = (n: number) => page.getByRole("listitem").filter({ hasText: new RegExp(`(Hecho|Pendiente): ${n}\\.`) });

async function unplug() {
  if (!cable) return;
  await cable.unplug();
  everything.push(...cable.requests());
  cable = null;
}

async function enter(url: string) {
  // Otra vez la misma pestaña: el estado de antes no cuenta.
  await page.goto("about:blank");
  await page.goto(url);
  await expect(banner()).toBeVisible();
}

async function scan(from = page.getByRole("button", { name: "Escanear" }).first()) {
  await from.click();
  const working = page.getByRole("progressbar").first();
  // Sin el perfil no se sabe leer la velocidad: lo pregunta.
  const parked = page.getByRole("button", { name: "Está parado: escanear" });
  await expect(working.or(parked)).toBeVisible();
  if (await parked.isVisible()) {
    await parked.click();
    await expect(working).toBeVisible();
  }
  await expect(page.getByRole("progressbar")).toHaveCount(0, { timeout: 90_000 });
}

/** Intenta borrar en las 256 direcciones por la API, con el control, y devuelve lo que contesta. */
const tryToWrite = () => page.evaluate(async () => {
  const key = sessionStorage.getItem("obdcs.key")!;
  const socket = new WebSocket(`ws://${location.host}/ws`, ["obdcs.v1", `obdcs.key.${key}`]);
  let id = "";
  await new Promise<void>((controls) => {
    socket.onmessage = (event) => {
      const message = JSON.parse(event.data as string) as { type: string; data: { clientId?: string; controller?: boolean } };
      if (message.type === "ping") socket.send(JSON.stringify({ v: 1, type: "heartbeat" }));
      if (message.type === "hello") {
        id = message.data.clientId!;
        socket.send(JSON.stringify({ v: 1, type: "control.take" }));
      }
      if (message.type === "control" && message.data.controller) controls();
    };
  });
  const post = async (path: string, body: object) => (await fetch(path, {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Session-Key": key, "X-Client-Id": id },
    body: JSON.stringify(body),
  })).status;
  const statuses: number[] = [];
  for (let address = 0; address < 256; address++) {
    statuses.push(await post("/api/operations/prepare", { operation: "clear-faults", module: address.toString(16) }));
  }
  statuses.push(await post("/api/operations/execute", { key: "x", confirmations: [], typedName: "x" }));
  socket.close();
  return statuses;
});

async function connectionReport(): Promise<string> {
  await go("Conexión");
  const [report] = await Promise.all([
    page.waitForEvent("download"),
    page.getByRole("button", { name: "Descargar el informe de conexión" }).click(),
  ]);
  return readFileSync(await report.path(), "utf8");
}

const carButton = (name: string) => page.getByRole("group", { name: "Coche" }).getByRole("button", { name });

/** Cuántas comprobaciones del cable hay guardadas. */
const checks = () => page.evaluate(async () => {
  const answer = await fetch("/api/cable-checks", { headers: { "X-Session-Key": sessionStorage.getItem("obdcs.key")! } });
  return ((await answer.json()) as { id: number }[])[0]?.id ?? 0;
});

/**
 * Comprueba el cable, o el adaptador, y devuelve lo que dice la aplicación. Con el coche callado acaba enseguida, sin llegar a verse el
 * progreso.
 */
async function checkCable(at = 4, thing = "cable"): Promise<string> {
  await go("Conexión");
  const before = await checks();
  await step(at).getByRole("button", { name: `Comprobar el ${thing}` }).click();
  await expect.poll(checks, { timeout: 120_000 }).toBeGreaterThan(before);
  await expect(step(at).getByRole("progressbar")).toHaveCount(0);
  await pause(500);
  return step(at).innerText();
}

test.beforeAll(async ({ browser }) => {
  page = await browser.newPage();
  await close();
});

test.afterAll(async () => {
  await unplug();
  await close();
  finish();
});

test("actualizar desde la versión anterior conserva los datos y guarda una copia de cómo estaban", async () => {
  test.skip(!PREVIOUS, "Sin ENSAYO_ANTERIOR no hay versión anterior que actualizar.");
  vm(`rm -rf ${DATA}`);
  expect(install(PREVIOUS!)).toContain("Instalado.");
  await enter(await open());
  cable = await Cable.plug();
  // La 2.0.0 solo mira los puertos al entrar en la página: hay que darle tiempo al sistema a ponerle los permisos.
  await pause(8000);
  await go("Conexión");
  await page.getByRole("button", { name: "Usar este cable" }).click();
  await state(/Conectado · DDE|Conectado/);
  await go("Averías");
  await scan();
  await expect(savedScans()).toHaveCount(2);
  await unplug();
  await close();

  expect(install(PACKAGE)).toContain("Instalado.");
  await enter(await open());
  await go("Averías");
  await expect(savedScans()).toHaveCount(2);
  expect(vm(`ls ${DATA}`)).toMatch(/antes-de-actualizar-v\d+-.*\.sqlite/);
  await go("Ajustes");
  await expect(page.getByRole("region", { name: "Copia de seguridad" })).toContainText("Solo en este ordenador: 1 escaneo.");
  await close();
});

test("instalar desde cero deja el cable, los permisos y el menú preparados", async () => {
  uninstallIfNeeded();
  vm(`rm -rf ${DATA}`);
  const output = install(PACKAGE);
  expect(output).toContain("Instalado.");
  expect(vm("cat /etc/udev/rules.d/99-kdcan.rules")).toContain('ATTR{latency_timer}="1"');
  expect(vm("id -nG")).toContain("dialout");
  expect(vm("cat ~/.local/share/applications/obd-carscan.desktop")).toMatch(/Exec=".*obd-carscan" --menu/);
  expect(vm("~/.local/bin/obd-carscan --help")).toContain("--simulate");
});

function uninstallIfNeeded() {
  if (vm("test -e ~/.local/lib/obd-carscan && echo sí || true")) uninstall();
}

test("el cable aparece al enchufarlo y se dice qué es", async () => {
  vm("mkdir -p ~/ensayo && cat > ~/ensayo/perfil.sqlite", readFileSync(process.env.ENSAYO_PERFIL!));
  await enter(await open(PROFILE));
  await go("Conexión");
  await expect(step(2)).toContainText("No se ve ningún cable USB serie.");

  cable = await Cable.plug();

  await expect(step(2)).toContainText("0403:6001", { timeout: 15_000 });
  await expect(step(2)).toContainText("latencia 1 ms");
  await expect(step(2)).not.toContainText("dialout");
  // El chip que emula QEMU no es el de los cables: se tiene que notar.
  await expect(step(2)).toContainText("FT232B");
});

test("sin corriente del coche y con el contacto quitado se dice lo que pasa, también al comprobar el cable", async () => {
  await cable!.order("suelto");
  await page.getByRole("main").getByRole("button", { name: "Conectar", exact: true }).click();
  await state("Cable en el USB, sin respuesta del coche");
  expect(await checkCable()).toContain("No vuelve nada del cable");

  await cable!.order("callado");
  await page.getByRole("button", { name: "Reintentar ahora" }).click();
  await state("El coche no contesta");
  expect(await checkCable()).toContain("la electrónica del motor no contesta");
});

test("con el contacto puesto, «Reintentar ahora» conecta y el cable pasa la comprobación", async () => {
  await cable!.order("contacto");
  await page.getByRole("button", { name: "Reintentar ahora" }).click();
  await state(/Conectado · DDE/);
  await state(/\d,\d V/);

  expect(await checkCable()).toContain("600 de 600 peticiones contestadas y enteras");
  await expect(step(4)).toContainText(/^Hecho/);
});

test("tres escaneos leen lo mismo aunque se pierda algún telegrama, y los valores en vivo se renuevan", async () => {
  for (let i = 0; i < 3; i++) {
    await cable!.order("perder");
    await scan(step(5).getByRole("button", { name: "Escanear" }));
  }
  await expect(step(5)).toContainText("Los últimos 3 escaneos han leído lo mismo.");

  await go("En vivo");
  await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
  await pause(5000);
  await expect(page.getByText(/sin actualizar/)).toHaveCount(0);
});

test("desenchufarlo a mitad de un escaneo guarda lo leído, y al volver se conecta solo", async () => {
  await go("Averías");
  await page.getByRole("button", { name: "Escanear" }).first().click();
  await expect(page.getByRole("progressbar")).toBeVisible();
  await pause(600);
  await unplug();
  await state("Sin cable");
  await expect(page.getByText(/Cable desconectado\./).first()).toBeVisible();
  await expect(page.getByText(/Error interno/)).toHaveCount(0);

  cable = await Cable.plug();
  await state(/Conectado · DDE/);
});

test("desenchufarlo en cualquier momento, comprobando o leyendo en vivo, no deja nada colgado", async () => {
  // Es cuando más se escribe y se lee: el corte cae cada vez en un punto distinto de una petición.
  for (const moment of [150, 420, 830, 1370, 2010, 2790]) {
    await go("Conexión");
    const before = await checks();
    await step(4).getByRole("button", { name: "Comprobar el cable" }).click();
    await expect(step(4).getByRole("progressbar")).toBeVisible();
    await pause(moment);
    await unplug();
    await expect.poll(checks, { timeout: 20_000, message: `Desenchufado a los ${moment} ms` }).toBeGreaterThan(before);
    await expect(step(4)).toContainText("La comprobación no ha terminado. Cable desconectado.");
    await state("Sin cable");
    cable = await Cable.plug();
    await state(/Conectado · DDE/);
  }

  await go("En vivo");
  for (const moment of [500, 1700]) {
    await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
    await pause(moment);
    await unplug();
    await state("Sin cable");
    cable = await Cable.plug();
    await state(/Conectado · DDE/);
  }

  await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
});

test("si otro programa tiene el puerto se dice cuál, y al soltarlo se conecta solo", async () => {
  await go("Conexión");
  await page.getByRole("main").getByRole("button", { name: "Desconectar" }).click();
  await state("Sin conectar");
  vm(`setsid -f python3 -c 'import os,time; os.open("/dev/ttyUSB0", os.O_RDWR | os.O_NOCTTY | os.O_NONBLOCK); time.sleep(600)' < /dev/null > /dev/null 2>&1; sleep 1`);
  await expect(step(2)).toContainText("El cable lo está usando otro programa: «python3»", { timeout: 15_000 });

  await page.getByRole("main").getByRole("button", { name: "Conectar", exact: true }).click();
  await state("El cable no se puede abrir");
  vm("pkill -x python3");

  await state(/Conectado · DDE/);
});

test("con la latencia de fábrica avisa y lee más despacio", async () => {
  vm("echo 16 | sudo tee /sys/bus/usb-serial/devices/ttyUSB0/latency_timer");
  await go("Conexión");
  await expect(step(2)).toContainText("La latencia del chip es 16 ms", { timeout: 15_000 });
  vm("echo 1 | sudo tee /sys/bus/usb-serial/devices/ttyUSB0/latency_timer");
  await expect(step(2)).not.toContainText("La latencia del chip", { timeout: 15_000 });
});

test("tras cinco minutos sin respuesta deja de preguntar, y «Volver a buscar el coche» lo reanuda", async () => {
  test.skip(!LONG, "Dura más de cinco minutos: ENSAYO_LARGO=1.");
  test.setTimeout(480_000);
  await cable!.order("callado");
  await expect(banner()).toContainText("búsqueda en pausa", { timeout: 420_000 });
  const asked = cable!.requests().length;
  await pause(15_000);
  expect(cable!.requests()).toHaveLength(asked);

  await cable!.order("contacto");
  await go("Conexión");
  await page.getByRole("button", { name: "Volver a buscar el coche" }).click();
  await state(/Conectado · DDE/);
});

test("con el control y sin pasar por la interfaz, todo intento de escribir se rechaza y queda anotado", async () => {
  const answers = await tryToWrite();
  expect(answers).toHaveLength(257);
  expect(new Set(answers)).toEqual(new Set([403]));

  await go("Actividad");
  await expect(page.getByText(/escritura bloqueada: solo lectura/i).first()).toBeVisible();
});

test("el informe de conexión dice que solo se ha leído, y el registro del cable lo confirma", async () => {
  const html = await connectionReport();
  expect(html).toContain("y todas son lecturas conocidas.");
  expect(html).toContain("Ubuntu 24.04");
  // Los tres telegramas perdidos se repitieron, y no se ha escondido.
  const repeated = [...html.matchAll(/<td>(\d+)<\/td><td>[^<]*<\/td><\/tr>/g)];
  expect(html).toContain("<th>Repetidas</th>");
  expect(repeated.reduce((sum, [, count]) => sum + Number(count), 0)).toBeGreaterThanOrEqual(3);

  const sent = [...everything, ...cable!.requests()];
  // Solo la comprobación del cable son 600: con menos, este registro no demostraría nada.
  expect(sent.length).toBeGreaterThan(800);
  expect(sent.filter((request) => !READS.e90.test(request))).toEqual([]);
  console.log(`      ${sent.length} telegramas han llegado al cable: todos son lecturas conocidas.`);
});

test("abrirlo otra vez lleva al que ya está abierto", async () => {
  expect(vm("~/.local/bin/obd-carscan --no-browser")).toContain("OBD CarScan ya estaba abierto: http://127.0.0.1:");
  expect(vm(`stat -c %a ${DATA}/obd-carscan.sqlite.url`)).toBe("600");
});

test("una copia se restaura en una instalación nueva, y se puede cerrar y desinstalar", async () => {
  await go("Averías");
  // La cabecera y los tres escaneos enteros, más el que se cortó. Contar no espera: antes hay que ver la tabla.
  await expect(savedScans().nth(3)).toBeVisible();
  const before = await savedScans().count();
  await go("Ajustes");
  const [copy] = await Promise.all([page.waitForEvent("download"), page.getByRole("button", { name: "Descargar copia" }).click()]);
  const file = await copy.path();

  await page.getByRole("button", { name: "Cerrar OBD CarScan" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Cerrar", exact: true }).click();
  await expect(page.getByRole("heading", { name: "OBD CarScan se ha cerrado" })).toBeVisible();
  await expect.poll(running, { timeout: 15_000 }).toBe(false);
  expect(vm("fuser /dev/ttyUSB0 2>&1 || true")).toBe("");

  expect(uninstall()).toContain("Desinstalado.");
  expect(vm("ls ~/.local/bin/obd-carscan ~/.local/lib/obd-carscan ~/.local/share/applications/obd-carscan.desktop 2>/dev/null || true")).toBe("");
  // Los datos se quedan: se apartan para que la instalación sea nueva de verdad.
  vm(`mv ${DATA} ~/ensayo/datos-$(date +%s)`);
  install(PACKAGE);
  await enter(await open(PROFILE));
  await go("Averías");
  await expect(page.getByText("Todavía no hay escaneos guardados.")).toBeVisible();

  await go("Ajustes");
  await page.locator('input[type="file"]').setInputFiles(file);
  await page.getByRole("dialog").getByRole("button", { name: "Restaurar" }).click();
  await expect(page.getByText(/Restaurado: \d+ escaneos/)).toBeVisible({ timeout: 30_000 });
  await go("Averías");
  await expect(savedScans()).toHaveCount(before);
});

test("con el 318d F31 enchufado lo reconoce solo, lo lee y tampoco le escribe", async () => {
  // Se puede ensayar suelta: en ese caso no hay nada instalado ni abierto todavía.
  if (!running()) {
    install(PACKAGE);
    vm("mkdir -p ~/ensayo && cat > ~/ensayo/perfil.sqlite", readFileSync(process.env.ENSAYO_PERFIL!));
    await enter(await open(PROFILE));
  }
  await unplug();
  cable = await Cable.plug("f31");
  await go("Conexión");
  await page.getByRole("main").getByRole("button", { name: "Conectar", exact: true }).click();
  await state(/Conectado · DDE/);
  await expect(carButton("318d F31")).toHaveAttribute("aria-pressed", "true");

  expect(await checkCable()).toContain("600 de 600 peticiones contestadas y enteras");

  for (let i = 0; i < 3; i++) {
    await cable.order("perder");
    await scan(step(5).getByRole("button", { name: "Escanear" }));
  }
  await expect(step(5)).toContainText("Los últimos 3 escaneos han leído lo mismo.");
  await go("Averías");
  await expect(page.getByText("DDE · 242000")).toBeVisible();
  await expect(page.getByText("REM · 804911")).toBeVisible();

  await go("En vivo");
  await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
  await pause(5000);
  await expect(page.getByText(/sin actualizar/)).toHaveCount(0);

  expect(new Set(await tryToWrite())).toEqual(new Set([403]));
  expect(await connectionReport()).toContain("y todas son lecturas conocidas.");

  const sent = cable.requests();
  expect(sent.length).toBeGreaterThan(800);
  expect(sent.filter((request) => !READS.f31.test(request))).toEqual([]);
  console.log(`      ${sent.length} telegramas han llegado al F31: todos son lecturas conocidas.`);

  // Y al volver al otro coche, también se da cuenta.
  await cable.unplug();
  cable = await Cable.plug("e90");
  await state(/Conectado · DDE/);
  await expect(carButton("320d E90")).toHaveAttribute("aria-pressed", "true");
  expect(cable.requests().filter((request) => !READS.e90.test(request))).toEqual([]);
});

test("con el Škoda y su adaptador se conecta, se lee entero y tampoco se le escribe", async () => {
  // Se puede ensayar suelta. El Škoda no necesita el perfil, pero los BMW sí.
  if (!running()) {
    install(PACKAGE);
    vm("mkdir -p ~/ensayo && cat > ~/ensayo/perfil.sqlite", readFileSync(process.env.ENSAYO_PERFIL!));
    await enter(await open(PROFILE));
  }
  await unplug();
  await go("Conexión");
  const main = page.getByRole("main");
  if (await main.getByRole("button", { name: "Desconectar" }).isVisible()) await main.getByRole("button", { name: "Desconectar" }).click();
  await carButton("Rapid 1.2 TSI").click();
  await expect(carButton("Rapid 1.2 TSI")).toHaveAttribute("aria-pressed", "true");
  await expect(step(1)).toContainText("No se ve ningún adaptador USB serie.");

  // El chip que emula QEMU no dice ser un OBDLink, como un ELM327: hay que elegirlo a mano.
  cable = await Cable.plug("rapid");
  await cable.order("suelto");
  await expect(step(1)).toContainText("0403:6001", { timeout: 15_000 });
  await expect(step(1)).toContainText(/^Pendiente/);
  await main.getByRole("button", { name: "Conectar", exact: true }).click();
  await expect(page.getByText(/Ninguno de los puertos USB se identifica como un OBDLink/).first()).toBeVisible();
  await step(1).getByRole("button", { name: "Usar este adaptador" }).click();
  await state("Adaptador en el USB, sin respuesta del coche");
  expect(await checkCable(3, "adaptador")).toContain("Al adaptador no le llega corriente del coche");

  await cable.order("callado");
  await page.getByRole("button", { name: "Reintentar ahora" }).click();
  await state("El coche no contesta");

  await cable.order("contacto");
  await page.getByRole("button", { name: "Reintentar ahora" }).click();
  await state(/Conectado · motor/);
  await state(/\d,\d V/);
  await expect(main).toContainText("Adaptador: OBDLink EX");
  const check = await checkCable(3, "adaptador");
  expect(check).toMatch(/El adaptador comunica bien: (\d+) de \1 peticiones contestadas y enteras/);

  for (let i = 0; i < 3; i++) {
    await cable.order("perder");
    await scan(step(4).getByRole("button", { name: "Escanear" }));
  }
  await expect(step(4)).toContainText("Los últimos 3 escaneos han leído lo mismo.");
  await go("Averías");
  await expect(page.getByText("Motor · P0171")).toBeVisible();
  await expect(page.getByText("BCM · 10099221")).toBeVisible();

  await go("En vivo");
  await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
  await pause(5000);
  await expect(page.getByText(/sin actualizar/)).toHaveCount(0);

  expect(new Set(await tryToWrite())).toEqual(new Set([403]));
  expect(await connectionReport()).toContain("y todas son lecturas conocidas.");

  // Desenchufarlo leyendo en vivo, y a mitad de un escaneo: se dice, y al volver se conecta solo.
  const heard: string[] = [];
  for (const where of ["En vivo", "Averías"]) {
    await go(where);
    if (where === "Averías") {
      await page.getByRole("button", { name: "Escanear" }).first().click();
      await expect(page.getByRole("progressbar")).toBeVisible();
    } else {
      await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
    }
    await pause(900);
    await cable.unplug();
    heard.push(...cable.requests());
    await state("Sin adaptador");
    await expect(page.getByText(/Error interno/)).toHaveCount(0);
    cable = await Cable.plug("rapid");
    await state(/Conectado · motor/);
  }

  heard.push(...cable.requests());
  const reads = heard.filter((line) => ADAPTER.reads.test(line));
  expect(reads.length).toBeGreaterThan(800);
  // Ni una línea que no se conozca, ni un retorno de carro suelto, que en un adaptador de verdad repite la última petición.
  expect(heard.filter((line) => !ADAPTER.reads.test(line) && !ADAPTER.orders.test(line) && !ADAPTER.refused.test(line))).toEqual([]);
  console.log(`      ${reads.length} peticiones han llegado al adaptador: todas son lecturas conocidas.`);

  // Y de vuelta a un BMW, con su cable.
  await cable.unplug();
  await carButton("320d E90").click();
  cable = await Cable.plug("e90");
  await go("Conexión");
  await expect(step(2)).toContainText("0403:6001", { timeout: 15_000 });
  await main.getByRole("button", { name: "Conectar", exact: true }).click();
  await state(/Conectado · DDE/);
  expect(cable.requests().filter((request) => !READS.e90.test(request))).toEqual([]);
});
