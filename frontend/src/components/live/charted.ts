import type { CatalogEntry } from "../../api/types";
import type { ChartSeries } from "./TimeCharts";

export const MAX_CHARTED = 6;

/** Gráficas de serie de cada panel: las parejas consigna y real juntas. */
const DEFAULTS: Record<string, string[]> = {
  Motor: ["INMOT", "OBD_PID0D_VehV_vSens", "PID_0C", "PID_0D"],
  Turbo: ["IPLAD", "SPLAD", "ILMMG", "SLMMG"],
  "Filtro de partículas": ["IPDIP", "IMRUP", "ITAVO", "ITAVP1"],
  "Turbo y admisión": ["PID_0B", "PID_33", "PID_70_BC", "PID_70_DE"],
  "Mezcla y encendido": ["PID_06", "PID_07"],
};

export function defaultCharted(panel: string | null, names: string[]): Record<string, number> {
  const wanted = panel === null ? names : (DEFAULTS[panel] ?? names.slice(0, 2));
  return Object.fromEntries(wanted.filter((n) => names.includes(n)).slice(0, MAX_CHARTED).map((n, i) => [n, i]));
}

/** Añade o quita una gráfica; null si ya no caben más. */
export function toggleCharted(charted: Record<string, number>, name: string): Record<string, number> | null {
  if (name in charted) {
    return Object.fromEntries(Object.entries(charted).filter(([n]) => n !== name));
  }

  const used = new Set(Object.values(charted));
  const slot = Array.from({ length: MAX_CHARTED }, (_, i) => i).find((i) => !used.has(i));
  return slot === undefined ? null : { ...charted, [name]: slot };
}

export function chartSeries(charted: Record<string, number>, entries: Map<string, CatalogEntry>): ChartSeries[] {
  return Object.entries(charted)
    .sort(([, a], [, b]) => a - b)
    .flatMap(([name, slot]) => {
      const entry = entries.get(name);
      return entry ? [{ key: name, label: entry.label ?? name, unit: entry.unit, slot, digits: entry.digits }] : [];
    });
}
