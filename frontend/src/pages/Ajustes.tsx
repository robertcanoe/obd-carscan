import { Backup } from "../components/settings/Backup";
import { CarChecks } from "../components/settings/CarChecks";
import { ReadOnly } from "../components/settings/ReadOnly";
import { Shutdown } from "../components/settings/Shutdown";
import { Thresholds } from "../components/Thresholds";
import type { Theme } from "../state/theme";

export function Ajustes({ theme, onTheme }: { theme: Theme; onTheme: (theme: Theme) => void }) {
  return (
    <div className="flex flex-col gap-4">
      <h2 className="text-xl font-bold">Ajustes</h2>
      <fieldset className="card">
        <legend className="label px-1">Aspecto</legend>
        {(
          [
            ["dark", "Oscuro"],
            ["light", "Claro, para usar el portátil al sol"],
          ] as const
        ).map(([value, label]) => (
          <label key={value} className="mr-4 flex items-center gap-2 py-1">
            <input type="radio" name="tema" checked={theme === value} onChange={() => onTheme(value)} />
            {label}
          </label>
        ))}
      </fieldset>
      <Thresholds />
      <CarChecks />
      <ReadOnly />
      <Backup />
      <Shutdown />
    </div>
  );
}
