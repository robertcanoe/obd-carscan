import type { BmwText, SymptomReading } from "../api/types";
import { useStore } from "../state/store";
import { Tag } from "./Badges";

type Text = Pick<BmwText | SymptomReading, "original" | "translation">;

/** Un texto de BMW en español o, si no hay traducción, tal como viene. Junto a los segundos va <UntranslatedTag />. */
export function Words({ of }: { of: Text }) {
  const simulated = useStore((s) => s.app?.session.simulated ?? false);
  if (of.translation) return of.translation.text;
  return <span lang={simulated ? undefined : "de"}>{of.original}</span>;
}

/** En el simulador los textos no son de BMW ni están en alemán: son inventados. */
export function UntranslatedTag() {
  const simulated = useStore((s) => s.app?.session.simulated ?? false);
  return <Tag>{simulated ? "texto inventado" : "en alemán, sin traducir"}</Tag>;
}

export function Described({ of }: { of: Text }) {
  return (
    <>
      <Words of={of} /> {!of.translation && <UntranslatedTag />}
    </>
  );
}
