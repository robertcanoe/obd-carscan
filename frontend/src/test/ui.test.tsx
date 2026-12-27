import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { act } from "react";
import { describe, expect, it } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import type { ModuleSummary } from "../api/types";
import { ModuleTile } from "../components/ModuleTile";
import { update } from "../state/store";
import { appState, inventory, module } from "./fixtures";
import { fakeService } from "./server";

function hello(controller = true, change = {}) {
  act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller, state: appState(change) } }));
}

const FIVE: [string, ModuleSummary, RegExp, string][] = [
  ["sin leer", module({ state: "not_scanned", readAt: null }), /Aún no escaneado/, "dash"],
  ["sin respuesta", module({ state: "no_response" }), /No ha contestado/, "circle"],
  ["averías sin leer", module({ state: "unreadable" }), /Averías sin leer/, "question"],
  ["sin averías", module({ state: "no_faults" }), /Sin averías/, "check"],
  [
    "con averías",
    module({ state: "faults", faultCount: 2, worstSeverity: "high" }),
    /2 averías · gravedad alta/,
    "triangleSolid",
  ],
];

describe("estados de un módulo (8.6)", () => {
  it.each(FIVE)("%s se distingue por texto e icono, no solo por color", (_, summary, text, icon) => {
    const { container } = render(<ModuleTile module={summary} />);
    expect(container).toHaveTextContent(text);
    expect(container.querySelector(`[data-icon="${icon}"]`)).not.toBeNull();
  });

  it("los cinco usan iconos y textos distintos", () => {
    expect(new Set(FIVE.map(([, , text]) => String(text))).size).toBe(5);
    expect(new Set(FIVE.map(([, , , icon]) => icon)).size).toBe(5);
  });

  it("solo los que no se han podido leer ofrecen reintentar", () => {
    for (const [, summary] of FIVE) {
      const { unmount } = render(<ModuleTile module={summary} />);
      const retry = screen.queryByRole("button", { name: /Reintentar/ });
      if (summary.state === "no_response" || summary.state === "unreadable") expect(retry).not.toBeNull();
      else expect(retry).toBeNull();
      unmount();
    }
  });
});

describe("flujos principales", () => {
  it("escanear envía la orden de la ventana con el control, muestra el progreso y vuelve a pedir los datos", async () => {
    window.sessionStorage.setItem("obdcs.key", "clave");
    const calls = fakeService({
      "GET /api/modules": inventory([module()]),
      "POST /api/scans": { jobId: "abc" },
    });
    render(<App />);
    hello();

    await userEvent.click(await screen.findByRole("button", { name: "Escanear" }));
    const order = calls.find((c) => c.method === "POST" && c.path === "/api/scans")!;
    expect(order.headers["X-Session-Key"]).toBe("clave");
    expect(order.headers["X-Client-Id"]).toBe("ventana-1");

    act(() => handle({ type: "scan.progress", data: { jobId: "abc", module: 1, modules: 3, address: 0x12, step: "Leyendo DDE" } }));
    expect(screen.getByText("Leyendo DDE")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Cancelar/ })).toBeInTheDocument();

    const before = calls.filter((c) => c.path === "/api/modules").length;
    act(() => handle({ type: "scan.done", data: { jobId: "abc", scanId: 2, complete: true, problem: null, needsStoppedConfirmation: false } }));
    await waitFor(() => expect(calls.filter((c) => c.path === "/api/modules").length).toBeGreaterThan(before));
    expect(screen.getByText("Escaneo terminado.")).toBeInTheDocument();
  });

  it("sin el control no se puede escanear y se puede pedir", async () => {
    fakeService({ "GET /api/modules": inventory([module()]) });
    render(<App />);
    hello(false);

    expect(await screen.findByRole("button", { name: "Escanear" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Tomar el control" })).toBeInTheDocument();
  });

  it("si hay centralitas sin leer no se afirma que no haya averías", async () => {
    window.location.hash = "#/averias";
    fakeService({
      "GET /api/faults": [],
      "GET /api/modules": inventory([module(), module({ address: 0x29, shortName: "DSC", state: "no_response" })]),
      "GET /api/rules/severity": [],
      "GET /api/scans": [],
    });
    render(<App />);
    hello();

    expect(await screen.findByText(/Sin leer: DSC \(29\)/)).toBeInTheDocument();
    expect(screen.queryByText(/Sin averías en las centralitas leídas/)).toBeNull();
  });

  it("el recuento de Inicio avisa de que puede estar incompleto", async () => {
    fakeService({
      "GET /api/modules": inventory([
        module({ state: "faults", faultCount: 3, presentCount: 1, worstSeverity: "medium" }),
        module({ address: 0x29, shortName: "DSC", state: "unreadable" }),
      ]),
    });
    render(<App />);
    hello();

    expect(await screen.findByText("1 avería presente")).toBeInTheDocument();
    expect(screen.getByText("3 en total, contando las guardadas")).toBeInTheDocument();
    expect(screen.getByText(/el recuento puede estar incompleto/)).toBeInTheDocument();
  });

  it("una tensión que lleva rato sin renovarse se ve apagada, pero con el contraste de cualquier texto", () => {
    fakeService({});
    render(<App />);
    hello(true, { voltage: 13.9, voltageAt: new Date(Date.now() - 30_000).toISOString() });

    const reading = screen.getByTitle(/Tensión de la batería, leída hace \d+ s/);
    expect(reading).toHaveClass("text-muted");
    expect(reading.className).not.toMatch(/opacity/);
  });

  it("en modo simulador se avisa de que los datos son inventados", async () => {
    fakeService({ "GET /api/modules": inventory([module()]) });
    render(<App />);
    hello(true, { simulated: true });

    expect(await screen.findByText(/MODO SIMULADOR/)).toBeInTheDocument();
  });

  it("con una clave que no sirve se pide abrir la dirección del servicio", () => {
    fakeService({});
    render(<App />);
    act(() => update({ unauthorized: true }));

    expect(screen.getByRole("heading", { name: /Abre la dirección que muestra el servicio/ })).toBeInTheDocument();
  });
});
