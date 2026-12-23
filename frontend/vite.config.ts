import { join } from "node:path";
import babel from "@rolldown/plugin-babel";
import tailwindcss from "@tailwindcss/vite";
import react, { reactCompilerPreset } from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";
import { documents } from "./build/docs.ts";

const SERVICE = "http://127.0.0.1:8720";

export default defineConfig({
  plugins: [react(), babel({ presets: [reactCompilerPreset()] }), tailwindcss(), documents(join(import.meta.dirname, "../docs"))],
  build: {
    // El servicio sirve la interfaz desde wwwroot, junto al programa.
    outDir: "../service/src/Service/wwwroot",
    emptyOutDir: true,
  },
  server: {
    // En desarrollo, arranca el servicio con --dev-origin http://localhost:5173.
    proxy: {
      "/api": { target: SERVICE, changeOrigin: true },
      "/ws": { target: SERVICE.replace("http", "ws"), ws: true, changeOrigin: true },
    },
  },
  test: {
    environment: "jsdom",
    include: ["src/**/*.test.{ts,tsx}"],
    setupFiles: ["./src/test/setup.ts"],
  },
});
