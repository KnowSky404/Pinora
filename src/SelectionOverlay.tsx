import { useEffect, useRef, useState, type PointerEvent } from "react";
import "./selection.css";
import type { SelectionBorder } from "./contracts";

export interface Point {
  x: number;
  y: number;
}

export interface DesktopRect extends Point {
  width: number;
  height: number;
}

interface Props {
  desktop: DesktopRect;
  displays: DesktopRect[];
  windows?: DesktopRect[];
  initialCursor: Point;
  detectElements?: (point: Point) => Promise<DesktopRect[]>;
  onConfirm: (start: Point, end: Point) => void;
  onCancel: () => void;
  error?: string;
  border?: SelectionBorder;
  locked?: boolean;
}

function clamp(point: Point, desktop: DesktopRect): Point {
  return {
    x: Math.max(
      desktop.x,
      Math.min(desktop.x + desktop.width, Math.round(point.x)),
    ),
    y: Math.max(
      desktop.y,
      Math.min(desktop.y + desktop.height, Math.round(point.y)),
    ),
  };
}

function rect(start: Point, end: Point): DesktopRect {
  return {
    x: Math.min(start.x, end.x),
    y: Math.min(start.y, end.y),
    width: Math.abs(end.x - start.x),
    height: Math.abs(end.y - start.y),
  };
}

function containsPixels(
  selection: DesktopRect,
  displays: DesktopRect[],
): boolean {
  return (
    selection.width > 0 &&
    selection.height > 0 &&
    displays.some(
      (display) =>
        Math.max(selection.x, display.x) <
          Math.min(selection.x + selection.width, display.x + display.width) &&
        Math.max(selection.y, display.y) <
          Math.min(selection.y + selection.height, display.y + display.height),
    )
  );
}

function contains(bounds: DesktopRect, point: Point) {
  return (
    point.x >= bounds.x &&
    point.x < bounds.x + bounds.width &&
    point.y >= bounds.y &&
    point.y < bounds.y + bounds.height
  );
}

function sameRect(a: DesktopRect, b: DesktopRect) {
  return (
    a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height
  );
}

export function SelectionOverlay({
  desktop,
  displays,
  windows = [],
  initialCursor,
  detectElements,
  onConfirm,
  onCancel,
  error,
  border,
  locked = false,
}: Props) {
  const surface = useRef<HTMLDivElement>(null);
  const [state, setState] = useState(() => ({
    cursor: clamp(initialCursor, desktop),
    anchor: null as Point | null,
    dragging: false,
  }));
  const current = useRef(state);
  const pointerFrame = useRef<number | undefined>(undefined);
  const [skipWindows, setSkipWindows] = useState(false);
  const [elements, setElements] = useState<{
    point: Point;
    updated: number;
    window: DesktopRect | undefined;
    rectangles: DesktopRect[];
    index: number;
  } | null>(null);
  const queryInFlight = useRef(false);
  const lastQuery = useRef(-Infinity);
  const cancelled = useRef(false);
  const pressedCandidate = useRef<DesktopRect | undefined>(undefined);
  const windowAt = (point: Point) =>
    windows.find((window) => contains(window, point));
  const currentWindow = windowAt(state.cursor);
  const currentElements =
    elements?.window === currentWindow &&
    elements?.rectangles[0] &&
    contains(elements.rectangles[0], state.cursor)
      ? elements
      : null;
  const reuseElements =
    !!currentElements &&
    !!currentWindow &&
    !sameRect(currentElements.rectangles[0], currentWindow);
  function candidateAt(point: Point) {
    const target = windowAt(point);
    const candidates =
      elements?.window === target && elements?.rectangles.length
        ? elements
        : null;
    return (
      (candidates && contains(candidates.rectangles[0], point)
        ? candidates.rectangles[candidates.index]
        : candidates?.rectangles.find((rectangle) =>
            contains(rectangle, point),
          )) ?? target
    );
  }
  const hovered =
    !skipWindows && !state.anchor ? candidateAt(state.cursor) : undefined;
  const selection = state.anchor
    ? rect(state.anchor, state.cursor)
    : hovered
      ? {
          x: Math.max(desktop.x, hovered.x),
          y: Math.max(desktop.y, hovered.y),
          width:
            Math.min(desktop.x + desktop.width, hovered.x + hovered.width) -
            Math.max(desktop.x, hovered.x),
          height:
            Math.min(desktop.y + desktop.height, hovered.y + hovered.height) -
            Math.max(desktop.y, hovered.y),
        }
      : null;
  const valid = selection !== null && containsPixels(selection, displays);
  const helpDisplay =
    displays.find(
      (display) =>
        initialCursor.x >= display.x &&
        initialCursor.x < display.x + display.width &&
        initialCursor.y >= display.y &&
        initialCursor.y < display.y + display.height,
    ) ??
    displays[displays.length - 1] ??
    desktop;
  const helpLeft = `${((helpDisplay.x - desktop.x) / desktop.width) * 100}%`;
  const helpTop = `${((helpDisplay.y - desktop.y) / desktop.height) * 100}%`;
  const helpBottom = `${((desktop.y + desktop.height - helpDisplay.y - helpDisplay.height) / desktop.height) * 100}%`;

  useEffect(() => {
    surface.current?.focus();
    return () => {
      if (pointerFrame.current !== undefined)
        cancelAnimationFrame(pointerFrame.current);
    };
  }, []);

  useEffect(() => {
    if (
      !detectElements ||
      locked ||
      skipWindows ||
      state.anchor ||
      (elements?.window === currentWindow &&
        elements?.point.x === state.cursor.x &&
        elements.point.y === state.cursor.y)
    )
      return;
    let active = true;
    let timer: ReturnType<typeof setTimeout>;
    const point = { x: state.cursor.x, y: state.cursor.y };
    async function query() {
      if (!active || cancelled.current) return;
      if (queryInFlight.current) {
        timer = setTimeout(() => void query(), 16);
        return;
      }
      queryInFlight.current = true;
      lastQuery.current = performance.now();
      try {
        const rectangles = await detectElements!(point);
        if (active && !cancelled.current && !current.current.anchor) {
          const validRectangles = rectangles.filter(
            (rect) => containsPixels(rect, displays) && contains(rect, point),
          );
          setElements((previous) => {
            const selected =
              previous?.window === currentWindow &&
              previous?.rectangles[0] &&
              validRectangles[0] &&
              sameRect(previous.rectangles[0], validRectangles[0])
                ? previous.rectangles[previous.index]
                : undefined;
            const index = selected
              ? validRectangles.findIndex((rect) => sameRect(rect, selected))
              : -1;
            return {
              point,
              updated: performance.now(),
              window: currentWindow,
              rectangles: validRectangles,
              index: Math.max(0, index),
            };
          });
        }
      } catch {
        if (active && !cancelled.current) setElements(null);
      } finally {
        queryInFlight.current = false;
      }
    }
    timer = setTimeout(
      () => void query(),
      Math.max(
        0,
        64 - (performance.now() - lastQuery.current),
        reuseElements ? 160 - (performance.now() - currentElements.updated) : 0,
      ),
    );
    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [
    detectElements,
    displays,
    locked,
    skipWindows,
    state.anchor,
    state.cursor.x,
    state.cursor.y,
    currentWindow,
    reuseElements,
    currentElements,
    elements,
  ]);

  function skipDetection(skip: boolean) {
    setSkipWindows(skip);
    if (skip) setElements(null);
  }

  function changeLevel(delta: number) {
    if (locked || skipWindows || current.current.anchor || !currentElements)
      return;
    setElements(
      (value) =>
        value && {
          ...value,
          index: Math.max(
            0,
            Math.min(value.rectangles.length - 1, value.index + delta),
          ),
        },
    );
  }

  function update(next: typeof state) {
    if (pointerFrame.current !== undefined) {
      cancelAnimationFrame(pointerFrame.current);
      pointerFrame.current = undefined;
    }
    current.current = next;
    setState(next);
  }

  function cancel() {
    cancelled.current = true;
    update({ ...current.current, dragging: false });
    onCancel();
  }

  function confirmCandidate(candidate: DesktopRect | undefined) {
    if (!candidate) return false;
    const start = clamp(candidate, desktop);
    const end = clamp(
      { x: candidate.x + candidate.width, y: candidate.y + candidate.height },
      desktop,
    );
    if (!containsPixels(rect(start, end), displays)) return false;
    update({ anchor: start, cursor: end, dragging: false });
    onConfirm(start, end);
    return true;
  }

  function fromPointer(event: PointerEvent<HTMLDivElement>): Point {
    const box = event.currentTarget.getBoundingClientRect();
    if (box.width <= 0 || box.height <= 0) return current.current.cursor;
    return clamp(
      {
        x: desktop.x + ((event.clientX - box.left) / box.width) * desktop.width,
        y:
          desktop.y + ((event.clientY - box.top) / box.height) * desktop.height,
      },
      desktop,
    );
  }

  return (
    <div
      ref={surface}
      className="selection-overlay"
      tabIndex={0}
      role="dialog"
      aria-modal="true"
      aria-label="截图区域选择"
      aria-describedby="selection-help"
      onPointerDown={(event) => {
        if (locked || event.button !== 0) return;
        const point = fromPointer(event);
        pressedCandidate.current =
          event.altKey || skipWindows ? undefined : candidateAt(point);
        setElements(null);
        event.currentTarget.setPointerCapture(event.pointerId);
        update({ cursor: point, anchor: point, dragging: true });
      }}
      onPointerMove={(event) => {
        if (locked || (!current.current.dragging && current.current.anchor))
          return;
        skipDetection(event.altKey);
        current.current = { ...current.current, cursor: fromPointer(event) };
        if (pointerFrame.current === undefined) {
          pointerFrame.current = requestAnimationFrame(() => {
            pointerFrame.current = undefined;
            setState(current.current);
          });
        }
      }}
      onPointerUp={(event) => {
        if (locked || event.button !== 0 || !current.current.dragging) return;
        const end = fromPointer(event);
        const start = current.current.anchor;
        update({ ...current.current, cursor: end, dragging: false });
        if (start && start.x === end.x && start.y === end.y && !event.altKey) {
          if (confirmCandidate(pressedCandidate.current)) return;
        }
        if (start && start.x === end.x && start.y === end.y) {
          update({ cursor: end, anchor: null, dragging: false });
        } else if (start && containsPixels(rect(start, end), displays))
          onConfirm(start, end);
      }}
      onPointerCancel={() => {
        if (!locked) cancel();
      }}
      onWheel={(event) => {
        if (
          !event.ctrlKey &&
          !event.metaKey &&
          !event.altKey &&
          event.deltaY !== 0
        )
          changeLevel(event.deltaY < 0 ? 1 : -1);
      }}
      onKeyUp={(event) => skipDetection(event.altKey)}
      onKeyDown={(event) => {
        if (locked) return;
        skipDetection(event.altKey);
        const step = event.shiftKey ? 10 : 1;
        const delta: Record<string, Point> = {
          ArrowLeft: { x: -step, y: 0 },
          ArrowRight: { x: step, y: 0 },
          ArrowUp: { x: 0, y: -step },
          ArrowDown: { x: 0, y: step },
        };
        const move = delta[event.key];
        if (
          (event.key === "1" || event.key === "2") &&
          !event.altKey &&
          !event.ctrlKey &&
          !event.metaKey &&
          !current.current.anchor &&
          currentElements
        ) {
          event.preventDefault();
          changeLevel(event.key === "2" ? 1 : -1);
        } else if (move) {
          event.preventDefault();
          update({
            ...current.current,
            cursor: clamp(
              {
                x: current.current.cursor.x + move.x,
                y: current.current.cursor.y + move.y,
              },
              desktop,
            ),
          });
        } else if (event.key === " " && !current.current.anchor) {
          event.preventDefault();
          update({ ...current.current, anchor: current.current.cursor });
        } else if (event.key === "Escape") {
          event.preventDefault();
          cancel();
        } else if (
          event.key === "Enter" &&
          !current.current.anchor &&
          !skipWindows &&
          !event.altKey
        ) {
          event.preventDefault();
          confirmCandidate(candidateAt(current.current.cursor));
        } else if (event.key === "Enter" && current.current.anchor) {
          event.preventDefault();
          if (
            containsPixels(
              rect(current.current.anchor, current.current.cursor),
              displays,
            )
          ) {
            onConfirm(current.current.anchor, current.current.cursor);
          }
        }
      }}
    >
      <svg
        className="selection-mask"
        viewBox={`0 0 ${desktop.width} ${desktop.height}`}
        preserveAspectRatio="none"
        aria-hidden="true"
      >
        <path
          fill="black"
          fillOpacity={0.4}
          fillRule="evenodd"
          d={
            `M0 0H${desktop.width}V${desktop.height}H0Z` +
            (!locked && valid && selection
              ? `M${selection.x - desktop.x} ${selection.y - desktop.y}h${selection.width}v${selection.height}h${-selection.width}Z`
              : "")
          }
        />
      </svg>
      <div
        id="selection-help"
        hidden={locked}
        className="selection-help"
        style={{
          left: `calc(${helpLeft} + 16px)`,
          top: `calc(${helpTop} + 16px)`,
          maxWidth: `calc(${(helpDisplay.width / desktop.width) * 100}% - 32px)`,
        }}
      >
        {detectElements
          ? "悬停并单击或 Enter 选择元素/窗口，滚轮或 1/2 切换层级，Alt"
          : "悬停并单击或 Enter 选择窗口，Alt"}
        跳过识别；拖动自由框选，松开进入操作栏。键盘用方向键移动、Shift
        加速、空格设置起点，Enter 确认。Esc 取消。
        {error && (
          <p className="selection-error" role="alert">
            {error}
          </p>
        )}
      </div>
      {selection && !locked && (
        <div
          className="selection-box"
          style={{
            borderWidth: border?.width,
            borderColor: border?.color,
            left: `${((selection.x - desktop.x) / desktop.width) * 100}%`,
            top: `${((selection.y - desktop.y) / desktop.height) * 100}%`,
            width: `${(selection.width / desktop.width) * 100}%`,
            height: `${(selection.height / desktop.height) * 100}%`,
          }}
        />
      )}
      <div
        className="selection-cursor"
        hidden={locked}
        style={{
          left: `${((state.cursor.x - desktop.x) / desktop.width) * 100}%`,
          top: `${((state.cursor.y - desktop.y) / desktop.height) * 100}%`,
        }}
        aria-hidden="true"
      >
        +
      </div>
      <div
        className="selection-status"
        hidden={locked}
        role="status"
        aria-live="polite"
        style={{
          left: `calc(${helpLeft} + 16px)`,
          bottom: `calc(${helpBottom} + 16px)`,
        }}
      >
        {selection
          ? `选区 ${selection.x}, ${selection.y}；${selection.width} × ${selection.height}${valid ? "" : "，无法确认"}`
          : `光标 ${state.cursor.x}, ${state.cursor.y}`}
        {!state.anchor &&
        !skipWindows &&
        currentElements &&
        currentElements.rectangles.length > 1
          ? `；层级 ${currentElements.index + 1}/${currentElements.rectangles.length}`
          : ""}
      </div>
    </div>
  );
}
