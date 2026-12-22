const DATE_TIME = new Intl.DateTimeFormat("es-ES", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" });
const DAY = new Intl.DateTimeFormat("es-ES", { day: "numeric", month: "short" });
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

/** «hoy 18:42», «ayer 09:10» o «12/12 18:42». */
export function when(value: string | null | undefined, now = new Date()): string {
  if (!value) return "—";
  const date = new Date(value);
  const yesterday = new Date(now);
  yesterday.setDate(now.getDate() - 1);
  if (sameDay(date, now)) return `hoy ${TIME.format(date)}`;
  if (sameDay(date, yesterday)) return `ayer ${TIME.format(date)}`;
  return DATE_TIME.format(date);
}

export function day(value: string, now = new Date()): string {
  const date = new Date(value);
  return sameDay(date, now) ? "hoy" : DAY.format(date);
}

export function age(value: string | null | undefined, now: number): number | null {
  return value ? Math.max(0, Math.round((now - new Date(value).getTime()) / 1000)) : null;
}

export function plural(count: number, one: string, many: string): string {
  return `${count} ${count === 1 ? one : many}`;
}
