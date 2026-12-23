import { useState } from "react";
import { act, request } from "../api/client";
import type { ScanSummary } from "../api/types";
import { when } from "../lib/format";
import { update, useStore } from "../state/store";

/** Lo que el usuario apunta de un escaneo, para reconocerlo al comparar: «antes de cambiar la EGR». */
export function ScanNote({ scan }: { scan: ScanSummary }) {
  const controller = useStore((s) => s.controller);
  const [draft, setDraft] = useState<string | null>(null);

  if (draft === null) {
    return (
      <span className="flex flex-wrap items-center gap-2">
        {scan.note && <span>{scan.note}</span>}
        {controller && (
          <button
            type="button"
            className="cursor-pointer text-xs text-muted underline"
            aria-label={`${scan.note ? "Cambiar la nota del" : "Añadir nota al"} escaneo de ${when(scan.startedAt)}`}
            onClick={() => setDraft(scan.note ?? "")}
          >
            {scan.note ? "Cambiar" : "Añadir nota"}
          </button>
        )}
      </span>
    );
  }

  return (
    <form
      className="flex gap-1"
      onSubmit={(event) => {
        event.preventDefault();
        void act(async () => {
          await request("PUT", `/api/scans/${scan.id}/note`, { note: draft });
          setDraft(null);
          update((s) => ({ version: s.version + 1 }));
        });
      }}
      onKeyDown={(event) => {
        if (event.key === "Escape") setDraft(null);
      }}
    >
      <input
        className="field min-w-40 flex-1 px-2 py-1"
        value={draft}
        maxLength={300}
        autoFocus
        aria-label={`Nota del escaneo de ${when(scan.startedAt)}`}
        placeholder="Antes de cambiar la EGR"
        onChange={(event) => setDraft(event.target.value)}
      />
      <button type="submit" className="button px-2 py-1 text-xs">Guardar</button>
    </form>
  );
}
