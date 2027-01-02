import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { act } from "react";
import { describe, expect, it, vi } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import type { ModuleDetail } from "../api/types";
import { FaultCard } from "../components/FaultCard";
import { pointsSince } from "../state/history";
import { getStore, update } from "../state/store";
import {
  appState, book, catalog, e90, entry, f31, fault, filter, inventory, module, rapid, sample, service, vehicle,
} from "./fixtures";
import { answer, fakeService } from "./server";

// En las pruebas no hay lienzo donde pintar las gráficas.
vi.mock("../components/live/TimeCharts", () => ({ default: () => <p>gráficas</p> }));

const hello = (controller = true, car = e90, change = {}) =>
  act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller, state: appState(change, car) } }));

const HOME = {
  "GET /api/modules": inventory([module()]),
  "GET /api/vehicle": vehicle,
  "GET /api/service": service,
  "GET /api/maintenance": book,
  "GET /api/filter": filter,
};

const picker = () => screen.getByRole("group", { name: "Coche" });

describe("elegir el coche", () => {
  it("se ve cuál es y se pide el otro al servicio", async () => {
    const calls = fakeService({ ...HOME, "PUT /api/car": f31 });
    render(<App />);
    hello();

    expect(within(picker()).getByRole("button", { name: "320d E90" })).toHaveAttribute("aria-pressed", "true");
    expect(document.title).toBe("OBD CarScan · 320d E90");
    const other = within(picker()).getByRole("button", { name: "318d F31" });
    expect(other).toHaveAttribute("aria-pressed", "false");

    await userEvent.click(other);

    expect(calls.find((c) => c.path === "/api/car")).toMatchObject({ method: "PUT", body: { id: "f31" } });
    // Manda el servicio: hasta que no lo dice, no se cambia nada.
    expect(within(picker()).getByRole("button", { name: "320d E90" })).toHaveAttribute("aria-pressed", "true");
    act(() => handle({ type: "car", data: { car: f31, recognized: false } }));
    expect(within(picker()).getByRole("button", { name: "318d F31" })).toHaveAttribute("aria-pressed", "true");
    expect(document.title).toBe("OBD CarScan · 318d F31");
    expect(screen.queryByText(/El coche conectado es/)).toBeNull();
  });

  it("volver a pulsar el que está no pide nada, y mirando no se puede cambiar", async () => {
    const calls = fakeService(HOME);
    render(<App />);
    hello();
    await userEvent.click(within(picker()).getByRole("button", { name: "320d E90" }));
    expect(calls.some((c) => c.path === "/api/car")).toBe(false);

    hello(false);
    expect(within(picker()).getByRole("button", { name: "318d F31" })).toBeDisabled();
  });

  it("si no se puede ahora, se dice por qué", async () => {
    fakeService({ ...HOME, "PUT /api/car": () => answer({ error: "Detén antes la grabación." }, 409) });
    render(<App />);
    hello();

    await userEvent.click(within(picker()).getByRole("button", { name: "318d F31" }));

    expect(await screen.findByText("Detén antes la grabación.")).toBeInTheDocument();
    expect(within(picker()).getByRole("button", { name: "318d F31" })).toBeEnabled();
  });

  it("si al conectar contesta el otro, se avisa, se olvida lo que se veía en vivo y se piden sus datos", async () => {
    const calls = fakeService(HOME);
    render(<App />);
    hello();
    act(() => {
      handle({ type: "telemetry", data: sample({ INMOT: 830 }) });
      update((s) => ({ liveView: { ...s.liveView, custom: ["INMOT"], charted: { INMOT: 1 } } }));
    });
    await screen.findByText("187.654 km");
    const before = calls.filter((c) => c.path === "/api/vehicle").length;

    act(() => handle({ type: "car", data: { car: f31, recognized: true } }));

    expect(screen.getByText("El coche conectado es el BMW 318d F31: se muestran sus datos.")).toBeInTheDocument();
    expect(getStore().sample).toBeNull();
    expect(getStore().liveView).toMatchObject({ custom: null, charted: null });
    expect(pointsSince(0)).toHaveLength(0);
    await waitFor(() => expect(calls.filter((c) => c.path === "/api/vehicle").length).toBeGreaterThan(before));
    expect(screen.getByRole("region", { name: "Vehículo" })).toHaveTextContent("BMW 318d F31 · Touring, 2015");
  });

  it("al cambiar de coche en En vivo no se le piden al nuevo los valores del anterior", async () => {
    let engine = { ...catalog() };
    const mine = { custom: false, panels: [{ name: "Motor", parameters: ["INMOT", "IPLAD"] }] };
    let shown = mine;
    window.location.hash = "#/vivo";
    const calls = fakeService({
      ...HOME, "GET /api/parameters": () => answer(engine), "GET /api/panels": () => answer(shown), "GET /api/thresholds": [],
      "PUT /api/telemetry": null, "DELETE /api/telemetry": null,
    });
    const asked = () => calls.filter((c) => c.path === "/api/telemetry").map((c) => (c.body as { parameters: string[] } | undefined)?.parameters.join() ?? c.method);
    render(<App />);
    hello();
    await waitFor(() => expect(asked()).toContain("INMOT,IPLAD"));
    const before = asked().length;

    engine = { ...engine, available: false, parameters: [] };
    shown = { custom: false, panels: [{ name: "Motor", parameters: ["PID_0C"] }] };
    // Llegan todos seguidos, antes de que la pantalla se entere del primero.
    act(() => {
      handle({ type: "car", data: { car: rapid, recognized: false } });
      handle({ type: "session", data: { ...appState().session, state: "no_cable", modules: [] } });
      handle({ type: "session", data: { ...appState().session, modules: [] } });
    });
    await waitFor(() => expect(asked().slice(before)).toContain("DELETE"));

    engine = { ...engine, available: true, parameters: [entry("PID_0C", "rpm", "Régimen del motor")] };
    act(() => handle({ type: "session", data: { ...appState().session, modules: [0x01] } }));
    await waitFor(() => expect(asked()).toContain("PID_0C"));
    expect(asked().slice(before).filter((a) => a.includes("INMOT"))).toEqual([]);
  });

  it("una grabación dice de qué coche es, aunque se esté viendo otro", async () => {
    window.location.hash = "#/vivo/grabacion/3";
    const summary = {
      id: 3, name: "Ralentí", startedAt: "2027-01-02T10:00:00+00:00", stoppedAt: "2027-01-02T10:00:10+00:00", durationMs: 10_000,
      samples: 90, channels: 1, markers: 0, sgbd: "obd2",
    };
    fakeService({
      "GET /api/recordings/3": { summary, car: rapid, channels: [{ parameter: "PID_0C", unit: "rpm", label: "Régimen del motor" }], markers: [] },
      "GET /api/recordings/3/data?points=3000": { t: [0], series: [[760]], stats: [{ minimum: 760, average: 760, maximum: 760, samples: 90 }] },
      "GET /api/parameters": catalog(),
    });
    render(<App />);
    hello();

    expect(await screen.findByText(/^Škoda Rapid 1\.2 TSI · .* 90 lecturas$/)).toBeInTheDocument();
  });

  it("desconectar a propósito no se cuenta como una pérdida", () => {
    fakeService(HOME);
    render(<App />);
    hello();
    act(() => handle({ type: "session", data: { ...appState().session, state: "no_cable", wantsConnection: false } }));
    expect(screen.getByText("Desconectado del coche.")).toBeInTheDocument();

    hello();
    act(() => handle({ type: "session", data: { ...appState().session, state: "car_silent", problem: "Sin respuesta." } }));
    expect(screen.getByText("Se ha perdido la conexión con el coche. Sin respuesta.")).toBeInTheDocument();
  });
});

describe("lo que cambia en un serie F", () => {
  it("de los intervalos se dice que no se leen, y por qué", async () => {
    window.location.hash = "#/mantenimiento";
    fakeService({ ...HOME, "GET /api/service": { items: [], sources: [], unsupported: "La aplicación no los lee: el formato es otro." } });
    render(<App />);
    hello(true, f31);

    expect(await screen.findByText("La aplicación no los lee: el formato es otro.")).toBeInTheDocument();
    expect(screen.queryByText(/Lo que guardan las centralitas/)).toBeNull();
    act(() => { window.location.hash = "#/"; window.dispatchEvent(new HashChangeEvent("hashchange")); });
    expect(await screen.findByText(/En este coche la aplicación no los lee/)).toBeInTheDocument();
    expect(screen.queryByText(/Sin intervalos: escanea el coche/)).toBeNull();
  });

  it("una centralita solo dice su variante: lo que no da no se rellena", async () => {
    const detail: ModuleDetail = {
      summary: module({ address: 0x72, shortName: "REM", name: "Electrónica trasera", sgbd: "rem_20", partNumber: null }),
      identification: {
        partNumber: null, hardwareVersion: null, codingIndex: null, variantIndex: 0x0f16c0, family: null, productionDate: null,
        supplier: null, softwareVersions: [],
      },
      supplier: null, rawIdentification: "62F1500F16C0", faultsStatus: "ok", faultsProblem: null, faults: [], infoStatus: "ok", info: [],
    };
    window.location.hash = "#/centralitas/72";
    fakeService({ "GET /api/modules/72": detail });
    render(<App />);
    hello(true, f31);

    const card = await screen.findByRole("region", { name: "Identificación" });
    expect(card).toHaveTextContent("rem_20");
    expect(card).toHaveTextContent("0F16C0");
    expect(card).not.toHaveTextContent("null");
    expect(card).not.toHaveTextContent("Número de pieza");
  });

  it("una avería dice lo que pide BMW y si mandó más de lo que se sabe leer", () => {
    render(<FaultCard open fault={fault({
      code: 0x242000, codeHex: "242000", urgency: 2, records: [{ mileageKm: null, values: [], incomplete: true }],
    })} />);

    expect(screen.getByText(/Lo que pide BMW/)).toHaveTextContent("revisarla en la próxima parada");
    expect(screen.getByText("Mandó más datos, que las tablas de BMW no describen.")).toBeInTheDocument();
    expect(screen.getAllByText("no disponible").length).toBeGreaterThan(0);
  });

  it("solo se habla del código P en el coche cuyas centralitas lo dan", () => {
    const { unmount } = render(<FaultCard open fault={fault()} />);
    expect(screen.getByText("Código P")).toBeInTheDocument();
    unmount();

    render(<FaultCard open fault={fault({ code: 0x242000, codeHex: "242000" })} />);
    expect(screen.queryByText("Código P")).toBeNull();
  });

  it("en Ajustes no hay nada que declarar, solo valores que contrastar", async () => {
    window.location.hash = "#/ajustes";
    fakeService({
      "GET /api/milestones": {
        vehicle: "··········0002", hito2At: null, hito2Passed: false, checks: [],
        values: [{ name: "IUBAT2", label: "Tensión de la batería", validatedAt: null }], firstClear: null, charger: false, simulated: false,
      },
      "GET /api/thresholds": [],
    });
    render(<App />);
    hello(true, f31);

    const group = await screen.findByRole("group", { name: "Comprobaciones en tu coche" });
    expect(group).toHaveTextContent("solo hay que contrastar los valores en vivo");
    expect(group).toHaveTextContent("Tensión de la batería: sin contrastar en este coche");
    expect(within(group).queryByRole("button", { name: "Guardar comprobaciones" })).toBeNull();
    expect(within(group).queryAllByRole("checkbox")).toHaveLength(0);
  });
});
