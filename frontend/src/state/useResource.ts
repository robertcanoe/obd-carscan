import { useEffect, useState } from "react";
import { get } from "../api/client";
import { useStore } from "./store";

interface Resource<T> {
  data: T | null;
  error: string | null;
  loading: boolean;
}

/** Pide un recurso y lo vuelve a pedir cuando cambian los datos guardados. */
export function useResource<T>(path: string | null): Resource<T> {
  const version = useStore((s) => s.version);
  const online = useStore((s) => s.online);
  const [result, setResult] = useState<{ path: string | null; data: T | null; error: string | null }>({
    path: null,
    data: null,
    error: null,
  });

  useEffect(() => {
    if (!path || !online) return;
    let current = true;
    get<T>(path).then(
      (data) => current && setResult({ path, data, error: null }),
      (error: Error) => current && setResult({ path, data: null, error: error.message }),
    );
    return () => {
      current = false;
    };
  }, [path, version, online]);

  // Mientras llega otra ruta no se muestran los datos de la anterior.
  const fresh = result.path === path;
  return {
    data: fresh ? result.data : null,
    error: fresh ? result.error : null,
    loading: path !== null && !fresh,
  };
}
