import { useId, useLayoutEffect, useRef, useState } from "react";
import type { DesktopRect } from "./SelectionOverlay";
import {
  selectionInputFromNative,
  selectionInputToNative,
  type SelectionInputContext,
} from "./selectionGeometryInput";
import type { SelectionMeasurementUnit } from "./selectionMeasurement";
import "./selection-geometry.css";

const fields = [
  ["x", "X 坐标"],
  ["y", "Y 坐标"],
  ["width", "宽度"],
  ["height", "高度"],
] as const;
const dimensions = ["width", "height"] as const;
type Dimension = (typeof dimensions)[number];

function formArea(form: HTMLFormElement): DesktopRect {
  const fields = new FormData(form);
  const read = (name: keyof DesktopRect) => {
    const value = fields.get(name);
    return typeof value === "string" && value !== "" ? Number(value) : NaN;
  };
  return {
    x: read("x"),
    y: read("y"),
    width: read("width"),
    height: read("height"),
  };
}

export function SelectionGeometryDialog({
  initial,
  desktop,
  display,
  physicalPixels,
  displays,
  snapshotScales,
  onApply,
  onDismiss,
}: SelectionInputContext & {
  initial: DesktopRect;
  display: DesktopRect;
  onApply: (area: DesktopRect) => boolean;
  onDismiss: () => void;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const xInput = useRef<HTMLInputElement>(null);
  const titleId = useId();
  const descriptionId = useId();
  const [error, setError] = useState("");
  const [unit, setUnit] = useState<SelectionMeasurementUnit>(
    physicalPixels ? "px" : "logical",
  );
  const [unconvertedDimensions, setUnconvertedDimensions] = useState<
    Dimension[]
  >([]);
  const canonicalDraft = useRef<{
    input: DesktopRect;
    area: DesktopRect;
  }>(undefined);
  const context = { desktop, displays, physicalPixels, snapshotScales };
  const sizeLabel = unit === "px" ? "px" : physicalPixels ? "DIP" : "pt";
  const coordinateLabel = physicalPixels ? "px" : "pt";
  const pendingDimensions = unconvertedDimensions
    .map((dimension) => (dimension === "width" ? "宽度" : "高度"))
    .join("和");
  const feedback = pendingDimensions
    ? `请按 ${sizeLabel} 重新输入${pendingDimensions}，或切换宽高单位。`
    : error;

  function nativeDraft(form: HTMLFormElement) {
    const input = formArea(form);
    const cached = canonicalDraft.current;
    if (
      cached &&
      input.x === cached.input.x &&
      input.y === cached.input.y &&
      input.width === cached.input.width &&
      input.height === cached.input.height
    )
      return cached.area;
    return selectionInputToNative(input, unit, context);
  }

  function changeUnit(next: SelectionMeasurementUnit, form: HTMLFormElement) {
    if (next === unit) return;
    setUnit(next);
    setError("");
    if (unconvertedDimensions.length) {
      // Each pending field still uses the other unit. Switching swaps which
      // values already use the selected unit.
      setUnconvertedDimensions(
        dimensions.filter(
          (dimension) => !unconvertedDimensions.includes(dimension),
        ),
      );
      return;
    }
    const area = nativeDraft(form);
    const size =
      typeof area === "string"
        ? area
        : selectionInputFromNative(area, next, context);
    if (typeof area === "string" || typeof size === "string") {
      canonicalDraft.current = undefined;
      setUnconvertedDimensions([...dimensions]);
      return;
    }
    const width = form.elements.namedItem("width") as HTMLInputElement;
    const height = form.elements.namedItem("height") as HTMLInputElement;
    width.valueAsNumber = size.width;
    height.valueAsNumber = size.height;
    canonicalDraft.current = { input: { ...area, ...size }, area };
  }

  useLayoutEffect(() => {
    const dialog = ref.current!;
    dialog.showModal();
    xInput.current?.focus({ preventScroll: true });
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
        桌面坐标使用{physicalPixels ? "物理像素" : "逻辑点"}。宽高可切换单位。
      </p>
      <form
        noValidate
        onInput={(event) => {
          if (!(event.target instanceof HTMLInputElement)) return;
          const field = event.target.name;
          canonicalDraft.current = undefined;
          setError("");
          if (field === "width" || field === "height")
            setUnconvertedDimensions((pending) =>
              pending.includes(field)
                ? pending.filter((dimension) => dimension !== field)
                : pending,
            );
        }}
        onSubmit={(event) => {
          event.preventDefault();
          if (unconvertedDimensions.length) return;
          const area = nativeDraft(event.currentTarget);
          if (typeof area === "string") {
            setError(area);
          } else if (!onApply(area)) {
            setError("选区必须包含至少一块屏幕的像素。");
          }
        }}
      >
        <label className="selection-geometry-size-unit">
          宽高单位
          <select
            name="sizeUnit"
            value={unit}
            onChange={(event) => {
              const { value, form } = event.currentTarget;
              if (form) changeUnit(value === "px" ? "px" : "logical", form);
            }}
          >
            <option value="px">px（像素）</option>
            <option value="logical">
              {physicalPixels ? "DIP（逻辑像素）" : "pt（逻辑点）"}
            </option>
          </select>
        </label>
        <div className="selection-geometry-fields">
          {fields.map(([key, label]) => {
            const coordinate = key === "x" || key === "y";
            return (
              <label key={key}>
                {label}（{coordinate ? coordinateLabel : sizeLabel}）
                <input
                  ref={key === "x" ? xInput : undefined}
                  type="number"
                  step={!coordinate && sizeLabel === "DIP" ? "any" : 1}
                  name={key}
                  defaultValue={initial[key]}
                  required
                />
              </label>
            );
          })}
        </div>
        {feedback && (
          <p role="alert" className="error">
            {feedback}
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
