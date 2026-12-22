import babel from "@rolldown/plugin-babel";
import tailwindcss from "@tailwindcss/vite";
import react, { reactCompilerPreset } from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

const SERVICE = "http://127.0.0.1:8720";

export default defineConfig({
  plugins: [react(), babel({ presets: [reactCompilerPreset()] }), tailwindcss()],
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
