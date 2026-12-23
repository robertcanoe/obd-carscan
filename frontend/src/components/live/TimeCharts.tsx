import { useEffect, useRef, useSyncExternalStore } from "react";
import uPlot from "uplot";
import "uplot/dist/uPlot.min.css";

export interface ChartSeries {
  key: string;
  label: string;
  unit: string | null;
  /** Color (0 a 5), fijo para cada parámetro: quitar otra serie no la repinta. */
  slot: number;
  digits: number;
}

export interface ChartMarker {
  t: number;
  label: string;
}

interface Props {
  series: ChartSeries[];
  /** Segundos. */
  times: number[];
  /** Una lista por serie, alineada con los tiempos; null es un hueco. */
  values: (number | null)[][];
  markers?: ChartMarker[];
  /** Tras ampliar arrastrando con el ratón (segundos). */
  onZoom?: (from: number, to: number) => void;
}

const HEIGHT = 170;
const CLOCK = new Intl.DateTimeFormat("es-ES", { hour: "2-digit", minute: "2-digit", second: "2-digit" });

function subscribeTheme(listener: () => void): () => void {
  const observer = new MutationObserver(listener);
  observer.observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });
  return () => observer.disconnect();
}

/** Las gráficas son un lienzo: al cambiar de tema hay que volver a crearlas con sus colores. */
function useThemeName(): string {
  return useSyncExternalStore(subscribeTheme, () => document.documentElement.dataset.theme ?? "dark");
}

function format(value: number | null | undefined, digits: number): string {
  return value === null || value === undefined ? "—" : value.toLocaleString("es-ES", { maximumFractionDigits: digits });
}

interface UnitProps extends Props {
  unit: string;
  theme: string;
}

/** Una gráfica por unidad: nunca dos escalas en el mismo eje vertical (T-304). */
function UnitChart({ unit, series, times, values, markers, onZoom, theme }: UnitProps) {
  const box = useRef<HTMLDivElement>(null);
  const plot = useRef<uPlot | null>(null);
  const latest = useRef({ markers, onZoom });
  const shape = JSON.stringify(series);

  useEffect(() => {
    latest.current = { markers, onZoom };
    plot.current?.redraw();
  }, [markers, onZoom]);

  useEffect(() => {
    const element = box.current;
    if (!element) return;
    const list = JSON.parse(shape) as ChartSeries[];
    const css = getComputedStyle(document.documentElement);
    const token = (name: string) => css.getPropertyValue(name).trim();
    const muted = token("--muted");
    const grid = { stroke: token("--line"), width: 1 };
    const digits = Math.max(...list.map((s) => s.digits));

    const options: uPlot.Options = {
      width: element.clientWidth || 600,
      height: HEIGHT,
      cursor: { sync: { key: "en-vivo" }, drag: { x: true, y: false } },
      scales: { x: { time: true } },
      series: [
        { label: "Hora", value: (_, t) => (t === null || t === undefined ? "—" : CLOCK.format(t * 1000)) },
        ...list.map((s) => ({
          label: s.label,
          stroke: token(`--series-${s.slot + 1}`),
          width: 2,
          points: { show: false },
          spanGaps: false,
          value: (_: uPlot, v: number | null) => format(v, s.digits),
        })),
      ],
      axes: [
        { stroke: muted, grid, ticks: grid, values: (_, ticks) => ticks.map((t) => CLOCK.format(t * 1000)) },
        { stroke: muted, grid, ticks: grid, size: 64, values: (_, ticks) => ticks.map((v) => format(v, digits)) },
      ],
      hooks: {
        setSelect: [
          (u) => {
            if (u.select.width <= 0) return;
            latest.current.onZoom?.(u.posToVal(u.select.left, "x"), u.posToVal(u.select.left + u.select.width, "x"));
          },
        ],
        draw: [
          (u) => {
            const { markers: marks } = latest.current;
            if (!marks?.length) return;
            const ctx = u.ctx;
            ctx.save();
            ctx.strokeStyle = muted;
            ctx.fillStyle = muted;
            ctx.lineWidth = 1.5 * devicePixelRatio;
            ctx.setLineDash([6 * devicePixelRatio, 4 * devicePixelRatio]);
            ctx.font = `${11 * devicePixelRatio}px system-ui`;
            for (const mark of marks) {
              const x = u.valToPos(mark.t, "x", true);
              if (x < u.bbox.left || x > u.bbox.left + u.bbox.width) continue;
              ctx.beginPath();
              ctx.moveTo(x, u.bbox.top);
              ctx.lineTo(x, u.bbox.top + u.bbox.height);
              ctx.stroke();
              ctx.fillText(mark.label, x + 4 * devicePixelRatio, u.bbox.top + 12 * devicePixelRatio);
            }

            ctx.restore();
          },
        ],
      },
    };

    const chart = new uPlot(options, [[], ...list.map(() => [])], element);
    plot.current = chart;
    const resize = new ResizeObserver(() => chart.setSize({ width: element.clientWidth || 600, height: HEIGHT }));
    resize.observe(element);
    return () => {
      resize.disconnect();
      chart.destroy();
      plot.current = null;
    };
  }, [shape, theme]);

  useEffect(() => {
    plot.current?.setData([times, ...values]);
  }, [times, values, shape, theme]);

  return (
    <figure className="card p-2">
      <figcaption className="label px-1">{unit || "sin unidad"}</figcaption>
      <div ref={box} role="img" aria-label={`Gráfica en ${unit || "sin unidad"}: ${series.map((s) => s.label).join(", ")}`} />
    </figure>
  );
}

export default function TimeCharts({ series, times, values, markers, onZoom }: Props) {
  const theme = useThemeName();
  const units = [...new Set(series.map((s) => s.unit ?? ""))];
  return (
    <div className="flex flex-col gap-2">
      {units.map((unit, index) => {
        const own = series.map((s, i) => ({ s, i })).filter(({ s }) => (s.unit ?? "") === unit);
        return (
          <UnitChart
            key={unit}
            unit={unit}
            theme={theme}
            series={own.map(({ s }) => s)}
            times={times}
            values={own.map(({ i }) => values[i])}
            markers={index === 0 ? markers : markers?.map((m) => ({ t: m.t, label: "" }))}
            onZoom={onZoom}
          />
        );
      })}
    </div>
  );
}
