import { act, render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import App from "../App";
import { handle } from "../api/live";
import type { Fault, ModuleDetail } from "../api/types";
import { FaultCard } from "../components/FaultCard";
import { update } from "../state/store";
import { appState, fault, module } from "./fixtures";
import { fakeService } from "./server";

const automatic = (text: string) => ({ text, review: "automatic" as const });

function show(change: Partial<Fault>, simulated = false) {
  act(() => update({ app: appState({ simulated }) }));
  return render(<FaultCard fault={fault(change)} open />);
}

describe("qué dice una avería", () => {
  it("el título lleva la causa concreta y debajo está el original de BMW", () => {
    const { container } = show({});

    expect(container.querySelector("summary")).toHaveTextContent("Filtro de partículas: obstruido");
    expect(screen.getByText("Ort: Art")).toHaveAttribute("lang", "de");
    expect(screen.queryByText(/en alemán, sin traducir/)).toBeNull();
  });

  it("si falta una parte de la traducción lo dice, y solo esa parte va en alemán", () => {
    const { container } = show({
      title: "Filtro de partículas: Art", titleUntranslated: true,
      symptom: { original: "Art", translation: null, specific: true, text: "Art" },
    });

    const summary = within(container.querySelector("summary")!);
    expect(summary.getByText("Art")).toHaveAttribute("lang", "de");
    expect(summary.getByText("en alemán, sin traducir")).toBeInTheDocument();
    expect(summary.getByText(/Filtro de partículas/)).not.toHaveAttribute("lang");
  });

  it("en el simulador no se dice que un texto inventado esté en alemán", () => {
    const { container } = show({
      title: "Prueba: filtro: Prueba: obstruido", titleUntranslated: true, original: "Prueba: filtro", translation: null,
      symptom: { original: "Prueba: obstruido", translation: null, specific: true, text: "Prueba: obstruido" },
    }, true);

    expect(container).toHaveTextContent("texto inventado");
    expect(container).not.toHaveTextContent("en alemán");
    expect(container.querySelector('[lang="de"]')).toBeNull();
  });

  it("el síntoma genérico no se confunde con una causa", () => {
    show({
      title: "Sensor de presión", symptom: {
        original: "Signal", translation: automatic("Sin señal"), specific: false, text: "Sin señal",
      },
      extended: [{ original: "Zusatz", translation: automatic("Borrada antes con un equipo"), text: "Borrada antes con un equipo" }],
    });

    expect(screen.getByText(/^Síntoma:/)).toHaveTextContent("Síntoma: Sin señal");
    expect(screen.getByRole("list", { name: "Tipo ampliado" })).toHaveTextContent("Borrada antes con un equipo");
  });

  it("si el estado no señala una causa, se listan las posibles sin elegir ninguna", () => {
    const { container } = show({
      title: "Presión de carga", symptom: null,
      possibleCauses: [
        { original: "a", translation: automatic("Demasiado alta"), specific: true, text: "Demasiado alta" },
        { original: "b", translation: automatic("Demasiado baja"), specific: true, text: "Demasiado baja" },
      ],
    });

    expect(container.querySelector("summary")).not.toHaveTextContent(/alta: |baja/);
    expect(screen.getByText(/El estado no dice cuál/)).toBeInTheDocument();
    expect(screen.getByText("Demasiado alta")).toBeInTheDocument();
    expect(screen.getByText("Demasiado baja")).toBeInTheDocument();
  });

  it("que pueda encender un testigo no significa que esté encendido", () => {
    const { container } = show({});

    expect(container).not.toHaveTextContent("con testigo");
    expect(container).toHaveTextContent("pueden encender un testigo");
  });

  it("los valores enumerados sin traducir también se marcan", () => {
    show({
      records: [{
        mileageKm: 187_000,
        incomplete: false,
        values: [
          { name: "Régimen", original: "Drehzahl", translated: true, unit: "rpm", value: 830, text: null, raw: 1660 },
          { name: "Zustand", original: "Zustand", translated: false, unit: null, value: 3, text: { original: "Leerlauf", translation: null, text: "Leerlauf" }, raw: 3 },
        ],
      }],
    });

    const rows = screen.getAllByRole("row");
    expect(rows[0]).toHaveTextContent("Régimen830 rpm");
    expect(rows[0]).not.toHaveTextContent("sin traducir");
    expect(within(rows[1]).getAllByText("en alemán, sin traducir")).toHaveLength(2);
  });
});

describe("memoria de información", () => {
  const detail: ModuleDetail = {
    summary: module({ address: 0x29, shortName: "DSC" }), identification: null, supplier: null, rawIdentification: null, faultsStatus: "ok",
    faultsProblem: null, faults: [], infoStatus: "not_requested", info: null,
  };

  function open(data: ModuleDetail) {
    window.location.hash = "#/centralitas/29";
    fakeService({ "GET /api/modules/29": data, "GET /api/operations/29": [] });
    render(<App />);
    act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller: true, state: appState() } }));
  }

  it("si la variante no la tiene, se dice que no se ha pedido", async () => {
    open(detail);
    expect(await screen.findByText(/no se le ha pedido/)).toBeInTheDocument();
  });

  it("sus textos salen traducidos o marcados", async () => {
    const status = { raw: 0x24, presence: "stored" as const, testNotCompleted: false, warningLamp: false, present: false, permanent: false };
    open({
      ...detail, infoStatus: "ok",
      info: [
        { code: 0x5df0, codeHex: "5DF0", status, text: { original: "Unterspannung", translation: automatic("Tensión baja"), text: "Tensión baja" } },
        { code: 0x5df1, codeHex: "5DF1", status, text: { original: "Zustand", translation: null, text: "Zustand" } },
        { code: 0x5df2, codeHex: "5DF2", status, text: null },
      ],
    });

    const list = (await screen.findByText("Memoria de información (3)")).closest("details")!;
    expect(list).toHaveTextContent("5DF0 Tensión baja");
    expect(within(list).getByText("Zustand")).toHaveAttribute("lang", "de");
    expect(within(list).getAllByText("en alemán, sin traducir")).toHaveLength(1);
    expect(list).toHaveTextContent("5DF2 Código sin texto");
  });
});
