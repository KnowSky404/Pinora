import {
  useEffect,
  useId,
  useLayoutEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type PointerEvent as ReactPointerEvent,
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
const defaultPaletteOrder = colors.map((_, index) => index);
const dragThreshold = 4;

type PaletteDrag = {
  pointerId: number;
  stock: number;
  startX: number;
  startY: number;
  moved: boolean;
};

function movedFarEnough(drag: PaletteDrag, point: ReactPointerEvent) {
  return (
    drag.moved ||
    Math.hypot(point.clientX - drag.startX, point.clientY - drag.startY) >=
      dragThreshold
  );
}

function focusPaletteButton(
  panel: HTMLDivElement,
  button: HTMLButtonElement | null,
) {
  button?.focus({ preventScroll: true });
  if (panel.scrollHeight > panel.clientHeight)
    button?.scrollIntoView({ block: "nearest", inline: "nearest" });
}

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
  paletteOrder,
  onPaletteOrderChange,
  onChange,
}: {
  label: string;
  color: string;
  disabled: boolean;
  nativeColorPicker: boolean;
  bounds?: ColorPickerBounds;
  withinTextAppearance?: boolean;
  paletteOrder?: number[];
  onPaletteOrderChange?: (order: number[]) => void;
  onChange: (color: string) => void;
}) {
  const [portalHost, setPortalHost] = useState<Element | null>(null);
  const open = portalHost !== null;
  const [draft, setDraft] = useState({ source: color, text: color });
  if (disabled && open) setPortalHost(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const popup = useRef<HTMLDivElement>(null);
  const paletteDrag = useRef<PaletteDrag | null>(null);
  const suppressPointerClick = useRef(false);
  const lastFocusedColor = useRef<number | null>(null);
  const focusAfterOrder = useRef<number | null>(null);
  const [dropTarget, setDropTarget] = useState<number | null>(null);
  const id = useId();
  const normalizedColor = color.toLowerCase();
  const selectedColor = colors.find(([, value]) => value === normalizedColor);
  const stockOrder =
    paletteOrder?.length === colors.length &&
    defaultPaletteOrder.every((index) => paletteOrder.includes(index))
      ? paletteOrder
      : defaultPaletteOrder;
  const canReorder = Boolean(onPaletteOrderChange);
  const canResetOrder =
    canReorder && stockOrder.some((stock, position) => stock !== position);
  const {
    left: boundLeft,
    top: boundTop,
    width: boundWidth,
    height: boundHeight,
  } = bounds ?? {};
  const clearDrag = () => {
    paletteDrag.current = null;
    setDropTarget(null);
  };
  const close = () => {
    clearDrag();
    setPortalHost(null);
    trigger.current?.focus({ preventScroll: true });
  };
  const changeOrder = (next: number[], focus: number) => {
    focusAfterOrder.current = focus;
    onPaletteOrderChange?.(next);
  };
  const swapColors = (from: number, to: number) => {
    const next = [...stockOrder];
    [next[from], next[to]] = [next[to], next[from]];
    changeOrder(next, next[to]);
  };
  const stockAtPointer = (event: ReactPointerEvent) => {
    const button = document
      .elementFromPoint(event.clientX, event.clientY)
      ?.closest<HTMLButtonElement>("button[data-stock-color]");
    return button && popup.current?.contains(button)
      ? Number(button.dataset.stockColor)
      : null;
  };
  const movePaletteDrag = (event: ReactPointerEvent) => {
    const drag = paletteDrag.current;
    if (
      !drag ||
      drag.pointerId !== event.pointerId ||
      !movedFarEnough(drag, event)
    )
      return;
    drag.moved = true;
    const target = stockAtPointer(event);
    setDropTarget(target === drag.stock ? null : target);
  };
  const finishPaletteDrag = (event: ReactPointerEvent) => {
    const drag = paletteDrag.current;
    if (!drag || drag.pointerId !== event.pointerId) return;
    const completed = event.type === "pointerup";
    const target = completed ? stockAtPointer(event) : null;
    const moved = movedFarEnough(drag, event);
    suppressPointerClick.current = moved || target !== drag.stock;
    clearDrag();
    if (completed && moved && target !== null && target !== drag.stock)
      swapColors(stockOrder.indexOf(drag.stock), stockOrder.indexOf(target));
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
  }, [open, boundLeft, boundTop, boundWidth, boundHeight, canResetOrder]);

  useLayoutEffect(() => {
    const panel = popup.current;
    if (!open || !panel) return;
    const first = panel.querySelector<HTMLButtonElement>("button");
    const selected = panel.querySelector<HTMLButtonElement>(
      'button[aria-pressed="true"]',
    );
    focusPaletteButton(panel, selected ?? first);
  }, [open]);

  useLayoutEffect(() => {
    const panel = popup.current;
    const stock = focusAfterOrder.current;
    if (!open || !panel || stock === null) return;
    focusAfterOrder.current = null;
    focusPaletteButton(
      panel,
      panel.querySelector<HTMLButtonElement>(`[data-stock-color="${stock}"]`),
    );
  }, [open, stockOrder]);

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
          clearDrag();
          suppressPointerClick.current = false;
          lastFocusedColor.current = null;
          focusAfterOrder.current = null;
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
            onPointerDownCapture={() => {
              suppressPointerClick.current = false;
            }}
            onClickCapture={(event) => {
              if (!suppressPointerClick.current || event.detail === 0) return;
              suppressPointerClick.current = false;
              event.preventDefault();
              event.stopPropagation();
            }}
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
              {stockOrder.map((stock, position) => {
                const [name, value] = colors[stock];
                return (
                  <button
                    key={stock}
                    type="button"
                    className="annotation-color-preset"
                    data-stock-color={stock}
                    data-reorderable={canReorder || undefined}
                    data-drop-target={dropTarget === stock || undefined}
                    aria-label={name}
                    aria-pressed={value === normalizedColor}
                    aria-keyshortcuts={
                      canReorder ? "Alt+ArrowLeft Alt+ArrowRight" : undefined
                    }
                    title={
                      canReorder ? `${name} · 拖动或按 Alt 加方向键交换` : name
                    }
                    onFocus={() => {
                      lastFocusedColor.current = stock;
                    }}
                    onKeyDown={(event) => {
                      if (
                        !canReorder ||
                        !event.altKey ||
                        event.ctrlKey ||
                        event.metaKey ||
                        event.shiftKey ||
                        event.nativeEvent.isComposing ||
                        event.nativeEvent.keyCode === 229
                      )
                        return;
                      const offset =
                        event.key === "ArrowLeft"
                          ? -1
                          : event.key === "ArrowRight"
                            ? 1
                            : 0;
                      if (!offset) return;
                      event.preventDefault();
                      const target = position + offset;
                      if (target >= 0 && target < stockOrder.length)
                        swapColors(position, target);
                    }}
                    onPointerDown={(event) => {
                      if (!canReorder || !event.isPrimary || event.button !== 0)
                        return;
                      paletteDrag.current = {
                        pointerId: event.pointerId,
                        startX: event.clientX,
                        startY: event.clientY,
                        stock,
                        moved: false,
                      };
                      event.currentTarget.setPointerCapture?.(event.pointerId);
                    }}
                    onPointerMove={movePaletteDrag}
                    onPointerUp={finishPaletteDrag}
                    onPointerCancel={finishPaletteDrag}
                    onLostPointerCapture={finishPaletteDrag}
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
                );
              })}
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
              {canResetOrder && (
                <button
                  type="button"
                  className="annotation-color-reset"
                  onClick={() =>
                    changeOrder(
                      [...defaultPaletteOrder],
                      lastFocusedColor.current ?? stockOrder[0],
                    )
                  }
                >
                  恢复默认色板
                </button>
              )}
            </div>
          </div>,
          portalHost,
        )}
    </>
  );
}
