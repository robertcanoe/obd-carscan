import "@testing-library/jest-dom/vitest";
import { cleanup } from "@testing-library/react";
import { afterEach, vi } from "vitest";
import { clearHistory } from "../state/history";
import { resetStore } from "../state/store";
import { resetSubscription } from "../state/subscription";

afterEach(() => {
  cleanup();
  resetStore();
  clearHistory();
  resetSubscription();
  vi.unstubAllGlobals();
  window.location.hash = "";
  window.sessionStorage.clear();
  window.localStorage.clear();
});
