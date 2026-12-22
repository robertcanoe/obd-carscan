import { useState } from "react";
import { act, request } from "../../api/client";
import type { CarCheck, Milestones } from "../../api/types";
import { day, when } from "../../lib/format";
import { href } from "../../lib/router";
import { update, useStore } from "../../state/store";
import { useResource } from "../../state/useResource";
import { Notice } from "../Badges";
import { ConfirmDialog } from "../ConfirmDialog";
import { Icon } from "../Icon";

/** Lo que hay que haber comprobado en el coche: de ello depende que se ofrezcan las escrituras. */
export function CarChecks() {
  const { data } = useResource<Milestones>("/api/milestones");
  if (!data) return null;
  return <Form key={`${data.vehicle ?? ""} ${data.hito2At ?? "sin declarar"}`} data={data} />;
}

function refresh() {
  update((s) => ({ version: s.version + 1 }));
}

/** Los tres primeros son el hito 2; el de los códigos P solo decide si se enseñan. */
const REQUIRED = ["intervalsMatch", "lampTestMatch", "scanMatches"];

function Check({ check, checked, onChange }: { check: CarCheck; checked: boolean; onChange: (checked: boolean) => void }) {
  const support = check.declared ?? check.evidence;
  return (
    <div className="flex flex-col gap-0.5 text-sm">
      <label className={`flex items-start gap-2 ${support ? "" : "text-muted"}`}>
        <input
          type="checkbox"
          className="mt-1"
          checked={checked}
          disabled={!support}
          aria-describedby={`respaldo-${check.id}`}
          onChange={(e) => onChange(e.target.checked)}
        />
        {check.text}
      </label>
      <p id={`respaldo-${check.id}`} className="pl-6 text-xs text-muted">
        {support ? `Se apoya en la lectura n.º ${support.scanId}, ${when(support.at)}: ${support.detail}.` : check.missing}
      </p>
    </div>
  );
}

function Form({ data }: { data: Milestones }) {
  const controller = useStore((s) => s.controller);
  const [checks, setChecks] = useState<Record<string, boolean>>(() =>
    Object.fromEntries(data.checks.map((c) => [c.id, c.declared !== null])));
  const [asking, setAsking] = useState(false);
  const passes = REQUIRED.every((id) => checks[id]);

  async function save() {
    setAsking(false);
    await act(async () => {
      await request("PUT", "/api/milestones/hito2", checks);
      refresh();
    });
  }

  return (
    <fieldset className="card flex flex-col gap-3">
      <legend className="label px-1">Comprobaciones en tu coche</legend>
      {data.simulated && <Notice>En el simulador se puede borrar sin declarar nada: no hay ningún coche.</Notice>}
      <p className="text-sm text-muted">
        Borrar averías escribe en la centralita y no aparece hasta que compruebes en tu coche que la aplicación lee bien
        (hito 2). Cada casilla se apoya en una lectura guardada de ese coche y no vale para otro.{" "}
        {data.vehicle ? (
          <>
            Coche: <span className="font-mono">{data.vehicle}</span>.
          </>
        ) : (
          "Todavía no se ha leído el bastidor de ninguno."
        )}
      </p>
      {data.checks.map((check) => (
        <Check
          key={check.id}
          check={check}
          checked={checks[check.id] ?? false}
          onChange={(checked) => setChecks((c) => ({ ...c, [check.id]: checked }))}
        />
      ))}
      <button
        type="button"
        className="button self-start"
        disabled={!controller || !data.vehicle}
        onClick={() => (passes && !data.hito2Passed ? setAsking(true) : void save())}
      >
        Guardar comprobaciones
      </button>
      {data.hito2At && (
        <p className="text-sm text-muted">
          Guardado {when(data.hito2At)}. {data.hito2Passed ? "Hito 2 superado." : "Faltan comprobaciones para el hito 2."}
        </p>
      )}
      {data.values.length > 0 && (
        <div className="border-t border-line pt-2 text-sm">
          <p>
            De estos valores depende saber que el coche está parado y con batería. Contrástalos con el cuadro y un polímetro en{" "}
            <a className="underline" href={href("vivo")}>
              En vivo
            </a>
            :
          </p>
          <ul>
            {data.values.map((value) => (
              <li key={value.name} className={`flex items-center gap-2 ${value.validatedAt ? "text-ok" : "text-muted"}`}>
                <Icon name={value.validatedAt ? "check" : "circle"} />
                {value.label}: {value.validatedAt ? `contrastado (${day(value.validatedAt)})` : "sin contrastar en este coche"}
              </li>
            ))}
          </ul>
        </div>
      )}
      <label className="flex items-start gap-2 border-t border-line pt-2 text-sm">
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
      <p className="text-sm text-muted">
        {data.firstClear
          ? `Primer borrado comprobado en este coche: ${data.firstClear.module}, ${when(data.firstClear.at)}.`
          : "El primer borrado en este coche se hace, si tiene averías, en un módulo de confort: teléfono, techo, radio o climatización."}
      </p>
      {asking && (
        <ConfirmDialog title="Habilitar las escrituras" confirm="Lo he comprobado" onConfirm={() => void save()} onCancel={() => setAsking(false)}>
          <p>
            Con el hito 2 superado aparecerá «Borrar averías» en las centralitas en las que se puede. Cada borrado sigue
            pidiendo confirmación, pero escribe de verdad en el coche.
          </p>
        </ConfirmDialog>
      )}
    </fieldset>
  );
}
