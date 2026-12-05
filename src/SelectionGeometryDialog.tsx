import { useId, useLayoutEffect, useRef, useState } from "react";
import type { DesktopRect } from "./SelectionOverlay";
import "./selection-geometry.css";

const fields = [
  ["x", "X 坐标"],
  ["y", "Y 坐标"],
  ["width", "宽度"],
  ["height", "高度"],
] as const;

export function SelectionGeometryDialog({
  initial,
  desktop,
  display,
  physicalPixels,
  onApply,
  onDismiss,
}: {
  initial: DesktopRect;
  desktop: DesktopRect;
  display: DesktopRect;
  physicalPixels: boolean;
  onApply: (area: DesktopRect) => boolean;
  onDismiss: () => void;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const descriptionId = useId();
  const [error, setError] = useState("");

  useLayoutEffect(() => {
    const dialog = ref.current!;
    dialog.showModal();
    return () => dialog.close();
  }, []);

  return (
    <dialog
      ref={ref}
      className="selection-geometry-dialog"
      aria-labelledby={titleId}
      aria-describedby={descriptionId}
      style={{
        left: `${((display.x + display.width / 2 - desktop.x) / desktop.width) * 100}%`,
        top: `${((display.y + display.height / 2 - desktop.y) / desktop.height) * 100}%`,
        maxWidth: `calc(${(display.width / desktop.width) * 100}% - 16px)`,
        maxHeight: `calc(${(display.height / desktop.height) * 100}% - 16px)`,
      }}
      onCancel={(event) => {
        event.preventDefault();
        onDismiss();
      }}
    >
      <h2 id={titleId}>精确选区</h2>
      <p id={descriptionId} className="hint">
        使用{physicalPixels ? "物理像素" : "逻辑点"}输入桌面坐标和选区大小。
      </p>
      <form
        noValidate
        onChange={() => setError("")}
        onSubmit={(event) => {
          event.preventDefault();
          const form = new FormData(event.currentTarget);
          const [x, y, width, height] = fields.map(([key]) => {
            const value = form.get(key);
            return typeof value === "string" && value !== ""
              ? Number(value)
              : NaN;
          });
          if (
            ![x, y, width, height].every(Number.isSafeInteger) ||
            width <= 0 ||
            height <= 0
          ) {
            setError("请输入整数坐标和大于零的宽高。");
          } else if (
            x < desktop.x ||
            y < desktop.y ||
            x + width > desktop.x + desktop.width ||
            y + height > desktop.y + desktop.height
          ) {
            setError("选区必须完全位于桌面边界内。");
          } else if (!onApply({ x, y, width, height })) {
            setError("选区必须包含至少一块屏幕的像素。");
          }
        }}
      >
        <div className="selection-geometry-fields">
          {fields.map(([key, label]) => (
            <label key={key}>
              {label}
              <input
                type="number"
                step={1}
                name={key}
                defaultValue={initial[key]}
                required
              />
            </label>
          ))}
        </div>
        {error && (
          <p role="alert" className="error">
            {error}
          </p>
        )}
        <div className="dialog-actions">
          <button type="button" onClick={onDismiss}>
            取消
          </button>
          <button type="submit" className="primary">
            应用选区
          </button>
        </div>
      </form>
    </dialog>
  );
}
