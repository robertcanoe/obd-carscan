import { useSyncExternalStore } from "react";
import type { TelemetrySample } from "../api/types";

/** Una lectura en vivo, con la hora en segundos (la que usa el eje de las gráficas). */
export interface Point {
  t: number;
  values: Record<string, number>;
}

/** Diez minutos a 10 lecturas por segundo. */
export const MAX_POINTS = 6000;

let points: Point[] = [];
let version = 0;
const listeners = new Set<() => void>();

function changed(): void {
  version++;
  listeners.forEach((listener) => listener());
}

/** Guarda una muestra; las que solo traen un problema no añaden datos (la gráfica deja un hueco). */
export function record(sample: TelemetrySample): void {
  if (sample.problem) return;
  points.push({ t: new Date(sample.at).getTime() / 1000, values: sample.values });
  if (points.length > MAX_POINTS) points = points.slice(points.length - MAX_POINTS);
  changed();
}

export function clearHistory(): void {
  points = [];
  changed();
}

/** Las lecturas desde un instante (segundos). */
export function pointsSince(from: number): Point[] {
  let start = points.length;
  while (start > 0 && points[start - 1].t >= from) start--;
  return points.slice(start);
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Se vuelve a pintar con cada muestra nueva. */
export function useHistoryVersion(): number {
  return useSyncExternalStore(subscribe, () => version);
}
