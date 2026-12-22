import { useStore } from "../state/store";

/** En modo simulador se dice en todas las vistas que los datos son inventados. */
export function SimulatorBanner() {
  const simulated = useStore((s) => s.app?.session.simulated ?? false);
  if (!simulated) return null;
  return (
    <p className="rounded-lg border border-medium px-3 py-2 text-sm font-semibold text-medium">
      MODO SIMULADOR: estos datos son inventados, no vienen de tu coche.
    </p>
  );
}
