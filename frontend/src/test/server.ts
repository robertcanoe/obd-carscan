import { vi } from "vitest";

export interface Call {
  method: string;
  path: string;
  headers: Record<string, string>;
  body: unknown;
}

/**
 * Un servicio de mentira: responde a cada «MÉTODO ruta» con lo indicado y anota las peticiones. Si lo indicado es una función,
 * se llama cada vez: sirve para rechazar o para contestar cosas distintas.
 */
export function fakeService(routes: Record<string, unknown>): Call[] {
  const calls: Call[] = [];
  vi.stubGlobal("fetch", async (path: string, init: RequestInit = {}) => {
    const method = init.method ?? "GET";
    calls.push({
      method,
      path,
      headers: (init.headers ?? {}) as Record<string, string>,
      body: init.body instanceof Blob ? init.body : init.body ? JSON.parse(init.body as string) : undefined,
    });
    const key = `${method} ${path}`;
    if (!(key in routes)) return new Response(JSON.stringify({ error: `sin ruta ${key}` }), { status: 404 });
    const route = routes[key];
    return typeof route === "function"
      ? (route as () => Response)()
      : new Response(JSON.stringify(route), { status: 200 });
  });
  return calls;
}

export const answer = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });
