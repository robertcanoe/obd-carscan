import { act, request } from "../../api/client";
import type { StoredCableCheck } from "../../api/types";
import { number, when } from "../../lib/format";
import { useStore } from "../../state/store";
import { Notice } from "../Badges";
import { Icon } from "../Icon";
import { CABLE_VERDICT, connector } from "../status";

const COLUMNS = [
  ["sent", "Enviadas"],
  ["answered", "Bien"],
  ["silent", "Sin respuesta"],
  ["damaged", "Dañadas"],
  ["changed", "Cambiadas"],
  ["noEcho", "Sin eco"],
] as const;

function Counts({ check }: { check: StoredCableCheck }) {
  const { series, cable } = check.result;
  if (series.length === 0) return null;
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-right text-xs">
        <caption className="pb-1 text-left text-muted">
          {[cable.firmware && cable.product, cable.firmware ?? cable.chip, cable.serial && `n.º ${cable.serial}`,
            cable.latencyMs !== null && `latencia ${cable.latencyMs} ms`]
            .filter(Boolean).join(" · ")}
        </caption>
        <thead>
          <tr className="text-muted">
            <th scope="col" className="py-1 text-left font-normal">Pregunta</th>
            {COLUMNS.map(([key, label]) => (
              <th key={key} scope="col" className="px-2 py-1 font-normal">{label}</th>
            ))}
            <th scope="col" className="px-2 py-1 font-normal">Lo normal</th>
            <th scope="col" className="px-2 py-1 font-normal">Lo peor</th>
          </tr>
        </thead>
        <tbody>
          {series.map((s) => (
            <tr key={s.title} className="border-t border-line">
              <th scope="row" className="py-1 text-left font-normal">{s.title}</th>
              {COLUMNS.map(([key]) => (
                <td key={key} className="px-2 py-1">{s[key]}</td>
              ))}
              <td className="px-2 py-1 whitespace-nowrap">{s.timing ? `${number(s.timing.median, 0)} ms` : "—"}</td>
              <td className="px-2 py-1 whitespace-nowrap">{s.timing ? `${number(s.timing.maximum, 0)} ms` : "—"}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function Outcome({ check, other }: { check: StoredCableCheck; other: boolean }) {
  const look = CABLE_VERDICT[check.result.verdict];
  return (
    <div className="flex flex-col gap-1">
      <p className={`flex items-center gap-2 text-sm font-medium ${look.tone}`}>
        <Icon name={look.icon} /> {look.label}
        <span className="font-normal text-muted">
          {when(check.at)}{other && ` · con otro ${check.result.kind === "obd" ? "adaptador" : "cable"}`}
        </span>
      </p>
      <p className="text-sm">{check.result.summary}</p>
      <Counts check={check} />
    </div>
  );
}

/** Mide si el cable, o el adaptador, es de fiar preguntando muchas veces lo mismo a la electrónica del motor. */
export function CableCheck({ checks }: { checks: StoredCableCheck[] | null }) {
  const session = useStore((s) => s.app?.session);
  const thing = connector(useStore((s) => s.app?.car));
  const controller = useStore((s) => s.controller);
  const running = useStore((s) => s.cable);
  const scanning = useStore((s) => s.scan !== null);
  const [last, ...older] = checks ?? [];
  const other = (check: StoredCableCheck) => session?.port != null && check.result.cable.port !== session.port;
  const why = !controller
    ? "Otra ventana tiene el control."
    : !session?.wantsConnection
      ? `Conecta antes el ${thing}.`
      : scanning
        ? "Espera a que termine el escaneo."
        : null;
  return (
    <div className="flex flex-col gap-3">
      <p className="text-sm text-muted">
        Le hace cientos de preguntas seguidas a la electrónica del motor y cuenta las que fallan. Con el contacto puesto y el coche parado.
        Dura menos de un minuto y solo lee.{" "}
        {thing === "cable"
          ? "Es la forma de saber si un cable es de fiar, diga lo que diga su chip."
          : "Es la forma de saber si el adaptador y este ordenador se entienden bien."}
      </p>
      {session?.simulated && <Notice>Esto es el simulador: el resultado no dice nada de tu {thing}.</Notice>}
      {running ? (
        <div className="flex flex-col gap-2" role="status" aria-live="polite">
          <progress className="h-2 w-full accent-(--accent)" max={running.total} value={running.done} aria-label="Progreso de la comprobación" />
          <p className="text-sm text-muted">Comprobando el {thing}: {running.done} de {running.total}</p>
          {controller && (
            <button
              type="button"
              className="button self-start"
              onClick={() => act(() => request("DELETE", "/api/cable-checks/current"))}
            >
              <Icon name="close" /> Cancelar
            </button>
          )}
        </div>
      ) : (
        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            className="button"
            disabled={why !== null}
            aria-describedby={why ? "comprobar-cable" : undefined}
            onClick={() => act(() => request("POST", "/api/cable-checks"))}
          >
            <Icon name="refresh" /> Comprobar el {thing}
          </button>
          {why && <span id="comprobar-cable" className="text-sm text-muted">{why}</span>}
        </div>
      )}
      {last && <Outcome check={last} other={other(last)} />}
      {older.length > 0 && (
        <details>
          <summary className="cursor-pointer text-sm">Anteriores ({older.length})</summary>
          <ul className="mt-2 flex flex-col gap-3">
            {older.map((check) => (
              <li key={check.id}>
                <Outcome check={check} other={other(check)} />
              </li>
            ))}
          </ul>
        </details>
      )}
    </div>
  );
}
