import { useState, type ReactNode } from "react";
import { act, download, request } from "../api/client";
import type { Car, Milestones, PortAdvice, PortReport, RepeatedReading, SettingsResponse, StoredCableCheck } from "../api/types";
import { Notice, Tag } from "../components/Badges";
import { CableCheck } from "../components/connection/CableCheck";
import { RepeatedScans } from "../components/connection/RepeatedScans";
import { Icon } from "../components/Icon";
import { cablePassed, connector, describeSession } from "../components/status";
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

type Port = PortReport["ports"][number];

/** El adaptador del Škoda se reconoce por su nombre; un ELM327 no lo dice, y hay que elegirlo a mano. */
const suits = (car: Car, port: Port, chosen: string | null) =>
  car.cable === "obd" ? port.saysObdLink || port.path === chosen || port.stablePath === chosen : !port.saysObdLink;

/** Hay en el USB algo que sirve para ese coche y que se puede abrir. */
const usable = (report: PortReport | null, car: Car, chosen: string | null) =>
  report?.ports.some((p) => p.accessible && p.users.length === 0 && suits(car, p, chosen)) ?? false;

function Ports({ report: data, error, car }: { report: PortReport | null; error: string | null; car: Car }) {
  const controller = useStore((s) => s.controller);
  const port = useStore((s) => s.app?.session.port);
  const thing = connector(car);
  if (error) return <Notice tone="text-high">{error}</Notice>;
  if (!data) return <p className="text-sm text-muted">Mirando qué hay en los USB…</p>;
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
            {/* Con un OBDLink no se leen los BMW: no se ofrece. Lo demás no se puede saber sin probarlo. */}
            {(car.cable === "obd" || !p.saysObdLink) && (
              <button
                type="button"
                className="button ml-auto px-2 py-1 text-xs"
                disabled={!controller || !p.accessible || p.users.length > 0}
                onClick={() => act(() => request("POST", "/api/session/connect", { port: p.bestPath }))}
              >
                Usar este {thing}
              </button>
            )}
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
      {data.ports.length === 0 && <p className="text-sm text-muted">No se ve ningún {thing} USB serie.</p>}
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
          Datos de los dos BMW generados {when(profile.generatedAt)}.{" "}
          <span className="text-muted break-all">Origen SHA-256 {profile.sourceSha256?.slice(0, 16)}…</span>
        </p>
      ) : (
        <p className="text-sm">
          Hacen falta para nombrar las averías y leer valores. Se descarga la base de datos pública gediz/bmw-unified-db, se
          comprueba su suma y se saca de ella lo de los dos BMW, en este ordenador. Sus textos son de BMW: no se redistribuyen.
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
        Con qué se ha conectado, qué ha contestado, qué ha fallado y qué se ha enviado al coche. No lleva el bastidor ni las respuestas del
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

/** Con qué se ha conectado, según lo que el adaptador dice de sí mismo. El cable K+DCAN no dice nada. */
function Adapter() {
  const adapter = useStore((s) => s.app?.session.adapter);
  if (!adapter) return null;
  return (
    <>
      <p className="text-sm text-muted">
        Adaptador: {[adapter.name, adapter.firmware, adapter.serial && `n.º de serie ${adapter.serial}`].filter(Boolean).join(" · ")}
      </p>
      {adapter.warning && <Notice>{adapter.warning}</Notice>}
    </>
  );
}

const PLUG_IN = {
  cable: {
    title: "Cable K+DCAN en un USB del portátil",
    need: "Hace falta un cable K+DCAN con chip FTDI. Los adaptadores ELM327 no sirven para leer las centralitas de BMW.",
    car: "Enchufa el cable en la toma OBD, bajo el volante. Si tiene un interruptor, en la posición DCAN. Pon el contacto sin " +
      "arrancar: pulsa el botón START/STOP sin pisar el embrague ni el freno.",
    change: "Se cambia arriba; si el cable está en el otro BMW, se reconoce al conectar.",
  },
  adaptador: {
    title: "Adaptador OBD en un USB del portátil",
    need: "La aplicación está hecha para el OBDLink EX. Un ELM327 por USB que tenga las mismas órdenes también puede servir: si le falta " +
      "alguna, se dice y no se usa. El cable K+DCAN de los BMW no habla con este coche.",
    car: "Enchufa el adaptador en la toma OBD, cerca del volante. Pon el contacto sin arrancar: con llave, gírala hasta que se encienda " +
      "el cuadro; con botón, púlsalo sin pisar el embrague.",
    change: "Se cambia arriba. Al conectar se mira el bastidor: si el adaptador está en otro coche, no se lee nada.",
  },
} as const;

export function Conexion() {
  const app = useStore((s) => s.app);
  const controller = useStore((s) => s.controller);
  const ports = useResource<PortReport>("/api/ports", LOOK_EVERY);
  const checks = useResource<StoredCableCheck[]>("/api/cable-checks");
  const repeated = useResource<RepeatedReading>("/api/connection/repeated");
  const milestones = useResource<Milestones>("/api/milestones");
  if (!app) return <p className="text-muted">Cargando…</p>;
  const session = app.session;
  const state = describeSession(session, app.car);
  const thing = connector(app.car);
  const plug = PLUG_IN[thing];
  // Al Škoda no le hacen falta los datos de BMW: sus pasos empiezan en el adaptador.
  const first = app.car.needsBmwData ? 2 : 1;
  const mine = checks.data?.filter((c) => c.result.kind === app.car.cable) ?? null;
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
        <Adapter />
        {session.problem && <Notice>{session.problem}</Notice>}
        <p className="text-sm text-muted">
          Coche elegido: {app.car.name}. {plug.change}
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
        {app.car.needsBmwData && (
          <Step done={app.profile.available} title="1. Datos de BMW">
            <Profile />
          </Step>
        )}
        <Step
          done={!session.simulated
            && (usable(ports.data, app.car, session.port) || ["cable_ready", "car_silent", "connected"].includes(session.state))}
          title={`${first}. ${plug.title}`}
        >
          {session.simulated && <Notice>En modo simulador no se usa ningún {thing}.</Notice>}
          <p className="text-sm text-muted">{plug.need}</p>
          <Ports report={ports.data} error={ports.error} car={app.car} />
        </Step>
        <Step
          done={!session.simulated && session.state === "connected"}
          title={`${first + 1}. ${thing === "cable" ? "Cable" : "Adaptador"} en el coche, con el contacto puesto`}
        >
          <p className="text-sm text-muted">{plug.car}</p>
        </Step>
        <Step done={!session.simulated && cablePassed(mine?.[0])} title={`${first + 2}. Comprobación del ${thing}`}>
          <CableCheck checks={mine} />
        </Step>
        <Step
          done={!session.simulated && (repeated.data ? repeated.data.equal >= repeated.data.needed : false)}
          title={`${first + 3}. Tres escaneos que lean lo mismo`}
        >
          <RepeatedScans reading={repeated.data} />
        </Step>
        <Step done={!session.simulated && checked} title={`${first + 4}. Lo que lees, contrastado`}>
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
      {app.car.needsBmwData && <BmwFolder />}
    </div>
  );
}
