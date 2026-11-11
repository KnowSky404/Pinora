import { useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import type { SelectionBorder } from "./contracts";
import {
  SelectionOverlay,
  type DesktopRect,
  type Point,
} from "./SelectionOverlay";

interface SelectionInfo {
  sessionId: number;
  desktop: DesktopRect;
  displays: (DesktopRect & { pngBase64: string })[];
  initialCursor: Point;
  border: SelectionBorder;
}

let initialInfo: Promise<SelectionInfo> | undefined;

export function SelectionWindow() {
  const [info, setInfo] = useState<SelectionInfo>();
  const [error, setError] = useState("");
  const [submitted, setSubmitted] = useState(false);
  const background = useRef<HTMLDivElement>(null);
  const ready = useRef(false);
  const finished = useRef(false);

  useEffect(() => {
    let active = true;
    initialInfo ??= invoke<SelectionInfo>("selection_init");
    void initialInfo
      .then((value) => {
        if (active) setInfo(value);
      })
      .catch((cause: unknown) => {
        if (active) setError(String(cause));
      });
    return () => {
      active = false;
    };
  }, []);

  function finish(
    selection: { start: Point; end: Point } | null,
    failed = false,
  ) {
    if (!info || finished.current) return;
    finished.current = true;
    setSubmitted(true);
    void invoke("selection_finish", {
      sessionId: info.sessionId,
      selection,
      failed,
    }).catch((cause: unknown) => {
      finished.current = false;
      setSubmitted(false);
      setError(String(cause));
    });
  }

  useEffect(() => {
    if (!info) return;
    let active = true;
    const images = [...(background.current?.querySelectorAll("img") ?? [])];
    void Promise.all(images.map((image) => image.decode()))
      .then(async () => {
        if (active && !ready.current) {
          ready.current = true;
          await invoke("selection_ready", { sessionId: info.sessionId });
        }
      })
      .catch((cause: unknown) => {
        if (active && !finished.current) {
          finished.current = true;
          setError(String(cause));
          void invoke("selection_finish", {
            sessionId: info.sessionId,
            selection: null,
            failed: true,
          }).catch(() => {});
        }
      });
    return () => {
      active = false;
    };
  }, [info]);

  if (!info) return <p role="status">{error || "正在准备截图…"}</p>;
  const desktop = info.desktop;
  return (
    <>
      <div className="selection-background" ref={background} aria-hidden="true">
        {info.displays.map((display, index) => (
          <img
            key={index}
            alt=""
            src={`data:image/png;base64,${display.pngBase64}`}
            style={{
              left: `${((display.x - desktop.x) / desktop.width) * 100}%`,
              top: `${((display.y - desktop.y) / desktop.height) * 100}%`,
              width: `${(display.width / desktop.width) * 100}%`,
              height: `${(display.height / desktop.height) * 100}%`,
            }}
          />
        ))}
      </div>
      <SelectionOverlay
        desktop={desktop}
        displays={info.displays}
        initialCursor={info.initialCursor}
        onCancel={() => finish(null)}
        onConfirm={(start, end) => finish({ start, end })}
        error={error}
        border={info.border}
        locked={submitted}
      />
    </>
  );
}
