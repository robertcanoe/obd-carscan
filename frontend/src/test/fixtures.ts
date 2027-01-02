import type {
  AppState, Car, Catalog, CatalogEntry, Fault, FilterView, Inventory, MaintenanceView, ModuleSummary, PanelSet, ServiceView,
  Session, TelemetrySample, VehicleCard,
} from "../api/types";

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
    lowVoltage: false,
    speed: 0,
    speedAt: new Date().toISOString(),
    moving: false,
    modules: [0x12, 0x29],
    simulated: false,
    nextRetryAt: null,
    paused: false,
    adapter: null,
    ...change,
  };
}

const bmw = {
  make: "BMW", cable: "k_dcan", needsBmwData: true, engineName: "la DDE", engineAddress: 0x12, particulateFilter: true, unread: null,
} as const;

export const e90: Car = {
  ...bmw, id: "e90", version: "320d", chassis: "E90", year: "2009", body: "Berlina", name: "BMW 320d E90", intervals: true, milestones: true,
};

export const f31: Car = {
  ...bmw, id: "f31", version: "318d", chassis: "F31", year: "2015", body: "Touring", name: "BMW 318d F31", intervals: false, milestones: false,
};

export const rapid: Car = {
  id: "rapid", make: "Škoda", version: "Rapid", chassis: "1.2 TSI", year: "2017", body: "Cinco puertas", name: "Škoda Rapid 1.2 TSI",
  cable: "obd", needsBmwData: false, engineName: "la centralita del motor", engineAddress: 0x01, particulateFilter: false,
  intervals: false, milestones: false, unread: "De las que no aparecen no se sabe si están.",
};

export function appState(change: Partial<Session> = {}, car: Car = e90): AppState {
  return {
    version: "0.0.0",
    readOnly: true,
    car,
    cars: [e90, f31, rapid],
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
    recording: null,
  };
}

export function module(change: Partial<ModuleSummary> = {}): ModuleSummary {
  return {
    address: 0x12,
    shortName: "DDE",
    name: "Motor",
    safetyProtected: false,
    noWriteReason: null,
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

/** Una avería del filtro con su causa, como las describe la base de datos. */
export function fault(change: Partial<Fault> = {}): Fault {
  return {
    code: 0x4ce0,
    codeHex: "4CE0",
    status: { raw: 0xe1, presence: "active", testNotCompleted: false, warningLamp: true, present: true, permanent: false },
    severity: { level: "high", reason: "Activa, de las que encienden un testigo" },
    title: "Filtro de partículas: obstruido",
    titleUntranslated: false,
    original: "Ort",
    translation: { text: "Filtro de partículas", review: "automatic" },
    symptom: { original: "Art", translation: { text: "Obstruido", review: "automatic" }, specific: true, text: "Obstruido" },
    possibleCauses: [],
    extended: [],
    pCode: null,
    withheld: false,
    frequency: null,
    counter: null,
    urgency: null,
    records: [],
    knowledge: null,
    detailStatus: "ok",
    detailProblem: null,
    rawDetail: null,
    history: [],
    hint: null,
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
          vehicleId: 1,
          vinMasked: "··········1234",
          voltage: 12.4,
          note: null,
        }
      : null,
    modules,
    silent: [],
  };
}

export function entry(name: string, unit: string, label: string, change: Partial<CatalogEntry> = {}): CatalogEntry {
  return { name, id: 1, unit, label, original: `Prueba ${name}`, note: null, validatedAt: null, digits: 0, ...change };
}

export function catalog(): Catalog {
  return {
    available: true,
    problem: null,
    sgbd: "prueba",
    parameters: [
      entry("INMOT", "rpm", "Régimen del motor"),
      entry("IPLAD", "hPa", "Presión de carga"),
      entry("ITOEL", "°C", "Temperatura del aceite", { digits: 1 }),
    ],
  };
}

export const panels: PanelSet = { custom: false, panels: [{ name: "Motor", parameters: ["INMOT", "IPLAD"] }] };

export function sample(values: Record<string, number>, rate: number | null = 8.3): TelemetrySample {
  return { at: new Date().toISOString(), values, rate, problem: null };
}

export const vehicle: VehicleCard = {
  vinMasked: "··········1234", odometerKm: 187_654, odometerAt: "2026-12-20T18:00:00Z", engineSgbd: "d71n47c0",
  enginePartNumber: "9999003", engineProductionDate: "2009-03-12", lastScanAt: "2026-12-20T18:00:00Z", modules: 15,
};

export const service: ServiceView = {
  items: [
    {
      address: 0x60, module: "KOMBI", kind: 3, label: "Líquido de frenos", short: "Brfl", unit: "time", remaining: -12,
      percentAvailable: 0, resetCount: 3, totalThousandKm: 0, dueMonth: 12, dueYear: 2026, readAt: "2026-12-20T18:00:00Z",
    },
    {
      address: 0x12, module: "DDE", kind: 1, label: "Aceite de motor", short: "Oel", unit: "distance", remaining: 12_000,
      percentAvailable: 40, resetCount: 5, totalThousandKm: 30, dueMonth: null, dueYear: null, readAt: "2026-12-20T18:00:00Z",
    },
  ],
  sources: [
    { address: 0x12, module: "DDE", readAt: "2026-12-20T18:00:00Z", problem: null },
    { address: 0x29, module: "DSC", readAt: null, problem: "No contestó al escanear." },
  ],
};

const filterValue = (name: string, label: string, value: number, unit: string, digits = 0) =>
  ({ name, label, value, unit, digits, validated: false });

export const filter: FilterView = {
  readAt: "2026-12-20T18:00:00Z", sgbd: "d71n47c0", problem: null,
  values: [
    filterValue("IMRUP", "Masa de hollín en el filtro", 12.5, "g", 1),
    filterValue("IDSLRE", "Distancia desde la última regeneración", 170.7, "km"),
  ],
  lastRegenerationsKm: [187_483, 187_110],
  request: 0, block: 1, statusRegister: "0x00000000",
};

export const book: MaintenanceView = {
  entries: [
    { id: 4, date: "2026-11-02", km: 180_000, title: "Cambio de aceite", parts: "Filtro y aceite", cost: 89.5, notes: null, serviceKind: null },
  ],
  reminders: [
    {
      reminder: { id: 1, title: "Filtro de gasóleo", dueKm: 187_000, dueDate: null, intervalKm: 60_000, intervalMonths: null, doneAt: null },
      state: "overdue", kmLeft: -654, daysLeft: null,
    },
    {
      reminder: { id: 2, title: "ITV", dueKm: null, dueDate: "2027-01-01", intervalKm: null, intervalMonths: 12, doneAt: null },
      state: "soon", kmLeft: null, daysLeft: 10,
    },
  ],
  odometerKm: 187_654,
  odometerAt: "2026-12-20T18:00:00Z",
};
