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
  ["#/ayuda", "Manual de uso"],
  ["#/ayuda/verificacion", "Qué está verificado, y cómo"],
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

test("cada pantalla y la ficha de una centralita cumplen WCAG AA en los dos temas", async ({ page }) => {
  test.setTimeout(180_000);
  await open(page);
  await page.getByRole("button", { name: "Escanear" }).click();
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });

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
    await settled(page, "Averías");
    found.push(...(await violations(page, `${theme} centralita`)));
  }

  await page.evaluate(() => (location.hash = "#/ajustes"));
  await page.getByRole("radio", { name: "Oscuro" }).check();
  expect(found).toEqual([]);
});

/** Las del Škoda que no se ven igual que en un BMW. */
const RAPID_PAGES: [string, string][] = [
  ["#/", "Estado general"],
  ["#/averias", "Averías"],
  ["#/centralitas", "Centralitas"],
  ["#/centralitas/09", "Identificación"],
  ["#/vivo", "En vivo"],
  ["#/mantenimiento", "Mantenimiento"],
  ["#/conexion", "Conexión"],
];

test("el Škoda cumple WCAG AA en los dos temas, y en un móvil nada se sale por los lados", async ({ page }) => {
  test.setTimeout(180_000);
  await open(page);
  const cars = page.getByRole("group", { name: "Coche" });
  await cars.getByRole("button", { name: "Rapid 1.2 TSI" }).click();
  await expect(page.getByText(/Conectado · motor/).first()).toBeVisible({ timeout: 30_000 });
  await page.getByRole("button", { name: "Escanear" }).click();
  await expect(page.getByText("Escaneo terminado.")).toBeVisible({ timeout: 60_000 });

  const found: string[] = [];
  for (const theme of ["Oscuro", "Claro, para usar el portátil al sol"]) {
    await page.evaluate(() => (location.hash = "#/ajustes"));
    await page.getByRole("radio", { name: theme }).check();
    for (const [hash, heading] of RAPID_PAGES) {
      await page.evaluate((h) => (location.hash = h), hash);
      await settled(page, heading);
      found.push(...(await violations(page, `${theme} ${hash}`)));
    }
  }

  await page.evaluate(() => (location.hash = "#/ajustes"));
  await page.getByRole("radio", { name: "Oscuro" }).check();
  expect(found).toEqual([]);

  await page.setViewportSize({ width: 360, height: 740 });
  const wide: string[] = [];
  for (const car of ["Rapid 1.2 TSI", "320d E90"]) {
    await cars.getByRole("button", { name: car }).click();
    await expect(cars.getByRole("button", { name: car })).toHaveAttribute("aria-pressed", "true");
    for (const [hash, heading] of car === "320d E90" ? PAGES : RAPID_PAGES) {
      await page.evaluate((h) => (location.hash = h), hash);
      await settled(page, heading);
      const width = await page.evaluate(() => document.documentElement.scrollWidth);
      if (width > 360) wide.push(`${car} ${hash}: ${width} px`);
    }
  }

  expect(wide).toEqual([]);
});

/** Va con el tabulador hasta el elemento, hacia atrás si está antes: no todos los navegadores vuelven al principio al llegar al final. */
async function tabTo(page: Page, target: Locator) {
  await expect(target).toBeVisible();
  for (let i = 0; i < 120; i++) {
    const where = await target.evaluate((element) => {
      const focused = document.activeElement;
      if (focused === element) return "here";
      return focused && focused !== document.body && focused.compareDocumentPosition(element) & Node.DOCUMENT_POSITION_PRECEDING
        ? "before"
        : "after";
    });
    if (where === "here") return;
    await page.keyboard.press(where === "before" ? "Shift+Tab" : "Tab");
  }

  throw new Error(`Con el tabulador no se llega a ${target}`);
}

async function use(page: Page, target: Locator, key: "Enter" | "Space" = "Enter") {
  await tabTo(page, target);
  await page.keyboard.press(key);
}

test("solo con el teclado: saltar al contenido, escanear, abrir una centralita y desplegar una avería", async ({ page }) => {
  await open(page);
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
  const fault = page.locator("main summary").filter({ hasText: "4CE0" }).first();
  await use(page, fault);
  await expect(page.getByText(/Apariciones/).first()).toBeVisible();
  await use(page, page.getByRole("button", { name: "Parar el motor simulado" }), "Space");
  await use(page, page.getByRole("button", { name: "Arrancar el motor simulado" }), "Space");
});
