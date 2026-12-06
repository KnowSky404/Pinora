import { useId, useLayoutEffect, useRef, useState } from "react";
import type { DesktopRect } from "./SelectionOverlay";
import {
  selectionInputFromNative,
  selectionInputToNative,
  type SelectionInputContext,
} from "./selectionGeometryInput";
import {
  geometryPresetLimit,
  geometryPresetNameLimit,
  type GeometryPresetControls,
} from "./selectionGeometryPresets";
import {
  selectionOverlaps,
  type SelectionMeasurementUnit,
} from "./selectionMeasurement";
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

function setNumber(
  form: HTMLFormElement,
  field: keyof DesktopRect,
  value: number,
) {
  const input = form.elements.namedItem(field) as HTMLInputElement;
  input.valueAsNumber = value;
}

export function SelectionGeometryDialog({
  initial,
  desktop,
  display,
  physicalPixels,
  displays,
  snapshotScales,
  presets,
  onApply,
  onDismiss,
}: SelectionInputContext & {
  initial: DesktopRect;
  display: DesktopRect;
  presets?: GeometryPresetControls;
  onApply: (area: DesktopRect) => boolean;
  onDismiss: () => void;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const xInput = useRef<HTMLInputElement>(null);
  const presetNameInput = useRef<HTMLInputElement>(null);
  const geometryForm = useRef<HTMLFormElement>(null);
  const titleId = useId();
  const descriptionId = useId();
  const geometryFormId = useId();
  const [error, setError] = useState("");
  const [presetName, setPresetName] = useState("");
  const [selectedPreset, setSelectedPreset] = useState("");
  const [presetStatus, setPresetStatus] = useState("");
  const nativeUnit = physicalPixels ? "px" : "logical";
  const [unit, setUnit] = useState<SelectionMeasurementUnit>(nativeUnit);
  const [unconvertedDimensions, setUnconvertedDimensions] = useState<
    Dimension[]
  >([]);
  const canonicalDraft = useRef<{
    input: DesktopRect;
    area: DesktopRect;
  }>(undefined);
  const context = { desktop, displays, physicalPixels, snapshotScales };
  const preset = presets?.entries.find(
    (entry) => entry.name === selectedPreset,
  );
  const hasPresetName = presets?.entries.some(
    (entry) => entry.name === presetName.trim(),
  );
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

  function savePreset(form: HTMLFormElement) {
    if (!presets || unconvertedDimensions.length) return;
    const name = presetName.trim();
    setPresetStatus("");
    if (!name || name.length > geometryPresetNameLimit) {
      setError(`请输入 1 到 ${geometryPresetNameLimit} 个字符的预设名称。`);
      return;
    }
    if (!hasPresetName && presets.entries.length >= geometryPresetLimit) {
      setError(`最多保存 ${geometryPresetLimit} 个预设，请先删除一个。`);
      return;
    }
    const area = nativeDraft(form);
    if (typeof area === "string") {
      setError(area);
      return;
    }
    if (!displays.some((screen) => selectionOverlaps(area, screen))) {
      setError("选区必须包含至少一块屏幕的像素。");
      return;
    }
    presets.onSave(name, area);
    setSelectedPreset(name);
    setPresetName(name);
    setError("");
    setPresetStatus(hasPresetName ? "已更新预设。" : "已保存预设。");
  }

  function loadPreset(form: HTMLFormElement) {
    if (!preset || preset.layout !== presets?.layout) return;
    const area = selectionInputToNative(preset.area, nativeUnit, context);
    if (
      typeof area === "string" ||
      !displays.some((screen) => selectionOverlaps(area, screen))
    ) {
      setError("预设已超出可选的屏幕区域。");
      return;
    }
    const size = selectionInputFromNative(area, unit, context);
    const input = typeof size === "string" ? area : { ...area, ...size };
    for (const [field] of fields) setNumber(form, field, input[field]);
    canonicalDraft.current = { input, area };
    setUnconvertedDimensions([]);
    setPresetName(preset.name);
    setError("");
    if (typeof size === "string") {
      setUnit(nativeUnit);
      setPresetStatus(`已载入预设，宽高使用原生单位 ${coordinateLabel}。`);
    } else {
      setPresetStatus("已载入预设。");
    }
  }

  function changeUnit(next: SelectionMeasurementUnit, form: HTMLFormElement) {
    if (next === unit) return;
    setUnit(next);
    setError("");
    setPresetStatus("");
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
    setNumber(form, "width", size.width);
    setNumber(form, "height", size.height);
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
        ref={geometryForm}
        id={geometryFormId}
        noValidate
        onInput={(event) => {
          if (!(event.target instanceof HTMLInputElement)) return;
          const field = event.target.name;
          setError("");
          setPresetStatus("");
          canonicalDraft.current = undefined;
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
      </form>
      {presets && (
        <fieldset className="selection-geometry-presets">
          <legend>选区预设</legend>
          {presets.entries.length > 0 && (
            <div>
              <label>
                已保存预设
                <select
                  value={selectedPreset}
                  onChange={(event) => {
                    setSelectedPreset(event.target.value);
                    setError("");
                    setPresetStatus("");
                  }}
                >
                  <option value="">请选择</option>
                  {presets.entries.map((entry) => (
                    <option key={entry.name} value={entry.name}>
                      {entry.name}
                      {entry.layout !== presets.layout && "（屏幕布局不同）"}
                    </option>
                  ))}
                </select>
              </label>
              <button
                type="button"
                disabled={!preset || preset.layout !== presets.layout}
                onClick={() => {
                  if (geometryForm.current) loadPreset(geometryForm.current);
                }}
              >
                载入
              </button>
              <button
                type="button"
                disabled={!preset}
                onClick={() => {
                  if (!preset) return;
                  presets.onRemove(preset.name);
                  setSelectedPreset("");
                  if (presetName.trim() === preset.name) setPresetName("");
                  setError("");
                  setPresetStatus("已删除预设。");
                  presetNameInput.current?.focus({ preventScroll: true });
                }}
              >
                删除
              </button>
            </div>
          )}
          <div>
            <label>
              预设名称
              <input
                ref={presetNameInput}
                name="presetName"
                value={presetName}
                onChange={(event) => {
                  setPresetName(event.target.value);
                  setError("");
                  setPresetStatus("");
                }}
                maxLength={geometryPresetNameLimit}
              />
            </label>
            <button
              type="button"
              onClick={() => {
                if (geometryForm.current) savePreset(geometryForm.current);
              }}
            >
              {hasPresetName ? "更新预设" : "保存预设"}
            </button>
          </div>
          {presetStatus && (
            <p className="hint" role="status">
              {presetStatus}
            </p>
          )}
        </fieldset>
      )}
      {feedback && (
        <p role="alert" className="error">
          {feedback}
        </p>
      )}
      <div className="dialog-actions">
        <button type="button" onClick={onDismiss}>
          取消
        </button>
        <button type="submit" form={geometryFormId} className="primary">
          应用选区
        </button>
      </div>
    </dialog>
  );
}
