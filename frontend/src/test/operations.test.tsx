import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { act } from "react";
import { describe, expect, it } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import type { LastOperation, Milestones, ModuleDetail, OperationResult, PreparedOperation } from "../api/types";
import { appState, fault, module, session } from "./fixtures";
import { fakeService, type Call } from "./server";

const detail: ModuleDetail = {
  summary: module({ state: "faults", faultCount: 2 }),
  identification: null,
  rawIdentification: null,
  faultsStatus: "ok",
  faultsProblem: null,
  faults: [],
  infoStatus: "ok",
  info: null,
};

/** La página del módulo con una avería (la tarjeta completa no interesa aquí). */
const withFault: ModuleDetail = {
  ...detail,
  faults: [fault()],
};

const prepared: PreparedOperation = {
  key: "CLAVE1",
  expiresAt: new Date(Date.now() + 60_000).toISOString(),
  operation: "clear-faults",
  title: "Borrar averías",
  address: 0x12,
  module: "DDE",
  effect: "Borra la memoria de averías. No se puede deshacer.",
  conditions: [
    { id: "engine", text: "Motor parado", met: true },
    { id: "voltage", text: "Batería a 13,6 V, estable 10 s", met: true },
  ],
  confirmations: [
    { id: "ignition", text: "El contacto está puesto y el motor parado." },
    { id: "parked", text: "El coche está detenido, con el freno de mano puesto." },
    { id: "charger", text: "El cargador o la fuente está conectado a la batería y encendido." },
  ],
  faults: [{ code: 0x4ce0, codeHex: "4CE0", text: "Filtro de partículas", original: false, present: true }],
  copyScanId: 7,
};

const result: OperationResult = {
  outcome: "verified",
  message: "Borrado y comprobado: 0 borradas y 1 ha vuelto, señal de que su causa sigue presente.",
  faults: [{ code: 0x4ce0, codeHex: "4CE0", text: "Filtro de partículas", original: false, result: "returned" }],
  copyScanId: 7,
  afterScanId: 8,
};

const offered = [{ id: "clear-faults", title: "Borrar averías", class: 2, available: true, reason: null }];

function open(path: string, routes: Record<string, unknown>): Call[] {
  window.location.hash = path;
  window.sessionStorage.setItem("obdcs.key", "clave");
  const calls = fakeService(routes);
  render(<App />);
  act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller: true, state: appState() } }));
  return calls;
}

describe("borrado de averías", () => {
  it("exige las casillas y el nombre del módulo, envía la clave y dice qué ha vuelto", async () => {
    const calls = open("#/centralitas/12", {
      "GET /api/modules/12": withFault,
      "GET /api/operations/12": offered,
      "POST /api/operations/prepare": prepared,
      "POST /api/operations/execute": result,
    });

    await userEvent.click(await screen.findByRole("button", { name: "Borrar averías…" }));
    const dialog = await screen.findByRole("dialog", { name: "Borrar averías de DDE" });
    expect(dialog).toHaveTextContent("sin validar en el coche");
    expect(within(dialog).getByRole("list", { name: "Condiciones comprobadas" })).toHaveTextContent("Se cumple:Motor parado");

    const erase = within(dialog).getByRole("button", { name: "Borrar" });
    expect(erase).toBeDisabled();
    for (const box of within(dialog).getAllByRole("checkbox")) await userEvent.click(box);
    expect(erase).toBeDisabled();
    await userEvent.type(within(dialog).getByRole("textbox", { name: /Escribe DDE/ }), "dde");
    await userEvent.click(erase);

    const outcome = await screen.findByRole("region", { name: "Resultado del borrado" });
    expect(outcome).toHaveTextContent("Borrado y comprobado");
    expect(outcome).toHaveTextContent("4CE0 Filtro de partículas · ha vuelto");
    const sent = calls.find((c) => c.path === "/api/operations/execute")!;
    expect(sent.body).toEqual({ key: "CLAVE1", confirmations: ["ignition", "parked", "charger"], typedName: "dde" });
    expect(sent.headers["X-Client-Id"]).toBe("ventana-1");
    expect(calls.filter((c) => c.path === "/api/operations/execute")).toHaveLength(1);
  });

  it("sin una condición no hay clave: solo se puede cerrar, y se descarta", async () => {
    const calls = open("#/centralitas/12", {
      "GET /api/modules/12": withFault,
      "GET /api/operations/12": offered,
      "POST /api/operations/prepare": {
        ...prepared, key: null, expiresAt: null,
        conditions: [{ id: "engine", text: "Motor en marcha (830 rpm)", met: false }],
      },
      "DELETE /api/operations/current": {},
    });

    await userEvent.click(await screen.findByRole("button", { name: "Borrar averías…" }));
    const dialog = await screen.findByRole("dialog");

    expect(dialog).toHaveTextContent("No se cumple:Motor en marcha");
    expect(within(dialog).queryByRole("button", { name: "Borrar" })).not.toBeInTheDocument();
    expect(within(dialog).queryByRole("checkbox")).not.toBeInTheDocument();
    await userEvent.click(within(dialog).getByRole("button", { name: "Cerrar" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    await waitFor(() => expect(calls.some((c) => c.method === "DELETE" && c.path === "/api/operations/current")).toBe(true));
  });

  it("dice por qué no está disponible y no aparece donde no existe", async () => {
    open("#/centralitas/12", {
      "GET /api/modules/12": withFault,
      "GET /api/operations/12": [{ ...offered[0], available: false, reason: "El coche no está conectado." }],
    });
    expect(await screen.findByText("Borrar averías no está disponible: El coche no está conectado.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Borrar averías…" })).not.toBeInTheDocument();
  });

  it("si no lo ha borrado todo no se presenta como un éxito", async () => {
    open("#/centralitas/12", {
      "GET /api/modules/12": withFault,
      "GET /api/operations/12": offered,
      "GET /api/operations/12/last": {
        id: "a", at: new Date().toISOString(), address: 0x12,
        result: {
          ...result, outcome: "incomplete", message: "La centralita contestó que sí, pero no ha borrado nada.",
          faults: [{ ...result.faults[0], result: "unchanged" }],
        },
      } satisfies LastOperation,
    });

    // Tras recargar la página, el último borrado sigue ahí, abierto por ser reciente.
    const last = (await screen.findByText(/Último borrado/)).closest("details")!;
    expect(last).toHaveAttribute("open");
    expect(last).toHaveTextContent("no lo ha borrado todo");
    expect(last).toHaveTextContent("4CE0 Filtro de partículas · sigue igual que antes");
    expect(last).not.toHaveTextContent("comprobado");
  });

  it("uno antiguo queda plegado, y sin ninguno no se dice nada", async () => {
    open("#/centralitas/12", {
      "GET /api/modules/12": withFault,
      "GET /api/operations/12": [],
      "GET /api/operations/12/last": { id: "a", at: "2026-01-02T10:00:00+00:00", address: 0x12, result } satisfies LastOperation,
    });
    expect((await screen.findByText(/Último borrado/)).closest("details")).not.toHaveAttribute("open");
  });

  it("si se recarga a mitad se ve por dónde va", async () => {
    open("#/centralitas/12", { "GET /api/modules/12": withFault, "GET /api/operations/12": offered });
    await screen.findByRole("button", { name: "Borrar averías…" });

    act(() => handle({ type: "operation.progress", data: { operation: "clear-faults", address: 0x12, step: "Releyendo las averías" } }));

    expect(screen.getByText("Releyendo las averías…")).toBeInTheDocument();
  });

  it("donde no se escribe nunca se explica por qué", async () => {
    const calls = open("#/centralitas/40", {
      "GET /api/modules/40": {
        ...withFault,
        summary: module({ address: 0x40, shortName: "CAS", safetyProtected: true, noWriteReason: "Es el inmovilizador.", state: "faults" }),
      },
      "GET /api/operations/40": [],
    });
    expect(await screen.findByText(/no escribe en este módulo. Es el inmovilizador\./)).toBeInTheDocument();
    await waitFor(() => expect(calls.some((c) => c.path === "/api/operations/40")).toBe(true));
    expect(screen.queryByText(/Borrar averías/)).not.toBeInTheDocument();
  });
});

describe("comprobaciones en el coche", () => {
  const read = { scanId: 7, at: "2026-01-02T10:00:00+00:00", detail: "16 módulos y 8 averías" };
  const nothing: Milestones = {
    vehicle: null, hito2At: null, hito2Passed: false, values: [], firstClear: null, charger: false, simulated: false,
    checks: ["intervalsMatch", "lampTestMatch", "scanMatches", "engineCodesMatch"].map((id) => ({
      id, text: `Comprobación ${id}`, declared: null, evidence: null, missing: "Falta escanear el coche y leer su bastidor.",
    })),
  };
  const ready: Milestones = {
    ...nothing, vehicle: "VIN··········1234",
    checks: nothing.checks.map((c) => (c.id === "engineCodesMatch" ? { ...c, missing: "Falta una avería con código P." } : { ...c, evidence: read, missing: null })),
    values: [
      { name: "IUBAT2", label: "Tensión de la batería", validatedAt: "2026-01-02T10:00:00+00:00" },
      { name: "INMOT", label: "Régimen del motor", validatedAt: null },
    ],
  };
  const routes = (state: Milestones) => ({
    "GET /api/milestones": state,
    "PUT /api/milestones/hito2": { ...state, hito2Passed: true },
    "GET /api/thresholds": [],
    "GET /api/parameters": { sgbd: null, parameters: [] },
  });

  it("sin una lectura guardada no se puede declarar nada, y dice qué falta", async () => {
    open("#/ajustes", routes(nothing));

    const group = await screen.findByRole("group", { name: "Comprobaciones en tu coche" });
    for (const box of within(group).getAllByRole("checkbox", { name: /Comprobación/ })) expect(box).toBeDisabled();
    expect(within(group).getAllByText(/Falta escanear el coche/)).toHaveLength(4);
    expect(within(group).getByRole("button", { name: "Guardar comprobaciones" })).toBeDisabled();
  });

  it("enseña en qué lectura se apoya cada una y habilitar las escrituras pide confirmación", async () => {
    const calls = open("#/ajustes", routes(ready));

    const group = await screen.findByRole("group", { name: "Comprobaciones en tu coche" });
    expect(within(group).getAllByText(/lectura n.º 7.*16 módulos y 8 averías/)).toHaveLength(3);
    expect(within(group).getByRole("checkbox", { name: /engineCodesMatch/ })).toBeDisabled();
    expect(group).toHaveTextContent("Régimen del motor: sin contrastar en este coche");
    expect(group).toHaveTextContent("El primer borrado en este coche se hace, si tiene averías, en un módulo de confort");
    for (const name of [/intervalsMatch/, /lampTestMatch/, /scanMatches/]) {
      await userEvent.click(within(group).getByRole("checkbox", { name }));
    }
    await userEvent.click(within(group).getByRole("button", { name: "Guardar comprobaciones" }));
    expect(calls.some((c) => c.method === "PUT")).toBe(false);

    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Lo he comprobado" }));
    await waitFor(() => expect(calls.find((c) => c.method === "PUT")?.body).toEqual({
      intervalsMatch: true, lampTestMatch: true, scanMatches: true, engineCodesMatch: false,
    }));
  });
});

describe("simulador", () => {
  it("cada interruptor envía solo lo suyo: pulsar los dos seguidos no deshace el primero", async () => {
    const calls = open("#/inicio", {
      "GET /api/simulator": { engineRunning: true, chargerConnected: false },
      "PUT /api/simulator": { engineRunning: false, chargerConnected: true },
    });
    act(() => handle({ type: "session", data: session({ simulated: true }) }));

    await userEvent.click(await screen.findByRole("button", { name: "Parar el motor simulado" }));
    await userEvent.click(screen.getByRole("button", { name: /cargador simulado/ }));

    const sent = calls.filter((c) => c.method === "PUT" && c.path === "/api/simulator").map((c) => c.body);
    expect(sent).toEqual([{ engineRunning: false }, { chargerConnected: true }]);
  });
});

describe("copia de seguridad", () => {
  it("restaurar pide confirmación, envía el fichero tal cual y dice dónde quedó lo anterior", async () => {
    const calls = open("#/ajustes", {
      "GET /api/milestones": {
        vehicle: null, hito2At: null, hito2Passed: false, checks: [], values: [], firstClear: null, charger: false, simulated: false,
      } satisfies Milestones,
      "GET /api/thresholds": [],
      "GET /api/parameters": { sgbd: null, parameters: [] },
      "POST /api/backup/restore": { scans: 2, entries: 3, reminders: 0, recordings: 1, previousCopy: "/datos/antes.sqlite" },
    });
    const card = await screen.findByRole("region", { name: "Copia de seguridad" });
    expect(card).toHaveTextContent("desconecta antes el coche");

    act(() => handle({ type: "session", data: session({ state: "no_cable", wantsConnection: false }) }));
    const file = new File(["SQLite format 3"], "copia.sqlite");
    await userEvent.upload(within(card).getByLabelText("Restaurar una copia…"), file);
    expect(calls.some((c) => c.method === "POST")).toBe(false);
    await userEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Restaurar" }));

    expect(await within(card).findByRole("status")).toHaveTextContent("2 escaneos, 3 entradas del libro");
    expect(card).toHaveTextContent("/datos/antes.sqlite");
    const sent = calls.find((c) => c.path === "/api/backup/restore")!;
    expect(sent.headers["Content-Type"]).toBe("application/octet-stream");
    expect(sent.headers["X-Client-Id"]).toBe("ventana-1");
  });
});
