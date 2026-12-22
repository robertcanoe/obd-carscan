import { useState } from "react";
import { act, request } from "../../api/client";
import type { Panel, PanelSet } from "../../api/types";
import { update } from "../../state/store";
import { Icon } from "../Icon";

const refetch = () => update((s) => ({ version: s.version + 1 }));

function Editor({ panels, selection, onClose }: { panels: PanelSet; selection: string[]; onClose: () => void }) {
  const [draft, setDraft] = useState<Panel[]>(panels.panels);
  const [name, setName] = useState("");

  const move = (from: number, to: number) => {
    const next = [...draft];
    const [panel] = next.splice(from, 1);
    next.splice(to, 0, panel);
    setDraft(next);
  };

  return (
    <div className="card flex flex-col gap-2">
      <h3 className="label">Paneles</h3>
      <ol className="flex flex-col gap-2">
        {draft.map((panel, i) => (
          <li key={i} className="flex flex-wrap items-center gap-2">
            <input
              className="field"
              value={panel.name}
              maxLength={40}
              aria-label={`Nombre del panel ${i + 1}`}
              onChange={(e) => setDraft(draft.map((p, j) => (j === i ? { ...p, name: e.target.value } : p)))}
            />
            <span className="text-sm text-muted">{panel.parameters.length} parámetros</span>
            <span className="ml-auto flex gap-1">
              <button type="button" className="button px-2" disabled={i === 0} aria-label={`Subir ${panel.name}`} onClick={() => move(i, i - 1)}>
                ↑
              </button>
              <button type="button" className="button px-2" disabled={i === draft.length - 1} aria-label={`Bajar ${panel.name}`} onClick={() => move(i, i + 1)}>
                ↓
              </button>
              <button type="button" className="button px-2" disabled={draft.length === 1} aria-label={`Borrar ${panel.name}`} onClick={() => setDraft(draft.filter((_, j) => j !== i))}>
                <Icon name="close" />
              </button>
            </span>
          </li>
        ))}
      </ol>
      <div className="flex flex-wrap items-center gap-2 border-t border-line pt-2">
        <input className="field" value={name} maxLength={40} placeholder="Panel nuevo" aria-label="Nombre del panel nuevo" onChange={(e) => setName(e.target.value)} />
        <button
          type="button"
          className="button"
          disabled={!name.trim() || selection.length === 0}
          onClick={() => {
            setDraft([...draft, { name: name.trim(), parameters: selection }]);
            setName("");
          }}
        >
          Añadir con los parámetros que se muestran
        </button>
      </div>
      <div className="flex flex-wrap justify-end gap-2">
        <button
          type="button"
          className="button mr-auto"
          onClick={async () => {
            if (await act(() => request("POST", "/api/panels/restore"))) {
              refetch();
              onClose();
            }
          }}
        >
          Restaurar los de serie
        </button>
        <button type="button" className="button" onClick={onClose}>
          Cancelar
        </button>
        <button
          type="button"
          className="button button-primary"
          onClick={async () => {
            if (await act(() => request("PUT", "/api/panels", { panels: draft }))) {
              refetch();
              onClose();
            }
          }}
        >
          Guardar
        </button>
      </div>
    </div>
  );
}

/** Pestañas de paneles (F-22): motor, turbo y filtro de serie, o los tuyos. */
export function PanelBar({ panels, tab, modified, selection, controller, onTab }: {
  panels: PanelSet;
  tab: number;
  modified: boolean;
  selection: string[];
  controller: boolean;
  onTab: (tab: number) => void;
}) {
  const [editing, setEditing] = useState(false);
  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap items-center gap-1" role="group" aria-label="Paneles">
        {panels.panels.map((panel, i) => (
          <button
            key={i}
            type="button"
            aria-pressed={tab === i && !modified}
            className={`button ${tab === i && !modified ? "border-accent text-accent" : ""}`}
            onClick={() => onTab(i)}
          >
            {panel.name}
          </button>
        ))}
        {modified && <span className="text-sm text-muted">Selección modificada</span>}
        {controller && (
          <button type="button" className="button ml-auto" onClick={() => setEditing(!editing)}>
            Editar paneles
          </button>
        )}
      </div>
      {editing && <Editor panels={panels} selection={selection} onClose={() => setEditing(false)} />}
    </div>
  );
}
