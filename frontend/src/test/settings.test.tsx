import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { act } from "react";
import { describe, expect, it } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import type { Milestones, ModuleDetail } from "../api/types";
import { appState, fault, module, session } from "./fixtures";
import { fakeService, type Call } from "./server";

const nothing: Milestones = {
  vehicle: null, hito2At: null, hito2Passed: false, values: [], firstClear: null, charger: false, simulated: false,
  checks: ["intervalsMatch", "lampTestMatch", "scanMatches", "engineCodesMatch"].map((id) => ({
    id, text: `Comprobación ${id}`, declared: null, evidence: null, missing: "Falta escanear el coche y leer su bastidor.",
  })),
};

function open(path: string, routes: Record<string, unknown>): Call[] {
  window.location.hash = path;
  window.sessionStorage.setItem("obdcs.key", "clave");
  const calls = fakeService(routes);
  render(<App />);
  act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller: true, state: appState() } }));
  return calls;
}

describe("solo lectura", () => {
  /** Un servicio que, por error o a propósito, ofreciera borrar. */
  const offering = {
    "GET /api/operations/12": [{ id: "clear-faults", title: "Borrar averías", class: 2, available: true, reason: null }],
    "GET /api/modules/12": {
      summary: module({ state: "faults", faultCount: 1 }), identification: null, supplier: null, rawIdentification: null, faultsStatus: "ok",
      faultsProblem: null, faults: [fault()], infoStatus: "ok", info: null,
    } satisfies ModuleDetail,
  };

  it("la ficha de una centralita con averías no tiene forma de borrarlas, ni aunque el servicio lo ofreciera", async () => {
    const calls = open("#/centralitas/12", offering);

    expect(await screen.findByRole("heading", { name: /DDE/ })).toBeInTheDocument();
    expect(screen.queryByText(/borrar/i)).toBeNull();
    expect(calls.some((c) => c.path.includes("operations"))).toBe(false);
  });

  it("se dice en la cabecera y se explica en Ajustes", async () => {
    open("#/ajustes", { "GET /api/milestones": nothing, "GET /api/thresholds": [], "GET /api/parameters": { sgbd: null, parameters: [] } });

    expect(screen.getByRole("banner")).toHaveTextContent("Solo lectura");
    const card = await screen.findByRole("region", { name: "Solo lectura" });
    expect(card).toHaveTextContent("No puede borrar averías");
    expect(within(card).queryAllByRole("button")).toHaveLength(0);
    expect(within(card).queryAllByRole("checkbox")).toHaveLength(0);
  });
});

describe("comprobaciones en el coche", () => {
  const read = { scanId: 7, at: "2026-01-02T10:00:00+00:00", detail: "16 módulos y 8 averías" };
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

  it("enseña en qué lectura se apoya cada una, se guarda sin más y no promete ninguna escritura", async () => {
    const calls = open("#/ajustes", routes(ready));

    const group = await screen.findByRole("group", { name: "Comprobaciones en tu coche" });
    expect(within(group).getAllByText(/lectura n.º 7.*16 módulos y 8 averías/)).toHaveLength(3);
    expect(within(group).getByRole("checkbox", { name: /engineCodesMatch/ })).toBeDisabled();
    expect(group).toHaveTextContent("Régimen del motor: sin contrastar en este coche");
    expect(group).toHaveTextContent("No habilitan ninguna escritura");
    expect(group).not.toHaveTextContent(/cargador|borrado/);
    for (const name of [/intervalsMatch/, /lampTestMatch/, /scanMatches/]) {
      await userEvent.click(within(group).getByRole("checkbox", { name }));
    }
    await userEvent.click(within(group).getByRole("button", { name: "Guardar comprobaciones" }));

    await waitFor(() => expect(calls.find((c) => c.method === "PUT")?.body).toEqual({
      intervalsMatch: true, lampTestMatch: true, scanMatches: true, engineCodesMatch: false,
    }));
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("dice cuántas faltan para dar la lectura por comprobada", async () => {
    const some = ready.checks.map((c) => (c.id === "scanMatches" ? { ...c, declared: read } : c));
    open("#/ajustes", routes({ ...ready, checks: some, hito2At: "2026-01-02T10:00:00+00:00" }));

    expect(await screen.findByText(/Hechas 1 de las 3/)).toBeInTheDocument();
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

describe("cerrar la aplicación", () => {
  it("pide confirmación, cierra el programa y no intenta volver a conectar", async () => {
    const calls = open("#/ajustes", { "GET /api/milestones": nothing, "GET /api/thresholds": [], "POST /api/shutdown": null });

    await userEvent.click(await screen.findByRole("button", { name: "Cerrar OBD CarScan" }));
    expect(calls.some((c) => c.path === "/api/shutdown")).toBe(false);
    await userEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Cerrar" }));

    expect(await screen.findByRole("heading", { name: "OBD CarScan se ha cerrado" })).toBeInTheDocument();
    expect(calls.filter((c) => c.path === "/api/shutdown")).toHaveLength(1);
  });

  it("si lo cierra otra ventana, esta también lo dice", async () => {
    open("#/inicio", {});
    act(() => handle({ type: "closing", data: {} }));

    expect(await screen.findByRole("heading", { name: "OBD CarScan se ha cerrado" })).toBeInTheDocument();
  });
});

describe("copia de seguridad", () => {
  const status = { folder: "/datos/obd", lastCopyAt: null, scansSince: 2, entriesSince: 1, automatic: [] };

  it("avisa de lo que solo está en este ordenador", async () => {
    open("#/ajustes", { "GET /api/backup/status": status });

    const card = await screen.findByRole("region", { name: "Copia de seguridad" });
    expect(await within(card).findByText(/no has descargado ninguna copia\. Solo en este ordenador: 2 escaneos y 1 entrada del libro\./)).toBeInTheDocument();
    expect(card).toHaveTextContent("/datos/obd");
  });

  it("dice cuándo fue la última y enseña las que ha guardado sola", async () => {
    open("#/ajustes", {
      "GET /api/backup/status": {
        ...status, lastCopyAt: "2026-01-02T10:00:00+00:00", scansSince: 0, entriesSince: 0,
        automatic: [{ name: "antes-de-actualizar-v4.sqlite", at: "2026-01-01T10:00:00+00:00", bytes: 2_500_000 }],
      },
    });

    const card = await screen.findByRole("region", { name: "Copia de seguridad" });
    expect(await within(card).findByText(/No hay nada nuevo desde entonces/)).toBeInTheDocument();
    expect(card).toHaveTextContent("antes-de-actualizar-v4.sqlite · 1/1");
    expect(card).toHaveTextContent("2,5 MB");
  });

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
