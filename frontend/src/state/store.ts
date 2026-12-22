import { useSyncExternalStore } from "react";
import type { AppState, ScanProgress, TelemetrySample } from "../api/types";

export interface Toast {
  id: number;
  level: "info" | "ok" | "error";
  text: string;
  at: Date;
}

export interface Store {
  /** WebSocket abierto con el servicio. */
  online: boolean;
  /** La clave de esta pestaña no sirve. */
  unauthorized: boolean;
  clientId: string | null;
  controller: boolean;
  app: AppState | null;
  scan: ScanProgress | null;
  sample: TelemetrySample | null;
  /** Aumenta cuando cambian los datos guardados: las páginas vuelven a pedirlos. */
  version: number;
  toasts: Toast[];
  /** Avisos pasados, para la página Actividad. */
  history: Toast[];
}

const initial: Store = {
  online: false,
  unauthorized: false,
  clientId: null,
  controller: false,
  app: null,
  scan: null,
  sample: null,
  version: 0,
  toasts: [],
  history: [],
};

let state = initial;
let nextToast = 1;
const listeners = new Set<() => void>();

export function getStore(): Store {
  return state;
}

export function update(change: Partial<Store> | ((current: Store) => Partial<Store>)): void {
  state = { ...state, ...(typeof change === "function" ? change(state) : change) };
  listeners.forEach((listener) => listener());
}

export function resetStore(): void {
  state = initial;
  listeners.forEach((listener) => listener());
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function useStore<T>(select: (store: Store) => T): T {
  return useSyncExternalStore(subscribe, () => select(state));
}

export function notify(level: Toast["level"], text: string): void {
  const toast = { id: nextToast++, level, text, at: new Date() };
  update((s) => ({ toasts: [...s.toasts.slice(-3), toast], history: [toast, ...s.history].slice(0, 100) }));
}

export function dismiss(id: number): void {
  update((s) => ({ toasts: s.toasts.filter((t) => t.id !== id) }));
}
