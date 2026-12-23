import { defineConfig, devices } from "@playwright/test";

export default defineConfig({
  testDir: "./e2e",
  testMatch: "*.spec.ts",
  globalSetup: "./e2e/service.ts",
  workers: 1,
  timeout: 90_000,
  projects: [
    { name: "chromium", use: { ...devices["Desktop Chrome"] } },
    // El navegador que trae Ubuntu.
    { name: "firefox", use: { ...devices["Desktop Firefox"] } },
  ],
});
