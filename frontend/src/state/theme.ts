import { useEffect, useState } from "react";

export type Theme = "dark" | "light";

const STORAGE = "obdcs.theme";

/** Oscuro por defecto; la elección se recuerda en este navegador. */
export function useTheme(): [Theme, (theme: Theme) => void] {
  const [theme, setTheme] = useState<Theme>(() => (window.localStorage.getItem(STORAGE) === "light" ? "light" : "dark"));
  useEffect(() => {
    document.documentElement.dataset.theme = theme;
    window.localStorage.setItem(STORAGE, theme);
  }, [theme]);
  return [theme, setTheme];
}
