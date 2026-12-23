const DATE_TIME = new Intl.DateTimeFormat("es-ES", { day: "numeric", month: "numeric", hour: "2-digit", minute: "2-digit" });
const DATE_TIME_YEAR = new Intl.DateTimeFormat("es-ES", { dateStyle: "short", timeStyle: "short" });
const DAY = new Intl.DateTimeFormat("es-ES", { day: "numeric", month: "short" });
const DAY_YEAR = new Intl.DateTimeFormat("es-ES", { day: "numeric", month: "short", year: "numeric" });
const TIME = new Intl.DateTimeFormat("es-ES", { hour: "2-digit", minute: "2-digit" });
const NUMBER = new Intl.NumberFormat("es-ES", { maximumFractionDigits: 3 });

export function hex(address: number): string {
  return address.toString(16).toUpperCase().padStart(2, "0");
}

export function number(value: number | null | undefined, digits?: number): string {
  if (value === null || value === undefined) return "—";
  return digits === undefined ? NUMBER.format(value) : value.toLocaleString("es-ES", {
    minimumFractionDigits: digits,
    maximumFractionDigits: digits,
  });
}

export function km(value: number | null | undefined): string {
  return value === null || value === undefined ? "no disponible" : `${NUMBER.format(value)} km`;
}

function sameDay(a: Date, b: Date): boolean {
  return a.toDateString() === b.toDateString();
}

/** «hoy 18:42», «ayer 09:10», «3/12, 18:42» o, si es de otro año, «3/12/25, 18:42». */
export function when(value: string | null | undefined, now = new Date()): string {
  if (!value) return "—";
  const date = new Date(value);
  const yesterday = new Date(now);
  yesterday.setDate(now.getDate() - 1);
  if (sameDay(date, now)) return `hoy ${TIME.format(date)}`;
  if (sameDay(date, yesterday)) return `ayer ${TIME.format(date)}`;
  return (date.getFullYear() === now.getFullYear() ? DATE_TIME : DATE_TIME_YEAR).format(date);
}

export function day(value: string, now = new Date()): string {
  const date = new Date(value);
  return sameDay(date, now) ? "hoy" : (date.getFullYear() === now.getFullYear() ? DAY : DAY_YEAR).format(date);
}

const FULL_DAY = new Intl.DateTimeFormat("es-ES", { day: "2-digit", month: "2-digit", year: "numeric" });

/** Una fecha sin hora (<c>2026-11-03</c>), en hora local: «03/11/2026». */
export function date(value: string): string {
  return FULL_DAY.format(new Date(`${value}T00:00:00`));
}

/** La fecha de hoy como la esperan los campos de fecha y el servicio. */
export function today(now = new Date()): string {
  const month = String(now.getMonth() + 1).padStart(2, "0");
  return `${now.getFullYear()}-${month}-${String(now.getDate()).padStart(2, "0")}`;
}

export function age(value: string | null | undefined, now: number): number | null {
  return value ? Math.max(0, Math.round((now - new Date(value).getTime()) / 1000)) : null;
}

/** Duración «mm:ss» u «h:mm:ss». */
export function elapsed(ms: number): string {
  const seconds = Math.max(0, Math.floor(ms / 1000));
  const h = Math.floor(seconds / 3600);
  const mm = String(Math.floor(seconds / 60) % 60).padStart(2, "0");
  const ss = String(seconds % 60).padStart(2, "0");
  return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
}

/** Número escrito con coma o punto decimal; null si está vacío, NaN si no es un número. */
export function parseDecimal(text: string): number | null {
  const clean = text.trim().replace(",", ".");
  if (clean === "") return null;
  return /^-?\d+(\.\d+)?$/.test(clean) ? Number(clean) : Number.NaN;
}

export function plural(count: number, one: string, many: string): string {
  return `${count} ${count === 1 ? one : many}`;
}
