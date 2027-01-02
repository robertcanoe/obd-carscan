import type { Inventory, ModuleSummary } from "../api/types";
import { FilterSummary } from "../components/home/FilterSummary";
import { NextServices } from "../components/home/NextServices";
import { VehicleSummary } from "../components/home/VehicleSummary";
import { ModuleTile } from "../components/ModuleTile";
import { ScanControls } from "../components/ScanControls";
import { Notice } from "../components/Badges";
import { connector } from "../components/status";
import { km, number, plural, when } from "../lib/format";
import { href } from "../lib/router";
import { useStore } from "../state/store";
import { useResource } from "../state/useResource";

/** La primera vez, por dónde empezar. Desaparece con el primer escaneo. */
function GettingStarted() {
  const car = useStore((s) => s.app?.car);
  const profile = useStore((s) => s.app?.profile.available ?? false);
  const simulated = useStore((s) => s.app?.session.simulated ?? false);
  if (simulated) return null;
  return (
    <section className="card flex flex-col gap-2 border-accent" aria-labelledby="empezar">
      <h2 id="empezar" className="text-lg font-bold">
        Para empezar
      </h2>
      <ol className="flex list-decimal flex-col gap-1 pl-5 text-sm">
        {!profile && car?.needsBmwData && (
          <li>
            En <a className="underline" href={href("conexion")}>Conexión</a>, genera los datos de BMW. Hace falta internet, solo esta vez.
          </li>
        )}
        <li>
          Lee{" "}
          <a className="underline" href={href("ayuda", car?.cable === "obd" ? "primera-conexion-skoda" : "primera-conexion")}>
            la primera conexión con el coche
          </a>: qué mirar antes, qué esperar en cada paso y cuándo parar.
        </li>
        <li>
          Con el {connector(car)} y el coche delante, sigue los pasos de <a className="underline" href={href("conexion")}>Conexión</a>.
        </li>
      </ol>
      <p className="text-sm text-muted">
        Para conocer la aplicación sin cable, ciérrala y ábrela en una terminal con <code>obd-carscan --simulate</code>: usa un coche inventado.
      </p>
    </section>
  );
}

function Totals({ modules }: { modules: ModuleSummary[] }) {
  const present = modules.reduce((sum, m) => sum + m.presentCount, 0);
  // En la lista, «guardada» es la que ahora no está: el total no se puede llamar igual.
  const total = modules.reduce((sum, m) => sum + m.faultCount, 0);
  const unread = modules.filter((m) => m.state === "no_response" || m.state === "unreadable" || m.state === "not_scanned");
  if (modules.every((m) => m.state === "not_scanned")) {
    return <p className="text-2xl font-semibold">Aún no escaneado</p>;
  }

  return (
    <>
      <p className="text-3xl font-bold">{plural(present, "avería presente", "averías presentes")}</p>
      <p className="text-lg text-muted">
        {total === 0 ? "Ninguna en la memoria" : `${number(total)} en total, contando las guardadas`}
      </p>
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
  const diesel = useStore((s) => s.app?.car.particulateFilter ?? true);
  if (error) return <Notice tone="text-high">{error}</Notice>;
  if (!data) return <p className="text-muted">Cargando…</p>;

  const scan = data.lastScan;
  return (
    <div className="flex flex-col gap-4">
      {!scan && <GettingStarted />}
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
      <div className={`grid gap-4 ${diesel ? "md:grid-cols-3" : "md:grid-cols-2"}`}>
        <VehicleSummary />
        <NextServices />
        {diesel && <FilterSummary />}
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
