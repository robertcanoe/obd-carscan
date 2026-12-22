import type { CatalogEntry, Threshold } from "../../api/types";
import { day, number } from "../../lib/format";
import { useNow } from "../../lib/useNow";
import { pointsSince, useHistoryVersion } from "../../state/history";
import { useStore } from "../../state/store";
import { Tag } from "../Badges";
import { Icon } from "../Icon";
import { outside, summarize, type Reading } from "./readings";

/** Ventana de la que salen el mínimo y el máximo. */
const WINDOW = 300;

interface Props {
  names: string[];
  entries: Map<string, CatalogEntry>;
  thresholds: Threshold[];
  /** Parámetros en las gráficas y su color. */
  charted?: Record<string, number>;
  onToggleChart?: (name: string) => void;
  onRemove?: (name: string) => void;
  onValidate?: (name: string, validated: boolean) => void;
  /** Modo de conducción: cifras grandes, sin acciones. */
  big?: boolean;
}

function Value({ entry, reading, now, limit, big }: {
  entry: CatalogEntry;
  reading: Reading;
  now: number;
  limit: string | null;
  big: boolean;
}) {
  const seconds = reading.at === null ? null : Math.max(0, Math.round(now / 1000 - reading.at));
  const stale = seconds === null || seconds > 2;
  return (
    <div>
      {/* Un valor antiguo se apaga, pero sigue leyéndose con contraste AA, y el texto lo dice. */}
      <p className={`font-semibold ${stale ? "text-muted" : ""} ${big ? "text-6xl" : "text-3xl"}`}>
        {reading.value === null ? "—" : number(reading.value, entry.digits)}
        {entry.unit && (
          <>
            <wbr />
            <span className={`ml-1 text-muted ${big ? "text-2xl" : "text-base"}`}>{entry.unit}</span>
          </>
        )}
      </p>
      <p className={`text-xs ${stale && seconds !== null ? "text-medium" : "text-muted"}`}>
        {seconds === null ? "sin datos" : `${stale ? "sin actualizar · " : ""}hace ${seconds} s`}
      </p>
      {limit && (
        <p className="flex items-center gap-1 text-sm font-semibold text-high">
          <Icon name="triangle" className="size-3.5" />
          {limit}
        </p>
      )}
    </div>
  );
}

export function Readouts({ names, entries, thresholds, charted, onToggleChart, onRemove, onValidate, big = false }: Props) {
  useHistoryVersion();
  const now = useNow(500);
  const controller = useStore((s) => s.controller);
  const readings = summarize(pointsSince(now / 1000 - WINDOW), names);
  const limits = new Map(thresholds.map((t) => [t.parameter, t]));

  return (
    <ul className={`grid gap-3 ${big ? "grid-cols-2 lg:grid-cols-3" : "grid-cols-[repeat(auto-fill,minmax(12rem,1fr))]"}`}>
      {names.map((name) => {
        const entry = entries.get(name);
        if (!entry) return null;
        const reading = readings.get(name)!;
        const limit = outside(reading.value, limits.get(name));
        const slot = charted?.[name];
        return (
          <li key={name} className={`card flex flex-col gap-1 ${limit ? "border-high" : ""}`}>
            <div className="flex items-start gap-2">
              <h3 className="min-w-0 flex-1 text-sm font-medium wrap-anywhere" title={entry.original ?? name}>
                {slot !== undefined && (
                  <span
                    aria-hidden="true"
                    className="mr-1.5 inline-block h-0.5 w-3 rounded-full align-middle"
                    style={{ background: `var(--series-${slot + 1})` }}
                  />
                )}
                {entry.label ?? name}
              </h3>
              {onRemove && (
                <button type="button" className="text-muted hover:text-ink" aria-label={`Quitar ${entry.label ?? name}`} onClick={() => onRemove(name)}>
                  <Icon name="close" className="size-3.5" />
                </button>
              )}
            </div>
            <Value entry={entry} reading={reading} now={now} limit={limit} big={big} />
            {!big && (
              <>
                <p className="text-xs text-muted">
                  {reading.min === null ? "" : `mín. ${number(reading.min, entry.digits)} · máx. ${number(reading.max, entry.digits)} (5 min)`}
                </p>
                <div className="mt-auto flex flex-wrap items-center gap-2">
                  {entry.validatedAt ? <Tag>contrastado ({day(entry.validatedAt)})</Tag> : <Tag>sin validar</Tag>}
                  {entry.note && (
                    <span className="text-medium" title={entry.note}>
                      <Icon name="info" className="size-4" />
                      <span className="sr-only">{entry.note}</span>
                    </span>
                  )}
                </div>
                <div className="flex flex-wrap items-center gap-3 text-xs">
                  {onToggleChart && (
                    <label className="flex cursor-pointer items-center gap-1">
                      <input type="checkbox" checked={slot !== undefined} onChange={() => onToggleChart(name)} />
                      Gráfica
                    </label>
                  )}
                  {onValidate && controller && (
                    <button type="button" className="text-muted underline hover:text-ink" onClick={() => onValidate(name, !entry.validatedAt)}>
                      {entry.validatedAt ? "Retirar validación" : "Contrastado en el coche"}
                    </button>
                  )}
                </div>
              </>
            )}
          </li>
        );
      })}
    </ul>
  );
}
