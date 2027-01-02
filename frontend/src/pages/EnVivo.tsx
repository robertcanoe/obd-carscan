import { lazy, Suspense, useEffect, useMemo } from "react";
import { act, request } from "../api/client";
import type { Catalog, PanelSet, Threshold } from "../api/types";
import { Notice } from "../components/Badges";
import { chartSeries, defaultCharted, MAX_CHARTED, toggleCharted } from "../components/live/charted";
import { PanelBar } from "../components/live/PanelBar";
import { ParameterSearch } from "../components/live/ParameterSearch";
import { toSeries } from "../components/live/readings";
import { Readouts } from "../components/live/Readouts";
import { RecordingBar } from "../components/live/RecordingBar";
import { href } from "../lib/router";
import { number, plural } from "../lib/format";
import { useNow } from "../lib/useNow";
import { pointsSince } from "../state/history";
import { notify, update, useStore, type LiveView } from "../state/store";
import { want } from "../state/subscription";
import { useResource } from "../state/useResource";

// Las gráficas (uPlot) se cargan aparte: no hacen falta para lo demás.
const TimeCharts = lazy(() => import("../components/live/TimeCharts"));

/** La tensión y la velocidad se leen siempre: caben 22 más. */
const MAX_SELECTED = 22;

const look = (change: Partial<LiveView>) => update((s) => ({ liveView: { ...s.liveView, ...change } }));

function LiveCharts({ names, charted, catalog, seconds }: {
  names: string;
  charted: Record<string, number>;
  catalog: Catalog;
  seconds: number;
}) {
  const tick = useNow(250);
  const series = useMemo(
    () => chartSeries(charted, new Map(catalog.parameters.map((e) => [e.name, e]))),
    [charted, catalog],
  );
  const [times, values] = useMemo(
    () => toSeries(pointsSince(tick / 1000 - seconds), names ? names.split(",") : []),
    [tick, seconds, names],
  );

  return (
    <Suspense fallback={<p className="text-muted">Cargando las gráficas…</p>}>
      <TimeCharts series={series} times={times} values={values} />
    </Suspense>
  );
}

function Frequency() {
  const sample = useStore((s) => s.sample);
  if (sample?.problem) return <Notice>{sample.problem}</Notice>;
  return (
    <p className="text-sm text-muted">
      {sample?.rate ? `Frecuencia medida: ${number(sample.rate, 1)} lecturas por segundo.` : "Esperando la primera lectura…"}
    </p>
  );
}

export function EnVivo({ view }: { view: string[] | null }) {
  const catalog = useResource<Catalog>("/api/parameters");
  const panels = useResource<PanelSet>("/api/panels");
  const thresholds = useResource<Threshold[]>("/api/thresholds");
  const live = useStore((s) => s.liveView);
  const controller = useStore((s) => s.controller);
  const driving = useStore((s) => s.driving);
  const bmw = useStore((s) => s.app?.car.needsBmwData ?? true);

  const entries = useMemo(
    () => new Map((catalog.data?.parameters ?? []).map((e) => [e.name, e])),
    [catalog.data],
  );
  const panel = view ? null : panels.data?.panels[Math.min(live.tab, panels.data.panels.length - 1)];
  const wanted = view ?? live.custom ?? panel?.parameters ?? [];
  const available = wanted.filter((n) => entries.has(n));
  const missing = catalog.data?.available ? wanted.filter((n) => !entries.has(n)) : [];
  const selection = available.join(",");
  const charted = live.charted ?? defaultCharted(view ? null : (panel?.name ?? null), available);
  const chartedNames = chartSeries(charted, entries).map((s) => s.key).join(",");

  useEffect(() => {
    want(selection ? selection.split(",") : []);
  }, [selection]);
  useEffect(() => () => want([]), []);

  if (catalog.error) return <Notice tone="text-high">{catalog.error}</Notice>;
  if (!catalog.data || !panels.data) return <p className="text-muted">Cargando…</p>;

  const toggleChart = (name: string) => {
    const next = toggleCharted(charted, name);
    if (next) look({ charted: next });
    else notify("info", `Como máximo ${MAX_CHARTED} gráficas a la vez.`);
  };

  const add = (name: string) => {
    if (available.length >= MAX_SELECTED) notify("info", `Como máximo ${MAX_SELECTED} parámetros a la vez.`);
    else look({ custom: [...wanted, name], charted });
  };

  const validate = (name: string, validated: boolean) =>
    act(async () => {
      await request("PUT", `/api/parameters/${encodeURIComponent(name)}/validation`, { validated });
      update((s) => ({ version: s.version + 1 }));
    });

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-3">
        <h2 className="text-xl font-bold">En vivo</h2>
        {!driving && (
          <button type="button" className="button ml-auto" onClick={() => update({ driving: true })}>
            Modo conducción
          </button>
        )}
      </div>

      {!catalog.data.available ? (
        <Notice tone="text-muted">
          {catalog.data.problem}{" "}
          <a className="underline" href={href("conexion")}>
            Ir a Conexión
          </a>
        </Notice>
      ) : (
        <>
          {view ? (
            <p className="text-sm">
              Vista de comprobación.{" "}
              <a className="underline" href={href("vivo")}>
                Volver a los paneles
              </a>
            </p>
          ) : (
            <PanelBar
              panels={panels.data}
              tab={live.tab}
              modified={live.custom !== null}
              selection={available}
              controller={controller}
              onTab={(tab) => look({ tab, custom: null, charted: null })}
            />
          )}
          {!controller && <Notice tone="text-muted">Otra ventana tiene el control: aquí se ven sus lecturas.</Notice>}
          {missing.length > 0 && (
            <Notice tone="text-muted">
              {bmw
                ? `No disponibles en esta variante: ${missing.join(", ")}.`
                : `Este motor no da ${plural(missing.length, "valor", "valores")} de los que se proponen aquí.`}
            </Notice>
          )}
          <RecordingBar parameters={available} />
          <Frequency />
          <Readouts
            names={available}
            entries={entries}
            thresholds={thresholds.data ?? []}
            charted={charted}
            onToggleChart={toggleChart}
            onRemove={view ? undefined : (name) => look({ custom: wanted.filter((n) => n !== name) })}
            onValidate={validate}
          />
          {!view && <ParameterSearch catalog={catalog.data.parameters} selected={wanted} onAdd={add} />}
          {chartedNames && (
            <section className="flex flex-col gap-2" aria-label="Gráficas">
              <fieldset className="flex items-center gap-3 text-sm">
                <legend className="sr-only">Tiempo que se ve</legend>
                {[60, 300].map((seconds) => (
                  <label key={seconds} className="flex cursor-pointer items-center gap-1">
                    <input type="radio" name="ventana" checked={live.window === seconds} onChange={() => look({ window: seconds })} />
                    Últimos {seconds === 60 ? "60 s" : "5 min"}
                  </label>
                ))}
              </fieldset>
              <LiveCharts names={chartedNames} charted={charted} catalog={catalog.data} seconds={live.window} />
            </section>
          )}
          <p className="text-xs text-muted">
            {bmw
              ? `Las escalas salen de la base de datos de la variante ${catalog.data.sgbd}.`
              : "Son los valores que el motor dice tener, con las escalas de la norma OBD-II."}{" "}
            «Sin validar»: no se ha contrastado todavía con otro medio en tu coche.
          </p>
        </>
      )}
    </div>
  );
}
