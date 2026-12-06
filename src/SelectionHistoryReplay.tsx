import { useEffect, useEffectEvent, useId, useRef } from "react";
import type { DesktopRect } from "./SelectionOverlay";

export type HistoryPosition = { index: number; total: number };
export type ReplayAction = "older" | "newer" | "return";

export function SelectionHistoryReplay({
  desktop,
  display,
  ready,
  locked,
  position,
  pending,
  error,
  onNavigate,
  onCancel,
}: {
  desktop: DesktopRect;
  display: DesktopRect;
  ready: boolean;
  locked: boolean;
  position?: HistoryPosition;
  pending?: ReplayAction;
  error: string;
  onNavigate: (action: ReplayAction) => void;
  onCancel: () => void;
}) {
  const surface = useRef<HTMLDivElement>(null);
  const positionId = useId();
  const canGoOlder =
    position !== undefined && position.index + 1 < position.total;
  const canGoNewer = position !== undefined && position.index > 0;
  const navigate = (action: ReplayAction) => {
    if (!ready || locked) return;
    if (action === "older" && !canGoOlder) return;
    if (action === "newer" && !canGoNewer) return;
    onNavigate(action);
  };
  const onReplayKey = useEffectEvent((event: KeyboardEvent) => {
    if (
      (event.ctrlKey || event.metaKey) &&
      ["a", "c", "p", "s", "t"].includes(event.key.toLowerCase())
    ) {
      event.preventDefault();
      return;
    }
    if (event.defaultPrevented || event.isComposing || event.keyCode === 229)
      return;
    if (
      (event.key === "Enter" || event.key === " ") &&
      event.target instanceof HTMLButtonElement
    ) {
      if (event.repeat || locked) event.preventDefault();
      return;
    }
    const plain =
      !event.ctrlKey && !event.metaKey && !event.altKey && !event.shiftKey;
    const navigationKey = plain && [",", ".", "Enter"].includes(event.key);
    if (event.key !== "Escape" && !navigationKey) return;
    event.preventDefault();
    if (event.repeat || locked) return;
    if (event.key === "Escape") onCancel();
    else if (event.key === ",") navigate("older");
    else navigate(event.key === "." && canGoNewer ? "newer" : "return");
  });
  useEffect(() => {
    surface.current?.focus();
    const handleKey = (event: KeyboardEvent) => onReplayKey(event);
    window.addEventListener("keydown", handleKey, true);
    return () => window.removeEventListener("keydown", handleKey, true);
  }, []);
  const label = position ? "截图回放" : "上次截图回放";
  const status = pending
    ? {
        older: "正在载入较旧的截图…",
        newer: "正在载入较新的截图…",
        return: "正在返回当前画面…",
      }[pending]
    : ready
      ? canGoNewer
        ? "Enter 返回当前画面"
        : "Enter 或 . 返回当前画面"
      : "正在载入截图回放…";
  return (
    <div
      className="selection-overlay selection-replay"
      ref={surface}
      role="dialog"
      aria-modal="true"
      aria-label={label}
      aria-describedby={position ? positionId : undefined}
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
        <strong>{label} · 只读</strong>
        {position && (
          <div id={positionId}>
            第 {position.index + 1} 张，共 {position.total} 张
          </div>
        )}
        <div role="status">{status}</div>
        {error && (
          <p className="selection-error" role="alert">
            {error}
          </p>
        )}
        <div className="selection-adjustments">
          {position && (
            <>
              <button
                type="button"
                disabled={!ready || !canGoOlder}
                aria-disabled={locked || undefined}
                onClick={() => navigate("older")}
                aria-keyshortcuts=","
                title=","
              >
                较旧的截图
              </button>
              <button
                type="button"
                disabled={!ready || !canGoNewer}
                aria-disabled={locked || undefined}
                onClick={() => navigate("newer")}
                aria-keyshortcuts="."
                title="."
              >
                较新的截图
              </button>
            </>
          )}
          <button
            type="button"
            disabled={!ready}
            aria-disabled={locked || undefined}
            onClick={() => navigate("return")}
            aria-keyshortcuts={canGoNewer ? "Enter" : "Enter ."}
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
