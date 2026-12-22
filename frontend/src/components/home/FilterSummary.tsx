import type { FilterView } from "../../api/types";
import { number, when } from "../../lib/format";
import { href } from "../../lib/router";
import { useResource } from "../../state/useResource";
import { Notice, Tag } from "../Badges";

const SHOWN = ["IMRUP", "IDSLRE", "IKMZWREG"];

export function FilterSummary() {
  const { data, error } = useResource<FilterView>("/api/filter");
  const values = SHOWN.map((name) => data?.values.find((v) => v.name === name)).filter((v) => v !== undefined);

  return (
    <section className="card flex flex-col gap-2" aria-labelledby="filtro-resumen">
      <h2 id="filtro-resumen" className="label">
        Filtro de partículas
      </h2>
      {error && <Notice tone="text-high">{error}</Notice>}
      {data && !data.readAt && <p className="text-sm text-muted">Sin datos: escanea el coche.</p>}
      <ul className="flex flex-col gap-1">
        {values.map((v) => (
          <li key={v.name} className="flex justify-between gap-3 text-sm">
            <span>{v.label}</span>
            <span className="whitespace-nowrap">
              {number(v.value, v.digits)} {v.unit}
            </span>
          </li>
        ))}
      </ul>
      {data?.readAt && (
        <p className="flex items-center gap-2 text-xs text-muted">
          Leído {when(data.readAt)}. {values.some((v) => !v.validated) && <Tag>sin validar</Tag>}
        </p>
      )}
      <p className="text-sm">
        <a className="underline" href={href("mantenimiento")}>
          Detalle
        </a>
      </p>
    </section>
  );
}
