import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import type { CableVerdict, PortInfo, RepeatedReading, Session, StoredCableCheck } from "../api/types";
import { appState, inventory, module, session } from "./fixtures";
import { answer, fakeService } from "./server";

function open(change: Partial<Session> = {}, routes: Record<string, unknown> = {}) {
  const calls = fakeService({ "GET /api/modules": inventory([module()]), "POST /api/scans": { jobId: "abc" }, ...routes });
  render(<App />);
  act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller: true, state: appState(change) } }));
  return calls;
}

const refused = {
  jobId: "abc", scanId: null, complete: false, needsStoppedConfirmation: true,
  problem: "La DDE no da la velocidad: no se puede comprobar que el coche está parado.",
};

describe("escanear solo con el coche parado", () => {
  it("si la DDE no da la velocidad se pregunta, y solo con un sí se escanea", async () => {
    const calls = open();
    await userEvent.click(await screen.findByRole("button", { name: "Escanear" }));
    act(() => handle({ type: "scan.done", data: refused }));

    const dialog = await screen.findByRole("dialog", { name: "¿El coche está parado?" });
    const scans = () => calls.filter((c) => c.method === "POST" && c.path === "/api/scans");
    expect(scans()).toHaveLength(1);
    expect(scans()[0].body).toEqual({ modules: null });

    await userEvent.click(within(dialog).getByRole("button", { name: "Está parado: escanear" }));
    await waitFor(() => expect(scans()).toHaveLength(2));
    expect(scans()[1].body).toEqual({ modules: null, stoppedConfirmed: true });
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("decir que no lo deja sin escanear", async () => {
    const calls = open();
    await userEvent.click(await screen.findByRole("button", { name: "Escanear" }));
    act(() => handle({ type: "scan.done", data: refused }));

    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Cancelar" }));

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(calls.filter((c) => c.path === "/api/scans" && c.method === "POST")).toHaveLength(1);
  });

  it("no se pregunta en una ventana que no lo ha pedido", async () => {
    open();
    await screen.findByRole("button", { name: "Escanear" });
    act(() => handle({ type: "scan.done", data: refused }));

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText(/No se ha escaneado: La DDE no da la velocidad/)).toBeInTheDocument();
  });

  it("con la DDE muda se puede preguntar a las demás, confirmando que está parado", async () => {
    const calls = open({ state: "car_silent", voltage: null, voltageAt: null });
    expect(screen.queryByRole("button", { name: "Escanear" })).toBeNull();

    await userEvent.click((await screen.findAllByRole("button", { name: "Preguntar a las demás" }))[0]);
    act(() => handle({ type: "scan.done", data: refused }));
    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Está parado: escanear" }));

    await waitFor(() => expect(calls.filter((c) => c.method === "POST" && c.path === "/api/scans")).toHaveLength(2));
  });

  it("si está en marcha se dice, sin ofrecer seguir", async () => {
    open();
    await userEvent.click(await screen.findByRole("button", { name: "Escanear" }));
    act(() => handle({
      type: "scan.done",
      data: { ...refused, needsStoppedConfirmation: false, problem: "El coche se está moviendo: el escaneo se hace parado." },
    }));

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText(/No se ha escaneado: El coche se está moviendo/)).toBeInTheDocument();
  });
});

describe("estado de la conexión", () => {
  it("avisa en todas las páginas de la batería baja", async () => {
    open({ voltage: 11.3, lowVoltage: true });

    expect(await screen.findByText(/Batería baja: 11,3 V\. Por debajo de 12,0 V/)).toBeInTheDocument();
    expect(screen.getByRole("banner")).toHaveTextContent("Batería baja: 11,3 V");
  });

  it("con el coche callado dice que ha dejado de preguntar y deja volver a buscarlo", async () => {
    window.location.hash = "#/conexion";
    const calls = open(
      { state: "car_silent", paused: true, voltage: null, voltageAt: null, problem: "El coche lleva 5 minutos sin contestar…" },
      { "GET /api/ports": { system: [], ports: [] }, "GET /api/settings": {}, "POST /api/session/connect": session() });

    expect(screen.getByRole("banner")).toHaveTextContent("búsqueda en pausa");
    expect(screen.getByText(/lleva 5 minutos sin contestar/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Volver a buscar el coche" }));
    await waitFor(() => expect(calls.some((c) => c.path === "/api/session/connect")).toBe(true));
  });

  it("el cable en el USB sin coche cuenta como paso hecho, y el del coche como pendiente", () => {
    window.location.hash = "#/conexion";
    open(
      { state: "cable_ready", voltage: null, voltageAt: null, problem: "El cable está en el USB, pero no llega nada del coche." },
      { "GET /api/ports": { system: [], ports: [] }, "GET /api/settings": {} });

    const steps = screen.getAllByRole("listitem").filter((li) => /^(Hecho|Pendiente): \d\./.test(li.textContent ?? ""));
    expect(steps.map((li) => li.textContent!.slice(0, 13))).toEqual([
      "Hecho: 1. Dat", "Hecho: 2. Cab", "Pendiente: 3.", "Pendiente: 4.", "Pendiente: 5.", "Pendiente: 6.",
    ]);
    expect(screen.queryByText("Cable desconectado.")).toBeNull();
  });
});

const cable: PortInfo = {
  path: "/dev/ttyUSB0", stablePath: "/dev/serial/by-id/usb-FTDI-if00", bestPath: "/dev/serial/by-id/usb-FTDI-if00", chip: "FT232R",
  usbId: "0403:6001", revision: "6.00", product: "FTDI FT232R USB UART", serial: "A9PRUEBA", driver: "ftdi_sio", latencyMs: 1,
  accessible: true, users: [], advice: [{ level: "info", text: "Se identifica como FT232R.", command: null }], saysFtdi: true,
  saysObdLink: false,
};

describe("el cable", () => {
  afterEach(() => vi.useRealTimers());

  const idle = { state: "no_cable", wantsConnection: false, port: null, voltage: null, voltageAt: null } as const;

  it("aparece al enchufarlo, sin recargar la página, y se puede usar", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    window.location.hash = "#/conexion";
    let plugged: PortInfo[] = [];
    const calls = open(idle, {
      "GET /api/ports": () => answer({ system: [], ports: plugged }), "GET /api/settings": {}, "POST /api/session/connect": session(),
    });
    expect(await screen.findByText("No se ve ningún cable USB serie.")).toBeInTheDocument();
    // Nada de «Sin cable»: todavía no se ha pedido conectar.
    expect(screen.getByRole("banner")).toHaveTextContent("Sin conectar");

    plugged = [cable];
    await act(() => vi.advanceTimersByTimeAsync(3500));

    expect(await screen.findByText("revisión 6.00")).toBeInTheDocument();
    expect(screen.getByText(/n\.º de serie A9PRUEBA/)).toBeInTheDocument();
    await userEvent.setup({ advanceTimers: vi.advanceTimersByTime }).click(screen.getByRole("button", { name: "Usar este cable" }));
    await waitFor(() => expect(calls.find((c) => c.path === "/api/session/connect")?.body).toEqual({ port: cable.stablePath }));
  });

  it("si lo usa otro programa, dice cuál y no deja usarlo", async () => {
    window.location.hash = "#/conexion";
    const text = "El cable lo está usando otro programa: «python3» (proceso 824).";
    open(idle, {
      "GET /api/ports": { system: [], ports: [{ ...cable, users: [{ processId: 824, name: "python3" }], advice: [{ level: "error", text, command: null }] }] },
      "GET /api/settings": {},
    });

    expect(await screen.findByText(text)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Usar este cable" })).toBeDisabled();
  });

  it("marca el elegido aunque se use su nombre estable", async () => {
    window.location.hash = "#/conexion";
    open({ port: cable.stablePath }, { "GET /api/ports": { system: [], ports: [cable] }, "GET /api/settings": {} });

    expect(await screen.findByText("elegido")).toBeInTheDocument();
  });

  it("«Conectar» no exige elegir puerto y, si no hay cable, enseña el motivo", async () => {
    const calls = open(idle, {
      "POST /api/session/connect": () => answer({ error: "No se ve ningún cable. Enchúfalo a un USB del ordenador." }, 409),
    });

    await userEvent.click(screen.getByRole("button", { name: "Conectar" }));

    expect(await screen.findByText(/No se ve ningún cable\. Enchúfalo/)).toBeInTheDocument();
    expect(calls.find((c) => c.path === "/api/session/connect")?.body).toEqual({ port: null });
  });

  it("un cable que no se puede abrir no se confunde con que falte", () => {
    window.location.hash = "#/conexion";
    open({ ...idle, state: "cable_blocked", wantsConnection: true, port: cable.stablePath, problem: "Otro programa está usando el cable." },
      { "GET /api/ports": { system: [], ports: [] }, "GET /api/settings": {} });

    expect(screen.getByRole("banner")).toHaveTextContent("El cable no se puede abrir");
    expect(screen.getByText("Otro programa está usando el cable.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reintentar ahora" })).toBeEnabled();
  });
});

describe("la primera vez en el coche", () => {
  const check = (id: number, verdict: CableVerdict, port = "/dev/ttyUSB0"): StoredCableCheck => ({
    id, at: "2026-12-22T10:00:00+00:00",
    result: {
      cable: {
        port, chip: "FT232R", usbId: "0403:6001", revision: "6.00", product: null, serial: "A9PRUEBA", driver: "ftdi_sio", latencyMs: 1,
        firmware: null,
      },
      kind: "k_dcan",
      verdict, engine: "d71n47c0", voltage: 12.5, problem: null, sent: 600, answered: 597, failed: 3, summary: `Resumen ${verdict} ${id}`,
      series: [{
        title: "24 valores a la vez", long: true, planned: 200, sent: 200, answered: 197, rejected: 0, silent: 1, damaged: 2, changed: 0,
        noEcho: 0, failed: 3, timing: { minimum: 20, median: 31.4, percentile95: 40, maximum: 77.7 },
      }],
    },
  });
  const repeated = (change: Partial<RepeatedReading>): RepeatedReading => ({
    equal: 0, needed: 3, scans: [], differences: [], compared: null, ...change,
  });
  const visit = (checks: StoredCableCheck[], reading: RepeatedReading, change: Partial<Session> = {}) => {
    window.location.hash = "#/conexion";
    return open(change, {
      "GET /api/ports": { system: [], ports: [] }, "GET /api/settings": {}, "GET /api/cable-checks": checks,
      "GET /api/connection/repeated": reading, "POST /api/cable-checks": { jobId: "c1" }, "DELETE /api/cable-checks/current": null,
    });
  };
  const step = (n: number) => screen.getAllByRole("listitem").find((li) => new RegExp(`^(Hecho|Pendiente): ${n}\\.`).test(li.textContent ?? ""))!;

  it("comprobar el cable: se lanza, se ve por dónde va, se puede cancelar y dice el resultado", async () => {
    const calls = visit([], repeated({}));
    await userEvent.click(await screen.findByRole("button", { name: "Comprobar el cable" }));
    await waitFor(() => expect(calls.some((c) => c.method === "POST" && c.path === "/api/cable-checks")).toBe(true));

    act(() => handle({ type: "cable.progress", data: { jobId: "c1", done: 150, total: 600 } }));
    expect(screen.getByRole("progressbar", { name: "Progreso de la comprobación" })).toHaveValue(150);
    expect(screen.queryByRole("button", { name: "Comprobar el cable" })).toBeNull();
    await userEvent.click(within(step(4)).getByRole("button", { name: "Cancelar" }));
    await waitFor(() => expect(calls.some((c) => c.method === "DELETE" && c.path === "/api/cable-checks/current")).toBe(true));

    act(() => handle({ type: "cable.done", data: { jobId: "c1", checkId: 1, verdict: "unreliable", summary: "El cable no es de fiar: 20 de 80." } }));
    expect(screen.getByText("El cable no es de fiar: 20 de 80.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Comprobar el cable" })).toBeEnabled();
  });

  it("solo cuenta como hecho lo que ha salido bien, y se ve qué ha fallado y con qué cable", async () => {
    visit([check(3, "good"), check(2, "unreliable", "/dev/ttyUSB7")], repeated({}), { port: "/dev/ttyUSB0" });

    expect(await within(step(4)).findByText("Resumen good 3")).toBeInTheDocument();
    expect(step(4)).toHaveTextContent(/^Hecho/);
    const row = within(step(4)).getAllByRole("row", { name: /24 valores a la vez/ })[0];
    expect(within(row).getAllByRole("cell").map((c) => c.textContent)).toEqual(["200", "197", "1", "2", "0", "0", "31 ms", "78 ms"]);
    expect(within(step(4)).getByText(/con otro cable/)).toBeInTheDocument();
    expect(within(step(4)).getByText("Anteriores (1)")).toBeInTheDocument();
  });

  it.each(["unreliable", "car_silent", "no_echo", "interrupted"] as const)("con «%s» sigue pendiente", async (verdict) => {
    visit([check(1, verdict)], repeated({}));

    expect(await within(step(4)).findByText(`Resumen ${verdict} 1`)).toBeInTheDocument();
    expect(step(4)).toHaveTextContent(/^Pendiente/);
  });

  it("con el simulador no se da nada por comprobado", async () => {
    visit([check(1, "good")], repeated({ equal: 3, scans: [3, 2, 1] }), { simulated: true });

    expect(await within(step(4)).findByText(/no dice nada de tu cable/)).toBeInTheDocument();
    await within(step(5)).findByText(/Los últimos 3 escaneos han leído lo mismo/);
    for (const n of [2, 3, 4, 5, 6]) expect(step(n)).toHaveTextContent(/^Pendiente/);
  });

  it("dice cuántos escaneos seguidos coinciden y en qué no", async () => {
    visit([], repeated({ equal: 1, scans: [9], compared: 8, differences: ["DSC solo contestó la primera vez."] }));

    expect(await within(step(5)).findByText("DSC solo contestó la primera vez.")).toBeInTheDocument();
    expect(within(step(5)).getByText(/El escaneo n.º 8 y el siguiente no leyeron lo mismo/)).toBeInTheDocument();
    expect(step(5)).toHaveTextContent(/^Pendiente/);
  });

  it("con tres iguales el paso queda hecho", async () => {
    visit([], repeated({ equal: 3, scans: [9, 8, 7] }));

    expect(await within(step(5)).findByText(/Los últimos 3 escaneos han leído lo mismo/)).toBeInTheDocument();
    expect(step(5)).toHaveTextContent(/^Hecho/);
  });

  it("sin cable elegido o durante un escaneo no se puede comprobar, y dice por qué", async () => {
    visit([], repeated({}), { state: "no_cable", wantsConnection: false, port: null, voltage: null, voltageAt: null });
    expect(await screen.findByRole("button", { name: "Comprobar el cable" })).toBeDisabled();
    expect(step(4)).toHaveTextContent("Conecta antes el cable.");

    act(() => handle({ type: "session", data: session() }));
    expect(screen.getByRole("button", { name: "Comprobar el cable" })).toBeEnabled();
    act(() => handle({ type: "scan.progress", data: { jobId: "e", module: 1, modules: 16, address: 0, step: "JBE" } }));
    expect(screen.getByRole("button", { name: "Comprobar el cable" })).toBeDisabled();
    expect(step(4)).toHaveTextContent("Espera a que termine el escaneo.");
  });
});
