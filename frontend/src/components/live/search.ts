import type { CatalogEntry } from "../../api/types";

/** Sin acentos ni mayúsculas, para buscar. */
export function fold(text: string): string {
  return text.normalize("NFD").replace(/\p{Diacritic}/gu, "").toLowerCase();
}

const literal = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

/** Lo bien que responde un parámetro a lo buscado: menos es mejor; null si le falta alguna palabra. */
function rank(entry: CatalogEntry, words: string[], phrase: string): number | null {
  const label = fold(entry.label ?? "");
  const technical = fold(`${entry.name} ${entry.original ?? ""}`);
  if (!words.every((word) => label.includes(word) || technical.includes(word))) return null;
  if (label.startsWith(phrase)) return 0;
  if (words.every((word) => new RegExp(`(^|[^\\p{L}\\p{N}])${literal(word)}`, "u").test(label))) return 1;
  return words.every((word) => label.includes(word)) ? 2 : 3;
}

/**
 * Los parámetros que tienen todas las palabras, en cualquier orden, en su nombre en español, técnico u original. Primero los que
 * empiezan igual, y entre los que responden igual de bien, los de nombre más corto, que son los habituales.
 */
export function search(catalog: CatalogEntry[], query: string): CatalogEntry[] {
  const phrase = fold(query.trim());
  const words = phrase.split(/\s+/).filter(Boolean);
  if (phrase.length < 2) return [];
  return catalog
    .map((entry) => ({ entry, rank: rank(entry, words, phrase) }))
    .filter((found): found is { entry: CatalogEntry; rank: number } => found.rank !== null)
    .sort((a, b) => a.rank - b.rank || (a.entry.label ?? a.entry.name).length - (b.entry.label ?? b.entry.name).length
      || a.entry.name.localeCompare(b.entry.name))
    .map((found) => found.entry);
}
