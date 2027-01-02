import { useState } from "react";
import { act, request } from "../api/client";
import type { Car } from "../api/types";
import { useStore } from "../state/store";

/** «318d F31», con la generación destacada; «Rapid 1.2 TSI», con el motor. */
export function CarName({ car }: { car: Car }) {
  return (
    <>
      {car.version} <span className="text-accent">{car.chassis}</span>
    </>
  );
}

/** El coche que se está viendo, y el cambio a los demás. Cada uno tiene sus lecturas, su libro y sus paneles. */
export function CarPicker() {
  const app = useStore((s) => s.app);
  const controller = useStore((s) => s.controller);
  const [busy, setBusy] = useState(false);
  if (!app) return <span className="text-lg font-bold tracking-tight">OBD CarScan</span>;

  const choose = async (car: Car) => {
    setBusy(true);
    await act(() => request("PUT", "/api/car", { id: car.id }));
    setBusy(false);
  };

  return (
    <div role="group" aria-label="Coche" className="flex overflow-hidden rounded-lg border border-line">
      {app.cars.map((car) => {
        const chosen = car.id === app.car.id;
        return (
          <button
            key={car.id}
            type="button"
            aria-pressed={chosen}
            disabled={!chosen && (!controller || busy)}
            title={`${car.name} · ${car.body}, ${car.year}`}
            className={`border-line px-3 py-1.5 whitespace-nowrap not-first:border-l ${
              chosen ? "bg-raised font-bold" : "cursor-pointer text-muted hover:text-ink disabled:cursor-not-allowed disabled:opacity-60"
            }`}
            onClick={() => (chosen ? undefined : void choose(car))}
          >
            {chosen ? <CarName car={car} /> : `${car.version} ${car.chassis}`}
          </button>
        );
      })}
    </div>
  );
}
