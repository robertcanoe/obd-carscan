import { useState, type FormEvent } from "react";
import { act, request } from "../../api/client";
import type { MaintenanceView, ReminderState, ReminderView } from "../../api/types";
import { date, today } from "../../lib/format";
import { update, useStore } from "../../state/store";
import { Notice } from "../Badges";
import { ConfirmDialog } from "../ConfirmDialog";
import { Icon, type IconName } from "../Icon";
import { due, parseInteger, repeats } from "./text";

const STATES: Record<ReminderState, { icon: IconName; tone: string; label: string }> = {
  overdue: { icon: "triangleSolid", tone: "text-high", label: "Vencido" },
  soon: { icon: "triangle", tone: "text-medium", label: "Pronto" },
  ok: { icon: "check", tone: "text-ok", label: "Al día" },
  unknown: { icon: "question", tone: "text-muted", label: "Sin kilometraje" },
  done: { icon: "check", tone: "text-muted", label: "Hecho" },
};

const changed = () => update((s) => ({ version: s.version + 1 }));

function DoneDialog({ view, odometer, onClose }: { view: ReminderView; odometer: number | null; onClose: () => void }) {
  const [day, setDay] = useState(today());
  const [distance, setDistance] = useState(odometer === null ? "" : String(odometer));
  const [addEntry, setAddEntry] = useState(true);
  const value = parseInteger(distance);
  return (
    <ConfirmDialog
      title={`Hecho: ${view.reminder.title}`}
      confirm="Guardar"
      disabled={day === "" || Number.isNaN(value)}
      onCancel={onClose}
      onConfirm={async () => {
        const body = { date: day, km: value, addEntry };
        if (await act(() => request("POST", `/api/maintenance/reminders/${view.reminder.id}/done`, body))) {
          changed();
          onClose();
        }
      }}
    >
      <label className="flex flex-col">
        Fecha
        <input type="date" className="field" value={day} onChange={(e) => setDay(e.target.value)} />
      </label>
      <label className="flex flex-col">
        Kilometraje
        <input inputMode="numeric" className="field" value={distance} onChange={(e) => setDistance(e.target.value)} />
      </label>
      <label className="flex items-center gap-2">
        <input type="checkbox" checked={addEntry} onChange={(e) => setAddEntry(e.target.checked)} />
        Anotarlo en el libro
      </label>
      {(view.reminder.intervalKm !== null || view.reminder.intervalMonths !== null) && (
        <p className="text-muted">Se programará el siguiente a partir de esta fecha y kilometraje.</p>
      )}
    </ConfirmDialog>
  );
}

function AddReminder() {
  const empty = { title: "", dueKm: "", dueDate: "", intervalKm: "", intervalMonths: "" };
  const [form, setForm] = useState(empty);
  const numbers = {
    dueKm: parseInteger(form.dueKm),
    intervalKm: parseInteger(form.intervalKm),
    intervalMonths: parseInteger(form.intervalMonths),
  };
  const valid =
    form.title.trim() !== "" &&
    !Object.values(numbers).some((n) => Number.isNaN(n)) &&
    (numbers.dueKm !== null || form.dueDate !== "");
  const field = (name: keyof typeof empty, label: string, type = "text") => (
    <label className="flex flex-col text-sm">
      {label}
      <input
        type={type}
        inputMode={type === "text" && name !== "title" ? "numeric" : undefined}
        className="field w-40"
        value={form[name]}
        onChange={(e) => setForm({ ...form, [name]: e.target.value })}
      />
    </label>
  );
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!valid) return;
    const body = { title: form.title, dueDate: form.dueDate || null, ...numbers };
    if (await act(() => request("POST", "/api/maintenance/reminders", body))) {
      setForm(empty);
      changed();
    }
  };

  return (
    <form className="flex flex-wrap items-end gap-2" onSubmit={submit} aria-label="Nuevo recordatorio">
      {field("title", "Qué recordar")}
      {field("dueKm", "A los km")}
      {field("dueDate", "O antes del", "date")}
      {field("intervalKm", "Repetir cada km")}
      {field("intervalMonths", "Repetir cada meses")}
      <button type="submit" className="button button-primary" disabled={!valid}>
        Añadir
      </button>
    </form>
  );
}

/** Recordatorios del libro: vencen por distancia o por tiempo (F-42). */
export function Reminders({ book }: { book: MaintenanceView }) {
  const controller = useStore((s) => s.controller);
  const [finishing, setFinishing] = useState<ReminderView | null>(null);
  const [doomed, setDoomed] = useState<ReminderView | null>(null);

  return (
    <section className="card flex flex-col gap-3" aria-labelledby="recordatorios">
      <h3 id="recordatorios" className="label">
        Recordatorios
      </h3>
      {book.odometerKm === null && book.reminders.some((r) => r.reminder.dueKm !== null) && (
        <Notice tone="text-muted">No se conoce el kilometraje: escanea el coche o anótalo en el libro.</Notice>
      )}
      {book.reminders.length === 0 && <p className="text-sm">No hay ninguno.</p>}
      <ul className="flex flex-col">
        {book.reminders.map((view) => {
          const state = STATES[view.state];
          const reminder = view.reminder;
          return (
            <li key={reminder.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 border-b border-line py-2 last:border-0">
              <span className={`flex w-28 items-center gap-1.5 text-sm font-semibold ${state.tone}`}>
                <Icon name={state.icon} />
                {state.label}
              </span>
              <div className="min-w-48 flex-1">
                <p className="font-medium">{reminder.title}</p>
                <p className="text-xs text-muted">
                  {reminder.doneAt ? `Hecho el ${date(reminder.doneAt)}` : due(reminder, view.kmLeft, view.daysLeft)}
                  {!reminder.doneAt && repeats(reminder) && ` · ${repeats(reminder)}`}
                </p>
              </div>
              {controller && (
                <span className="flex gap-2">
                  {!reminder.doneAt && (
                    <button type="button" className="button" onClick={() => setFinishing(view)}>
                      Hecho
                    </button>
                  )}
                  <button type="button" className="button" onClick={() => setDoomed(view)} aria-label={`Borrar el recordatorio ${reminder.title}`}>
                    Borrar
                  </button>
                </span>
              )}
            </li>
          );
        })}
      </ul>
      {controller && <AddReminder />}
      {finishing && <DoneDialog view={finishing} odometer={book.odometerKm} onClose={() => setFinishing(null)} />}
      {doomed && (
        <ConfirmDialog
          title="Borrar el recordatorio"
          confirm="Borrar"
          onCancel={() => setDoomed(null)}
          onConfirm={async () => {
            if (await act(() => request("DELETE", `/api/maintenance/reminders/${doomed.reminder.id}`))) changed();
            setDoomed(null);
          }}
        >
          <p>«{doomed.reminder.title}». No se puede recuperar.</p>
        </ConfirmDialog>
      )}
    </section>
  );
}
