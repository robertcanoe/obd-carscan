import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { act } from "react";
import { describe, expect, it } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import { appState, book, filter, inventory, module, service, vehicle } from "./fixtures";
import { fakeService, type Call } from "./server";

const routes = {
  "GET /api/maintenance": book,
  "GET /api/service": service,
  "GET /api/filter": filter,
  "GET /api/vehicle": vehicle,
  "GET /api/vehicle/vin": { vin: "VINDEPRUEBA000001" },
  "GET /api/modules": inventory([module()]),
  "POST /api/maintenance/entries": book.entries[0],
  "POST /api/maintenance/reminders/1/done": {},
  "DELETE /api/maintenance/entries/4": {},
  "POST /api/maintenance/import": { entries: 1, reminders: 0, skipped: 2 },
};

function open(path: string, controller = true): Call[] {
  window.location.hash = path;
  window.sessionStorage.setItem("obdcs.key", "clave");
  const calls = fakeService(routes);
  render(<App />);
  act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller, state: appState() } }));
  return calls;
}

const section = (name: string) => screen.getByRole("region", { name });

describe("mantenimiento", () => {
  it("muestra los intervalos con lo vencido señalado y por qué falta cada fuente", async () => {
    open("#/mantenimiento");
    const intervals = await waitFor(() => section("Intervalos de servicio"));
    expect(await within(intervals).findByText("Vencido hace 12 días")).toBeInTheDocument();
    expect(within(intervals).getByText("Quedan 12.000 km")).toBeInTheDocument();
    expect(intervals).toHaveTextContent("DSC (0x29): No contestó al escanear.");
    expect(intervals).toHaveTextContent("no se han comparado con los que muestra el cuadro");
  });

  it("el filtro dice lo que sabe, sin validar, y lo que todavía no se puede saber", async () => {
    open("#/mantenimiento");
    const dpf = await waitFor(() => section("Filtro de partículas"));
    expect(await within(dpf).findByText("12,5")).toBeInTheDocument();
    expect(within(dpf).getAllByText("sin validar")).toHaveLength(2);
    expect(dpf).toHaveTextContent("Regeneración en curso: todavía no se puede saber");
    expect(dpf).toHaveTextContent("Regeneración solicitada: no · Regeneración bloqueada: sí");
    expect(within(dpf).getByRole("link", { name: "Ver en vivo" })).toHaveAttribute("href", "#/vivo/ver/IMRUP,IDSLRE,IPDIP");
  });

  it("anota una entrada entendiendo puntos de millar y decimales con coma", async () => {
    const calls = open("#/mantenimiento");
    const form = await screen.findByRole("form", { name: "Nueva entrada" });
    await userEvent.type(within(form).getByLabelText("Qué se hizo"), "Escobillas");
    await userEvent.type(within(form).getByLabelText("Kilómetros"), "187.700");
    await userEvent.type(within(form).getByLabelText("Coste (€)"), "24,90");
    await userEvent.click(within(form).getByRole("button", { name: "Añadir" }));

    const sent = calls.find((c) => c.method === "POST" && c.path === "/api/maintenance/entries")!;
    expect(sent.body).toMatchObject({ title: "Escobillas", km: 187_700, cost: 24.9, parts: null, notes: null });
  });

  it("marca un recordatorio como hecho con la fecha y el kilometraje actuales", async () => {
    const calls = open("#/mantenimiento");
    const reminders = await waitFor(() => section("Recordatorios"));
    expect(reminders).toHaveTextContent("Vencido");
    expect(reminders).toHaveTextContent("Vence a los 187.000 km (pasado 654 km)");
    expect(reminders).toHaveTextContent("Vence el 01/01/2027 (en 10 días)");

    await userEvent.click(within(reminders).getAllByRole("button", { name: "Hecho" })[0]);
    const dialog = screen.getByRole("dialog");
    expect(within(dialog).getByLabelText("Kilometraje")).toHaveValue("187654");
    await userEvent.click(within(dialog).getByRole("button", { name: "Guardar" }));
    const sent = calls.find((c) => c.path === "/api/maintenance/reminders/1/done")!;
    expect(sent.body).toMatchObject({ km: 187_654, addEntry: true });
  });

  it("borrar pide confirmación e importar envía el fichero", async () => {
    const calls = open("#/mantenimiento");
    await userEvent.click(await screen.findByRole("button", { name: "Borrar Cambio de aceite" }));
    expect(calls.some((c) => c.path === "/api/maintenance/entries/4")).toBe(false);
    await userEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Borrar" }));
    await waitFor(() => expect(calls.some((c) => c.path === "/api/maintenance/entries/4")).toBe(true));

    const copy = { version: 2, origin: "real", exportedAt: "2026-12-20T18:00:00Z", entries: [], reminders: [] };
    const file = new File([JSON.stringify(copy)], "libro.json", { type: "application/json" });
    await userEvent.upload(screen.getByLabelText("Importar copia"), file);
    expect(await screen.findByText("Importadas 1 entrada y 0 recordatorios; 2 ya estaban.")).toBeInTheDocument();
    expect(calls.find((c) => c.path === "/api/maintenance/import")!.body).toEqual(copy);
  });

  it("sin el control solo se puede mirar y exportar", async () => {
    open("#/mantenimiento", false);
    expect(await screen.findByText("Cambio de aceite")).toBeInTheDocument();
    expect(screen.queryByRole("form", { name: "Nueva entrada" })).toBeNull();
    expect(screen.queryByRole("button", { name: /Borrar/ })).toBeNull();
    expect(screen.queryByLabelText("Importar copia")).toBeNull();
    expect(screen.getByRole("button", { name: "Exportar copia" })).toBeInTheDocument();
  });
});

describe("tarjetas de inicio (T-408)", () => {
  it("el bastidor solo se pide al querer verlo y cada tarjeta dice la antigüedad y enlaza", async () => {
    const calls = open("#/");
    const card = await waitFor(() => section("Vehículo"));
    expect(await within(card).findByText("··········1234")).toBeInTheDocument();
    expect(calls.some((c) => c.path === "/api/vehicle/vin")).toBe(false);
    await userEvent.click(within(card).getByRole("button", { name: "Mostrar" }));
    expect(await within(card).findByText("VINDEPRUEBA000001")).toBeInTheDocument();

    for (const name of ["Vehículo", "Próximos servicios", "Filtro de partículas"]) {
      const region = section(name);
      expect(region).toHaveTextContent(/le[íi]do/i);
      expect(within(region).getByRole("link")).toBeInTheDocument();
    }

    expect(section("Próximos servicios")).toHaveTextContent("2 recordatorios vencidos o próximos.");
  });
});
