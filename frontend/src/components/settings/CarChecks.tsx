import { useState } from "react";
import { act, request } from "../../api/client";
import type { Milestones } from "../../api/types";
import { when } from "../../lib/format";
import { update, useStore } from "../../state/store";
import { useResource } from "../../state/useResource";
import { Notice } from "../Badges";
import { ConfirmDialog } from "../ConfirmDialog";

const CHECKS = [
  ["intervalsMatch", "Los intervalos de servicio coinciden con los del cuadro."],
  ["lampTestMatch", "Al quitar una bombilla de la matrícula, el FRM la señala, y al ponerla deja de estar presente."],
  ["scanMatches", "El escaneo coincide con otra herramienta (Deep OBD o ISTA) en módulos, códigos y estado."],
  ["engineCodesMatch", "Los códigos P de la DDE coinciden con los de esa herramienta (se mostrarán)."],
] as const;

type Checks = Record<(typeof CHECKS)[number][0], boolean>;

/** Lo que el usuario declara haber comprobado en el coche: de ello depende que se ofrezcan las escrituras. */
export function CarChecks() {
  const { data } = useResource<Milestones>("/api/milestones");
  if (!data) return null;
  return <Form key={data.hito2?.at ?? "sin declarar"} data={data} />;
}

function refresh() {
  update((s) => ({ version: s.version + 1 }));
}

function Form({ data }: { data: Milestones }) {
  const controller = useStore((s) => s.controller);
  const [checks, setChecks] = useState<Checks>({
    intervalsMatch: data.hito2?.intervalsMatch ?? false,
    lampTestMatch: data.hito2?.lampTestMatch ?? false,
    scanMatches: data.hito2?.scanMatches ?? false,
    engineCodesMatch: data.hito2?.engineCodesMatch ?? false,
  });
  const [asking, setAsking] = useState(false);
  const passes = checks.intervalsMatch && checks.lampTestMatch && checks.scanMatches;

  async function save() {
    setAsking(false);
    await act(async () => {
      await request("PUT", "/api/milestones/hito2", checks);
      refresh();
    });
  }

  return (
    <fieldset className="card flex flex-col gap-2">
      <legend className="label px-1">Comprobaciones en tu coche</legend>
      {data.simulated && <Notice>En el simulador se puede borrar sin declarar nada: no hay ningún coche.</Notice>}
      <p className="text-sm text-muted">
        Borrar averías escribe en la centralita y no aparece hasta que compruebes en tu coche que la aplicación lee bien
        (hito 2). Márcalo solo si lo has hecho.
      </p>
      {CHECKS.map(([name, label]) => (
        <label key={name} className="flex items-start gap-2 text-sm">
          <input
            type="checkbox"
            className="mt-1"
            checked={checks[name]}
            onChange={(e) => setChecks((c) => ({ ...c, [name]: e.target.checked }))}
          />
          {label}
        </label>
      ))}
      <button
        type="button"
        className="button self-start"
        disabled={!controller}
        onClick={() => (passes && !data.hito2Passed ? setAsking(true) : void save())}
      >
        Guardar comprobaciones
      </button>
      {data.hito2 && (
        <p className="text-sm text-muted">
          Guardado {when(data.hito2.at)}. {data.hito2Passed ? "Hito 2 superado." : "Faltan comprobaciones para el hito 2."}
        </p>
      )}
      <label className="mt-2 flex items-start gap-2 border-t border-line pt-2 text-sm">
        <input
          type="checkbox"
          className="mt-1"
          checked={data.charger}
          disabled={!controller}
          onChange={(e) => void act(async () => {
            await request("PUT", "/api/milestones/charger", { available: e.target.checked });
            refresh();
          })}
        />
        Tengo un cargador o fuente que mantiene 13 V o más en el coche.
      </label>
      {asking && (
        <ConfirmDialog title="Habilitar las escrituras" confirm="Lo he comprobado" onConfirm={() => void save()} onCancel={() => setAsking(false)}>
          <p>
            Con el hito 2 superado aparecerá «Borrar averías» en las centralitas que no son de seguridad. Cada borrado
            sigue pidiendo confirmación, pero escribe de verdad en el coche.
          </p>
        </ConfirmDialog>
      )}
    </fieldset>
  );
}
