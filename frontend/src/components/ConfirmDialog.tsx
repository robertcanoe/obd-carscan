import { useEffect, useRef, type ReactNode, type RefObject } from "react";

/**
 * Un diálogo modal del navegador: el foco queda dentro, Escape cancela y al cerrarse el foco vuelve a quien lo abrió
 * (o a `returnTo`, si el botón que lo abrió se ha redibujado entretanto).
 */
export function ConfirmDialog({ title, children, confirm, cancel = "Cancelar", disabled = false, busy = false, returnTo, onConfirm, onCancel }: {
  title: string;
  children: ReactNode;
  /** Sin acción, el diálogo solo se puede cerrar. */
  confirm?: string;
  cancel?: string;
  disabled?: boolean;
  /** Mientras se envía no se puede cancelar. */
  busy?: boolean;
  returnTo?: RefObject<HTMLElement | null>;
  onConfirm?: () => void;
  onCancel: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const element = dialog.current;
    if (!element) return;
    // Las referencias ya apuntan a lo dibujado cuando se ejecuta el efecto.
    const opener = returnTo?.current ?? document.activeElement;
    if (typeof element.showModal === "function") element.showModal();
    else element.setAttribute("open", "");
    return () => {
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus();
    };
  }, [returnTo]);

  return (
    <dialog
      ref={dialog}
      aria-labelledby="confirm-title"
      className="m-auto max-w-lg rounded-xl border border-line bg-surface p-5 text-ink backdrop:bg-black/60"
      onCancel={(e) => {
        e.preventDefault();
        if (!busy) onCancel();
      }}
    >
      <h2 id="confirm-title" className="mb-3 text-lg font-bold">
        {title}
      </h2>
      <div className="flex flex-col gap-2 text-sm">{children}</div>
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className="button" disabled={busy} onClick={onCancel}>
          {cancel}
        </button>
        {confirm && (
          <button type="button" className="button button-primary" disabled={disabled || busy} onClick={onConfirm}>
            {confirm}
          </button>
        )}
      </div>
    </dialog>
  );
}
