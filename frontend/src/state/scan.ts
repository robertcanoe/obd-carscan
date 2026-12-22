import { act, request } from "../api/client";
import { update } from "./store";

/** Pide un escaneo, completo o de algunos módulos. */
export async function startScan(modules: string[] | null, stoppedConfirmed = false): Promise<void> {
  update({ askedScan: { modules }, stoppedQuestion: null });
  const sent = await act(() => request("POST", "/api/scans", stoppedConfirmed ? { modules, stoppedConfirmed } : { modules }));
  if (!sent) update({ askedScan: null });
}
