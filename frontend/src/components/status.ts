import type { FaultStatus, ModuleSummary, Session, SeverityLevel } from "../api/types";
import { plural } from "../lib/format";
import type { IconName } from "./Icon";

export interface Appearance {
  icon: IconName;
  label: string;
  tone: string;
}

export const SEVERITY: Record<SeverityLevel, Appearance> = {
  high: { icon: "triangleSolid", label: "Alta", tone: "text-high" },
  medium: { icon: "triangle", label: "Media", tone: "text-medium" },
  low: { icon: "diamond", label: "Baja", tone: "text-low" },
  info: { icon: "info", label: "Informativa", tone: "text-muted" },
};

export function presence(status: FaultStatus): string {
  switch (status.presence) {
    case "active":
      return "Presente";
    case "pending":
      return "Pendiente";
    case "stored":
      return "Guardada";
    default:
      return "No producida";
  }
}

/** Los cinco estados de 8.6, distinguibles por icono y texto además del color. */
export function moduleAppearance(module: ModuleSummary): Appearance {
  switch (module.state) {
    case "not_scanned":
      return { icon: "dash", label: "Aún no escaneado", tone: "text-muted" };
    case "no_response":
      return { icon: "circle", label: "No ha contestado", tone: "text-medium" };
    case "unreadable":
      return { icon: "question", label: "Averías sin leer", tone: "text-medium" };
    case "no_faults":
      return { icon: "check", label: "Sin averías", tone: "text-ok" };
    case "faults": {
      const severity = SEVERITY[module.worstSeverity ?? "info"];
      return {
        icon: severity.icon,
        label: `${plural(module.faultCount, "avería", "averías")} · gravedad ${severity.label.toLowerCase()}`,
        tone: severity.tone,
      };
    }
  }
}

export function describeSession(session: Session | undefined): Appearance {
  switch (session?.state) {
    case "connected": {
      const others = session.modules.length - 1;
      const main = session.modules.includes(0x12) ? "DDE" : "centralitas";
      return {
        icon: "dot",
        label: others > 0 ? `Conectado · ${main}, ${others} más` : `Conectado · ${main}`,
        tone: "text-ok",
      };
    }
    case "car_silent":
      return {
        icon: "circle",
        label: session.paused ? "El coche no contesta · búsqueda en pausa" : "El coche no contesta",
        tone: "text-medium",
      };
    case "cable_ready":
      return { icon: "circle", label: "Cable en el USB, sin respuesta del coche", tone: "text-medium" };
    case "cable_blocked":
      return { icon: "triangle", label: "El cable no se puede abrir", tone: "text-high" };
    default:
      // Sin haber pedido la conexión no se sabe si hay cable: decir que falta confundiría.
      return { icon: "dash", label: session?.wantsConnection ? "Sin cable" : "Sin conectar", tone: "text-muted" };
  }
}
