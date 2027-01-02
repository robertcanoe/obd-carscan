import type { ModuleSummary } from "../api/types";
import { hex, when } from "../lib/format";
import { href } from "../lib/router";
import { startScan } from "../state/scan";
import { useStore } from "../state/store";
import { Icon } from "./Icon";
import { moduleAppearance } from "./status";

/** Volver a leer un módulo que no ha contestado o cuyas averías no se pudieron leer. */
function Retry({ address, name }: { address: number; name: string }) {
  const enabled = useStore((s) => s.controller && s.app?.session.state === "connected" && !s.scan);
  return (
    <button
      type="button"
      className="button relative z-[1] self-start px-2 py-1 text-xs"
      disabled={!enabled}
      aria-label={`Reintentar ${name}`}
      onClick={() => void startScan([hex(address)])}
    >
      <Icon name="refresh" className="size-3.5" /> Reintentar
    </button>
  );
}

export function ModuleTile({ module, detailed = false }: { module: ModuleSummary; detailed?: boolean }) {
  const look = moduleAppearance(module);
  const bmw = useStore((s) => s.app?.car.needsBmwData ?? true);
  // La variante es el nombre que le dan las tablas de BMW. En los demás coches, lo que hay es el número de pieza.
  const identity = bmw
    ? `${module.identified ? `Variante ${module.sgbd}` : "No identificado"}${module.partNumber ? ` · pieza ${module.partNumber}` : ""}`
    : module.partNumber ? `Pieza ${module.partNumber}` : "No dice su pieza";
  return (
    <article className="card relative flex min-h-28 flex-col gap-2 hover:border-accent" data-state={module.state}>
      <span className="flex items-baseline justify-between gap-2">
        {/* El enlace cubre toda la tarjeta. */}
        <a href={href("centralitas", hex(module.address))} className="text-lg font-semibold after:absolute after:inset-0">
          {module.shortName}
        </a>
        <span className="text-xs text-muted">{hex(module.address)}</span>
      </span>
      {detailed && <span className="text-sm text-muted">{module.name}</span>}
      <span className={`mt-auto flex items-start gap-1.5 text-sm font-medium ${look.tone}`}>
        <Icon name={look.icon} className="mt-0.5 size-4" />
        {look.label}
      </span>
      {(module.state === "no_faults" || module.state === "faults") && (
        <span className="text-xs text-muted">Leído {when(module.readAt)}</span>
      )}
      {(module.state === "no_response" || module.state === "unreadable") && (
        <Retry address={module.address} name={module.shortName} />
      )}
      {detailed && module.readAt && <span className="text-xs text-muted">{identity}</span>}
    </article>
  );
}
