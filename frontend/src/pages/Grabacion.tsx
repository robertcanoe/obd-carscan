import { lazy, Suspense, useEffect, useMemo, useState } from "react";
import { act, download, get } from "../api/client";
import type { Catalog, RecordingData, RecordingDetail } from "../api/types";
import { Notice } from "../components/Badges";
import { MAX_CHARTED, toggleCharted } from "../components/live/charted";
import type { ChartSeries } from "../components/live/TimeCharts";
import { href } from "../lib/router";
import { elapsed, number, when } from "../lib/format";
import { notify } from "../state/store";
import { useResource } from "../state/useResource";

const TimeCharts = lazy(() => import("../components/live/TimeCharts"));

const POINTS = 3000;

/** Reproducción de una grabación: gráficas que se amplían arrastrando y las marcas (F-23). */
export function Grabacion({ id }: { id: string }) {
  const detail = useResource<RecordingDetail>(`/api/recordings/${id}`);
  const catalog = useResource<Catalog>("/api/parameters");
  const [range, setRange] = useState<{ from: number; to: number } | null>(null);
  const [data, setData] = useState<RecordingData | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [chosen, setChosen] = useState<Record<string, number> | null>(null);

  const query = range ? `&fromMs=${Math.floor(range.from)}&toMs=${Math.ceil(range.to)}` : "";
  useEffect(() => {
    let current = true;
    // Se conserva lo anterior mientras llega lo nuevo.
    get<RecordingData>(`/api/recordings/${id}/data?points=${POINTS}${query}`).then(
      (next) => current && setData(next),
      (e: Error) => current && setProblem(e.message),
    );
    return () => {
      current = false;
    };
  }, [id, query]);

  const channels = detail.data?.channels;
  const charted = chosen ?? Object.fromEntries((channels ?? []).slice(0, 4).map((c, i) => [c.parameter, i]));
  const start = detail.data ? new Date(detail.data.summary.startedAt).getTime() / 1000 : 0;

  const series = useMemo<ChartSeries[]>(
    () => Object.entries(charted)
      .sort(([, a], [, b]) => a - b)
      .flatMap(([name, slot]) => {
        const channel = channels?.find((c) => c.parameter === name);
        const digits = catalog.data?.parameters.find((e) => e.name === name)?.digits ?? 2;
        return channel ? [{ key: name, label: channel.label, unit: channel.unit, slot, digits }] : [];
      }),
    [charted, channels, catalog.data],
  );
  const times = useMemo(() => (data?.t ?? []).map((t) => start + t / 1000), [data, start]);
  const values = useMemo(
    () => series.map((s) => data?.series[channels?.findIndex((c) => c.parameter === s.key) ?? -1] ?? []),
    [series, data, channels],
  );
  const markers = useMemo(
    () => (detail.data?.markers ?? []).map((m) => ({ t: start + m.timeMs / 1000, label: m.label })),
    [detail.data, start],
  );

  if (detail.error) return <Notice tone="text-high">{detail.error}</Notice>;
  if (!detail.data) return <p className="text-muted">Cargando…</p>;
  const { summary, car } = detail.data;

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-3">
        <h2 className="text-xl font-bold">{summary.name}</h2>
        <button type="button" className="button ml-auto" onClick={() => act(() => download(`/api/recordings/${id}/csv`, "grabacion.csv"))}>
          Descargar CSV
        </button>
      </div>
      <p className="text-sm text-muted">
        {car.name} · {when(summary.startedAt)} · {elapsed(summary.durationMs)} · {summary.samples.toLocaleString("es-ES")} lecturas
        {car.needsBmwData && ` · variante ${summary.sgbd}`}
      </p>
      <a className="text-sm underline" href={href("vivo", "grabaciones")}>
        Todas las grabaciones
      </a>
      {problem && <Notice tone="text-high">{problem}</Notice>}

      <fieldset className="flex flex-wrap gap-3 text-sm">
        <legend className="label mb-1">Gráficas</legend>
        {detail.data.channels.map((c) => (
          <label key={c.parameter} className="flex cursor-pointer items-center gap-1">
            <input
              type="checkbox"
              checked={c.parameter in charted}
              onChange={() => {
                const next = toggleCharted(charted, c.parameter);
                if (next) setChosen(next);
                else notify("info", `Como máximo ${MAX_CHARTED} gráficas a la vez.`);
              }}
            />
            {c.label}
          </label>
        ))}
      </fieldset>

      <div className="flex flex-wrap items-center gap-3">
        <p className="text-sm text-muted">Arrastra sobre una gráfica para ampliar.</p>
        {range && (
          <button type="button" className="button" onClick={() => setRange(null)}>
            Ver todo
          </button>
        )}
      </div>
      <Suspense fallback={<p className="text-muted">Cargando las gráficas…</p>}>
        <TimeCharts
          series={series}
          times={times}
          values={values}
          markers={markers}
          onZoom={(from, to) => setRange({ from: (from - start) * 1000, to: (to - start) * 1000 })}
        />
      </Suspense>

      {data && (
        <section className="overflow-x-auto" aria-labelledby="cifras">
          <h3 id="cifras" className="label mb-1">
            Cifras {range ? "del tramo que se ve" : "de toda la grabación"}
          </h3>
          <table className="w-full max-w-3xl text-right text-sm">
            <thead>
              <tr className="text-muted">
                <th scope="col" className="py-1 text-left font-normal">Parámetro</th>
                <th scope="col" className="px-2 py-1 font-normal">Mínimo</th>
                <th scope="col" className="px-2 py-1 font-normal">Media</th>
                <th scope="col" className="px-2 py-1 font-normal">Máximo</th>
              </tr>
            </thead>
            <tbody>
              {detail.data.channels.map((c, i) => {
                const stats = data.stats[i];
                const digits = catalog.data?.parameters.find((e) => e.name === c.parameter)?.digits ?? 2;
                return (
                  <tr key={c.parameter} className="border-t border-line">
                    <th scope="row" className="py-1 text-left font-normal">
                      {c.label} {c.unit && <span className="text-muted">({c.unit})</span>}
                    </th>
                    <td className="px-2 py-1">{number(stats?.minimum, digits)}</td>
                    <td className="px-2 py-1">{number(stats?.average, digits)}</td>
                    <td className="px-2 py-1">{number(stats?.maximum, digits)}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </section>
      )}

      {detail.data.markers.length > 0 && (
        <section>
          <h3 className="label mb-1">Marcas</h3>
          <ul className="flex flex-col gap-1">
            {detail.data.markers.map((m, i) => (
              <li key={i} className="flex flex-wrap items-center gap-3 text-sm">
                <span className="font-mono">{elapsed(m.timeMs)}</span>
                <span>{m.label}</span>
                <button
                  type="button"
                  className="button px-2 py-1 text-xs"
                  onClick={() => setRange({ from: Math.max(0, m.timeMs - 30_000), to: m.timeMs + 30_000 })}
                >
                  Ver ±30 s
                </button>
              </li>
            ))}
          </ul>
        </section>
      )}
    </div>
  );
}
