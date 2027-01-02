import { useState } from "react";
import { act, request } from "../api/client";
import type { Catalog, Threshold } from "../api/types";
import { number, parseDecimal } from "../lib/format";
import { update, useStore } from "../state/store";
import { useResource } from "../state/useResource";
import { Icon } from "./Icon";
import { ParameterSearch } from "./live/ParameterSearch";

/** Límites de aviso que pone el usuario: la aplicación no trae ninguno (T-307). */
export function Thresholds() {
  const thresholds = useResource<Threshold[]>("/api/thresholds");
  const catalog = useResource<Catalog>("/api/parameters");
  const controller = useStore((s) => s.controller);
  const [name, setName] = useState("");
  const [min, setMin] = useState("");
  const [max, setMax] = useState("");

  const entries = catalog.data?.parameters ?? [];
  const list = thresholds.data ?? [];
  const label = (parameter: string) => {
    const entry = entries.find((e) => e.name === parameter);
    return entry ? `${entry.label ?? entry.name}${entry.unit ? ` (${entry.unit})` : ""}` : parameter;
  };
  const save = (next: Threshold[]) =>
    act(async () => {
      await request("PUT", "/api/thresholds", { thresholds: next });
      update((s) => ({ version: s.version + 1 }));
    });

  const minimum = parseDecimal(min);
  const maximum = parseDecimal(max);
  const valid = name !== "" && !Number.isNaN(minimum) && !Number.isNaN(maximum) && (minimum !== null || maximum !== null);

  return (
    <section className="card flex flex-col gap-3">
      <h3 className="label">Límites de aviso</h3>
      <p className="text-sm text-muted">
        Los pones tú: la aplicación no conoce los del fabricante y no inventa ninguno. Se avisa en pantalla y se marca en la
        grabación. Solo se vigilan los parámetros que se estén leyendo.
      </p>
      {list.length === 0 && <p className="text-sm">No hay ninguno.</p>}
      <ul className="flex flex-col gap-1">
        {list.map((t) => (
          <li key={t.parameter} className="flex flex-wrap items-center gap-2 text-sm">
            <span className="min-w-0 flex-1">{label(t.parameter)}</span>
            <span>{t.minimum === null ? "" : `mín. ${number(t.minimum)}`}</span>
            <span>{t.maximum === null ? "" : `máx. ${number(t.maximum)}`}</span>
            {controller && (
              <button
                type="button"
                className="button px-2"
                aria-label={`Quitar el límite de ${label(t.parameter)}`}
                onClick={() => save(list.filter((x) => x.parameter !== t.parameter))}
              >
                <Icon name="close" />
              </button>
            )}
          </li>
        ))}
      </ul>
      {!catalog.data?.available ? (
        <p className="text-sm text-muted">{catalog.data?.problem ?? "Para añadir límites hace falta identificar la electrónica del motor."}</p>
      ) : (
        <form
          className="flex flex-wrap items-end gap-2"
          onSubmit={async (e) => {
            e.preventDefault();
            if (!valid) return;
            if (await save([...list.filter((t) => t.parameter !== name), { parameter: name, minimum, maximum }])) {
              setName("");
              setMin("");
              setMax("");
            }
          }}
        >
          <div className="basis-full">
            {name === "" ? (
              <ParameterSearch label="Parámetro" catalog={entries} selected={list.map((t) => t.parameter)} onAdd={setName} />
            ) : (
              <p className="flex flex-wrap items-center gap-2 text-sm">
                <strong>{label(name)}</strong>
                <button type="button" className="button px-2 py-1 text-xs" onClick={() => setName("")}>
                  Elegir otro
                </button>
              </p>
            )}
          </div>
          <label className="flex flex-col text-sm">
            Mínimo
            <input className="field w-28" inputMode="decimal" value={min} onChange={(e) => setMin(e.target.value)} />
          </label>
          <label className="flex flex-col text-sm">
            Máximo
            <input className="field w-28" inputMode="decimal" value={max} onChange={(e) => setMax(e.target.value)} />
          </label>
          <button type="submit" className="button" disabled={!valid || !controller}>
            Añadir
          </button>
        </form>
      )}
    </section>
  );
}
