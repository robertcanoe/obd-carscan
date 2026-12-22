import { useEffect, useRef, type ReactNode } from "react";

/** Un diálogo modal del navegador: el foco queda dentro y Escape cancela. */
export function ConfirmDialog({ title, children, confirm, disabled = false, onConfirm, onCancel }: {
  title: string;
  children: ReactNode;
  confirm: string;
  disabled?: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const element = dialog.current;
    if (!element) return;
    if (typeof element.showModal === "function") element.showModal();
    else element.setAttribute("open", "");
  }, []);

  return (
    <dialog
      ref={dialog}
      aria-labelledby="confirm-title"
      className="m-auto max-w-lg rounded-xl border border-line bg-surface p-5 text-ink backdrop:bg-black/60"
      onCancel={(e) => {
        e.preventDefault();
        onCancel();
      }}
    >
      <h2 id="confirm-title" className="mb-3 text-lg font-bold">
        {title}
      </h2>
      <div className="flex flex-col gap-2 text-sm">{children}</div>
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className="button" onClick={onCancel}>
          Cancelar
        </button>
        <button type="button" className="button button-primary" disabled={disabled} onClick={onConfirm}>
          {confirm}
        </button>
      </div>
    </dialog>
  );
}
