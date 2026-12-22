import { act, request } from "../api/client";
import { useStore } from "../state/store";
import { Icon } from "./Icon";

/** Botón de escanear, o el progreso con la opción de cancelar. Solo para la ventana con el control. */
export function ScanControls({ modules, label = "Escanear" }: { modules?: string[]; label?: string }) {
  const connected = useStore((s) => s.app?.session.state === "connected");
  const controller = useStore((s) => s.controller);
  const scan = useStore((s) => s.scan);

  if (scan) {
    return (
      <div className="flex flex-col gap-2" role="status" aria-live="polite">
        <progress
          className="h-2 w-full accent-(--accent)"
          max={scan.modules || undefined}
          value={scan.modules ? scan.module : undefined}
          aria-label="Progreso del escaneo"
        />
        <p className="text-sm text-muted">{scan.step}</p>
        {controller && (
          <button type="button" className="button self-start" onClick={() => act(() => request("DELETE", "/api/scans/current"))}>
            <Icon name="close" /> Cancelar
          </button>
        )}
      </div>
    );
  }

  const why = !connected
    ? "Conecta primero con el coche."
    : !controller
      ? "Otra ventana tiene el control."
      : null;
  return (
    <div className="flex flex-wrap items-center gap-2">
      <button
        type="button"
        className="button button-primary"
        disabled={why !== null}
        aria-describedby={why ? "scan-why" : undefined}
        onClick={() => act(() => request("POST", "/api/scans", modules ? { modules } : undefined))}
      >
        <Icon name="refresh" /> {label}
      </button>
      {why && (
        <span id="scan-why" className="text-sm text-muted">
          {why}
        </span>
      )}
    </div>
  );
}
