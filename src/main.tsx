import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { isTauri } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { ImageWindow } from "./ImageWindow";
import { OcrWindow } from "./OcrWindow";
import { ScrollCaptureWindow } from "./ScrollCaptureWindow";
import { UploadResultWindow } from "./UploadResultWindow";
import { preventZoom } from "./zoom";
import { App } from "./App";
import { SelectionWindow } from "./SelectionWindow";
import "./styles.css";

const platform = navigator.platform;
if (platform.startsWith("Win"))
  document.documentElement.dataset.platform = "windows";
else if (platform.startsWith("Mac"))
  document.documentElement.dataset.platform = "macos";

if (isTauri()) preventZoom();
const label = isTauri() ? getCurrentWindow().label : "main";
if (label === "selection")
  document.documentElement.classList.add("selection-window");
createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {label === "selection" ? (
      <SelectionWindow />
    ) : label === "editor" || label.startsWith("pin-") ? (
      <ImageWindow pinned={label.startsWith("pin-")} />
    ) : label.startsWith("barcode-") ? (
      <OcrWindow barcode />
    ) : label.startsWith("ocr-") ? (
      <OcrWindow translation={label.startsWith("ocr-translation-")} />
    ) : label.startsWith("scroll-capture-") ? (
      <ScrollCaptureWindow />
    ) : label.startsWith("upload-result-") ? (
      <UploadResultWindow />
    ) : (
      <App />
    )}
  </StrictMode>,
);
