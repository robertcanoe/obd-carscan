import "@testing-library/jest-dom/vitest";
import { cleanup } from "@testing-library/react";
import { afterEach, vi } from "vitest";
import { resetStore } from "../state/store";

afterEach(() => {
  cleanup();
  resetStore();
  vi.unstubAllGlobals();
  window.location.hash = "";
  window.sessionStorage.clear();
  window.localStorage.clear();
});
