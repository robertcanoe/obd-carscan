import { useEffect, useRef, useState, type RefObject } from "react";
import { act, request } from "../../api/client";
import type { OperationAvailability, OperationResult, PreparedOperation } from "../../api/types";
import { useNow } from "../../lib/useNow";
import { useStore } from "../../state/store";
import { useResource } from "../../state/useResource";
import { Notice, Tag } from "../Badges";
import { ConfirmDialog } from "../ConfirmDialog";
import { Icon, type IconName } from "../Icon";

const OUTCOME: Record<OperationResult["outcome"], { label: string; tone: string; icon: IconName }> = {
  verified: { label: "Borrado y comprobado", tone: "text-ok", icon: "check" },
  rejected: { label: "La centralita lo ha rechazado", tone: "text-high", icon: "close" },
  unknown: { label: "No se sabe si se ha borrado", tone: "text-medium", icon: "question" },
  aborted: { label: "No se ha enviado nada", tone: "text-muted", icon: "dash" },
};

/**
 * Borrado de averías (T-502): preparar, confirmar en el diálogo y ver en qué quedó. Solo aparece cuando el
 * servicio dice que la operación existe para el módulo.
 */
export function ClearFaults({ address, hasFaults }: { address: string; hasFaults: boolean }) {
  const { data } = useResource<OperationAvailability[]>(`/api/operations/${address}`);
  const controller = useStore((s) => s.controller);
  const progress = useStore((s) => s.operation);
  const [preparing, setPreparing] = useState(false);
  const [prepared, setPrepared] = useState<PreparedOperation | null>(null);
  const [result, setResult] = useState<OperationResult | null>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const option = data?.find((o) => o.id === "clear-faults");

  if (!prepared && !result && !preparing && (!option || !hasFaults)) return null;

  async function prepare() {
    setResult(null);
    setPreparing(true);
    await act(async () => {
      setPrepared(await request<PreparedOperation>("POST", "/api/operations/prepare", { operation: "clear-faults", module: address }));
    });
    setPreparing(false);
  }

  const why = !controller ? "Otra ventana tiene el control." : (option?.reason ?? null);
  return (
    <div className="flex flex-col gap-2">
      {result && <Result result={result} onClose={() => setResult(null)} />}
      {preparing ? (
        <div className="flex flex-wrap items-center gap-3 text-sm text-muted">
          <progress className="h-2 w-40 accent-(--accent)" aria-label="Preparando el borrado" />
          <span role="status">{progress?.step ?? "Preparando…"}</span>
          <button type="button" className="button" onClick={() => act(() => request("DELETE", "/api/operations/current"))}>
            <Icon name="close" /> Cancelar
          </button>
        </div>
      ) : (
        option && hasFaults && (option.available && controller ? (
          <button ref={trigger} type="button" className="button self-start" onClick={prepare}>
            Borrar averías…
          </button>
        ) : (
          <p className="text-sm text-muted">Borrar averías no está disponible: {why}</p>
        ))
      )}
      {prepared && (
        <ClearDialog
          prepared={prepared}
          returnTo={trigger}
          onClose={() => setPrepared(null)}
          onDone={(done) => {
            setPrepared(null);
            setResult(done);
          }}
        />
      )}
    </div>
  );
}

function ClearDialog({ prepared, returnTo, onClose, onDone }: {
  prepared: PreparedOperation;
  returnTo: RefObject<HTMLButtonElement | null>;
  onClose: () => void;
  onDone: (result: OperationResult) => void;
}) {
  const [checked, setChecked] = useState<string[]>([]);
  const [typed, setTyped] = useState("");
  const [sending, setSending] = useState(false);
  const progress = useStore((s) => s.operation);
  const now = useNow();
  const left = prepared.expiresAt ? Math.max(0, Math.round((Date.parse(prepared.expiresAt) - now) / 1000)) : 0;
  const ready = prepared.key !== null && left > 0
    && prepared.confirmations.every((c) => checked.includes(c.id))
    && typed.trim().toUpperCase() === prepared.module.toUpperCase();

  async function execute() {
    setSending(true);
    const sent = await act(async () => {
      onDone(await request<OperationResult>("POST", "/api/operations/execute",
        { key: prepared.key, confirmations: checked, typedName: typed }));
    });
    if (!sent) setSending(false);
  }

  return (
    <ConfirmDialog
      title={`Borrar averías de ${prepared.module}`}
      confirm={prepared.key ? "Borrar" : undefined}
      cancel={prepared.key ? "Cancelar" : "Cerrar"}
      disabled={!ready}
      busy={sending}
      returnTo={returnTo}
      onConfirm={execute}
      onCancel={() => {
        void act(() => request("DELETE", "/api/operations/current"));
        onClose();
      }}
    >
      <p className="flex flex-wrap gap-2">
        <Tag>Escritura de servicio</Tag>
        <Tag>sin validar en el coche</Tag>
      </p>
      <p>{prepared.effect}</p>
      <ul aria-label="Condiciones comprobadas" className="flex flex-col gap-1">
        {prepared.conditions.map((c) => (
          <li key={c.id} className={`flex items-start gap-2 ${c.met ? "text-ok" : "text-high"}`}>
            <Icon name={c.met ? "check" : "close"} className="mt-0.5 size-4" />
            <span className="sr-only">{c.met ? "Se cumple:" : "No se cumple:"}</span>
            <span>{c.text}</span>
          </li>
        ))}
      </ul>
      <details>
        <summary className="cursor-pointer">Averías que se borrarán ({prepared.faults.length})</summary>
        <ul className="mt-1">
          {prepared.faults.map((f) => (
            <li key={f.code}>
              <span className="font-mono">{f.codeHex}</span> <span lang={f.original ? "de" : undefined}>{f.text}</span>
            </li>
          ))}
        </ul>
      </details>
      {prepared.key === null ? (
        <Notice>No se puede borrar mientras no se cumplan todas las condiciones.</Notice>
      ) : (
        <>
          {prepared.confirmations.map((c) => (
            <label key={c.id} className="flex items-start gap-2">
              <input
                type="checkbox"
                className="mt-1"
                checked={checked.includes(c.id)}
                disabled={sending}
                onChange={(e) =>
                  setChecked((current) => (e.target.checked ? [...current, c.id] : current.filter((id) => id !== c.id)))}
              />
              {c.text}
            </label>
          ))}
          <label className="flex flex-wrap items-center gap-2">
            Escribe {prepared.module} para confirmar:
            <input
              className="field w-28"
              value={typed}
              autoComplete="off"
              spellCheck={false}
              disabled={sending}
              onChange={(e) => setTyped(e.target.value)}
            />
          </label>
          {sending ? (
            <p role="status">{progress?.step ?? "Enviando…"}</p>
          ) : (
            <p className="text-xs text-muted">
              {left > 0 ? `La preparación caduca en ${left} s.` : "La preparación ha caducado: cancela y vuelve a empezar."}
            </p>
          )}
        </>
      )}
    </ConfirmDialog>
  );
}

function faultLabel(result: OperationResult["faults"][number]["result"], outcome: OperationResult["outcome"]) {
  switch (result) {
    case "cleared":
      return { text: "borrada", tone: "text-ok" };
    case "present":
      return { text: outcome === "verified" ? "ha vuelto" : "sigue", tone: "text-medium" };
    case "new":
      return { text: "nueva", tone: "text-high" };
    default:
      return { text: "sin releer", tone: "text-muted" };
  }
}

function Result({ result, onClose }: { result: OperationResult; onClose: () => void }) {
  const look = OUTCOME[result.outcome];
  const card = useRef<HTMLElement>(null);
  // Quien usa el teclado o un lector de pantalla va directo a lo que ha pasado.
  useEffect(() => card.current?.focus(), []);
  return (
    <section ref={card} tabIndex={-1} className="card flex flex-col gap-2" aria-label="Resultado del borrado">
      <p className={`flex items-center gap-2 font-semibold ${look.tone}`} role="status">
        <Icon name={look.icon} />
        {look.label}
      </p>
      <p className="text-sm">{result.message}</p>
      {result.faults.length > 0 && (
        <ul className="text-sm">
          {result.faults.map((f) => {
            const label = faultLabel(f.result, result.outcome);
            return (
              <li key={f.code} className="border-t border-line py-1">
                <span className="font-mono">{f.codeHex}</span> <span lang={f.original ? "de" : undefined}>{f.text}</span>
                <span className={`font-medium ${label.tone}`}> · {label.text}</span>
              </li>
            );
          })}
        </ul>
      )}
      <p className="text-xs text-muted">Antes de borrar se guardó la lectura n.º {result.copyScanId}.</p>
      <button type="button" className="button self-start" onClick={onClose}>
        Cerrar
      </button>
    </section>
  );
}
