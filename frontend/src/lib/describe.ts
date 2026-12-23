const WORDS: Record<string, string> = {
  direccion: "dirección",
  peticion: "petición",
  grabacion: "grabación",
  duracion: "duración",
  version: "versión",
  maximo: "máximo",
  codigos: "códigos",
  codigo: "código",
  parametro: "parámetro",
  parametros: "parámetros",
  cuantos: "cuántos",
  cuantas: "cuántas",
  ultima: "última",
  segun: "según",
  modulo: "módulo",
  modulos: "módulos",
  averias: "averías",
};

/** «paradoSegunUsuario» → «parado según usuario». */
function label(key: string): string {
  return key
    .replace(/([a-z\d])([A-Z])/g, "$1 $2")
    .toLowerCase()
    .split(" ")
    .map((word) => WORDS[word] ?? word)
    .join(" ");
}

function text(value: unknown): string {
  if (value === true) return "sí";
  if (value === false) return "no";
  if (Array.isArray(value)) return value.map(text).join(", ");
  if (value !== null && typeof value === "object") return describe(value);
  return String(value);
}

/** El detalle de una anotación del registro, en una línea que se pueda leer. Lo vacío no se enseña. */
export function describe(detail: unknown): string {
  if (detail === null || typeof detail !== "object" || Array.isArray(detail)) return detail === null ? "" : text(detail);
  return Object.entries(detail)
    .filter(([, value]) => value !== null && value !== "")
    .map(([key, value]) => `${label(key)}: ${text(value)}`)
    .join(" · ");
}
