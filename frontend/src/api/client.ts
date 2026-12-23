import { getStore, notify, update } from "../state/store";
import { sessionKey } from "./key";

export class ApiError extends Error {
  readonly status: number;

  constructor(message: string, status: number) {
    super(message);
    this.status = status;
  }
}

async function send(method: string, path: string, body?: unknown): Promise<Response> {
  const headers: Record<string, string> = { "X-Session-Key": sessionKey() ?? "" };
  const { clientId } = getStore();
  if (clientId) headers["X-Client-Id"] = clientId;
  const file = body instanceof Blob;
  if (body !== undefined) headers["Content-Type"] = file ? "application/octet-stream" : "application/json";

  let response: Response;
  try {
    response = await fetch(path, {
      method, headers, body: body === undefined ? undefined : file ? body : JSON.stringify(body),
    });
  } catch {
    throw new ApiError("No se puede hablar con el servicio.", 0);
  }

  if (response.status === 401) update({ unauthorized: true });
  if (!response.ok) {
    const problem = (await response.json().catch(() => null)) as { error?: string } | null;
    throw new ApiError(problem?.error ?? `El servicio respondió ${response.status}.`, response.status);
  }

  return response;
}

export async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  const response = await send(method, path, body);
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

export const get = <T>(path: string) => request<T>("GET", path);

/** Envía un fichero tal cual, sin convertirlo en JSON. */
export const upload = <T>(path: string, file: Blob) => request<T>("POST", path, file);

/** Ejecuta una acción y, si falla, lo dice en un aviso. */
export async function act(action: () => Promise<unknown>): Promise<boolean> {
  try {
    await action();
    return true;
  } catch (error) {
    notify("error", error instanceof Error ? error.message : String(error));
    return false;
  }
}

/** Lo que se descarga del simulador se distingue por el nombre, también si lo pone la interfaz. */
const INVENTED = "SIMULADO-";

/** Descarga un fichero que requiere la clave de sesión. */
export async function download(path: string, fallbackName: string): Promise<void> {
  const response = await send("GET", path);
  const disposition = response.headers.get("Content-Disposition") ?? "";
  const given = /filename="?([^";]+)"?/.exec(disposition)?.[1] ?? fallbackName;
  const invented = (getStore().app?.session.simulated ?? false) && !given.startsWith(INVENTED);
  const name = invented ? INVENTED + given : given;
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement("a");
  link.href = url;
  link.download = name;
  document.body.append(link);
  link.click();
  link.remove();
  // Revocarla en el acto puede cancelar la descarga.
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
