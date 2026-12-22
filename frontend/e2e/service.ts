import { spawn } from "node:child_process";
import { existsSync, mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const PORT = 8799;

/** Arranca el servicio ya compilado en modo simulador y sin perfil: no hace falta ningún dato de BMW. */
export default async function startService(): Promise<() => void> {
  const service = ["Release", "Debug"]
    .map((c) => join(import.meta.dirname, `../../service/src/Service/bin/${c}/net10.0/obd-carscan.dll`))
    .find(existsSync);
  if (!service) throw new Error("Compila antes la interfaz (pnpm build) y el servicio (dotnet build service/src/Service).");

  const data = mkdtempSync(join(tmpdir(), "obdcs-e2e-"));
  const child = spawn("dotnet", [
    service, "--simulate", "--no-browser", "--port", String(PORT), "--data", data, "--profile", join(data, "sin-perfil.sqlite"),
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
