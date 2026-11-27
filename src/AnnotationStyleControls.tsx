import type { ReactNode } from "react";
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

export function AnnotationStyleControls({
  menu,
  color,
  lineWidth,
  fontFamily,
  fontSize,
  fontStyle,
  disabled,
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
  onChange: (
    update: Partial<Annotation>,
    preference?: AnnotationPreferencePatch,
  ) => void;
  children?: ReactNode;
}) {
  const step = menu === "step";
  const redact = menu === "redact";
  return (
    <div className="annotation-settings">
      <label title={redact ? "选区轮廓颜色（仅框选时显示）" : "颜色"}>
        <input
          type="color"
          aria-label={redact ? "选区轮廓颜色" : "标注颜色"}
          value={color}
          disabled={disabled}
          onChange={(event) => {
            const value = event.target.value;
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
          }}
        />
      </label>
      {(menu === "shape" || redact) && (
        <label title={redact ? "选区轮廓线宽（仅框选时显示）" : "线宽"}>
          <input
            type="number"
            aria-label={redact ? "选区轮廓线宽" : "标注线宽"}
            min={1}
            max={64}
            value={lineWidth}
            disabled={disabled}
            onChange={(event) => {
              const value = Math.max(
                1,
                Math.min(64, Math.round(Number(event.target.value)) || 1),
              );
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
            <input
              type="number"
              aria-label={step ? "步骤标记大小" : "标注字号"}
              min={8}
              max={256}
              value={fontSize}
              disabled={disabled}
              onChange={(event) => {
                const value = Math.max(
                  8,
                  Math.min(256, Math.round(Number(event.target.value)) || 8),
                );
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
