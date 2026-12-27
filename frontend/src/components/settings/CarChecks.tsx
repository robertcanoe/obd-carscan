import { useState } from "react";
import { act, request } from "../../api/client";
import type { CarCheck, Milestones } from "../../api/types";
import { day, when } from "../../lib/format";
import { href } from "../../lib/router";
import { update, useStore } from "../../state/store";
import { useResource } from "../../state/useResource";
import { Icon } from "../Icon";

/** Lo que el usuario ha contrastado en su coche. Es una constancia: no habilita nada que escriba. */
export function CarChecks() {
  const { data } = useResource<Milestones>("/api/milestones");
  if (!data) return null;
  return <Form key={`${data.vehicle ?? ""} ${data.hito2At ?? "sin declarar"}`} data={data} />;
}

/** Las tres con las que se da por comprobada la lectura; la de los códigos P solo decide si se enseñan. */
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
  const done = REQUIRED.filter((id) => data.checks.find((c) => c.id === id)?.declared).length;

  const save = () => act(async () => {
    await request("PUT", "/api/milestones/hito2", checks);
    update((s) => ({ version: s.version + 1 }));
  });

  return (
    <fieldset className="card flex flex-col gap-3">
      <legend className="label px-1">Comprobaciones en tu coche</legend>
      <p className="text-sm text-muted">
        {data.checks.length > 0 ? (
          <>
            Dejan constancia de que la aplicación lee bien <strong>tu</strong> coche. Márcalas cuando lo hayas comprobado: cada una
            se apoya en una lectura guardada y no vale para otro. No habilitan ninguna escritura.
          </>
        ) : (
          "En este coche solo hay que contrastar los valores en vivo: se marcan uno a uno."
        )}{" "}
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
      {data.checks.length > 0 && (
        <button type="button" className="button self-start" disabled={!controller || !data.vehicle} onClick={() => void save()}>
          Guardar comprobaciones
        </button>
      )}
      {data.hito2At && (
        <p className="text-sm text-muted">
          Guardado {when(data.hito2At)}.{" "}
          {data.hito2Passed
            ? "La lectura está comprobada en este coche."
            : `Hechas ${done} de las ${REQUIRED.length} con las que se da por comprobada la lectura.`}
        </p>
      )}
      {data.values.length > 0 && (
        <div className="border-t border-line pt-2 text-sm">
          <p>
            De estos valores depende saber si el coche está parado y con batería. Contrástalos con el cuadro y un polímetro en{" "}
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
    </fieldset>
  );
}
