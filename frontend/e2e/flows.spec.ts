import { expect, test } from "@playwright/test";
import { readFileSync } from "node:fs";

test("conectar, escanear, ver las averías, una centralita, el informe y el registro", async ({ page }) => {
  const problems: string[] = [];
  page.on("pageerror", (e) => problems.push(e.message));
  page.on("response", (r) => {
    if (r.status() >= 400) problems.push(`${r.status()} ${r.url()}`);
  });

  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  await expect(page.getByText(/MODO SIMULADOR/)).toBeVisible();
  expect(page.url()).not.toContain("k=");

  await page.getByRole("button", { name: "Escanear" }).click();
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });
  await expect(page.getByText(/avería(s)? presente/)).toBeVisible();

  await page.getByRole("link", { name: "Averías", exact: true }).click();
  await expect(page.getByText("DDE · 4CE0")).toBeVisible();

  await page.getByRole("link", { name: "Centralitas", exact: true }).click();
  await page.getByRole("link", { name: "DDE", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Identificación" })).toBeVisible();

  await page.getByRole("link", { name: "Averías", exact: true }).click();
  const [download] = await Promise.all([
    page.waitForEvent("download"),
    page.getByRole("button", { name: /Descargar el informe/ }).first().click(),
  ]);
  expect(download.suggestedFilename()).toMatch(/^SIMULADO-informe-e90-.*\.html$/);
  expect(readFileSync(await download.path(), "utf8")).toContain("Informe de diagnóstico");

  await page.getByRole("link", { name: "Actividad", exact: true }).click();
  await expect(page.getByRole("cell", { name: "escaneo terminado" })).toBeVisible();

  expect(problems).toEqual([]);
});

test("en vivo: cifras y gráficas, grabar, marcar, reproducir y modo de conducción", async ({ page }) => {
  const problems: string[] = [];
  page.on("pageerror", (e) => problems.push(e.message));
  page.on("response", (r) => {
    if (r.status() >= 400) problems.push(`${r.status()} ${r.url()}`);
  });

  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
  await page.getByRole("link", { name: "En vivo", exact: true }).click();
  await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
  const rpm = page.getByRole("listitem").filter({ has: page.getByRole("heading", { name: "INMOT", exact: true }) });
  await expect(rpm).toContainText(/\d+\s*rpm/);
  await expect(rpm).toContainText("sin validar");
  await expect(page.locator(".uplot").first()).toBeVisible();

  await page.getByRole("button", { name: "Grabar", exact: true }).click();
  await expect(page.getByText(/Grabando/)).toBeVisible();
  await page.waitForTimeout(2500);
  await page.getByRole("button", { name: "Marcar un momento" }).click();
  await page.getByRole("button", { name: "Detener" }).click();

  await page.getByRole("link", { name: /Grabaciones/ }).click();
  await page.locator("main li a").first().click();
  await expect(page.locator(".uplot").first()).toBeVisible();
  await expect(page.getByRole("button", { name: "Ver ±30 s" })).toBeVisible();
  const [csv] = await Promise.all([
    page.waitForEvent("download"),
    page.getByRole("button", { name: "Descargar CSV" }).click(),
  ]);
  expect(readFileSync(await csv.path(), "utf8")).toContain("[rpm]");

  await page.getByRole("link", { name: "En vivo", exact: true }).click();
  await page.getByRole("button", { name: "Modo conducción" }).click();
  await expect(page.getByRole("heading", { name: "Modo conducción" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Averías" })).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Marcar un momento" })).toBeEnabled();
  await page.getByRole("button", { name: "Salir del modo conducción" }).click();
  await expect(page.getByRole("link", { name: "Averías" })).toBeVisible();

  expect(problems).toEqual([]);
});

test("el otro coche: elegir el F31, escanearlo, ver sus valores y volver al E90 sin mezclar datos", async ({ page }) => {
  const problems: string[] = [];
  page.on("pageerror", (e) => problems.push(e.message));
  page.on("response", (r) => {
    if (r.status() >= 400) problems.push(`${r.status()} ${r.url()}`);
  });

  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
  const cars = page.getByRole("group", { name: "Coche" });
  await cars.getByRole("button", { name: "318d F31" }).click();
  await expect(cars.getByRole("button", { name: "318d F31" })).toHaveAttribute("aria-pressed", "true");
  await expect(page.getByRole("region", { name: "Vehículo" })).toContainText("BMW 318d F31");
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });

  await page.getByRole("button", { name: "Escanear" }).click();
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });
  await expect(page.getByRole("region", { name: "Vehículo" })).toContainText("148.320 km");
  await expect(page.getByRole("region", { name: "Próximos servicios" })).toContainText("no los lee");
  await page.getByRole("link", { name: "Averías", exact: true }).click();
  await expect(page.getByText("DDE · 242000")).toBeVisible();
  await expect(page.getByText("REM · 804911")).toBeVisible();
  await expect(page.getByText(/4CE0/)).toHaveCount(0);
  const [download] = await Promise.all([
    page.waitForEvent("download"),
    page.getByRole("button", { name: /Descargar el informe/ }).first().click(),
  ]);
  expect(download.suggestedFilename()).toMatch(/^SIMULADO-informe-f31-.*\.html$/);

  await page.getByRole("link", { name: "En vivo", exact: true }).click();
  await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
  const rpm = page.getByRole("listitem").filter({ has: page.getByRole("heading", { name: "INMOT", exact: true }) });
  await expect(rpm).toContainText(/\d+\s*rpm/);

  await cars.getByRole("button", { name: "320d E90" }).click();
  await expect(cars.getByRole("button", { name: "320d E90" })).toHaveAttribute("aria-pressed", "true");
  await page.getByRole("link", { name: "Averías", exact: true }).click();
  await expect(page.getByText(/242000|804911/)).toHaveCount(0);

  expect(problems).toEqual([]);
});

test("el Škoda, con su adaptador: elegirlo, escanearlo, ver sus averías y valores, y volver al BMW sin mezclar datos", async ({ page }) => {
  const problems: string[] = [];
  page.on("pageerror", (e) => problems.push(e.message));
  page.on("response", (r) => {
    if (r.status() >= 400) problems.push(`${r.status()} ${r.url()}`);
  });

  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
  const cars = page.getByRole("group", { name: "Coche" });
  await cars.getByRole("button", { name: "Rapid 1.2 TSI" }).click();
  await expect(cars.getByRole("button", { name: "Rapid 1.2 TSI" })).toHaveAttribute("aria-pressed", "true");
  await expect(page.getByText(/Conectado · motor/).first()).toBeVisible({ timeout: 30_000 });

  await page.getByRole("button", { name: "Escanear" }).click();
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });
  await expect(page.getByRole("region", { name: "Vehículo" })).toContainText("Škoda Rapid 1.2 TSI");
  await expect(page.getByRole("region", { name: "Vehículo" })).toContainText("Este coche no da el kilometraje");
  await expect(page.getByRole("heading", { name: "Filtro de partículas" })).toHaveCount(0);
  await expect(page.getByRole("main")).not.toContainText(/BMW|DDE/);

  await page.getByRole("link", { name: "Averías", exact: true }).click();
  await page.getByText("Motor · P0171").click();
  await expect(page.getByText(/Es permanente: solo la quita el propio coche/)).toBeVisible();
  await expect(page.getByRole("row", { name: "Velocidad 83 km/h" })).toBeVisible();
  // La de otra centralita, con su número y sin inventar qué significa.
  await page.getByText("BCM · 10099221").click();
  await expect(page.getByText(/no publica/).first()).toBeVisible();
  const [download] = await Promise.all([
    page.waitForEvent("download"),
    page.getByRole("button", { name: /Descargar el informe/ }).first().click(),
  ]);
  expect(download.suggestedFilename()).toMatch(/^SIMULADO-informe-rapid-.*\.html$/);
  expect(readFileSync(await download.path(), "utf8")).not.toContain("BMW");

  await page.getByRole("link", { name: "Centralitas", exact: true }).click();
  await expect(page.getByText(/^No han contestado: /)).toBeVisible();

  await page.getByRole("link", { name: "En vivo", exact: true }).click();
  await expect(page.getByText(/Frecuencia medida/)).toBeVisible({ timeout: 30_000 });
  const rpm = page.getByRole("listitem").filter({ has: page.getByRole("heading", { name: "Régimen del motor", exact: true }) });
  await expect(rpm).toContainText(/\d+\s*rpm/);
  await expect(page.locator(".uplot").first()).toBeVisible();

  await cars.getByRole("button", { name: "320d E90" }).click();
  await expect(cars.getByRole("button", { name: "320d E90" })).toHaveAttribute("aria-pressed", "true");
  await page.getByRole("link", { name: "Averías", exact: true }).click();
  await expect(page.getByText(/P0171|10099221/)).toHaveCount(0);

  expect(problems).toEqual([]);
});

test("el Škoda por primera vez: comprobar el adaptador, repetir el escaneo y descargar el informe", async ({ page }) => {
  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
  const cars = page.getByRole("group", { name: "Coche" });
  await cars.getByRole("button", { name: "Rapid 1.2 TSI" }).click();
  await expect(page.getByText(/Conectado · motor/).first()).toBeVisible({ timeout: 30_000 });
  await page.evaluate(() => (location.hash = "#/conexion"));

  await expect(page.getByText(/Datos de BMW/)).toHaveCount(0);
  await expect(page.getByText(/Adaptador: OBDLink EX/)).toBeVisible();
  const check = page.getByRole("listitem").filter({ hasText: "3. Comprobación del adaptador" });
  await check.getByRole("button", { name: "Comprobar el adaptador" }).click();
  await expect(check).toContainText(/El adaptador comunica bien: (\d+) de \1 peticiones contestadas y enteras/, { timeout: 60_000 });
  await expect(check).toContainText("no dice nada de tu adaptador");

  const repeat = page.getByRole("listitem").filter({ hasText: "4. Tres escaneos" });
  for (let i = 0; i < 3; i++) {
    await repeat.getByRole("button", { name: "Escanear" }).click();
    await expect(repeat.getByRole("progressbar")).toBeVisible();
    await expect(repeat.getByRole("progressbar")).toHaveCount(0, { timeout: 60_000 });
  }
  await expect(repeat).toContainText(/Los últimos \d+ escaneos han leído lo mismo/);

  const [report] = await Promise.all([
    page.waitForEvent("download"),
    page.getByRole("button", { name: "Descargar el informe de conexión" }).click(),
  ]);
  const html = readFileSync(await report.path(), "utf8");
  expect(html).toContain("y todas son lecturas conocidas");
  expect(html).not.toContain("PRUEBA03");

  await cars.getByRole("button", { name: "320d E90" }).click();
  await expect(cars.getByRole("button", { name: "320d E90" })).toHaveAttribute("aria-pressed", "true");
});

test("vehículo y mantenimiento: tarjetas de inicio, intervalos, filtro y libro", async ({ page }) => {
  const problems: string[] = [];
  page.on("pageerror", (e) => problems.push(e.message));
  page.on("response", (r) => {
    if (r.status() >= 400) problems.push(`${r.status()} ${r.url()}`);
  });

  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
  await page.getByRole("button", { name: "Escanear" }).click();
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });

  const vehicle = page.getByRole("region", { name: "Vehículo" });
  await expect(vehicle).toContainText("187.654 km");
  await expect(vehicle).not.toContainText("VINDEPRUEBA");
  await vehicle.getByRole("button", { name: "Mostrar" }).click();
  await expect(vehicle).toContainText("VINDEPRUEBA000001");
  await expect(page.getByRole("region", { name: "Próximos servicios" })).toContainText(/Quedan/);
  await expect(page.getByRole("region", { name: "Filtro de partículas" })).toContainText("sin validar");

  await page.getByRole("link", { name: "Mantenimiento", exact: true }).first().click();
  const intervals = page.getByRole("region", { name: "Intervalos de servicio" });
  await expect(intervals).toContainText("Aceite de motor");
  await expect(intervals).toContainText("Quedan 12.000 km");
  await expect(page.getByRole("region", { name: "Filtro de partículas" })).toContainText("171 km");

  const entry = page.getByRole("form", { name: "Nueva entrada" });
  await entry.getByLabel("Qué se hizo").fill("Cambio de aceite de prueba");
  await entry.getByLabel("Kilómetros").fill("187600");
  await entry.getByRole("button", { name: "Añadir" }).click();
  await expect(page.getByRole("region", { name: "Libro de mantenimiento" })).toContainText("Cambio de aceite de prueba");

  const reminder = page.getByRole("form", { name: "Nuevo recordatorio" });
  await reminder.getByLabel("Qué recordar").fill("Filtro de gasóleo de prueba");
  await reminder.getByLabel("A los km").fill("188000");
  await reminder.getByRole("button", { name: "Añadir" }).click();
  await expect(page.getByRole("region", { name: "Recordatorios" })).toContainText("faltan 346 km");

  const [copy] = await Promise.all([
    page.waitForEvent("download"),
    page.getByRole("button", { name: "Exportar copia" }).click(),
  ]);
  const exported = JSON.parse(readFileSync(await copy.path(), "utf8"));
  expect(exported.entries[0].title).toBe("Cambio de aceite de prueba");
  await page.locator('input[type="file"]').setInputFiles({
    name: "libro.json",
    mimeType: "application/json",
    buffer: Buffer.from(JSON.stringify(exported)),
  });
  await expect(page.getByText("Importadas 0 entradas y 0 recordatorios; 2 ya estaban.")).toBeVisible();

  expect(problems).toEqual([]);
});

test("solo lectura: ninguna pantalla ofrece borrar y la API lo rechaza y lo anota", async ({ page }) => {
  // Lo que hace falta para hablar con la API como lo haría cualquiera: la clave de la dirección y el número de esta ventana.
  const key = new URL(process.env.OBDCS_URL!).hash.slice("#k=".length);
  let client = "";
  page.on("websocket", (socket) => socket.on("framereceived", ({ payload }) => {
    const message = JSON.parse(String(payload)) as { type: string; data: { clientId: string } };
    if (message.type === "hello") client = message.data.clientId;
  }));
  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  expect(client).not.toBe("");
  await expect(page.getByRole("banner")).toContainText("Solo lectura");
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
  await page.getByRole("button", { name: "Escanear" }).click();
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });
  // Con el motor parado y el cargador puesto, que era lo que antes hacía falta.
  await page.getByRole("button", { name: "Parar el motor simulado" }).click();
  await page.getByRole("button", { name: "Conectar el cargador simulado" }).click();

  await page.getByRole("navigation", { name: "Secciones" }).getByRole("link", { name: "Centralitas" }).click();
  const modules = page.locator('main a[href^="#/centralitas/"]');
  await expect(modules.first()).toBeVisible();
  const count = await modules.count();
  expect(count).toBeGreaterThan(10);
  for (let i = 0; i < count; i++) {
    await modules.nth(i).click();
    await expect(page.getByRole("heading", { name: "Averías" })).toBeVisible();
    await expect(page.getByText(/borrar/i)).toHaveCount(0);
    await page.getByRole("link", { name: /Todas las centralitas/ }).click();
  }

  const post = (path: string, data: object) =>
    page.request.post(new URL(path, page.url()).href, { headers: { "X-Session-Key": key, "X-Client-Id": client }, data });
  for (const module of ["12", "17", "18", "55", "56", "63", "78", "29", "01"]) {
    const refused = await post("/api/operations/prepare", { operation: "clear-faults", module });
    expect(refused.status()).toBe(403);
    expect((await refused.json()).error).toContain("solo lectura");
  }
  const refused = await post("/api/operations/execute", { key: "x", confirmations: [], typedName: "DDE" });
  expect(refused.status()).toBe(403);

  await page.getByRole("button", { name: "Quitar el cargador simulado" }).click();
  await page.getByRole("button", { name: "Arrancar el motor simulado" }).click();
  await page.getByRole("link", { name: "Actividad", exact: true }).click();
  await expect(page.getByRole("cell", { name: "escritura bloqueada: solo lectura" }).first()).toBeVisible();
});

test("primera conexión: comprobar el cable, repetir el escaneo y descargar el informe", async ({ page }) => {
  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
  await page.evaluate(() => (location.hash = "#/conexion"));

  await page.getByRole("button", { name: "Comprobar el cable" }).click();
  await expect(page.getByRole("progressbar", { name: "Progreso de la comprobación" })).toBeVisible();
  const check = page.getByRole("listitem").filter({ hasText: "4. Comprobación del cable" });
  await expect(check).toContainText("600 de 600 peticiones contestadas y enteras", { timeout: 60_000 });
  await expect(check).toContainText("no dice nada de tu cable");

  const repeat = page.getByRole("listitem").filter({ hasText: "5. Tres escaneos" });
  for (let i = 0; i < 3; i++) {
    await repeat.getByRole("button", { name: "Escanear" }).click();
    await expect(repeat.getByRole("progressbar")).toBeVisible();
    await expect(repeat.getByRole("progressbar")).toHaveCount(0, { timeout: 60_000 });
  }
  await expect(repeat).toContainText(/Los últimos \d+ escaneos han leído lo mismo/);

  const [report] = await Promise.all([
    page.waitForEvent("download"),
    page.getByRole("button", { name: "Descargar el informe de conexión" }).click(),
  ]);
  expect(report.suggestedFilename()).toMatch(/^SIMULADO-informe-conexion-.*\.html$/);
  const html = readFileSync(await report.path(), "utf8");
  expect(html).toContain("y todas son lecturas conocidas");
  expect(html).not.toContain("VINDEPRUEBA");
});

test("copia de seguridad: descargarla, desconectar y restaurarla", async ({ page }) => {
  const problems: string[] = [];
  page.on("pageerror", (e) => problems.push(e.message));
  page.on("response", (r) => {
    if (r.status() >= 400) problems.push(`${r.status()} ${r.url()}`);
  });

  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
  await page.getByRole("navigation", { name: "Secciones" }).getByRole("link", { name: "Ajustes" }).click();
  const card = page.getByRole("region", { name: "Copia de seguridad" });
  const [copy] = await Promise.all([
    page.waitForEvent("download"),
    card.getByRole("button", { name: "Descargar copia" }).click(),
  ]);
  expect(copy.suggestedFilename()).toMatch(/^SIMULADO-obd-carscan-copia-.*\.sqlite$/);

  await page.getByRole("button", { name: "Desconectar" }).click();
  await card.locator('input[type="file"]').setInputFiles(await copy.path());
  await page.getByRole("dialog").getByRole("button", { name: "Restaurar" }).click();
  await expect(card.getByRole("status")).toContainText(/Restaurado: \d+ escaneos/, { timeout: 30_000 });
  await page.getByRole("button", { name: "Conectar", exact: true }).click();
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });

  expect(problems).toEqual([]);
});
