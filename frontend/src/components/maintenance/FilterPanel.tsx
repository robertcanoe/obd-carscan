import type { FilterView } from "../../api/types";
import { km, number, when } from "../../lib/format";
import { href } from "../../lib/router";
import { useResource } from "../../state/useResource";
import { Notice, Tag } from "../Badges";

/** «sí», «no» o el número, si no es ninguno de los dos que documenta la base de datos. */
function flag(value: number | null): string {
  if (value === null) return "—";
  return value === 0 ? "no" : value === 1 ? "sí" : number(value);
}

/** El filtro de partículas según la última lectura (F-45). */
export function FilterPanel() {
  const { data, error } = useResource<FilterView>("/api/filter");
  const watch = [...new Set([...(data?.values.map((v) => v.name) ?? []), "IPDIP"])].join(",");
  return (
    <section className="card flex flex-col gap-3" aria-labelledby="filtro">
      <h3 id="filtro" className="label">
        Filtro de partículas
      </h3>
      {error && <Notice tone="text-high">{error}</Notice>}
      {!data && !error && <p className="text-muted">Cargando…</p>}
      {data?.problem && <Notice>La última lectura del filtro falló: {data.problem}</Notice>}
      {data && !data.readAt && (
        <p className="text-muted">Sin datos: hace falta escanear con la DDE identificada.</p>
      )}
      {data?.readAt && (
        <>
          <p className="text-sm text-muted">
            Leído {when(data.readAt)} de la {data.sgbd}.
          </p>
          <dl className="grid gap-x-4 gap-y-2 sm:grid-cols-2">
            {data.values.map((v) => (
              <div key={v.name} className="flex flex-col">
                <dt className="text-sm text-muted">{v.label}</dt>
                <dd className="flex items-baseline gap-2">
                  <span className="text-xl font-semibold">
                    {number(v.value, v.digits)}
                    {v.unit && <span className="text-sm font-normal text-muted"> {v.unit}</span>}
                  </span>
                  {!v.validated && <Tag>sin validar</Tag>}
                </dd>
              </div>
            ))}
          </dl>
          <p className="text-sm">
            Regeneración en curso: <strong>todavía no se puede saber</strong>. La base de datos no dice qué significa cada
            bit del registro de estado{data.statusRegister ? ` (${data.statusRegister})` : ""}.
          </p>
          <p className="text-sm">
            Regeneración solicitada: {flag(data.request)} · Regeneración bloqueada: {flag(data.block)} (sin validar)
          </p>
          {data.lastRegenerationsKm.length > 0 && (
            <p className="text-sm">
              Últimas regeneraciones a los {data.lastRegenerationsKm.map((value) => km(value)).join(", ")}.
            </p>
          )}
          <p className="text-sm">
            <a className="underline" href={href("vivo", "ver", watch)}>
              Ver en vivo
            </a>
          </p>
        </>
      )}
    </section>
  );
}
