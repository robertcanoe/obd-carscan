import { useSyncExternalStore } from "react";

function subscribe(listener: () => void): () => void {
  window.addEventListener("hashchange", listener);
  return () => window.removeEventListener("hashchange", listener);
}

/** Rutas en el fragmento (<c>#/centralitas/12</c>): no hace falta configurar nada en el servidor. */
export function useRoute(): string[] {
  const hash = useSyncExternalStore(subscribe, () => window.location.hash);
  return hash.replace(/^#\/?/, "").split("/").filter(Boolean);
}

export function href(...parts: (string | number)[]): string {
  return `#/${parts.join("/")}`;
}
