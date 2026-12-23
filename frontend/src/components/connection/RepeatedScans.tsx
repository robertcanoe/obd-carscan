import type { RepeatedReading } from "../../api/types";
import { href } from "../../lib/router";
import { Notice } from "../Badges";
import { ScanControls } from "../ScanControls";

/** Si varios escaneos seguidos leen lo mismo: lo dice el servicio comparándolos. */
export function RepeatedScans({ reading }: { reading: RepeatedReading | null }) {
  return (
    <div className="flex flex-col gap-3">
      <p className="text-sm text-muted">
        Escanea tres veces seguidas sin tocar nada. Si una centralita contesta una vez sí y otra no, o una avería va y viene, todavía
        no te puedes fiar de lo que leas.
      </p>
      {reading && reading.equal > 0 && (
        <p className="text-sm">
          {reading.equal >= reading.needed
            ? `Los últimos ${reading.equal} escaneos han leído lo mismo.`
            : reading.equal === 1
              ? "Hay un escaneo completo: falta repetirlo."
              : `Van ${reading.equal} iguales de ${reading.needed}.`}{" "}
          <a className="underline" href={href("averias")}>Ver los escaneos</a>
        </p>
      )}
      {reading && reading.differences.length > 0 && (
        <div>
          <Notice>El escaneo n.º {reading.compared} y el siguiente no leyeron lo mismo:</Notice>
          <ul className="mt-1 list-disc pl-9 text-sm">
            {reading.differences.map((difference) => (
              <li key={difference}>{difference}</li>
            ))}
          </ul>
        </div>
      )}
      <ScanControls />
    </div>
  );
}
