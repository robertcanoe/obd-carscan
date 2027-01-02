import { useState } from "react";
import { act, download, request } from "../api/client";
import type { RecordingSummary } from "../api/types";
import { Notice } from "../components/Badges";
import { ConfirmDialog } from "../components/ConfirmDialog";
import { href } from "../lib/router";
import { elapsed, plural, when } from "../lib/format";
import { update, useStore } from "../state/store";
import { useResource } from "../state/useResource";

export function Grabaciones() {
  const { data, error } = useResource<RecordingSummary[]>("/api/recordings");
  const controller = useStore((s) => s.controller);
  const bmw = useStore((s) => s.app?.car.needsBmwData ?? true);
  const [doomed, setDoomed] = useState<RecordingSummary | null>(null);

  return (
    <div className="flex flex-col gap-4">
      <h2 className="text-xl font-bold">Grabaciones</h2>
      <a className="text-sm underline" href={href("vivo")}>
        Volver a En vivo
      </a>
      {error && <Notice tone="text-high">{error}</Notice>}
      {data?.length === 0 && <p className="text-muted">Todavía no hay ninguna.</p>}
      <ul className="flex flex-col gap-2">
        {data?.map((r) => (
          <li key={r.id} className="card flex flex-wrap items-center gap-x-4 gap-y-1">
            <a className="font-semibold underline" href={href("vivo", "grabacion", r.id)}>
              {r.name}
            </a>
            <span className="text-sm text-muted">
              {when(r.startedAt)} · {elapsed(r.durationMs)} · {plural(r.channels, "parámetro", "parámetros")} ·{" "}
              {plural(r.markers, "marca", "marcas")}
              {bmw && ` · ${r.sgbd}`}
              {!r.stoppedAt && " · en marcha"}
            </span>
            <span className="ml-auto flex gap-2">
              <button type="button" className="button" onClick={() => act(() => download(`/api/recordings/${r.id}/csv`, "grabacion.csv"))}>
                CSV
              </button>
              {controller && r.stoppedAt && (
                <button type="button" className="button" onClick={() => setDoomed(r)}>
                  Borrar
                </button>
              )}
            </span>
          </li>
        ))}
      </ul>
      {doomed && (
        <ConfirmDialog
          title="Borrar la grabación"
          confirm="Borrar"
          onCancel={() => setDoomed(null)}
          onConfirm={async () => {
            if (await act(() => request("DELETE", `/api/recordings/${doomed.id}`))) update((s) => ({ version: s.version + 1 }));
            setDoomed(null);
          }}
        >
          <p>
            «{doomed.name}», {elapsed(doomed.durationMs)}. No se puede recuperar; descarga antes el CSV si quieres
            conservarla.
          </p>
        </ConfirmDialog>
      )}
    </div>
  );
}
