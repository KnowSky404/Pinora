import {
  useEffect,
  useRef,
  useState,
  type CSSProperties,
  type PointerEvent,
} from "react";
import "./selection.css";
import {
  DEFAULT_ANNOTATION_PREFERENCES,
  type AnnotationPreferencePatch,
  type AnnotationPreferences,
} from "./annotation";
import type { SelectionBorder } from "./contracts";
import {
  CAPTURE_TOOLBAR_LENGTH,
  captureActionOrder,
  captureAnnotationMenus,
  captureActions,
  type CaptureAction,
} from "./captureActions";
import { IconButton } from "./IconButton";
import { AnnotationMenuOptions } from "./AnnotationMenuOptions";
import { AnnotationStyleControls } from "./AnnotationStyleControls";

export interface Point {
  x: number;
  y: number;
}

export interface DesktopRect extends Point {
  width: number;
  height: number;
}

const resizeEdges = ["nw", "n", "ne", "w", "e", "sw", "s", "se"];
const resizeEdgeWidth = 12;
const minimumResizeHitSize = 11;

interface Adjustment {
  pointer: Point;
  area: DesktopRect;
  edge?: string;
}

interface Props {
  desktop: DesktopRect;
  displays: DesktopRect[];
  windows?: DesktopRect[];
  initialCursor: Point;
  detectElements?: (point: Point) => Promise<DesktopRect[]>;
  onConfirm: (start: Point, end: Point, action?: CaptureAction) => void;
  onCancel: () => void;
  error?: string;
  border?: SelectionBorder;
  annotationPreferences?: AnnotationPreferences;
  onPreferenceChange?: (patch: AnnotationPreferencePatch) => void;
  locked?: boolean;
  dimmed?: boolean;
  pixelRatio?: number;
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

function resizeHitShift(
  start: number,
  size: number,
  limit: number,
  available: number,
  minimum: number,
) {
  if (size >= minimum || available < minimum) return 0;
  const centered = start + (size - minimum) / 2;
  return (
    Math.max(limit, Math.min(centered, limit + available - minimum)) - centered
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
  annotationPreferences = DEFAULT_ANNOTATION_PREFERENCES,
  onPreferenceChange,
  locked = false,
  dimmed = false,
  pixelRatio,
}: Props) {
  const surface = useRef<HTMLDivElement>(null);
  const [state, setState] = useState(() => ({
    cursor: clamp(initialCursor, desktop),
    anchor: null as Point | null,
    dragging: false,
    adjusting: false,
  }));
  const current = useRef(state);
  const keyboardAnchor = useRef(false);
  const dragPointer = useRef<number | null>(null);
  const redrawing = useRef(false);
  const adjustment = useRef<Adjustment | null>(null);
  const pointerFrame = useRef<number | undefined>(undefined);
  const [keyboardCursor, setKeyboardCursor] = useState(false);
  const keyboardCursorVisible = keyboardCursor && !locked && !state.adjusting;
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
  const toolbarVisible =
    valid &&
    state.anchor &&
    (state.adjusting ? !state.dragging : state.dragging);
  const toolbarDisplay =
    selection && toolbarVisible
      ? (displays.find((display) =>
          contains(display, {
            x: selection.x + selection.width - 1,
            y: selection.y + selection.height - 1,
          }),
        ) ?? displays.find((display) => containsPixels(selection, [display])))
      : undefined;
  const defaultAnnotationMenu = annotationPreferences.defaultMenu;
  const submenu = captureAnnotationMenus[defaultAnnotationMenu];
  const stepMenu = defaultAnnotationMenu === "step";
  const selectedOption =
    defaultAnnotationMenu === "shape"
      ? annotationPreferences.shape
      : defaultAnnotationMenu === "text"
        ? (`text-${annotationPreferences.fontStyle}` as const)
        : stepMenu
          ? (`step-${annotationPreferences.stepStyle}` as const)
          : defaultAnnotationMenu === "redact"
            ? "mosaic"
            : undefined;
  const toolbarButtonCount = captureActionOrder.length + 3;
  const cssScale = pixelRatio ?? 1;
  const minimumHit = minimumResizeHitSize * cssScale;
  let shiftedHit: Point | undefined;
  if (
    state.adjusting &&
    selection &&
    Math.min(selection.width, selection.height) < minimumHit
  ) {
    const lastPixel = {
      x: selection.x + selection.width - 1,
      y: selection.y + selection.height - 1,
    };
    const bounds =
      displays.find(
        (display) =>
          contains(display, selection) && contains(display, lastPixel),
      ) ?? desktop;
    const x =
      resizeHitShift(
        selection.x,
        selection.width,
        bounds.x,
        bounds.width,
        minimumHit,
      ) / cssScale;
    const y =
      resizeHitShift(
        selection.y,
        selection.height,
        bounds.y,
        bounds.height,
        minimumHit,
      ) / cssScale;
    if (x || y) shiftedHit = { x, y };
  }
  // Only the step row needs extra space for an inline hex color field.
  const preferredToolbarWidth = stepMenu ? 416 : CAPTURE_TOOLBAR_LENGTH;
  const toolbarWidth = Math.min(
    preferredToolbarWidth,
    (toolbarDisplay?.width ?? desktop.width) / cssScale,
  );
  // A row contains 26px buttons with 2px gaps and 10px of horizontal padding/borders.
  const buttonsPerRow = Math.max(1, Math.floor((toolbarWidth - 8) / 28));
  const toolbarHeight =
    28 * Math.ceil(toolbarButtonCount / buttonsPerRow) +
    8 +
    (submenu.length ? (toolbarWidth < preferredToolbarWidth ? 36 : 28) : 0);
  const toolbarOffset = toolbarHeight + 6;
  const tooltipClearance = 34; // The 26px tooltip and its 8px gap.
  const toolbarBelow =
    selection &&
    toolbarDisplay &&
    toolbarDisplay.y + toolbarDisplay.height - selection.y - selection.height >=
      toolbarOffset * cssScale;
  let toolbarInsetX = 0;
  let toolbarInsetY = 0;
  if (
    state.adjusting &&
    selection &&
    toolbarDisplay &&
    !toolbarBelow &&
    selection.y < toolbarDisplay.y + toolbarHeight * cssScale
  ) {
    const visibleWidth =
      Math.min(
        selection.x + selection.width,
        toolbarDisplay.x + toolbarDisplay.width,
      ) - Math.max(selection.x, toolbarDisplay.x);
    const visibleHeight =
      Math.min(
        selection.y + selection.height,
        toolbarDisplay.y + toolbarDisplay.height,
      ) - Math.max(selection.y, toolbarDisplay.y);
    if (visibleWidth / cssScale >= toolbarWidth + 2 * resizeEdgeWidth)
      toolbarInsetX = resizeEdgeWidth;
    if (visibleHeight / cssScale >= toolbarHeight + 2 * resizeEdgeWidth)
      toolbarInsetY = resizeEdgeWidth;
  }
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
    dragPointer.current = null;
    adjustment.current = null;
    update({ ...current.current, dragging: false });
    onCancel();
    surface.current?.focus();
  }

  function selectCandidate(candidate: DesktopRect | undefined) {
    if (!candidate) return false;
    const start = clamp(candidate, desktop);
    const end = clamp(
      { x: candidate.x + candidate.width, y: candidate.y + candidate.height },
      desktop,
    );
    if (!containsPixels(rect(start, end), displays)) return false;
    update({ anchor: start, cursor: end, dragging: false, adjusting: true });
    return true;
  }

  function moveArea(area: DesktopRect, delta: Point, keyboard = false) {
    let start = clamp(
      {
        x: Math.min(area.x + delta.x, desktop.x + desktop.width - area.width),
        y: Math.min(area.y + delta.y, desktop.y + desktop.height - area.height),
      },
      desktop,
    );
    if (!containsPixels({ ...area, ...start }, displays)) {
      if (!keyboard) return current.current;
      const axis = delta.x ? "x" : "y";
      const size = delta.x ? "width" : "height";
      const direction = Math.sign(delta[axis]);
      const next = displays
        .map((display) => {
          const minimum = Math.max(
            desktop[axis],
            display[axis] - area[size] + 1,
          );
          const maximum = Math.min(
            desktop[axis] + desktop[size] - area[size],
            display[axis] + display[size] - 1,
          );
          const position = Math.max(minimum, Math.min(maximum, start[axis]));
          return { display, point: { ...start, [axis]: position } };
        })
        .filter(
          ({ display, point }) =>
            (point[axis] - area[axis]) * direction > 0 &&
            containsPixels({ ...area, ...point }, [display]),
        )
        .sort(
          (a, b) =>
            Math.abs(a.point[axis] - start[axis]) -
            Math.abs(b.point[axis] - start[axis]),
        )[0];
      if (!next) return current.current;
      start = next.point;
    }
    const end = { x: start.x + area.width, y: start.y + area.height };
    return { ...current.current, anchor: start, cursor: end };
  }

  function adjustArea({ pointer, area, edge }: Adjustment, point: Point) {
    const delta = { x: point.x - pointer.x, y: point.y - pointer.y };
    if (!edge) return moveArea(area, delta);

    const right = area.x + area.width;
    const bottom = area.y + area.height;
    function draggedEdge(axis: "x" | "y", direction: -1 | 1, original: number) {
      const position = original + delta[axis];
      if (delta[axis] * direction <= 0) return position;

      const size = axis === "x" ? "width" : "height";
      const pixel = point[axis];
      const end = direction === 1;
      const boundary = desktop[axis] + (end ? desktop[size] : 0);
      if (end ? pixel >= boundary - 1 : pixel === boundary) return boundary;

      // Outset grips can trail behind the last reachable pixel of an exposed edge.
      const atDisplayEdge = displays.some(
        (display) =>
          contains(display, point) &&
          pixel === display[axis] + (end ? display[size] - 1 : 0),
      );
      const adjacent = { ...point, [axis]: pixel + direction };
      if (
        !atDisplayEdge ||
        displays.some((display) => contains(display, adjacent))
      )
        return position;
      return end ? Math.max(position, pixel + 1) : Math.min(position, pixel);
    }
    const start = clamp(
      {
        x: edge.includes("w")
          ? Math.min(draggedEdge("x", -1, area.x), right - 1)
          : area.x,
        y: edge.includes("n")
          ? Math.min(draggedEdge("y", -1, area.y), bottom - 1)
          : area.y,
      },
      desktop,
    );
    const end = clamp(
      {
        x: edge.includes("e")
          ? Math.max(draggedEdge("x", 1, right), area.x + 1)
          : right,
        y: edge.includes("s")
          ? Math.max(draggedEdge("y", 1, bottom), area.y + 1)
          : bottom,
      },
      desktop,
    );
    return containsPixels(rect(start, end), displays)
      ? { ...current.current, anchor: start, cursor: end }
      : current.current;
  }

  function confirm(action?: CaptureAction) {
    const { anchor, cursor, adjusting, dragging } = current.current;
    if (!locked && adjusting && !dragging && anchor) {
      surface.current?.focus();
      if (action) onConfirm(anchor, cursor, action);
      else onConfirm(anchor, cursor);
    }
  }

  function reselect() {
    adjustment.current = null;
    keyboardAnchor.current = false;
    setKeyboardCursor(false);
    surface.current?.focus();
    update({
      ...current.current,
      anchor: null,
      adjusting: false,
      dragging: false,
    });
  }

  function fromPointer(event: PointerEvent<HTMLDivElement>): Point {
    const box = event.currentTarget.getBoundingClientRect();
    if (box.width <= 0 || box.height <= 0) return current.current.cursor;
    return {
      x: desktop.x + ((event.clientX - box.left) / box.width) * desktop.width,
      y: desktop.y + ((event.clientY - box.top) / box.height) * desktop.height,
    };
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
      aria-busy={locked}
      data-adjusting={state.adjusting}
      data-keyboard-cursor={keyboardCursorVisible}
      style={
        {
          "--selection-resize-edge": `${resizeEdgeWidth}px`,
          "--selection-resize-minimum": `${minimumResizeHitSize}px`,
          width: pixelRatio ? desktop.width / pixelRatio : undefined,
          height: pixelRatio ? desktop.height / pixelRatio : undefined,
        } as CSSProperties
      }
      onPointerDown={(event) => {
        if (locked || event.button !== 0 || current.current.dragging) return;
        event.currentTarget.focus({ preventScroll: true });
        keyboardAnchor.current = false;
        setKeyboardCursor(false);
        const rawPoint = fromPointer(event);
        const point = clamp(rawPoint, desktop);
        const active = current.current;
        redrawing.current = active.adjusting;
        event.currentTarget.setPointerCapture(event.pointerId);
        dragPointer.current = event.pointerId;
        if (active.adjusting && active.anchor) {
          const area = rect(active.anchor, active.cursor);
          const target =
            event.target instanceof HTMLElement ? event.target : undefined;
          const edge = target?.dataset.resizeEdge;
          if (
            edge ||
            contains(area, rawPoint) ||
            target?.matches(".selection-tiny-move")
          ) {
            adjustment.current = { pointer: point, area, edge };
            update({ ...active, dragging: true });
            return;
          }
        }
        pressedCandidate.current =
          event.altKey || skipWindows ? undefined : candidateAt(point);
        setElements(null);
        update({
          cursor: point,
          anchor: point,
          dragging: true,
          adjusting: false,
        });
      }}
      onPointerMove={(event) => {
        const active = current.current;
        if (
          locked ||
          (active.dragging && event.pointerId !== dragPointer.current)
        )
          return;
        if (keyboardCursorVisible) setKeyboardCursor(false);
        if (
          !active.dragging &&
          active.anchor &&
          (active.adjusting || !keyboardAnchor.current)
        )
          return;
        skipDetection(event.altKey);
        const point = clamp(fromPointer(event), desktop);
        const origin = adjustment.current;
        current.current = origin
          ? adjustArea(origin, point)
          : { ...active, cursor: point };
        if (pointerFrame.current === undefined) {
          pointerFrame.current = requestAnimationFrame(() => {
            pointerFrame.current = undefined;
            setState(current.current);
          });
        }
      }}
      onPointerUp={(event) => {
        if (
          locked ||
          event.button !== 0 ||
          !current.current.dragging ||
          event.pointerId !== dragPointer.current
        )
          return;
        dragPointer.current = null;
        const end = clamp(fromPointer(event), desktop);
        const origin = adjustment.current;
        adjustment.current = null;
        if (origin) {
          update({ ...adjustArea(origin, end), dragging: false });
          return;
        }
        const start = current.current.anchor!;
        const clicked = start.x === end.x && start.y === end.y;
        if (
          clicked &&
          !event.altKey &&
          selectCandidate(pressedCandidate.current)
        )
          return;
        const adjusting = containsPixels(rect(start, end), displays);
        update({
          cursor: end,
          anchor: clicked || (redrawing.current && !adjusting) ? null : start,
          dragging: false,
          adjusting,
        });
      }}
      onLostPointerCapture={(event) => {
        const active = current.current;
        if (
          locked ||
          !active.dragging ||
          event.pointerId !== dragPointer.current
        )
          return;
        dragPointer.current = null;
        adjustment.current = null;
        update({
          ...active,
          anchor: active.adjusting ? active.anchor : null,
          dragging: false,
        });
      }}
      onPointerCancel={(event) => {
        if (
          !locked &&
          current.current.dragging &&
          event.pointerId === dragPointer.current
        )
          cancel();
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
        if (
          event.defaultPrevented ||
          locked ||
          (current.current.dragging && event.key !== "Escape")
        )
          return;
        if (
          event.key !== "Escape" &&
          (event.target instanceof HTMLSelectElement ||
            event.target instanceof HTMLInputElement)
        )
          return;
        if (event.key === "Enter" && event.repeat) {
          event.preventDefault();
          return;
        }
        if (
          event.target instanceof HTMLButtonElement &&
          (event.key === "Enter" || event.key === " ")
        )
          return;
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
          const active = current.current;
          if (active.adjusting && active.anchor) {
            update(moveArea(rect(active.anchor, active.cursor), move, true));
            return;
          }
          setKeyboardCursor(true);
          update({
            ...active,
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
          keyboardAnchor.current = true;
          setKeyboardCursor(true);
          update({ ...current.current, anchor: current.current.cursor });
        } else if (event.key === "Escape") {
          event.preventDefault();
          cancel();
        } else if (event.key === "Enter" && current.current.adjusting) {
          event.preventDefault();
          confirm();
        } else if (
          event.key === "Enter" &&
          !current.current.anchor &&
          !skipWindows &&
          !event.altKey
        ) {
          event.preventDefault();
          selectCandidate(candidateAt(current.current.cursor));
        } else if (event.key === "Enter" && current.current.anchor) {
          event.preventDefault();
          if (
            containsPixels(
              rect(current.current.anchor, current.current.cursor),
              displays,
            )
          ) {
            update({ ...current.current, adjusting: true, dragging: false });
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
            (valid && selection && !dimmed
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
        {state.adjusting
          ? "拖动边缘或四角调整大小，拖动框内或用方向键移动选区，拖动框外重选。Enter 完成截图，Esc 取消。"
          : detectElements
            ? "拖动框选，或单击选中元素/窗口。滚轮或 1/2 切换层级，Alt 跳过识别。方向键移动，Shift 加速，空格设起点，Enter 选中，Esc 取消。"
            : "拖动框选，或单击选中窗口。Alt 跳过识别。方向键移动，Shift 加速，空格设起点，Enter 选中，Esc 取消。"}
        {error && (
          <p className="selection-error" role="alert">
            {error}
          </p>
        )}
      </div>
      {selection && !locked && (
        <div
          className="selection-box"
          aria-hidden="true"
          style={{
            left: `${((selection.x - desktop.x) / desktop.width) * 100}%`,
            top: `${((selection.y - desktop.y) / desktop.height) * 100}%`,
            width: `${(selection.width / desktop.width) * 100}%`,
            height: `${(selection.height / desktop.height) * 100}%`,
          }}
        >
          <div
            className="selection-outline"
            style={
              border && {
                boxShadow: `inset 0 0 0 ${border.width}px ${border.color}`,
              }
            }
          />
          {state.adjusting && !state.dragging && (
            <div
              className="selection-resize-edges"
              style={
                shiftedHit && {
                  left: `calc(50% + ${shiftedHit.x}px)`,
                  top: `calc(50% + ${shiftedHit.y}px)`,
                }
              }
            >
              {resizeEdges.map((edge) => (
                <div
                  key={edge}
                  data-resize-edge={edge}
                  style={{ gridArea: edge, cursor: `${edge}-resize` }}
                />
              ))}
            </div>
          )}
          {shiftedHit && !state.dragging && (
            <div
              className="selection-tiny-move"
              style={{
                width: shiftedHit.x ? "min(100%, 2px)" : "100%",
                height: shiftedHit.y ? "min(100%, 2px)" : "100%",
              }}
            />
          )}
        </div>
      )}
      {selection && toolbarDisplay && !locked && (
        <div
          className="selection-toolbar-anchor"
          style={{
            left: `${((toolbarDisplay.x - desktop.x) / desktop.width) * 100}%`,
            top: `${((toolbarDisplay.y - desktop.y) / desktop.height) * 100}%`,
            width: `${(toolbarDisplay.width / desktop.width) * 100}%`,
            height: `${(toolbarDisplay.height / desktop.height) * 100}%`,
          }}
        >
          <div
            className="selection-toolbar image-toolbar"
            role="toolbar"
            aria-label="选区操作栏"
            data-tooltip-above={
              !toolbarBelow &&
              !toolbarInsetY &&
              selection.y - toolbarDisplay.y >=
                (toolbarOffset + tooltipClearance) * cssScale
            }
            onPointerDown={(event) => event.stopPropagation()}
            style={
              {
                "--selection-toolbar-width": `min(${toolbarWidth}px, 100%)`,
                left: `clamp(${toolbarInsetX}px, calc(${((selection.x + selection.width - toolbarDisplay.x) / toolbarDisplay.width) * 100}% - var(--selection-toolbar-width) - ${toolbarInsetX}px), calc(100% - var(--selection-toolbar-width) - ${toolbarInsetX}px))`,
                top: toolbarInsetY
                  ? `calc(max(0px, ${((selection.y - toolbarDisplay.y) / toolbarDisplay.height) * 100}%) + ${toolbarInsetY}px)`
                  : toolbarBelow
                    ? `calc(${((selection.y + selection.height - toolbarDisplay.y) / toolbarDisplay.height) * 100}% + 6px)`
                    : `max(0px, calc(${((selection.y - toolbarDisplay.y) / toolbarDisplay.height) * 100}% - ${toolbarOffset}px))`,
              } as CSSProperties
            }
          >
            <div className="selection-toolbar-row">
              {captureActionOrder.map((action) => (
                <IconButton
                  key={action}
                  {...captureActions[action]}
                  disabled={state.dragging}
                  aria-expanded={
                    action === defaultAnnotationMenu
                      ? submenu.length > 0
                      : undefined
                  }
                  onClick={() => confirm(action)}
                />
              ))}
              <IconButton
                label="完成截图"
                className="primary"
                path="m5 12 4 4L19 6"
                disabled={state.dragging}
                onClick={() => confirm()}
              />
              <IconButton
                label="重选"
                path="M9 4H4v5 M15 4h5v5 M20 15v5h-5 M4 15v5h5"
                disabled={state.dragging}
                onClick={reselect}
              />
              <IconButton
                label="取消"
                path="m6 6 12 12M18 6 6 18"
                disabled={state.dragging}
                onClick={cancel}
              />
            </div>
            {defaultAnnotationMenu !== "none" && (
              <div
                className="annotation-controls"
                onWheel={(event) => event.stopPropagation()}
                onKeyDownCapture={(event) => {
                  if (
                    event.key !== "Enter" ||
                    event.defaultPrevented ||
                    event.nativeEvent.isComposing ||
                    // WebKit can clear isComposing on the IME confirmation key.
                    event.nativeEvent.keyCode === 229 ||
                    !(event.target instanceof HTMLInputElement)
                  )
                    return;
                  event.preventDefault();
                  event.stopPropagation();
                  if (!event.repeat)
                    surface.current?.focus({ preventScroll: true });
                }}
              >
                <AnnotationMenuOptions
                  menu={defaultAnnotationMenu}
                  className="annotation-tools"
                  disabled={state.dragging}
                  selected={selectedOption}
                  onPick={(option) => confirm(option.action)}
                />
                {defaultAnnotationMenu !== "redact" && (
                  <AnnotationStyleControls
                    menu={defaultAnnotationMenu}
                    inlineColor
                    color={
                      stepMenu
                        ? annotationPreferences.stepColor
                        : defaultAnnotationMenu === "text"
                          ? annotationPreferences.textColor
                          : annotationPreferences.shapeColor
                    }
                    lineWidth={annotationPreferences.lineWidth}
                    fontFamily={
                      stepMenu
                        ? annotationPreferences.stepFontFamily
                        : annotationPreferences.fontFamily
                    }
                    fontSize={
                      stepMenu
                        ? annotationPreferences.stepFontSize
                        : annotationPreferences.fontSize
                    }
                    fontStyle={
                      stepMenu
                        ? (annotationPreferences.stepFontStyle ?? "normal")
                        : annotationPreferences.fontStyle
                    }
                    disabled={state.dragging || !onPreferenceChange}
                    onChange={(_, patch) => {
                      if (patch) onPreferenceChange?.(patch);
                    }}
                  />
                )}
              </div>
            )}
          </div>
        </div>
      )}
      {keyboardCursorVisible && (
        <div
          className="selection-cursor"
          style={{
            left: `${((state.cursor.x - desktop.x) / desktop.width) * 100}%`,
            top: `${((state.cursor.y - desktop.y) / desktop.height) * 100}%`,
          }}
          aria-hidden="true"
        >
          +
        </div>
      )}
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
