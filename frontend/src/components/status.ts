import type { CableVerdict, Car, FaultStatus, ModuleSummary, Session, SeverityLevel, StoredCableCheck } from "../api/types";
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

export const CABLE_VERDICT: Record<CableVerdict, Appearance> = {
  good: { icon: "check", label: "Bien", tone: "text-ok" },
  occasional: { icon: "check", label: "Sirve, con algún fallo", tone: "text-medium" },
  unreliable: { icon: "triangleSolid", label: "No es de fiar", tone: "text-high" },
  car_silent: { icon: "circle", label: "El coche no contesta", tone: "text-medium" },
  no_echo: { icon: "circle", label: "Sin corriente", tone: "text-medium" },
  interrupted: { icon: "dash", label: "Sin terminar", tone: "text-muted" },
};

/** Con qué se conecta cada coche: los BMW, con un cable; el Škoda, con un adaptador. */
export const connector = (car: Car | undefined) => (car?.cable === "obd" ? "adaptador" : "cable");

/** Con este resultado ya se puede leer con el cable. */
export const cablePassed = (check: StoredCableCheck | undefined) =>
  check?.result.verdict === "good" || check?.result.verdict === "occasional";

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

export function describeSession(session: Session | undefined, car?: Car): Appearance {
  const thing = connector(car);
  switch (session?.state) {
    case "connected": {
      const others = session.modules.length - 1;
      const main = !session.modules.includes(car?.engineAddress ?? 0x12) ? "centralitas" : thing === "cable" ? "DDE" : "motor";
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
      return {
        icon: "circle",
        label: `${thing === "cable" ? "Cable" : "Adaptador"} en el USB, sin respuesta del coche`,
        tone: "text-medium",
      };
    case "cable_blocked":
      return { icon: "triangle", label: `El ${thing} no se puede ${thing === "cable" ? "abrir" : "usar"}`, tone: "text-high" };
    default:
      // Sin haber pedido la conexión no se sabe si hay cable: decir que falta confundiría.
      return { icon: "dash", label: session?.wantsConnection ? `Sin ${thing}` : "Sin conectar", tone: "text-muted" };
  }
}
