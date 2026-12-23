import { execFileSync, spawn } from "node:child_process";
import { existsSync, mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const PORT = Number(process.env.OBDCS_E2E_PORT ?? 8799);

function built(project: string, assembly: string): string {
  const path = ["Release", "Debug"]
    .map((c) => join(import.meta.dirname, `../../service/${project}/bin/${c}/net10.0/${assembly}.dll`))
    .find(existsSync);
  if (!path) {
    throw new Error("Compila antes la interfaz (pnpm build), el servicio y service/tools/DemoData (dotnet build).");
  }

  return path;
}

/** Arranca el servicio ya compilado en modo simulador con un perfil inventado: no hace falta ningún dato de BMW. */
export default async function startService(): Promise<() => void> {
  const service = built("src/Service", "obd-carscan");
  const demo = built("tools/DemoData", "obd-carscan-demo-data");

  const data = mkdtempSync(join(tmpdir(), "obdcs-e2e-"));
  const profile = join(data, "perfil-inventado.sqlite");
  execFileSync("dotnet", [demo, profile]);
  const child = spawn("dotnet", [
    service, "--simulate", "--no-browser", "--port", String(PORT), "--data", data, "--profile", profile,
  ]);
  let output = "";
  const url = await new Promise<string>((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error(`El servicio no ha arrancado:\n${output}`)), 60_000);
    child.stdout.on("data", (chunk: Buffer) => {
      output += chunk;
      const match = /http:\/\/\S+#k=\S+/.exec(output);
      if (match) {
        clearTimeout(timer);
        resolve(match[0]);
      }
    });
    child.stderr.on("data", (chunk: Buffer) => (output += chunk));
    child.on("exit", (code) => reject(new Error(`El servicio ha terminado (${code}):\n${output}`)));
  });
  process.env.OBDCS_URL = url;
  return () => {
    child.kill();
    rmSync(data, { recursive: true, force: true });
  };
}
