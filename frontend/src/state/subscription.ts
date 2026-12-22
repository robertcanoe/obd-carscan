import { act, request } from "../api/client";
import { getStore } from "./store";

// Lo que la interfaz quiere leer en vivo. Un solo sitio habla con el servicio, en orden, para que al
// cambiar de vista no se crucen la petición de dejar de leer y la de leer otra cosa.
let desired: string[] = [];
let sent: string | null = "";
let chain: Promise<unknown> = Promise.resolve();

export function wantedParameters(): string[] {
  return desired;
}

export function want(parameters: string[]): void {
  desired = parameters;
  queue();
}

/** Vuelve a pedirlo aunque no haya cambiado (tras reconectar o al tomar el control). */
export function resync(): void {
  sent = null;
  queue();
}

export function resetSubscription(): void {
  desired = [];
  sent = "";
}

function queue(): void {
  chain = chain.then(sync);
}

async function sync(): Promise<void> {
  const key = desired.join(",");
  if (key === sent || !getStore().controller) return;
  sent = key;
  const ok = await act(() =>
    desired.length > 0
      ? request("PUT", "/api/telemetry", { parameters: desired })
      : request("DELETE", "/api/telemetry"),
  );
  if (!ok) sent = null;
}
