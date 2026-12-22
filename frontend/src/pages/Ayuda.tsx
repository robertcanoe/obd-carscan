import { useEffect, useRef } from "react";
import documents from "virtual:documentos";
import { href } from "../lib/router";

/** El manual y los demás documentos, sin internet y siempre los de esta versión. */
export default function Ayuda({ id, anchor }: { id: string; anchor: string | null }) {
  const body = useRef<HTMLDivElement>(null);
  const shown = documents.find((d) => d.id === id) ?? documents[0];

  useEffect(() => {
    const target = anchor ? body.current?.querySelector(`[id="${CSS.escape(anchor)}"]`) : null;
    if (target) target.scrollIntoView();
    else window.scrollTo(0, 0);
  }, [shown, anchor]);

  return (
    <div className="flex max-w-4xl flex-col gap-4">
      <h2 className="text-xl font-bold">{shown.title}</h2>
      <nav aria-label="Documentos">
        <ul className="flex flex-wrap gap-2 text-sm">
          {documents.map((d) => (
            <li key={d.id}>
              <a className={`button px-2 py-1 ${d === shown ? "text-accent" : ""}`} href={href("ayuda", d.id)} aria-current={d === shown ? "page" : undefined}>
                {d.title}
              </a>
            </li>
          ))}
        </ul>
      </nav>
      {/* Es el texto propio del repositorio, convertido al compilar: no lleva nada de fuera. */}
      <div ref={body} className="document card" dangerouslySetInnerHTML={{ __html: shown.html }} />
    </div>
  );
}
