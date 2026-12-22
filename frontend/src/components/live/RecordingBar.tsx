import { useState } from "react";
import { act, request } from "../../api/client";
import { elapsed, plural } from "../../lib/format";
import { href } from "../../lib/router";
import { useNow } from "../../lib/useNow";
import { useStore } from "../../state/store";

/** Grabar, marcar y detener (F-23). La grabación la hace el servicio: sigue aunque se cierre la pestaña. */
export function RecordingBar({ parameters }: { parameters: string[] }) {
  const recording = useStore((s) => s.recording);
  const controller = useStore((s) => s.controller);
  const connected = useStore((s) => s.app?.session.state === "connected");
  const now = useNow();
  const [label, setLabel] = useState("");

  if (recording) {
    return (
      <div className="card flex flex-wrap items-center gap-3 border-high" role="status">
        <span className="flex items-center gap-2 font-semibold text-high">
          <span aria-hidden="true" className="inline-block size-3 rounded-full bg-high" />
          Grabando {elapsed(now - new Date(recording.startedAt).getTime())}
        </span>
        <span className="text-sm text-muted">
          {recording.name} · {plural(recording.channels.length, "parámetro", "parámetros")} ·{" "}
          {plural(recording.markers, "marca", "marcas")}
        </span>
        {controller && (
          <span className="ml-auto flex flex-wrap items-center gap-2">
            <input
              className="field"
              value={label}
              maxLength={120}
              placeholder="Texto de la marca (opcional)"
              aria-label="Texto de la marca"
              onChange={(e) => setLabel(e.target.value)}
            />
            <button
              type="button"
              className="button"
              onClick={async () => {
                if (await act(() => request("POST", "/api/recordings/current/markers", { label: label || null }))) setLabel("");
              }}
            >
              Marcar un momento
            </button>
            <button type="button" className="button button-primary" onClick={() => act(() => request("POST", "/api/recordings/current/stop"))}>
              Detener
            </button>
          </span>
        )}
      </div>
    );
  }

  const why = !controller ? "Otra ventana tiene el control." : !connected ? "Conecta primero con el coche." : null;
  return (
    <div className="flex flex-wrap items-center gap-3">
      <button
        type="button"
        className="button button-primary"
        disabled={why !== null || parameters.length === 0}
        onClick={() => act(() => request("POST", "/api/recordings", { name: null, parameters }))}
      >
        Grabar
      </button>
      <span className="text-sm text-muted">
        {why ?? "Graba lo que se muestra. Sigue aunque cierres la pestaña; se detiene a las 4 horas o con la batería baja."}
      </span>
      <a className="ml-auto text-sm underline" href={href("vivo", "grabaciones")}>
        Grabaciones guardadas
      </a>
    </div>
  );
}
