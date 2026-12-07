import {
  useCallback,
  useEffect,
  useMemo,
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
import {
  DEFAULT_MAGNIFIER_PREFERENCES,
  type ImageLayout,
  type MagnifierPreferences,
  type SelectionBorder,
  type ToolbarAlignment,
} from "./contracts";
import { colorFormats } from "./colorCard";
import {
  CAPTURE_TOOLBAR_LENGTH,
  annotationMenuOrder,
  captureAnnotationStart,
  captureOutputActionOrder,
  captureActions,
  selectionWhiteboardOptions,
  type CaptureAction,
} from "./captureActions";
import { AnnotationMenu } from "./AnnotationMenu";
import { IconButton } from "./IconButton";
import {
  aspectSelectionEnd,
  reducedAspect,
  resizeAspectSelection,
  selectionAspectPresets,
  validAspect,
} from "./selectionAspect";
import { SelectionGeometryDialog } from "./SelectionGeometryDialog";
import { selectionInputToNative } from "./selectionGeometryInput";
import type { GeometryPresetControls } from "./selectionGeometryPresets";
import {
  selectionMeasurement,
  selectionOverlaps,
  selectionRasterScale,
  selectionRasterSize,
  type SelectionDisplay,
  type SelectionMeasurementUnit,
} from "./selectionMeasurement";
import {
  SelectionMagnifier,
  defaultMagnifierGridSize,
  formatColor,
  magnifierDisplaySizes,
  magnifierGridSizes,
  magnifierMarkers,
  magnifierPixelScales,
  moveFrozenProbe,
  readFrozenPixel,
  type ColorFormat,
  type ColorTextFormat,
  type FrozenImage,
  type MagnifierDisplaySize,
  type MagnifierGridSize,
  type MagnifierMarker,
  type PixelColor,
} from "./SelectionMagnifier";
import {
  AnnotationToolbarButtons,
  CaptureToolbar,
  TextToolsPanel,
  nativeToolbarLength,
  projectToolbarRect,
  toolbarPanelRect,
} from "./CaptureToolbar";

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

function isMagnifierEditable(target: EventTarget | null) {
  return (
    target instanceof Element &&
    !!target.closest("input, textarea, select, [contenteditable]")
  );
}

interface Adjustment {
  pointer: Point;
  area: DesktopRect;
  edge?: string;
}

interface Props {
  desktop: DesktopRect;
  displays: SelectionDisplay[];
  windows?: DesktopRect[];
  initialCursor: Point;
  previousRegion?: DesktopRect;
  previousRegions?: DesktopRect[];
  initialRegion?: DesktopRect;
  initialRegionUnavailable?: boolean;
  refreshFailed?: boolean;
  refreshing?: boolean;
  historyPending?: boolean;
  historyFailed?: boolean;
  activeWindow?: DesktopRect;
  frozenImageAt?: (point: Point) => FrozenImage | undefined;
  pickerLowercaseHex?: boolean;
  magnifierPreferences?: Readonly<MagnifierPreferences>;
  onCopyColor?: (color: PixelColor, format: ColorTextFormat) => Promise<void>;
  detectElements?: (point: Point) => Promise<DesktopRect[]>;
  getToolbarLayout?: (area: DesktopRect) => Promise<ImageLayout>;
  snapshotScales?: (number | undefined)[];
  geometryPresets?: GeometryPresetControls;
  initialAspect?: string;
  onAspectChange?: (value: string) => void;
  toolbarLayoutReady?: boolean;
  toolbarAlignment?: ToolbarAlignment;
  scrollOnly?: boolean;
  onConfirm: (start: Point, end: Point, action?: CaptureAction) => void;
  onRefresh?: (area: DesktopRect | null) => void;
  onShowHistory?: (area: DesktopRect | null) => void;
  onCancel: () => void;
  error?: string;
  border?: SelectionBorder;
  annotationPreferences?: AnnotationPreferences;
  onPreferenceChange?: (patch: AnnotationPreferencePatch) => void;
  locked?: boolean;
  handoffAction?: CaptureAction;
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
    displays.some((display) => selectionOverlaps(selection, display))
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

function scrollSelectionUnavailable(
  area: DesktopRect | null,
  displays: DesktopRect[],
  physicalPixels: boolean,
) {
  if (
    !area ||
    area.width <= 0 ||
    area.height <= 0 ||
    !displays.some(
      (display) =>
        contains(display, area) &&
        contains(display, {
          x: area.x + area.width - 1,
          y: area.y + area.height - 1,
        }),
    )
  )
    return "请在同一块屏幕内框选";
  // Windows uses device pixels here. The backend checks physical crop height on macOS.
  if (physicalPixels && area.height < 32) return "选区高度至少为 32 个物理像素";
}

function whiteboardSizeUnavailable(
  size?: Pick<DesktopRect, "width" | "height">,
) {
  if (!size) return;
  if (size.width < 1 || size.height < 1) return "选区的白板输出尺寸过小。";
  if (size.width > 8192 || size.height > 8192)
    return "白板宽高各不能超过 8192 像素。请缩小选区。";
  if (size.width * size.height > 64_000_000)
    return "白板最多为 6400 万像素。请缩小选区。";
}

function sameRect(a: DesktopRect, b: DesktopRect) {
  return (
    a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height
  );
}

function fallbackToolbarLayout(
  area: DesktopRect,
  display: DesktopRect,
  scale: number,
  {
    showMenu,
    adjusting,
    scrollOnly = false,
    alignment,
  }: {
    showMenu?: boolean;
    adjusting: boolean;
    scrollOnly?: boolean;
    alignment: ToolbarAlignment;
  },
): ImageLayout {
  const width = Math.min(
    scrollOnly ? 196 : CAPTURE_TOOLBAR_LENGTH,
    display.width / scale,
  );
  const buttons =
    annotationMenuOrder.length + captureOutputActionOrder.length + 6;
  const buttonsPerRow = Math.max(1, Math.floor((width - 8) / 28));
  const barHeight = Math.min(
    (scrollOnly ? 36 : 28 * Math.ceil(buttons / buttonsPerRow) + 8) * scale,
    display.height,
  );
  const panelHeight = showMenu
    ? Math.min(64 * scale, display.height - barHeight)
    : 0;
  const totalHeight = barHeight + panelHeight;
  const gap = 6 * scale;
  const roomBelow = display.y + display.height - area.y - area.height;
  const roomAbove = area.y - display.y;
  const below = roomBelow >= totalHeight + gap;
  const above = !below && roomAbove >= totalHeight + gap;
  const inset = adjusting && !below && !above ? resizeEdgeWidth * scale : 0;
  const barWidth = width * scale;
  const insetX = Math.min(inset, Math.max(0, (display.width - barWidth) / 2));
  const alignLeft = alignment === "left";
  const anchorX = area.x - display.x;
  const barX = Math.max(
    insetX,
    Math.min(
      alignLeft ? anchorX + insetX : anchorX + area.width - barWidth - insetX,
      display.width - barWidth - insetX,
    ),
  );
  const panelWidth = Math.min(
    736 * scale,
    alignLeft ? display.width - barX : barX + barWidth,
  );
  const barY = below
    ? roomAbove + area.height + gap
    : above
      ? roomAbove - gap - barHeight
      : Math.min(Math.max(0, roomAbove) + inset, display.height - totalHeight);
  return {
    window: [display.x, display.y, display.width, display.height],
    image: [area.x - display.x, area.y - display.y, area.width, area.height],
    toolbar: [barX, barY, barWidth, barHeight],
    panel: [
      alignLeft ? barX : barX + barWidth - panelWidth,
      above ? barY - panelHeight : barY + barHeight,
      panelWidth,
      panelHeight,
    ],
    alignment,
  };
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
  previousRegion,
  previousRegions,
  initialRegion,
  initialRegionUnavailable = false,
  refreshFailed = false,
  refreshing = false,
  historyPending = false,
  historyFailed = false,
  activeWindow,
  frozenImageAt,
  pickerLowercaseHex = false,
  magnifierPreferences = DEFAULT_MAGNIFIER_PREFERENCES,
  onCopyColor,
  detectElements,
  getToolbarLayout,
  snapshotScales,
  geometryPresets,
  initialAspect = "",
  onAspectChange,
  toolbarLayoutReady = true,
  toolbarAlignment = "right",
  scrollOnly = false,
  onConfirm,
  onRefresh,
  onShowHistory,
  onCancel,
  error,
  border,
  annotationPreferences = DEFAULT_ANNOTATION_PREFERENCES,
  onPreferenceChange,
  locked = false,
  handoffAction,
  dimmed = false,
  pixelRatio,
}: Props) {
  const surface = useRef<HTMLDivElement>(null);
  const physicalPixels = pixelRatio !== undefined;
  const nativeMeasurementUnit = physicalPixels ? "px" : "logical";
  const [measurementUnit, setMeasurementUnit] =
    useState<SelectionMeasurementUnit>(nativeMeasurementUnit);
  const [textToolsOpen, setTextToolsOpen] = useState(false);
  const [aspectPreset, setAspectPreset] = useState(initialAspect);
  const aspect = scrollOnly ? undefined : validAspect(aspectPreset, desktop);
  const customAspect =
    aspect &&
    !selectionAspectPresets.some((ratio) => ratio.join(":") === aspectPreset);
  const [geometry, setGeometry] = useState<{
    initial: DesktopRect;
    display: DesktopRect;
  }>();
  const [magnifying, setMagnifying] = useState(
    () => magnifierPreferences.visibility === "automatic",
  );
  const [altMagnifying, setAltMagnifying] = useState(false);
  const canMagnify =
    magnifierPreferences.visibility !== "disabled" && !!frozenImageAt;
  const canTemporarilyMagnify = canMagnify && !locked && !dimmed && !geometry;
  if (altMagnifying && !canTemporarilyMagnify) setAltMagnifying(false);
  const latchedMagnifier = canMagnify && magnifying;
  const temporaryMagnifier =
    canTemporarilyMagnify && altMagnifying && !magnifying;
  const showMagnifier = latchedMagnifier || temporaryMagnifier;
  const [magnifierGridSize, setMagnifierGridSize] = useState<MagnifierGridSize>(
    magnifierPreferences.gridSize,
  );
  const [magnifierSize, setMagnifierSize] = useState<
    MagnifierDisplaySize | "custom"
  >(() => {
    if (magnifierPreferences.size === "custom") return "custom";
    return (
      magnifierDisplaySizes.find(
        ({ value }) => value === magnifierPreferences.size,
      ) ?? magnifierDisplaySizes[1]
    );
  });
  const [magnifierMarker, setMagnifierMarker] = useState<MagnifierMarker>(
    magnifierPreferences.marker,
  );
  const [magnifierGridLines, setMagnifierGridLines] = useState(
    magnifierPreferences.gridLines,
  );
  const [magnifierPixelScale, setMagnifierPixelScale] = useState(
    magnifierPreferences.pixelScale,
  );
  const [showMagnifierCoordinates, setShowMagnifierCoordinates] = useState(
    magnifierPreferences.showCoordinates,
  );
  const [magnifierUsageTips, setMagnifierUsageTips] = useState<
    boolean | undefined
  >(
    magnifierPreferences.usageTips === "automatic"
      ? undefined
      : magnifierPreferences.usageTips === "show",
  );
  const magnifierControls = useRef<HTMLDivElement>(null);
  const [guides, setGuides] = useState(false);
  const [colorFormat, setColorFormat] = useState<ColorFormat>("hex");
  const colorTextFormat: ColorTextFormat =
    colorFormat === "hex" && pickerLowercaseHex ? "hexLowercase" : colorFormat;
  const [colorFeedback, setColorFeedback] = useState<{
    text: string;
    format?: ColorTextFormat;
  }>();
  const [copyingColor, setCopyingColor] = useState(false);
  const copyPending = useRef(false);
  const clipboardCanvas = useRef<HTMLCanvasElement | null>(null);
  const recallRegions = useMemo(() => {
    if (scrollOnly) return [];
    const records = previousRegions?.length
      ? previousRegions
      : previousRegion
        ? [previousRegion]
        : [];
    return records.filter(
      (region) =>
        typeof selectionInputToNative(region, nativeMeasurementUnit, {
          desktop,
          displays,
          physicalPixels,
        }) !== "string" && containsPixels(region, displays),
    );
  }, [
    desktop,
    displays,
    nativeMeasurementUnit,
    physicalPixels,
    previousRegion,
    previousRegions,
    scrollOnly,
  ]);
  const recallHint =
    recallRegions.length > 1
      ? " · R 较早选区 · Shift+R 较新选区"
      : recallRegions.length === 1
        ? " · R 上次选区"
        : "";
  const recalledRegionIndex = useRef<number | undefined>(undefined);
  const [seededRegion] = useState(() => {
    if (!initialRegion || initialRegionUnavailable || scrollOnly) return;
    const region = selectionInputToNative(
      initialRegion,
      nativeMeasurementUnit,
      {
        desktop,
        displays,
        physicalPixels,
      },
    );
    if (typeof region !== "string" && containsPixels(region, displays))
      return region;
  });
  const [state, setState] = useState(() => ({
    cursor: seededRegion
      ? {
          x: seededRegion.x + seededRegion.width,
          y: seededRegion.y + seededRegion.height,
        }
      : clamp(initialCursor, desktop),
    probe: initialCursor,
    anchor: seededRegion ? { x: seededRegion.x, y: seededRegion.y } : null,
    dragging: false,
    adjusting: seededRegion !== undefined,
  }));
  const current = useRef(state);
  const canSwitchFrame = !locked && !dimmed && !geometry && !scrollOnly;
  const switchFrame = useCallback(
    (request?: (area: DesktopRect | null) => void) => {
      const { anchor, cursor, adjusting, dragging } = current.current;
      if (!canSwitchFrame || !request || dragging || (anchor && !adjusting))
        return;
      setAltMagnifying(false);
      request(adjusting && anchor ? rect(anchor, cursor) : null);
    },
    [canSwitchFrame],
  );
  useEffect(() => {
    if (!onRefresh && !onShowHistory) return;
    function onFrameKey(event: KeyboardEvent) {
      if (
        event.repeat ||
        event.isComposing ||
        event.altKey ||
        event.ctrlKey ||
        event.metaKey ||
        event.shiftKey
      )
        return;
      if (event.key === "F5") switchFrame(onRefresh);
      if (
        event.key === "," &&
        onShowHistory &&
        !event.defaultPrevented &&
        !(
          event.target instanceof HTMLElement &&
          event.target.closest("input, textarea, select, [contenteditable]")
        )
      ) {
        event.preventDefault();
        switchFrame(onShowHistory);
      }
    }
    window.addEventListener("keydown", onFrameKey, true);
    return () => window.removeEventListener("keydown", onFrameKey, true);
  }, [onRefresh, onShowHistory, switchFrame]);
  useEffect(() => {
    const hide = () => setAltMagnifying(false);
    const release = (event: KeyboardEvent) => {
      if (!event.altKey) hide();
    };
    const visibilityChanged = () => {
      if (document.hidden) hide();
    };
    window.addEventListener("keyup", release, true);
    window.addEventListener("blur", hide);
    document.addEventListener("visibilitychange", visibilityChanged);
    return () => {
      window.removeEventListener("keyup", release, true);
      window.removeEventListener("blur", hide);
      document.removeEventListener("visibilitychange", visibilityChanged);
    };
  }, []);
  const keyboardAnchor = useRef(false);
  const dragPointer = useRef<number | null>(null);
  const redrawing = useRef(false);
  const adjustment = useRef<Adjustment | null>(null);
  const pointerFrame = useRef<number | undefined>(undefined);
  const [keyboardCursor, setKeyboardCursor] = useState(false);
  const keyboardCursorVisible = keyboardCursor && !locked && !state.adjusting;
  const [skipWindows, setSkipWindows] = useState(false);
  const [nativeToolbar, setNativeToolbar] = useState<{
    area: DesktopRect;
    layout: ImageLayout | null;
  } | null>(null);
  const [elements, setElements] = useState<{
    point: Point;
    updated: number;
    window: DesktopRect | undefined;
    rectangles: DesktopRect[];
    index: number;
  } | null>(null);
  const queryInFlight = useRef(false);
  const [completedQueries, setCompletedQueries] = useState(0);
  const queryScope = useRef({ stale: false });
  const lastQuery = useRef(-Infinity);
  const cancelled = useRef(false);
  const pressedCandidate = useRef<DesktopRect | undefined>(undefined);
  const windowAt = useCallback(
    (point: Point) => windows.find((window) => contains(window, point)),
    [windows],
  );
  const currentWindow = windowAt(state.cursor);
  const canDetectElements =
    !scrollOnly && !locked && !dimmed && !skipWindows && !state.anchor;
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
    if (scrollOnly) return;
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
  const fixedEnd = (start: Point, end: Point) =>
    aspect ? aspectSelectionEnd(start, end, desktop, aspect) : end;
  const selection = state.anchor
    ? rect(
        state.anchor,
        state.adjusting ? state.cursor : fixedEnd(state.anchor, state.cursor),
      )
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
  function selectionOutputSize(area: DesktopRect) {
    if (physicalPixels) return area;
    const scale =
      snapshotScales && selectionRasterScale(area, displays, snapshotScales);
    return scale ? selectionRasterSize(area, scale) : undefined;
  }
  const outputSize =
    selection && valid && !scrollOnly
      ? selectionOutputSize(selection)
      : undefined;
  const canOfferWhiteboard =
    !scrollOnly &&
    toolbarLayoutReady &&
    valid &&
    state.adjusting &&
    !state.dragging &&
    !locked &&
    !dimmed;
  const whiteboardUnavailable = canOfferWhiteboard
    ? whiteboardSizeUnavailable(outputSize)
    : undefined;
  const selectionReadout =
    selection &&
    selectionMeasurement(selection, {
      physicalPixels,
      unit: valid ? measurementUnit : nativeMeasurementUnit,
      displays,
      outputSize,
    });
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
  const scrollCaptureUnavailable = scrollSelectionUnavailable(
    selection,
    displays,
    pixelRatio !== undefined,
  );
  const cssScale = pixelRatio ?? 1;
  const magnifiedImage =
    showMagnifier && !locked && !dimmed
      ? frozenImageAt?.(state.probe)
      : undefined;
  const handoffTool = handoffAction
    ? captureAnnotationStart(handoffAction, annotationPreferences)
    : undefined;
  const menu = handoffTool?.menu ?? annotationPreferences.defaultMenu;
  const showTextTools = textToolsOpen && !locked && !state.dragging;
  const menuPreferences = handoffTool?.preference
    ? { ...annotationPreferences, ...handoffTool.preference }
    : annotationPreferences;
  const matchingToolbar =
    selection && nativeToolbar && sameRect(selection, nativeToolbar.area)
      ? nativeToolbar
      : undefined;
  const nativeLayout = matchingToolbar?.layout;
  const canShowToolbar =
    !getToolbarLayout ||
    (state.adjusting && !state.dragging && matchingToolbar !== undefined);
  const toolbarLayout =
    !scrollOnly &&
    selection &&
    toolbarDisplay &&
    canShowToolbar &&
    (!locked || handoffAction) &&
    !dimmed
      ? (nativeLayout ??
        fallbackToolbarLayout(selection, toolbarDisplay, cssScale, {
          showMenu: menu !== "none" || state.adjusting,
          adjusting: state.adjusting,
          alignment: toolbarAlignment,
        }))
      : undefined;
  const scrollControlsLayout =
    scrollOnly &&
    toolbarLayoutReady &&
    selection &&
    toolbarDisplay &&
    state.adjusting &&
    !locked &&
    !dimmed
      ? fallbackToolbarLayout(selection, toolbarDisplay, cssScale, {
          adjusting: true,
          scrollOnly: true,
          alignment: toolbarAlignment,
        })
      : undefined;
  const pickerDisplay =
    toolbarLayout &&
    (displays.find((display) =>
      contains(display, {
        x:
          toolbarLayout.window[0] +
          toolbarLayout.toolbar[0] +
          toolbarLayout.toolbar[2] / 2,
        y:
          toolbarLayout.window[1] +
          toolbarLayout.toolbar[1] +
          toolbarLayout.toolbar[3] / 2,
      }),
    ) ??
      toolbarDisplay);
  const layoutStart = state.adjusting && !state.dragging ? state.anchor : null;
  const layoutEnd = layoutStart ? state.cursor : null;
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
      scrollOnly ||
      !getToolbarLayout ||
      !toolbarLayoutReady ||
      !layoutStart ||
      !layoutEnd ||
      !valid
    )
      return;
    let active = true;
    const area = rect(layoutStart, layoutEnd);
    void getToolbarLayout(area)
      .then((layout) => {
        if (active)
          setNativeToolbar({
            area,
            layout: layout?.window && layout.toolbar ? layout : null,
          });
      })
      .catch(() => {
        if (active) setNativeToolbar({ area, layout: null });
      });
    return () => {
      active = false;
    };
  }, [
    getToolbarLayout,
    layoutStart,
    layoutEnd,
    scrollOnly,
    toolbarLayoutReady,
    valid,
  ]);

  // A new target or selection mode invalidates the query. Motion within the
  // same window can still use an in-flight result that covers the latest point.
  useEffect(() => {
    const scope = { stale: false };
    queryScope.current = scope;
    return () => {
      scope.stale = true;
    };
  }, [canDetectElements, currentWindow, detectElements, displays, windowAt]);

  useEffect(() => {
    if (
      !canDetectElements ||
      !detectElements ||
      !currentWindow ||
      queryInFlight.current ||
      (elements?.window === currentWindow &&
        elements?.point.x === state.cursor.x &&
        elements.point.y === state.cursor.y)
    )
      return;
    const scope = queryScope.current;
    const detector = detectElements;
    async function query() {
      const point = current.current.cursor;
      if (
        scope.stale ||
        cancelled.current ||
        queryInFlight.current ||
        current.current.anchor ||
        windowAt(point) !== currentWindow
      )
        return;
      queryInFlight.current = true;
      lastQuery.current = performance.now();
      let rectangles: DesktopRect[];
      try {
        rectangles = await detector(point);
      } catch {
        rectangles = [];
      } finally {
        queryInFlight.current = false;
        // Re-arm the timer for any pointer motion while this request was pending.
        setCompletedQueries((count) => count + 1);
      }
      const latest = current.current.cursor;
      if (
        scope.stale ||
        cancelled.current ||
        current.current.anchor ||
        windowAt(latest) !== currentWindow
      )
        return;
      const validRectangles = rectangles.filter(
        (rect) => containsPixels(rect, displays) && contains(rect, point),
      );
      if (
        (point.x !== latest.x || point.y !== latest.y) &&
        (!validRectangles[0] || !contains(validRectangles[0], latest))
      )
        return;
      const updated = performance.now();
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
          updated,
          window: currentWindow,
          rectangles: validRectangles,
          index: Math.max(0, index),
        };
      });
    }
    const timer = setTimeout(
      () => void query(),
      Math.max(
        0,
        64 - (performance.now() - lastQuery.current),
        reuseElements ? 160 - (performance.now() - currentElements.updated) : 0,
      ),
    );
    return () => clearTimeout(timer);
  }, [
    canDetectElements,
    completedQueries,
    detectElements,
    displays,
    state.cursor.x,
    state.cursor.y,
    currentWindow,
    reuseElements,
    currentElements,
    elements,
    windowAt,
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

  function rememberSelection(next: typeof state) {
    const previous = current.current;
    if (
      recalledRegionIndex.current !== undefined &&
      (!next.adjusting ||
        !next.anchor ||
        !previous.anchor ||
        !sameRect(
          rect(previous.anchor, previous.cursor),
          rect(next.anchor, next.cursor),
        ))
    ) {
      recalledRegionIndex.current = undefined;
    }
    current.current = next;
  }

  function update(next: typeof state) {
    if (pointerFrame.current !== undefined) {
      cancelAnimationFrame(pointerFrame.current);
      pointerFrame.current = undefined;
    }
    rememberSelection(next);
    setState(next);
  }

  function cancel() {
    setAltMagnifying(false);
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
    update({
      ...current.current,
      anchor: start,
      cursor: end,
      dragging: false,
      adjusting: true,
    });
    return true;
  }

  function recallRegion(newer: boolean) {
    const lastIndex = recalledRegionIndex.current;
    const count = recallRegions.length;
    const index =
      lastIndex === undefined
        ? 0
        : (lastIndex + (newer ? -1 : 1) + count) % count;
    if (selectCandidate(recallRegions[index]))
      recalledRegionIndex.current = index;
  }

  function selectActiveWindow() {
    if (!selectCandidate(activeWindow)) return;
    setTextToolsOpen(false);
    surface.current?.focus({ preventScroll: true });
  }

  function resizeArea(area: DesktopRect, direction: Point, shrink: boolean) {
    if (aspect) {
      const edge = direction.x
        ? direction.x < 0
          ? "w"
          : "e"
        : direction.y < 0
          ? "n"
          : "s";
      selectCandidate(
        resizeAspectSelection(
          area,
          area,
          desktop,
          edge,
          aspect,
          shrink ? -1 : 1,
        ),
      );
      return;
    }
    const axis = direction.x ? "x" : "y";
    const size = direction.x ? "width" : "height";
    const nearEdge = direction[axis] < 0;
    const delta = shrink ? -1 : 1;
    const resized = { ...area, [size]: area[size] + delta };
    if (nearEdge) resized[axis] -= delta;
    if (
      resized.x >= desktop.x &&
      resized.y >= desktop.y &&
      resized.x + resized.width <= desktop.x + desktop.width &&
      resized.y + resized.height <= desktop.y + desktop.height &&
      containsPixels(resized, displays)
    )
      selectCandidate(resized);
  }

  async function copyColor() {
    if (!onCopyColor || copyPending.current) return;
    const point = current.current.probe;
    const source = frozenImageAt?.(point);
    if (!source) return;
    if (!clipboardCanvas.current) {
      clipboardCanvas.current = document.createElement("canvas");
      clipboardCanvas.current.width = defaultMagnifierGridSize;
      clipboardCanvas.current.height = defaultMagnifierGridSize;
    }
    const color = readFrozenPixel(clipboardCanvas.current, source, point);
    if (!color) return;
    copyPending.current = true;
    setCopyingColor(true);
    try {
      await onCopyColor(color, colorTextFormat);
      setColorFeedback({
        text: `已复制 ${formatColor(color, colorTextFormat)}`,
        format: colorTextFormat,
      });
    } catch (cause) {
      setColorFeedback({ text: String(cause) });
    } finally {
      copyPending.current = false;
      setCopyingColor(false);
    }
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
    const proposed = rect(start, end);
    const resized = aspect
      ? sameRect(area, proposed)
        ? area
        : resizeAspectSelection(area, proposed, desktop, edge, aspect)
      : proposed;
    return resized && containsPixels(resized, displays)
      ? {
          ...current.current,
          anchor: { x: resized.x, y: resized.y },
          cursor: {
            x: resized.x + resized.width,
            y: resized.y + resized.height,
          },
        }
      : current.current;
  }

  function confirm(action?: CaptureAction) {
    const { anchor, cursor, adjusting, dragging } = current.current;
    if (!locked && adjusting && !dragging && anchor) {
      if (action === "whiteboard" || action === "transparentWhiteboard") {
        const area = rect(anchor, cursor);
        if (
          scrollOnly ||
          !toolbarLayoutReady ||
          dimmed ||
          !containsPixels(area, displays) ||
          whiteboardSizeUnavailable(selectionOutputSize(area))
        )
          return;
      }
      if (
        scrollOnly &&
        (!toolbarLayoutReady ||
          scrollSelectionUnavailable(
            rect(anchor, cursor),
            displays,
            pixelRatio !== undefined,
          ))
      )
        return;
      setAltMagnifying(false);
      setTextToolsOpen(false);
      surface.current?.focus();
      if (scrollOnly || action)
        onConfirm(anchor, cursor, scrollOnly ? "scroll" : action);
      else onConfirm(anchor, cursor);
    }
  }

  function selectedArea() {
    const { adjusting, anchor, cursor } = current.current;
    return adjusting && anchor ? rect(anchor, cursor) : undefined;
  }

  function chooseAspect(value: string) {
    const area = selectedArea();
    const next =
      value === "current" && area
        ? reducedAspect(area.width, area.height)
        : value;
    setAspectPreset(next);
    onAspectChange?.(next);
  }

  function probeDisplay() {
    return (
      displays
        .slice()
        .reverse()
        .find((bounds) => contains(bounds, current.current.probe)) ??
      helpDisplay
    );
  }

  function selectFullScreen() {
    const display = probeDisplay();
    const selected = selectedArea();
    selectCandidate(
      selected && sameRect(selected, display) ? desktop : display,
    );
  }

  function openGeometry() {
    const display = probeDisplay();
    setTextToolsOpen(false);
    surface.current?.focus({ preventScroll: true });
    setGeometry({ initial: selectedArea() ?? display, display });
  }

  function toggleMagnifier() {
    setAltMagnifying(false);
    setMagnifying((open) => !open);
    setColorFeedback(undefined);
    update(current.current);
    surface.current?.focus({ preventScroll: true });
  }

  function reselect() {
    setAltMagnifying(false);
    setTextToolsOpen(false);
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

  const overlay = (
    <div
      ref={surface}
      className="selection-overlay"
      tabIndex={0}
      role="dialog"
      aria-modal="true"
      aria-label={scrollOnly ? "滚动截图区域选择" : "截图区域选择"}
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
      onFocusCapture={(event) => {
        if (isMagnifierEditable(event.target)) setAltMagnifying(false);
      }}
      onPointerDown={(event) => {
        if (locked || event.button !== 0 || current.current.dragging) return;
        setAltMagnifying(false);
        setTextToolsOpen(false);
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
            update({ ...active, probe: rawPoint, dragging: true });
            return;
          }
        }
        pressedCandidate.current =
          event.altKey || skipWindows ? undefined : candidateAt(point);
        setElements(null);
        update({
          ...active,
          cursor: point,
          probe: rawPoint,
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
        const rawPoint = fromPointer(event);
        const preserveSelection =
          !active.dragging &&
          active.anchor &&
          (active.adjusting || !keyboardAnchor.current);
        if (!preserveSelection) skipDetection(event.altKey);
        const point = clamp(rawPoint, desktop);
        const origin = adjustment.current;
        const next = origin
          ? adjustArea(origin, point)
          : preserveSelection
            ? active
            : { ...active, cursor: point };
        rememberSelection({ ...next, probe: rawPoint });
        if (preserveSelection && !showMagnifier && !guides) return;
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
        const rawPoint = fromPointer(event);
        const end = clamp(rawPoint, desktop);
        const origin = adjustment.current;
        adjustment.current = null;
        if (origin) {
          update({
            ...adjustArea(origin, end),
            probe: rawPoint,
            dragging: false,
          });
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
        const cursor = fixedEnd(start, end);
        const adjusting = containsPixels(rect(start, cursor), displays);
        update({
          ...current.current,
          cursor,
          probe: rawPoint,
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
          !scrollOnly &&
          !event.ctrlKey &&
          !event.metaKey &&
          !event.altKey &&
          event.deltaY !== 0
        )
          changeLevel(event.deltaY < 0 ? 1 : -1);
      }}
      onContextMenu={(event) => {
        if (
          locked ||
          event.defaultPrevented ||
          (event.target instanceof Element &&
            event.target.closest(
              ".selection-toolbar, .selection-scroll-controls, .selection-adjustments",
            ))
        )
          return;
        event.preventDefault();
        if (current.current.adjusting && !current.current.dragging) reselect();
        else cancel();
      }}
      onKeyUp={(event) => skipDetection(event.altKey)}
      onKeyDown={(event) => {
        const composing =
          event.nativeEvent.isComposing || event.nativeEvent.keyCode === 229;
        const optionOnly =
          event.altKey &&
          !event.ctrlKey &&
          !event.metaKey &&
          !event.shiftKey &&
          !event.getModifierState("AltGraph") &&
          !composing &&
          !isMagnifierEditable(event.target);
        if (altMagnifying && (!optionOnly || event.key === "Tab"))
          setAltMagnifying(false);
        if (
          event.defaultPrevented ||
          composing ||
          locked ||
          (current.current.dragging && event.key !== "Escape")
        )
          return;
        const plain = !event.altKey && !event.ctrlKey && !event.metaKey;
        const key = event.key.toLowerCase();
        const magnifierColorShortcut =
          latchedMagnifier &&
          plain &&
          !event.shiftKey &&
          (key === "h" || key === "c");
        const temporaryCopy =
          temporaryMagnifier &&
          optionOnly &&
          (key === "c" || event.code === "KeyC");
        if (
          event.key !== "Escape" &&
          (event.target instanceof HTMLSelectElement ||
            event.target instanceof HTMLInputElement) &&
          !(
            magnifierColorShortcut &&
            magnifierControls.current?.contains(event.target)
          )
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
        const command = (event.ctrlKey || event.metaKey) && !event.altKey;
        const step = event.shiftKey ? 10 : 1;
        const delta: Record<string, Point> = {
          ArrowLeft: { x: -step, y: 0 },
          ArrowRight: { x: step, y: 0 },
          ArrowUp: { x: 0, y: -step },
          ArrowDown: { x: 0, y: step },
        };
        const move = delta[event.key];
        if (
          canTemporarilyMagnify &&
          !latchedMagnifier &&
          optionOnly &&
          (event.key === "Alt" ||
            event.code === "AltLeft" ||
            event.code === "AltRight")
        ) {
          event.preventDefault();
          if (!event.repeat && !altMagnifying) {
            setAltMagnifying(true);
            setColorFeedback(undefined);
            update(current.current);
          }
        } else if (!scrollOnly && command && key === "a" && !event.shiftKey) {
          event.preventDefault();
          if (!event.repeat) selectFullScreen();
        } else if (
          !scrollOnly &&
          plain &&
          key === "w" &&
          !event.shiftKey &&
          activeWindow
        ) {
          event.preventDefault();
          if (!event.repeat) selectActiveWindow();
        } else if (
          plain &&
          key === "r" &&
          recallRegions.length &&
          !isMagnifierEditable(event.target) &&
          !event.getModifierState("AltGraph")
        ) {
          event.preventDefault();
          if (!event.repeat) recallRegion(event.shiftKey);
        } else if (!scrollOnly && plain && key === "d" && !event.shiftKey) {
          event.preventDefault();
          if (!event.repeat) openGeometry();
        } else if (
          !scrollOnly &&
          command &&
          !event.shiftKey &&
          (key === "t" || key === "s")
        ) {
          event.preventDefault();
          if (!event.repeat) confirm(key === "t" ? "pin" : "save");
        } else if (plain && !event.shiftKey && key === "m" && canMagnify) {
          event.preventDefault();
          if (!event.repeat) toggleMagnifier();
        } else if (plain && !event.shiftKey && key === "g") {
          event.preventDefault();
          if (!event.repeat) {
            setGuides((visible) => !visible);
            update(current.current);
          }
        } else if (magnifierColorShortcut || temporaryCopy) {
          event.preventDefault();
          if (event.repeat) return;
          if (!temporaryCopy && key === "h") {
            setColorFormat((format) => (format === "hex" ? "rgb" : "hex"));
            setColorFeedback(undefined);
          } else {
            void copyColor();
          }
        } else if (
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
          if (
            event.altKey &&
            !event.ctrlKey &&
            !event.metaKey &&
            (latchedMagnifier || (temporaryMagnifier && optionOnly))
          ) {
            const image = frozenImageAt?.(active.probe);
            if (image) {
              update({
                ...active,
                probe: moveFrozenProbe(image, active.probe, {
                  x: Math.sign(move.x),
                  y: Math.sign(move.y),
                }),
              });
            }
            return;
          }
          if (active.adjusting && active.anchor) {
            const area = rect(active.anchor, active.cursor);
            if (command) resizeArea(area, move, event.shiftKey);
            else update(moveArea(area, move, true));
            return;
          }
          setKeyboardCursor(true);
          const cursor = clamp(
            {
              x: active.cursor.x + move.x,
              y: active.cursor.y + move.y,
            },
            desktop,
          );
          update({
            ...active,
            cursor,
            probe: cursor,
          });
        } else if (event.key === " " && !current.current.anchor) {
          event.preventDefault();
          keyboardAnchor.current = true;
          setKeyboardCursor(true);
          update({ ...current.current, anchor: current.current.cursor });
        } else if (event.key === "Escape") {
          event.preventDefault();
          if (showTextTools) {
            setTextToolsOpen(false);
            surface.current
              ?.querySelector<HTMLButtonElement>(".text-tools-trigger")
              ?.focus({ preventScroll: true });
          } else cancel();
        } else if (event.key === "Enter" && current.current.adjusting) {
          event.preventDefault();
          confirm();
        } else if (
          event.key === "Enter" &&
          !scrollOnly &&
          !current.current.anchor &&
          !skipWindows &&
          !event.altKey
        ) {
          event.preventDefault();
          selectCandidate(candidateAt(current.current.cursor));
        } else if (event.key === "Enter" && current.current.anchor) {
          event.preventDefault();
          const active = current.current;
          const start = active.anchor!;
          const cursor = fixedEnd(start, active.cursor);
          if (containsPixels(rect(start, cursor), displays)) {
            update({ ...active, cursor, adjusting: true, dragging: false });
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
      {guides && !locked && !dimmed && (
        <div
          className="selection-guides"
          aria-hidden="true"
          style={
            {
              "--guide-x": `${((state.probe.x - desktop.x) / desktop.width) * 100}%`,
              "--guide-y": `${((state.probe.y - desktop.y) / desktop.height) * 100}%`,
            } as CSSProperties
          }
        />
      )}
      <div
        id="selection-help"
        hidden={locked}
        className="selection-help"
        style={{
          left: `calc(${helpLeft} + 16px)`,
          top: `calc(${helpTop} + 16px)`,
          maxWidth: `calc(${(helpDisplay.width / desktop.width) * 100}% - 32px)`,
          maxHeight: `calc(${(helpDisplay.height / desktop.height) * 100}% - 32px)`,
        }}
      >
        <div className="selection-help-copy">
          <div className="selection-help-guidance">
            {scrollOnly
              ? state.adjusting
                ? "拖动边缘调整大小，拖动框内或按方向键移动选区。Enter 开始滚动截图，Esc 取消。"
                : "在同一块屏幕内拖动框选要滚动的内容。也可用方向键定位，按空格设起点，再按 Enter 确认选区。Esc 取消。"
              : state.adjusting
                ? "拖动边缘或四角调整大小，拖动框内或用方向键移动选区，拖动框外重选。Enter 完成截图，Esc 取消。"
                : detectElements
                  ? "拖动框选，或单击选中元素/窗口。滚轮或 1/2 切换层级，Alt 跳过识别。方向键移动，Shift 加速，空格设起点，Enter 选中，Esc 取消。"
                  : "拖动框选，或单击选中窗口。Alt 跳过识别。方向键移动，Shift 加速，空格设起点，Enter 选中，Esc 取消。"}
            {!scrollOnly && !state.adjusting && (
              <div>Ctrl/⌘+A 选屏 · D 精确选区{recallHint} · G 参考线</div>
            )}
            {!scrollOnly && state.adjusting && (
              <div>
                Ctrl/⌘+方向键扩边；加 Shift 缩边。Ctrl/⌘+S 保存 · Ctrl/⌘+T 贴图
                {recallHint} · G 参考线
              </div>
            )}
          </div>
          {scrollOnly && state.adjusting && scrollCaptureUnavailable && (
            <p className="selection-error">{scrollCaptureUnavailable}</p>
          )}
          {whiteboardUnavailable && (
            <p className="selection-error">{whiteboardUnavailable}</p>
          )}
          {error && (
            <p className="selection-error" role="alert">
              {error}
            </p>
          )}
          {!scrollOnly &&
            (initialRegionUnavailable || (initialRegion && !seededRegion)) && (
              <p className="selection-error" role="alert">
                自定义选区不适用于当前屏幕布局，请重新框选。
              </p>
            )}
          {refreshFailed && (
            <p className="selection-error" role="alert">
              未能刷新冻结画面，已保留上次画面。
            </p>
          )}
          {historyFailed && (
            <p className="selection-error" role="alert">
              未能打开上次截图，已保留当前画面。
            </p>
          )}
        </div>
        {!state.dragging &&
          !locked &&
          (!scrollOnly || !scrollControlsLayout) && (
            <div
              className="selection-adjustments"
              role="group"
              aria-label="调整选区"
              onPointerDown={(event) => event.stopPropagation()}
              onPointerMove={(event) => event.stopPropagation()}
              onWheel={(event) => event.stopPropagation()}
            >
              {!scrollOnly && (
                <button type="button" onClick={openGeometry} title="D">
                  精确选区
                </button>
              )}
              {onRefresh && (
                <button
                  type="button"
                  onClick={() => switchFrame(onRefresh)}
                  disabled={
                    !canSwitchFrame || (!!state.anchor && !state.adjusting)
                  }
                  aria-keyshortcuts="F5"
                  title="F5"
                >
                  刷新画面
                </button>
              )}
              {onShowHistory && (
                <button
                  type="button"
                  onClick={() => switchFrame(onShowHistory)}
                  disabled={
                    !canSwitchFrame || (!!state.anchor && !state.adjusting)
                  }
                  aria-keyshortcuts=","
                  title=","
                >
                  回放上次截图
                </button>
              )}
              {!scrollOnly && (
                <label className="selection-aspect">
                  框选比例
                  <select
                    value={aspect ? aspectPreset : ""}
                    onChange={(event) => chooseAspect(event.target.value)}
                    title="用于手动框选及调整大小，按像素或逻辑点取整。窗口、整屏和精确坐标沿用指定尺寸。"
                  >
                    <option value="">自由</option>
                    {customAspect && <option>{aspectPreset}</option>}
                    {selectionAspectPresets.map((ratio) => (
                      <option
                        key={ratio.join(":")}
                        disabled={
                          ratio[0] > desktop.width || ratio[1] > desktop.height
                        }
                      >
                        {ratio.join(":")}
                      </option>
                    ))}
                    <option value="current" disabled={!state.adjusting}>
                      锁定当前选区
                    </option>
                  </select>
                </label>
              )}
              {!scrollOnly && (
                <label
                  className="selection-measurement-unit"
                  onPointerMove={(event) => event.stopPropagation()}
                  onWheel={(event) => event.stopPropagation()}
                >
                  选区尺寸单位
                  <select
                    value={measurementUnit}
                    onChange={(event) =>
                      setMeasurementUnit(
                        event.target.value === "px" ? "px" : "logical",
                      )
                    }
                  >
                    <option value="px">px（像素）</option>
                    <option value="logical">
                      {physicalPixels ? "DIP（逻辑像素）" : "pt（逻辑点）"}
                    </option>
                  </select>
                </label>
              )}
              {!scrollOnly && activeWindow && (
                <button
                  type="button"
                  onClick={selectActiveWindow}
                  aria-keyshortcuts="W"
                  title="W"
                >
                  活动窗口
                </button>
              )}
              {canMagnify && (
                <button
                  type="button"
                  onClick={toggleMagnifier}
                  aria-pressed={latchedMagnifier}
                  aria-keyshortcuts="M"
                  title="M"
                >
                  像素放大镜
                </button>
              )}
              {latchedMagnifier && (
                <div
                  className="selection-magnifier-controls"
                  role="group"
                  aria-label="放大镜显示设置"
                  ref={magnifierControls}
                  onPointerMove={(event) => event.stopPropagation()}
                  onWheel={(event) => event.stopPropagation()}
                >
                  <label className="selection-magnifier-grid">
                    放大镜网格
                    <select
                      value={magnifierGridSize}
                      onChange={(event) => {
                        const size = magnifierGridSizes.find(
                          (preset) => preset === Number(event.target.value),
                        );
                        if (size !== undefined) setMagnifierGridSize(size);
                      }}
                    >
                      {magnifierGridSizes.map((size) => (
                        <option key={size} value={size}>
                          {size} × {size}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label>
                    放大镜大小
                    <select
                      value={
                        magnifierSize === "custom"
                          ? magnifierSize
                          : magnifierSize.value
                      }
                      onChange={(event) => {
                        if (event.target.value === "custom") {
                          setMagnifierSize("custom");
                          return;
                        }
                        const size = magnifierDisplaySizes.find(
                          (preset) => preset.value === event.target.value,
                        );
                        if (size) setMagnifierSize(size);
                      }}
                    >
                      {magnifierDisplaySizes.map(({ value, label }) => (
                        <option key={value} value={value}>
                          {label}
                        </option>
                      ))}
                      <option value="custom">自定义</option>
                    </select>
                  </label>
                  {magnifierSize === "custom" && (
                    <label>
                      每格显示像素
                      <select
                        value={magnifierPixelScale}
                        onChange={(event) => {
                          const scale = Number(event.target.value);
                          if (magnifierPixelScales.includes(scale))
                            setMagnifierPixelScale(scale);
                        }}
                      >
                        {magnifierPixelScales.map((scale) => (
                          <option key={scale} value={scale}>
                            {scale}
                          </option>
                        ))}
                      </select>
                    </label>
                  )}
                  <label>
                    中心标记
                    <select
                      value={magnifierMarker}
                      onChange={(event) => {
                        const item = magnifierMarkers.find(
                          ([marker]) => marker === event.target.value,
                        );
                        if (item) setMagnifierMarker(item[0]);
                      }}
                    >
                      {magnifierMarkers.map(([value, label]) => (
                        <option key={value} value={value}>
                          {label}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="selection-magnifier-format">
                    颜色格式
                    <select
                      aria-label="放大镜颜色格式"
                      value={colorFormat}
                      onKeyDown={(event) => {
                        if (event.key !== "Escape") event.stopPropagation();
                      }}
                      onKeyUp={(event) => {
                        if (event.altKey) event.stopPropagation();
                      }}
                      onChange={(event) => {
                        const format = colorFormats.find(
                          (value) => value === event.currentTarget.value,
                        );
                        if (!format) return;
                        setColorFormat(format);
                        setColorFeedback(undefined);
                      }}
                    >
                      {colorFormats.map((format) => (
                        <option key={format} value={format}>
                          {format.toUpperCase()}
                        </option>
                      ))}
                    </select>
                  </label>
                  {onCopyColor && (
                    <button
                      type="button"
                      aria-keyshortcuts="C"
                      disabled={!magnifiedImage}
                      aria-disabled={copyingColor || undefined}
                      onClick={() => void copyColor()}
                    >
                      复制颜色
                    </button>
                  )}
                  <label>
                    <input
                      type="checkbox"
                      checked={magnifierGridLines}
                      onChange={(event) =>
                        setMagnifierGridLines(event.target.checked)
                      }
                    />
                    显示网格线
                  </label>
                  <label>
                    <input
                      type="checkbox"
                      checked={showMagnifierCoordinates}
                      onChange={(event) =>
                        setShowMagnifierCoordinates(event.target.checked)
                      }
                    />
                    显示屏幕坐标
                  </label>
                  <label title="屏幕空间不足时自动隐藏提示">
                    <input
                      type="checkbox"
                      checked={
                        magnifierUsageTips ??
                        (magnifierSize === "custom" ||
                          magnifierSize.value !== "compact")
                      }
                      onChange={(event) =>
                        setMagnifierUsageTips(event.target.checked)
                      }
                    />
                    显示用法提示
                  </label>
                </div>
              )}
              {canOfferWhiteboard &&
                selectionWhiteboardOptions.map(([action, label]) => (
                  <button
                    key={action}
                    type="button"
                    disabled={!!whiteboardUnavailable}
                    aria-description={whiteboardUnavailable}
                    onClick={() => confirm(action)}
                  >
                    {label}
                  </button>
                ))}
              {state.adjusting && (
                <button type="button" aria-label="重选" onClick={reselect}>
                  重选
                </button>
              )}
              {(state.adjusting || scrollOnly) && (
                <button type="button" aria-label="取消" onClick={cancel}>
                  取消
                </button>
              )}
            </div>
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
      {scrollControlsLayout && (
        <div
          className="selection-scroll-controls"
          role="group"
          aria-label="滚动截图选区操作"
          style={projectToolbarRect(
            scrollControlsLayout,
            scrollControlsLayout.toolbar,
            [desktop.x, desktop.y],
            cssScale,
          )}
          onPointerDown={(event) => event.stopPropagation()}
        >
          <button
            type="button"
            className="primary"
            disabled={!!scrollCaptureUnavailable}
            aria-description={scrollCaptureUnavailable}
            onClick={() => confirm()}
          >
            开始滚动截图
          </button>
          <button type="button" onClick={reselect}>
            重选
          </button>
          <button type="button" onClick={cancel}>
            取消
          </button>
        </div>
      )}
      {toolbarLayout && (
        <div
          className="selection-toolbar"
          data-fallback={!nativeLayout}
          inert={locked}
          onPointerDown={(event) => event.stopPropagation()}
          onKeyDownCapture={(event) => {
            if (
              event.key !== "Enter" ||
              event.defaultPrevented ||
              event.nativeEvent.isComposing ||
              // WebKit can clear isComposing on the IME confirmation key.
              event.nativeEvent.keyCode === 229 ||
              !(event.target instanceof HTMLInputElement) ||
              event.target.closest(".annotation-color-picker")
            )
              return;
            event.preventDefault();
            event.stopPropagation();
            if (!event.repeat) surface.current?.focus({ preventScroll: true });
          }}
        >
          <div
            className={`image-controls ${toolbarLayout.vertical ? "vertical" : "horizontal"}`}
            data-side={
              toolbarLayout.vertical
                ? toolbarLayout.toolbar[0] < toolbarLayout.image[0]
                  ? "left"
                  : "right"
                : undefined
            }
            style={projectToolbarRect(
              toolbarLayout,
              toolbarLayout.toolbar,
              [desktop.x, desktop.y],
              cssScale,
            )}
          >
            <CaptureToolbar
              annotationControls={
                <div className="annotation-primary">
                  <AnnotationToolbarButtons
                    expanded={showTextTools ? "none" : menu}
                    pressed={handoffTool?.menu}
                    shape={menuPreferences.shape}
                    disabled={state.dragging}
                    onPick={confirm}
                    onMove={() => {
                      setTextToolsOpen(false);
                      surface.current?.focus({ preventScroll: true });
                    }}
                  />
                </div>
              }
              extraOutputControls={
                <IconButton
                  {...captureActions.scroll}
                  disabled={state.dragging || !!scrollCaptureUnavailable}
                  aria-description={scrollCaptureUnavailable}
                  title={scrollCaptureUnavailable}
                  onClick={() => confirm("scroll")}
                />
              }
              availableLength={nativeToolbarLength(toolbarLayout)}
              vertical={toolbarLayout.vertical}
              onOutput={confirm}
              onToggleTextTools={() => setTextToolsOpen((open) => !open)}
              textToolsOpen={showTextTools}
              onComplete={() => confirm()}
              disabled={state.dragging}
            />
          </div>
          <div
            className="image-options"
            data-alignment={toolbarLayout.alignment ?? toolbarAlignment}
            data-orientation={
              toolbarLayout.vertical ? "vertical" : "horizontal"
            }
            data-placement={
              toolbarLayout.vertical
                ? toolbarLayout.panel &&
                  toolbarLayout.panel[0] < toolbarLayout.toolbar[0]
                  ? "left"
                  : "right"
                : toolbarLayout.panel &&
                    toolbarLayout.panel[1] < toolbarLayout.toolbar[1]
                  ? "above"
                  : "below"
            }
            style={projectToolbarRect(
              toolbarLayout,
              toolbarPanelRect(toolbarLayout),
              [desktop.x, desktop.y],
              cssScale,
            )}
          >
            {showTextTools ? (
              <TextToolsPanel onPick={confirm} />
            ) : (
              <div className="annotation-settings-host">
                <AnnotationMenu
                  menu={menu}
                  preferences={menuPreferences}
                  shape={
                    handoffTool?.tool === "eraser"
                      ? "eraser"
                      : menuPreferences.shape
                  }
                  effect={handoffTool?.tool === "blur" ? "blur" : undefined}
                  disabled={state.dragging}
                  colorPickerBounds={
                    pickerDisplay && {
                      left: (pickerDisplay.x - desktop.x) / cssScale,
                      top: (pickerDisplay.y - desktop.y) / cssScale,
                      width: pickerDisplay.width / cssScale,
                      height: pickerDisplay.height / cssScale,
                    }
                  }
                  onPick={(option) => confirm(option.action)}
                  onPaletteOrderChange={
                    onPreferenceChange &&
                    ((paletteOrder) => onPreferenceChange({ paletteOrder }))
                  }
                  onPenWidthsChange={
                    onPreferenceChange &&
                    ((penWidths) => onPreferenceChange({ penWidths }))
                  }
                  onStyleChange={
                    onPreferenceChange &&
                    ((_, patch) => {
                      if (patch) onPreferenceChange(patch);
                    })
                  }
                />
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
      {magnifiedImage && (
        <SelectionMagnifier
          image={magnifiedImage}
          desktop={desktop}
          point={state.probe}
          format={colorTextFormat}
          gridSize={magnifierGridSize}
          displaySize={
            magnifierSize === "custom"
              ? { value: "custom", pixelScale: magnifierPixelScale }
              : magnifierSize
          }
          marker={magnifierMarker}
          gridLines={magnifierGridLines}
          showCoordinates={showMagnifierCoordinates}
          usageTips={magnifierUsageTips}
          temporary={temporaryMagnifier}
          physicalPixels={physicalPixels}
          displayScale={cssScale}
          copyFeedback={colorFeedback?.text ?? ""}
          copyFeedbackFormat={colorFeedback?.format}
        />
      )}
      <div
        className="selection-status"
        hidden={locked && !refreshing && !historyPending}
        role="status"
        aria-live="polite"
        style={{
          left: `calc(${helpLeft} + 16px)`,
          bottom: `calc(${helpBottom} + 16px)`,
        }}
      >
        {refreshing
          ? "正在刷新冻结画面…"
          : historyPending
            ? "正在载入上次截图…"
            : selectionReadout
              ? `${selectionReadout}${valid ? "" : "，无法确认"}`
              : `光标 ${state.cursor.x}, ${state.cursor.y}`}
        {!refreshing &&
        !historyPending &&
        !state.anchor &&
        !skipWindows &&
        currentElements &&
        currentElements.rectangles.length > 1
          ? `；层级 ${currentElements.index + 1}/${currentElements.rectangles.length}`
          : ""}
      </div>
    </div>
  );
  return (
    <>
      {overlay}
      {geometry && !locked && !dimmed && (
        <SelectionGeometryDialog
          {...geometry}
          desktop={desktop}
          physicalPixels={physicalPixels}
          displays={displays}
          snapshotScales={snapshotScales}
          presets={geometryPresets}
          onApply={(area) => {
            if (!selectCandidate(area)) return false;
            setGeometry(undefined);
            return true;
          }}
          onDismiss={() => setGeometry(undefined)}
        />
      )}
    </>
  );
}
