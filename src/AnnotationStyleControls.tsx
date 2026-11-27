import { useState, type ReactNode } from "react";
import { fontStyles } from "./captureActions";
import type {
  Annotation,
  AnnotationPreferencePatch,
  FontStyle,
} from "./annotation";

const FONTS = [
  "Microsoft YaHei",
  "Arial",
  "SimSun",
  "sans-serif",
  "serif",
  "monospace",
];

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
  fontFamily,
  fontSize,
  fontStyle,
  disabled,
  inlineColor = false,
  onChange,
  children,
}: {
  menu: "shape" | "text" | "step" | "redact";
  color: string;
  lineWidth: number;
  fontFamily: string;
  fontSize: number;
  fontStyle: FontStyle;
  disabled: boolean;
  inlineColor?: boolean;
  onChange: (
    update: Partial<Annotation>,
    preference?: AnnotationPreferencePatch,
  ) => void;
  children?: ReactNode;
}) {
  const step = menu === "step";
  const redact = menu === "redact";
  const [hex, setHex] = useState({ source: color, value: color });
  if (inlineColor && hex.source !== color)
    setHex({ source: color, value: color });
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
  const editHex = (text: string) => {
    const value = `#${text.trim().replace(/^#/, "")}`.toLowerCase();
    const complete = /^#[\da-f]{6}$/.test(value);
    setHex({ source: complete ? value : color, value: text });
    if (complete && value !== color) changeColor(value);
  };
  const normalizeHex = () => setHex({ source: color, value: color });
  return (
    <div className="annotation-settings">
      {inlineColor ? (
        // Native color panels can take focus away from the selection window.
        <label title="颜色（六位十六进制，例如 #286447）">
          <input
            className="annotation-color-hex"
            type="text"
            aria-label={colorLabel}
            style={{ borderLeftColor: color }}
            value={hex.value}
            maxLength={7}
            spellCheck={false}
            disabled={disabled}
            onChange={(event) => editHex(event.target.value)}
            onBlur={normalizeHex}
            onKeyDown={(event) => {
              if (
                event.key === "Enter" &&
                !event.nativeEvent.isComposing &&
                event.nativeEvent.keyCode !== 229
              ) {
                event.preventDefault();
                normalizeHex();
              }
            }}
          />
        </label>
      ) : (
        <label title={redact ? "选区轮廓颜色（仅框选时显示）" : "颜色"}>
          <input
            type="color"
            aria-label={colorLabel}
            value={color}
            disabled={disabled}
            onChange={(event) => changeColor(event.target.value)}
          />
        </label>
      )}
      {(menu === "shape" || redact) && (
        <label title={redact ? "选区轮廓线宽（仅框选时显示）" : "线宽"}>
          <AnnotationNumberInput
            label={redact ? "选区轮廓线宽" : "标注线宽"}
            min={1}
            max={64}
            value={lineWidth}
            disabled={disabled}
            onChange={(value) => {
              onChange(
                { lineWidth: value },
                redact ? undefined : { lineWidth: value },
              );
            }}
          />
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
              {FONTS.map((font) => (
                <option key={font}>{font}</option>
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
