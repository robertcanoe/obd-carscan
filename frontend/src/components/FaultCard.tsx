import type { Fault } from "../api/types";
import { href } from "../lib/router";
import { day, km, number, when } from "../lib/format";
import { useStore } from "../state/store";
import { Notice, SeverityBadge, Tag } from "./Badges";
import { Icon } from "./Icon";
import { presence } from "./status";
import { Described, UntranslatedTag, Words } from "./Words";

function History({ fault }: { fault: Fault }) {
  if (!fault.history?.length) return null;
  return (
    <div>
      <h4 className="label mb-1">Historial</h4>
      <ol className="flex flex-wrap gap-3 text-sm">
        {[...fault.history].reverse().map((entry) => {
          const [icon, text] = entry.status
            ? (["triangle", presence(entry.status)] as const)
            : entry.read
              ? (["check", "No estaba"] as const)
              : (["question", "Sin leer"] as const);
          return (
            <li key={entry.scanId} className="flex items-center gap-1" title={`${text} · ${when(entry.at)}`}>
              <Icon name={icon} className="size-3.5" />
              <span className="sr-only">{text}: </span>
              {day(entry.at)}
            </li>
          );
        })}
      </ol>
    </div>
  );
}

function Records({ fault, bmw }: { fault: Fault; bmw: boolean }) {
  const records = [...fault.records].reverse();
  const withValues = records.filter((r) => r.values.length > 0 || r.incomplete);
  if (withValues.length === 0) return null;
  return (
    <div>
      <h4 className="label mb-1">Datos al producirse</h4>
      {withValues.map((record, index) => (
        <table key={index} className="mb-2 w-full text-sm">
          {(bmw || record.mileageKm !== null) && <caption className="pb-1 text-left text-muted">{km(record.mileageKm)}</caption>}
          <tbody>
            {record.values.map((value, i) => (
              <tr key={i} className="border-t border-line">
                <th scope="row" className="py-1 pr-3 text-left font-normal" title={value.original}>
                  {value.translated ? value.name : (
                    <Described of={{ original: value.original, translation: null }} />
                  )}
                </th>
                <td className="py-1 text-right font-medium">
                  {value.text ? (
                    <Described of={value.text} />
                  ) : value.value === null ? (
                    `0x${value.raw.toString(16).toUpperCase()}`
                  ) : (
                    number(value.value)
                  )}{" "}
                  <span className="text-muted">{value.unit}</span>
                </td>
              </tr>
            ))}
            {record.incomplete && (
              <tr className="border-t border-line text-muted">
                <td colSpan={2} className="py-1">
                  Mandó más datos, que las tablas de BMW no describen.
                </td>
              </tr>
            )}
          </tbody>
        </table>
      ))}
    </div>
  );
}

function Knowledge({ fault, live }: { fault: Fault; live: boolean }) {
  const card = fault.knowledge;
  if (!card) return <p className="text-sm text-muted">No hay ficha de causas y comprobaciones para esta avería.</p>;
  return (
    <div className="rounded-lg border border-line p-3">
      <h4 className="font-semibold">{card.title}</h4>
      {card.warning && <Notice tone="text-medium">{card.warning}</Notice>}
      <h5 className="label mt-2">Causas probables</h5>
      <ul className="list-disc pl-5 text-sm">
        {card.causes.map((cause) => (
          <li key={cause}>{cause}</li>
        ))}
      </ul>
      <h5 className="label mt-2">Comprobar</h5>
      <ul className="list-disc pl-5 text-sm">
        {card.checks.map((check) => (
          <li key={check}>{check}</li>
        ))}
      </ul>
      {live && card.live.length > 0 && (
        <a className="button mt-2" href={href("vivo", "ver", card.live.join(","))}>
          Ver en vivo
        </a>
      )}
      <p className="mt-2 text-xs text-muted">
        {card.source} Fecha: {new Date(card.date).toLocaleDateString("es-ES")}. Revisor: {card.reviewer.toLowerCase()}.
      </p>
    </div>
  );
}

/** Lo que dice la centralita que corre prisa (serie F). */
const URGENCY: Record<number, string> = {
  1: "revisarla en la próxima visita al taller",
  2: "revisarla en la próxima parada",
  4: "revisarla de inmediato",
};

/** Las centralitas de la serie F numeran con tres bytes, y con el detalle no dan el código P. */
const hasThreeByteCode = (fault: Fault) => fault.code > 0xffff;

const cause = (fault: Fault) => (fault.symptom?.specific ? fault.symptom : null);

/** Lo que guarda la centralita de cada vez que ha salido. En los demás coches solo se enseña lo que dan. */
function Counters({ fault, bmw }: { fault: Fault; bmw: boolean }) {
  const first = fault.records[0]?.mileageKm ?? null;
  const last = fault.records[fault.records.length - 1]?.mileageKm ?? null;
  const all: [string, string | null][] = bmw
    ? [
        ["Apariciones", fault.frequency === null ? "no disponible" : String(fault.frequency)],
        ["Primera", fault.records.length > 0 ? km(first) : "no disponible"],
        ["Última", fault.records.length > 0 ? km(last) : "no disponible"],
        ["Código P", hasThreeByteCode(fault) ? null : fault.pCode ? fault.pCode.code : fault.withheld ? "sin validar" : "no disponible"],
      ]
    : [
        ["Apariciones", fault.frequency === null ? null : String(fault.frequency)],
        ["Kilometraje", last === null ? null : km(last)],
      ];
  const shown = all.filter((row): row is [string, string] => row[1] !== null);
  if (shown.length === 0) return null;
  return (
    <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm sm:grid-cols-4">
      {shown.map(([term, value]) => (
        <div key={term}>
          <dt className="label">{term}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}

/** El sitio y, si se conoce, la causa concreta; lo que no está traducido se dice. */
function Title({ fault }: { fault: Fault }) {
  if (!fault.titleUntranslated || !fault.original) return fault.title;
  const specific = cause(fault);
  return (
    <>
      <Words of={{ original: fault.original, translation: fault.translation }} />
      {specific && (
        <>
          : <Words of={specific} />
        </>
      )}{" "}
      <UntranslatedTag />
    </>
  );
}

/** Lo que las tablas de BMW dicen de este código y de su estado. */
function Meaning({ fault }: { fault: Fault }) {
  return (
    <>
      {fault.symptom && !fault.symptom.specific && (
        <p className="text-sm">
          Síntoma: <Described of={fault.symptom} />
        </p>
      )}
      {fault.possibleCauses.length > 0 && (
        <div className="text-sm">
          <p>El estado no dice cuál de estas causas es; BMW asocia al código:</p>
          <ul className="list-disc pl-5">
            {fault.possibleCauses.map((possible) => (
              <li key={possible.original}>
                <Described of={possible} />
              </li>
            ))}
          </ul>
        </div>
      )}
      {fault.extended.length > 0 && (
        <ul className="text-sm" aria-label="Tipo ampliado">
          {fault.extended.map((extra) => (
            <li key={extra.original}>
              <Described of={extra} />
            </li>
          ))}
        </ul>
      )}
    </>
  );
}

/** Ficha de una avería (8.3). Plegada en listas; se abre con el teclado como cualquier desplegable. */
export function FaultCard({ fault, module, engine = false, open = false }: {
  fault: Fault;
  module?: string;
  /** De la electrónica del motor: sus comprobaciones se pueden seguir en vivo. */
  engine?: boolean;
  open?: boolean;
}) {
  const bmw = useStore((s) => s.app?.car.needsBmwData ?? true);
  const specific = cause(fault);
  return (
    <details className="card group" open={open}>
      <summary className="flex cursor-pointer list-none flex-wrap items-center gap-x-3 gap-y-1">
        <span className="font-mono font-semibold">
          {module ? `${module} · ` : ""}
          {fault.codeHex}
        </span>
        <span className="min-w-0 flex-1 basis-60">
          <Title fault={fault} />
        </span>
        <SeverityBadge level={fault.severity.level} reason={fault.severity.reason} />
        <span className="text-sm font-medium uppercase">{presence(fault.status)}</span>
      </summary>
      <div className="mt-3 flex flex-col gap-3 border-t border-line pt-3">
        {fault.original && fault.translation && (
          <p className="text-sm text-muted">
            Original:{" "}
            <span lang="de">
              {fault.original}
              {specific && `: ${specific.original}`}
            </span>{" "}
            <Tag>{fault.translation.review === "automatic" ? "traducción propia automática" : "traducción revisada"}</Tag>
          </p>
        )}
        {fault.urgency !== null && URGENCY[fault.urgency] && (
          <p className="text-sm">
            Lo que pide BMW: <strong className="font-semibold">{URGENCY[fault.urgency]}</strong>.
          </p>
        )}
        {fault.hint && <p className="text-sm">{fault.hint}</p>}
        {fault.status.warningLamp && (
          <p className="text-sm">Es de las averías que pueden encender un testigo del cuadro.</p>
        )}
        {fault.status.permanent && (
          <p className="text-sm">
            Es permanente: solo la quita el propio coche, cuando comprueba que ya no falla. Ningún aparato puede borrarla.
          </p>
        )}
        <Meaning fault={fault} />
        <Counters fault={fault} bmw={bmw} />
        {fault.pCode && (
          <p className="text-sm">
            Equivale a {fault.pCode.code}: <Described of={fault.pCode.text} />
          </p>
        )}
        {fault.withheld && (
          <Notice tone="text-muted">
            El código P de la DDE no se muestra hasta contrastarlo en el coche (hito 2).
          </Notice>
        )}
        {fault.detailProblem && <Notice tone={bmw ? undefined : "text-muted"}>{fault.detailProblem}</Notice>}
        <Records fault={fault} bmw={bmw} />
        {(bmw || engine) && <Knowledge fault={fault} live={engine} />}
        <History fault={fault} />
        {fault.rawDetail && (
          <details className="text-xs text-muted">
            <summary className="cursor-pointer">Bytes recibidos</summary>
            <code className="break-all">{fault.rawDetail}</code>
          </details>
        )}
      </div>
    </details>
  );
}
