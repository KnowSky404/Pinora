import { useState } from "react";
import { ServiceDialog } from "./ServiceDialog";
import type { DesktopRect } from "./SelectionOverlay";
import "./selection-geometry.css";

const maximumDimension = 0xffff_ffff;
const maximumDelay = 60;
const coordinates = [
  ["x", "X 坐标", 0],
  ["y", "Y 坐标", 0],
  ["width", "宽度", 800],
  ["height", "高度", 600],
] as const;

export function CustomCaptureDialog({
  locked,
  onStart,
  onDismiss,
}: {
  locked: boolean;
  onStart: (region: DesktopRect, delay: number) => void;
  onDismiss: () => void;
}) {
  const [error, setError] = useState("");
  const unit =
    document.documentElement.dataset.platform === "macos" ? "pt" : "px";

  return (
    <ServiceDialog title="自定义截图" locked={locked} onDismiss={onDismiss}>
      <form
        noValidate
        onInput={() => setError("")}
        onSubmit={(event) => {
          event.preventDefault();
          if (locked) return;
          const data = new FormData(event.currentTarget);
          const read = (key: string) => {
            const value = data.get(key);
            return typeof value === "string" && value !== ""
              ? Number(value)
              : NaN;
          };
          const x = read("x");
          const y = read("y");
          const width = read("width");
          const height = read("height");
          const delay = read("delay");
          if (!Number.isSafeInteger(x) || !Number.isSafeInteger(y)) {
            setError("请输入整数桌面坐标。");
          } else if (
            ![width, height].every(
              (size) =>
                Number.isSafeInteger(size) &&
                size > 0 &&
                size <= maximumDimension,
            )
          ) {
            setError("请输入有效的正整数宽高。");
          } else if (
            !Number.isFinite(delay) ||
            delay < 0 ||
            delay > maximumDelay
          ) {
            setError(`请输入 0 到 ${maximumDelay} 秒的延时。`);
          } else {
            onStart({ x, y, width, height }, delay);
          }
        }}
      >
        <p className="hint">
          坐标和宽高使用{unit === "pt" ? "逻辑点" : "物理像素"}
          。冻结画面后可调整选区。
        </p>
        <div className="selection-geometry-fields">
          {coordinates.map(([key, label, defaultValue]) => {
            const dimension = key === "width" || key === "height";
            return (
              <label key={key}>
                {label}（{unit}）
                <input
                  name={key}
                  type="number"
                  step={1}
                  defaultValue={defaultValue}
                  min={dimension ? 1 : undefined}
                  max={dimension ? maximumDimension : undefined}
                  required
                />
              </label>
            );
          })}
          <label>
            延时（秒，0 为立即）
            <input
              name="delay"
              type="number"
              min={0}
              max={maximumDelay}
              step="any"
              defaultValue={0}
              required
            />
          </label>
        </div>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <div className="dialog-actions">
          <button type="button" onClick={onDismiss} disabled={locked}>
            取消
          </button>
          <button type="submit" className="primary" disabled={locked}>
            开始自定义截图
          </button>
        </div>
      </form>
    </ServiceDialog>
  );
}
