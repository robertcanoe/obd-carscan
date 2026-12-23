import type { ReactNode } from "react";
import type { SeverityLevel } from "../api/types";
import { Icon } from "./Icon";
import { SEVERITY } from "./status";

export function SeverityBadge({ level, reason }: { level: SeverityLevel; reason?: string }) {
  const severity = SEVERITY[level];
  return (
    <span className={`inline-flex items-center gap-1.5 text-sm font-semibold ${severity.tone}`} title={reason}>
      <Icon name={severity.icon} />
      Gravedad {severity.label.toLowerCase()}
    </span>
  );
}

export function Tag({ children }: { children: ReactNode }) {
  return <span className="inline-block rounded-md border border-line px-1.5 py-0.5 text-xs text-muted">{children}</span>;
}

export function Notice({ children, tone = "text-medium" }: { children: ReactNode; tone?: string }) {
  return (
    <p className={`flex items-start gap-2 text-sm ${tone}`}>
      <Icon name="info" className="mt-0.5 size-4" />
      <span>{children}</span>
    </p>
  );
}
