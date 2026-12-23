import { useEffect } from "react";
import { dismiss, useStore, type Toast } from "../state/store";
import { Icon } from "./Icon";

function ToastItem({ toast }: { toast: Toast }) {
  useEffect(() => {
    if (toast.level === "error") return;
    const timer = window.setTimeout(() => dismiss(toast.id), 6000);
    return () => window.clearTimeout(timer);
  }, [toast]);

  const tone = toast.level === "error" ? "border-high" : toast.level === "ok" ? "border-ok" : "border-line";
  return (
    <li className={`card flex items-start gap-2 border-l-4 py-2 shadow-lg ${tone}`} role={toast.level === "error" ? "alert" : undefined}>
      <Icon name={toast.level === "error" ? "triangle" : toast.level === "ok" ? "check" : "info"} className="mt-0.5 size-4" />
      <span className="text-sm">{toast.text}</span>
      <button type="button" className="ml-2 cursor-pointer text-muted" onClick={() => dismiss(toast.id)} aria-label="Cerrar aviso">
        <Icon name="close" />
      </button>
    </li>
  );
}

/** Avisos en una esquina, sin tapar los datos. Quedan también en Actividad. */
export function Toasts() {
  const toasts = useStore((s) => s.toasts);
  return (
    <ul aria-live="polite" className="fixed right-3 bottom-3 z-10 flex max-w-sm flex-col gap-2">
      {toasts.map((toast) => (
        <ToastItem key={toast.id} toast={toast} />
      ))}
    </ul>
  );
}
