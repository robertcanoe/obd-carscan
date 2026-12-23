import { useState } from "react";
import { act, request } from "../../api/client";
import { update, useStore } from "../../state/store";
import { ConfirmDialog } from "../ConfirmDialog";

/** Cierra el programa, y no solo esta pestaña, sin tener que buscar su terminal. */
export function Shutdown() {
  const controller = useStore((s) => s.controller);
  const recording = useStore((s) => s.recording !== null);
  const scanning = useStore((s) => s.scan !== null);
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);

  async function close() {
    setBusy(true);
    if (await act(() => request("POST", "/api/shutdown"))) update({ closed: true });
    setBusy(false);
    setAsking(false);
  }

  return (
    <section className="card flex flex-col gap-2" aria-labelledby="cerrar">
      <h3 id="cerrar" className="label">
        Cerrar la aplicación
      </h3>
      <p className="text-sm text-muted">
        Al cerrar esta pestaña el programa sigue abierto. Con este botón se cierra del todo y suelta el cable.
      </p>
      <button type="button" className="button self-start" disabled={!controller} onClick={() => setAsking(true)}>
        Cerrar OBD CarScan
      </button>
      {asking && (
        <ConfirmDialog title="Cerrar OBD CarScan" confirm="Cerrar" busy={busy} onConfirm={() => void close()} onCancel={() => setAsking(false)}>
          <p>Para volver a usarlo, ábrelo desde el menú de aplicaciones.</p>
          {recording && <p>Hay una grabación en marcha: se guarda lo grabado hasta ahora.</p>}
          {scanning && <p>Hay un escaneo en marcha: se guarda como incompleto lo leído hasta ahora.</p>}
        </ConfirmDialog>
      )}
    </section>
  );
}
