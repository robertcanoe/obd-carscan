import { useEffect, useState } from "react";
import { get } from "../api/client";
import { useStore } from "./store";

interface Resource<T> {
  data: T | null;
  error: string | null;
  loading: boolean;
}

/**
 * Pide un recurso y lo vuelve a pedir cuando cambian los datos guardados. Lo que se pidió con un coche no se enseña con otro.
 * @param every Cada cuántos milisegundos se repite, para lo que cambia sin avisar (lo que se enchufa al USB).
 */
export function useResource<T>(path: string | null, every?: number): Resource<T> {
  const version = useStore((s) => s.version);
  const online = useStore((s) => s.online);
  const car = useStore((s) => s.app?.car.id);
  const [turn, setTurn] = useState(0);
  const [result, setResult] = useState<{ path: string | null; car?: string; data: T | null; error: string | null }>({
    path: null,
    data: null,
    error: null,
  });

  useEffect(() => {
    if (!every) return;
    const timer = window.setInterval(() => {
      if (!document.hidden) setTurn((n) => n + 1);
    }, every);
    return () => window.clearInterval(timer);
  }, [every]);

  useEffect(() => {
    if (!path || !online) return;
    let current = true;
    get<T>(path).then(
      (data) => current && setResult({ path, car, data, error: null }),
      (error: Error) => current && setResult({ path, car, data: null, error: error.message }),
    );
    return () => {
      current = false;
    };
  }, [path, car, version, online, turn]);

  // Mientras llega otra ruta, o la misma de otro coche, no se muestran los datos de la anterior.
  const fresh = result.path === path && result.car === car;
  return {
    data: fresh ? result.data : null,
    error: fresh ? result.error : null,
    loading: path !== null && !fresh,
  };
}
