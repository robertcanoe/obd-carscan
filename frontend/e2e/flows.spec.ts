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

test("borrar averías: con el motor simulado parado, confirmar y ver qué ha vuelto", async ({ page }) => {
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
  await page.getByRole("button", { name: "Parar el motor simulado" }).click();
  await page.getByRole("button", { name: "Conectar el cargador simulado" }).click();

  await page.getByRole("navigation", { name: "Secciones" }).getByRole("link", { name: "Centralitas" }).click();
  await page.getByRole("link", { name: "DDE", exact: true }).click();
  await page.getByRole("button", { name: "Borrar averías…" }).click();
  const dialog = page.getByRole("dialog", { name: "Borrar averías de DDE" });
  await expect(dialog).toBeVisible({ timeout: 30_000 });
  await expect(dialog).toContainText("estable 10 s");
  await expect(dialog.getByRole("button", { name: "Borrar" })).toBeDisabled();
  for (const box of await dialog.getByRole("checkbox").all()) await box.check();
  await dialog.getByRole("textbox", { name: /Escribe DDE/ }).fill("DDE");
  await dialog.getByRole("button", { name: "Borrar" }).click();

  const result = page.getByRole("region", { name: "Resultado del borrado" });
  await expect(result).toContainText("Borrado y comprobado", { timeout: 30_000 });
  await expect(result).toContainText("ha vuelto");
  await expect(result).toContainText("borrada");
  await page.getByRole("button", { name: "Quitar el cargador simulado" }).click();
  await page.getByRole("button", { name: "Arrancar el motor simulado" }).click();

  await page.getByRole("link", { name: "Actividad", exact: true }).click();
  await expect(page.getByRole("cell", { name: "borrado de averías", exact: true })).toBeVisible();

  expect(problems).toEqual([]);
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
