import type { Inventory, ModuleSummary } from "../api/types";
import { FilterSummary } from "../components/home/FilterSummary";
import { NextServices } from "../components/home/NextServices";
import { VehicleSummary } from "../components/home/VehicleSummary";
import { ModuleTile } from "../components/ModuleTile";
import { ScanControls } from "../components/ScanControls";
import { Notice } from "../components/Badges";
import { km, plural, when } from "../lib/format";
import { href } from "../lib/router";
import { useResource } from "../state/useResource";

function Totals({ modules }: { modules: ModuleSummary[] }) {
  const present = modules.reduce((sum, m) => sum + m.presentCount, 0);
  const stored = modules.reduce((sum, m) => sum + m.faultCount, 0);
  const unread = modules.filter((m) => m.state === "no_response" || m.state === "unreadable" || m.state === "not_scanned");
  if (modules.every((m) => m.state === "not_scanned")) {
    return <p className="text-2xl font-semibold">Aún no escaneado</p>;
  }

  return (
    <>
      <p className="text-3xl font-bold">{plural(present, "avería presente", "averías presentes")}</p>
      <p className="text-lg text-muted">{plural(stored, "guardada", "guardadas")}</p>
      {unread.length > 0 && (
        <Notice>
          {plural(unread.length, "centralita sin leer", "centralitas sin leer")}: el recuento puede estar incompleto.
        </Notice>
      )}
    </>
  );
}

export function Inicio() {
  const { data, error } = useResource<Inventory>("/api/modules");
  if (error) return <Notice tone="text-high">{error}</Notice>;
  if (!data) return <p className="text-muted">Cargando…</p>;

  const scan = data.lastScan;
  return (
    <div className="flex flex-col gap-4">
      <div className="grid gap-4 md:grid-cols-2">
        <section className="card" aria-labelledby="estado">
          <h2 id="estado" className="label mb-2">
            Estado general
          </h2>
          <Totals modules={data.modules} />
          <p className="mt-2 text-sm">
            <a className="underline" href={href("averias")}>
              Ver las averías
            </a>
            {scan && <span className="text-muted"> · según el escaneo de {when(scan.startedAt)}</span>}
          </p>
        </section>
        <section className="card flex flex-col gap-2" aria-labelledby="escaneo">
          <h2 id="escaneo" className="label">
            Último escaneo
          </h2>
          {scan ? (
            <>
              <p className="text-lg font-semibold">{when(scan.startedAt)}</p>
              <p className="text-sm text-muted">
                {plural(scan.modules - scan.modulesWithoutAnswer, "módulo leído", "módulos leídos")}
                {scan.modulesWithoutAnswer > 0 && (
                  <>
                    {" · "}
                    <a className="underline" href={href("centralitas")}>
                      {scan.modulesWithoutAnswer} sin respuesta
                    </a>
                  </>
                )}
                {scan.odometerKm !== null && ` · ${km(scan.odometerKm)}`}
              </p>
              {!scan.complete && <Notice>El escaneo quedó incompleto: {scan.problem ?? "sin detalle"}</Notice>}
            </>
          ) : (
            <p className="text-muted">Todavía no hay ninguno.</p>
          )}
          <ScanControls />
        </section>
      </div>
      <div className="grid gap-4 md:grid-cols-3">
        <VehicleSummary />
        <NextServices />
        <FilterSummary />
      </div>
      <section aria-labelledby="modulos">
        <h2 id="modulos" className="label mb-2">
          Centralitas
        </h2>
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-4 xl:grid-cols-6">
          {data.modules.map((module) => (
            <ModuleTile key={module.address} module={module} />
          ))}
        </div>
      </section>
    </div>
  );
}
