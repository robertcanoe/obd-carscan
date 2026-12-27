import type { components } from "./schema";

type Schema<T extends keyof components["schemas"]> = components["schemas"][T];

export type AppState = Schema<"AppStateResponse">;
export type Car = Schema<"CarView">;
export type Session = Schema<"SessionSnapshot">;
export type ProfileStatus = Schema<"ProfileStatus">;
export type Inventory = Schema<"InventoryView">;
export type ModuleSummary = Schema<"ModuleSummary">;
export type ModuleDetail = Schema<"ModuleDetailView">;
export type ModuleState = Schema<"ModuleState">;
export type Fault = Schema<"FaultView">;
export type ModuleFault = Schema<"ModuleFaultView">;
export type FaultStatus = Schema<"FaultStatusView">;
export type BmwText = Schema<"BmwText">;
export type SymptomReading = Schema<"SymptomReading">;
export type SeverityLevel = Schema<"SeverityLevel">;
export type SeverityRuleLine = Schema<"SeverityRuleLine">;
export type ScanSummary = Schema<"ScanSummary">;
export type Diff = Schema<"DiffView">;
export type PortReport = Schema<"PortReport">;
export type PortInfo = Schema<"PortInfo">;
export type PortAdvice = Schema<"PortAdvice">;
export type SettingsResponse = Schema<"SettingsResponse">;
export type AuditEntry = Schema<"AuditEntry">;
export type Catalog = Schema<"ParameterCatalog">;
export type CatalogEntry = Schema<"CatalogEntry">;
export type Panel = Schema<"Panel">;
export type PanelSet = Schema<"PanelSet">;
export type Threshold = Schema<"Threshold">;
export type RecordingStatus = Schema<"RecordingStatus">;
export type RecordingSummary = Schema<"RecordingSummary">;
export type RecordingDetail = Schema<"RecordingDetail">;
export type RecordingData = Schema<"RecordingData">;
export type VehicleCard = Schema<"VehicleCard">;
export type ServiceView = Schema<"ServiceView">;
export type ServiceItem = Schema<"ServiceItem">;
export type FilterView = Schema<"FilterView">;
export type MaintenanceView = Schema<"MaintenanceView">;
export type MaintenanceEntry = Schema<"MaintenanceEntry">;
export type EntryInput = Schema<"EntryInput">;
export type ReminderView = Schema<"ReminderView">;
export type ReminderState = Schema<"ReminderState">;
export type ImportResult = Schema<"ImportResult">;
export type Milestones = Schema<"MilestonesResponse">;
export type CarCheck = Schema<"CarCheck">;
export type SimulatorState = Schema<"SimulatorState">;
export type StoredCableCheck = Schema<"StoredCableCheck">;
export type CableVerdict = Schema<"CableVerdict">;
export type RepeatedReading = Schema<"RepeatedReading">;
export type RestoreSummary = Schema<"RestoreSummary">;
export type BackupStatus = Schema<"BackupStatus">;

/** Muestra de telemetría que llega por el WebSocket. */
export interface TelemetrySample {
  at: string;
  values: Record<string, number>;
  rate: number | null;
  problem: string | null;
}

/** Aviso de un límite puesto por el usuario. */
export interface ThresholdAlert {
  at: string;
  parameter: string;
  label: string;
  kind: "min" | "max";
  value: number;
  limit: number;
}

/** La grabación en marcha ha cambiado (o se ha detenido sola, con su motivo). */
export interface RecordingEvent {
  current: RecordingStatus | null;
  reason: string | null;
}

export interface ScanProgress {
  jobId: string;
  module: number;
  modules: number;
  address: number | null;
  step: string;
}

/** Por dónde va una comprobación del cable. */
export interface CableProgress {
  jobId: string;
  done: number;
  total: number;
}

export interface CableDone {
  jobId: string;
  /** null si no se ha podido guardar. */
  checkId: number | null;
  verdict: CableVerdict;
  summary: string;
}

export interface ScanDone {
  jobId: string;
  scanId: number | null;
  complete: boolean;
  problem: string | null;
  /** Se puede escanear si el usuario confirma que el coche está parado. */
  needsStoppedConfirmation: boolean;
}

export type ServerMessage =
  | { type: "hello"; data: { clientId: string; controller: boolean; state: AppState } }
  | { type: "ping" }
  | { type: "session"; data: Session }
  /** Se ha elegido otro coche o, al conectar, ha contestado el otro. */
  | { type: "car"; data: { car: Car; recognized: boolean } }
  | { type: "profile"; data: ProfileStatus }
  | { type: "telemetry"; data: TelemetrySample }
  | { type: "alert"; data: ThresholdAlert }
  | { type: "recording"; data: RecordingEvent }
  | { type: "scan.progress"; data: ScanProgress }
  | { type: "scan.done"; data: ScanDone }
  | { type: "cable.progress"; data: CableProgress }
  | { type: "cable.done"; data: CableDone }
  | { type: "closing"; data: Record<string, never> }
  | { type: "control"; data: { controller: boolean } };
