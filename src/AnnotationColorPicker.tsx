import {
  useEffect,
  useId,
  useLayoutEffect,
  useRef,
  useState,
  type KeyboardEvent,
} from "react";
import { createPortal } from "react-dom";

const colors = [
  ["红色", "#ed3434"],
  ["橙色", "#ff9500"],
  ["黄色", "#ffcc00"],
  ["绿色", "#286447"],
  ["蓝色", "#007aff"],
  ["紫色", "#af52de"],
  ["白色", "#ffffff"],
  ["黑色", "#000000"],
] as const;

export type ColorPickerBounds = {
  left: number;
  top: number;
  width: number;
  height: number;
};

export function AnnotationColorPicker({
  label,
  color,
  disabled,
  nativeColorPicker,
  bounds,
  withinTextAppearance = false,
  onChange,
}: {
  label: string;
  color: string;
  disabled: boolean;
  nativeColorPicker: boolean;
  bounds?: ColorPickerBounds;
  withinTextAppearance?: boolean;
  onChange: (color: string) => void;
}) {
  const [portalHost, setPortalHost] = useState<Element | null>(null);
  const open = portalHost !== null;
  const [draft, setDraft] = useState({ source: color, text: color });
  if (disabled && open) setPortalHost(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const popup = useRef<HTMLDivElement>(null);
  const id = useId();
  const normalizedColor = color.toLowerCase();
  const selectedColor = colors.find(([, value]) => value === normalizedColor);
  const {
    left: boundLeft,
    top: boundTop,
    width: boundWidth,
    height: boundHeight,
  } = bounds ?? {};
  const close = () => {
    setPortalHost(null);
    trigger.current?.focus({ preventScroll: true });
  };

  const dismissOnEscape = (event: KeyboardEvent) => {
    if (
      open &&
      event.key === "Escape" &&
      !event.nativeEvent.isComposing &&
      event.nativeEvent.keyCode !== 229
    ) {
      event.preventDefault();
      event.stopPropagation();
      close();
    }
  };
  useLayoutEffect(() => {
    const element = popup.current;
    const button = trigger.current;
    if (!open || !element || !button) return;

    const position = () => {
      const margin = 6;
      const left = Math.max(0, boundLeft ?? 0);
      const top = Math.max(0, boundTop ?? 0);
      const right = Math.min(
        window.innerWidth,
        (boundLeft ?? 0) + (boundWidth ?? window.innerWidth),
      );
      const bottom = Math.min(
        window.innerHeight,
        (boundTop ?? 0) + (boundHeight ?? window.innerHeight),
      );
      element.style.maxWidth = `${Math.max(0, right - left - margin * 2)}px`;
      element.style.maxHeight = `${Math.max(0, bottom - top - margin * 2)}px`;
      const anchor = button.getBoundingClientRect();
      const { width, height } = element.getBoundingClientRect();
      const below = anchor.bottom + margin;
      const above = anchor.top - margin - height;
      const fitsBelow = below + height <= bottom - margin;
      const horizontal = Math.max(
        left + margin,
        Math.min(anchor.left, right - width - margin),
      );
      const vertical = Math.max(
        top + margin,
        Math.min(fitsBelow ? below : above, bottom - height - margin),
      );
      element.style.left = `${horizontal}px`;
      element.style.top = `${vertical}px`;
    };

    const repositionOnAnchorScroll = (event: Event) => {
      if (event.target instanceof Node && event.target.contains(button))
        position();
    };
    position();
    window.addEventListener("resize", position);
    document.addEventListener("scroll", repositionOnAnchorScroll, true);
    return () => {
      window.removeEventListener("resize", position);
      document.removeEventListener("scroll", repositionOnAnchorScroll, true);
    };
  }, [open, boundLeft, boundTop, boundWidth, boundHeight]);

  useLayoutEffect(() => {
    if (!open) return;
    const first = popup.current?.querySelector<HTMLButtonElement>("button");
    const selected = popup.current?.querySelector<HTMLButtonElement>(
      'button[aria-pressed="true"]',
    );
    const target = selected ?? first;
    target?.focus({ preventScroll: true });
    if (
      popup.current &&
      popup.current.scrollHeight > popup.current.clientHeight
    )
      target?.scrollIntoView({ block: "nearest", inline: "nearest" });
  }, [open]);

  useEffect(() => {
    if (!open) return;
    const outside = (event: PointerEvent) => {
      if (!(event.target instanceof Node)) return;
      if (
        !trigger.current?.contains(event.target) &&
        !popup.current?.contains(event.target)
      )
        setPortalHost(null);
    };
    document.addEventListener("pointerdown", outside, true);
    return () => document.removeEventListener("pointerdown", outside, true);
  }, [open]);

  return (
    <>
      <button
        type="button"
        className="annotation-color-trigger"
        ref={trigger}
        aria-label={label}
        aria-description={selectedColor?.[0] ?? "自定义颜色"}
        aria-haspopup="dialog"
        aria-expanded={open && !disabled}
        aria-controls={open && !disabled ? id : undefined}
        title={label}
        disabled={disabled}
        onKeyDown={dismissOnEscape}
        onClick={(event) => {
          setDraft({ source: color, text: color });
          // Escape the scroll clip while staying in the capture dialog's accessibility tree.
          setPortalHost(
            open
              ? null
              : (event.currentTarget.closest('[aria-modal="true"]') ??
                  document.body),
          );
        }}
      >
        <span
          aria-hidden="true"
          className="annotation-color-swatch"
          style={{ backgroundColor: color }}
        />
        <svg
          aria-hidden="true"
          viewBox="0 0 12 12"
          width="10"
          height="10"
          fill="none"
          stroke="currentColor"
          strokeWidth="1.5"
          strokeLinecap="round"
          strokeLinejoin="round"
        >
          <path d="m3 4.5 3 3 3-3" />
        </svg>
      </button>
      {portalHost &&
        !disabled &&
        createPortal(
          <div
            className="annotation-color-picker"
            data-annotation-text-appearance={
              withinTextAppearance ? "" : undefined
            }
            id={id}
            ref={popup}
            role="dialog"
            aria-label={label}
            onKeyDown={(event) => {
              event.stopPropagation();
              dismissOnEscape(event);
            }}
            onBlur={(event) => {
              const next = event.relatedTarget;
              if (
                next instanceof Node &&
                !event.currentTarget.contains(next) &&
                next !== trigger.current
              )
                setPortalHost(null);
            }}
          >
            <div className="annotation-color-presets">
              {colors.map(([name, value]) => (
                <button
                  key={value}
                  type="button"
                  className="annotation-color-preset"
                  aria-label={name}
                  aria-pressed={value === normalizedColor}
                  title={name}
                  onClick={() => {
                    if (value !== normalizedColor) onChange(value);
                    close();
                  }}
                >
                  <span
                    aria-hidden="true"
                    className="annotation-color-swatch"
                    style={{ backgroundColor: value }}
                  />
                </button>
              ))}
            </div>
            <div className="annotation-custom-color">
              <label>
                自定义颜色
                <input
                  className="annotation-color-hex"
                  type="text"
                  value={draft.source === color ? draft.text : color}
                  maxLength={7}
                  spellCheck={false}
                  onChange={(event) => {
                    const text = event.currentTarget.value;
                    const value =
                      `#${text.trim().replace(/^#/, "")}`.toLowerCase();
                    const complete = /^#[\da-f]{6}$/.test(value);
                    const changed = complete && value !== normalizedColor;
                    setDraft({ source: changed ? value : color, text });
                    if (changed) onChange(value);
                  }}
                  onBlur={() => setDraft({ source: color, text: color })}
                  onKeyDown={(event) => {
                    if (
                      event.key === "Enter" &&
                      !event.nativeEvent.isComposing &&
                      event.nativeEvent.keyCode !== 229
                    ) {
                      event.preventDefault();
                      setDraft({ source: color, text: color });
                    }
                  }}
                />
              </label>
              {nativeColorPicker && (
                <input
                  className="annotation-system-color"
                  type="color"
                  title="打开系统取色器"
                  aria-label={`选择${label}`}
                  value={color}
                  onChange={(event) => onChange(event.currentTarget.value)}
                />
              )}
            </div>
          </div>,
          portalHost,
        )}
    </>
  );
}
