import { execFileSync, spawn, type ChildProcess } from "node:child_process";
import { mkdtempSync, readFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { basename, join } from "node:path";
import { createInterface } from "node:readline";

function setting(name: string): string {
  const value = process.env[name];
  if (!value) throw new Error(`Falta ${name}: mira rehearsal/README.md.`);
  return value;
}

/** Cómo entrar en la máquina virtual: las opciones de ssh y el usuario, por ejemplo «-p 2222 -i clave prueba@127.0.0.1». */
const SSH = ["-q", "-o", "StrictHostKeyChecking=no", "-o", "UserKnownHostsFile=/dev/null", ...setting("ENSAYO_SSH").split(" ")];
export const PACKAGE = setting("ENSAYO_PAQUETE");
export const PREVIOUS = process.env.ENSAYO_ANTERIOR;
export const LONG = process.env.ENSAYO_LARGO === "1";
const PORT = Number(process.env.ENSAYO_PUERTO ?? 8795);

export const pause = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

/** Ejecuta una orden en la máquina virtual, en una sesión nueva: así cuentan los grupos recién concedidos. */
export function vm(command: string, input?: Buffer): string {
  return execFileSync("ssh", [...SSH, command], { input: input ?? "", maxBuffer: 1 << 26 }).toString().trim();
}

/** Copia un paquete, lo descomprime y ejecuta su instalador. */
export function install(archive: string): string {
  const folder = basename(archive, ".tar.gz");
  vm(`mkdir -p ~/ensayo && cat > ~/ensayo/${folder}.tar.gz`, readFileSync(archive));
  vm(`cd ~/ensayo && rm -rf ${folder} && tar xf ${folder}.tar.gz`);
  return vm(`~/ensayo/${folder}/instalar.sh 2>&1`);
}

const uninstaller = () => `~/ensayo/${basename(PACKAGE, ".tar.gz")}/instalar.sh --quitar 2>&1`;
export const uninstall = () => vm(uninstaller());

let tunnel: ChildProcess | null = null;

/** Abre el programa instalado y devuelve su dirección, a la que se llega por un túnel. */
export async function open(...options: string[]): Promise<string> {
  // La dirección del arranque anterior llevaría una clave que ya no vale.
  vm(`mkdir -p ~/ensayo && : > ~/ensayo/salida.txt && setsid -f sh -c '~/.local/bin/obd-carscan --no-browser --port ${PORT} ${options.join(" ")} > ~/ensayo/salida.txt 2>&1' < /dev/null > /dev/null 2>&1`);
  tunnel ??= spawn("ssh", [...SSH, "-N", "-L", `${PORT}:127.0.0.1:${PORT}`], { stdio: "ignore" });
  for (let i = 0; i < 120; i++) {
    const url = /http:\/\/\S+#k=\S+/.exec(vm("cat ~/ensayo/salida.txt"));
    if (url) {
      // El túnel tarda un momento.
      const [base, key] = url[0].split("#k=");
      if (await fetch(`${base}api/session`, { headers: { "X-Session-Key": key } }).then((r) => r.ok, () => false)) return url[0];
    }
    await pause(500);
  }
  throw new Error(`El programa no ha arrancado:\n${vm("cat ~/ensayo/salida.txt")}`);
}

export const running = () => vm("pgrep -x obd-carscan || true") !== "";

export async function close(): Promise<void> {
  vm("pkill -TERM -x obd-carscan || true");
  for (let i = 0; i < 40 && running(); i++) await pause(250);
}

export function finish(): void {
  tunnel?.kill();
  tunnel = null;
}

const BRIDGE = join(import.meta.dirname, "../../service/tools/CableBridge/bin/Release/net10.0/obd-carscan-cable-bridge.dll");

/** Los coches inventados. */
export type CarId = "e90" | "f31" | "rapid";

/** El cable, o el adaptador del Škoda: al crearlo se enchufa al USB de la máquina virtual, con el coche inventado detrás. */
export class Cable {
  private readonly process: ChildProcess;
  private readonly log: string;
  private readonly answers: string[] = [];
  private readonly car: CarId;

  private constructor(latency: number, car: CarId) {
    this.car = car;
    this.log = join(mkdtempSync(join(tmpdir(), "obdcs-ensayo-")), "telegramas.txt");
    this.process = spawn("dotnet", [BRIDGE, setting("ENSAYO_CABLE"), this.log, String(latency), car], { stdio: ["pipe", "pipe", "inherit"] });
    createInterface({ input: this.process.stdout! }).on("line", (line) => this.answers.push(line));
  }

  static async plug(car: CarId = "e90", latency = 0): Promise<Cable> {
    const cable = new Cable(latency, car);
    await cable.heard("enchufado");
    return cable;
  }

  private async heard(answer: string): Promise<void> {
    for (let i = 0; i < 200; i++) {
      if (this.answers.includes(answer)) return;
      await pause(50);
    }
    throw new Error(`El cable no ha contestado «${answer}».`);
  }

  async order(order: "contacto" | "motor" | "callado" | "suelto" | "perder"): Promise<void> {
    this.answers.length = 0;
    this.process.stdin!.write(`${order}\n`);
    await this.heard(order);
  }

  async unplug(): Promise<void> {
    if (this.process.exitCode !== null) return;
    const ended = new Promise((resolve) => this.process.once("exit", resolve));
    this.process.stdin!.write("desenchufar\n");
    await ended;
  }

  /**
   * Todo lo que ha salido del ordenador. Hacia un BMW, «dirección petición» en hexadecimal; al adaptador del Škoda, cada línea de
   * texto como él la ha oído.
   */
  requests(): string[] {
    const sent = readFileSync(this.log, "utf8").split("\n").filter((line) => line.includes(" PC ")).map((line) => line.split(" PC ")[1]);
    return this.car === "rapid" ? sent : sent.map((hex) => {
      const frame = Buffer.from(hex, "hex");
      const data = frame.subarray((frame[0] & 0x3f) > 0 ? 3 : 4, -1);
      return `${frame[1].toString(16).padStart(2, "0")} ${data.toString("hex")}`;
    });
  }
}
