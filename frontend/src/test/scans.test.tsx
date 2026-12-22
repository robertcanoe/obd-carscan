import { act, render, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import App from "../App";
import { download } from "../api/client";
import { handle } from "../api/live";
import type { Diff, ScanSummary } from "../api/types";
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
