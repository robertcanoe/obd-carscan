import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { act } from "react";
import { describe, expect, it, vi } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import { search } from "../components/live/search";
import { appState, catalog, inventory, module, panels, sample, session } from "./fixtures";
import { fakeService } from "./server";

// uPlot necesita un lienzo que jsdom no tiene: las gráficas se prueban en el navegador (e2e).
vi.mock("../components/live/TimeCharts", () => ({ default: () => <p>gráficas</p> }));

function hello(controller = true, change = {}) {
  act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller, state: appState(change) } }));
}

const LIVE = {
  "GET /api/parameters": catalog(),
  "GET /api/panels": panels,
  "GET /api/thresholds": [{ parameter: "INMOT", minimum: null, maximum: 3000 }],
  "PUT /api/telemetry": { parameters: ["INMOT", "IPLAD"] },
  "DELETE /api/telemetry": {},
};

describe("en vivo (fase 3)", () => {
  it("pide lo del panel y enseña las cifras con unidad, «sin validar», los límites y los huecos", async () => {
    window.location.hash = "#/vivo";
    const calls = fakeService(LIVE);
    render(<App />);
    hello();

    await screen.findByText("Régimen del motor");
    await waitFor(() => expect(calls.find((c) => c.method === "PUT" && c.path === "/api/telemetry")?.body)
      .toEqual({ parameters: ["INMOT", "IPLAD"] }));
    expect(screen.getByText("Esperando la primera lectura…")).toBeInTheDocument();

    act(() => handle({ type: "telemetry", data: sample({ INMOT: 3200 }) }));

    expect(await screen.findByText("Frecuencia medida: 8,3 lecturas por segundo.")).toBeInTheDocument();
    const rpm = screen.getByText("Régimen del motor").closest("li")!;
    await waitFor(() => expect(rpm).toHaveTextContent("3200rpm"));
    expect(rpm).toHaveTextContent("por encima de 3000");
    expect(rpm).toHaveTextContent("sin validar");
    const boost = screen.getByText("Presión de carga").closest("li")!;
    expect(boost).toHaveTextContent("—");
    expect(boost).toHaveTextContent("sin datos");
    expect(boost).not.toHaveTextContent("0hPa");
  });

  it("sin DDE identificada dice por qué y no pide nada", async () => {
    window.location.hash = "#/vivo";
    const calls = fakeService({
      ...LIVE,
      "GET /api/parameters": { available: false, problem: "La DDE no está identificada.", sgbd: null, parameters: [] },
    });
    render(<App />);
    hello();

    expect(await screen.findByText(/La DDE no está identificada\./)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Grabar" })).toBeNull();
    expect(calls.filter((c) => c.path === "/api/telemetry" && c.method === "PUT")).toHaveLength(0);
  });

  it("con el coche en marcha solo se muestra y se marca (8.7)", async () => {
    const calls = fakeService({
      ...LIVE,
      "GET /api/modules": inventory([module()]),
      "POST /api/recordings": { id: 1 },
      "POST /api/recordings/current/markers": {},
    });
    render(<App />);
    hello(true, { moving: true, speed: 50, simulated: true });

    expect(await screen.findByRole("heading", { name: "Modo conducción" })).toBeInTheDocument();
    expect(screen.getByText(/MODO SIMULADOR/)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Averías" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Escanear" })).toBeNull();
    expect(screen.queryByRole("button", { name: /Salir del modo conducción/ })).toBeNull();

    await screen.findByText("Régimen del motor");
    await userEvent.click(screen.getByRole("button", { name: "Marcar un momento" }));
    await waitFor(() => expect(calls.some((c) => c.path === "/api/recordings/current/markers")).toBe(true));
    expect(calls.find((c) => c.method === "POST" && c.path === "/api/recordings")?.body)
      .toEqual({ name: null, parameters: ["INMOT", "IPLAD"] });

    // Al parar aguanta unos segundos; el acompañante puede salir a mano.
    act(() => handle({ type: "session", data: session({ moving: false }) }));
    await userEvent.click(await screen.findByRole("button", { name: "Salir del modo conducción" }));
    expect(await screen.findByRole("link", { name: "Averías" })).toBeInTheDocument();
  });

  it("borrar una grabación pide confirmación", async () => {
    window.location.hash = "#/vivo/grabaciones";
    const calls = fakeService({
      "GET /api/recordings": [{
        id: 7, name: "Subida al puerto", startedAt: "2026-01-02T10:00:00+00:00", stoppedAt: "2026-01-02T10:12:00+00:00",
        durationMs: 720_000, samples: 6000, channels: 3, markers: 2, sgbd: "prueba",
      }],
      "DELETE /api/recordings/7": {},
    });
    render(<App />);
    hello();

    expect(await screen.findByText(/12:00 · 3 parámetros · 2 marcas/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Borrar" }));
    const dialog = screen.getByRole("dialog", { name: "Borrar la grabación" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Cancelar" }));
    expect(calls.some((c) => c.path === "/api/recordings/7")).toBe(false);

    await userEvent.click(screen.getByRole("button", { name: "Borrar" }));
    await userEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Borrar" }));
    await waitFor(() => expect(calls.some((c) => c.method === "DELETE" && c.path === "/api/recordings/7")).toBe(true));
  });

  it("los límites los pone el usuario, con coma decimal", async () => {
    window.location.hash = "#/ajustes";
    const calls = fakeService({ ...LIVE, "GET /api/thresholds": [], "PUT /api/thresholds": [] });
    render(<App />);
    hello();

    expect(await screen.findByText("No hay ninguno.")).toBeInTheDocument();
    await userEvent.type(await screen.findByRole("searchbox", { name: "Parámetro" }), "itoel");
    await userEvent.click(screen.getByRole("button", { name: /ITOEL/ }));
    await userEvent.type(screen.getByRole("textbox", { name: "Máximo" }), "118,5");
    await userEvent.click(screen.getByRole("button", { name: "Añadir" }));

    await waitFor(() => expect(calls.find((c) => c.method === "PUT" && c.path === "/api/thresholds")?.body)
      .toEqual({ thresholds: [{ parameter: "ITOEL", minimum: null, maximum: 118.5 }] }));
  });
});

describe("buscar un parámetro", () => {
  const entry = (name: string, label: string | null, original: string | null = null) => ({
    name, label, original, id: 1, unit: null, note: null, validatedAt: null, digits: 0,
  });
  const all = [
    entry("Exh_tAdapTPFltUs", "Temperatura ajustada antes del filtro de partículas"),
    entry("ITAVO", "Temperatura de escape antes del catalizador"),
    entry("OBD_PID05_CEngDsT_tSens", "Temperatura del refrigerante", "Kühlmitteltemperatur"),
    entry("TrbCh_rSens", "Posición del actuador del turbo, linealizada"),
    entry("IPLAD", "Presión de sobrealimentación (real)"),
    entry("PCR_pDesBas_mp", "Consigna base de presión del turbo"),
    entry("Gbx_dNPos", null),
  ];
  const names = (query: string) => search(all, query).map((e) => e.name);

  it("encuentra todas las palabras en cualquier orden, sin acentos ni mayúsculas", () => {
    expect(names("turbo PRESION")).toEqual(["PCR_pDesBas_mp"]);
    expect(names("partículas temperatura")).toEqual(["Exh_tAdapTPFltUs"]);
    expect(names("turbo aceite")).toEqual([]);
  });

  it("pone delante los que empiezan igual y son más cortos, y sabe buscar por el nombre técnico o el original", () => {
    expect(names("temperatura")).toEqual(["OBD_PID05_CEngDsT_tSens", "ITAVO", "Exh_tAdapTPFltUs"]);
    expect(names("presion")).toEqual(["IPLAD", "PCR_pDesBas_mp"]);
    expect(names("kuhlmittel")).toEqual(["OBD_PID05_CEngDsT_tSens"]);
    expect(names("gbx_")).toEqual(["Gbx_dNPos"]);
  });

  it("con signos o muy poco texto no falla ni enseña todo", () => {
    expect(names("(real)")).toEqual(["IPLAD"]);
    expect(names("[")).toEqual([]);
    expect(names(" t ")).toEqual([]);
  });
});
