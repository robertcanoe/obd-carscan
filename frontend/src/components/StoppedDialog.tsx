import { startScan } from "../state/scan";
import { update, useStore } from "../state/store";
import { ConfirmDialog } from "./ConfirmDialog";

/** La DDE no da la velocidad: solo quien está en el coche puede decir que está parado. */
export function StoppedDialog() {
  const question = useStore((s) => s.stoppedQuestion);
  if (!question) return null;
  return (
    <ConfirmDialog
      title="¿El coche está parado?"
      confirm="Está parado: escanear"
      onConfirm={() => void startScan(question.modules, true)}
      onCancel={() => update({ stoppedQuestion: null })}
    >
      <p>La electrónica del motor no da la velocidad y la aplicación no puede comprobarlo.</p>
      <p>
        Un escaneo pregunta también al airbag, a los frenos y a la dirección. Confírmalo solo si el coche está detenido,
        con el freno de mano puesto.
      </p>
    </ConfirmDialog>
  );
}
