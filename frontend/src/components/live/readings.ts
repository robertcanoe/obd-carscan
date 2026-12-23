import type { Threshold } from "../../api/types";
import { number } from "../../lib/format";
import type { Point } from "../../state/history";

export interface Reading {
  value: number | null;
  /** Segundos; null si no ha llegado nunca. */
  at: number | null;
  min: number | null;
  max: number | null;
}

/** Último valor, mínimo y máximo de cada parámetro en las lecturas dadas. */
export function summarize(points: readonly Point[], names: readonly string[]): Map<string, Reading> {
  const readings = new Map<string, Reading>(names.map((n) => [n, { value: null, at: null, min: null, max: null }]));
  for (const point of points) {
    for (const name of names) {
      const value = point.values[name];
      if (value === undefined) continue;
      const reading = readings.get(name)!;
      reading.value = value;
      reading.at = point.t;
      reading.min = reading.min === null ? value : Math.min(reading.min, value);
      reading.max = reading.max === null ? value : Math.max(reading.max, value);
    }
  }

  return readings;
}

/** Inserta un hueco donde pasaron más de 2 s sin lecturas: un valor ausente no se une ni se pinta a cero. */
export function toSeries(points: readonly Point[], names: readonly string[]): [number[], (number | null)[][]] {
  const times: number[] = [];
  const values = names.map(() => [] as (number | null)[]);
  let last: number | null = null;
  for (const point of points) {
    if (last !== null && point.t - last > 2) {
      times.push(last + 0.001);
      values.forEach((v) => v.push(null));
    }

    times.push(point.t);
    names.forEach((name, i) => values[i].push(point.values[name] ?? null));
    last = point.t;
  }

  return [times, values];
}

/** El aviso de un valor fuera de los límites del usuario, o null. */
export function outside(value: number | null, threshold: Threshold | undefined): string | null {
  if (value === null || !threshold) return null;
  if (threshold.minimum !== null && value < threshold.minimum) return `por debajo de ${number(threshold.minimum)}`;
  if (threshold.maximum !== null && value > threshold.maximum) return `por encima de ${number(threshold.maximum)}`;
  return null;
}
