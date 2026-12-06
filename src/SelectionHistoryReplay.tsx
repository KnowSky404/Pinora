import { useEffect, useEffectEvent, useRef } from "react";
import type { DesktopRect } from "./SelectionOverlay";

export function SelectionHistoryReplay({
  desktop,
  display,
  ready,
  locked,
  returning,
  error,
  onReturn,
  onCancel,
}: {
  desktop: DesktopRect;
  display: DesktopRect;
  ready: boolean;
  locked: boolean;
  returning: boolean;
  error: string;
  onReturn: () => void;
  onCancel: () => void;
}) {
  const surface = useRef<HTMLDivElement>(null);
  const onReplayKey = useEffectEvent((event: KeyboardEvent) => {
    if (
      (event.ctrlKey || event.metaKey) &&
      ["a", "c", "p", "s", "t"].includes(event.key.toLowerCase())
    ) {
      event.preventDefault();
      return;
    }
    if (event.defaultPrevented || event.isComposing) return;
    const plain =
      !event.ctrlKey && !event.metaKey && !event.altKey && !event.shiftKey;
    const back =
      plain &&
      (event.key === "." ||
        (event.key === "Enter" &&
          !(event.target instanceof HTMLButtonElement)));
    if (event.key !== "Escape" && !back) return;
    event.preventDefault();
    if (event.repeat || locked) return;
    if (event.key === "Escape") onCancel();
    else if (ready) onReturn();
  });
  useEffect(() => {
    surface.current?.focus();
    const handleKey = (event: KeyboardEvent) => onReplayKey(event);
    window.addEventListener("keydown", handleKey, true);
    return () => window.removeEventListener("keydown", handleKey, true);
  }, []);
  return (
    <div
      className="selection-overlay selection-replay"
      ref={surface}
      role="dialog"
      aria-modal="true"
      aria-label="上次截图回放"
      aria-busy={!ready || locked}
      tabIndex={0}
      onContextMenu={(event) => event.preventDefault()}
      onCopy={(event) => event.preventDefault()}
    >
      <div
        className="selection-help selection-replay-controls"
        style={{
          left: `calc(${((display.x - desktop.x) / desktop.width) * 100}% + 16px)`,
          top: `calc(${((display.y - desktop.y) / desktop.height) * 100}% + 16px)`,
          maxWidth: `calc(${(display.width / desktop.width) * 100}% - 32px)`,
          maxHeight: `calc(${(display.height / desktop.height) * 100}% - 32px)`,
        }}
      >
        <strong>上次截图回放 · 只读</strong>
        <div role="status">
          {returning
            ? "正在返回当前画面…"
            : ready
              ? "Enter 或 . 返回当前画面"
              : "正在载入上次截图…"}
        </div>
        {error && (
          <p className="selection-error" role="alert">
            {error}
          </p>
        )}
        <div className="selection-adjustments">
          <button
            type="button"
            disabled={!ready || locked}
            onClick={onReturn}
            aria-keyshortcuts="Enter ."
          >
            返回当前画面
          </button>
          <button
            type="button"
            disabled={locked}
            onClick={onCancel}
            aria-keyshortcuts="Escape"
          >
            取消截图
          </button>
        </div>
      </div>
    </div>
  );
}
