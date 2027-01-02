import { useState } from "react";
import { act, download, upload } from "../../api/client";
import type { BackupStatus, RestoreSummary } from "../../api/types";
import { number, plural, when } from "../../lib/format";
import { update, useStore } from "../../state/store";
import { useResource } from "../../state/useResource";
import { Notice } from "../Badges";
import { ConfirmDialog } from "../ConfirmDialog";

/** Si lo que hay está a salvo en otro sitio, dónde se guarda y qué copias ha hecho la aplicación sola. */
function Status() {
  const { data } = useResource<BackupStatus>("/api/backup/status");
  if (!data) return null;
  const missing = [
    data.scansSince > 0 && plural(data.scansSince, "escaneo", "escaneos"),
    data.entriesSince > 0 && plural(data.entriesSince, "entrada del libro", "entradas del libro"),
  ].filter(Boolean).join(" y ");
  return (
    <>
      {data.lastCopyAt === null ? (
        missing && <Notice>Todavía no has descargado ninguna copia. Solo en este ordenador: {missing}.</Notice>
      ) : missing ? (
        <Notice>
          Última copia: {when(data.lastCopyAt)}. Desde entonces, sin copiar: {missing}.
        </Notice>
      ) : (
        <p className="text-sm">Última copia: {when(data.lastCopyAt)}. No hay nada nuevo desde entonces.</p>
      )}
      <details className="text-sm">
        <summary className="cursor-pointer text-muted">Dónde están los datos</summary>
        <p className="mt-1">
          <code className="text-xs break-all">{data.folder}</code>
        </p>
        {data.automatic.length > 0 && (
          <>
            <p className="mt-2 text-muted">
              Copias que ha guardado la aplicación ahí mismo, antes de restaurar otra o de actualizar los datos. Para volver a una,
              cópiala a otra carpeta y restáurala. Llevan el bastidor; puedes borrarlas cuando no te hagan falta.
            </p>
            <ul className="mt-1">
              {data.automatic.map((copy) => (
                <li key={copy.name} className="text-xs">
                  <code className="break-all">{copy.name}</code> · {when(copy.at)} · {number(copy.bytes / 1e6, 1)} MB
                </li>
              ))}
            </ul>
          </>
        )}
      </details>
    </>
  );
}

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
        Escaneos, libro, grabaciones, ajustes y registro de todos los coches en un solo fichero. Lleva sus bastidores: guárdalo como
        un documento privado. Los datos de BMW no van dentro: en otro equipo se generan de nuevo. Una copia del simulador
        solo se restaura en el simulador.
      </p>
      <Status />
      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          className="button"
          onClick={() => act(async () => {
            await download("/api/backup", "obd-carscan-copia.sqlite");
            update((s) => ({ version: s.version + 1 }));
          })}
        >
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
