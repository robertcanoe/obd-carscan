import { useStore } from "../../state/store";
import { Icon } from "../Icon";

/** Por qué no hay ningún botón que escriba en el coche, y que no se puede activar. */
export function ReadOnly() {
  const locked = useStore((s) => s.app?.readOnly ?? false);
  if (!locked) return null;
  return (
    <section className="card flex flex-col gap-2 text-sm" aria-labelledby="solo-lectura">
      <h3 id="solo-lectura" className="label">
        Solo lectura
      </h3>
      <p className="flex items-start gap-2">
        <Icon name="check" className="mt-0.5 size-4 text-ok" />
        <span>
          La aplicación solo lee. No puede borrar averías, codificar, reiniciar intervalos ni mover ningún componente, y no hay
          ningún ajuste para activarlo.
        </span>
      </p>
      <p className="text-muted">
        Será así hasta que las lecturas se hayan comprobado en tu coche. El último punto antes del cable solo deja pasar lecturas
        conocidas, y cualquier intento de otra cosa queda anotado en Actividad.
      </p>
    </section>
  );
}
