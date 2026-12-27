import type { MaintenanceView, ServiceView } from "../../api/types";
import { plural, when } from "../../lib/format";
import { href } from "../../lib/router";
import { useResource } from "../../state/useResource";
import { Notice } from "../Badges";
import { remaining } from "../maintenance/text";

/** Los intervalos que antes vencen y los recordatorios que ya toca mirar. */
export function NextServices() {
  const service = useResource<ServiceView>("/api/service");
  const book = useResource<MaintenanceView>("/api/maintenance");
  const items = service.data?.items.slice(0, 3) ?? [];
  const pending = book.data?.reminders.filter((r) => r.state === "overdue" || r.state === "soon").length ?? 0;
  const error = service.error ?? book.error;

  return (
    <section className="card flex flex-col gap-2" aria-labelledby="servicios">
      <h2 id="servicios" className="label">
        Próximos servicios
      </h2>
      {error && <Notice tone="text-high">{error}</Notice>}
      {service.data && items.length === 0 && (
        <p className="text-sm text-muted">
          {service.data.unsupported ? "En este coche la aplicación no los lee. Puedes apuntar recordatorios." : "Sin intervalos: escanea el coche."}
        </p>
      )}
      <ul className="flex flex-col gap-1">
        {items.map((item) => (
          <li key={`${item.address}-${item.kind}`} className="flex justify-between gap-3 text-sm">
            <span>{item.label}</span>
            <span className={item.remaining < 0 ? "font-semibold text-high" : "text-muted"}>{remaining(item)}</span>
          </li>
        ))}
      </ul>
      {pending > 0 && <Notice>{plural(pending, "recordatorio vencido o próximo", "recordatorios vencidos o próximos")}.</Notice>}
      {items[0] && <p className="text-xs text-muted">Leídos {when(items[0].readAt)}.</p>}
      <p className="text-sm">
        <a className="underline" href={href("mantenimiento")}>
          Mantenimiento
        </a>
      </p>
    </section>
  );
}
