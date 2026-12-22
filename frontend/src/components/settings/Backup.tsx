import { useState } from "react";
import { act, download, upload } from "../../api/client";
import type { RestoreSummary } from "../../api/types";
import { number } from "../../lib/format";
import { update, useStore } from "../../state/store";
import { ConfirmDialog } from "../ConfirmDialog";

/** Copia y restauración de todos los datos de la aplicación (T-702). */
export function Backup() {
  const controller = useStore((s) => s.controller);
  const connected = useStore((s) => s.app?.session.wantsConnection ?? false);
  const [file, setFile] = useState<File | null>(null);
  const [busy, setBusy] = useState(false);
  const [restored, setRestored] = useState<RestoreSummary | null>(null);

  async function restore(copy: File) {
    setBusy(true);
    await act(async () => {
      setRestored(await upload<RestoreSummary>("/api/backup/restore", copy));
      update((s) => ({ version: s.version + 1 }));
    });
    setBusy(false);
    setFile(null);
  }

  return (
    <section className="card flex flex-col gap-2" aria-labelledby="copia">
      <h3 id="copia" className="label">
        Copia de seguridad
      </h3>
      <p className="text-sm text-muted">
        Escaneos, libro, grabaciones, ajustes y registro en un solo fichero. Lleva el bastidor de tu coche: guárdalo como
        un documento privado. El perfil del E90 no va dentro: en otro equipo se genera de nuevo. Una copia del simulador
        solo se restaura en el simulador.
      </p>
      <div className="flex flex-wrap gap-2">
        <button type="button" className="button" onClick={() => act(() => download("/api/backup", "obd-carscan-copia.sqlite"))}>
          Descargar copia
        </button>
        {controller && !connected && (
          <label className="button cursor-pointer focus-within:border-accent">
            Restaurar una copia…
            <input
              type="file"
              accept=".sqlite,application/vnd.sqlite3"
              className="sr-only"
              onChange={(e) => {
                setFile(e.target.files?.[0] ?? null);
                setRestored(null);
                e.target.value = "";
              }}
            />
          </label>
        )}
      </div>
      {connected && <p className="text-sm text-muted">Para restaurar una copia, desconecta antes el coche.</p>}
      {restored && (
        <p role="status" className="text-sm">
          Restaurado: {number(restored.scans)} escaneos, {number(restored.entries)} entradas del libro,{" "}
          {number(restored.reminders)} recordatorios y {number(restored.recordings)} grabaciones. Lo que había antes está en{" "}
          <code className="text-xs break-all">{restored.previousCopy}</code>.
        </p>
      )}
      {file && (
        <ConfirmDialog title="Restaurar la copia" confirm="Restaurar" busy={busy} onConfirm={() => void restore(file)} onCancel={() => setFile(null)}>
          <p>
            Todos los datos de esta instalación se sustituyen por los de «{file.name}». Antes se guarda una copia de los
            actuales en la carpeta de datos.
          </p>
          <p className="text-muted">
            Lo que se comprobó en el coche no viaja en una copia. Las comprobaciones de aquí se quedan, pero dejan de valer si
            la lectura en la que se apoyan ya no está.
          </p>
        </ConfirmDialog>
      )}
    </section>
  );
}
