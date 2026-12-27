import { act, request } from "../api/client";
import { age, number } from "../lib/format";
import { useNow } from "../lib/useNow";
import { useStore } from "../state/store";
import { Tag } from "./Badges";
import { CarName, CarPicker } from "./CarPicker";
import { Icon } from "./Icon";
import { describeSession } from "./status";

/** En el modo de conducción no hay botones. */
export function Header({ theme = "dark", onTheme, buttons = true }: {
  theme?: string;
  onTheme?: () => void;
  buttons?: boolean;
}) {
  const session = useStore((s) => s.app?.session);
  const car = useStore((s) => s.app?.car);
  const locked = useStore((s) => s.app?.readOnly ?? false);
  const controller = useStore((s) => s.controller);
  const now = useNow();
  const state = describeSession(session);
  const volts = session?.voltage ?? null;
  const seconds = age(session?.voltageAt, now);
  const stale = seconds === null || seconds > 5;
  const low = session?.lowVoltage ?? false;

  return (
    <header className="flex flex-wrap items-center gap-x-5 gap-y-2 border-b border-line bg-surface px-4 py-3">
      {buttons ? <CarPicker /> : car && <span className="text-lg font-bold tracking-tight"><CarName car={car} /></span>}
      <span className={`flex items-center gap-1.5 text-sm font-medium ${state.tone}`} role="status">
        <Icon name={state.icon} />
        {state.label}
        {session?.activity && <span className="text-muted">· {session.activity}</span>}
      </span>
      {locked && (
        <span title="La aplicación no puede borrar averías ni escribir nada en el coche">
          <Tag>Solo lectura</Tag>
        </span>
      )}
      <span className="ml-auto flex items-center gap-4">
        <span
          className={`flex items-center gap-1 text-sm ${low ? "font-semibold text-medium" : stale ? "text-muted opacity-70" : ""}`}
          title={seconds === null ? "Tensión de la batería" : `Tensión de la batería, leída hace ${seconds} s`}
        >
          {low && <Icon name="triangle" />}
          <span className="sr-only">{low ? "Batería baja: " : "Tensión de la batería: "}</span>
          {volts === null ? "—" : `${number(volts, 1)} V`}
          {seconds !== null && <span className="ml-1 text-xs text-muted">hace {seconds} s</span>}
        </span>
        {buttons && (
          <button type="button" className="button px-2" onClick={onTheme} aria-label={theme === "light" ? "Tema oscuro" : "Tema claro"}>
            <Icon name={theme === "light" ? "moon" : "sun"} />
          </button>
        )}
        {buttons && (
        <button
          type="button"
          className="button"
          disabled={!controller}
          onClick={() =>
            act(() =>
              session?.wantsConnection
                ? request("POST", "/api/session/disconnect")
                : request("POST", "/api/session/connect", { port: null }),
            )
          }
        >
          <Icon name="power" />
          {session?.wantsConnection ? "Desconectar" : "Conectar"}
        </button>
        )}
      </span>
    </header>
  );
}
