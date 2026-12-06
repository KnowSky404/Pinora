import { useEffectEvent, useLayoutEffect, useRef } from "react";
import {
  MAX_PEN_WIDTH,
  MAX_PEN_WIDTH_PRESETS,
  MIN_PEN_WIDTH,
} from "./annotation";

function storedWidth(width: number) {
  return Math.max(MIN_PEN_WIDTH, Math.min(MAX_PEN_WIDTH, Math.round(width)));
}

export function PenWidthPresets({
  widths,
  lineWidth,
  disabled,
  onApply,
  onChange,
}: {
  widths?: number[];
  lineWidth: number;
  disabled: boolean;
  onApply: (width: number) => void;
  onChange: (widths: number[]) => void;
}) {
  const group = useRef<HTMLDivElement>(null);
  const latest = useRef(widths);
  const visible = widths?.length ? widths : [lineWidth];

  useLayoutEffect(() => {
    latest.current = widths;
  }, [widths]);

  const change = (next: number[]) => {
    latest.current = next;
    onChange(next);
  };
  const adjust = (index: number, delta: number) => {
    const current = latest.current?.length ? latest.current : [lineWidth];
    const width = current[index];
    if (width === undefined) return;
    const next = storedWidth(width + delta);
    if (next === width) return;
    const widths = [...current];
    widths[index] = next;
    change(widths);
  };
  const handleWheel = useEffectEvent((event: WheelEvent) => {
    if (
      disabled ||
      event.defaultPrevented ||
      event.deltaX ||
      !event.deltaY ||
      !Number.isFinite(event.deltaY) ||
      event.altKey ||
      event.ctrlKey ||
      event.metaKey ||
      event.shiftKey ||
      !(event.target instanceof Element)
    )
      return;
    const button = event.target.closest<HTMLButtonElement>(
      "button[data-pen-width-index]",
    );
    if (!button || !group.current?.contains(button)) return;
    event.stopPropagation();
    if (!event.cancelable) return;
    event.preventDefault();
    adjust(Number(button.dataset.penWidthIndex), event.deltaY < 0 ? 1 : -1);
  });

  useLayoutEffect(() => {
    const element = group.current;
    if (!element) return;
    // The React wheel listener is passive; consume the gesture at the preset instead.
    element.addEventListener("wheel", handleWheel, { passive: false });
    return () => element.removeEventListener("wheel", handleWheel);
  }, []);

  return (
    <div
      ref={group}
      className="annotation-tools annotation-pen-widths"
      role="group"
      aria-label="画笔线宽预设"
    >
      {visible.map((width, index) => {
        const label = `画笔 ${index + 1}，${width} 像素`;
        return (
          <button
            key={index}
            type="button"
            aria-label={label}
            aria-pressed={width === lineWidth}
            aria-keyshortcuts="ArrowUp ArrowDown"
            title={`${label}。滚轮或上下方向键调整，点击应用`}
            data-pen-width-index={index}
            disabled={disabled}
            onClick={() => {
              if (width !== lineWidth) onApply(width);
            }}
            onKeyDown={(event) => {
              if (
                event.defaultPrevented ||
                event.altKey ||
                event.ctrlKey ||
                event.metaKey ||
                event.shiftKey ||
                event.nativeEvent.isComposing ||
                event.nativeEvent.keyCode === 229 ||
                (event.key !== "ArrowUp" && event.key !== "ArrowDown")
              )
                return;
              event.preventDefault();
              event.stopPropagation();
              adjust(index, event.key === "ArrowUp" ? 1 : -1);
            }}
          >
            {width}
          </button>
        );
      })}
      <button
        type="button"
        aria-label="添加画笔"
        title="将当前线宽添加为新画笔"
        disabled={disabled || visible.length >= MAX_PEN_WIDTH_PRESETS}
        onClick={() => {
          const width = storedWidth(lineWidth);
          const current = latest.current?.length ? latest.current : [width];
          if (current.length < MAX_PEN_WIDTH_PRESETS)
            change([...current, width]);
        }}
      >
        +
      </button>
      <button
        type="button"
        aria-label="移除画笔"
        title={widths?.length === 1 ? "恢复默认画笔" : "移除最后一支画笔"}
        disabled={disabled || !widths?.length}
        onClick={(event) => {
          const current = latest.current;
          if (!current?.length) return;
          const next = current.slice(0, -1);
          if (
            !next.length &&
            event.currentTarget.ownerDocument.activeElement ===
              event.currentTarget
          )
            group.current
              ?.querySelector<HTMLButtonElement>(
                'button[data-pen-width-index="0"]',
              )
              ?.focus();
          change(next);
        }}
      >
        −
      </button>
    </div>
  );
}
