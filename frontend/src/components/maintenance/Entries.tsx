import { useState, type FormEvent } from "react";
import { act, download, request } from "../../api/client";
import type { ImportResult, MaintenanceEntry, MaintenanceView } from "../../api/types";
import { date, km, parseDecimal, plural, today } from "../../lib/format";
import { notify, update, useStore } from "../../state/store";
import { ConfirmDialog } from "../ConfirmDialog";
import { parseInteger } from "./text";

const EUROS = new Intl.NumberFormat("es-ES", { style: "currency", currency: "EUR" });
const changed = () => update((s) => ({ version: s.version + 1 }));

function blank() {
  return { date: today(), km: "", title: "", parts: "", cost: "", notes: "" };
}

function EntryForm({ entry, onDone }: { entry: MaintenanceEntry | null; onDone: () => void }) {
  const [form, setForm] = useState(() =>
    entry
      ? {
          date: entry.date,
          km: entry.km === null ? "" : String(entry.km),
          title: entry.title,
          parts: entry.parts ?? "",
          cost: entry.cost === null ? "" : String(entry.cost).replace(".", ","),
          notes: entry.notes ?? "",
        }
      : blank(),
  );
  const distance = parseInteger(form.km);
  const cost = parseDecimal(form.cost);
  const valid = form.title.trim() !== "" && form.date !== "" && !Number.isNaN(distance) && !Number.isNaN(cost);
  const change = (name: keyof typeof form) => (e: { target: { value: string } }) =>
    setForm({ ...form, [name]: e.target.value });

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!valid) return;
    const body = {
      date: form.date,
      km: distance,
      title: form.title,
      parts: form.parts || null,
      cost,
      notes: form.notes || null,
      serviceKind: entry?.serviceKind ?? null,
    };
    const saved = await act(() =>
      entry ? request("PUT", `/api/maintenance/entries/${entry.id}`, body) : request("POST", "/api/maintenance/entries", body),
    );
    if (saved) {
      setForm(blank());
      changed();
      onDone();
    }
  };

  return (
    <form className="flex flex-wrap items-end gap-2" onSubmit={submit} aria-label={entry ? "Cambiar la entrada" : "Nueva entrada"}>
      <label className="flex flex-col text-sm">
        Fecha
        <input type="date" className="field" value={form.date} onChange={change("date")} />
      </label>
      <label className="flex flex-col text-sm">
        Kilómetros
        <input inputMode="numeric" className="field w-28" value={form.km} onChange={change("km")} />
      </label>
      <label className="flex min-w-56 flex-1 flex-col text-sm">
        Qué se hizo
        <input className="field" value={form.title} maxLength={200} onChange={change("title")} />
      </label>
      <label className="flex min-w-40 flex-1 flex-col text-sm">
        Piezas
        <input className="field" value={form.parts} onChange={change("parts")} />
      </label>
      <label className="flex flex-col text-sm">
        Coste (€)
        <input inputMode="decimal" className="field w-28" value={form.cost} onChange={change("cost")} />
      </label>
      <label className="flex basis-full flex-col text-sm">
        Notas
        <textarea className="field" rows={2} value={form.notes} onChange={change("notes")} />
      </label>
      <button type="submit" className="button button-primary" disabled={!valid}>
        {entry ? "Guardar cambios" : "Añadir"}
      </button>
      {entry && (
        <button type="button" className="button" onClick={onDone}>
          Cancelar
        </button>
      )}
    </form>
  );
}

async function importCopy(file: File): Promise<void> {
  let copy: unknown;
  try {
    copy = JSON.parse(await file.text());
  } catch {
    notify("error", "El fichero no es una copia del libro: no es JSON.");
    return;
  }

  await act(async () => {
    const result = await request<ImportResult>("POST", "/api/maintenance/import", copy);
    changed();
    notify(
      "ok",
      `Importadas ${plural(result.entries, "entrada", "entradas")} y ${plural(result.reminders, "recordatorio", "recordatorios")}; ${result.skipped} ya estaban.`,
    );
  });
}

/** El libro de mantenimiento, con su copia en un fichero (F-42). */
export function Entries({ book }: { book: MaintenanceView }) {
  const controller = useStore((s) => s.controller);
  const car = useStore((s) => s.app?.car.id ?? "coche");
  const [editing, setEditing] = useState<MaintenanceEntry | null>(null);
  const [doomed, setDoomed] = useState<MaintenanceEntry | null>(null);

  return (
    <section className="card flex flex-col gap-3" aria-labelledby="libro">
      <div className="flex flex-wrap items-center gap-2">
        <h3 id="libro" className="label">
          Libro de mantenimiento
        </h3>
        <span className="ml-auto flex flex-wrap items-center gap-2">
          <button type="button" className="button" onClick={() => act(() => download("/api/maintenance/export", `libro-${car}-${today()}.json`))}>
            Exportar copia
          </button>
          <button type="button" className="button" onClick={() => act(() => download("/api/maintenance/report", "libro.html"))}>
            Para imprimir
          </button>
          {controller && (
            <label className="button cursor-pointer focus-within:border-accent">
              Importar copia
              <input
                type="file"
                accept=".json,application/json"
                className="sr-only"
                onChange={(e) => {
                  const file = e.target.files?.[0];
                  e.target.value = "";
                  if (file) void importCopy(file);
                }}
              />
            </label>
          )}
        </span>
      </div>
      {book.entries.length === 0 && <p className="text-sm">Todavía no hay ninguna entrada.</p>}
      <ul className="flex flex-col">
        {book.entries.map((e) => (
          <li key={e.id} className="flex flex-wrap items-start gap-x-4 gap-y-1 border-b border-line py-2 last:border-0">
            <p className="w-24 text-sm">{date(e.date)}</p>
            <div className="min-w-48 flex-1">
              <p className="font-medium">{e.title}</p>
              <p className="text-xs text-muted">
                {[e.km === null ? null : km(e.km), e.parts, e.cost === null ? null : EUROS.format(e.cost)]
                  .filter((p) => p !== null)
                  .join(" · ")}
              </p>
              {e.notes && <p className="text-xs whitespace-pre-line text-muted">{e.notes}</p>}
            </div>
            {controller && (
              <span className="flex gap-2">
                <button type="button" className="button" onClick={() => setEditing(e)} aria-label={`Cambiar ${e.title}`}>
                  Cambiar
                </button>
                <button type="button" className="button" onClick={() => setDoomed(e)} aria-label={`Borrar ${e.title}`}>
                  Borrar
                </button>
              </span>
            )}
          </li>
        ))}
      </ul>
      {controller && <EntryForm key={editing?.id ?? "new"} entry={editing} onDone={() => setEditing(null)} />}
      {doomed && (
        <ConfirmDialog
          title="Borrar la entrada"
          confirm="Borrar"
          onCancel={() => setDoomed(null)}
          onConfirm={async () => {
            if (await act(() => request("DELETE", `/api/maintenance/entries/${doomed.id}`))) changed();
            if (editing?.id === doomed.id) setEditing(null);
            setDoomed(null);
          }}
        >
          <p>
            «{doomed.title}», {date(doomed.date)}. No se puede recuperar.
          </p>
        </ConfirmDialog>
      )}
    </section>
  );
}
