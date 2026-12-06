import { useId, useRef, useState } from "react";
import {
  colorCardHex,
  colorCardReadouts,
  type ColorCardRgb,
} from "./colorCard";

const readoutFormats = ["rgb", "hsv", "hsl", "hsi"] as const;

function normalizeHexColor(text: string) {
  const hex = text.trim().replace(/^#/, "");
  if (!/^(?:[\da-f]{3}|[\da-f]{6})$/i.test(hex)) return;
  const full = hex.length === 3 ? hex.replace(/./g, "$&$&") : hex;
  return `#${full.toUpperCase()}`;
}

type ColorDraft = {
  source: string;
  text: string;
  invalid?: boolean;
};

export function PinColorCardControls({
  rgb,
  disabled,
  onApply,
  error,
}: {
  rgb: ColorCardRgb;
  disabled: boolean;
  onApply: (color: string) => void;
  error?: string;
}) {
  const color = colorCardHex(rgb);
  const [draft, setDraft] = useState<ColorDraft | null>(null);
  if (draft && draft.source !== color) setDraft(null);
  const input = useRef<HTMLInputElement>(null);
  const errorId = useId();
  const text = draft?.text ?? color;
  const next = normalizeHexColor(text);
  const dirty = text !== color;
  const message = draft?.invalid ? "请输入 3 位或 6 位十六进制颜色。" : error;
  const readouts = colorCardReadouts(rgb);
  const reset = () => {
    setDraft(null);
    input.current?.focus({ preventScroll: true });
  };

  return (
    <form
      className="pin-color-card-controls"
      aria-label="编辑色卡颜色"
      noValidate
      onContextMenu={(event) => event.stopPropagation()}
      onSubmit={(event) => {
        event.preventDefault();
        event.stopPropagation();
        if (disabled || !dirty) return;
        input.current?.focus({ preventScroll: true });
        if (!next) {
          setDraft({ source: color, text, invalid: true });
          return;
        }
        if (next !== color) onApply(next);
      }}
      onKeyDown={(event) => {
        if (event.key !== "Enter" && event.key !== "Escape") return;
        event.stopPropagation();
        if (event.nativeEvent.isComposing || event.nativeEvent.keyCode === 229)
          return;
        if (event.key === "Escape") {
          event.preventDefault();
          if (!disabled) reset();
        } else if (event.repeat) event.preventDefault();
      }}
    >
      <label title="输入 3 位或 6 位十六进制颜色">
        <span
          className="pin-color-card-swatch"
          aria-hidden="true"
          style={{ backgroundColor: next ?? color }}
        />
        <input
          ref={input}
          type="text"
          aria-label="色卡颜色值"
          aria-invalid={draft?.invalid || undefined}
          aria-disabled={disabled || undefined}
          aria-describedby={message ? errorId : undefined}
          autoComplete="off"
          spellCheck={false}
          placeholder="#RRGGBB"
          readOnly={disabled}
          value={text}
          onChange={(event) =>
            setDraft({ source: color, text: event.currentTarget.value })
          }
        />
      </label>
      <button
        type="submit"
        className="primary"
        aria-label="应用色卡颜色"
        disabled={disabled || !dirty || next === color}
      >
        应用
      </button>
      {dirty && (
        <button
          type="button"
          aria-label="重置色卡颜色输入"
          disabled={disabled}
          onClick={reset}
        >
          重置
        </button>
      )}
      {message && (
        <span className="pin-color-card-error" id={errorId} role="alert">
          {message}
        </span>
      )}
      <div
        className="pin-color-card-readouts"
        role="group"
        aria-label="色卡颜色读数"
        onKeyDown={(event) => {
          if (event.key === "Enter") event.preventDefault();
        }}
      >
        {readoutFormats.map((format) => {
          const caption = format.toUpperCase();
          const value = readouts[format];
          return (
            <label key={format}>
              <span aria-hidden="true">{caption}</span>
              <input
                type="text"
                readOnly
                aria-label={`色卡 ${caption}`}
                title={value}
                size={value.length + 1}
                value={value}
              />
            </label>
          );
        })}
      </div>
    </form>
  );
}
