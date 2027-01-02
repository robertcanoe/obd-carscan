import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import type { Fault, ModuleDetail, PortInfo, Session, StoredCableCheck } from "../api/types";
import { appState, book, catalog, entry, fault, filter, inventory, module, panels, rapid, sample, service, vehicle } from "./fixtures";
import { fakeService } from "./server";

const engine = module({ address: 0x01, shortName: "Motor", name: "Electrónica del motor", sgbd: "obd2", partNumber: "9X0907010A" });

const HOME = {
  "GET /api/modules": inventory([engine]),
  "GET /api/vehicle": { ...vehicle, odometerKm: null, odometerAt: null, engineSgbd: "obd2", enginePartNumber: "9X0907010A", engineProductionDate: null },
  "GET /api/service": { ...service, items: [], sources: [], unsupported: "El fabricante no publica dónde los guarda." },
  "GET /api/maintenance": book,
  "GET /api/filter": filter,
};

function open(path: string, routes: Record<string, unknown> = {}, change: Partial<Session> = {}) {
  window.location.hash = path;
  const calls = fakeService({ ...HOME, ...routes });
  render(<App />);
  act(() => handle({
    type: "hello", data: { clientId: "ventana-1", controller: true, state: appState({ modules: [0x01, 0x09], ...change }, rapid) },
  }));
  return calls;
}

const engineFault = (change: Partial<Fault> = {}) => fault({
  code: 0x0171, codeHex: "P0171", title: "Mezcla demasiado pobre (banco 1)", original: null, symptom: null,
  translation: { text: "Mezcla demasiado pobre (banco 1)", review: "automatic" },
  status: { raw: 0x0e, presence: "active", testNotCompleted: false, warningLamp: true, present: true, permanent: true }, ...change,
});

const obdLink: PortInfo = {
  path: "/dev/ttyUSB0", stablePath: "/dev/serial/by-id/usb-OBDLink-if00", bestPath: "/dev/serial/by-id/usb-OBDLink-if00", chip: "OBDLink",
  usbId: "0403:6015", revision: "10.00", product: "ScanTool.net LLC OBDLink EX", serial: "PRUEBA", driver: "ftdi_sio", latencyMs: 1,
  accessible: true, users: [], advice: [], saysFtdi: true, saysObdLink: true,
};

const kdcan: PortInfo = { ...obdLink, product: "FTDI FT232R USB UART", usbId: "0403:6001", chip: "FT232R", saysObdLink: false };

describe("el Škoda en la interfaz", () => {
  it("en Inicio no hay nada de BMW ni de un diésel", async () => {
    open("#/");

    expect(await screen.findByText("Este coche no da el kilometraje")).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Vehículo" })).toHaveTextContent("Škoda Rapid 1.2 TSI · Cinco puertas, 2017");
    expect(screen.getByRole("region", { name: "Vehículo" })).toHaveTextContent("Motor · pieza 9X0907010A");
    expect(screen.queryByText("Filtro de partículas")).toBeNull();
    expect(screen.getByRole("main").textContent).not.toMatch(/BMW|DDE/);
    expect(screen.getByRole("banner")).toHaveTextContent("Conectado · motor, 1 más");
  });

  it("los pasos de Conexión son los de su adaptador, y empiezan en él", async () => {
    const calls = open("#/conexion", {
      "GET /api/ports": { system: [], ports: [obdLink] }, "GET /api/cable-checks": [], "POST /api/session/connect": {},
      "GET /api/connection/repeated": { equal: 0, needed: 3, scans: [], differences: [], compared: null },
    }, {
      state: "no_cable", wantsConnection: false, port: null,
      adapter: { name: "OBDLink EX r2.7.1", firmware: "STN2232 v5.12.4", serial: "223230440701", warning: "El fabricante reconoce un fallo." },
    });

    const steps = () => screen.getAllByRole("listitem").map((li) => li.textContent ?? "").filter((t) => /^(Hecho|Pendiente): /.test(t));
    await waitFor(() => expect(steps()[0]).toMatch(/^Hecho: 1\. Adaptador OBD en un USB/));
    expect(steps()[1]).toMatch(/^Pendiente: 2\. Adaptador en el coche/);
    expect(steps()[2]).toMatch(/3\. Comprobación del adaptador/);
    expect(steps()).toHaveLength(5);
    expect(screen.queryByText(/Datos de BMW/)).toBeNull();
    expect(screen.queryByText(/Ficheros de BMW/)).toBeNull();
    expect(screen.getByText(/Adaptador: OBDLink EX r2\.7\.1 · STN2232 v5\.12\.4/)).toBeInTheDocument();
    expect(screen.getByText("El fabricante reconoce un fallo.")).toBeInTheDocument();
    expect(screen.getByText(/si el adaptador está en otro coche, no se lee nada/)).toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Usar este adaptador" }));
    expect(calls.find((c) => c.path === "/api/session/connect")).toMatchObject({ body: { port: obdLink.bestPath } });
  });

  it("el cable de los BMW no cuenta como su adaptador, ni sus comprobaciones", async () => {
    const check: StoredCableCheck = {
      id: 1, at: "2026-12-22T10:00:00+00:00",
      result: {
        cable: { port: "/dev/ttyUSB0", chip: "FT232R", usbId: null, revision: null, product: null, serial: null, driver: null, latencyMs: 1, firmware: null },
        kind: "k_dcan", verdict: "good", engine: "d71n47c0", voltage: 12.5, problem: null, sent: 600, answered: 600, failed: 0,
        summary: "El cable comunica bien.", series: [],
      },
    };
    open("#/conexion", {
      "GET /api/ports": { system: [], ports: [kdcan] }, "GET /api/cable-checks": [check],
      "GET /api/connection/repeated": { equal: 0, needed: 3, scans: [], differences: [], compared: null },
    }, { state: "no_cable", wantsConnection: false, port: null });

    expect(await screen.findByText("/dev/ttyUSB0")).toBeInTheDocument();
    const step = (text: RegExp) => screen.getAllByRole("listitem").find((li) => text.test(li.textContent ?? ""))!;
    expect(step(/1\. Adaptador OBD/)).toHaveTextContent(/^Pendiente/);
    expect(step(/3\. Comprobación del adaptador/)).toHaveTextContent(/^Pendiente/);
    expect(screen.queryByText("El cable comunica bien.")).toBeNull();
  });

  it("a un BMW no se le ofrece el adaptador del Škoda", async () => {
    window.location.hash = "#/conexion";
    fakeService({ "GET /api/ports": { system: [], ports: [obdLink, { ...kdcan, path: "/dev/ttyUSB1" }] }, "GET /api/cable-checks": [] });
    render(<App />);
    act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller: true, state: appState() } }));

    expect(await screen.findByText("/dev/ttyUSB0")).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "Usar este cable" })).toHaveLength(1);
  });

  it("dice qué centralitas no han contestado y que no es lo mismo que no tener averías", async () => {
    open("#/centralitas", { "GET /api/modules": { ...inventory([engine]), silent: ["DSG", "KESSY"] } });

    expect(await screen.findByText("No han contestado: DSG, KESSY.")).toBeInTheDocument();
    // «obd2» es un nombre interno: lo que dice algo es la pieza.
    expect(screen.getByText("Pieza 9X0907010A")).toBeInTheDocument();
    expect(screen.queryByText(/Variante/)).toBeNull();
    expect(screen.getByText("De las que no aparecen no se sabe si están.")).toBeInTheDocument();
  });

  it("una centralita enseña su pieza, su programa y cómo se llama, sin hablar de variantes", async () => {
    const detail: ModuleDetail = {
      summary: module({ address: 0x09, shortName: "BCM", name: "Electrónica central", sgbd: "vag-uds", state: "faults", faultCount: 1 }),
      identification: {
        partNumber: "9X090709 0A", hardwareVersion: null, codingIndex: null, variantIndex: 0, family: null, productionDate: null,
        supplier: null, softwareVersions: ["0091"], name: "BCM demo",
      },
      supplier: null, rawIdentification: null, faultsStatus: "ok", faultsProblem: null, infoStatus: "not_requested", info: null,
      faults: [fault({
        code: 0x9a1a15, codeHex: "10099221", title: "B1A1A 15, sin descripción pública", original: null, translation: null, symptom: null,
        hint: "El grupo Volkswagen no publica qué significa.", frequency: 7, records: [{ mileageKm: 96310, values: [], incomplete: false }],
        detailProblem: "Sin contrastar en este coche.",
      })],
    };
    open("#/centralitas/09", { "GET /api/modules/09": detail });

    const card = await screen.findByRole("region", { name: "Identificación" });
    expect(card).toHaveTextContent("BCM demo");
    expect(card).toHaveTextContent("0091");
    expect(card).not.toHaveTextContent(/Variante|Índice/);
    await userEvent.click(screen.getByText("10099221"));
    expect(screen.getByText("El grupo Volkswagen no publica qué significa.")).toBeInTheDocument();
    expect(screen.getByText("Kilometraje").nextSibling).toHaveTextContent("96.310 km");
    for (const text of ["Primera", "Última", "Código P"]) expect(screen.queryByText(text)).toBeNull();
    // Ni se ofrece una ficha que no puede haber ni se echa de menos la memoria de información.
    expect(screen.queryByText(/No hay ficha/)).toBeNull();
    expect(screen.queryByText(/memoria de información/)).toBeNull();
  });

  it("una avería del motor dice si es permanente y lo que se guardó al producirse", async () => {
    open("#/averias", {
      "GET /api/rules/severity": [], "GET /api/scans": [],
      "GET /api/modules": inventory([{ ...engine, state: "faults", faultCount: 1 }]),
      "GET /api/faults": [{
        address: 0x01, moduleName: "Motor", scanId: 1, readAt: "2027-01-02T10:00:00+00:00",
        fault: engineFault({
          records: [{
            mileageKm: null, incomplete: false,
            values: [{ name: "Velocidad", original: "Velocidad", translated: true, unit: "km/h", value: 83, text: null, raw: 83 }],
          }],
          knowledge: {
            title: "La mezcla es demasiado pobre", causes: ["Entrada de aire"], checks: ["Mira los ajustes"], live: ["PID_06"], warning: null,
            source: "Redacción propia.", date: "2027-01-02", reviewer: "Sin revisión humana",
          },
        }),
      }],
    });

    await userEvent.click(await screen.findByText(/P0171/));
    expect(screen.getByText(/Es permanente: solo la quita el propio coche/)).toBeInTheDocument();
    expect(screen.getByRole("row", { name: "Velocidad 83 km/h" })).toBeInTheDocument();
    expect(screen.queryByText("Apariciones")).toBeNull();
    expect(screen.queryByText("no disponible")).toBeNull();
    expect(screen.queryByText(/Original:/)).toBeNull();
    expect(screen.getByRole("link", { name: "Ver en vivo" })).toHaveAttribute("href", "#/vivo/ver/PID_06");
  });

  it("en vivo se dice de dónde salen las escalas, y lo que no da su motor no se enseña con nombres técnicos", async () => {
    open("#/vivo/ver/PID_06,PID_70_BC", {
      "GET /api/parameters": { ...catalog(), sgbd: "obd2", parameters: [entry("PID_06", "%", "Ajuste de mezcla a corto plazo", { original: null })] },
      "GET /api/panels": panels, "GET /api/thresholds": [], "PUT /api/telemetry": null,
    });

    expect(await screen.findByText(/con las escalas de la norma OBD-II/)).toBeInTheDocument();
    expect(screen.getByText("Este motor no da 1 valor de los que se proponen aquí.")).toBeInTheDocument();
    expect(screen.queryByText(/PID_70_BC/)).toBeNull();
    act(() => handle({ type: "telemetry", data: sample({ PID_06: 2.3 }) }));
  });

  it("en Mantenimiento quedan el libro y los recordatorios, sin filtro de partículas", async () => {
    open("#/mantenimiento");

    expect(await screen.findByText("El fabricante no publica dónde los guarda.")).toBeInTheDocument();
    const main = screen.getByRole("main");
    expect(main.textContent).not.toMatch(/BMW|partículas/);
    expect(within(main).getByRole("region", { name: "Intervalos de servicio" })).toBeInTheDocument();
  });
});
