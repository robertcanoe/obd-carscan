import type { ServiceItem } from "../../api/types";
import { date, km, number, plural } from "../../lib/format";

/** «Quedan 12.000 km», «Queda 1 día» o «Vencido hace 500 km». */
export function remaining(item: ServiceItem): string {
  const amount = Math.abs(item.remaining);
  if (item.unit === "unknown") return `${number(item.remaining)} (unidad desconocida)`;
  const text = item.unit === "distance" ? km(amount) : plural(amount, "día", "días");
  if (item.remaining < 0) return `Vencido hace ${text}`;
  return `${amount === 1 ? "Queda" : "Quedan"} ${text}`;
}

/** Kilómetros y fecha a los que vence un recordatorio, con lo que falta. */
export function due(
  reminder: { dueKm: number | null; dueDate: string | null },
  kmLeft: number | null,
  daysLeft: number | null,
): string {
  const parts: string[] = [];
  if (reminder.dueKm !== null) {
    const left = kmLeft === null ? "" : ` (${kmLeft > 0 ? `faltan ${km(kmLeft)}` : `pasado ${km(-kmLeft)}`})`;
    parts.push(`a los ${km(reminder.dueKm)}${left}`);
  }

  if (reminder.dueDate !== null) {
    const left =
      daysLeft === null
        ? ""
        : daysLeft === 0
          ? " (hoy)"
          : ` (${daysLeft > 0 ? "en" : "hace"} ${plural(Math.abs(daysLeft), "día", "días")})`;
    parts.push(`el ${date(reminder.dueDate)}${left}`);
  }

  return `Vence ${parts.join(" o ")}`;
}

export function repeats(reminder: { intervalKm: number | null; intervalMonths: number | null }): string | null {
  const parts = [
    reminder.intervalKm === null ? null : km(reminder.intervalKm),
    reminder.intervalMonths === null ? null : plural(reminder.intervalMonths, "mes", "meses"),
  ].filter((p) => p !== null);
  return parts.length === 0 ? null : `Se repite cada ${parts.join(" o ")}`;
}

/** Entero opcional de un campo: null si está vacío, NaN si no es un número entero. */
export function parseInteger(text: string): number | null {
  const clean = text.trim().replace(/[.\s]/g, "");
  if (clean === "") return null;
  return /^\d+$/.test(clean) ? Number(clean) : Number.NaN;
}
