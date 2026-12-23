import { defineConfig, devices } from "@playwright/test";

/** El ensayo con un cable emulado (README.md). No forma parte de las pruebas normales: necesita una máquina virtual. */
export default defineConfig({
  testDir: ".",
  testMatch: "*.spec.ts",
  workers: 1,
  timeout: 300_000,
  // Una máquina virtual puede ir muy despacio, sobre todo sin aceleración.
  expect: { timeout: 20_000 },
  reporter: "list",
  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"], viewport: { width: 1280, height: 1000 } } }],
});
