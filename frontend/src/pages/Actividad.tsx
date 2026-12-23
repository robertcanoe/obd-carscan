import { act, download } from "../api/client";
import type { AuditEntry } from "../api/types";
import { Notice } from "../components/Badges";
import { Icon } from "../components/Icon";
import { describe } from "../lib/describe";
import { when } from "../lib/format";
import { useStore } from "../state/store";
import { useResource } from "../state/useResource";

function Notices() {
  const history = useStore((s) => s.history);
  return (
    <section className="card" aria-labelledby="avisos">
      <h3 id="avisos" className="text-lg font-bold">
        Avisos de esta sesión
      </h3>
      {history.length === 0 ? (
        <p className="text-sm text-muted">Ninguno todavía.</p>
      ) : (
        <ul className="mt-2 text-sm">
          {history.map((toast) => (
            <li key={toast.id} className="flex items-start gap-2 border-t border-line py-1">
              <Icon
                name={toast.level === "error" ? "triangle" : toast.level === "ok" ? "check" : "info"}
                className="mt-0.5 size-4"
              />
              <span className="text-muted">{toast.at.toLocaleTimeString("es-ES")}</span>
              <span>{toast.text}</span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function Register() {
  const { data, error } = useResource<AuditEntry[]>("/api/audit?limit=200");
  return (
    <section className="card" aria-labelledby="registro">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 id="registro" className="text-lg font-bold">
          Registro de operaciones
        </h3>
        <button type="button" className="button" onClick={() => act(() => download("/api/audit/export", "registro.json"))}>
          <Icon name="download" /> Exportar registro y telegramas
        </button>
      </div>
      <p className="mt-1 text-xs text-muted">No se puede editar ni borrar. El bastidor y los números de serie se ocultan.</p>
      {error && <Notice tone="text-high">{error}</Notice>}
      {data && (
        <div className="mt-2 overflow-x-auto">
          <table className="w-full text-sm">
            <thead>
              <tr className="text-left">
                <th scope="col" className="label py-1 pr-3">
                  Cuándo
                </th>
                <th scope="col" className="label py-1 pr-3">
                  Qué
                </th>
                <th scope="col" className="label py-1">
                  Detalle
                </th>
              </tr>
            </thead>
            <tbody>
              {data.map((entry) => (
                <tr key={entry.id} className="border-t border-line align-top">
                  <td className="py-1 pr-3 whitespace-nowrap">{when(entry.at)}</td>
                  <td className="py-1 pr-3">{entry.kind}</td>
                  <td className="py-1">
                    <span className="text-xs break-words text-muted">{describe(entry.detail)}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

export function Actividad() {
  return (
    <div className="flex flex-col gap-4">
      <h2 className="text-xl font-bold">Actividad</h2>
      <Notices />
      <Register />
    </div>
  );
}
