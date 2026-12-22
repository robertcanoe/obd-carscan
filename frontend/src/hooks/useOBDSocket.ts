import { useEffect, useRef, useState } from "react";
import type { OBDData } from "../types";

export function useOBDSocket() {
  const [data, setData] = useState<OBDData | null>(null);
  const [connected, setConnected] = useState(false);
  const wsRef = useRef<WebSocket | null>(null);

  useEffect(() => {
    let cancelled = false;

    // Initiate OBD connection on backend once before opening socket
    fetch("/api/connect", { method: "POST" }).finally(() => {
      if (!cancelled) connect();
    });

    function connect() {
      const ws = new WebSocket(`ws://${location.host}/ws/live`);
      wsRef.current = ws;

      ws.onopen = () => setConnected(true);
      ws.onmessage = (event) => {
        const parsed: OBDData = JSON.parse(event.data);
        setData(parsed);
      };
      ws.onclose = () => {
        setConnected(false);
        if (!cancelled) setTimeout(connect, 2000);
      };
      ws.onerror = () => ws.close();
    }

    return () => {
      cancelled = true;
      wsRef.current?.close();
    };
  }, []);

  return { data, connected };
}