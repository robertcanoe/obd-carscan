import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe as group, expect, it } from "vitest";
import documents from "virtual:documentos";
import App from "../App";
import { handle } from "../api/live";
import { describe } from "../lib/describe";
import { appState } from "./fixtures";
import { fakeService } from "./server";

const parsed = documents.map((d) => ({ ...d, body: new DOMParser().parseFromString(d.html, "text/html").body }));

group("los documentos de la Ayuda", () => {
  it("están todos, con su título y su texto", () => {
    expect(documents.map((d) => d.id)).toEqual([
      "manual", "primera-conexion", "primera-conexion-skoda", "solo-lectura", "verificacion", "datos", "decisiones", "borrado",
    ]);
    for (const d of documents) {
      expect(d.title).not.toBe(d.id);
      expect(d.html.length).toBeGreaterThan(500);
    }
  });

  it("todos sus enlaces llevan a un documento y a un apartado que existen", () => {
    const broken = parsed.flatMap((d) => [...d.body.querySelectorAll("a")].flatMap((link) => {
      const to = link.getAttribute("href")!;
      if (/^https:/.test(to)) return link.getAttribute("rel") === "noreferrer" ? [] : [`${d.id}: ${to}`];
      const [, id, anchor] = /^#\/ayuda\/([^/]+)(?:\/(.+))?$/.exec(to) ?? [];
      const target = parsed.find((other) => other.id === id);
      return target && (!anchor || target.body.querySelector(`[id="${decodeURIComponent(anchor)}"]`)) ? [] : [`${d.id}: ${to}`];
    }));
    expect(broken).toEqual([]);
  });

  it("no llevan nada que se ejecute ni que se descargue de fuera", () => {
    for (const d of parsed) expect(d.body.querySelectorAll("script, iframe, img, object, [onclick]")).toHaveLength(0);
  });

  it("se abren desde el menú y se pasa de uno a otro", async () => {
    window.location.hash = "#/";
    window.sessionStorage.setItem("obdcs.key", "clave");
    fakeService({});
    render(<App />);
    act(() => handle({ type: "hello", data: { clientId: "ventana-1", controller: true, state: appState() } }));

    await userEvent.click(screen.getByRole("link", { name: "Ayuda" }));
    expect(await screen.findByRole("heading", { level: 2, name: "Manual de uso" })).toBeInTheDocument();
    const list = screen.getByRole("navigation", { name: "Documentos" });
    await userEvent.click(within(list).getByRole("link", { name: "Primera conexión con un BMW" }));
    await waitFor(() => expect(screen.getByRole("heading", { level: 2, name: "Primera conexión con un BMW" })).toBeInTheDocument());
  });
});

group("el registro de Actividad", () => {
  it("se lee sin saber programar", () => {
    expect(describe({ trabajo: "a1", paradoSegunUsuario: false, motivo: null })).toBe("trabajo: a1 · parado según usuario: no");
    expect(describe({ direccion: "29", peticion: "14FFFF", valido: true })).toBe("dirección: 29 · petición: 14FFFF · valido: sí");
    expect(describe({ lista: [1, 2], dentro: { codigosP: 3 } })).toBe("lista: 1, 2 · dentro: códigos p: 3");
    expect(describe({})).toBe("");
    expect(describe(null)).toBe("");
  });
});
