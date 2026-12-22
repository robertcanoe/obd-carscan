import { useSyncExternalStore } from "react";
import type { AppState, CableProgress, RecordingStatus, ScanProgress, TelemetrySample } from "../api/types";

export interface Toast {
  id: number;
  level: "info" | "ok" | "error";
  text: string;
  at: Date;
}

export interface LiveView {
  /** Panel elegido. */
  tab: number;
  /** Selección cambiada a mano; null si es la del panel. */
  custom: string[] | null;
  /** Parámetro → color de su gráfica; null = las de serie del panel. */
  charted: Record<string, number> | null;
  /** Segundos que se ven en las gráficas. */
  window: number;
}

export interface Store {
  /** WebSocket abierto con el servicio. */
  online: boolean;
  /** El programa se ha cerrado a propósito: no hay que volver a conectar. */
  closed: boolean;
  /** La clave de esta pestaña no sirve. */
  unauthorized: boolean;
  clientId: string | null;
  controller: boolean;
  app: AppState | null;
  scan: ScanProgress | null;
  /** La comprobación del cable en marcha. */
  cable: CableProgress | null;
  /** El escaneo que ha pedido esta ventana. */
  askedScan: { modules: string[] | null } | null;
  /** Escaneo pendiente de que el usuario confirme que el coche está parado. */
  stoppedQuestion: { modules: string[] | null } | null;
  sample: TelemetrySample | null;
  /** La grabación en marcha, según el servicio. */
  recording: RecordingStatus | null;
  /** Aumenta cuando cambian los datos guardados: las páginas vuelven a pedirlos. */
  version: number;
  /** Lo que se está mirando en «En vivo» (se conserva al cambiar de sección). */
  liveView: LiveView;
  /** La última vez que el coche se movía (ms), y si el modo de conducción se activó a mano. */
  movedAt: number | null;
  driving: boolean;
  toasts: Toast[];
  /** Avisos pasados, para la página Actividad. */
  history: Toast[];
}

const initial: Store = {
  online: false,
  closed: false,
  unauthorized: false,
  clientId: null,
  controller: false,
  app: null,
  scan: null,
  cable: null,
  askedScan: null,
  stoppedQuestion: null,
  sample: null,
  recording: null,
  version: 0,
  liveView: { tab: 0, custom: null, charted: null, window: 60 },
  movedAt: null,
  driving: false,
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
