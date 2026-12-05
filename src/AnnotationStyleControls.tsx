import { useState, type ReactNode } from "react";
import { fontStyles } from "./captureActions";
import {
  AnnotationColorPicker,
  type ColorPickerBounds,
} from "./AnnotationColorPicker";
import type {
  Annotation,
  AnnotationPreferencePatch,
  FontStyle,
  LineStyle,
} from "./annotation";

const FONTS = [
  ["Microsoft YaHei", "微软雅黑"],
  ["Arial", "Arial"],
  ["SimSun", "宋体"],
  ["sans-serif", "无衬线"],
  ["serif", "衬线"],
  ["monospace", "等宽"],
] as const;

function AnnotationNumberInput({
  label,
  value,
  min,
  max,
  disabled,
  onChange,
}: {
  label: string;
  value: number;
  min: number;
  max: number;
  disabled: boolean;
  onChange: (value: number) => void;
}) {
  const [draft, setDraft] = useState<{ source: number; text: string } | null>(
    null,
  );
  const commit = (number: number) => {
    setDraft(null);
    if (!Number.isFinite(number)) return;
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
        if (
          Number.isInteger(valueAsNumber) &&
          valueAsNumber >= min &&
          valueAsNumber <= max
        ) {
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
  lineWidth,
  lineStyle = "solid",
  fontFamily,
  fontSize,
  fontStyle,
  disabled,
  nativeColorPicker = false,
  colorPickerBounds,
  eraser = false,
  showLineStyle = menu === "shape",
  widthPreference = true,
  onChange,
  children,
}: {
  menu: "shape" | "text" | "step" | "redact";
  color: string;
  lineWidth: number;
  lineStyle?: LineStyle;
  fontFamily: string;
  fontSize: number;
  fontStyle: FontStyle;
  disabled: boolean;
  nativeColorPicker?: boolean;
  colorPickerBounds?: ColorPickerBounds;
  eraser?: boolean;
  showLineStyle?: boolean;
  widthPreference?: boolean;
  onChange: (
    update: Partial<Annotation>,
    preference?: AnnotationPreferencePatch,
  ) => void;
  children?: ReactNode;
}) {
  const step = menu === "step";
  const redact = menu === "redact";
  const colorLabel = redact ? "选区轮廓颜色" : "标注颜色";
  const changeColor = (value: string) => {
    onChange(
      { color: value },
      redact
        ? undefined
        : menu === "text"
          ? { textColor: value }
          : step
            ? { stepColor: value }
            : { shapeColor: value },
    );
  };
  return (
    <div className="annotation-settings">
      {!eraser && (
        <AnnotationColorPicker
          label={colorLabel}
          color={color}
          disabled={disabled}
          nativeColorPicker={nativeColorPicker}
          bounds={colorPickerBounds}
          onChange={changeColor}
        />
      )}
      {(menu === "shape" || redact) && (
        <label title={redact ? "选区轮廓线宽（仅框选时显示）" : "线宽"}>
          <AnnotationNumberInput
            label={eraser ? "橡皮擦宽度" : redact ? "选区轮廓线宽" : "标注线宽"}
            min={1}
            max={64}
            value={lineWidth}
            disabled={disabled}
            onChange={(value) => {
              onChange(
                { lineWidth: value },
                redact || !widthPreference ? undefined : { lineWidth: value },
              );
            }}
          />
        </label>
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
          </select>
        </label>
      )}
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
      {children}
    </div>
  );
}
