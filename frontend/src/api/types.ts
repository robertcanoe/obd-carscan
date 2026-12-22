import type { components } from "./schema";

type Schema<T extends keyof components["schemas"]> = components["schemas"][T];

export type AppState = Schema<"AppStateResponse">;
export type Session = Schema<"SessionSnapshot">;
export type ProfileStatus = Schema<"ProfileStatus">;
export type Inventory = Schema<"InventoryView">;
export type ModuleSummary = Schema<"ModuleSummary">;
export type ModuleDetail = Schema<"ModuleDetailView">;
export type ModuleState = Schema<"ModuleState">;
export type Fault = Schema<"FaultView">;
export type ModuleFault = Schema<"ModuleFaultView">;
export type FaultStatus = Schema<"FaultStatusView">;
export type SeverityLevel = Schema<"SeverityLevel">;
export type SeverityRuleLine = Schema<"SeverityRuleLine">;
export type ScanSummary = Schema<"ScanSummary">;
export type Diff = Schema<"DiffView">;
export type PortReport = Schema<"PortReport">;
export type PortAdvice = Schema<"PortAdvice">;
export type SettingsResponse = Schema<"SettingsResponse">;
export type AuditEntry = Schema<"AuditEntry">;

/** Muestra de telemetría que llega por el WebSocket. */
export interface TelemetrySample {
  at: string;
  values: Record<string, number>;
  rate: number;
  problem: string | null;
}

export interface ScanProgress {
  jobId: string;
  module: number;
  modules: number;
  address: number | null;
  step: string;
}

export interface ScanDone {
  jobId: string;
  scanId: number | null;
  complete: boolean;
  problem: string | null;
}

export type ServerMessage =
  | { type: "hello"; data: { clientId: string; controller: boolean; state: AppState } }
  | { type: "ping" }
  | { type: "session"; data: Session }
  | { type: "profile"; data: ProfileStatus }
  | { type: "telemetry"; data: TelemetrySample }
  | { type: "scan.progress"; data: ScanProgress }
  | { type: "scan.done"; data: ScanDone }
  | { type: "control"; data: { controller: boolean } };
