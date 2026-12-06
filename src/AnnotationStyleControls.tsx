import { useState, type ReactNode } from "react";
import { fontStyles } from "./captureActions";
import { IconButton } from "./IconButton";
import { PenWidthPresets } from "./PenWidthPresets";
import {
  AnnotationColorPicker,
  type ColorPickerBounds,
} from "./AnnotationColorPicker";
import { MAX_PEN_WIDTH, MIN_PEN_WIDTH } from "./annotation";
import type {
  Annotation,
  AnnotationPreferencePatch,
  FontStyle,
  LineStyle,
  ShapeColorTool,
  TextAppearance,
} from "./annotation";

const FONTS = [
  ["Microsoft YaHei", "微软雅黑"],
  ["Arial", "Arial"],
  ["SimSun", "宋体"],
  ["sans-serif", "无衬线"],
  ["serif", "衬线"],
  ["monospace", "等宽"],
] as const;

export function AnnotationNumberInput({
  label,
  value,
  min,
  max,
  disabled,
  commitOnChange = true,
  onChange,
}: {
  label: string;
  value: number;
  min: number;
  max: number;
  disabled: boolean;
  commitOnChange?: boolean;
  onChange: (value: number) => void;
}) {
  const [draft, setDraft] = useState<{ source: number; text: string } | null>(
    null,
  );
  const validInteger = (number: number) =>
    Number.isInteger(number) && number >= min && number <= max;
  const commit = (number: number) => {
    setDraft(null);
    if (!Number.isFinite(number) || (!commitOnChange && !validInteger(number)))
      return;
    const next = Math.max(min, Math.min(max, Math.round(number)));
    if (next !== value) onChange(next);
  };
  return (
    <input
      type="number"
      aria-label={label}
      min={min}
      max={max}
      value={draft?.source === value ? draft.text : value}
      disabled={disabled}
      onChange={(event) => {
        const { value: text, valueAsNumber } = event.currentTarget;
        if (commitOnChange && validInteger(valueAsNumber)) {
          setDraft(null);
          if (valueAsNumber !== value) onChange(valueAsNumber);
        } else setDraft({ source: value, text });
      }}
      onBlur={(event) => commit(event.currentTarget.valueAsNumber)}
      onKeyDown={(event) => {
        if (
          event.key === "Enter" &&
          !event.nativeEvent.isComposing &&
          event.nativeEvent.keyCode !== 229
        ) {
          event.preventDefault();
          commit(event.currentTarget.valueAsNumber);
        }
      }}
    />
  );
}

export function AnnotationStyleControls({
  menu,
  color,
  shapeColorTool,
  lineWidth,
  lineStyle = "solid",
  fontFamily,
  fontSize,
  fontStyle,
  textAppearance = {},
  rotation,
  disabled,
  nativeColorPicker = false,
  colorPickerBounds,
  paletteOrder,
  onPaletteOrderChange,
  penWidths,
  onPenWidthsChange,
  eraser = false,
  showLineStyle = menu === "shape",
  showLineWidth = true,
  widthPreference = true,
  onChange,
  children,
}: {
  menu: "shape" | "text" | "step" | "redact";
  color: string;
  shapeColorTool?: ShapeColorTool;
  lineWidth: number;
  lineStyle?: LineStyle;
  fontFamily: string;
  fontSize: number;
  fontStyle: FontStyle;
  textAppearance?: TextAppearance;
  rotation?: number;
  disabled: boolean;
  nativeColorPicker?: boolean;
  colorPickerBounds?: ColorPickerBounds;
  paletteOrder?: number[];
  onPaletteOrderChange?: (order: number[]) => void;
  penWidths?: number[];
  onPenWidthsChange?: (widths: number[]) => void;
  eraser?: boolean;
  showLineStyle?: boolean;
  showLineWidth?: boolean;
  widthPreference?: boolean;
  onChange: (
    update: Partial<Annotation>,
    preference?: AnnotationPreferencePatch,
  ) => void;
  children?: ReactNode;
}) {
  const step = menu === "step";
  const redact = menu === "redact";
  const { background, outline } = textAppearance;
  const palette = { paletteOrder, onPaletteOrderChange };
  const changeTextAppearance = (value: TextAppearance) =>
    onChange({ textAppearance: value }, { textAppearance: value });
  const colorLabel = redact ? "选区轮廓颜色" : "标注颜色";
  const changeColor = (value: string) => {
    onChange(
      { color: value },
      menu === "text"
        ? { textColor: value }
        : step
          ? { stepColor: value }
          : menu === "shape" && shapeColorTool
            ? { shapeColors: { [shapeColorTool]: value } }
            : undefined,
    );
  };
  const changeLineWidth = (lineWidth: number) =>
    onChange(
      { lineWidth },
      redact || !widthPreference ? undefined : { lineWidth },
    );
  const rotationInput = rotation !== undefined && (
    <label
      className="annotation-rotation"
      title="旋转角度（度）。输入 0 恢复原方向"
    >
      <AnnotationNumberInput
        label="旋转角度"
        value={rotation}
        min={-180}
        max={180}
        disabled={disabled}
        onChange={(value) => onChange({ rotation: value })}
      />
      <span aria-hidden="true">°</span>
    </label>
  );
  return (
    <div className="annotation-settings">
      {!eraser && (
        <AnnotationColorPicker
          label={colorLabel}
          color={color}
          disabled={disabled}
          nativeColorPicker={nativeColorPicker}
          bounds={colorPickerBounds}
          {...palette}
          onChange={changeColor}
        />
      )}
      {((menu === "shape" && showLineWidth) || redact) && (
        <label title={redact ? "选区轮廓线宽（仅框选时显示）" : "线宽"}>
          <AnnotationNumberInput
            label={eraser ? "橡皮擦宽度" : redact ? "选区轮廓线宽" : "标注线宽"}
            min={MIN_PEN_WIDTH}
            max={MAX_PEN_WIDTH}
            value={lineWidth}
            disabled={disabled}
            onChange={changeLineWidth}
          />
        </label>
      )}
      {menu === "shape" &&
        shapeColorTool &&
        showLineWidth &&
        onPenWidthsChange && (
          <PenWidthPresets
            widths={penWidths}
            lineWidth={lineWidth}
            disabled={disabled}
            onApply={changeLineWidth}
            onChange={onPenWidthsChange}
          />
        )}
      {showLineStyle && (
        <label title="线型">
          <select
            aria-label="标注线型"
            value={lineStyle}
            disabled={disabled}
            onChange={(event) => {
              const value = event.target.value as LineStyle;
              onChange({ lineStyle: value }, { lineStyle: value });
            }}
          >
            <option value="solid">实线</option>
            <option value="dashed">虚线</option>
            <option value="dotted">点线</option>
          </select>
        </label>
      )}
      {menu === "shape" && rotationInput}
      {(menu === "text" || step) && (
        <>
          <label title="字体">
            <select
              aria-label={step ? "步骤标记字体" : "标注字体"}
              value={fontFamily}
              disabled={disabled}
              onChange={(event) => {
                const value = event.target.value;
                onChange(
                  { fontFamily: value },
                  step ? { stepFontFamily: value } : { fontFamily: value },
                );
              }}
            >
              {FONTS.map(([font, label]) => (
                <option key={font} value={font}>
                  {label}
                </option>
              ))}
            </select>
          </label>
          <label title="字号">
            <AnnotationNumberInput
              label={step ? "步骤标记大小" : "标注字号"}
              min={8}
              max={256}
              value={fontSize}
              disabled={disabled}
              onChange={(value) => {
                onChange(
                  { fontSize: value },
                  step ? { stepFontSize: value } : { fontSize: value },
                );
              }}
            />
          </label>
          {step && (
            <label title="字形">
              <select
                className="annotation-font-style"
                aria-label="步骤标记字形"
                value={fontStyle}
                disabled={disabled}
                onChange={(event) => {
                  const value = event.target.value as FontStyle;
                  onChange({ fontStyle: value }, { stepFontStyle: value });
                }}
              >
                {fontStyles.map(([value, label]) => (
                  <option key={value} value={value}>
                    {label}
                  </option>
                ))}
              </select>
            </label>
          )}
        </>
      )}
      {menu === "text" && (
        <div
          className="annotation-tools annotation-text-appearance"
          data-annotation-text-appearance
          role="group"
          aria-label="文字外观"
        >
          <IconButton
            label="文字底色"
            glyph="底"
            aria-pressed={Boolean(background)}
            disabled={disabled}
            onClick={() =>
              changeTextAppearance({
                ...textAppearance,
                background: background ? undefined : "#ffffff",
              })
            }
          />
          {background && (
            <AnnotationColorPicker
              label="文字背景颜色"
              color={background}
              disabled={disabled}
              nativeColorPicker={nativeColorPicker}
              withinTextAppearance
              bounds={colorPickerBounds}
              {...palette}
              onChange={(value) =>
                changeTextAppearance({ ...textAppearance, background: value })
              }
            />
          )}
          <IconButton
            label="文字描边"
            glyph="描"
            aria-pressed={Boolean(outline)}
            disabled={disabled}
            onClick={() =>
              changeTextAppearance({
                ...textAppearance,
                outline: outline ? undefined : { color: "#000000", width: 2 },
              })
            }
          />
          {outline && (
            <>
              <AnnotationColorPicker
                label="文字描边颜色"
                color={outline.color}
                disabled={disabled}
                nativeColorPicker={nativeColorPicker}
                withinTextAppearance
                bounds={colorPickerBounds}
                {...palette}
                onChange={(value) =>
                  changeTextAppearance({
                    ...textAppearance,
                    outline: { ...outline, color: value },
                  })
                }
              />
              <label title="文字描边宽度（像素）">
                <AnnotationNumberInput
                  label="文字描边宽度"
                  value={outline.width}
                  min={1}
                  max={12}
                  disabled={disabled}
                  onChange={(value) =>
                    changeTextAppearance({
                      ...textAppearance,
                      outline: { ...outline, width: value },
                    })
                  }
                />
              </label>
            </>
          )}
          {rotationInput}
        </div>
      )}
      {children}
    </div>
  );
}
