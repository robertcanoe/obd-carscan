import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import App from "./App.tsx";
import { takeKeyFromAddress } from "./api/key";
import { connectLive } from "./api/live";
import "./index.css";

takeKeyFromAddress();
connectLive();

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
