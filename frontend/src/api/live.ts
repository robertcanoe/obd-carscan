import { number } from "../lib/format";
import { clearHistory, record } from "../state/history";
import { getStore, notify, update } from "../state/store";
import { resync } from "../state/subscription";
import { get } from "./client";
import { sessionKey } from "./key";
import type { AppState, ServerMessage, Session } from "./types";

let socket: WebSocket | null = null;
let retry = 1000;
let timer: number | undefined;

/** Mantiene abierto el WebSocket y refleja en el estado lo que envía el servicio. */
export function connectLive(): void {
  window.clearTimeout(timer);
  const key = sessionKey();
  if (!key) {
    update({ unauthorized: true });
    return;
  }

  const url = `${window.location.protocol === "https:" ? "wss" : "ws"}://${window.location.host}/ws`;
  socket = new WebSocket(url, ["obdcs.v1", `obdcs.key.${key}`]);
  socket.onmessage = (event) => handle(JSON.parse(event.data as string) as ServerMessage);
  socket.onclose = () => {
    update({
      online: false, controller: false, clientId: null, scan: null, cable: null, askedScan: null, stoppedQuestion: null,
    });
    if (getStore().closed) return;
    timer = window.setTimeout(reconnect, retry);
    retry = Math.min(retry * 2, 10_000);
  };
}

async function reconnect(): Promise<void> {
  // Si el servicio se ha reiniciado, la clave ha cambiado: se dice en lugar de insistir.
  try {
    await get<AppState>("/api/session");
  } catch {
    if (getStore().unauthorized) return;
  }

  connectLive();
}

export function takeControl(): void {
  socket?.send(JSON.stringify({ v: 1, type: "control.take" }));
}

export function handle(message: ServerMessage): void {
  switch (message.type) {
    case "ping":
      socket?.send(JSON.stringify({ v: 1, type: "heartbeat" }));
      return;
    case "hello":
      retry = 1000;
      update((s) => ({
        online: true,
        unauthorized: false,
        clientId: message.data.clientId,
        controller: message.data.controller,
        app: message.data.state,
        recording: message.data.state.recording,
        movedAt: message.data.state.session.moving ? Date.now() : s.movedAt,
        version: s.version + 1,
      }));
      resync();
      return;
    case "closing":
      update({ closed: true });
      return;
    case "control":
      update({ controller: message.data.controller });
      if (message.data.controller) resync();
      return;
    case "session": {
      const before = getStore().app?.session;
      announce(before, message.data);
      update((s) => (s.app
        ? { app: { ...s.app, session: message.data }, movedAt: message.data.moving ? Date.now() : s.movedAt }
        : {}));
      // Al volver la conexión o identificarse módulos, se retoma la lectura en vivo y cambia el catálogo.
      if (before && message.data.state === "connected"
        && (before.state !== "connected" || before.modules.length !== message.data.modules.length)) {
        update((s) => ({ version: s.version + 1 }));
        resync();
      }

      return;
    }
    case "car": {
      const { car, recognized } = message.data;
      // Lo que se estaba mirando en vivo era del otro coche.
      clearHistory();
      update((s) => ({
        app: s.app && { ...s.app, car },
        sample: null,
        liveView: { ...s.liveView, custom: null, charted: null },
        version: s.version + 1,
      }));
      if (recognized) notify("info", `El coche conectado es el ${car.name}: se muestran sus datos.`);
      return;
    }
    case "profile": {
      const before = getStore().app?.profile;
      if (before?.generating && !message.data.generating) {
        notify(message.data.available ? "ok" : "error",
          message.data.available ? "Datos de BMW generados." : (message.data.problem ?? "No se pudieron generar los datos de BMW."));
      }

      update((s) => (s.app ? { app: { ...s.app, profile: message.data }, version: s.version + 1 } : {}));
      return;
    }

    case "telemetry":
      record(message.data);
      update({ sample: message.data });
      return;
    case "alert": {
      const { label, kind, limit } = message.data;
      notify("error", `${label}: ${kind === "min" ? "por debajo" : "por encima"} de tu límite (${number(limit)}).`);
      return;
    }

    case "recording": {
      const { current, reason } = message.data;
      if (getStore().recording && !current) notify(reason ? "error" : "ok", reason ?? "Grabación guardada.");
      update((s) => ({ recording: current, version: current ? s.version : s.version + 1 }));
      return;
    }
    case "scan.progress":
      update({ scan: message.data });
      return;
    case "cable.progress":
      update({ cable: message.data });
      return;
    case "cable.done":
      update((s) => ({ cable: null, version: s.version + 1 }));
      notify(message.data.verdict === "good" || message.data.verdict === "occasional" ? "ok" : "error", message.data.summary);
      return;
    case "scan.done": {
      const { scanId, complete, problem, needsStoppedConfirmation } = message.data;
      const { askedScan } = getStore();
      const question = needsStoppedConfirmation ? askedScan : null;
      update((s) => ({ scan: null, askedScan: null, stoppedQuestion: question, version: s.version + 1 }));
      if (complete) notify("ok", "Escaneo terminado.");
      else if (!question) {
        notify("error", `${scanId === null ? "No se ha escaneado" : "Escaneo incompleto"}: ${problem ?? "sin detalle"}`);
      }

      return;
    }
  }
}

function announce(before: Session | undefined, after: Session): void {
  if (!before || before.state === after.state) return;
  if (before.state === "connected" && !after.wantsConnection) notify("info", "Desconectado del coche.");
  else if (before.state === "connected") notify("error", `Se ha perdido la conexión con el coche. ${after.problem ?? ""}`.trim());
  else if (after.state === "connected") notify("ok", "Conectado con el coche.");
}
