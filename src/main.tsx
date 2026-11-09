import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { isTauri } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { App } from "./App";
import { SelectionWindow } from "./SelectionWindow";
import "./styles.css";

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {isTauri() && getCurrentWindow().label === "selection" ? (
      <SelectionWindow />
    ) : (
      <App />
    )}
  </StrictMode>,
);
