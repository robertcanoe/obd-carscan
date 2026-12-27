import { useState, type ReactNode } from "react";
import { act, download, request } from "../api/client";
import type { Milestones, PortAdvice, PortReport, RepeatedReading, SettingsResponse, StoredCableCheck } from "../api/types";
import { Notice, Tag } from "../components/Badges";
import { CableCheck } from "../components/connection/CableCheck";
import { RepeatedScans } from "../components/connection/RepeatedScans";
import { Icon } from "../components/Icon";
import { cablePassed, describeSession } from "../components/status";
import { number, when } from "../lib/format";
import { href } from "../lib/router";
import { useStore } from "../state/store";
import { useResource } from "../state/useResource";

const ADVICE = {
  ok: { icon: "check", tone: "text-ok" },
  info: { icon: "info", tone: "text-muted" },
  warning: { icon: "triangle", tone: "text-medium" },
  error: { icon: "triangleSolid", tone: "text-high" },
} as const;

function Advice({ advice }: { advice: PortAdvice }) {
  const look = ADVICE[advice.level as keyof typeof ADVICE] ?? ADVICE.info;
  return (
    <li className="flex items-start gap-2 text-sm">
      <Icon name={look.icon} className={`mt-0.5 size-4 ${look.tone}`} />
      <span className="flex min-w-0 flex-col gap-1">
        {advice.text}
        {advice.command && (
          <span className="flex flex-wrap items-center gap-2">
            <code className="rounded bg-raised px-2 py-1 text-xs break-all">{advice.command}</code>
            <button
              type="button"
              className="button px-2 py-1 text-xs"
              onClick={() => act(() => navigator.clipboard.writeText(advice.command!))}
            >
              Copiar
            </button>
          </span>
        )}
      </span>
    </li>
  );
}

function Step({ done, title, children }: { done: boolean; title: string; children: ReactNode }) {
  return (
    <li className="card flex gap-3">
      <span className={`mt-0.5 ${done ? "text-ok" : "text-muted"}`}>
        <Icon name={done ? "check" : "circle"} className="size-5" />
        <span className="sr-only">{done ? "Hecho: " : "Pendiente: "}</span>
      </span>
      <div className="flex min-w-0 flex-1 flex-col gap-2">
        <h3 className="font-semibold">{title}</h3>
        {children}
      </div>
    </li>
  );
}

/** Cada cuánto se mira qué hay en los USB, para que el cable aparezca al enchufarlo. */
const LOOK_EVERY = 3000;

/** Hay un cable en el USB que se puede abrir. */
const usable = (report: PortReport | null) => report?.ports.some((p) => p.accessible && p.users.length === 0) ?? false;

function Ports({ report: data, error }: { report: PortReport | null; error: string | null }) {
  const controller = useStore((s) => s.controller);
  const port = useStore((s) => s.app?.session.port);
  if (error) return <Notice tone="text-high">{error}</Notice>;
  if (!data) return <p className="text-sm text-muted">Buscando cables…</p>;
  return (
    <>
      {data.system.length > 0 && (
        <ul className="flex flex-col gap-2">
          {data.system.map((advice) => (
            <Advice key={advice.text} advice={advice} />
          ))}
        </ul>
      )}
      {data.ports.map((p) => (
        <div key={p.path} className="rounded-lg border border-line p-3">
          <div className="flex flex-wrap items-center gap-2">
            <code className="font-semibold">{p.path}</code>
            <Tag>{p.chip}</Tag>
            {p.usbId && <Tag>{p.usbId}</Tag>}
            {p.revision && <Tag>revisión {p.revision}</Tag>}
            {p.latencyMs !== null && <Tag>latencia {p.latencyMs} ms</Tag>}
            {port && (p.path === port || p.stablePath === port) && <Tag>elegido</Tag>}
            <button
              type="button"
              className="button ml-auto px-2 py-1 text-xs"
              disabled={!controller || !p.accessible || p.users.length > 0}
              onClick={() => act(() => request("POST", "/api/session/connect", { port: p.bestPath }))}
            >
              Usar este cable
            </button>
          </div>
          <p className="mt-1 text-xs text-muted">
            {[p.product, p.serial && `n.º de serie ${p.serial}`, p.driver && `controlador ${p.driver}`, p.stablePath]
              .filter(Boolean).join(" · ")}
          </p>
          <ul className="mt-2 flex flex-col gap-2">
            {p.advice.map((advice) => (
              <Advice key={advice.text} advice={advice} />
            ))}
          </ul>
        </div>
      ))}
      {data.ports.length === 0 && <p className="text-sm text-muted">No se ve ningún cable USB serie.</p>}
    </>
  );
}

function Profile() {
  const profile = useStore((s) => s.app?.profile);
  const controller = useStore((s) => s.controller);
  if (!profile) return null;
  return (
    <>
      {profile.available ? (
        <p className="text-sm">
          Datos de los dos coches generados {when(profile.generatedAt)}.{" "}
          <span className="text-muted break-all">Origen SHA-256 {profile.sourceSha256?.slice(0, 16)}…</span>
        </p>
      ) : (
        <p className="text-sm">
          Hacen falta para nombrar las averías y leer valores. Se descarga la base de datos pública gediz/bmw-unified-db, se
          comprueba su suma y se saca de ella lo de los dos coches, en este ordenador. Sus textos son de BMW: no se redistribuyen.
        </p>
      )}
      {profile.problem && <Notice>{profile.problem}</Notice>}
      {profile.generating ? (
        <div role="status" aria-live="polite" className="flex flex-col gap-1">
          <progress
            className="h-2 w-full accent-(--accent)"
            value={profile.progress ?? undefined}
            max={1}
            aria-label="Progreso de los datos de BMW"
          />
          <p className="text-sm text-muted">{profile.step}</p>
        </div>
      ) : (
        <button
          type="button"
          className={`button self-start ${profile.available ? "" : "button-primary"}`}
          disabled={!controller}
          onClick={() => act(() => request("POST", "/api/profile/generate"))}
        >
          <Icon name="download" /> {profile.available ? "Volver a generar" : "Generar los datos"}
        </button>
      )}
    </>
  );
}

function BmwFolder() {
  const { data } = useResource<SettingsResponse>("/api/settings");
  const controller = useStore((s) => s.controller);
  const [folder, setFolder] = useState<string | null>(null);
  const [saved, setSaved] = useState<SettingsResponse | null>(null);
  const current = saved ?? data;
  return (
    <details className="card">
      <summary className="cursor-pointer font-medium">Ficheros de BMW (opcional, aún no se usan)</summary>
      <form
        className="mt-2 flex flex-col gap-2"
        onSubmit={(event) => {
          event.preventDefault();
          void act(async () => setSaved(await request<SettingsResponse>("PUT", "/api/settings", { bmwFolder: folder || null })));
        }}
      >
        <p className="text-sm text-muted">
          La aplicación no lee de estos ficheros. Si algún día los tienes, indica su carpeta y se comprueba cuáles faltan.
        </p>
        <label className="flex flex-col gap-1 text-sm">
          Carpeta
          <input
            className="field"
            value={folder ?? current?.bmwFolder ?? ""}
            onChange={(e) => setFolder(e.target.value)}
          />
        </label>
        <button type="submit" className="button self-start" disabled={!controller || folder === null}>
          Guardar
        </button>
        {current?.missingBmwFiles && (
          <p className="text-sm">
            {current.missingBmwFiles.length === 0
              ? "Están todos los que se buscan."
              : `Faltan: ${current.missingBmwFiles.join(", ")}`}
          </p>
        )}
      </form>
    </details>
  );
}

function Report() {
  return (
    <section className="card flex flex-col gap-2" aria-labelledby="informe-conexion">
      <h3 id="informe-conexion" className="label">
        Informe de conexión
      </h3>
      <p className="text-sm">
        Con qué cable, qué ha contestado, qué ha fallado y qué se ha enviado al coche. No lleva el bastidor ni las respuestas del
        coche: es lo que hay que enviar para pedir ayuda.
      </p>
      <button
        type="button"
        className="button self-start"
        onClick={() => act(() => download("/api/connection/report", "informe-conexion.html"))}
      >
        <Icon name="download" /> Descargar el informe de conexión
      </button>
    </section>
  );
}

export function Conexion() {
  const app = useStore((s) => s.app);
  const controller = useStore((s) => s.controller);
  const ports = useResource<PortReport>("/api/ports", LOOK_EVERY);
  const checks = useResource<StoredCableCheck[]>("/api/cable-checks");
  const repeated = useResource<RepeatedReading>("/api/connection/repeated");
  const milestones = useResource<Milestones>("/api/milestones");
  if (!app) return <p className="text-muted">Cargando…</p>;
  const session = app.session;
  const state = describeSession(session);
  const values = milestones.data?.values ?? [];
  // En un serie F no hay hito que declarar: basta con haber contrastado los valores en vivo.
  const checked = app.car.milestones ? (milestones.data?.hito2Passed ?? false) : values.length > 0 && values.every((v) => v.validatedAt);
  return (
    <div className="flex flex-col gap-4">
      <h2 className="text-xl font-bold">Conexión</h2>
      <section className="card flex flex-col gap-2" aria-labelledby="estado-conexion">
        <h3 id="estado-conexion" className="label">
          Estado
        </h3>
        <p className={`flex items-center gap-2 font-medium ${state.tone}`}>
          <Icon name={state.icon} />
          {state.label}
        </p>
        <p className="text-sm text-muted">
          Puerto {session.port ?? "—"} · tensión {session.voltage === null ? "—" : `${number(session.voltage, 1)} V`}
          {session.nextRetryAt && ` · reintento ${when(session.nextRetryAt)}`}
        </p>
        {session.problem && <Notice>{session.problem}</Notice>}
        <p className="text-sm text-muted">
          Coche elegido: {app.car.name}. Se cambia arriba; si el cable está en el otro, se reconoce al conectar.
        </p>
        <div className="flex gap-2">
          {(!session.wantsConnection || session.state !== "connected") && (
            <button
              type="button"
              className="button button-primary"
              disabled={!controller}
              onClick={() => act(() => request("POST", "/api/session/connect", { port: null }))}
            >
              {!session.wantsConnection ? "Conectar" : session.paused ? "Volver a buscar el coche" : "Reintentar ahora"}
            </button>
          )}
          {session.wantsConnection && (
            <button
              type="button"
              className="button"
              disabled={!controller}
              onClick={() => act(() => request("POST", "/api/session/disconnect"))}
            >
              Desconectar
            </button>
          )}
        </div>
      </section>
      <ol className="flex flex-col gap-3">
        <Step done={app.profile.available} title="1. Datos de BMW">
          <Profile />
        </Step>
        <Step
          done={!session.simulated && (usable(ports.data) || ["cable_ready", "car_silent", "connected"].includes(session.state))}
          title="2. Cable K+DCAN en un USB del portátil"
        >
          {session.simulated && <Notice>En modo simulador no se usa ningún cable.</Notice>}
          <p className="text-sm text-muted">
            Hace falta un cable K+DCAN con chip FTDI. Los adaptadores ELM327 no sirven para leer las centralitas de BMW.
          </p>
          <Ports report={ports.data} error={ports.error} />
        </Step>
        <Step done={!session.simulated && session.state === "connected"} title="3. Cable en el coche, con el contacto puesto">
          <p className="text-sm text-muted">
            Enchufa el cable en la toma OBD, bajo el volante. Si tiene un interruptor, en la posición DCAN. Pon el contacto sin
            arrancar: pulsa el botón START/STOP sin pisar el embrague ni el freno.
          </p>
        </Step>
        <Step done={!session.simulated && cablePassed(checks.data?.[0])} title="4. Comprobación del cable">
          <CableCheck checks={checks.data} />
        </Step>
        <Step
          done={!session.simulated && (repeated.data ? repeated.data.equal >= repeated.data.needed : false)}
          title="5. Tres escaneos que lean lo mismo"
        >
          <RepeatedScans reading={repeated.data} />
        </Step>
        <Step done={!session.simulated && checked} title="6. Lo que lees, contrastado">
          <p className="text-sm text-muted">
            Abre <a className="underline" href={href("vivo")}>En vivo</a> y compara la tensión con un polímetro y el régimen con el
            cuadro.{" "}
            {app.car.milestones ? (
              <>
                Después apunta en <a className="underline" href={href("ajustes")}>Ajustes</a> lo que hayas comprobado en tu coche.
              </>
            ) : (
              "Marca allí mismo cada valor que hayas contrastado."
            )}
          </p>
        </Step>
      </ol>
      <Report />
      <BmwFolder />
    </div>
  );
}
