import { lazy, Suspense, useEffect } from "react";
import { takeControl } from "./api/live";
import { Notice } from "./components/Badges";
import { DrivingView } from "./components/DrivingView";
import { Header } from "./components/Header";
import { SimulatorBanner } from "./components/SimulatorBanner";
import { StoppedDialog } from "./components/StoppedDialog";
import { Toasts } from "./components/Toasts";
import { href, useRoute } from "./lib/router";
import { Actividad } from "./pages/Actividad";
import { Ajustes } from "./pages/Ajustes";
import { Averias } from "./pages/Averias";
import { Centralita, Centralitas } from "./pages/Centralitas";
import { Conexion } from "./pages/Conexion";
import { EnVivo } from "./pages/EnVivo";
import { Grabacion } from "./pages/Grabacion";
import { Grabaciones } from "./pages/Grabaciones";
import { Inicio } from "./pages/Inicio";
import { Mantenimiento } from "./pages/Mantenimiento";
import { number } from "./lib/format";
import { useNow } from "./lib/useNow";
import { useStore } from "./state/store";
import { useTheme } from "./state/theme";

/** Aparte: son muchos textos y casi nunca hacen falta al arrancar. */
const Ayuda = lazy(() => import("./pages/Ayuda"));

const PAGES = [
  ["", "Inicio"],
  ["averias", "Averías"],
  ["centralitas", "Centralitas"],
  ["vivo", "En vivo"],
  ["mantenimiento", "Mantenimiento"],
  ["actividad", "Actividad"],
  ["conexion", "Conexión"],
  ["ajustes", "Ajustes"],
  ["ayuda", "Ayuda"],
] as const;

function Banners() {
  const online = useStore((s) => s.online);
  const controller = useStore((s) => s.controller);
  const session = useStore((s) => s.app?.session);
  return (
    <div className="flex flex-col gap-2">
      <SimulatorBanner />
      {session?.lowVoltage && (
        <Notice>
          Batería baja: {number(session.voltage, 1)} V. Por debajo de 12,0 V conecta un cargador antes de seguir con el
          contacto puesto; con la tensión baja las centralitas pueden dar averías que no son reales.
        </Notice>
      )}
      {!online && <Notice>Sin conexión con el servicio. Se reintenta solo.</Notice>}
      {online && !controller && (
        <div className="flex flex-wrap items-center gap-3 rounded-lg border border-line px-3 py-2 text-sm">
          Otra ventana tiene el control: aquí solo se mira.
          <button type="button" className="button px-2 py-1 text-xs" onClick={takeControl}>
            Tomar el control
          </button>
        </div>
      )}
    </div>
  );
}

function Page({ route, theme, onTheme }: { route: string[] } & Parameters<typeof Ajustes>[0]) {
  switch (route[0] ?? "") {
    case "averias":
      return <Averias />;
    case "centralitas":
      return route[1] ? <Centralita key={route[1]} address={route[1]} /> : <Centralitas />;
    case "vivo":
      if (route[1] === "grabaciones") return <Grabaciones />;
      if (route[1] === "grabacion" && route[2]) return <Grabacion key={route[2]} id={route[2]} />;
      return <EnVivo view={route[1] === "ver" && route[2] ? route[2].split(",") : null} />;
    case "mantenimiento":
      return <Mantenimiento />;
    case "actividad":
      return <Actividad />;
    case "conexion":
      return <Conexion />;
    case "ajustes":
      return <Ajustes theme={theme} onTheme={onTheme} />;
    case "ayuda":
      return (
        <Suspense fallback={<p className="text-muted">Cargando…</p>}>
          <Ayuda id={route[1] ?? "manual"} anchor={route[2] ? decodeURIComponent(route[2]) : null} />
        </Suspense>
      );
    default:
      return <Inicio />;
  }
}

/** Tras parar, el modo de conducción aguanta unos segundos: no salta en cada semáforo. */
const STOPPED_FOR = 10_000;

export default function App() {
  const route = useRoute();
  const [theme, setTheme] = useTheme();
  const unauthorized = useStore((s) => s.unauthorized);
  const closed = useStore((s) => s.closed);
  const moving = useStore((s) => s.app?.session.moving ?? false);
  const movedAt = useStore((s) => s.movedAt);
  const manual = useStore((s) => s.driving);
  const car = useStore((s) => s.app?.car);
  const now = useNow();
  const driving = moving || manual || (movedAt !== null && now - movedAt < STOPPED_FOR);
  useEffect(() => {
    document.title = car ? `OBD CarScan · ${car.version} ${car.chassis}` : "OBD CarScan";
  }, [car]);

  if (closed) {
    return (
      <main className="mx-auto max-w-lg p-6">
        <h1 className="mb-2 text-xl font-bold">OBD CarScan se ha cerrado</h1>
        <p className="text-muted">Ya puedes cerrar esta pestaña. Para volver a usarlo, ábrelo desde el menú de aplicaciones.</p>
      </main>
    );
  }

  if (unauthorized) {
    return (
      <main className="mx-auto max-w-lg p-6">
        <h1 className="mb-2 text-xl font-bold">Abre la dirección que muestra el servicio</h1>
        <p className="text-muted">
          La clave de la sesión cambia cada vez que arranca el servicio. Abre otra vez «OBD CarScan» desde el menú: te trae a la
          dirección buena, aunque ya estuviera en marcha. También la imprime en su terminal.
        </p>
      </main>
    );
  }

  if (driving) {
    return (
      <>
        <DrivingView moving={moving} />
        <Toasts />
      </>
    );
  }

  const current = route[0] ?? "";
  return (
    <div className="flex min-h-screen flex-col">
      <a href="#contenido" className="sr-only focus:not-sr-only" onClick={(e) => {
        e.preventDefault();
        document.getElementById("contenido")?.focus();
      }}>
        Saltar al contenido
      </a>
      <Header theme={theme} onTheme={() => setTheme(theme === "light" ? "dark" : "light")} />
      <div className="flex flex-1 flex-col md:flex-row">
        <nav aria-label="Secciones" className="border-line bg-surface md:w-44 md:border-r">
          <ul className="flex gap-1 overflow-x-auto p-2 md:flex-col">
            {PAGES.map(([path, label]) => (
              <li key={path}>
                <a
                  href={path ? href(path) : "#/"}
                  aria-current={current === path ? "page" : undefined}
                  className={`block rounded-lg px-3 py-2 text-sm whitespace-nowrap ${
                    current === path ? "bg-raised font-semibold text-accent" : "text-muted hover:text-ink"
                  }`}
                >
                  {label}
                </a>
              </li>
            ))}
          </ul>
        </nav>
        <main id="contenido" tabIndex={-1} className="flex min-w-0 flex-1 flex-col gap-4 p-4">
          <Banners />
          <Page route={route} theme={theme} onTheme={setTheme} />
        </main>
      </div>
      <StoppedDialog />
      <Toasts />
    </div>
  );
}
