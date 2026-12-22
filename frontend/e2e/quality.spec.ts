/// <reference lib="dom" />
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Locator, type Page, type Response } from "@playwright/test";

/** T-703: accesibilidad (contraste AA y teclado) y peso de la carga inicial. */

async function open(page: Page) {
  await page.goto(process.env.OBDCS_URL!);
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  const take = page.getByRole("button", { name: "Tomar el control" });
  if (await take.isVisible()) await take.click();
}

test("la carga inicial viaja comprimida y pesa menos de 300 kB", async ({ page }) => {
  const responses: Response[] = [];
  page.on("response", (r) => responses.push(r));
  await open(page);
  await page.waitForLoadState("networkidle");

  const sizes = await Promise.all(responses.map(async (r) => (await r.request().sizes()).responseBodySize));
  const total = sizes.reduce((sum, size) => sum + size, 0);
  console.log(`Carga inicial: ${(total / 1000).toFixed(1)} kB en ${responses.length} respuestas`);

  expect(total).toBeGreaterThan(50_000);
  expect(total).toBeLessThan(300_000);
  const script = responses.find((r) => r.url().endsWith(".js"))!;
  expect(await script.headerValue("content-encoding")).toBe("br");
});

const PAGES: [string, string][] = [
  ["#/", "Estado general"],
  ["#/averias", "Averías"],
  ["#/centralitas", "Centralitas"],
  ["#/centralitas/12", "Identificación"],
  ["#/vivo", "En vivo"],
  ["#/vivo/grabaciones", "Grabaciones"],
  ["#/mantenimiento", "Mantenimiento"],
  ["#/actividad", "Actividad"],
  ["#/conexion", "Conexión"],
  ["#/ajustes", "Ajustes"],
];

/** Espera a que la pantalla tenga sus datos antes de examinarla. */
async function settled(page: Page, heading: string) {
  await expect(page.getByRole("heading", { name: heading }).first()).toBeVisible();
  await expect(page.getByText(/Cargando/)).toHaveCount(0);
  await page.waitForTimeout(500);
}

async function violations(page: Page, where: string): Promise<string[]> {
  const found = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  return found.violations.flatMap((v) => v.nodes.map((n) => `${where}: ${v.id} en ${n.target.join(" ")}`));
}

test("cada pantalla y el diálogo de borrado cumplen WCAG AA en los dos temas", async ({ page }) => {
  test.setTimeout(180_000);
  await open(page);
  await page.getByRole("button", { name: "Escanear" }).click();
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });
  await page.getByRole("button", { name: "Parar el motor simulado" }).click();
  await page.getByRole("button", { name: "Conectar el cargador simulado" }).click();

  const found: string[] = [];
  for (const theme of ["Oscuro", "Claro, para usar el portátil al sol"]) {
    await page.evaluate(() => (location.hash = "#/ajustes"));
    await page.getByRole("radio", { name: theme }).check();
    for (const [hash, heading] of PAGES) {
      await page.evaluate((h) => (location.hash = h), hash);
      await settled(page, heading);
      found.push(...(await violations(page, `${theme} ${hash}`)));
    }

    await page.evaluate(() => (location.hash = "#/centralitas/12"));
    await page.getByRole("button", { name: "Borrar averías…" }).click();
    await expect(page.getByRole("dialog")).toBeVisible({ timeout: 30_000 });
    found.push(...(await violations(page, `${theme} diálogo de borrado`)));
    await page.keyboard.press("Escape");
    await expect(page.getByRole("dialog")).toHaveCount(0);
  }

  await page.getByRole("button", { name: "Quitar el cargador simulado" }).click();
  await page.getByRole("button", { name: "Arrancar el motor simulado" }).click();
  await page.evaluate(() => (location.hash = "#/ajustes"));
  await page.getByRole("radio", { name: "Oscuro" }).check();
  expect(found).toEqual([]);
});

/** Avanza con el tabulador hasta que el elemento tenga el foco. */
async function tabTo(page: Page, target: Locator) {
  await expect(target).toBeVisible();
  for (let i = 0; i < 120; i++) {
    if (await target.evaluate((element) => element === document.activeElement)) return;
    await page.keyboard.press("Tab");
  }

  throw new Error(`Con el tabulador no se llega a ${target}`);
}

async function use(page: Page, target: Locator, key: "Enter" | "Space" = "Enter") {
  await tabTo(page, target);
  await page.keyboard.press(key);
}

test("solo con el teclado: saltar al contenido, escanear y borrar las averías de la DDE", async ({ page }) => {
  await open(page);
  // Por si una prueba anterior dejó el motor simulado parado.
  const start = page.getByRole("button", { name: "Arrancar el motor simulado" });
  if (await start.isVisible()) await start.click();
  await page.reload();
  await expect(page.getByText(/Conectado ·/).first()).toBeVisible({ timeout: 30_000 });
  await page.keyboard.press("Tab");
  await expect(page.getByRole("link", { name: "Saltar al contenido" })).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(page.locator("#contenido")).toBeFocused();

  await use(page, page.getByRole("button", { name: "Escanear" }));
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });
  await use(page, page.getByRole("navigation", { name: "Secciones" }).getByRole("link", { name: "Centralitas" }));
  await use(page, page.getByRole("link", { name: "DDE", exact: true }));
  await use(page, page.getByRole("button", { name: "Parar el motor simulado" }), "Space");
  await use(page, page.getByRole("button", { name: "Conectar el cargador simulado" }), "Space");

  const trigger = page.getByRole("button", { name: "Borrar averías…" });
  await use(page, trigger);
  const dialog = page.getByRole("dialog");
  await expect(dialog).toBeVisible({ timeout: 30_000 });
  await expect(dialog.locator(":focus")).toHaveCount(1);
  // Escape cancela y el foco vuelve al botón.
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await expect(trigger).toBeFocused();

  await page.keyboard.press("Enter");
  await expect(dialog).toBeVisible({ timeout: 30_000 });
  for (const box of await dialog.getByRole("checkbox").all()) await use(page, box, "Space");
  await tabTo(page, dialog.getByRole("textbox"));
  await page.keyboard.type("DDE");
  await use(page, dialog.getByRole("button", { name: "Borrar" }));

  const result = page.getByRole("region", { name: "Resultado del borrado" });
  await expect(result).toBeFocused({ timeout: 30_000 });
  await use(page, page.getByRole("button", { name: "Arrancar el motor simulado" }), "Space");
  await use(page, page.getByRole("button", { name: "Quitar el cargador simulado" }), "Space");
});
