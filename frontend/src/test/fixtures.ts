import type { AppState, Inventory, ModuleSummary, Session } from "../api/types";

/** Datos inventados para las pruebas de la interfaz. */
export function session(change: Partial<Session> = {}): Session {
  return {
    state: "connected",
    busy: false,
    activity: null,
    port: "/dev/ttyUSB0",
    wantsConnection: true,
    problem: null,
    since: "2026-01-02T10:00:00+00:00",
    voltage: 12.4,
    voltageAt: new Date().toISOString(),
    speed: 0,
    speedAt: new Date().toISOString(),
    modules: [0x12, 0x29],
    simulated: false,
    nextRetryAt: null,
    ...change,
  };
}

export function appState(change: Partial<Session> = {}): AppState {
  return {
    version: "0.0.0",
    session: session(change),
    profile: {
      available: true,
      problem: null,
      path: "/tmp/perfil.sqlite",
      generatedAt: "2026-01-01T10:00:00+00:00",
      sourceSha256: "0".repeat(64),
      generating: false,
      step: null,
      progress: null,
    },
    telemetry: [],
  };
}

export function module(change: Partial<ModuleSummary> = {}): ModuleSummary {
  return {
    address: 0x12,
    shortName: "DDE",
    name: "Motor",
    safetyProtected: false,
    state: "no_faults",
    identified: true,
    sgbd: "prueba",
    immature: false,
    partNumber: "0000000",
    productionDate: null,
    faultCount: 0,
    presentCount: 0,
    worstSeverity: null,
    readAt: "2026-01-02T10:00:00+00:00",
    scanId: 1,
    problem: null,
    lastAnswered: null,
    ...change,
  };
}

export function inventory(modules: ModuleSummary[], scanned = true): Inventory {
  return {
    lastScan: scanned
      ? {
          id: 1,
          startedAt: "2026-01-02T10:00:00+00:00",
          finishedAt: "2026-01-02T10:01:00+00:00",
          complete: true,
          problem: null,
          modules: modules.length,
          faults: modules.reduce((sum, m) => sum + m.faultCount, 0),
          modulesWithoutAnswer: modules.filter((m) => m.state === "no_response").length,
          odometerKm: 100000,
          scope: null,
        }
      : null,
    modules,
  };
}
