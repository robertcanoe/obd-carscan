import { useState } from "react";
import { act, get } from "../../api/client";
import type { VehicleCard } from "../../api/types";
import { date, km, when } from "../../lib/format";
import { href } from "../../lib/router";
import { useStore } from "../../state/store";
import { useResource } from "../../state/useResource";
import { Notice } from "../Badges";

/** La ficha del vehículo (F-40): el bastidor no se pide hasta que se quiere ver. */
export function VehicleSummary() {
  const { data, error } = useResource<VehicleCard>("/api/vehicle");
  const car = useStore((s) => s.app?.car);
  const bmw = car?.needsBmwData ?? true;
  const [vin, setVin] = useState<string | null>(null);

  return (
    <section className="card flex flex-col gap-2" aria-labelledby="vehiculo">
      <h2 id="vehiculo" className="label">
        Vehículo
      </h2>
      {car && (
        <p className="text-sm">
          <span className="font-semibold">{car.name}</span> <span className="text-muted">· {car.body}, {car.year}</span>
        </p>
      )}
      {error && <Notice tone="text-high">{error}</Notice>}
      {data && (
        <>
          {data.vinMasked ? (
            <p className="flex flex-wrap items-center gap-2 text-sm">
              Bastidor <span className="font-mono">{vin ?? data.vinMasked}</span>
              <button
                type="button"
                className="button px-2 py-0.5 text-xs"
                onClick={() =>
                  vin ? setVin(null) : void act(async () => setVin((await get<{ vin: string }>("/api/vehicle/vin")).vin))
                }
              >
                {vin ? "Ocultar" : "Mostrar"}
              </button>
            </p>
          ) : (
            <p className="text-sm text-muted">Bastidor sin leer.</p>
          )}
          <p className="text-lg font-semibold">
            {data.odometerKm !== null ? km(data.odometerKm)
              : bmw || !data.lastScanAt ? "Kilometraje sin leer" : "Este coche no da el kilometraje"}
          </p>
          {data.engineSgbd && (
            <p className="text-sm text-muted">
              {bmw ? `DDE ${data.engineSgbd}` : "Motor"}
              {data.enginePartNumber && ` · pieza ${data.enginePartNumber}`}
              {data.engineProductionDate && ` · fabricada el ${date(data.engineProductionDate)}`}
            </p>
          )}
          <p className="text-xs text-muted">
            {data.odometerAt ? `Kilometraje leído ${when(data.odometerAt)}. ` : ""}
            {bmw && "El equipamiento de fábrica necesita ficheros de BMW."}
          </p>
          <p className="text-sm">
            <a className="underline" href={href("centralitas")}>
              Centralitas
            </a>
          </p>
        </>
      )}
    </section>
  );
}
