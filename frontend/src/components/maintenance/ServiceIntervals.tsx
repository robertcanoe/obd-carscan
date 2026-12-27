import type { ServiceItem, ServiceView } from "../../api/types";
import { hex, when } from "../../lib/format";
import { useResource } from "../../state/useResource";
import { Notice } from "../Badges";
import { Icon } from "../Icon";
import { remaining } from "./text";

function Row({ item }: { item: ServiceItem }) {
  const overdue = item.remaining < 0;
  const percent = Math.min(100, Math.max(0, item.percentAvailable));
  return (
    <li className="flex flex-wrap items-center gap-x-4 gap-y-1 border-b border-line py-2 last:border-0">
      <div className="min-w-48 flex-1">
        <p className="font-medium">{item.label}</p>
        <p className="text-xs text-muted">
          {item.module} · {item.resetCount} reinicios
          {item.dueMonth !== null && item.dueYear !== null && ` · vence ${item.dueMonth}/${item.dueYear}`}
        </p>
      </div>
      <p className={`flex items-center gap-1.5 text-sm ${overdue ? "font-semibold text-high" : ""}`}>
        {overdue && <Icon name="triangleSolid" />}
        {remaining(item)}
      </p>
      <p className="flex w-32 items-center gap-2 text-sm">
        <span className="h-1.5 flex-1 overflow-hidden rounded-full bg-raised" aria-hidden="true">
          <span className="block h-full rounded-full bg-accent" style={{ width: `${percent}%` }} />
        </span>
        <span>
          {percent} %<span className="sr-only"> disponible</span>
        </span>
      </p>
    </li>
  );
}

/** Los intervalos que guardan DDE, DSC, cuadro y climatizador (F-41), o por qué en este coche no se leen. Solo lectura. */
export function ServiceIntervals() {
  const { data, error } = useResource<ServiceView>("/api/service");
  return (
    <section className="card flex flex-col gap-2" aria-labelledby="intervalos">
      <h3 id="intervalos" className="label">
        Intervalos de servicio
      </h3>
      {data && (
        <p className="text-sm text-muted">
          {data.unsupported ?? "Lo que guardan las centralitas en el último escaneo; la aplicación no los cambia. Todavía no se han comparado con los que muestra el cuadro de tu coche."}
        </p>
      )}
      {error && <Notice tone="text-high">{error}</Notice>}
      {!data && !error && <p className="text-muted">Cargando…</p>}
      {data && data.items.length > 0 && (
        <ul>
          {data.items.map((item) => (
            <Row key={`${item.address}-${item.kind}`} item={item} />
          ))}
        </ul>
      )}
      {data && (
        <ul className="text-xs text-muted">
          {data.sources.map((s) => (
            <li key={s.address}>
              {s.module} (0x{hex(s.address)}): {s.readAt ? `leído ${when(s.readAt)}` : (s.problem ?? "sin datos")}
              {s.readAt && s.problem && ` · después: ${s.problem}`}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
