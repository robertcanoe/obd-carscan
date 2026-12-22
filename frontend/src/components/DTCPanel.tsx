import { useState } from "react";
import type { DTCCode } from "../types";

export function DTCPanel() {
  const [codes, setCodes] = useState<DTCCode[]>([]);

  async function scan() {
    const res = await fetch("/api/dtc");
    const json = await res.json();
    setCodes(json.codes);
  }

  return (
    <section className="bg-[#1c2128] border border-[#2a303a] rounded p-5 mx-7 mb-7">
      <div className="flex justify-between items-center mb-3">
        <h2 className="text-sm font-semibold">Códigos de fallo (DTC)</h2>
        <div className="flex gap-2">
          <button
            onClick={scan}
            className="bg-[#4a7fa5] text-[#0e1013] font-semibold text-sm px-4 py-2 rounded"
          >
            Escanear
          </button>
          <button
            disabled
            title="Desactivado: esta versión no comprueba el resultado del borrado"
            className="bg-[#2a303a] text-[#7a828e] font-semibold text-sm px-4 py-2 rounded cursor-not-allowed"
          >
            Borrar códigos
          </button>
        </div>
      </div>

      <p className="text-[#c98a2c] text-xs mb-3">
        El borrado está desactivado: esta versión no comprueba si la centralita
        lo ha aceptado.
      </p>

      <ul className="border-t border-[#2a303a]">
        {codes.length === 0 && (
          <li className="text-[#7a828e] py-3 text-sm">Sin códigos leídos aún</li>
        )}
        {codes.map((c, i) => (
          <li
            key={i}
            className="flex gap-3 py-2.5 border-b border-[#2a303a] text-sm"
          >
            <span className="text-[#c98a2c] font-bold min-w-[60px]">
              {c.code}
            </span>
            <span>{c.description}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}
