import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import App from "../App";
import { download } from "../api/client";
import { handle } from "../api/live";
import type { Diff, ScanSummary } from "../api/types";
import { day, when } from "../lib/format";
import { update } from "../state/store";
import { appState, inventory, module } from "./fixtures";
import { fakeService } from "./server";

function scan(id: number, change: Partial<ScanSummary> = {}): ScanSummary {
  return { ...inventory([module()]).lastScan!, id, startedAt: `2026-01-0${id}T10:00:00+00:00`, ...change };
}

function open(scans: ScanSummary[], routes: Record<string, unknown> = {}) {
  window.location.hash = "#/averias";
  const calls = fakeService({
    "GET /api/faults": [], "GET /api/modules": inventory([module()]), "GET /api/rules/severity": [], "GET /api/scans": scans, ...routes,
  });
  render(<App />);
  act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller: true, state: appState() } }));
  return calls;
}

const diff: Diff = {
  from: 1, to: 3, fromAt: "2026-01-01T10:00:00+00:00", toAt: "2026-01-03T10:00:00+00:00", problem: null, modules: [],
};

describe("escaneos guardados", () => {
  it("con más de un coche se dice de cuál es cada uno, y se compara con el anterior del mismo", async () => {
    const calls = open(
      [scan(3), scan(2, { vehicleId: 2, vinMasked: null }), scan(1)],
      { "GET /api/scans/1/diff/3": diff });

    const table = await screen.findByRole("table");
    expect(within(table).getAllByText(/coche 1234/)).toHaveLength(2);
    expect(within(table).getByText(/sin bastidor, n.º 2/)).toBeInTheDocument();
    await waitFor(() => expect(calls.some((c) => c.path === "/api/scans/1/diff/3")).toBe(true));
  });

  it("dos coches no se comparan", async () => {
    open([scan(2), scan(1)], { "GET /api/scans/1/diff/2": { ...diff, to: 2, problem: "Son lecturas de dos coches distintos: no se comparan." } });

    expect(await screen.findByText(/dos coches distintos/)).toBeInTheDocument();
    expect(screen.queryByTestId("comparacion")).toBeNull();
  });

  it("la batería baja de un escaneo se ve en la lista", async () => {
    open([scan(1, { voltage: 11.3 })]);

    expect(await screen.findByRole("cell", { name: "11,3 V · baja" })).toBeInTheDocument();
  });
});

describe("muchos escaneos", () => {
  it("se ven los últimos y los demás a petición", async () => {
    open(Array.from({ length: 30 }, (_, i) => scan(1, { id: 30 - i })), { "GET /api/scans/29/diff/30": diff });

    const table = await screen.findByRole("table");
    expect(within(table).getAllByRole("row")).toHaveLength(13);
    await userEvent.click(screen.getByRole("button", { name: "Ver los 30" }));
    expect(within(table).getAllByRole("row")).toHaveLength(31);
    expect(screen.queryByRole("button", { name: /Ver los/ })).toBeNull();
  });

  it("los de otro año dicen de cuál son", () => {
    const now = new Date("2026-12-22T18:00:00");
    expect(when("2026-12-22T10:05:00", now)).toBe("hoy 10:05");
    expect(when("2026-12-21T10:05:00", now)).toBe("ayer 10:05");
    expect(when("2026-03-04T10:05:00", now)).toBe("4/3, 10:05");
    expect(when("2025-03-04T10:05:00", now)).toBe("4/3/25, 10:05");
    expect(day("2026-03-04T10:05:00", now)).toBe("4 mar");
    expect(day("2025-03-04T10:05:00", now)).toBe("4 mar 2025");
  });
});

describe("la primera vez", () => {
  const home = (scanned: boolean, simulated = false) => {
    window.location.hash = "#/";
    fakeService({ "GET /api/modules": inventory([module()], scanned) });
    render(<App />);
    act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller: true, state: appState({ simulated }) } }));
  };

  it("la portada dice por dónde empezar", async () => {
    home(false);
    const guide = await screen.findByRole("region", { name: "Para empezar" });
    expect(within(guide).getByRole("link", { name: "la primera conexión con el coche" })).toHaveAttribute("href", "#/ayuda/primera-conexion");
  });

  it.each([[true, false], [false, true]])("con un escaneo (%s) o en el simulador (%s) ya no", async (scanned, simulated) => {
    home(scanned, simulated);
    await screen.findByRole("region", { name: "Último escaneo" });
    expect(screen.queryByRole("region", { name: "Para empezar" })).toBeNull();
  });
});

describe("notas e informes de los escaneos", () => {
  it("una nota se escribe, se guarda y sirve para elegir qué comparar", async () => {
    const calls = open(
      [scan(3, { note: "después" }), scan(1)],
      { "GET /api/scans/1/diff/3": diff, "PUT /api/scans/1/note": null });

    await userEvent.click(await screen.findByRole("button", { name: /Añadir nota al escaneo de 1\/1/ }));
    await userEvent.type(screen.getByRole("textbox", { name: /Nota del escaneo de 1\/1/ }), "antes de la EGR{Enter}");

    await waitFor(() => expect(calls.find((c) => c.method === "PUT")).toMatchObject({ path: "/api/scans/1/note", body: { note: "antes de la EGR" } }));
    expect(screen.queryByRole("textbox", { name: /Nota del escaneo/ })).toBeNull();
    expect(within(screen.getByRole("combobox", { name: "Después" })).getByRole("option", { name: /^después · / })).toBeInTheDocument();
  });

  it("con Escape no se guarda nada, y sin el control no se puede escribir", async () => {
    const calls = open([scan(1, { note: "la mía" })]);
    await userEvent.click(await screen.findByRole("button", { name: /Cambiar la nota/ }));
    await userEvent.type(screen.getByRole("textbox"), " cambiada{Escape}");
    expect(screen.getByText("la mía")).toBeInTheDocument();
    expect(calls.some((c) => c.method === "PUT")).toBe(false);

    act(() => handle({ type: "control", data: { controller: false } }));
    expect(screen.getByText("la mía")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /nota/ })).toBeNull();
  });

  it("se descargan las averías en CSV y la comparación que se está viendo", async () => {
    vi.stubGlobal("URL", { createObjectURL: () => "blob:x", revokeObjectURL: () => undefined });
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => undefined);
    const calls = open([scan(3), scan(1)], { "GET /api/scans/1/diff/3": diff, "GET /api/scans/3/csv": "x", "GET /api/scans/1/diff/3/report": "x" });

    await userEvent.click(await screen.findByRole("button", { name: /en CSV las averías del escaneo de 3\/1/ }));
    await userEvent.click(screen.getByRole("button", { name: "Descargar la comparación" }));

    await waitFor(() => expect(calls.map((c) => c.path)).toEqual(expect.arrayContaining(["/api/scans/3/csv", "/api/scans/1/diff/3/report"])));
    vi.restoreAllMocks();
  });
});

describe("ficheros del simulador", () => {
  it.each([[true, "SIMULADO-registro.json"], [false, "registro.json"]])("simulado %s: se llama %s", async (simulated, name) => {
    fakeService({ "GET /api/audit/export": {} });
    act(() => update({ app: appState({ simulated }) }));
    vi.stubGlobal("URL", { createObjectURL: () => "blob:x", revokeObjectURL: () => undefined });
    const clicked: string[] = [];
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      clicked.push(this.download);
    });

    await download("/api/audit/export", "registro.json");

    expect(clicked).toEqual([name]);
    vi.restoreAllMocks();
  });
});
