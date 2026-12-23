import { act, request } from "../api/client";
import { startScan } from "../state/scan";
import { useStore } from "../state/store";
import { Icon } from "./Icon";

/** Botón de escanear, o el progreso con la opción de cancelar. Solo para la ventana con el control. */
export function ScanControls({ modules, label = "Escanear" }: { modules?: string[]; label?: string }) {
  const state = useStore((s) => s.app?.session.state);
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

  const why = !controller
    ? "Otra ventana tiene el control."
    : state !== "connected"
      ? "Conecta primero con el coche."
      : null;
  // Una DDE sin corriente también es una avería que diagnosticar: el resto del coche puede contestar.
  if (state === "car_silent" && controller) {
    return (
      <div className="flex flex-col items-start gap-2">
        <p className="text-sm text-muted">
          La electrónica del motor no contesta. Pon el contacto; si ya lo está, puedes preguntar a las demás centralitas.
        </p>
        <button type="button" className="button" onClick={() => void startScan(modules ?? null)}>
          <Icon name="refresh" /> {modules ? label : "Preguntar a las demás"}
        </button>
      </div>
    );
  }

  return (
    <div className="flex flex-wrap items-center gap-2">
      <button
        type="button"
        className="button button-primary"
        disabled={why !== null}
        aria-describedby={why ? "scan-why" : undefined}
        onClick={() => void startScan(modules ?? null)}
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
