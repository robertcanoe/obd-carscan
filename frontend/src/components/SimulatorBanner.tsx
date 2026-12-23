import { act, request } from "../api/client";
import type { SimulatorState } from "../api/types";
import { update, useStore } from "../state/store";
import { useResource } from "../state/useResource";

/** En modo simulador se dice en todas las vistas que los datos son inventados. */
export function SimulatorBanner() {
  const simulated = useStore((s) => s.app?.session.simulated ?? false);
  if (!simulated) return null;
  return (
    <div className="flex flex-wrap items-center gap-3 rounded-lg border border-medium px-3 py-2 text-sm text-medium">
      <p className="font-semibold">MODO SIMULADOR: estos datos son inventados, no vienen de tu coche.</p>
      <CarSwitches />
    </div>
  );
}

/** El motor y el cargador del coche simulado cambian la tensión, el régimen y los demás valores en vivo. */
function CarSwitches() {
  const controller = useStore((s) => s.controller);
  const { data } = useResource<SimulatorState>("/api/simulator");
  if (!data) return null;
  // Solo lo que cambia: con el estado entero, dos pulsaciones seguidas desharían la primera.
  const change = (part: Partial<SimulatorState>) => void act(async () => {
    await request("PUT", "/api/simulator", part);
    update((s) => ({ version: s.version + 1 }));
  });
  return (
    <>
      <button
        type="button"
        className="button px-2 py-1 text-xs"
        disabled={!controller}
        onClick={() => change({ engineRunning: !data.engineRunning })}
      >
        {data.engineRunning ? "Parar el motor simulado" : "Arrancar el motor simulado"}
      </button>
      <button
        type="button"
        className="button px-2 py-1 text-xs"
        disabled={!controller}
        onClick={() => change({ chargerConnected: !data.chargerConnected })}
      >
        {data.chargerConnected ? "Quitar el cargador simulado" : "Conectar el cargador simulado"}
      </button>
    </>
  );
}
