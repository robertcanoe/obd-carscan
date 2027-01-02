import type { MaintenanceView } from "../api/types";
import { Notice } from "../components/Badges";
import { Entries } from "../components/maintenance/Entries";
import { FilterPanel } from "../components/maintenance/FilterPanel";
import { Reminders } from "../components/maintenance/Reminders";
import { ServiceIntervals } from "../components/maintenance/ServiceIntervals";
import { useStore } from "../state/store";
import { useResource } from "../state/useResource";

export function Mantenimiento() {
  const { data, error } = useResource<MaintenanceView>("/api/maintenance");
  const car = useStore((s) => s.app?.car);
  return (
    <div className="flex flex-col gap-4">
      <h2 className="text-xl font-bold">Mantenimiento</h2>
      <ServiceIntervals />
      {(car?.particulateFilter ?? true) && <FilterPanel />}
      {error && <Notice tone="text-high">{error}</Notice>}
      {!data && !error && <p className="text-muted">Cargando…</p>}
      {data && <Reminders book={data} />}
      {data && <Entries book={data} />}
      {(car?.needsBmwData ?? true) && (
        <p className="text-xs text-muted">
          El estado de la batería, el consumo en reposo y el equipamiento de fábrica necesitan ficheros de BMW que no hay:
          no están en la aplicación.
        </p>
      )}
    </div>
  );
}
