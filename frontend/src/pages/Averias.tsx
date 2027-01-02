import { useState } from "react";
import { act, download } from "../api/client";
import type { Diff, Inventory, ModuleFault, ScanSummary, SeverityLevel, SeverityRuleLine } from "../api/types";
import { Notice } from "../components/Badges";
import { FaultCard } from "../components/FaultCard";
import { Icon } from "../components/Icon";
import { ScanControls } from "../components/ScanControls";
import { ScanNote } from "../components/ScanNote";
import { presence, SEVERITY } from "../components/status";
import { hex, number, plural, when } from "../lib/format";
import { useStore } from "../state/store";
import { useResource } from "../state/useResource";

/** El mismo aviso que da el servicio mientras se escanea. */
const LOW_VOLTAGE = 12;

const LEVELS: SeverityLevel[] = ["high", "medium", "low", "info"];

function Rules() {
  const { data } = useResource<SeverityRuleLine[]>("/api/rules/severity");
  if (!data) return null;
  return (
    <details className="text-sm">
      <summary className="cursor-pointer text-muted">Cómo se calcula la gravedad</summary>
      <ul className="mt-2 flex flex-col gap-1">
        {data.map((rule) => (
          <li key={`${rule.level}-${rule.description}`} className={`flex items-start gap-2 ${SEVERITY[rule.level].tone}`}>
            <Icon name={SEVERITY[rule.level].icon} className="mt-0.5 size-4" />
            <span>
              <strong>{SEVERITY[rule.level].label}:</strong> <span className="text-ink">{rule.description}</span>
            </span>
          </li>
        ))}
      </ul>
    </details>
  );
}

function FaultList() {
  const faults = useResource<ModuleFault[]>("/api/faults");
  const inventory = useResource<Inventory>("/api/modules");
  const engine = useStore((s) => s.app?.car.engineAddress);
  const [level, setLevel] = useState<SeverityLevel | "">("");
  const [module, setModule] = useState("");
  const [onlyPresent, setOnlyPresent] = useState(false);
  if (faults.error) return <Notice tone="text-high">{faults.error}</Notice>;
  if (!faults.data || !inventory.data) return <p className="text-muted">Cargando…</p>;

  const all = faults.data;
  const modules = [...new Set(all.map((f) => f.moduleName))];
  const shown = all.filter(
    (f) =>
      (!level || f.fault.severity.level === level) &&
      (!module || f.moduleName === module) &&
      (!onlyPresent || f.fault.status.present),
  );
  const unread = inventory.data.modules.filter((m) => m.state !== "faults" && m.state !== "no_faults");
  const scanned = inventory.data.modules.some((m) => m.state !== "not_scanned");

  return (
    <div className="flex flex-col gap-3">
      {all.length > 0 && (
        <fieldset className="flex flex-wrap items-center gap-3">
          <legend className="sr-only">Filtros</legend>
          <label className="flex items-center gap-2 text-sm">
            Gravedad
            <select className="field" value={level} onChange={(e) => setLevel(e.target.value as SeverityLevel | "")}>
              <option value="">Todas</option>
              {LEVELS.map((value) => (
                <option key={value} value={value}>
                  {SEVERITY[value].label}
                </option>
              ))}
            </select>
          </label>
          <label className="flex items-center gap-2 text-sm">
            Centralita
            <select className="field" value={module} onChange={(e) => setModule(e.target.value)}>
              <option value="">Todas</option>
              {modules.map((name) => (
                <option key={name} value={name}>
                  {name}
                </option>
              ))}
            </select>
          </label>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={onlyPresent} onChange={(e) => setOnlyPresent(e.target.checked)} />
            Solo presentes
          </label>
          <span className="text-sm text-muted">
            {plural(shown.length, "avería", "averías")} de {all.length}
          </span>
        </fieldset>
      )}
      {!scanned ? (
        <p className="card text-muted">Aún no escaneado.</p>
      ) : (
        <>
          {all.length === 0 && (
            <p className="card">
              {unread.length === 0
                ? "Sin averías en las centralitas leídas."
                : "Ninguna avería en las centralitas que se han podido leer."}
            </p>
          )}
          {unread.length > 0 && (
            <Notice>
              Sin leer: {unread.map((m) => `${m.shortName} (${hex(m.address)})`).join(", ")}. No se puede saber si tienen
              averías.
            </Notice>
          )}
          {shown.map((entry) => (
            <FaultCard
              key={`${entry.address}-${entry.fault.code}`}
              fault={entry.fault}
              module={entry.moduleName}
              engine={entry.address === engine}
            />
          ))}
        </>
      )}
    </div>
  );
}

function Comparison({ from, to }: { from: number; to: number }) {
  const { data, error } = useResource<Diff>(`/api/scans/${from}/diff/${to}`);
  if (error) return <Notice tone="text-high">{error}</Notice>;
  if (!data) return <p className="text-muted">Comparando…</p>;
  if (data.problem) return <Notice>{data.problem}</Notice>;
  const sections = [
    ["new", "Nuevas", "triangle", "text-high"],
    ["gone", "Ya no están", "check", "text-ok"],
    ["persistent", "Siguen", "diamond", "text-muted"],
  ] as const;
  return (
    <div className="flex flex-col gap-3" data-testid="comparacion">
      <p className="text-sm text-muted">
        De {when(data.fromAt)} a {when(data.toAt)}
      </p>
      {data.modules.map((module) => (
        <div key={module.address} className="rounded-lg border border-line p-3">
          <h4 className="font-semibold">
            {module.shortName} <span className="text-xs text-muted">{hex(module.address)}</span>
          </h4>
          {!module.comparable ? (
            <Notice>No comparable: {module.reason}</Notice>
          ) : module.new.length + module.gone.length + module.persistent.length === 0 ? (
            <p className="text-sm text-muted">Sin averías en los dos escaneos.</p>
          ) : (
            sections.map(([key, label, icon, tone]) =>
              module[key].length === 0 ? null : (
                <div key={key} className="mt-1">
                  <p className={`flex items-center gap-1 text-sm font-medium ${tone}`}>
                    <Icon name={icon} /> {label}
                  </p>
                  <ul className="pl-6 text-sm">
                    {module[key].map((fault) => (
                      <li key={fault.code}>
                        <span className="font-mono">{fault.codeHex}</span> {fault.title ?? "Código sin texto"}
                        {fault.after && <span className="text-muted"> · {presence(fault.after)}</span>}
                      </li>
                    ))}
                  </ul>
                </div>
              ),
            )
          )}
        </div>
      ))}
    </div>
  );
}

/** Cuántos escaneos se ven sin pedirlo: la lista de años enteros taparía la comparación. */
const RECENT = 12;

function Scans() {
  const { data, error } = useResource<ScanSummary[]>("/api/scans");
  const [all, setAll] = useState(false);
  const [chosen, setChosen] = useState<{ from?: number; to?: number }>({});
  const [vin, setVin] = useState(false);
  if (error) return <Notice tone="text-high">{error}</Notice>;
  if (!data?.length) return <p className="text-muted">Todavía no hay escaneos guardados.</p>;

  // Los más recientes primero.
  const to = chosen.to ?? data[0].id;
  // Por defecto, con el anterior del mismo coche.
  const newest = data.find((scan) => scan.id === to) ?? data[0];
  const from = chosen.from ?? data.find((scan) => scan.id !== to && scan.vehicleId === newest.vehicleId)?.id;
  const several = new Set(data.map((scan) => scan.vehicleId)).size > 1;
  const car = (scan: ScanSummary) => scan.vinMasked?.slice(-4) ?? `sin bastidor, n.º ${scan.vehicleId}`;
  const label = (scan: ScanSummary, note = false) =>
    `${note && scan.note ? `${scan.note} · ` : ""}${when(scan.startedAt)}${scan.scope ? ` (solo ${scan.scope.map(hex).join(", ")})` : ""}${several ? ` · coche ${car(scan)}` : ""}`;

  return (
    <div className="flex flex-col gap-3">
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead>
            <tr className="text-left">
              <th scope="col" className="label py-1 pr-3">
                Fecha
              </th>
              <th scope="col" className="label py-1 pr-3">
                Módulos
              </th>
              <th scope="col" className="label py-1 pr-3">
                Averías
              </th>
              <th scope="col" className="label py-1 pr-3">
                Sin respuesta
              </th>
              <th scope="col" className="label py-1 pr-3">
                Batería
              </th>
              <th scope="col" className="label py-1 pr-3">
                Nota
              </th>
              <th scope="col" className="label py-1">
                Descargar
              </th>
            </tr>
          </thead>
          <tbody>
            {(all ? data : data.slice(0, RECENT)).map((scan) => (
              <tr key={scan.id} className="border-t border-line">
                <td className="py-1 pr-3">
                  {label(scan)}
                  {!scan.complete && <span className="ml-1 text-medium">(incompleto)</span>}
                </td>
                <td className="py-1 pr-3">{scan.modules}</td>
                <td className="py-1 pr-3">{scan.faults}</td>
                <td className="py-1 pr-3">{scan.modulesWithoutAnswer}</td>
                <td className={`py-1 pr-3 ${(scan.voltage ?? 99) < LOW_VOLTAGE ? "font-medium text-medium" : ""}`}>
                  {scan.voltage === null ? "—" : `${number(scan.voltage, 1)} V`}
                  {(scan.voltage ?? 99) < LOW_VOLTAGE && " · baja"}
                </td>
                <td className="py-1 pr-3">
                  <ScanNote scan={scan} />
                </td>
                <td className="py-1">
                  <span className="flex gap-1">
                    <button
                      type="button"
                      className="button px-2 py-1 text-xs"
                      aria-label={`Descargar el informe del escaneo de ${when(scan.startedAt)}`}
                      onClick={() => act(() => download(`/api/scans/${scan.id}/report?vin=${vin}`, "informe.html"))}
                    >
                      <Icon name="download" className="size-3.5" /> Informe
                    </button>
                    <button
                      type="button"
                      className="button px-2 py-1 text-xs"
                      aria-label={`Descargar en CSV las averías del escaneo de ${when(scan.startedAt)}`}
                      onClick={() => act(() => download(`/api/scans/${scan.id}/csv`, "averias.csv"))}
                    >
                      CSV
                    </button>
                  </span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {data.length > RECENT && !all && (
        <button type="button" className="button self-start" onClick={() => setAll(true)}>
          Ver los {data.length}
        </button>
      )}
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={vin} onChange={(e) => setVin(e.target.checked)} />
        Incluir el bastidor en el informe
      </label>
      <p className="text-xs text-muted">El informe se abre en cualquier navegador; desde él puedes imprimirlo como PDF.</p>
      {from !== undefined && (
        <div className="flex flex-col gap-2">
          <h3 className="font-semibold">Comparar dos escaneos</h3>
          <div className="flex flex-wrap gap-3 text-sm">
            <label className="flex items-center gap-2">
              Antes
              <select className="field" value={from} onChange={(e) => setChosen({ ...chosen, from: Number(e.target.value) })}>
                {data.map((scan) => (
                  <option key={scan.id} value={scan.id}>
                    {label(scan, true)}
                  </option>
                ))}
              </select>
            </label>
            <label className="flex items-center gap-2">
              Después
              <select className="field" value={to} onChange={(e) => setChosen({ ...chosen, to: Number(e.target.value) })}>
                {data.map((scan) => (
                  <option key={scan.id} value={scan.id}>
                    {label(scan, true)}
                  </option>
                ))}
              </select>
            </label>
          </div>
          {from === to ? (
            <p className="text-sm text-muted">Elige dos escaneos distintos.</p>
          ) : (
            <>
              <button
                type="button"
                className="button self-start"
                onClick={() => act(() => download(`/api/scans/${from}/diff/${to}/report`, "comparacion.html"))}
              >
                <Icon name="download" /> Descargar la comparación
              </button>
              <Comparison from={from} to={to} />
            </>
          )}
        </div>
      )}
    </div>
  );
}

export function Averias() {
  return (
    <div className="flex flex-col gap-6">
      <section className="flex flex-col gap-3" aria-labelledby="averias">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="averias" className="text-xl font-bold">
            Averías
          </h2>
          <ScanControls />
        </div>
        <Rules />
        <FaultList />
      </section>
      <section className="card flex flex-col gap-3" aria-labelledby="escaneos">
        <h2 id="escaneos" className="text-lg font-bold">
          Escaneos guardados
        </h2>
        <Scans />
      </section>
    </div>
  );
}
