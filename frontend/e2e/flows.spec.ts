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
  expect(download.suggestedFilename()).toMatch(/^informe-e90-.*\.html$/);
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
