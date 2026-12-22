import { takeControl } from "./api/live";
import { Notice } from "./components/Badges";
import { Header } from "./components/Header";
import { Toasts } from "./components/Toasts";
import { href, useRoute } from "./lib/router";
import { Actividad } from "./pages/Actividad";
import { Ajustes } from "./pages/Ajustes";
import { Averias } from "./pages/Averias";
import { Centralita, Centralitas } from "./pages/Centralitas";
import { Conexion } from "./pages/Conexion";
import { Inicio } from "./pages/Inicio";
import { useStore } from "./state/store";
import { useTheme } from "./state/theme";

const PAGES = [
  ["", "Inicio"],
  ["averias", "Averías"],
  ["centralitas", "Centralitas"],
  ["actividad", "Actividad"],
  ["conexion", "Conexión"],
  ["ajustes", "Ajustes"],
] as const;

function Banners() {
  const online = useStore((s) => s.online);
  const controller = useStore((s) => s.controller);
  const simulated = useStore((s) => s.app?.session.simulated ?? false);
  return (
    <div className="flex flex-col gap-2">
      {simulated && (
        <p className="rounded-lg border border-medium px-3 py-2 text-sm font-semibold text-medium">
          MODO SIMULADOR: estos datos son inventados, no vienen de tu coche.
        </p>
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
    case "actividad":
      return <Actividad />;
    case "conexion":
      return <Conexion />;
    case "ajustes":
      return <Ajustes theme={theme} onTheme={onTheme} />;
    default:
      return <Inicio />;
  }
}

export default function App() {
  const route = useRoute();
  const [theme, setTheme] = useTheme();
  const unauthorized = useStore((s) => s.unauthorized);

  if (unauthorized) {
    return (
      <main className="mx-auto max-w-lg p-6">
        <h1 className="mb-2 text-xl font-bold">Abre la dirección que muestra el servicio</h1>
        <p className="text-muted">
          La clave de la sesión cambia cada vez que arranca el servicio. Usa la dirección que imprime en la terminal o la
          ventana que abre al arrancar.
        </p>
      </main>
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
      <Toasts />
    </div>
  );
}
