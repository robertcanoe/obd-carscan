import { useState } from "react";
import type { CatalogEntry } from "../../api/types";

/** Sin acentos ni mayúsculas, para buscar. */
function fold(text: string): string {
  return text.normalize("NFD").replace(/\p{Diacritic}/gu, "").toLowerCase();
}

const LIMIT = 20;

/** Busca entre los parámetros del catálogo por nombre en español, técnico o original (F-21). */
export function ParameterSearch({ catalog, selected, onAdd }: {
  catalog: CatalogEntry[];
  selected: string[];
  onAdd: (name: string) => void;
}) {
  const [query, setQuery] = useState("");
  const wanted = fold(query.trim());
  const matches = wanted.length < 2
    ? []
    : catalog.filter((e) => !selected.includes(e.name)
        && [e.label, e.name, e.original].some((text) => text && fold(text).includes(wanted)));

  return (
    <div className="flex flex-col gap-1">
      <label className="flex flex-wrap items-center gap-2 text-sm">
        Añadir parámetro
        <input
          type="search"
          className="field min-w-0 flex-1"
          value={query}
          placeholder={`Buscar entre ${catalog.length.toLocaleString("es-ES")}`}
          onChange={(e) => setQuery(e.target.value)}
        />
      </label>
      {wanted.length >= 2 && (
        <ul className="card max-h-72 overflow-y-auto p-1" aria-label="Resultados">
          {matches.length === 0 && <li className="p-2 text-sm text-muted">Nada con ese texto.</li>}
          {matches.slice(0, LIMIT).map((e) => (
            <li key={e.name}>
              <button
                type="button"
                className="flex w-full flex-wrap gap-x-2 rounded-lg px-2 py-1 text-left text-sm hover:bg-raised"
                onClick={() => {
                  onAdd(e.name);
                  setQuery("");
                }}
              >
                <span>{e.label ?? e.name}</span>
                <span className="text-muted">{e.unit}</span>
                <span className="ml-auto font-mono text-xs text-muted">{e.name}</span>
              </button>
              {!e.label && e.original && (
                <span lang="de" className="block px-2 text-xs text-muted">
                  {e.original}
                </span>
              )}
            </li>
          ))}
          {matches.length > LIMIT && <li className="p-2 text-xs text-muted">Hay {matches.length - LIMIT} más: afina la búsqueda.</li>}
        </ul>
      )}
    </div>
  );
}
