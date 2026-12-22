import { useEffect, useMemo, useState } from "react";
import { elapsed, plural } from "../lib/format";
import { act, request } from "../api/client";
import type { Catalog, PanelSet, Threshold } from "../api/types";
import { notify, update, useStore } from "../state/store";
import { want, wantedParameters } from "../state/subscription";
import { useResource } from "../state/useResource";
import { useNow } from "../lib/useNow";
import { Header } from "./Header";
import { SimulatorBanner } from "./SimulatorBanner";
import { Readouts } from "./live/Readouts";

const SHOWN = 6;

/**
 * Modo de conducción (8.7): solo muestra y graba. Sin menú ni operaciones, cifras grandes y una sola
 * acción, marcar un momento. Lo maneja el acompañante.
 */
export function DrivingView({ moving }: { moving: boolean }) {
  const catalog = useResource<Catalog>("/api/parameters");
  const panels = useResource<PanelSet>("/api/panels");
  const thresholds = useResource<Threshold[]>("/api/thresholds");
  const recording = useStore((s) => s.recording);
  const controller = useStore((s) => s.controller);
  const now = useNow();
  // Lo que ya se estaba mirando; si no había nada, el primer panel.
  const [initial] = useState(wantedParameters);
  const entries = useMemo(
    () => new Map((catalog.data?.parameters ?? []).map((e) => [e.name, e])),
    [catalog.data],
  );
  const names = (initial.length > 0 ? initial : (panels.data?.panels[0]?.parameters ?? [])).filter((n) => entries.has(n));
  const selection = names.join(",");

  useEffect(() => {
    if (selection) want(selection.split(","));
  }, [selection]);
  useEffect(() => () => want([]), []);

  const mark = async () => {
    if (!recording && !(await act(() => request("POST", "/api/recordings", { name: null, parameters: names })))) return;
    if (await act(() => request("POST", "/api/recordings/current/markers", { label: null }))) notify("ok", "Momento marcado.");
  };

  return (
    <div className="flex min-h-screen flex-col">
      <Header buttons={false} />
      <main id="contenido" className="flex flex-1 flex-col gap-4 p-4">
        <SimulatorBanner />
        <div className="flex flex-wrap items-center gap-3">
          <h2 className="text-xl font-bold">Modo conducción</h2>
          {recording && (
            <span className="flex items-center gap-2 font-semibold text-high">
              <span aria-hidden="true" className="inline-block size-3 rounded-full bg-high" />
              Grabando {elapsed(now - new Date(recording.startedAt).getTime())} ·{" "}
              {plural(recording.markers, "marca", "marcas")}
            </span>
          )}
          {!moving && (
            <button type="button" className="button ml-auto" onClick={() => update({ driving: false, movedAt: null })}>
              Salir del modo conducción
            </button>
          )}
        </div>
        {catalog.data && !catalog.data.available && <p className="text-muted">{catalog.data.problem}</p>}
        <Readouts names={names.slice(0, SHOWN)} entries={entries} thresholds={thresholds.data ?? []} big />
        <button
          type="button"
          className="button button-primary mt-auto py-6 text-2xl"
          disabled={!controller || names.length === 0}
          onClick={mark}
        >
          Marcar un momento
        </button>
        <p className="text-center text-sm text-muted">
          {recording ? "La marca se guarda en la grabación." : "Si no se está grabando, empieza a grabar."}
        </p>
      </main>
    </div>
  );
}
