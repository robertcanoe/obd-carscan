import { useEffect, useState } from "react";

/** La hora actual, renovada cada <c>period</c> milisegundos: para mostrar la antigüedad de un dato. */
export function useNow(period = 1000): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), period);
    return () => window.clearInterval(timer);
  }, [period]);
  return now;
}
