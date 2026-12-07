import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type CSSProperties,
  type PointerEvent,
} from "react";
import { flushSync } from "react-dom";
import { IconButton } from "./IconButton";
import {
  CaptureToolbar,
  TextToolsPanel,
  nativeToolbarLength,
  projectToolbarRect,
  toolbarPanelRect,
} from "./CaptureToolbar";
import {
  CAPTURE_TOOLBAR_LENGTH,
  captureAnnotationOption,
  captureActions,
  type CaptureAction,
  type CaptureTextAction,
} from "./captureActions";
import {
  mergeAnnotationPreferencePatch,
  type AnnotationDocument,
  type AnnotationHistory,
  type AnnotationPreferencePatch,
  type AnnotationPreferences,
  type ImagePoint,
} from "./annotation";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";
import {
  pinBackgroundOptions,
  type Capture,
  type ImageLayout,
  type PinBackground,
  type PinBorder,
  type PinGroups,
  type SelectionBorder,
} from "./contracts";
import { AnnotationEditor, type AnnotationHandle } from "./AnnotationEditor";
import { PinColorCardControls } from "./PinColorCardControls";
import { PinColorMagnifier } from "./PinColorMagnifier";
import {
  colorCardHex,
  colorFormats,
  type ColorCardRgb,
  type ColorFormat,
} from "./colorCard";
import { saveTimestamp } from "./output";
import { UploadResultDetails, type UploadResult } from "./UploadResultWindow";
import { revealToolbarControl, scrollToolbarStrip } from "./scrollToolbarStrip";
import "./image-window.css";

type ImageCapture = Capture & {
  imageId: string | null;
  error?: null;
  layout?: ImageLayout | null;
  border?: SelectionBorder;
  pinBorder?: PinBorder;
  pinBackground?: PinBackground;
  thumbnail?: boolean;
  thumbnailRegion?: PinCropRect;
  croppedPin?: boolean;
  pinClosed?: boolean;
  pinGroupInactive?: boolean;
  pinTemporarilyHidden?: boolean;
  pinSelected?: boolean;
  orientation?: ImageOrientation;
  colorFilters?: ImageColorFilters;
  alwaysOnTop?: boolean;
  physicalPixels?: boolean;
  annotations?: AnnotationDocument;
  colorCard?: ColorCardRgb;
  canCopySourceText?: true;
  gifAnimation?: {
    frameCount: number;
    repeat: number | null;
    firstDelayMs: number;
  };
  annotationPreferences?: AnnotationPreferences;
  annotationPreferenceWarning?: string | null;
  restoredHistory?: AnnotationHistory;
  initialAction?: CaptureAction;
};

type ImageOrientation = { quarterTurns: 0 | 1 | 2 | 3; mirrored: boolean };
type ImageColorFilters = { grayscale: boolean; inverted: boolean };
type ImageSourceVersion = Pick<ImageCapture, "imageId" | "pngBase64">;
type ReplacedPinSource = ImageSourceVersion & {
  kind: "recolor" | "crop" | "freeze";
};
type GifAnimation = NonNullable<ImageCapture["gifAnimation"]>;
type GifFrame = {
  index: number;
  delayMs: number;
  pngBase64: string;
  token: number;
};
type GifPlayback = {
  source: ImageSourceVersion;
  frame?: GifFrame;
  playing: boolean;
  completedRepeats: number;
  finished?: boolean;
  error?: string;
};
type GifFrameClock = {
  animation: GifAnimation;
  frame: GifFrame | undefined;
  elapsedFraction: number;
};
type GifFrameOutput = "copy_preview" | "save_preview" | "quick_save_preview";
type PinTransformResult = {
  orientation: ImageOrientation;
  colorFilters: ImageColorFilters;
  layout: ImageLayout | null;
  gifFrame?: GifFrame;
};
type PinTransform =
  | "rotateClockwise"
  | "rotateCounterclockwise"
  | "flipHorizontal"
  | "flipVertical"
  | "reset"
  | "toggleGrayscale"
  | "toggleInvert";
type PinWindowAction = "hide" | "clickThrough" | "toggleAlwaysOnTop";
type PinWorkspaceAction =
  | "hideOtherPins"
  | "restoreTemporarilyHiddenPins"
  | "togglePinSelection"
  | "selectAllPins"
  | "clearPinSelection"
  | "showSelectedPins";
type PinZoomMode = "percent" | "width" | "height";
type PinCropRect = ImagePoint & { width: number; height: number };
type PinResize =
  | { percent: number }
  | { thumbnail: boolean }
  | { thumbnailRegion: PinCropRect; imageId: string };
type PinCropState = {
  imageId: string;
  purpose: "crop" | "thumbnail";
  area?: PinCropRect;
  dragging?: boolean;
  rightDrag?: boolean;
  error?: string;
};
type ThumbnailCropConfirmation = {
  source: ImageSourceVersion;
  openedToolbar: boolean;
  error?: string;
};
type PinColorState = {
  imageId: string;
  format: ColorFormat;
  point?: ImagePoint;
  copied?: { point: ImagePoint; value: string; format: ColorFormat };
  error?: string;
};
type ClientPoint = { clientX: number; clientY: number };
type RightRegionGesture = {
  pointerId: number;
  imageId: string;
  target: Element;
  cursor: ClientPoint;
  start: ImagePoint;
  dragged: boolean;
  contextMenuPending: boolean;
};
type PinMagnifierPoint = {
  cursor: ClientPoint;
  pixel: ImagePoint;
  source: HTMLImageElement | HTMLCanvasElement;
  layout?: ImageLayout | null;
  orientation?: ImageOrientation;
};
type PinSelectionPress = {
  pointerId: number;
  x: number;
  y: number;
  moved: boolean;
  released: boolean;
};
const editablePinControl = "input,textarea,select,[contenteditable=true]";
const gifSpeeds = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4] as const;
type GifSpeed = (typeof gifSpeeds)[number];
const gifWheelThreshold = 40;
const maximumPinZoom = 800;
const maximumPinSide = 32_768;
const rightRegionDragThreshold = 4;
const croppedPreviewError = "贴图已裁剪，但暂时无法显示新预览。";
const frozenPreviewError = "GIF 已固定，但暂时无法显示新预览。";
const defaultPinOrientation: ImageOrientation = {
  quarterTurns: 0,
  mirrored: false,
};

function isPinFilter(action: PinTransform) {
  return action === "toggleGrayscale" || action === "toggleInvert";
}

function sameImageSource(
  left?: ImageSourceVersion,
  right?: ImageSourceVersion,
) {
  return (
    left &&
    right &&
    left.imageId === right.imageId &&
    left.pngBase64 === right.pngBase64
  );
}

function gifDelay(delayMs: number, speed: GifSpeed) {
  const duration = Number.isFinite(delayMs)
    ? Math.min(60_000, Math.max(40, delayMs))
    : 100;
  return Math.max(40, duration / speed);
}

function sameGifAnimation(left?: GifAnimation, right?: GifAnimation) {
  return (
    left?.frameCount === right?.frameCount &&
    left?.repeat === right?.repeat &&
    left?.firstDelayMs === right?.firstDelayMs
  );
}

function gifResultFrame(result: PinTransformResult, index: number) {
  const frame = result.gifFrame;
  if (!frame || frame.index !== index || !frame.pngBase64)
    throw new Error("无法读取 GIF 帧。");
  return frame;
}

async function acknowledgeGifFrame(imageId: string | null, token?: number) {
  if (token === undefined) return;
  await invoke("transform_pin", {
    imageId,
    animation: { type: "ack", token },
  }).catch(() => {});
}

function isImageGestureTarget(target: EventTarget) {
  return (
    target instanceof Element &&
    !!target.closest(".image-surface") &&
    !target.closest(editablePinControl)
  );
}

function isPinSelectionSurface(target: EventTarget) {
  return (
    target instanceof Element &&
    isImageGestureTarget(target) &&
    !target.closest(
      "canvas:not(.annotation-canvas),button,a,label,[role=button]",
    )
  );
}

function hasPinSelectionModifier(event: {
  altKey: boolean;
  ctrlKey: boolean;
  metaKey: boolean;
  shiftKey: boolean;
  getModifierState: (key: "AltGraph") => boolean;
}) {
  const mac =
    document.documentElement.dataset.platform === "macos" ||
    navigator.platform.startsWith("Mac");
  return (
    !event.altKey &&
    !event.shiftKey &&
    !event.getModifierState("AltGraph") &&
    (mac ? event.metaKey && !event.ctrlKey : event.ctrlKey && !event.metaKey)
  );
}

function containedPinImage(box: DOMRect, width: number, height: number) {
  const scale = Math.min(box.width / width, box.height / height);
  if (!Number.isFinite(scale) || scale <= 0) return;
  return {
    x: box.left + (box.width - width * scale) / 2,
    y: box.top + (box.height - height * scale) / 2,
    width: width * scale,
    height: height * scale,
  };
}

function pinCropSelection(
  start: ImagePoint,
  end: ImagePoint,
): PinCropRect | undefined {
  if (start.x === end.x || start.y === end.y) return;
  const x = Math.floor(Math.min(start.x, end.x));
  const y = Math.floor(Math.min(start.y, end.y));
  return {
    x,
    y,
    width: Math.ceil(Math.max(start.x, end.x)) - x,
    height: Math.ceil(Math.max(start.y, end.y)) - y,
  };
}

const pinTransforms: {
  action: PinTransform;
  label: string;
  shortcut?: string;
  filter?: keyof ImageColorFilters;
}[] = [
  { action: "rotateClockwise", label: "顺时针旋转", shortcut: "R" },
  {
    action: "rotateCounterclockwise",
    label: "逆时针旋转",
    shortcut: "Shift+R",
  },
  { action: "flipHorizontal", label: "水平翻转", shortcut: "H" },
  { action: "flipVertical", label: "垂直翻转", shortcut: "V" },
  { action: "reset", label: "恢复原方向" },
  {
    action: "toggleGrayscale",
    label: "灰度",
    shortcut: "5",
    filter: "grayscale",
  },
  { action: "toggleInvert", label: "反色", shortcut: "6", filter: "inverted" },
];

function annotationPoint(
  orientation: ImageOrientation,
  point: ImagePoint,
  rect: DOMRect,
  width: number,
  height: number,
): ImagePoint {
  const x = (point.x - rect.left) / rect.width;
  const y = (point.y - rect.top) / rect.height;
  const coordinates = [
    [x, y],
    [y, 1 - x],
    [1 - x, 1 - y],
    [1 - y, x],
  ];
  const [sourceX, sourceY] = coordinates[orientation.quarterTurns];
  const clamp = (value: number) => Math.max(0, Math.min(1, value));
  return {
    x: clamp(orientation.mirrored ? 1 - sourceX : sourceX) * width,
    y: clamp(sourceY) * height,
  };
}

function layoutStyle(
  layout: ImageLayout | null | undefined,
  rect: number[] | undefined,
  physicalPixels = false,
  pixelRatio = 1,
): CSSProperties | undefined {
  if (!layout || !rect) return;
  if (physicalPixels)
    return {
      position: "absolute",
      left: 0,
      top: 0,
      transform: `translate(${rect[0] / pixelRatio}px, ${rect[1] / pixelRatio}px)`,
      width: `${rect[2] / pixelRatio}px`,
      height: `${rect[3] / pixelRatio}px`,
    };
  return {
    position: "absolute",
    left: `${(rect[0] / layout.window[2]) * 100}%`,
    top: `${(rect[1] / layout.window[3]) * 100}%`,
    width: `${(rect[2] / layout.window[2]) * 100}%`,
    height: `${(rect[3] / layout.window[3]) * 100}%`,
  };
}
function toolbarStyle(
  layout: ImageLayout | null | undefined,
  physicalPixels: boolean | undefined,
  pixelRatio: number,
  panel = false,
): CSSProperties | undefined {
  if (!layout) return;
  const rect = panel ? toolbarPanelRect(layout) : layout.toolbar;
  if (!rect) return;
  if (layout.unitsPerPoint)
    return projectToolbarRect(
      layout,
      rect,
      [layout.window[0], layout.window[1]],
      physicalPixels ? pixelRatio : 1,
    );
  if (!physicalPixels) return layoutStyle(layout, rect);
  const vertical = !!layout.vertical;
  const barWidth = Math.min(
    vertical ? 36 : CAPTURE_TOOLBAR_LENGTH,
    window.innerWidth,
  );
  const barHeight = Math.min(
    vertical ? CAPTURE_TOOLBAR_LENGTH : 36,
    window.innerHeight,
  );
  const clamp = (value: number, maximum: number) =>
    Math.max(0, Math.min(value, maximum));
  const barLeft = clamp(
    layout.toolbar[0] / pixelRatio,
    window.innerWidth - barWidth,
  );
  const barTop = clamp(
    layout.toolbar[1] / pixelRatio,
    window.innerHeight - barHeight,
  );
  let [left, top, width, height] = [barLeft, barTop, barWidth, barHeight];
  if (panel) {
    const before = Math.max(0, vertical ? barLeft : barTop);
    const after = Math.max(
      0,
      vertical
        ? window.innerWidth - barLeft - barWidth
        : window.innerHeight - barTop - barHeight,
    );
    const beforeToolbar = vertical
      ? rect[0] < layout.toolbar[0]
      : rect[1] < layout.toolbar[1];
    const available = beforeToolbar ? before : after;
    width = vertical
      ? Math.min(CAPTURE_TOOLBAR_LENGTH, rect[2] / pixelRatio, available)
      : barWidth;
    height = Math.min(
      rect[3] / pixelRatio,
      vertical ? barHeight : 136,
      vertical ? window.innerHeight : available,
    );
    if (vertical) {
      left = beforeToolbar ? barLeft - width : barLeft + barWidth;
      top = clamp(rect[1] / pixelRatio, window.innerHeight - height);
    } else {
      top = beforeToolbar ? barTop - height : barTop + barHeight;
    }
  }
  return {
    position: "absolute",
    left,
    top,
    width,
    height,
    maxWidth: "100vw",
    maxHeight: "100vh",
  };
}

type ImageInit =
  ImageCapture | { imageId: string | null; error: string } | null;
type PinWindowEvent = { label: string };
type PinGroupVisibilityEvent = PinWindowEvent & { inactive: boolean };
type PinTemporaryVisibilityEvent = PinWindowEvent & { hidden: boolean };
type PinSelectionEvent = PinWindowEvent & { selected: boolean };
type PinSuspension = {
  closed: boolean;
  groupInactive: boolean;
  temporarilyHidden: boolean;
};
type PinGroupMove = { snapshot?: PinGroups; target?: number; error?: string };
type TextOpening = { imageId: string | null };
type RecentFeedback = {
  pending: boolean;
  retryable: boolean;
  warning: string | null;
};

export function ImageWindow({ pinned }: { pinned: boolean }) {
  const [image, setImage] = useState<ImageCapture>();
  const [pixelRatio, setPixelRatio] = useState(window.devicePixelRatio);
  const appliedRatio = useRef(window.devicePixelRatio);
  const [annotationOpen, setAnnotationOpen] = useState(!pinned);
  const [settingsControls, setSettingsControls] =
    useState<HTMLDivElement | null>(null);
  const [preparing, setPreparing] = useState(true);
  const [handoff, setHandoff] = useState(false);
  const [pinSuspended, setPinSuspended] = useState(false);
  const parkingPin = useRef(false);
  const suspendedPin = useRef(false);
  const pinSuspension = useRef<PinSuspension>({
    closed: false,
    groupInactive: false,
    temporarilyHidden: false,
  });
  const pinVisibilityRevision = useRef({
    closed: 0,
    groupInactive: 0,
    temporarilyHidden: 0,
  });
  const [pinSelected, setPinSelected] = useState(false);
  const pinSelectionRevision = useRef(0);
  const pinSelectionPress = useRef<PinSelectionPress>(undefined);
  const consumedSelectionClick = useRef(false);
  const parkedFocus = useRef<HTMLElement | null>(null);
  const [annotationControls, setAnnotationControls] =
    useState<HTMLDivElement | null>(null);
  const annotations = useRef<AnnotationHandle>(null);
  const preferenceSaves = useRef<Promise<string | null> | null>(null);
  const pendingPreferences = useRef<AnnotationPreferencePatch | null>(null);
  const retiredHistory = useRef<
    { imageId: string; history: AnnotationHistory } | undefined
  >(undefined);
  const currentImage = useRef<ImageCapture | undefined>(undefined);
  const readyInFlight = useRef(new Set<ImageCapture>());
  const shownImage = useRef<ImageCapture | undefined>(undefined);
  const replacedPinSource = useRef<ReplacedPinSource>(undefined);
  const [sourceGeneration, setSourceGeneration] = useState(0);
  const pendingPinReplacement = useRef<ImageSourceVersion>(undefined);
  const reloadPinImage = useRef<() => Promise<void>>(undefined);
  const [gifPlayback, setGifPlayback] = useState<GifPlayback>();
  const [gifSpeed, setGifSpeed] = useState<GifSpeed>(1);
  const [gifSpeedHint, setGifSpeedHint] = useState(0);
  const [gifOutputOpen, setGifOutputOpen] = useState(false);
  const [gifCopyPending, setGifCopyPending] = useState(false);
  const gifCopyInFlight = useRef(false);
  const [gifFramePending, setGifFramePending] = useState(false);
  const [gifRetryRevision, setGifRetryRevision] = useState(0);
  const [gifHidden, setGifHidden] = useState(document.hidden);
  const gifRequest = useRef<Promise<void>>(undefined);
  const gifQueuedEpoch = useRef<number>(undefined);
  const gifEpoch = useRef(0);
  const gifFrameClock = useRef<GifFrameClock>(undefined);
  const retiringView = useRef<
    { generation: string; images: Set<ImageCapture> } | undefined
  >(undefined);
  const pendingImageLoad = useRef<
    { completion: Promise<void>; afterRetirement?: string } | undefined
  >(undefined);
  const [error, setError] = useState("");
  const [opacity, setOpacity] = useState(100);
  const [pinBackgroundOverride, setPinBackgroundOverride] =
    useState<PinBackground>();
  const pinBackground =
    pinBackgroundOverride ?? image?.pinBackground ?? "transparent";
  const thumbnailRegion = pinned ? image?.thumbnailRegion : undefined;
  const regionThumbnailActive = thumbnailRegion !== undefined;
  const croppedPin = pinned && image?.croppedPin === true;
  const canCopySourceText =
    pinned && !!image?.imageId && image.canCopySourceText === true;
  const gifAnimation =
    pinned && image?.gifAnimation && image.gifAnimation.frameCount > 1
      ? image.gifAnimation
      : undefined;
  const gifState =
    gifAnimation && sameImageSource(image, gifPlayback?.source)
      ? gifPlayback
      : undefined;
  const gifFrame = gifState?.frame;
  const gifFrameIndex = gifFrame?.index ?? 0;
  const gifPlaying = gifState?.playing ?? true;
  const isThumbnail =
    pinned && (image?.thumbnail === true || regionThumbnailActive);
  const [pinSettingsOpen, setPinSettingsOpen] = useState(false);
  const [pinGroupMove, setPinGroupMove] = useState<PinGroupMove>();
  const [pinVisibilityOpen, setPinVisibilityOpen] = useState(false);
  const movingPinGroup = useRef(false);
  const pinGroupSelector = useRef<HTMLSelectElement>(null);
  const focusPinGroupSelector = useRef(false);
  const [pinCrop, setPinCrop] = useState<PinCropState>();
  const [thumbnailCropConfirmation, setThumbnailCropConfirmation] =
    useState<ThumbnailCropConfirmation>();
  const thumbnailCropCancel = useRef<HTMLButtonElement>(null);
  const [pinColor, setPinColor] = useState<PinColorState>();
  const [colorCardError, setColorCardError] = useState("");
  const [magnifier, setMagnifier] = useState<PinMagnifierPoint>();
  const [clipboardFeedback, setClipboardFeedback] = useState<{
    message: string;
    failed?: boolean;
  }>();
  const magnifierHeld = useRef(false);
  const magnifierCursor = useRef<ClientPoint>(undefined);
  const [cropFrame, setCropFrame] = useState<PinCropRect>();
  const imageSurface = useRef<HTMLDivElement>(null);
  const [regionViewportAspect, setRegionViewportAspect] = useState<number>();
  const cropOverlay = useRef<HTMLDivElement>(null);
  const colorOverlay = useRef<HTMLDivElement>(null);
  const pickerShiftTap = useRef(false);
  const cropGesture = useRef<{
    pointerId: number;
    start: ImagePoint;
    previous?: PinCropRect;
  }>(undefined);
  const rightRegionGesture = useRef<RightRegionGesture>(undefined);
  const suppressRightContext = useRef(false);
  const [textToolsOpen, setTextToolsOpen] = useState(false);
  const [textOpening, setTextOpening] = useState<TextOpening>();
  const textRequest = useRef<TextOpening | undefined>(undefined);
  const [feedbackKind, setFeedbackKind] = useState<"zoom" | "opacity">("zoom");
  const [snap, setSnap] = useState(true);
  const [zoomError, setZoomError] = useState("");
  const [thumbnailError, setThumbnailError] = useState("");
  const [zoomPercent, setZoomPercent] = useState<number>();
  const [zoomVisible, setZoomVisible] = useState(false);
  const [preciseZoomMode, setPreciseZoomMode] =
    useState<PinZoomMode>("percent");
  const [preciseZoomDraft, setPreciseZoomDraft] = useState<string>();
  const [preciseZoomFeedback, setPreciseZoomFeedback] = useState<number>();
  const pinResizeInFlight = useRef(false);
  const pendingWheelZoom = useRef<Promise<void>>(undefined);
  const settleWheelZoom = useRef<() => Promise<void>>(undefined);
  const pinToolbarOpen = useRef(false);
  const [message, setMessage] = useState("");
  const [quickSavedPath, setQuickSavedPath] = useState<string>();
  const [uploadFallback, setUploadFallback] = useState<UploadResult | null>(
    null,
  );
  const [operationBusy, setBusy] = useState(false);
  const [scrollCapturePending, setScrollCapturePending] = useState(false);
  const scrollCaptureInFlight = useRef(false);
  const inputLocked = handoff || scrollCapturePending || pinSuspended;
  const busy = inputLocked || operationBusy;
  const [canSkipCopy, setCanSkipCopy] = useState(false);
  const gifCopyDisabled = busy || preparing || canSkipCopy || gifCopyPending;
  const gifOutputDisabled = gifCopyDisabled || gifFramePending;
  const [retry, setRetry] = useState(0);
  const [imageId, setImageId] = useState<string | null>(null);
  const crop = pinCrop?.imageId === imageId ? pinCrop : undefined;
  const cropActive = crop !== undefined;
  const picker = pinColor?.imageId === imageId ? pinColor : undefined;
  const colorActive = picker !== undefined;
  const thumbnailCrop =
    regionThumbnailActive &&
    sameImageSource(image, thumbnailCropConfirmation?.source)
      ? thumbnailCropConfirmation
      : undefined;
  const confirmingThumbnailCrop = thumbnailCrop !== undefined;
  const pinModeActive = cropActive || colorActive || confirmingThumbnailCrop;
  const toolbarBusy =
    operationBusy || scrollCapturePending || pinModeActive || pinSuspended;
  const pinWorkspaceControlsDisabled =
    !pinned ||
    !image ||
    !imageId ||
    busy ||
    preparing ||
    pinModeActive ||
    gifHidden;
  const pinGroupMoveOpen = pinGroupMove !== undefined && !pinSuspended;
  const pinGroupSnapshot = pinGroupMove?.snapshot;
  const pinGroupTargets =
    pinGroupSnapshot?.groups.filter(
      ({ id }) => id !== pinGroupSnapshot.currentId,
    ) ?? [];
  const [failedReady, setFailedReady] = useState<{ imageId: string | null }>();
  const [recent, setRecent] = useState<RecentFeedback>();
  const working = useRef(false);
  const queuedPinClose = useRef<(() => void) | null>(null);
  const deferredPinGroupClose = useRef(false);
  const mounted = useRef(true);
  const recentSequence = useRef(0);
  const currentId = useRef<string | null>(null);
  const surface = useRef<HTMLDivElement>(null);
  const picture = useRef<HTMLImageElement>(null);
  const dragOrigin = useRef<{ x: number; y: number } | null>(null);

  const stepGifSpeed = useCallback((direction: -1 | 1) => {
    if (working.current || !currentImage.current?.gifAnimation) return;
    setGifSpeed((current) => {
      const index = Math.max(
        0,
        Math.min(gifSpeeds.length - 1, gifSpeeds.indexOf(current) + direction),
      );
      return gifSpeeds[index];
    });
    if (!pinToolbarOpen.current) {
      setGifSpeedHint((current) => current + 1);
      setZoomVisible(false);
      setPreciseZoomFeedback(undefined);
    }
  }, []);

  useEffect(() => {
    if (!gifSpeedHint) return;
    const timeout = window.setTimeout(() => setGifSpeedHint(0), 1200);
    return () => window.clearTimeout(timeout);
  }, [gifSpeedHint]);

  const changeGifPlayback = useCallback(
    (
      source: ImageSourceVersion,
      patch: Omit<Partial<GifPlayback>, "source">,
    ) => {
      setGifPlayback((current) => ({
        playing: true,
        completedRepeats: 0,
        ...(sameImageSource(current?.source, source) && current),
        ...patch,
        source,
      }));
    },
    [],
  );

  const isCurrentGif = useCallback(
    (source: ImageCapture, epoch?: number) =>
      mounted.current &&
      (epoch === undefined || gifEpoch.current === epoch) &&
      sameImageSource(currentImage.current, source) &&
      currentImage.current?.gifAnimation === source.gifAnimation,
    [],
  );

  const requestGifFrame = useCallback(
    (
      source: ImageCapture,
      index: number,
      completedRepeats: number,
      playing: boolean,
      epoch: number,
    ) => {
      if (
        gifRequest.current ||
        working.current ||
        suspendedPin.current ||
        !isCurrentGif(source, epoch) ||
        document.hidden
      )
        return;
      setGifFramePending(true);
      let unavailable = false;
      const task = (async () => {
        let token: number | undefined;
        try {
          const result = await invoke<PinTransformResult | null>(
            "transform_pin",
            { imageId: source.imageId, animation: { type: "frame", index } },
          );
          if (result === null) {
            unavailable = true;
            return;
          }
          token = result.gifFrame?.token;
          if (!isCurrentGif(source, epoch) || document.hidden) return;
          const frame = gifResultFrame(result, index);
          const bitmap = new Image();
          bitmap.src = `data:image/png;base64,${frame.pngBase64}`;
          await bitmap.decode();
          if (!isCurrentGif(source, epoch) || document.hidden) return;
          if (
            bitmap.naturalWidth !== source.width ||
            bitmap.naturalHeight !== source.height
          )
            throw new Error("GIF 帧尺寸与贴图不一致。");
          changeGifPlayback(source, {
            frame,
            playing,
            completedRepeats,
            finished: false,
            error: undefined,
          });
        } catch (cause) {
          if (isCurrentGif(source, epoch) && !document.hidden)
            changeGifPlayback(source, { playing: false, error: String(cause) });
        } finally {
          await acknowledgeGifFrame(source.imageId, token);
        }
      })();
      gifRequest.current = task;
      void task.finally(() => {
        if (gifRequest.current !== task) return;
        gifRequest.current = undefined;
        if (!mounted.current) return;
        setGifFramePending(false);
        // An immediate response can skip the render with a pending frame.
        if (
          unavailable &&
          playing &&
          isCurrentGif(source, epoch) &&
          !document.hidden
        )
          setGifRetryRevision((revision) => revision + 1);
      });
    },
    [changeGifPlayback, isCurrentGif],
  );

  useEffect(() => {
    if (!pinned) return;
    const trackVisibility = () => {
      if (document.hidden) ++gifEpoch.current;
      setGifHidden(document.hidden);
    };
    document.addEventListener("visibilitychange", trackVisibility);
    return () =>
      document.removeEventListener("visibilitychange", trackVisibility);
  }, [pinned]);

  useEffect(() => {
    if (
      !gifAnimation ||
      !gifPlaying ||
      gifHidden ||
      gifFramePending ||
      preparing ||
      busy
    ) {
      gifFrameClock.current = undefined;
      return;
    }
    const source = currentImage.current;
    if (
      !source?.imageId ||
      suspendedPin.current ||
      document.hidden ||
      source.gifAnimation !== gifAnimation
    )
      return;
    const epoch = gifEpoch.current;
    const completedRepeats = gifState?.completedRepeats ?? 0;
    const previous = gifFrameClock.current;
    const elapsedFraction =
      previous?.animation === gifAnimation && previous.frame === gifFrame
        ? previous.elapsedFraction
        : 0;
    const clock = { animation: gifAnimation, frame: gifFrame, elapsedFraction };
    gifFrameClock.current = clock;
    const startedAt = performance.now();
    const duration = gifDelay(
      gifFrame?.delayMs ?? gifAnimation.firstDelayMs,
      gifSpeed,
    );
    const timeout = window.setTimeout(
      () => {
        if (gifFrameClock.current !== clock) return;
        gifFrameClock.current = undefined;
        if (!isCurrentGif(source, epoch) || working.current || document.hidden)
          return;
        const next = gifFrameIndex + 1;
        if (next < gifAnimation.frameCount) {
          requestGifFrame(source, next, completedRepeats, true, epoch);
        } else if (
          gifAnimation.repeat === null ||
          completedRepeats < gifAnimation.repeat
        ) {
          requestGifFrame(source, 0, completedRepeats + 1, true, epoch);
        } else {
          changeGifPlayback(source, { playing: false, finished: true });
        }
      },
      Math.ceil(duration * (1 - elapsedFraction)),
    );
    return () => {
      window.clearTimeout(timeout);
      if (gifFrameClock.current === clock) {
        clock.elapsedFraction = Math.min(
          1,
          elapsedFraction + (performance.now() - startedAt) / duration,
        );
      }
    };
  }, [
    busy,
    changeGifPlayback,
    gifAnimation,
    gifFrame,
    gifFrameIndex,
    gifFramePending,
    gifHidden,
    gifPlaying,
    gifRetryRevision,
    gifSpeed,
    gifState?.completedRepeats,
    isCurrentGif,
    preparing,
    requestGifFrame,
  ]);

  useLayoutEffect(() => {
    if (confirmingThumbnailCrop)
      thumbnailCropCancel.current?.focus({ preventScroll: true });
  }, [confirmingThumbnailCrop]);

  const releaseRightRegionGesture = useCallback((cancelled = false) => {
    const gesture = rightRegionGesture.current;
    if (!gesture) return;
    rightRegionGesture.current = undefined;
    if (cancelled) {
      suppressRightContext.current = true;
      setPinCrop((current) => (current?.rightDrag ? undefined : current));
    }
    if (gesture.target.hasPointerCapture?.(gesture.pointerId))
      gesture.target.releasePointerCapture(gesture.pointerId);
    return gesture;
  }, []);

  const hideMagnifier = useCallback(() => {
    magnifierCursor.current = undefined;
    setMagnifier(undefined);
  }, []);
  const releaseMagnifier = useCallback(() => {
    magnifierHeld.current = false;
    setMagnifier(undefined);
  }, []);
  const resetMagnifier = useCallback(() => {
    magnifierHeld.current = false;
    hideMagnifier();
  }, [hideMagnifier]);
  useLayoutEffect(() => {
    magnifierHeld.current = false;
    magnifierCursor.current = undefined;
  }, [image?.orientation, image?.layout]);
  useEffect(() => {
    if (!clipboardFeedback) return;
    const timeout = window.setTimeout(
      () => setClipboardFeedback(undefined),
      2400,
    );
    return () => window.clearTimeout(timeout);
  }, [clipboardFeedback]);
  useEffect(() => {
    if (!pinned) return;
    window.addEventListener("blur", resetMagnifier);
    const cancelRightRegion = () => releaseRightRegionGesture(true);
    window.addEventListener("blur", cancelRightRegion);
    window.addEventListener("resize", resetMagnifier);
    window.addEventListener("resize", cancelRightRegion);
    document.addEventListener("visibilitychange", resetMagnifier);
    const cancelHiddenRegion = () => {
      if (document.hidden) cancelRightRegion();
    };
    document.addEventListener("visibilitychange", cancelHiddenRegion);
    return () => {
      window.removeEventListener("blur", resetMagnifier);
      window.removeEventListener("blur", cancelRightRegion);
      window.removeEventListener("resize", resetMagnifier);
      window.removeEventListener("resize", cancelRightRegion);
      document.removeEventListener("visibilitychange", resetMagnifier);
      document.removeEventListener("visibilitychange", cancelHiddenRegion);
    };
  }, [pinned, releaseRightRegionGesture, resetMagnifier]);

  const restoreFocus = useCallback(() => {
    const target = surface.current;
    if (!target || target.hasAttribute("inert") || suspendedPin.current) return;
    const previous = parkedFocus.current;
    parkedFocus.current = null;
    if (document.activeElement !== document.body) return;
    if (previous && target.contains(previous) && !previous.closest("[inert]"))
      previous.focus({ preventScroll: true });
    if (document.activeElement === document.body)
      target.focus({ preventScroll: true });
  }, []);

  const rememberPinFocus = useCallback(() => {
    const focused = document.activeElement;
    parkedFocus.current =
      focused instanceof HTMLElement && surface.current?.contains(focused)
        ? focused
        : surface.current;
  }, []);

  useEffect(() => {
    mounted.current = true;
    window.addEventListener("focus", restoreFocus);
    return () => {
      mounted.current = false;
      window.removeEventListener("focus", restoreFocus);
    };
  }, [restoreFocus]);

  useLayoutEffect(() => {
    if (!pinSuspended && parkedFocus.current && document.hasFocus())
      restoreFocus();
  }, [pinSuspended, restoreFocus]);

  useLayoutEffect(() => {
    if (
      !pinGroupMoveOpen ||
      pinWorkspaceControlsDisabled ||
      !pinGroupSnapshot ||
      !focusPinGroupSelector.current
    )
      return;
    focusPinGroupSelector.current = false;
    const focused = document.activeElement;
    if (
      focused === surface.current ||
      focused === document.body ||
      focused?.closest("[data-pin-group-move]")
    )
      pinGroupSelector.current?.focus({ preventScroll: true });
  }, [pinGroupMoveOpen, pinWorkspaceControlsDisabled, pinGroupSnapshot]);

  const updatePinSuspension = useCallback(
    (change: Partial<PinSuspension>) => {
      const state = { ...pinSuspension.current, ...change };
      pinSuspension.current = state;
      const suspended =
        state.closed || state.groupInactive || state.temporarilyHidden;
      if (suspendedPin.current === suspended) return;
      suspendedPin.current = suspended;
      if (suspended) {
        ++gifEpoch.current;
        pinSelectionPress.current = undefined;
        if (!movingPinGroup.current) setPinGroupMove(undefined);
        setPinVisibilityOpen(false);
        if (!parkedFocus.current) rememberPinFocus();
        dragOrigin.current = null;
        pickerShiftTap.current = false;
        void settleWheelZoom.current?.();
        setZoomVisible(false);
        resetMagnifier();
        releaseRightRegionGesture(true);
      } else setGifHidden(document.hidden);
      setPinSuspended(suspended);
    },
    [releaseRightRegionGesture, rememberPinFocus, resetMagnifier],
  );

  useLayoutEffect(() => {
    currentId.current = imageId;
    currentImage.current = image;
  }, [imageId, image]);

  const acknowledgeIdle = useCallback(() => {
    const retired = retiringView.current;
    if (!retired) return;
    const { generation, images } = retired;
    const belongsToRetiredView = (image?: ImageCapture) =>
      image !== undefined && images.has(image);
    const pending = pendingImageLoad.current;
    if (
      belongsToRetiredView(currentImage.current) ||
      Array.from(readyInFlight.current).some(belongsToRetiredView) ||
      (pending && pending.afterRetirement !== generation)
    )
      return;
    retiringView.current = undefined;
    void invoke("image_init", { clearedGeneration: generation }).catch(
      () => {},
    );
  }, []);

  const run = useCallback(
    async (
      action: () => Promise<void>,
      reportError: (message: string) => void = setError,
      allowTemporaryPinClose = false,
    ) => {
      const { closed, groupInactive, temporarilyHidden } =
        pinSuspension.current;
      const mayCloseTemporarilyHidden =
        allowTemporaryPinClose &&
        temporarilyHidden &&
        !closed &&
        !groupInactive;
      if (
        working.current ||
        (suspendedPin.current && !mayCloseTemporarilyHidden)
      )
        return;
      working.current = true;
      setBusy(true);
      setError("");
      setMessage("");
      setQuickSavedPath(undefined);
      try {
        await action();
      } catch (cause) {
        reportError(String(cause));
      } finally {
        working.current = false;
        setBusy(false);
        const closeAfterOperation = queuedPinClose.current;
        queuedPinClose.current = null;
        if (mounted.current) {
          if (closeAfterOperation) closeAfterOperation();
          else if (document.hasFocus()) restoreFocus();
        }
      }
    },
    [restoreFocus],
  );

  const flushAnnotations = useCallback(async () => {
    const requested = currentId.current;
    await annotations.current?.flush();
    if (!mounted.current || currentId.current !== requested)
      throw new Error("截图已更新，请等待新图片加载后重试。");
  }, []);

  const prepareReplacedPreview = useCallback(
    (next: ImageCapture, preview: HTMLImageElement) => {
      if (
        !mounted.current ||
        !sameImageSource(currentImage.current, next) ||
        picture.current !== preview ||
        sameImageSource(shownImage.current, next)
      )
        return;
      if (
        preview.naturalWidth !== next.width ||
        preview.naturalHeight !== next.height
      )
        throw new Error("新预览尺寸不正确。");
      annotations.current?.prepare();
      shownImage.current = next;
      setThumbnailError("");
    },
    [],
  );

  async function decodeReplacedPreview(next: ImageCapture, error: string) {
    const preview = picture.current;
    const isCurrent = () =>
      mounted.current && sameImageSource(currentImage.current, next);
    try {
      if (!preview) throw new Error(error);
      await preview.decode().catch(() => {
        if (isCurrent() && picture.current === preview) return preview.decode();
      });
      prepareReplacedPreview(next, preview);
    } catch {
      if (isCurrent() && !sameImageSource(shownImage.current, next))
        setThumbnailError(error);
    }
    if (isCurrent()) surface.current?.focus({ preventScroll: true });
  }

  function queueGifFrame(index: number, playing = false) {
    const source = currentImage.current;
    if (
      !source?.imageId ||
      !source.gifAnimation ||
      busy ||
      working.current ||
      preparing
    )
      return;
    const epoch = ++gifEpoch.current;
    changeGifPlayback(source, {
      playing: false,
      completedRepeats: 0,
      finished: false,
      error: undefined,
    });
    gifQueuedEpoch.current = epoch;
    const request = () => {
      if (gifQueuedEpoch.current !== epoch) return;
      gifQueuedEpoch.current = undefined;
      requestGifFrame(source, index, 0, playing, epoch);
    };
    if (gifRequest.current) void gifRequest.current.then(request);
    else request();
  }

  function toggleGifPlayback() {
    const source = currentImage.current;
    if (!source?.gifAnimation || busy || working.current || preparing) return;
    if (!gifPlaying) setGifOutputOpen(false);
    if (gifState?.finished) {
      queueGifFrame(0, true);
      return;
    }
    ++gifEpoch.current;
    changeGifPlayback(source, { playing: !gifPlaying, error: undefined });
  }

  function stepGif(direction: -1 | 1) {
    if (!gifAnimation) return;
    queueGifFrame(
      (gifFrameIndex + direction + gifAnimation.frameCount) %
        gifAnimation.frameCount,
    );
  }

  function freezeGifFrame() {
    const source = currentImage.current;
    if (
      !source?.imageId ||
      !source.gifAnimation ||
      busy ||
      working.current ||
      gifCopyInFlight.current ||
      preparing
    )
      return;
    const epoch = ++gifEpoch.current;
    const index = gifFrameIndex;
    changeGifPlayback(source, { playing: false, error: undefined });
    void run(
      async () => {
        await gifRequest.current;
        if (!isCurrentGif(source, epoch)) return;
        pendingPinReplacement.current = source;
        let token: number | undefined;
        try {
          const result = await invoke<PinTransformResult>("transform_pin", {
            imageId: source.imageId,
            animation: { type: "freeze", index },
          });
          token = result.gifFrame?.token;
          if (!isCurrentGif(source) || !currentImage.current) return;
          const frame = gifResultFrame(result, index);
          const next: ImageCapture = {
            ...currentImage.current,
            pngBase64: frame.pngBase64,
            gifAnimation: undefined,
            orientation: result.orientation,
            colorFilters: result.colorFilters,
            layout: result.layout ?? currentImage.current.layout,
          };
          replacedPinSource.current = {
            imageId: next.imageId,
            pngBase64: next.pngBase64,
            kind: "freeze",
          };
          shownImage.current = undefined;
          setThumbnailError("");
          flushSync(() => {
            setGifPlayback(undefined);
            setGifSpeed(1);
            setGifSpeedHint(0);
            setGifOutputOpen(false);
            setImage(next);
            setSourceGeneration((previous) => previous + 1);
          });
          await decodeReplacedPreview(next, frozenPreviewError);
          if (mounted.current && sameImageSource(currentImage.current, next))
            setMessage(`已固定第 ${index + 1} 帧。`);
        } finally {
          await acknowledgeGifFrame(source.imageId, token);
          if (pendingPinReplacement.current === source)
            pendingPinReplacement.current = undefined;
        }
      },
      (error) => {
        if (isCurrentGif(source)) {
          changeGifPlayback(source, { error });
          void reloadPinImage.current?.();
        }
      },
    );
  }

  function transformPin(action: PinTransform) {
    if (
      !pinned ||
      !image ||
      preparing ||
      gifAnimation ||
      (regionThumbnailActive && !isPinFilter(action))
    )
      return;
    void run(async () => {
      await flushAnnotations();
      const result = await invoke<PinTransformResult>("transform_pin", {
        action,
      });
      appliedRatio.current = window.devicePixelRatio;
      setPixelRatio(window.devicePixelRatio);
      setImage(
        (current) =>
          current && {
            ...current,
            orientation: result.orientation,
            colorFilters: result.colorFilters,
            layout: result.layout ?? current.layout,
          },
      );
      setZoomVisible(false);
      setPreciseZoomFeedback(undefined);
    });
  }

  function recolorPin(color: string) {
    if (
      !pinned ||
      !image?.colorCard ||
      !image.imageId ||
      preparing ||
      inputLocked ||
      pinModeActive ||
      regionThumbnailActive ||
      !(
        sameImageSource(image, shownImage.current) ||
        sameImageSource(image, replacedPinSource.current)
      ) ||
      !/^#[0-9a-f]{6}$/i.test(color) ||
      color.toUpperCase() === colorCardHex(image.colorCard)
    )
      return;
    const { imageId } = image;
    const value = Number.parseInt(color.slice(1), 16);
    const rgb: ColorCardRgb = [value >> 16, (value >> 8) & 255, value & 255];
    let source: ImageSourceVersion = image;
    const isCurrent = () =>
      mounted.current && sameImageSource(currentImage.current, source);
    void run(
      async () => {
        setColorCardError("");
        await flushAnnotations();
        if (!isCurrent()) return;
        const editor = annotations.current;
        if (!editor) throw new Error("色卡尚未完成加载。");
        const annotatedPngBase64 = await editor.composeColorCard(color);
        if (!isCurrent()) return;
        const result = await invoke<{
          colorCard: { rgb: ColorCardRgb; pngBase64: string };
        }>("transform_pin", {
          imageId,
          colorCard: { rgb, ...(annotatedPngBase64 && { annotatedPngBase64 }) },
        });
        if (!isCurrent() || !currentImage.current) return;
        const { pngBase64, rgb: colorCard } = result.colorCard;
        const next = { ...currentImage.current, pngBase64, colorCard };
        source = next;
        replacedPinSource.current = { ...source, kind: "recolor" };
        resetMagnifier();
        setClipboardFeedback(undefined);
        flushSync(() => setImage(next));
        const original = picture.current;
        try {
          if (!original) throw new Error("色卡预览不可用。");
          await original.decode().catch((cause: unknown) => {
            if (!isCurrent() || picture.current !== original) throw cause;
            return original.decode();
          });
          if (!isCurrent() || picture.current !== original) return;
          if (
            original.naturalWidth !== next.width ||
            original.naturalHeight !== next.height
          )
            throw new Error("色卡预览尺寸不正确。");
          annotations.current?.prepare();
          shownImage.current = next;
        } catch (cause) {
          if (!isCurrent()) return;
          annotations.current?.discardPaint();
          throw cause;
        }
      },
      (error) => {
        if (isCurrent()) setColorCardError(error);
      },
    );
  }

  function updatePinBehavior(action: PinWindowAction) {
    if (!pinned || !image || preparing) return;
    if (action === "hide" || action === "clickThrough") resetMagnifier();
    void run(async () => {
      await flushAnnotations();
      const alwaysOnTop = await invoke<boolean | null>("set_pin_behavior", {
        action,
      });
      if (alwaysOnTop !== null) {
        setImage((current) => current && { ...current, alwaysOnTop });
      } else {
        setPinSettingsOpen(false);
        const source = currentImage.current;
        if (action === "hide" && source?.gifAnimation) {
          ++gifEpoch.current;
          changeGifPlayback(source, { playing: false });
        }
      }
    });
  }

  function readPinGroupTargets() {
    if (pinWorkspaceControlsDisabled || working.current || suspendedPin.current)
      return;
    setPinSettingsOpen(false);
    setGifOutputOpen(false);
    focusPinGroupSelector.current = true;
    setPinGroupMove({});
    void run(async () => {
      const snapshot = await invoke<PinGroups>("pin_group_membership", {
        request: { action: "list" },
      });
      if (!Array.isArray(snapshot?.groups))
        throw new Error("无法读取贴图分组，请重试。");
      setPinGroupMove((state) => state && { ...state, snapshot });
    }, reportPinGroupMoveError);
  }

  function movePinToGroup() {
    const id = pinGroupMove?.target;
    if (
      pinWorkspaceControlsDisabled ||
      id === undefined ||
      !pinGroupTargets.some((group) => group.id === id)
    )
      return;
    void run(async () => {
      movingPinGroup.current = true;
      setPinGroupMove((state) => state && { ...state, error: undefined });
      try {
        await invoke("pin_group_membership", {
          request: { action: "move", id },
        });
        if (deferredPinGroupClose.current) {
          deferredPinGroupClose.current = false;
          void invoke("close_image", { acknowledge: true }).catch(() => {});
        }
        setPinGroupMove(undefined);
      } finally {
        movingPinGroup.current = false;
      }
    }, reportPinGroupMoveError);
  }

  function reportPinGroupMoveError(error: string) {
    setPinGroupMove((state) => state && { ...state, error });
  }

  function dismissPinGroupMove() {
    setPinGroupMove(undefined);
    surface.current
      ?.querySelector<HTMLButtonElement>("#pin-group-move-trigger")
      ?.focus({ preventScroll: true });
  }

  function runPinWorkspaceAction(action: PinWorkspaceAction) {
    if (
      pinWorkspaceControlsDisabled ||
      (action === "showSelectedPins" && !pinSelected)
    )
      return;
    void run(async () => {
      await invoke("set_pin_behavior", { action });
    });
  }

  function canUsePinSelectionGesture() {
    return (
      !pinWorkspaceControlsDisabled &&
      (!annotationOpen || !!gifAnimation) &&
      !working.current &&
      !suspendedPin.current &&
      !rightRegionGesture.current &&
      !dragOrigin.current &&
      !document.activeElement?.closest(editablePinControl) &&
      document.getSelection()?.isCollapsed !== false
    );
  }

  function startScrollCapture() {
    const imageId = currentId.current;
    if (
      pinned ||
      !imageId ||
      working.current ||
      readyInFlight.current.size ||
      scrollCaptureInFlight.current
    )
      return;
    // The replacement event still needs to run its annotation flush while this command waits.
    scrollCaptureInFlight.current = true;
    setScrollCapturePending(true);
    setError("");
    setMessage("");
    void invoke("start_scroll_capture", { imageId })
      .catch((cause: unknown) => {
        if (mounted.current && currentId.current === imageId)
          setError(String(cause));
      })
      .finally(() => {
        scrollCaptureInFlight.current = false;
        if (!mounted.current) return;
        flushSync(() => setScrollCapturePending(false));
        if (currentId.current === imageId)
          surface.current?.focus({ preventScroll: true });
      });
  }

  const saveAnnotationPreferences = useCallback(
    (patch: AnnotationPreferencePatch) => {
      pendingPreferences.current = mergeAnnotationPreferencePatch(
        pendingPreferences.current ?? {},
        patch,
      );
      preferenceSaves.current ??= Promise.resolve().then(async () => {
        let failure = null;
        while (pendingPreferences.current) {
          const updates = Object.entries(pendingPreferences.current).map(
            ([field, value]) => ({ [field]: value }),
          );
          pendingPreferences.current = null;
          try {
            const warning = await invoke<string | null>(
              "save_annotation_preferences",
              { updates },
            );
            if (warning && mounted.current)
              setError(`标注偏好已保存：${warning}`);
          } catch (cause) {
            failure = `无法保存标注偏好：${String(cause)}`;
            if (mounted.current) setError(failure);
          }
        }
        preferenceSaves.current = null;
        return failure;
      });
    },
    [],
  );

  const openTextResult = useCallback(
    (action: CaptureTextAction | "barcode") => {
      const imageId = currentId.current;
      if (working.current || textRequest.current?.imageId === imageId) return;
      const request = { imageId };
      textRequest.current = request;
      setTextOpening(request);
      setTextToolsOpen(false);
      setPinSettingsOpen(false);
      const current = () =>
        mounted.current &&
        currentId.current === imageId &&
        textRequest.current === request;
      const report = (cause: unknown) => {
        if (current()) setError(String(cause));
      };
      void (async () => {
        try {
          let opening: Promise<unknown> | undefined;
          await run(async () => {
            await flushAnnotations();
            annotations.current?.deselect(true);
            if (current())
              opening = invoke("open_ocr", {
                imageId,
                ...(action === "translate" && { mode: "translation" }),
                ...(action === "barcode" && { mode: "barcode" }),
              }).catch(report);
          }, report);
          // Only annotation commit needs to hold the editor operation lock.
          await opening;
        } finally {
          if (textRequest.current === request) {
            textRequest.current = undefined;
            if (mounted.current) setTextOpening(undefined);
          }
        }
      })();
    },
    [flushAnnotations, run],
  );

  const upload = useCallback(() => {
    const imageId = currentId.current;
    const current = () => mounted.current && currentId.current === imageId;
    void run(
      async () => {
        setPinSettingsOpen(false);
        await flushAnnotations();
        setMessage("正在上传图片…");
        const fallback = await invoke<UploadResult | null>("upload_image", {
          imageId,
          timestamp: saveTimestamp(),
        });
        if (!current()) return;
        setUploadFallback(fallback);
        setMessage(fallback ? "图片已上传，可从这里复制链接。" : "");
      },
      (error) => {
        if (current()) setError(error);
      },
    );
  }, [flushAnnotations, run]);

  const save = useCallback(
    () =>
      void run(async () => {
        await flushAnnotations();
        const saved = await invoke<boolean>("save_preview", {
          imageId: currentId.current,
          timestamp: saveTimestamp(),
        });
        if (pinned && saved) setMessage("图片已保存。");
      }),
    [flushAnnotations, pinned, run],
  );

  const quickSave = useCallback(() => {
    if (!currentImage.current) return;
    const imageId = currentId.current;
    void run(async () => {
      await flushAnnotations();
      const path = await invoke<string>("quick_save_preview", {
        imageId,
        timestamp: saveTimestamp(),
      });
      if (mounted.current && currentId.current === imageId)
        setQuickSavedPath(path);
    });
  }, [flushAnnotations, run]);

  function reportGifOutput(
    source: ImageCapture,
    message: string,
    failed = false,
  ) {
    if (!isCurrentGif(source)) return;
    if (!pinToolbarOpen.current) setClipboardFeedback({ message, failed });
    else if (failed) setError(message);
    else setMessage(message);
  }

  function copyGifAnimation() {
    const source = currentImage.current;
    if (
      !source?.imageId ||
      !gifAnimation ||
      source.gifAnimation !== gifAnimation ||
      !sameImageSource(source, shownImage.current) ||
      !gifPlaying ||
      gifCopyDisabled ||
      gifCopyInFlight.current ||
      working.current ||
      dragOrigin.current ||
      document.hidden
    )
      return false;

    const { imageId } = source;
    gifCopyInFlight.current = true;
    setGifCopyPending(true);
    setClipboardFeedback(undefined);
    setQuickSavedPath(undefined);
    setError("");
    setMessage("");
    void (async () => {
      try {
        await invoke<void>("copy_preview", { imageId, copyGif: true });
        reportGifOutput(source, "已复制 GIF 动画。");
      } catch (cause) {
        reportGifOutput(source, String(cause), true);
      } finally {
        gifCopyInFlight.current = false;
        if (mounted.current) setGifCopyPending(false);
      }
    })();
    return true;
  }

  function outputGifFrame(command: GifFrameOutput) {
    const source = currentImage.current;
    if (
      !source?.imageId ||
      !gifAnimation ||
      source.gifAnimation !== gifAnimation ||
      !sameImageSource(source, gifState?.source) ||
      !sameImageSource(source, shownImage.current) ||
      gifPlaying ||
      gifOutputDisabled ||
      working.current ||
      gifCopyInFlight.current ||
      gifRequest.current ||
      gifQueuedEpoch.current === gifEpoch.current ||
      pendingPinReplacement.current ||
      dragOrigin.current ||
      document.hidden
    )
      return false;

    const args = { imageId: source.imageId, gifFrameIndex };
    setClipboardFeedback(undefined);
    void run(
      async () => {
        if (command === "copy_preview") {
          await invoke<void>(command, args);
          reportGifOutput(source, "已复制当前帧。");
          return;
        }
        const saveArgs = { ...args, timestamp: saveTimestamp() };
        if (command === "save_preview") {
          if (await invoke<boolean>(command, saveArgs))
            reportGifOutput(source, "已保存当前帧。");
        } else {
          const path = await invoke<string>(command, saveArgs);
          if (isCurrentGif(source)) setQuickSavedPath(path);
        }
      },
      (error) => reportGifOutput(source, error, true),
    );
    return true;
  }

  function copySourceText() {
    const source = currentImage.current;
    if (
      !pinned ||
      !source?.imageId ||
      source.canCopySourceText !== true ||
      preparing ||
      busy ||
      working.current ||
      pinModeActive ||
      dragOrigin.current ||
      rightRegionGesture.current
    )
      return false;
    const { imageId } = source;
    const report = (message: string, failed = false) => {
      if (
        !mounted.current ||
        !sameImageSource(currentImage.current, source) ||
        currentImage.current?.canCopySourceText !== true
      )
        return;
      if (!pinToolbarOpen.current) setClipboardFeedback({ message, failed });
      else if (failed) setError(message);
      else setMessage(message);
    };
    setClipboardFeedback(undefined);
    void run(
      async () => {
        await invoke<void>("copy_preview", { imageId, sourceText: true });
        report("已复制原文。");
      },
      (error) => report(error, true),
    );
    return true;
  }

  useEffect(() => {
    if (!pinned || annotationOpen || !quickSavedPath) return;
    const timer = setTimeout(() => setQuickSavedPath(undefined), 4000);
    return () => clearTimeout(timer);
  }, [annotationOpen, pinned, quickSavedPath]);

  useEffect(() => {
    if (preciseZoomFeedback === undefined) return;
    const timer = setTimeout(() => setPreciseZoomFeedback(undefined), 1600);
    return () => clearTimeout(timer);
  }, [preciseZoomFeedback]);

  const close = useCallback(
    ({
      skipCopy = false,
      discard = false,
      nativeCloseImageId,
    }: {
      skipCopy?: boolean;
      discard?: boolean;
      nativeCloseImageId?: string | null;
    } = {}) => {
      const requestedId = currentId.current;
      const fromNativeClose = nativeCloseImageId !== undefined;
      if (fromNativeClose && (!pinned || nativeCloseImageId !== requestedId))
        return;
      void run(
        async () => {
          const preferenceFailure = await preferenceSaves.current;
          // Another pin may temporarily hide this one while the close is waiting.
          if (
            !mounted.current ||
            currentId.current !== requestedId ||
            pinSuspension.current.closed ||
            pinSuspension.current.groupInactive
          )
            return;
          if (preferenceFailure)
            throw new Error(`${preferenceFailure}。再次完成可关闭窗口。`);
          try {
            if (!pinned && !skipCopy) await flushAnnotations();
            if (pinned) {
              if (discard) await invoke("close_image", { discard: true });
              else {
                parkingPin.current = true;
                rememberPinFocus();
                try {
                  await invoke("close_image");
                } finally {
                  parkingPin.current = false;
                }
              }
            } else
              await invoke("close_image", {
                imageId: requestedId,
                skipCopy,
              });
          } catch (cause) {
            if (!pinned && currentId.current !== requestedId) return;
            if (!pinned && requestedId !== null) setCanSkipCopy(true);
            throw cause;
          }
        },
        undefined,
        fromNativeClose,
      );
    },
    [pinned, run, flushAnnotations, rememberPinFocus],
  );

  useEffect(() => {
    if (
      !deferredPinGroupClose.current ||
      operationBusy ||
      pinSuspended ||
      working.current ||
      suspendedPin.current
    )
      return;
    deferredPinGroupClose.current = false;
    void invoke("close_image", { acknowledge: true }).catch(() => {});
    close();
  }, [close, operationBusy, pinGroupMove, pinSuspended]);

  const setPinToolbar = useCallback(
    async (open: boolean) => {
      const requestedId = currentId.current;
      if (open) await preferenceSaves.current;
      if (!mounted.current || currentId.current !== requestedId)
        throw new Error("贴图已更新，请重试。");
      const layout = await invoke<
        (ImageLayout & { annotationPreferences?: AnnotationPreferences }) | null
      >("set_image_toolbar", { open });
      if (!mounted.current || currentId.current !== requestedId)
        throw new Error("贴图已更新，请重试。");
      appliedRatio.current = window.devicePixelRatio;
      setPixelRatio(window.devicePixelRatio);
      setImage(
        (current) =>
          current && {
            ...current,
            layout,
            annotationPreferences:
              layout?.annotationPreferences ?? current.annotationPreferences,
          },
      );
      pinToolbarOpen.current = open;
      setAnnotationOpen(open);
      setTextToolsOpen(false);
      setZoomVisible(false);
      setPreciseZoomFeedback(undefined);
      setGifSpeedHint(0);
      if (!open) {
        setPinGroupMove(undefined);
        setPinVisibilityOpen(false);
        setGifOutputOpen(false);
        annotations.current?.deselect(true);
        surface.current?.focus({ preventScroll: true });
      }
    },
    [preferenceSaves],
  );

  useEffect(() => {
    if (!pinned) return;
    const element = surface.current;
    let active = true;
    let delta = 0;
    let zooming = false;
    let frame = 0;
    let hideTimer: ReturnType<typeof setTimeout> | undefined;
    let gifWheelDelta = 0;
    let lastGifWheel = 0;
    function schedule() {
      if (active && !suspendedPin.current && !zooming && !frame && delta !== 0)
        frame = requestAnimationFrame(() => {
          const pending = zoom();
          pendingWheelZoom.current = pending;
          void pending.finally(() => {
            if (pendingWheelZoom.current === pending)
              pendingWheelZoom.current = undefined;
          });
        });
    }
    async function zoom() {
      frame = 0;
      if (!active || suspendedPin.current || delta === 0) return;
      zooming = true;
      const factor = Math.exp(-delta / 1000);
      delta = 0;
      try {
        const percent = await invoke<number>("image_zoom", { factor });
        if (active) {
          setZoomError("");
          setZoomPercent(percent);
        }
      } catch (cause) {
        delta = 0;
        if (active) setZoomError(String(cause));
      } finally {
        zooming = false;
        schedule();
        if (active && delta === 0) {
          clearTimeout(hideTimer);
          hideTimer = setTimeout(() => setZoomVisible(false), 700);
        }
      }
    }
    function wheel(event: WheelEvent) {
      if (suspendedPin.current) return;
      const wheelDelta =
        gifAnimation && event.shiftKey && !event.ctrlKey && event.deltaY === 0
          ? event.deltaX
          : event.deltaY;
      if (!Number.isFinite(wheelDelta) || wheelDelta === 0) return;
      if (pinModeActive || rightRegionGesture.current) {
        if (
          (event.target as HTMLElement).closest(
            ".pin-crop-overlay, .pin-color-overlay, .image-surface",
          )
        )
          event.preventDefault();
        return;
      }
      const overImage = (event.target as HTMLElement).closest(".image-surface");
      if (!overImage) return;
      if (gifAnimation && !event.ctrlKey) {
        if (event.altKey || event.metaKey) return;
        if (!event.shiftKey) {
          if (preparing || inputLocked || working.current) return;
          event.preventDefault();
          const now = performance.now();
          const direction = Math.sign(wheelDelta);
          const unit = event.deltaMode === 0 ? 1 : gifWheelThreshold;
          if (
            now - lastGifWheel > 160 ||
            Math.sign(gifWheelDelta) !== direction
          )
            gifWheelDelta = 0;
          lastGifWheel = now;
          gifWheelDelta +=
            direction *
            Math.min(gifWheelThreshold, Math.abs(wheelDelta) * unit);
          if (Math.abs(gifWheelDelta) >= gifWheelThreshold) {
            gifWheelDelta -= direction * gifWheelThreshold;
            stepGifSpeed(direction < 0 ? 1 : -1);
          }
          return;
        }
      }
      if (!event.ctrlKey && annotationOpen) return;
      event.preventDefault();
      if (regionThumbnailActive && !event.ctrlKey) return;
      if (pinResizeInFlight.current) return;
      setGifSpeedHint(0);
      setPreciseZoomFeedback(undefined);
      clearTimeout(hideTimer);
      setZoomVisible(true);
      if (event.ctrlKey) {
        setFeedbackKind("opacity");
        setOpacity((value) =>
          Math.max(20, Math.min(100, value + (event.deltaY < 0 ? 5 : -5))),
        );
        hideTimer = setTimeout(() => setZoomVisible(false), 700);
        return;
      }
      setFeedbackKind("zoom");
      const unit =
        event.deltaMode === 1
          ? 16
          : event.deltaMode === 2
            ? element!.clientHeight
            : 1;
      delta = Math.max(
        -10000,
        Math.min(
          10000,
          delta + Math.max(-100, Math.min(100, wheelDelta * unit)),
        ),
      );
      if (delta === 0 && !zooming) {
        cancelAnimationFrame(frame);
        frame = 0;
        setZoomVisible(false);
      } else schedule();
    }
    const settle = async () => {
      delta = 0;
      cancelAnimationFrame(frame);
      frame = 0;
      await pendingWheelZoom.current;
    };
    settleWheelZoom.current = settle;
    element?.addEventListener("wheel", wheel, { passive: false });
    return () => {
      active = false;
      if (settleWheelZoom.current === settle)
        settleWheelZoom.current = undefined;
      cancelAnimationFrame(frame);
      clearTimeout(hideTimer);
      element?.removeEventListener("wheel", wheel);
    };
  }, [
    pinned,
    annotationOpen,
    gifAnimation,
    inputLocked,
    pinModeActive,
    preparing,
    regionThumbnailActive,
    stepGifSpeed,
  ]);

  const turned = (image?.orientation?.quarterTurns ?? 0) % 2 === 1;
  const imageWidth = turned ? image?.height : image?.width;
  const imageHeight = turned ? image?.width : image?.height;
  const pinImageViewport = useCallback(() => {
    if (
      regionThumbnailActive ||
      !imageWidth ||
      !imageHeight ||
      !picture.current
    )
      return;
    const bounds = picture.current.getBoundingClientRect();
    if (croppedPin) {
      if (bounds.width <= 0 || bounds.height <= 0) return;
      return {
        x: bounds.left,
        y: bounds.top,
        width: bounds.width,
        height: bounds.height,
      };
    }
    return containedPinImage(bounds, imageWidth, imageHeight);
  }, [croppedPin, imageWidth, imageHeight, regionThumbnailActive]);
  const refreshCropFrame = useCallback(
    (viewport = pinImageViewport()) => {
      const overlay = cropOverlay.current?.getBoundingClientRect();
      if (!viewport || !overlay || overlay.width <= 0 || overlay.height <= 0)
        return;
      setCropFrame({
        x: (viewport.x - overlay.left) / overlay.width,
        y: (viewport.y - overlay.top) / overlay.height,
        width: viewport.width / overlay.width,
        height: viewport.height / overlay.height,
      });
    },
    [pinImageViewport],
  );
  useLayoutEffect(() => {
    if (!cropActive || !cropOverlay.current) return;
    const overlay = cropOverlay.current;
    const refresh = () => refreshCropFrame();
    refresh();
    if (!crop?.rightDrag) overlay.focus({ preventScroll: true });
    const observer =
      typeof ResizeObserver === "undefined"
        ? undefined
        : new ResizeObserver(refresh);
    observer?.observe(overlay);
    if (picture.current) observer?.observe(picture.current);
    window.addEventListener("resize", refresh);
    return () => {
      observer?.disconnect();
      window.removeEventListener("resize", refresh);
    };
  }, [cropActive, crop?.rightDrag, refreshCropFrame]);
  useLayoutEffect(() => {
    if (!colorActive) return;
    colorOverlay.current?.focus({ preventScroll: true });
    return () => {
      pickerShiftTap.current = false;
    };
  }, [colorActive]);
  useLayoutEffect(() => {
    const viewport = imageSurface.current;
    if (!regionThumbnailActive || !viewport) return;
    const measure = () => {
      const { width, height } = viewport.getBoundingClientRect();
      if (width > 0 && height > 0) setRegionViewportAspect(height / width);
    };
    measure();
    const observer =
      typeof ResizeObserver === "undefined"
        ? undefined
        : new ResizeObserver(measure);
    observer?.observe(viewport);
    window.addEventListener("resize", measure);
    return () => {
      observer?.disconnect();
      window.removeEventListener("resize", measure);
    };
  }, [regionThumbnailActive]);
  const loadedImageId = image?.imageId;
  useEffect(() => {
    if (!pinned || !imageWidth || !imageHeight) return;
    const [width, height] = [imageWidth, imageHeight];
    let active = true;
    function update(size: { width: number; height: number }) {
      if (!active || pinToolbarOpen.current) return;
      setZoomPercent(Math.min(size.width / width, size.height / height) * 100);
      setImage((current) =>
        current?.physicalPixels &&
        (current.layout?.image[2] !== size.width ||
          current.layout?.image[3] !== size.height)
          ? {
              ...current,
              layout: {
                window: [0, 0, size.width, size.height],
                image: [0, 0, size.width, size.height],
                toolbar: [0, 0, 0, 0],
                panel: [0, 0, 0, 0],
                vertical: false,
              },
            }
          : current,
      );
    }
    const window = getCurrentWindow();
    const listeners = [
      window.onResized(({ payload }) => update(payload)),
      window.onScaleChanged(({ payload }) => update(payload.size)),
    ];
    for (const listener of listeners)
      void listener.catch((cause: unknown) => {
        if (active) setZoomError(String(cause));
      });
    return () => {
      active = false;
      for (const listener of listeners)
        void listener.then((stop) => stop()).catch(() => {});
    };
  }, [pinned, loadedImageId, imageWidth, imageHeight]);

  useEffect(() => {
    if (!image?.physicalPixels) return;
    const expectedId = image.imageId;
    let active = true;
    let watchedRatio = window.devicePixelRatio;
    let media: MediaQueryList | undefined;
    function watch() {
      media = window.matchMedia?.(`(resolution: ${watchedRatio}dppx)`);
      media?.addEventListener("change", update);
    }
    function update() {
      if (!active || currentImage.current?.imageId !== expectedId) return;
      const ratio = window.devicePixelRatio;
      if (!Number.isFinite(ratio) || ratio <= 0 || ratio === watchedRatio)
        return;
      media?.removeEventListener("change", update);
      watchedRatio = ratio;
      appliedRatio.current = ratio;
      setPixelRatio(ratio);
      watch();
    }
    watch();
    window.addEventListener("resize", update);
    return () => {
      active = false;
      media?.removeEventListener("change", update);
      window.removeEventListener("resize", update);
    };
  }, [pinned, image?.physicalPixels, image?.imageId]);

  const pin = useCallback(
    () =>
      void run(async () => {
        await flushAnnotations();
        if (pinned) {
          await setPinToolbar(false);
        } else {
          await invoke("pin_preview", { imageId: currentId.current });
        }
      }),
    [flushAnnotations, pinned, run, setPinToolbar],
  );

  const ready = useCallback(
    (imageId: string | null, failed = false) => {
      const expected = currentImage.current;
      if (
        expected?.imageId === imageId &&
        sameImageSource(expected, replacedPinSource.current)
      )
        return;
      if (
        !failed &&
        expected &&
        ((shownImage.current?.imageId === expected.imageId &&
          shownImage.current?.pngBase64 === expected.pngBase64) ||
          readyInFlight.current.has(expected))
      )
        return;
      if (expected) readyInFlight.current.add(expected);
      void (async () => {
        if (!failed && expected) {
          const original = picture.current;
          if (!original) throw new Error("截图尚未解码完成，请重试。");
          await original.decode();
          if (!mounted.current || currentImage.current !== expected) return;
          if (
            original.naturalWidth !== expected.width ||
            original.naturalHeight !== expected.height
          )
            throw new Error("截图原始尺寸与解码图片不一致，请重新打开截图。");
          if (
            expected.physicalPixels &&
            appliedRatio.current !== window.devicePixelRatio
          ) {
            appliedRatio.current = window.devicePixelRatio;
            flushSync(() => setPixelRatio(window.devicePixelRatio));
          }
          annotations.current?.prepare();
          if (expected.physicalPixels && expected.layout) {
            const layout = expected.layout;
            await invoke("image_prepare", { imageId: expected.imageId });
            if (!mounted.current || currentImage.current !== expected) return;
            const deadline = performance.now() + 2000;
            while (mounted.current && currentImage.current === expected) {
              const ratio = window.devicePixelRatio;
              if (appliedRatio.current !== ratio) {
                flushSync(() => setPixelRatio(ratio));
                appliedRatio.current = ratio;
              }
              const viewport = expected.thumbnailRegion
                ? (original.closest(".image-surface") ?? original)
                : original;
              const bounds = viewport.getBoundingClientRect();
              // image_prepare verifies native window/WebView bounds; CSS viewport rounding is not physical geometry.
              const tolerance = 1;
              if (
                window.devicePixelRatio === ratio &&
                Math.abs(bounds.width * ratio - layout.image[2]) <= tolerance &&
                Math.abs(bounds.height * ratio - layout.image[3]) <= tolerance
              )
                break;
              if (performance.now() >= deadline)
                throw new Error(
                  `截图显示比例尚未稳定，请重新打开截图。 viewport=${window.innerWidth}x${window.innerHeight} DPR=${ratio} image=${bounds.width}x${bounds.height} expected=${layout.window[2]}x${layout.window[3]}/${layout.image[2]}x${layout.image[3]}`,
                );
              // Hidden WebViews may pause rAF; retry only an actual layout mismatch.
              await new Promise((resolve) => setTimeout(resolve, 16));
            }
          }
        }
        if (!mounted.current || (expected && currentImage.current !== expected))
          return;
        flushSync(() => {
          setHandoff(true);
          setPreparing(false);
        });
        const action = await invoke<CaptureAction | null>("image_ready", {
          imageId,
          ...(failed && { failed: true }),
        });
        if (!mounted.current || currentId.current !== imageId) return;
        shownImage.current = expected;
        if (!failed && expected) {
          const option = captureAnnotationOption(action);
          if (option) await annotations.current?.activateOption(option);
          switch (action) {
            case "text":
              await annotations.current?.activate("text");
              break;
            case "shape":
              await annotations.current?.activate("shape");
              break;
            case "step":
              await annotations.current?.activate("step");
              break;
            case "redact":
              await annotations.current?.activate("mosaic");
              break;
            case "recognize":
            case "translate":
              openTextResult(action);
              break;
            case "upload":
              upload();
              break;
            case "save":
              save();
              break;
            case "pin":
              pin();
              break;
          }
        }
        if (!mounted.current || currentId.current !== imageId) return;
        flushSync(() => setHandoff(false));
        if (
          !suspendedPin.current &&
          action !== "recognize" &&
          action !== "translate"
        )
          surface.current?.focus({ preventScroll: true });
      })()
        .catch((cause: unknown) => {
          if (mounted.current && currentId.current === imageId) {
            setPreparing(false);
            setHandoff(false);
            setError(String(cause));
            setCanSkipCopy(imageId !== null);
            if (!failed)
              void invoke("image_ready", {
                imageId,
                failed: true,
                ...(expected?.physicalPixels && {
                  viewport: [
                    window.innerWidth,
                    window.innerHeight,
                    window.devicePixelRatio,
                    picture.current?.getBoundingClientRect().width ?? 0,
                    picture.current?.getBoundingClientRect().height ?? 0,
                  ],
                }),
              }).catch(() => {});
          }
        })
        .finally(() => {
          if (expected) readyInFlight.current.delete(expected);
          acknowledgeIdle();
        });
    },
    [acknowledgeIdle, openTextResult, pin, save, upload],
  );

  const refreshRecent = useCallback(
    (imageId: string | null) => {
      if (pinned || !imageId) return;
      const sequence = ++recentSequence.current;
      void invoke<RecentFeedback>("recent_feedback", { imageId })
        .then((value) => {
          if (
            currentId.current === imageId &&
            recentSequence.current === sequence
          )
            setRecent(value);
        })
        .catch(() => {
          if (
            currentId.current === imageId &&
            recentSequence.current === sequence
          )
            setRecent({
              pending: false,
              retryable: false,
              warning: "无法读取暂存状态，请在近期图片中查看。",
            });
        });
    },
    [pinned],
  );

  useEffect(() => {
    if (failedReady) ready(failedReady.imageId, true);
  }, [failedReady, ready]);

  useEffect(() => {
    if (image) refreshRecent(image.imageId);
  }, [image, refreshRecent]);

  useEffect(() => {
    if (
      image &&
      picture.current?.complete &&
      picture.current.naturalWidth > 0
    ) {
      ready(image.imageId);
    }
  }, [image, ready]);

  useEffect(() => {
    let active = true;
    let sequence = 0;
    const feedbackRequests = recentSequence;
    const ownLabel = getCurrentWindow().label;
    const target = { target: ownLabel };
    const changePinVisibility = (
      reason: keyof PinSuspension,
      suspended: boolean,
      payload: PinWindowEvent,
    ) => {
      if (!active || payload?.label !== ownLabel) return;
      ++pinVisibilityRevision.current[reason];
      updatePinSuspension({ [reason]: suspended });
    };
    const pinVisibilitySubscriptions = pinned
      ? [
          listen<PinWindowEvent>(
            "pinora://pin-closed",
            ({ payload }) => changePinVisibility("closed", true, payload),
            target,
          ),
          listen<PinWindowEvent>(
            "pinora://pin-restored",
            ({ payload }) => changePinVisibility("closed", false, payload),
            target,
          ),
          listen<PinGroupVisibilityEvent>(
            "pinora://pin-group-visibility",
            ({ payload }) => {
              if (typeof payload?.inactive === "boolean")
                changePinVisibility("groupInactive", payload.inactive, payload);
            },
            target,
          ),
          listen<PinTemporaryVisibilityEvent>(
            "pinora://pin-temporary-visibility",
            ({ payload }) => {
              if (typeof payload?.hidden === "boolean")
                changePinVisibility(
                  "temporarilyHidden",
                  payload.hidden,
                  payload,
                );
            },
            target,
          ),
          listen<PinSelectionEvent>(
            "pinora://pin-selection",
            ({ payload }) => {
              if (
                !active ||
                payload?.label !== ownLabel ||
                typeof payload.selected !== "boolean"
              )
                return;
              ++pinSelectionRevision.current;
              setPinSelected(payload.selected);
            },
            target,
          ),
        ]
      : [];
    const pinVisibilityListening = Promise.allSettled(
      pinVisibilitySubscriptions,
    );
    async function load(idleGeneration?: string) {
      const current = ++sequence;
      const previousReplacement = replacedPinSource.current;
      const replacedWhileLoading = () =>
        pinned &&
        previousReplacement !== replacedPinSource.current &&
        sameImageSource(currentImage.current, replacedPinSource.current);
      let release: (() => void) | undefined;
      let consumedGeneration: string | undefined;
      try {
        if (!idleGeneration) {
          if (pinned) await pinVisibilityListening;
          await preferenceSaves.current;
          if (!active || current !== sequence) return;
          // The native gate does not cover delivery of a previous base64 response.
          while (pendingImageLoad.current) {
            await pendingImageLoad.current.completion;
            if (!active || current !== sequence) return;
          }
          pendingImageLoad.current = {
            completion: new Promise<void>((resolve) => {
              release = resolve;
            }),
            afterRetirement: retiringView.current?.generation,
          };
        }
        const visibilityAtRequest = { ...pinVisibilityRevision.current };
        const selectionAtRequest = pinSelectionRevision.current;
        const result = idleGeneration
          ? null
          : await invoke<ImageInit>("image_init");
        if (!pinned && result && typeof result.error !== "string")
          consumedGeneration = result.imageId ?? undefined;
        if (active && current === sequence) {
          const loaded = currentImage.current;
          // Each lifecycle event supersedes only its own reason in an older snapshot.
          if (pinned && result && typeof result.error !== "string") {
            if (selectionAtRequest === pinSelectionRevision.current)
              setPinSelected(result.pinSelected === true);
            const revision = pinVisibilityRevision.current;
            updatePinSuspension({
              ...(visibilityAtRequest.closed === revision.closed && {
                closed: result.pinClosed === true,
              }),
              ...(visibilityAtRequest.groupInactive ===
                revision.groupInactive && {
                groupInactive: result.pinGroupInactive === true,
              }),
              ...(visibilityAtRequest.temporarilyHidden ===
                revision.temporarilyHidden && {
                temporarilyHidden: result.pinTemporarilyHidden === true,
              }),
            });
          }
          if (
            (replacedWhileLoading() ||
              sameImageSource(loaded, pendingPinReplacement.current)) &&
            (!result || result.imageId === loaded?.imageId)
          )
            return;
          // A load can be superseded before native sends the retirement token.
          if (!pinned && loaded && result === null && !idleGeneration) return;
          if (
            result &&
            typeof result.error !== "string" &&
            loaded &&
            loaded.imageId === result.imageId &&
            loaded.pngBase64 === result.pngBase64 &&
            sameGifAnimation(loaded.gifAnimation, result.gifAnimation)
          ) {
            if (loaded.canCopySourceText !== result.canCopySourceText)
              setImage((current) =>
                current && sameImageSource(current, result)
                  ? { ...current, canCopySourceText: result.canCopySourceText }
                  : current,
              );
            return;
          }
          if (!pinned) setPreparing(true);
          ++gifEpoch.current;
          setGifPlayback(undefined);
          setGifSpeed(1);
          setGifSpeedHint(0);
          setGifOutputOpen(false);
          if (
            loaded?.gifAnimation &&
            result &&
            typeof result.error !== "string" &&
            result.imageId === loaded.imageId &&
            !result.gifAnimation
          ) {
            replacedPinSource.current = {
              imageId: result.imageId,
              pngBase64: result.pngBase64,
              kind: "freeze",
            };
            shownImage.current = undefined;
            setSourceGeneration((previous) => previous + 1);
          } else replacedPinSource.current = undefined;
          setColorCardError("");
          setThumbnailError("");
          setPinCrop(undefined);
          setThumbnailCropConfirmation(undefined);
          setPinColor(undefined);
          resetMagnifier();
          setClipboardFeedback(undefined);
          cropGesture.current = undefined;
          releaseRightRegionGesture(true);
          setHandoff(false);
          setTextToolsOpen(false);
          if (result === null) {
            shownImage.current = undefined;
            setImageId(null);
            if (idleGeneration) {
              if (loaded?.imageId && annotations.current) {
                retiredHistory.current = {
                  imageId: loaded.imageId,
                  history: annotations.current.history(),
                };
              }
              const images = new Set(readyInFlight.current);
              if (loaded) images.add(loaded);
              retiringView.current = { generation: idleGeneration, images };
              flushSync(() => setImage(undefined));
              acknowledgeIdle();
            } else setImage(undefined);
            setUploadFallback(null);
            setRecent(undefined);
            setFailedReady(undefined);
            setError("");
            setMessage("");
            setCanSkipCopy(false);
            return;
          }
          setUploadFallback(null);
          setImageId(result.imageId ?? null);
          setPinSettingsOpen(false);
          setPinGroupMove(undefined);
          setPinVisibilityOpen(false);
          setPreciseZoomDraft(undefined);
          setPreciseZoomFeedback(undefined);
          if (typeof result.error === "string") {
            setImage(undefined);
            setRecent(undefined);
            setError(result.error);
            setCanSkipCopy(result.imageId !== null);
            setFailedReady({ imageId: result.imageId });
            return;
          }
          const history = retiredHistory.current;
          retiredHistory.current = undefined;
          setImage(
            history && history.imageId === result.imageId
              ? { ...result, restoredHistory: history.history }
              : result,
          );
          const [, , toolbarWidth = 0, toolbarHeight = 0] =
            result.layout?.toolbar ?? [];
          pinToolbarOpen.current =
            pinned && toolbarWidth > 0 && toolbarHeight > 0;
          setAnnotationOpen(!pinned || pinToolbarOpen.current);
          setFailedReady(undefined);
          setError("");
          setMessage("");
          setCanSkipCopy(false);
          setRecent(undefined);
        }
      } catch (cause) {
        if (
          active &&
          current === sequence &&
          !replacedWhileLoading() &&
          !pendingPinReplacement.current
        ) {
          ++gifEpoch.current;
          setGifPlayback(undefined);
          setGifSpeed(1);
          setGifSpeedHint(0);
          setGifOutputOpen(false);
          replacedPinSource.current = undefined;
          setColorCardError("");
          setImageId(null);
          setImage(undefined);
          setThumbnailError("");
          setPinCrop(undefined);
          setThumbnailCropConfirmation(undefined);
          setPinColor(undefined);
          resetMagnifier();
          setClipboardFeedback(undefined);
          cropGesture.current = undefined;
          releaseRightRegionGesture(true);
          setTextToolsOpen(false);
          setUploadFallback(null);
          setError(String(cause));
          setCanSkipCopy(false);
          setRecent(undefined);
          // Without a verified identity, return to the main window instead.
          setFailedReady({ imageId: null });
        }
      } finally {
        if (release) {
          if (consumedGeneration)
            await invoke("image_init", { consumedGeneration }).catch(() => {});
          pendingImageLoad.current = undefined;
          release();
          acknowledgeIdle();
        }
      }
    }
    const reload = () => load();
    reloadPinImage.current = reload;
    const unlisten = listen<string | null>(
      "pinora://preview-changed",
      (event) => {
        const idleGeneration = event?.payload ?? undefined;
        if (!pinned || !idleGeneration) void load(idleGeneration);
      },
      target,
    );
    const unlistenClose = listen<PinWindowEvent | null>(
      "pinora://close-requested",
      (event) => {
        if (!active || (pinned && event?.payload?.label !== ownLabel)) return;
        if (pinned) {
          if (movingPinGroup.current) {
            // Native movement revalidates any pending close before committing.
            deferredPinGroupClose.current = true;
            return;
          }
          const nativeCloseImageId = currentId.current;
          void invoke("close_image", { acknowledge: true }).catch(() => {});
          if (
            pinSuspension.current.closed ||
            pinSuspension.current.groupInactive
          )
            return;
          const closePin = () => close({ nativeCloseImageId });
          if (working.current) queuedPinClose.current = closePin;
          else closePin();
          return;
        }
        if (!readyInFlight.current.size && !scrollCaptureInFlight.current)
          close();
      },
      target,
    );
    const unlistenReplacement = pinned
      ? undefined
      : listen<[string, string]>(
          "pinora://replacement-requested",
          ({ payload }) => {
            const [requestId, imageId] = payload;
            const reply = async (error?: string) => {
              let timer: number | undefined;
              try {
                await Promise.race([
                  invoke<void>("replacement_ready", {
                    requestId,
                    imageId,
                    error,
                  }),
                  new Promise<never>((_, reject) => {
                    timer = window.setTimeout(
                      () => reject(new Error("等待上一张截图暂存超时。")),
                      30_000,
                    );
                  }),
                ]);
              } finally {
                window.clearTimeout(timer);
              }
            };
            const showError = (error: string) => {
              if (active && currentId.current === imageId) setError(error);
            };
            if (
              readyInFlight.current.size ||
              working.current ||
              currentId.current !== imageId
            ) {
              void reply("上一张截图仍在处理，请稍后重试。").catch(showError);
              return;
            }
            void run(async () => {
              try {
                await flushAnnotations();
              } catch (cause) {
                await reply(String(cause));
                throw cause;
              }
              await reply();
            }, showError);
          },
        );
    const unlistenPin = pinned
      ? undefined
      : listen("pinora://pin-requested", () => {
          if (!readyInFlight.current.size && !scrollCaptureInFlight.current)
            pin();
        });
    const unlistenRecent = pinned
      ? undefined
      : listen("pinora://recent-changed", () =>
          refreshRecent(currentId.current),
        );
    void unlistenClose.catch((cause: unknown) => {
      if (active) setError(String(cause));
    });
    void unlistenReplacement?.catch((cause: unknown) => {
      if (active) setError(String(cause));
    });
    // Subscribe before loading; a reused result window can receive another image.
    void unlisten
      .then(() => {
        if (active) void load();
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(String(cause));
          void load();
        }
      });
    surface.current?.focus();
    return () => {
      active = false;
      if (reloadPinImage.current === reload) reloadPinImage.current = undefined;
      feedbackRequests.current++;
      void unlisten.then((stop) => stop()).catch(() => {});
      void unlistenClose.then((stop) => stop()).catch(() => {});
      void unlistenRecent?.then((stop) => stop()).catch(() => {});
      void unlistenPin?.then((stop) => stop()).catch(() => {});
      void unlistenReplacement?.then((stop) => stop()).catch(() => {});
      for (const subscription of pinVisibilitySubscriptions)
        void subscription.then((stop) => stop()).catch(() => {});
    };
  }, [
    acknowledgeIdle,
    close,
    pin,
    pinned,
    ready,
    refreshRecent,
    releaseRightRegionGesture,
    resetMagnifier,
    retry,
    run,
    flushAnnotations,
    updatePinSuspension,
  ]);

  const orientation = image?.orientation;
  const transformed =
    orientation && (orientation.mirrored || orientation.quarterTurns !== 0);
  const colorFilters = image?.colorFilters;
  const colorFilter = [
    colorFilters?.grayscale && "grayscale(1)",
    colorFilters?.inverted && "invert(1)",
  ]
    .filter(Boolean)
    .join(" ");
  const viewWidth = image?.layout?.image[2] ?? imageWidth ?? 1;
  const viewHeight = image?.layout?.image[3] ?? imageHeight ?? 1;
  const sourceWidth = imageWidth ?? 1;
  const sourceHeight = imageHeight ?? 1;
  const unitsToPixels = image?.physicalPixels ? 1 : pixelRatio;
  const displayedWidth = image?.layout
    ? Math.round(viewWidth * unitsToPixels)
    : Math.round(sourceWidth * ((zoomPercent ?? 100) / 100));
  const displayedHeight = image?.layout
    ? Math.round(viewHeight * unitsToPixels)
    : Math.round(sourceHeight * ((zoomPercent ?? 100) / 100));
  const displayedPercent =
    Math.min(displayedWidth / sourceWidth, displayedHeight / sourceHeight) *
    100;
  const preciseZoomSeed =
    preciseZoomMode === "width"
      ? String(displayedWidth)
      : preciseZoomMode === "height"
        ? String(displayedHeight)
        : displayedPercent < 0.01
          ? String(Number(displayedPercent.toPrecision(3)))
          : String(Number(displayedPercent.toFixed(2)));
  const preciseZoomValue = preciseZoomDraft ?? preciseZoomSeed;
  const changedZoom = Number(preciseZoomValue) !== Number(preciseZoomSeed);

  function applyPreciseZoom() {
    if (
      !pinned ||
      !image ||
      preparing ||
      regionThumbnailActive ||
      !changedZoom ||
      working.current
    )
      return;
    const input = Number(preciseZoomValue);
    const sizeInput = preciseZoomMode !== "percent";
    const sourceLength =
      preciseZoomMode === "width" ? sourceWidth : sourceHeight;
    const percent = !sizeInput ? input : (input / sourceLength) * 100;
    if (
      !Number.isFinite(input) ||
      input <= 0 ||
      (sizeInput && !Number.isSafeInteger(input))
    ) {
      setError(
        sizeInput ? "请输入大于零的整数像素尺寸。" : "请输入大于零的缩放比例。",
      );
      return;
    }
    if (percent > maximumPinZoom) {
      setError(`请输入不超过原图 ${maximumPinZoom}% 的缩放比例或尺寸。`);
      return;
    }
    if (sizeInput) {
      const maximum = Math.max(
        1,
        Math.round(
          (sourceLength / Math.max(sourceWidth, sourceHeight)) * maximumPinSide,
        ),
      );
      if (input > maximum) {
        setError(`当前贴图的该边最长可设为 ${maximum} px。`);
        return;
      }
    }
    // The draft must survive collapsing and reopening the native controls on failure.
    setPreciseZoomDraft(preciseZoomValue);
    resizePin({ percent });
  }

  function toggleThumbnail() {
    if (
      !pinned ||
      !image ||
      gifAnimation ||
      preparing ||
      inputLocked ||
      working.current
    )
      return;
    resizePin({ thumbnail: !isThumbnail });
  }

  function resizePin(change: PinResize, onError?: (message: string) => void) {
    const thumbnailResize = !("percent" in change);
    if (thumbnailResize) setThumbnailError("");
    void run(
      async () => {
        if (!currentImage.current) return;
        const requestedId = currentId.current;
        const regionResize =
          "thumbnailRegion" in change ||
          ("thumbnail" in change &&
            currentImage.current.thumbnailRegion !== undefined);
        const isCurrent = () =>
          mounted.current && currentId.current === requestedId;
        let collapsed = false;
        setZoomError("");
        pinResizeInFlight.current = true;
        try {
          await settleWheelZoom.current?.();
          if (!isCurrent()) return;
          await flushAnnotations();
          if (!isCurrent()) return;
          if (pinToolbarOpen.current) {
            await setPinToolbar(false);
            collapsed = true;
          }
          if (!isCurrent()) return;
          const actual = await invoke<number>("image_zoom", change);
          if (!isCurrent()) return;
          setZoomError("");
          setZoomPercent(actual);
          setPreciseZoomFeedback(actual);
          setPreciseZoomDraft(undefined);
          if (thumbnailResize) {
            setImage((current) =>
              current && current.imageId === requestedId
                ? {
                    ...current,
                    thumbnail: "thumbnail" in change ? change.thumbnail : true,
                    thumbnailRegion:
                      "thumbnailRegion" in change
                        ? change.thumbnailRegion
                        : undefined,
                    // The collapsed region and restored pin fill the new native client area.
                    layout: regionResize ? null : current.layout,
                  }
                : current,
            );
            if ("thumbnailRegion" in change) setPinCrop(undefined);
            surface.current?.focus({ preventScroll: true });
          }
        } catch (cause) {
          if (!isCurrent()) return;
          if (collapsed) {
            try {
              await setPinToolbar(true);
              setPinSettingsOpen(pinSettingsOpen);
              setTextToolsOpen(textToolsOpen);
            } catch (recovery) {
              if (!isCurrent()) return;
              throw new Error(
                `${String(cause)}。无法重新打开贴图设置：${String(recovery)}`,
                { cause: recovery },
              );
            }
          }
          throw cause;
        } finally {
          pinResizeInFlight.current = false;
        }
      },
      onError ?? (thumbnailResize ? setThumbnailError : setError),
    );
  }

  function openThumbnailCrop() {
    const source = currentImage.current;
    if (
      !pinned ||
      !source?.imageId ||
      !source.thumbnailRegion ||
      preparing ||
      inputLocked ||
      pinModeActive ||
      working.current
    )
      return;
    const openedToolbar = !pinToolbarOpen.current;
    setThumbnailError("");
    void run(async () => {
      if (openedToolbar) await setPinToolbar(true);
      if (mounted.current && sameImageSource(currentImage.current, source))
        setThumbnailCropConfirmation({ source, openedToolbar });
    }, setThumbnailError);
  }

  function cancelThumbnailCrop() {
    if (!thumbnailCrop || working.current) return;
    const { openedToolbar, source } = thumbnailCrop;
    void run(
      async () => {
        if (openedToolbar) await setPinToolbar(false);
        if (mounted.current && sameImageSource(currentImage.current, source)) {
          setThumbnailCropConfirmation(undefined);
          surface.current?.focus({ preventScroll: true });
        }
      },
      (error) =>
        setThumbnailCropConfirmation((current) =>
          current?.source === source ? { ...current, error } : current,
        ),
    );
  }

  function confirmThumbnailCrop() {
    const source = thumbnailCrop?.source;
    const sourceId = source?.imageId;
    if (!sourceId || !source || working.current || inputLocked) return;
    const isCurrent = () =>
      mounted.current && sameImageSource(currentImage.current, source);
    setThumbnailCropConfirmation(
      (current) => current && { ...current, error: undefined },
    );
    void run(
      async () => {
        pendingPinReplacement.current = source;
        try {
          await flushAnnotations();
          if (!isCurrent()) return;
          const result = await invoke<
            PinTransformResult & {
              replacement: Pick<ImageCapture, "width" | "height" | "pngBase64">;
            }
          >("transform_pin", { cropThumbnail: true, imageId: sourceId });
          if (!isCurrent() || !currentImage.current) return;
          if (!result.replacement) throw new Error("未能读取裁剪后的贴图。");
          const next: ImageCapture = {
            ...currentImage.current,
            ...result.replacement,
            orientation: result.orientation,
            colorFilters: result.colorFilters,
            layout: result.layout,
            thumbnail: false,
            thumbnailRegion: undefined,
            croppedPin: true,
            colorCard: undefined,
            canCopySourceText: undefined,
            annotations: undefined,
            restoredHistory: undefined,
            initialAction: undefined,
          };
          replacedPinSource.current = {
            imageId: sourceId,
            pngBase64: next.pngBase64,
            kind: "crop",
          };
          shownImage.current = undefined;
          resetMagnifier();
          setClipboardFeedback(undefined);
          setColorCardError("");
          setThumbnailError("");
          setZoomError("");
          setZoomVisible(false);
          setZoomPercent(undefined);
          setPreciseZoomDraft(undefined);
          setPreciseZoomFeedback(undefined);
          setPinColor(undefined);
          setPinCrop(undefined);
          setUploadFallback(null);
          appliedRatio.current = window.devicePixelRatio;
          flushSync(() => {
            setPixelRatio(window.devicePixelRatio);
            setImage(next);
            setSourceGeneration((previous) => previous + 1);
            setThumbnailCropConfirmation(undefined);
          });
          await decodeReplacedPreview(next, croppedPreviewError);
        } finally {
          if (pendingPinReplacement.current === source)
            pendingPinReplacement.current = undefined;
        }
      },
      (error) => {
        if (isCurrent())
          setThumbnailCropConfirmation((current) =>
            current?.source === source ? { ...current, error } : current,
          );
      },
    );
  }

  function openPinSelection(start: (sourceId: string) => void) {
    if (
      !pinned ||
      !imageId ||
      gifAnimation ||
      preparing ||
      inputLocked ||
      working.current ||
      regionThumbnailActive
    )
      return;
    resetMagnifier();
    setClipboardFeedback(undefined);
    void run(async () => {
      pinResizeInFlight.current = true;
      try {
        await settleWheelZoom.current?.();
        if (!mounted.current || currentId.current !== imageId) return;
        dragOrigin.current = null;
        start(imageId);
      } finally {
        pinResizeInFlight.current = false;
      }
    });
  }

  function openCrop(purpose: PinCropState["purpose"]) {
    openPinSelection((imageId) => {
      setCropFrame(undefined);
      setPinCrop({ imageId, purpose });
    });
  }

  function openColorPicker() {
    openPinSelection((imageId) => setPinColor({ imageId, format: "hex" }));
  }

  function exitColorPicker() {
    resetMagnifier();
    setPinColor(undefined);
    surface.current?.focus({ preventScroll: true });
  }

  function updatePicker(change: Omit<Partial<PinColorState>, "imageId">) {
    setPinColor((current) => current && { ...current, ...change });
  }

  function setPickerFormat(format: ColorFormat) {
    if (working.current) return;
    updatePicker({ format, copied: undefined, error: undefined });
  }

  function pinColorPixel(event: ClientPoint) {
    const viewport = pinImageViewport();
    if (
      !viewport ||
      !imageWidth ||
      !imageHeight ||
      !(
        event.clientX >= viewport.x &&
        event.clientX < viewport.x + viewport.width &&
        event.clientY >= viewport.y &&
        event.clientY < viewport.y + viewport.height
      )
    )
      return;
    return {
      x: Math.min(
        imageWidth - 1,
        Math.floor(
          ((event.clientX - viewport.x) * imageWidth) / viewport.width,
        ),
      ),
      y: Math.min(
        imageHeight - 1,
        Math.floor(
          ((event.clientY - viewport.y) * imageHeight) / viewport.height,
        ),
      ),
    };
  }

  const magnifierAvailable =
    pinned &&
    !!imageId &&
    !gifAnimation &&
    !preparing &&
    !busy &&
    !cropActive &&
    !regionThumbnailActive &&
    !textToolsOpen &&
    !uploadFallback &&
    failedReady?.imageId !== imageId;
  const visibleMagnifier =
    magnifierAvailable &&
    magnifier?.layout === image?.layout &&
    magnifier?.orientation === image?.orientation
      ? magnifier
      : undefined;
  function pointMagnifier(cursor: ClientPoint) {
    const pixel = pinColorPixel(cursor);
    if (!pixel) {
      hideMagnifier();
      return;
    }
    magnifierCursor.current = cursor;
    if (magnifierHeld.current) {
      const shown = shownImage.current;
      const source =
        shown?.imageId === imageId && shown?.pngBase64 === image?.pngBase64
          ? annotations.current?.pixelSource()
          : undefined;
      setMagnifier(
        source
          ? {
              cursor,
              pixel,
              source,
              layout: image?.layout,
              orientation: image?.orientation,
            }
          : undefined,
      );
    }
  }

  function trackMagnifier(
    event: ClientPoint & {
      altKey: boolean;
      buttons: number;
      target: EventTarget;
    },
    released = false,
  ) {
    if (
      !magnifierAvailable ||
      working.current ||
      pinResizeInFlight.current ||
      pendingWheelZoom.current ||
      (!released && dragOrigin.current) ||
      event.buttons ||
      !(event.target instanceof Element) ||
      !event.target.closest(".image-surface,.pin-color-overlay") ||
      event.target.closest(editablePinControl) ||
      document.activeElement?.closest(editablePinControl)
    ) {
      hideMagnifier();
      return;
    }
    if (!event.altKey && magnifierHeld.current) releaseMagnifier();
    pointMagnifier({ clientX: event.clientX, clientY: event.clientY });
  }

  function updateColorPoint(point?: ImagePoint) {
    setPinColor((current) => {
      if (
        !current ||
        (current.point?.x === point?.x && current.point?.y === point?.y)
      )
        return current;
      return { ...current, point };
    });
  }

  function copyPinColor(
    point: ImagePoint | undefined = picker?.point,
    fromMagnifier = false,
  ) {
    if (
      !point ||
      !imageId ||
      (!picker && !fromMagnifier) ||
      inputLocked ||
      working.current
    )
      return;
    const sourceId = imageId;
    const sourcePng = image?.pngBase64;
    const sameSource = () =>
      mounted.current &&
      currentId.current === sourceId &&
      currentImage.current?.pngBase64 === sourcePng;
    const format = picker?.format ?? "hex";
    if (picker) updatePicker({ error: undefined });
    else setClipboardFeedback(undefined);
    void run(
      async () => {
        await flushAnnotations();
        if (!sameSource()) return;
        const value = await invoke<string>("copy_preview", {
          imageId: sourceId,
          colorSample: { ...point, format },
        });
        if (sameSource()) {
          if (picker) updatePicker({ copied: { point, value, format } });
          else setClipboardFeedback({ message: `已复制颜色 ${value}` });
        }
      },
      (error) => {
        if (sameSource()) {
          if (picker) updatePicker({ error });
          else setClipboardFeedback({ message: error, failed: true });
        }
      },
    );
  }

  function updateCrop(change: Omit<Partial<PinCropState>, "imageId">) {
    setPinCrop((current) => current && { ...current, ...change });
  }

  function exitCrop() {
    const pointerId = cropGesture.current?.pointerId;
    cropGesture.current = undefined;
    if (
      pointerId !== undefined &&
      cropOverlay.current?.hasPointerCapture?.(pointerId)
    )
      cropOverlay.current.releasePointerCapture(pointerId);
    setPinCrop(undefined);
    surface.current?.focus({ preventScroll: true });
  }

  function confirmCrop() {
    if (!crop?.area || cropGesture.current || inputLocked || working.current)
      return;
    const { imageId: sourceId, area } = crop;
    updateCrop({ error: undefined });
    if (crop.purpose === "thumbnail") {
      submitRegionThumbnail(area, sourceId, (error) => updateCrop({ error }));
      return;
    }
    void run(
      async () => {
        await flushAnnotations();
        if (!mounted.current || currentId.current !== sourceId) return;
        await invoke("transform_pin", { crop: area, imageId: sourceId });
        if (mounted.current && currentId.current === sourceId) exitCrop();
      },
      (error) => {
        if (mounted.current && currentId.current === sourceId)
          updateCrop({ error });
      },
    );
  }

  function orientedPinPoint(
    event: { clientX: number; clientY: number },
    viewport: PinCropRect,
  ): ImagePoint {
    const width = imageWidth ?? 0;
    const height = imageHeight ?? 0;
    return {
      x: Math.max(
        0,
        Math.min(
          width,
          ((event.clientX - viewport.x) * width) / viewport.width,
        ),
      ),
      y: Math.max(
        0,
        Math.min(
          height,
          ((event.clientY - viewport.y) * height) / viewport.height,
        ),
      ),
    };
  }

  function submitRegionThumbnail(
    area: PinCropRect,
    sourceId: string,
    reportError: (message: string) => void = setThumbnailError,
  ) {
    if (area.width === imageWidth && area.height === imageHeight) {
      reportError("请选择小于整张贴图的区域。");
      return;
    }
    resizePin({ thumbnailRegion: area, imageId: sourceId }, reportError);
  }

  function togglePinContextToolbar() {
    if (!pinned || inputLocked || pinModeActive) return;
    void run(async () => {
      const open = !annotationOpen;
      if (!open) await flushAnnotations();
      await setPinToolbar(open);
    });
  }

  function beginRightRegionGesture(event: PointerEvent<HTMLDivElement>) {
    suppressRightContext.current = false;
    if (
      event.button !== 2 ||
      event.altKey ||
      event.ctrlKey ||
      event.metaKey ||
      event.shiftKey ||
      !pinned ||
      !imageId ||
      gifAnimation ||
      isThumbnail ||
      preparing ||
      inputLocked ||
      pinModeActive ||
      working.current ||
      dragOrigin.current ||
      pendingWheelZoom.current ||
      rightRegionGesture.current ||
      !(event.target instanceof Element) ||
      !isImageGestureTarget(event.target)
    )
      return;
    const viewport = pinImageViewport();
    const { clientX, clientY } = event;
    if (
      !viewport ||
      clientX < viewport.x ||
      clientX >= viewport.x + viewport.width ||
      clientY < viewport.y ||
      clientY >= viewport.y + viewport.height
    )
      return;
    void settleWheelZoom.current?.();
    rightRegionGesture.current = {
      pointerId: event.pointerId,
      imageId,
      target: event.target,
      cursor: { clientX, clientY },
      start: orientedPinPoint(event, viewport),
      dragged: false,
      contextMenuPending: false,
    };
    event.target.setPointerCapture?.(event.pointerId);
  }

  function rightRegionMoved(event: ClientPoint, gesture: RightRegionGesture) {
    return (
      Math.hypot(
        event.clientX - gesture.cursor.clientX,
        event.clientY - gesture.cursor.clientY,
      ) >= rightRegionDragThreshold
    );
  }

  function updateRightRegionGesture(event: PointerEvent<HTMLDivElement>) {
    const gesture = rightRegionGesture.current;
    if (!gesture || gesture.pointerId !== event.pointerId) return;
    if (!gesture.dragged && !rightRegionMoved(event, gesture)) return;
    const viewport = pinImageViewport();
    if (!viewport) return;
    if (!gesture.dragged) {
      gesture.dragged = true;
      setThumbnailError("");
      setCropFrame(undefined);
    }
    setPinCrop({
      imageId: gesture.imageId,
      purpose: "thumbnail",
      area: pinCropSelection(gesture.start, orientedPinPoint(event, viewport)),
      dragging: true,
      rightDrag: true,
    });
  }

  function finishRightRegionGesture(event: PointerEvent<HTMLDivElement>) {
    const gesture = rightRegionGesture.current;
    if (!gesture || gesture.pointerId !== event.pointerId) return;
    releaseRightRegionGesture();
    if (!gesture.dragged && !rightRegionMoved(event, gesture)) {
      if (gesture.contextMenuPending) {
        suppressRightContext.current = true;
        togglePinContextToolbar();
      }
      return;
    }
    event.preventDefault();
    suppressRightContext.current = true;
    setPinCrop((current) => (current?.rightDrag ? undefined : current));
    if (working.current || currentId.current !== gesture.imageId) return;
    const viewport = pinImageViewport();
    const area =
      viewport &&
      pinCropSelection(gesture.start, orientedPinPoint(event, viewport));
    if (area) submitRegionThumbnail(area, gesture.imageId);
  }

  function cancelCropGesture(pointerId: number) {
    const gesture = cropGesture.current;
    if (!gesture || gesture.pointerId !== pointerId) return;
    cropGesture.current = undefined;
    updateCrop({ area: gesture.previous, dragging: false });
  }

  const cropArea = crop?.area;
  const thumbnailSelection = crop?.purpose === "thumbnail";
  const displayedAspect = thumbnailRegion
    ? ((regionViewportAspect ??
        thumbnailRegion.height / thumbnailRegion.width) *
        (sourceHeight / thumbnailRegion.height)) /
      (sourceWidth / thumbnailRegion.width)
    : viewHeight / viewWidth;
  const thumbnailSourceStyle: CSSProperties | undefined = thumbnailRegion && {
    left: `${(-thumbnailRegion.x / thumbnailRegion.width) * 100}%`,
    top: `${(-thumbnailRegion.y / thumbnailRegion.height) * 100}%`,
    width: `${(sourceWidth / thumbnailRegion.width) * 100}%`,
    height: `${(sourceHeight / thumbnailRegion.height) * 100}%`,
  };
  const cropFrameStyle = cropFrame && {
    left: `${cropFrame.x * 100}%`,
    top: `${cropFrame.y * 100}%`,
    width: `${cropFrame.width * 100}%`,
    height: `${cropFrame.height * 100}%`,
  };
  const cropSelectionStyle =
    cropArea && imageWidth && imageHeight
      ? {
          left: `${(cropArea.x / imageWidth) * 100}%`,
          top: `${(cropArea.y / imageHeight) * 100}%`,
          width: `${(cropArea.width / imageWidth) * 100}%`,
          height: `${(cropArea.height / imageHeight) * 100}%`,
        }
      : undefined;
  const pinGroupMoveControl = pinned && (
    <IconButton
      id="pin-group-move-trigger"
      label="移动到分组"
      path="M3 7h7l2 2h9v11H3zM8 14h9m-3-3 3 3-3 3"
      data-pin-group-move
      data-annotation-text-appearance
      data-annotation-step-series
      aria-expanded={pinGroupMoveOpen}
      aria-controls={pinGroupMoveOpen ? "pin-group-move" : undefined}
      disabled={pinWorkspaceControlsDisabled}
      onPointerDown={(event) => {
        if (event.button === 0)
          event.currentTarget.focus({ preventScroll: true });
      }}
      onClick={pinGroupMoveOpen ? dismissPinGroupMove : readPinGroupTargets}
    />
  );
  const pinVisibilityControl = pinned && (
    <IconButton
      label="贴图显隐"
      path="M2 12s4-6 10-6 10 6 10 6-4 6-10 6S2 12 2 12zm7 0a3 3 0 1 0 6 0 3 3 0 0 0-6 0z"
      data-pin-visibility-controls
      data-annotation-text-appearance
      data-annotation-step-series
      aria-expanded={pinVisibilityOpen}
      aria-controls={pinVisibilityOpen ? "pin-visibility-options" : undefined}
      disabled={pinWorkspaceControlsDisabled}
      onPointerDown={(event) => {
        if (event.button === 0)
          event.currentTarget.focus({ preventScroll: true });
      }}
      onClick={() => {
        setPinSettingsOpen(false);
        setGifOutputOpen(false);
        setPinVisibilityOpen((open) => !open);
      }}
    />
  );

  return (
    <div
      ref={surface}
      tabIndex={0}
      className={`image-window ${pinned ? "pinned" : "editor"} ${!regionThumbnailActive && image?.physicalPixels && image.layout?.image[2] === imageWidth && image.layout?.image[3] === imageHeight ? "source-pixels" : ""}`}
      style={
        {
          ...(preparing && { visibility: "hidden" }),
          "--source-width": `${image?.width ?? 0}px`,
          "--source-height": `${image?.height ?? 0}px`,
          "--source-scale": 1 / pixelRatio,
        } as CSSProperties
      }
      aria-label={
        gifAnimation
          ? "GIF 贴图，空格播放或暂停，1 上一帧，2 下一帧，滚轮或加减键调速，右键打开操作栏"
          : colorActive
            ? "贴图取色，按住 Alt 放大像素，点击或按 C 复制颜色，Shift 切换格式，Esc 退出"
            : cropActive
              ? thumbnailSelection
                ? "区域缩略图，拖动框选，Enter 确认，Esc 取消"
                : "裁剪贴图，拖动框选，Enter 创建新贴图，Esc 取消"
              : pinned
                ? regionThumbnailActive
                  ? "区域缩略贴图，拖动移动，双击或 Enter 恢复，Q 裁剪此贴图，Esc 关闭，右键打开操作栏。复制和保存使用完整贴图。"
                  : isThumbnail
                    ? "缩略贴图，按住 Alt 放大像素，拖动移动，滚轮缩放，双击恢复贴图尺寸，Esc 关闭，右键打开操作栏"
                    : "贴图，按住 Alt 放大像素，拖动移动，右键拖动创建区域缩略图，滚轮缩放，Shift+双击缩略显示，双击空白或 Esc 关闭，右键打开操作栏，双击标注编辑"
                : "截图操作"
      }
      aria-busy={inputLocked}
      inert={inputLocked}
      data-pin-selected={pinned && !!image && pinSelected ? true : undefined}
      onPointerOver={trackMagnifier}
      onPointerMoveCapture={(event) => {
        const selection = pinSelectionPress.current;
        if (selection && selection.pointerId === event.pointerId) {
          selection.moved ||=
            Math.hypot(
              event.clientX - selection.x,
              event.clientY - selection.y,
            ) >= 3;
          event.stopPropagation();
        } else if (rightRegionGesture.current) updateRightRegionGesture(event);
        else trackMagnifier(event);
      }}
      onPointerDownCapture={(event) => {
        pinSelectionPress.current = undefined;
        resetMagnifier();
        if (
          event.button === 0 &&
          event.isPrimary !== false &&
          (!event.pointerType || event.pointerType === "mouse") &&
          hasPinSelectionModifier(event) &&
          isPinSelectionSurface(event.target) &&
          canUsePinSelectionGesture()
        ) {
          pinSelectionPress.current = {
            pointerId: event.pointerId,
            x: event.clientX,
            y: event.clientY,
            moved: false,
            released: false,
          };
          event.preventDefault();
          event.stopPropagation();
          surface.current?.focus({ preventScroll: true });
          return;
        }
        beginRightRegionGesture(event);
      }}
      onPointerUpCapture={(event) => {
        const selection = pinSelectionPress.current;
        if (selection && selection.pointerId === event.pointerId) {
          selection.released =
            !selection.moved &&
            Math.hypot(
              event.clientX - selection.x,
              event.clientY - selection.y,
            ) < 3 &&
            hasPinSelectionModifier(event) &&
            isPinSelectionSurface(event.target) &&
            canUsePinSelectionGesture();
          event.preventDefault();
          event.stopPropagation();
        } else if (rightRegionGesture.current) finishRightRegionGesture(event);
        else trackMagnifier(event, true);
      }}
      onPointerCancel={(event) => {
        if (pinSelectionPress.current?.pointerId === event.pointerId)
          pinSelectionPress.current = undefined;
        if (rightRegionGesture.current?.pointerId === event.pointerId)
          releaseRightRegionGesture(true);
        resetMagnifier();
      }}
      onLostPointerCapture={(event) => {
        if (rightRegionGesture.current?.pointerId === event.pointerId)
          releaseRightRegionGesture(true);
      }}
      onPointerLeave={() => {
        pinSelectionPress.current = undefined;
        hideMagnifier();
      }}
      onWheelCapture={resetMagnifier}
      onFocusCapture={(event) => {
        if (event.target.closest(editablePinControl)) resetMagnifier();
      }}
      onBlurCapture={(event) => {
        // Inert can blur the inline annotation without the user's intent to finish it.
        const lostWindowFocus =
          pinned && event.relatedTarget === null && !document.hasFocus();
        if (
          lostWindowFocus &&
          !parkedFocus.current &&
          event.target instanceof HTMLElement
        )
          parkedFocus.current = event.target;
        if (parkingPin.current || suspendedPin.current || lostWindowFocus)
          event.stopPropagation();
      }}
      onClickCapture={(event) => {
        const selection = pinSelectionPress.current;
        pinSelectionPress.current = undefined;
        if (selection) {
          consumedSelectionClick.current = true;
          event.preventDefault();
          event.stopPropagation();
          if (
            selection.released &&
            event.detail <= 1 &&
            isPinSelectionSurface(event.target) &&
            canUsePinSelectionGesture()
          )
            runPinWorkspaceAction("togglePinSelection");
          return;
        }
        if (event.detail <= 1) consumedSelectionClick.current = false;
        // Match the outgoing toolbar's appearance while blocking input during the handoff.
        if (inputLocked || suspendedPin.current) {
          event.preventDefault();
          event.stopPropagation();
          return;
        }
        if (pinModeActive) {
          pickerShiftTap.current = false;
          return;
        }
        const target = event.target as Element;
        if (
          pinVisibilityOpen &&
          !target.closest("[data-pin-visibility-controls]")
        )
          setPinVisibilityOpen(false);
        if (
          pinGroupMove &&
          !movingPinGroup.current &&
          !target.closest("[data-pin-group-move]")
        )
          setPinGroupMove(undefined);
        if (target.closest(".annotation-primary")) setPinSettingsOpen(false);
        if (!target.closest(".text-tools-trigger, .text-tools-panel"))
          setTextToolsOpen(false);
      }}
      onKeyDownCapture={(event) => {
        if (suspendedPin.current) {
          event.preventDefault();
          event.stopPropagation();
        } else if (
          pinGroupMoveOpen &&
          event.key === "Escape" &&
          !event.nativeEvent.isComposing &&
          event.nativeEvent.keyCode !== 229
        ) {
          event.preventDefault();
          event.stopPropagation();
          if (!working.current) dismissPinGroupMove();
        }
      }}
      onKeyDown={(event) => {
        if (inputLocked || event.defaultPrevented) return;
        const editable =
          event.target instanceof Element &&
          !!event.target.closest(editablePinControl);
        const composing =
          event.nativeEvent.isComposing || event.nativeEvent.keyCode === 229;
        if (
          !editable &&
          !composing &&
          event.key.toLowerCase() === "a" &&
          hasPinSelectionModifier(event) &&
          (event.target === surface.current ||
            isPinSelectionSurface(event.target)) &&
          canUsePinSelectionGesture()
        ) {
          event.preventDefault();
          if (!event.repeat) runPinWorkspaceAction("selectAllPins");
          return;
        }
        if (
          pinned &&
          event.key === "Escape" &&
          event.shiftKey &&
          !pinModeActive &&
          !rightRegionGesture.current &&
          !textToolsOpen &&
          !(uploadFallback && annotationOpen)
        ) {
          if (
            !editable &&
            !composing &&
            !event.altKey &&
            !event.ctrlKey &&
            !event.metaKey &&
            !event.getModifierState("AltGraph") &&
            !working.current
          ) {
            event.preventDefault();
            if (!event.repeat) close({ discard: true });
          }
          return;
        }
        if (gifAnimation) {
          if (
            editable ||
            composing ||
            event.altKey ||
            event.getModifierState("AltGraph")
          )
            return;
          if (event.ctrlKey || event.metaKey) {
            if (event.ctrlKey === event.metaKey || event.repeat) return;
            const key = event.key.toLowerCase();
            if (gifPlaying && key === "c" && !event.shiftKey) {
              if (copyGifAnimation()) event.preventDefault();
              return;
            }
            const command =
              key === "c" && !event.shiftKey
                ? "copy_preview"
                : key === "s"
                  ? event.shiftKey
                    ? "quick_save_preview"
                    : "save_preview"
                  : undefined;
            if (command && outputGifFrame(command)) event.preventDefault();
            return;
          }
          const speedDirection =
            event.key === "+" || event.code === "NumpadAdd"
              ? 1
              : event.key === "-" || event.code === "NumpadSubtract"
                ? -1
                : 0;
          if (speedDirection && (!event.shiftKey || event.key === "+")) {
            if (preparing || working.current) return;
            event.preventDefault();
            if (!event.repeat) stepGifSpeed(speedDirection);
            return;
          }
          if (event.shiftKey) return;
          if (event.key === "Escape" && !working.current) {
            event.preventDefault();
            if (!event.repeat) close();
          } else if (
            event.key === "1" ||
            event.key === "2" ||
            (event.key === " " && !(event.target instanceof HTMLButtonElement))
          ) {
            event.preventDefault();
            if (event.repeat) return;
            if (event.key === " ") toggleGifPlayback();
            else stepGif(event.key === "1" ? -1 : 1);
          }
          return;
        }
        if (confirmingThumbnailCrop) {
          if (!composing && event.key === "Escape") {
            event.preventDefault();
            if (!event.repeat) cancelThumbnailCrop();
          }
          return;
        }
        if (rightRegionGesture.current) {
          if (!composing && event.key === "Escape") {
            event.preventDefault();
            if (!event.repeat) releaseRightRegionGesture(true);
          }
          return;
        }
        if (
          event.key === "ContextMenu" ||
          (event.shiftKey && event.key === "F10")
        )
          suppressRightContext.current = false;
        const altKey =
          event.key === "Alt" ||
          event.code === "AltLeft" ||
          event.code === "AltRight";
        const magnifierShortcut =
          !editable &&
          !composing &&
          !event.ctrlKey &&
          !event.metaKey &&
          !event.shiftKey &&
          !event.getModifierState("AltGraph");
        if (
          altKey &&
          magnifierShortcut &&
          magnifierAvailable &&
          !working.current &&
          !dragOrigin.current &&
          !pinResizeInFlight.current &&
          !pendingWheelZoom.current
        ) {
          event.preventDefault();
          pickerShiftTap.current = false;
          if (!event.repeat) {
            magnifierHeld.current = true;
            setClipboardFeedback(undefined);
            if (magnifierCursor.current)
              pointMagnifier(magnifierCursor.current);
          }
          return;
        }
        if (
          magnifierShortcut &&
          visibleMagnifier &&
          magnifierHeld.current &&
          event.altKey &&
          (event.code === "KeyC" || event.key.toLowerCase() === "c")
        ) {
          event.preventDefault();
          if (!event.repeat) {
            const pixel = pinColorPixel(visibleMagnifier.cursor);
            if (
              pixel?.x === visibleMagnifier.pixel.x &&
              pixel.y === visibleMagnifier.pixel.y &&
              annotations.current?.pixelSource() === visibleMagnifier.source
            )
              copyPinColor(pixel, true);
            else hideMagnifier();
          }
          return;
        }
        if (
          magnifierHeld.current &&
          (editable ||
            composing ||
            event.ctrlKey ||
            event.metaKey ||
            event.key === "Tab" ||
            event.key === "Escape")
        )
          resetMagnifier();
        if (picker) {
          const plain = !event.altKey && !event.ctrlKey && !event.metaKey;
          if (event.key !== "Shift" || !plain) pickerShiftTap.current = false;
          if (composing) return;
          if (event.key === "Escape") {
            event.preventDefault();
            if (!working.current && !event.repeat) exitColorPicker();
          } else if (plain && event.key === "Shift") {
            if (!event.repeat && !working.current)
              pickerShiftTap.current = true;
          } else if (
            plain &&
            !event.shiftKey &&
            event.key.toLowerCase() === "c"
          ) {
            event.preventDefault();
            if (!event.repeat) copyPinColor();
          }
          return;
        }
        if (cropActive) {
          if (composing) return;
          if (event.key === "Escape") {
            event.preventDefault();
            if (!working.current && !event.repeat) exitCrop();
          } else if (
            event.key === "Enter" &&
            !(event.target instanceof HTMLButtonElement)
          ) {
            event.preventDefault();
            if (!event.repeat) confirmCrop();
          }
          return;
        }
        if (
          event.key === "Escape" &&
          textToolsOpen &&
          !event.nativeEvent.isComposing &&
          event.nativeEvent.keyCode !== 229
        ) {
          event.preventDefault();
          setTextToolsOpen(false);
          surface.current
            ?.querySelector<HTMLButtonElement>(".text-tools-trigger")
            ?.focus({ preventScroll: true });
          return;
        }
        if (
          event.key === "Escape" &&
          uploadFallback &&
          (!pinned || annotationOpen) &&
          !working.current
        ) {
          event.preventDefault();
          setUploadFallback(null);
          setMessage("");
          surface.current?.focus({ preventScroll: true });
          return;
        }
        if (editable) return;
        if (
          regionThumbnailActive &&
          !composing &&
          !event.shiftKey &&
          !event.altKey
        ) {
          if (
            !event.ctrlKey &&
            !event.metaKey &&
            event.key.toLowerCase() === "q"
          ) {
            event.preventDefault();
            if (!event.repeat) openThumbnailCrop();
            return;
          }
          if (
            event.key === "Enter" &&
            !event.ctrlKey &&
            !event.metaKey &&
            event.target === event.currentTarget
          ) {
            event.preventDefault();
            if (!event.repeat) toggleThumbnail();
            return;
          }
          if (
            (event.ctrlKey || event.metaKey) &&
            event.key.toLowerCase() === "s"
          ) {
            event.preventDefault();
            if (!event.repeat) save();
            return;
          }
        }
        if (
          (event.ctrlKey || event.metaKey) &&
          event.shiftKey &&
          !event.altKey &&
          !event.nativeEvent.isComposing &&
          event.nativeEvent.keyCode !== 229 &&
          event.key.toLowerCase() === "s"
        ) {
          event.preventDefault();
          if (!event.repeat) quickSave();
          return;
        }
        if (
          pinned &&
          !event.ctrlKey &&
          !event.metaKey &&
          !event.altKey &&
          !event.nativeEvent.isComposing &&
          !event.repeat
        ) {
          const shortcut = `${event.shiftKey ? "Shift+" : ""}${event.key.toUpperCase()}`;
          const transform = pinTransforms.find(
            (item) => item.shortcut === shortcut,
          );
          if (transform) {
            event.preventDefault();
            transformPin(transform.action);
            return;
          }
        }
        if (event.key === "Escape" && !working.current) {
          event.preventDefault();
          if (!pinned || !event.repeat) close();
        }
        if (
          (event.ctrlKey || event.metaKey) &&
          event.key.toLowerCase() === "c"
        ) {
          if (canCopySourceText && event.shiftKey) {
            if (
              event.altKey ||
              (event.ctrlKey && event.metaKey) ||
              event.getModifierState("AltGraph") ||
              composing ||
              event.repeat ||
              visibleMagnifier ||
              document.getSelection()?.isCollapsed === false ||
              !copySourceText()
            )
              return;
            event.preventDefault();
            return;
          }
          event.preventDefault();
          void run(async () => {
            setClipboardFeedback(undefined);
            await flushAnnotations();
            await invoke("copy_preview", { imageId: currentId.current });
            setMessage(
              regionThumbnailActive ? "已复制完整贴图。" : "已复制图片。",
            );
          });
        }
      }}
      onKeyUp={(event) => {
        if (
          event.key === "Alt" ||
          event.code === "AltLeft" ||
          event.code === "AltRight"
        )
          releaseMagnifier();
        if (event.key !== "Shift") return;
        const tap = pickerShiftTap.current;
        pickerShiftTap.current = false;
        if (
          tap &&
          picker &&
          !inputLocked &&
          !working.current &&
          !event.altKey &&
          !event.ctrlKey &&
          !event.metaKey &&
          !event.nativeEvent.isComposing
        )
          setPickerFormat(picker.format === "hex" ? "rgb" : "hex");
      }}
      onBlur={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget)) {
          pickerShiftTap.current = false;
          resetMagnifier();
          releaseRightRegionGesture(true);
        }
      }}
      onDoubleClickCapture={(event) => {
        if (suspendedPin.current || pinModeActive) {
          event.preventDefault();
          event.stopPropagation();
          return;
        }
        if (
          pinned &&
          isPinSelectionSurface(event.target) &&
          (consumedSelectionClick.current ||
            (hasPinSelectionModifier(event) && canUsePinSelectionGesture()))
        ) {
          consumedSelectionClick.current = false;
          event.preventDefault();
          event.stopPropagation();
          return;
        }
        if (
          pinned &&
          isImageGestureTarget(event.target) &&
          (isThumbnail ||
            (event.shiftKey &&
              !event.altKey &&
              !event.ctrlKey &&
              !event.metaKey))
        ) {
          event.preventDefault();
          event.stopPropagation();
          toggleThumbnail();
        }
      }}
      onDoubleClick={(event) => {
        if (pinned && isImageGestureTarget(event.target)) close();
      }}
      onContextMenuCapture={(event) => {
        if (
          !suppressRightContext.current &&
          !rightRegionGesture.current?.dragged
        )
          return;
        event.preventDefault();
        event.stopPropagation();
        suppressRightContext.current = false;
      }}
      onContextMenu={(event) => {
        event.preventDefault();
        const gesture = rightRegionGesture.current;
        if (gesture) gesture.contextMenuPending = true;
        else togglePinContextToolbar();
      }}
    >
      <div
        ref={imageSurface}
        className="image-surface"
        data-pin-background={pinned ? pinBackground : undefined}
        data-thumbnail-region={regionThumbnailActive || undefined}
        data-cropped-pin={croppedPin || undefined}
        data-tiny-cropped-pin={
          (croppedPin &&
            !regionThumbnailActive &&
            Math.min(sourceWidth, sourceHeight) <= 2) ||
          undefined
        }
        style={{
          opacity: pinned ? opacity / 100 : 1,
          ...layoutStyle(
            image?.layout,
            image?.layout?.image,
            image?.physicalPixels,
            pixelRatio,
          ),
          ...(!pinned &&
            image?.border && {
              outline: `${image.border.width}px solid ${image.border.color}`,
              outlineOffset: -image.border.width,
            }),
        }}
        onPointerDown={(event) => {
          if (
            event.button === 0 &&
            !inputLocked &&
            !pinModeActive &&
            !rightRegionGesture.current &&
            !working.current &&
            image &&
            (pinned || shownImage.current?.imageId === image.imageId)
          ) {
            dragOrigin.current = { x: event.clientX, y: event.clientY };
            event.currentTarget.setPointerCapture?.(event.pointerId);
          }
        }}
        onPointerMove={(event) => {
          const origin = dragOrigin.current;
          if (
            !origin ||
            Math.hypot(event.clientX - origin.x, event.clientY - origin.y) < 3
          )
            return;
          dragOrigin.current = null;
          if (event.currentTarget.hasPointerCapture?.(event.pointerId))
            event.currentTarget.releasePointerCapture(event.pointerId);
          void run(async () => {
            if (pinned) {
              if (
                regionThumbnailActive &&
                image?.physicalPixels &&
                pinToolbarOpen.current
              )
                await setPinToolbar(false);
              await invoke("drag_image");
              return;
            }
            const imageId = currentId.current;
            const layout = await invoke<ImageLayout | null>("drag_image", {
              imageId,
            });
            if (layout && mounted.current && currentId.current === imageId) {
              appliedRatio.current = window.devicePixelRatio;
              setPixelRatio(window.devicePixelRatio);
              setImage((current) => current && { ...current, layout });
            }
          });
        }}
        onPointerLeave={hideMagnifier}
        onPointerUp={() => {
          dragOrigin.current = null;
        }}
        onPointerCancel={() => {
          dragOrigin.current = null;
        }}
        onLostPointerCapture={() => {
          dragOrigin.current = null;
        }}
      >
        <div
          className="pin-thumbnail-source"
          data-visible-part={regionThumbnailActive || undefined}
          style={thumbnailSourceStyle}
        >
          <div
            className={`image-content${transformed ? " transformed" : ""}`}
            style={
              {
                ...(transformed && {
                  width: turned ? `${displayedAspect * 100}%` : "100%",
                  height: turned ? `${100 / displayedAspect}%` : "100%",
                  transform: `translate(-50%, -50%) rotate(${orientation.quarterTurns * 90}deg) scaleX(${orientation.mirrored ? -1 : 1})`,
                }),
                "--pin-color-filter": colorFilter || undefined,
              } as CSSProperties
            }
          >
            {image && (
              <img
                key={`${image.imageId ?? "pin"}-${sourceGeneration}`}
                ref={picture}
                draggable={false}
                src={`data:image/png;base64,${image.pngBase64}`}
                alt={pinned ? "置顶图片" : "截图结果"}
                style={gifFrame ? { visibility: "hidden" } : undefined}
                onLoad={(event) => {
                  const kind = replacedPinSource.current?.kind;
                  if (
                    (kind === "crop" || kind === "freeze") &&
                    sameImageSource(image, replacedPinSource.current)
                  ) {
                    try {
                      prepareReplacedPreview(image, event.currentTarget);
                    } catch {
                      setThumbnailError(
                        kind === "freeze"
                          ? frozenPreviewError
                          : croppedPreviewError,
                      );
                    }
                  } else ready(image.imageId);
                }}
                onError={() => {
                  if (!sameImageSource(currentImage.current, image)) return;
                  if (sameImageSource(image, replacedPinSource.current)) {
                    const kind = replacedPinSource.current?.kind;
                    if (kind === "crop" || kind === "freeze") {
                      if (!sameImageSource(image, shownImage.current))
                        setThumbnailError(
                          kind === "freeze"
                            ? frozenPreviewError
                            : croppedPreviewError,
                        );
                    } else setColorCardError("色卡已更新，但无法显示新预览。");
                    return;
                  }
                  setError("图片无法显示，请关闭后重试。");
                  setCanSkipCopy(true);
                  ready(image.imageId, true);
                }}
              />
            )}
            {gifFrame && (
              <img
                className="pin-animation-frame"
                src={`data:image/png;base64,${gifFrame.pngBase64}`}
                draggable={false}
                alt="GIF 贴图"
              />
            )}
            {image && !gifAnimation && (
              <AnnotationEditor
                key={`annotations-${image.imageId ?? "editor"}-${sourceGeneration}`}
                ref={annotations}
                image={image}
                source={picture}
                fillViewport={croppedPin}
                pointFromClient={
                  transformed || croppedPin
                    ? (point, rect, width, height) =>
                        annotationPoint(
                          orientation ?? defaultPinOrientation,
                          point,
                          rect,
                          width,
                          height,
                        )
                    : undefined
                }
                controls={annotationControls}
                settingsControls={settingsControls}
                settingsSuppressed={
                  pinSettingsOpen || textToolsOpen || pinVisibilityOpen
                }
                initialDocument={image.annotations}
                initialHistory={image.restoredHistory}
                incomingAction={
                  preparing || handoff ? image.initialAction : undefined
                }
                preferences={image.annotationPreferences}
                onPreferencesChange={saveAnnotationPreferences}
                onRequestOpen={
                  pinned && !regionThumbnailActive
                    ? () => setPinToolbar(true)
                    : undefined
                }
                open={annotationOpen && !regionThumbnailActive}
                busy={
                  busy ||
                  pinModeActive ||
                  regionThumbnailActive ||
                  (isThumbnail && !annotationOpen)
                }
                toolbarDisabled={toolbarBusy}
              />
            )}
          </div>
        </div>
        {pinned && image?.pinBorder && (
          <span
            className="pin-border"
            aria-hidden="true"
            style={{
              outline: `${image.pinBorder.width}px ${image.pinBorder.lineStyle} ${image.pinBorder.color}`,
              outlineOffset: -image.pinBorder.width,
            }}
          />
        )}
      </div>
      {pinned && image && pinSelected && !pinSuspended && (
        <span
          className="pin-selection-marker"
          role="status"
          aria-label="当前贴图已选中"
          style={layoutStyle(
            image.layout,
            image.layout?.image,
            image.physicalPixels,
            pixelRatio,
          )}
        />
      )}
      {crop && (
        <div
          ref={cropOverlay}
          className="pin-crop-overlay"
          tabIndex={crop.rightDrag ? -1 : 0}
          data-right-drag={crop.rightDrag || undefined}
          role="group"
          aria-label={
            thumbnailSelection ? "贴图区域缩略图选区" : "贴图裁剪选区"
          }
          style={
            layoutStyle(
              image?.layout,
              image?.layout?.image,
              image?.physicalPixels,
              pixelRatio,
            ) ?? { inset: 0 }
          }
          onPointerDown={(event) => {
            if (
              crop.rightDrag ||
              event.button !== 0 ||
              working.current ||
              cropGesture.current
            )
              return;
            const viewport = pinImageViewport();
            if (
              !viewport ||
              event.clientX < viewport.x ||
              event.clientX > viewport.x + viewport.width ||
              event.clientY < viewport.y ||
              event.clientY > viewport.y + viewport.height
            )
              return;
            event.preventDefault();
            event.currentTarget.focus({ preventScroll: true });
            cropGesture.current = {
              pointerId: event.pointerId,
              start: orientedPinPoint(event, viewport),
              previous: crop.area,
            };
            event.currentTarget.setPointerCapture?.(event.pointerId);
            refreshCropFrame(viewport);
            updateCrop({ area: undefined, dragging: true, error: undefined });
          }}
          onPointerMove={(event) => {
            const gesture = cropGesture.current;
            if (!gesture || gesture.pointerId !== event.pointerId) return;
            const viewport = pinImageViewport();
            if (viewport)
              updateCrop({
                area: pinCropSelection(
                  gesture.start,
                  orientedPinPoint(event, viewport),
                ),
              });
          }}
          onPointerUp={(event) => {
            const gesture = cropGesture.current;
            if (!gesture || gesture.pointerId !== event.pointerId) return;
            const viewport = pinImageViewport();
            const area =
              viewport &&
              pinCropSelection(
                gesture.start,
                orientedPinPoint(event, viewport),
              );
            cropGesture.current = undefined;
            if (event.currentTarget.hasPointerCapture?.(event.pointerId))
              event.currentTarget.releasePointerCapture(event.pointerId);
            updateCrop({ area: area ?? gesture.previous, dragging: false });
          }}
          onPointerCancel={(event) => cancelCropGesture(event.pointerId)}
          onLostPointerCapture={(event) => cancelCropGesture(event.pointerId)}
        >
          {cropFrameStyle && cropSelectionStyle && (
            <div
              className="pin-crop-frame"
              style={cropFrameStyle}
              aria-hidden="true"
            >
              <div className="pin-crop-selection" style={cropSelectionStyle} />
            </div>
          )}
        </div>
      )}
      {picker && (
        <div
          ref={colorOverlay}
          className="pin-color-overlay"
          tabIndex={0}
          role="group"
          aria-label="贴图取色区域"
          style={
            layoutStyle(
              image?.layout,
              image?.layout?.image,
              image?.physicalPixels,
              pixelRatio,
            ) ?? { inset: 0 }
          }
          onPointerMove={(event) => updateColorPoint(pinColorPixel(event))}
          onPointerLeave={() => {
            updateColorPoint(undefined);
            hideMagnifier();
          }}
          onClick={(event) => {
            const point = pinColorPixel(event);
            updateColorPoint(point);
            if (point) copyPinColor(point);
          }}
        />
      )}
      {visibleMagnifier && image && (
        <PinColorMagnifier
          source={visibleMagnifier.source}
          width={image.width}
          height={image.height}
          orientation={orientation ?? defaultPinOrientation}
          point={visibleMagnifier.pixel}
          cursor={{
            x: visibleMagnifier.cursor.clientX,
            y: visibleMagnifier.cursor.clientY,
          }}
          viewport={{ width: window.innerWidth, height: window.innerHeight }}
          filter={colorFilter || undefined}
        />
      )}
      {clipboardFeedback && (
        <output
          className="pin-color-magnifier-feedback"
          role={clipboardFeedback.failed ? "alert" : "status"}
        >
          {clipboardFeedback.message}
        </output>
      )}
      {isThumbnail && !annotationOpen && (
        <IconButton
          label="恢复贴图尺寸"
          title="恢复贴图尺寸（也可双击贴图）"
          className="pin-thumbnail-restore"
          path="M9 4H4v5m11-5h5v5M4 15v5h5m11-5v5h-5"
          disabled={busy || preparing}
          onClick={toggleThumbnail}
        />
      )}
      {(!pinned || annotationOpen) && (
        <>
          <div
            className={`image-controls ${image?.layout?.vertical ? "vertical" : "horizontal"}`}
            inert={pinModeActive}
            data-side={
              image?.layout?.vertical
                ? image.layout.toolbar[0] < image.layout.image[0]
                  ? "left"
                  : "right"
                : undefined
            }
            style={toolbarStyle(
              image?.layout,
              image?.physicalPixels,
              pixelRatio,
            )}
          >
            {gifAnimation && (
              <div
                className="image-toolbar pin-animation-toolbar"
                role="toolbar"
                aria-label="GIF 播放控件"
                aria-orientation={
                  image?.layout?.vertical ? "vertical" : "horizontal"
                }
                aria-busy={busy || gifFramePending || gifCopyPending}
              >
                <IconButton
                  label="上一帧"
                  title="上一帧（1）"
                  aria-keyshortcuts="1"
                  path="M5 5v14m14-14L8 12l11 7z"
                  disabled={busy || preparing}
                  onClick={() => stepGif(-1)}
                />
                <IconButton
                  label={gifPlaying ? "暂停播放" : "播放 GIF"}
                  title={gifPlaying ? "暂停播放（空格）" : "播放 GIF（空格）"}
                  aria-keyshortcuts="Space"
                  path={gifPlaying ? "M9 5v14m6-14v14" : "M7 5l13 7-13 7z"}
                  disabled={busy || preparing}
                  onClick={toggleGifPlayback}
                />
                <IconButton
                  label="下一帧"
                  title="下一帧（2）"
                  aria-keyshortcuts="2"
                  path="M19 5v14M5 5l11 7-11 7z"
                  disabled={busy || preparing}
                  onClick={() => stepGif(1)}
                />
                <span className="pin-animation-position">
                  {gifFrameIndex + 1} / {gifAnimation.frameCount}
                </span>
                <select
                  className="pin-animation-speed"
                  aria-label="播放速度"
                  title="播放速度（滚轮或加减键）"
                  value={gifSpeed}
                  disabled={busy || preparing}
                  onChange={(event) => {
                    const speed = gifSpeeds.find(
                      (option) => option === Number(event.currentTarget.value),
                    );
                    if (speed !== undefined) setGifSpeed(speed);
                  }}
                >
                  {gifSpeeds.map((speed) => (
                    <option key={speed} value={speed}>
                      {speed}×
                    </option>
                  ))}
                </select>
                {gifPlaying ? (
                  <IconButton
                    label="复制 GIF 动画"
                    title="复制 GIF 动画（Ctrl/⌘+C）"
                    aria-keyshortcuts="Control+C Meta+C"
                    path="M8 8h12v12H8zM4 16V4h12"
                    aria-disabled={gifCopyDisabled || undefined}
                    onClick={copyGifAnimation}
                  />
                ) : (
                  <IconButton
                    label="输出当前帧"
                    path="M12 3v12m-4-4 4 4 4-4M5 15v5h14v-5"
                    aria-expanded={gifOutputOpen}
                    aria-controls={
                      gifOutputOpen ? "pin-gif-frame-output" : undefined
                    }
                    aria-disabled={gifOutputDisabled || undefined}
                    onClick={() => {
                      if (!gifOutputDisabled && !working.current)
                        setGifOutputOpen((open) => !open);
                    }}
                  />
                )}
                <IconButton
                  label="固定当前帧"
                  path="M5 5h14v14H5zM9 12l2 2 4-4"
                  disabled={busy || preparing || gifCopyPending}
                  onClick={freezeGifFrame}
                />
                {pinGroupMoveControl}
                {pinVisibilityControl}
                <IconButton
                  label="隐藏贴图"
                  path="M4 4l16 16M3 12s3.5-5 9-5 9 5 9 5a12 12 0 0 1-2.5 2.5M7 15a9 9 0 0 0 7 1.7"
                  disabled={busy || preparing}
                  onClick={() => updatePinBehavior("hide")}
                />
                <IconButton
                  label="完成"
                  className="primary"
                  path="m5 12 4 4L19 6"
                  disabled={busy}
                  onClick={() => close()}
                />
              </div>
            )}
            {!gifAnimation && (
              <CaptureToolbar
                annotationControls={
                  <div
                    className="annotation-primary"
                    ref={setAnnotationControls}
                  />
                }
                extraControls={
                  pinned && (
                    <>
                      {pinGroupMoveControl}
                      {pinVisibilityControl}
                      <IconButton
                        label="贴图设置"
                        path="M12 3v18 M3 8h18 M3 16h18 M8 5v6 M16 13v6"
                        disabled={busy}
                        aria-expanded={pinSettingsOpen}
                        onClick={() => {
                          void run(async () => {
                            await flushAnnotations();
                            annotations.current?.deselect();
                            if (!pinSettingsOpen)
                              setPreciseZoomDraft(undefined);
                            setPinSettingsOpen((value) => !value);
                          });
                        }}
                      />
                      {canCopySourceText && (
                        <IconButton
                          label="复制原文"
                          title="复制原文（Ctrl/⌘+Shift+C）"
                          aria-keyshortcuts="Control+Shift+C Meta+Shift+C"
                          path="M8 8h12v12H8zM4 16V4h12m-5 8h6m-6 4h4"
                          disabled={preparing || pinModeActive}
                          aria-disabled={toolbarBusy || preparing}
                          onClick={copySourceText}
                        />
                      )}
                      {(!isThumbnail || regionThumbnailActive) && (
                        <IconButton
                          label={
                            regionThumbnailActive
                              ? "恢复贴图尺寸"
                              : "区域缩略图"
                          }
                          path={
                            regionThumbnailActive
                              ? "M9 4H4v5m11-5h5v5M4 15v5h5m11-5v5h-5"
                              : "M4 4h6m4 0h6v6m0 4v6h-6M4 10V4m0 10v6h6m-2-7h5v4H8z"
                          }
                          disabled={busy || !imageId || preparing}
                          onClick={
                            regionThumbnailActive
                              ? toggleThumbnail
                              : () => openCrop("thumbnail")
                          }
                        />
                      )}
                      {regionThumbnailActive && !confirmingThumbnailCrop && (
                        <IconButton
                          label="裁剪此贴图"
                          title="裁剪此贴图（Q）"
                          aria-keyshortcuts="Q"
                          path="M6 2v16h16M2 6h16v16"
                          disabled={busy || !imageId || preparing}
                          onClick={openThumbnailCrop}
                        />
                      )}
                    </>
                  )
                }
                extraOutputControls={
                  !pinned && (
                    <IconButton
                      {...captureActions.scroll}
                      title="滚动截图（重新框选）"
                      disabled={toolbarBusy || !imageId}
                      onClick={startScrollCapture}
                    />
                  )
                }
                disabled={toolbarBusy}
                outputDisabled={!image}
                fullImageOutput={regionThumbnailActive}
                availableLength={nativeToolbarLength(image?.layout)}
                vertical={image?.layout?.vertical}
                onOutput={(action) => ({ upload, save, pin })[action]()}
                onQuickSave={quickSave}
                onToggleTextTools={() => {
                  setPinSettingsOpen(false);
                  setTextToolsOpen((open) => !open);
                }}
                textToolsOpen={textToolsOpen}
                textToolsPending={textOpening?.imageId === imageId}
                onComplete={() => close()}
              />
            )}
          </div>
          <div
            className="image-options"
            data-alignment={image?.layout?.alignment ?? "right"}
            data-orientation={
              image?.layout?.vertical ? "vertical" : "horizontal"
            }
            data-placement={
              image?.layout?.vertical
                ? image.layout.panel &&
                  image.layout.panel[0] < image.layout.toolbar[0]
                  ? "left"
                  : "right"
                : image?.layout?.panel &&
                    image.layout.panel[1] < image.layout.toolbar[1]
                  ? "above"
                  : "below"
            }
            style={toolbarStyle(
              image?.layout,
              image?.physicalPixels,
              pixelRatio,
              true,
            )}
          >
            {pinVisibilityOpen && !pinSuspended && (
              <div
                id="pin-visibility-options"
                className="pin-crop-controls"
                role="group"
                aria-label="贴图显隐选项"
                data-pin-visibility-controls
                data-annotation-text-appearance
                data-annotation-step-series
                onWheel={scrollToolbarStrip}
                onFocus={revealToolbarControl}
              >
                <div className="pin-crop-actions">
                  <button
                    type="button"
                    title="临时隐藏当前分组中的其他贴图"
                    aria-disabled={pinWorkspaceControlsDisabled || undefined}
                    onClick={() => runPinWorkspaceAction("hideOtherPins")}
                  >
                    独显当前贴图
                  </button>
                  <button
                    type="button"
                    title="重新显示当前分组中临时隐藏的贴图"
                    aria-disabled={pinWorkspaceControlsDisabled || undefined}
                    onClick={() =>
                      runPinWorkspaceAction("restoreTemporarilyHiddenPins")
                    }
                  >
                    显示临时隐藏贴图
                  </button>
                </div>
                <div
                  className="pin-crop-actions"
                  role="group"
                  aria-label="贴图多选"
                >
                  <button
                    type="button"
                    aria-disabled={pinWorkspaceControlsDisabled || undefined}
                    onClick={() => runPinWorkspaceAction("togglePinSelection")}
                  >
                    {pinSelected ? "取消选中当前贴图" : "选中当前贴图"}
                  </button>
                  <button
                    type="button"
                    title="选中当前分组中可见的贴图"
                    aria-disabled={pinWorkspaceControlsDisabled || undefined}
                    onClick={() => runPinWorkspaceAction("selectAllPins")}
                  >
                    全选可见贴图
                  </button>
                  <button
                    type="button"
                    title="清除当前分组中的多选"
                    aria-disabled={pinWorkspaceControlsDisabled || undefined}
                    onClick={() => runPinWorkspaceAction("clearPinSelection")}
                  >
                    清除贴图选择
                  </button>
                  <button
                    type="button"
                    title={
                      pinSelected
                        ? "临时隐藏当前分组中未选中的贴图"
                        : "请先选中此贴图"
                    }
                    aria-disabled={
                      pinWorkspaceControlsDisabled || !pinSelected || undefined
                    }
                    onClick={() => runPinWorkspaceAction("showSelectedPins")}
                  >
                    仅显示所选贴图
                  </button>
                </div>
              </div>
            )}
            {pinGroupMoveOpen && pinGroupMove && (
              <div
                id="pin-group-move"
                className="pin-color-controls"
                role="group"
                aria-label="移动到分组"
                aria-busy={operationBusy}
                data-pin-group-move
                data-annotation-text-appearance
                data-annotation-step-series
                onWheel={scrollToolbarStrip}
                onFocus={revealToolbarControl}
                onKeyDown={(event) => event.stopPropagation()}
                onContextMenu={(event) => event.stopPropagation()}
              >
                {pinGroupMove.error && (
                  <span className="pin-color-error" role="alert">
                    {pinGroupMove.error}
                  </span>
                )}
                {!pinGroupSnapshot && !pinGroupMove.error && (
                  <span role="status">正在读取分组…</span>
                )}
                {pinGroupSnapshot && !pinGroupTargets.length && (
                  <span role="status">暂无其他分组</span>
                )}
                <div className="pin-color-actions">
                  {pinGroupTargets.length > 0 && (
                    <>
                      <select
                        aria-label="目标分组"
                        ref={pinGroupSelector}
                        disabled={pinWorkspaceControlsDisabled}
                        value={pinGroupMove.target ?? ""}
                        onChange={(event) => {
                          const value = event.currentTarget.value;
                          const target = pinGroupTargets.find(
                            ({ id }) => String(id) === value,
                          )?.id;
                          setPinGroupMove(
                            (state) =>
                              state && { ...state, target, error: undefined },
                          );
                        }}
                      >
                        <option value="" disabled>
                          选择分组
                        </option>
                        {pinGroupTargets.map(({ id, title }) => (
                          <option key={id} value={id}>
                            {title}
                          </option>
                        ))}
                      </select>
                      <button
                        type="button"
                        className="primary"
                        disabled={
                          pinWorkspaceControlsDisabled ||
                          pinGroupMove.target === undefined
                        }
                        onClick={movePinToGroup}
                      >
                        确认移动
                      </button>
                    </>
                  )}
                  {!pinGroupSnapshot && pinGroupMove.error && (
                    <button
                      type="button"
                      disabled={pinWorkspaceControlsDisabled}
                      onClick={readPinGroupTargets}
                    >
                      重试读取分组
                    </button>
                  )}
                  <button
                    type="button"
                    aria-label="取消移动"
                    disabled={operationBusy}
                    onClick={dismissPinGroupMove}
                  >
                    取消
                  </button>
                </div>
              </div>
            )}
            {gifAnimation && !gifPlaying && gifOutputOpen && (
              <div
                id="pin-gif-frame-output"
                className="pin-crop-controls"
                role="group"
                aria-label="当前帧输出"
                aria-busy={gifOutputDisabled}
                onWheel={scrollToolbarStrip}
                onFocus={revealToolbarControl}
              >
                <div className="pin-crop-actions">
                  <button
                    type="button"
                    aria-disabled={gifOutputDisabled || undefined}
                    aria-keyshortcuts="Control+C Meta+C"
                    onClick={() => outputGifFrame("copy_preview")}
                  >
                    复制当前帧
                  </button>
                  <button
                    type="button"
                    aria-disabled={gifOutputDisabled || undefined}
                    aria-keyshortcuts="Control+S Meta+S"
                    onClick={() => outputGifFrame("save_preview")}
                  >
                    保存当前帧
                  </button>
                  <button
                    type="button"
                    aria-disabled={gifOutputDisabled || undefined}
                    aria-keyshortcuts="Control+Shift+S Meta+Shift+S"
                    onClick={() => outputGifFrame("quick_save_preview")}
                  >
                    快速保存当前帧
                  </button>
                </div>
              </div>
            )}
            {textToolsOpen && !confirmingThumbnailCrop && (
              <TextToolsPanel
                disabled={busy}
                onPick={openTextResult}
                onScanCodes={() => openTextResult("barcode")}
              />
            )}
            {thumbnailCrop && (
              <div
                className="pin-crop-controls pin-thumbnail-crop-confirmation"
                role="group"
                aria-label="确认裁剪此贴图"
                aria-describedby="pin-thumbnail-crop-effect"
                aria-busy={busy}
                onWheel={scrollToolbarStrip}
                onFocus={revealToolbarControl}
              >
                <p id="pin-thumbnail-crop-effect">
                  区域外内容将被裁掉，区域内标注将合入图像。
                </p>
                {thumbnailCrop.error && (
                  <span className="error" role="alert">
                    {thumbnailCrop.error}
                  </span>
                )}
                <div className="pin-crop-actions">
                  <button
                    ref={thumbnailCropCancel}
                    type="button"
                    aria-disabled={busy || undefined}
                    onClick={cancelThumbnailCrop}
                  >
                    取消
                  </button>
                  <button
                    type="button"
                    className="primary"
                    aria-disabled={busy || undefined}
                    onClick={confirmThumbnailCrop}
                  >
                    裁剪此贴图
                  </button>
                </div>
              </div>
            )}
            {crop && !crop.rightDrag && (
              <div
                className="pin-crop-controls"
                role="group"
                aria-label={thumbnailSelection ? "区域缩略图操作" : "裁剪操作"}
                onWheel={scrollToolbarStrip}
                onFocus={revealToolbarControl}
              >
                <output>
                  {cropArea
                    ? `${cropArea.width} × ${cropArea.height} px`
                    : thumbnailSelection
                      ? "拖动框选要显示的区域"
                      : "拖动框选裁剪区域"}
                </output>
                {crop.error && (
                  <span className="error" role="alert">
                    {crop.error}
                  </span>
                )}
                <div className="pin-crop-actions">
                  <button type="button" disabled={busy} onClick={exitCrop}>
                    取消
                  </button>
                  <button
                    type="button"
                    className="primary"
                    disabled={busy || !cropArea || crop.dragging}
                    onClick={confirmCrop}
                  >
                    {thumbnailSelection ? "应用区域缩略图" : "裁剪为新贴图"}
                  </button>
                </div>
              </div>
            )}
            {picker && (
              <div
                className="pin-color-controls"
                role="group"
                aria-label="贴图取色操作"
                onWheel={scrollToolbarStrip}
                onFocus={revealToolbarControl}
              >
                <div className="pin-color-reading">
                  <span>
                    {picker.point
                      ? `像素 ${picker.point.x}, ${picker.point.y}`
                      : "按住 Alt 放大像素，点击或按 C 复制颜色。"}
                  </span>
                  {picker.copied && (
                    <output>
                      {(picker.copied.format === "hex" ||
                        picker.copied.format === "rgb" ||
                        picker.copied.format === "hsl") && (
                        <span
                          className="pin-color-swatch"
                          style={{ backgroundColor: picker.copied.value }}
                          aria-hidden="true"
                        />
                      )}
                      已复制 {picker.copied.value}（{picker.copied.point.x},{" "}
                      {picker.copied.point.y}）
                    </output>
                  )}
                </div>
                {picker.error && (
                  <span className="pin-color-error error" role="alert">
                    {picker.error}
                  </span>
                )}
                <div className="pin-color-actions">
                  <label>
                    格式
                    <select
                      aria-label="取色格式"
                      aria-keyshortcuts="Shift"
                      value={picker.format}
                      disabled={busy}
                      onChange={(event) => {
                        const value = event.currentTarget.value;
                        const format = colorFormats.find(
                          (option) => option === value,
                        );
                        if (format) setPickerFormat(format);
                      }}
                    >
                      {colorFormats.map((format) => (
                        <option key={format} value={format}>
                          {format.toUpperCase()}
                        </option>
                      ))}
                    </select>
                  </label>
                  <button
                    type="button"
                    disabled={busy}
                    onClick={exitColorPicker}
                  >
                    退出取色
                  </button>
                </div>
              </div>
            )}
            {pinned && pinSettingsOpen && !pinModeActive && (
              <div
                className="pin-settings"
                role="group"
                aria-label="贴图参数"
                onWheel={scrollToolbarStrip}
                onFocus={revealToolbarControl}
              >
                {regionThumbnailActive && <span>复制和保存使用完整贴图</span>}
                <form
                  className="pin-precise-zoom"
                  noValidate
                  onSubmit={(event) => {
                    event.preventDefault();
                    applyPreciseZoom();
                  }}
                  onContextMenu={(event) => event.stopPropagation()}
                  onKeyDown={(event) => {
                    if (
                      event.nativeEvent.isComposing ||
                      event.nativeEvent.keyCode === 229
                    )
                      return;
                    if (event.key === "Escape") {
                      event.preventDefault();
                      event.stopPropagation();
                      if (!working.current) {
                        setPreciseZoomDraft(undefined);
                        setError("");
                      }
                    } else if (event.key === "Enter" && event.repeat) {
                      event.preventDefault();
                    }
                  }}
                >
                  <select
                    aria-label="贴图缩放输入方式"
                    disabled={busy || !image || regionThumbnailActive}
                    value={preciseZoomMode}
                    onChange={(event) => {
                      const mode = event.target.value;
                      if (
                        mode === "percent" ||
                        mode === "width" ||
                        mode === "height"
                      ) {
                        setPreciseZoomMode(mode);
                        setPreciseZoomDraft(undefined);
                        setError("");
                      }
                    }}
                  >
                    <option value="percent">比例 (%)</option>
                    <option value="width">宽度 (px)</option>
                    <option value="height">高度 (px)</option>
                  </select>
                  <input
                    type="number"
                    aria-label={
                      preciseZoomMode === "percent"
                        ? "贴图缩放百分比"
                        : preciseZoomMode === "width"
                          ? "贴图宽度（像素）"
                          : "贴图高度（像素）"
                    }
                    step={preciseZoomMode === "percent" ? "any" : 1}
                    disabled={busy || !image || regionThumbnailActive}
                    value={preciseZoomValue}
                    onInput={(event) => {
                      setPreciseZoomDraft(event.currentTarget.value);
                      setError("");
                    }}
                  />
                  <button
                    type="submit"
                    className="pin-transform"
                    disabled={
                      busy || !image || !changedZoom || regionThumbnailActive
                    }
                  >
                    应用缩放
                  </button>
                </form>
                {image?.colorCard && (
                  <PinColorCardControls
                    rgb={image.colorCard}
                    disabled={
                      busy || !imageId || preparing || regionThumbnailActive
                    }
                    onApply={recolorPin}
                    error={colorCardError}
                  />
                )}
                <button
                  type="button"
                  className="pin-transform"
                  disabled={
                    busy || !imageId || preparing || regionThumbnailActive
                  }
                  onClick={() => openCrop("crop")}
                >
                  裁剪区域
                </button>
                <button
                  type="button"
                  className="pin-transform"
                  disabled={
                    busy || !imageId || preparing || regionThumbnailActive
                  }
                  onClick={openColorPicker}
                >
                  取色
                </button>
                {!regionThumbnailActive && (
                  <button
                    type="button"
                    className="pin-transform"
                    disabled={busy || !image || preparing}
                    aria-pressed={isThumbnail}
                    onClick={toggleThumbnail}
                  >
                    {isThumbnail ? "恢复贴图尺寸" : "缩略显示"}
                  </button>
                )}
                <select
                  className="pin-background-select"
                  aria-label="透明区域背景"
                  disabled={busy || !image}
                  value={pinBackground}
                  onChange={(event) => {
                    const selected = event.currentTarget.value;
                    const option = pinBackgroundOptions.find(
                      ({ value }) => value === selected,
                    );
                    if (option) setPinBackgroundOverride(option.value);
                  }}
                >
                  {pinBackgroundOptions.map(({ value, label }) => (
                    <option key={value} value={value}>
                      {label}
                    </option>
                  ))}
                </select>
                <label title="透明度（Ctrl+滚轮）">
                  <span aria-hidden="true">◐</span>{" "}
                  <input
                    type="range"
                    aria-label="贴图透明度"
                    min={20}
                    max={100}
                    step={5}
                    value={opacity}
                    onChange={(event) => setOpacity(Number(event.target.value))}
                  />{" "}
                  {opacity}%
                </label>
                <label title="拖动贴图接近当前屏幕工作区或其他贴图边缘时自动对齐；距离较远不会吸附，不改变原图尺寸或保存内容。">
                  <input
                    type="checkbox"
                    aria-label="边缘吸附"
                    checked={snap}
                    disabled={busy}
                    onChange={(event) => {
                      const enabled = event.target.checked;
                      void run(async () => {
                        await invoke("set_pin_snap", { enabled });
                        setSnap(enabled);
                      });
                    }}
                  />
                  边缘吸附
                </label>
                <button
                  type="button"
                  className="pin-transform"
                  disabled={busy || !image}
                  aria-pressed={image?.alwaysOnTop ?? true}
                  onClick={() => updatePinBehavior("toggleAlwaysOnTop")}
                >
                  置顶
                </button>
                <button
                  type="button"
                  className="pin-transform"
                  disabled={busy || !image}
                  title="从系统托盘或 Pinora 主窗口恢复显示"
                  onClick={() => updatePinBehavior("hide")}
                >
                  隐藏贴图
                </button>
                <button
                  type="button"
                  className="pin-transform"
                  disabled={busy || !image}
                  title="从系统托盘或 Pinora 主窗口恢复点击"
                  onClick={() => updatePinBehavior("clickThrough")}
                >
                  点击穿透
                </button>
                {pinTransforms.map(({ action, label, shortcut, filter }) => (
                  <button
                    key={action}
                    className="pin-transform"
                    type="button"
                    title={shortcut ? `${label}（${shortcut}）` : label}
                    aria-pressed={
                      filter ? Boolean(colorFilters?.[filter]) : undefined
                    }
                    disabled={
                      busy ||
                      !image ||
                      (regionThumbnailActive && !isPinFilter(action)) ||
                      (action === "reset" && !transformed)
                    }
                    onClick={() => transformPin(action)}
                  >
                    {label}
                  </button>
                ))}
              </div>
            )}
            <div
              hidden={pinSettingsOpen || textToolsOpen}
              className="annotation-settings-host"
              ref={setSettingsControls}
            />
            <div
              className={`image-feedback ${error || message || quickSavedPath || image?.annotationPreferenceWarning || uploadFallback || recent?.pending || recent?.retryable || recent?.warning ? "has-feedback" : ""}`}
              aria-live="polite"
            >
              {error ? (
                <span className="error" role="alert">
                  {error}
                </span>
              ) : (
                <span role="status">
                  {quickSavedPath
                    ? `已快速保存到 ${quickSavedPath}`
                    : message || (!image ? "正在读取截图…" : "")}
                  {recent?.pending
                    ? " · 正在暂存截图…"
                    : recent?.retryable
                      ? " · 暂存失败，请在近期图片中重试。"
                      : recent?.warning
                        ? ` · ${recent.warning}`
                        : ""}
                </span>
              )}
              {image?.annotationPreferenceWarning && (
                <span className="error" role="alert">
                  {image.annotationPreferenceWarning}
                </span>
              )}
              {uploadFallback && (
                <>
                  <button
                    type="button"
                    disabled={busy}
                    onClick={() => {
                      setUploadFallback(null);
                      setMessage("");
                      surface.current?.focus({ preventScroll: true });
                    }}
                  >
                    关闭上传结果
                  </button>
                  <UploadResultDetails
                    key={uploadFallback.url}
                    compact
                    result={uploadFallback}
                    disabled={busy}
                    copy={(format) => {
                      if (working.current)
                        return Promise.reject("正在处理截图。");
                      return run(
                        () =>
                          invoke("copy_image_host_link", {
                            imageId: currentId.current,
                            url: uploadFallback.url,
                            format,
                          }),
                        (message) => {
                          throw new Error(message);
                        },
                      );
                    }}
                  />
                </>
              )}
              {canSkipCopy && error && (
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => close({ skipCopy: true })}
                >
                  不复制直接完成
                </button>
              )}
              {!image && error && (
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => setRetry((value) => value + 1)}
                >
                  重新读取
                </button>
              )}
            </div>
          </div>
        </>
      )}
      {pinned && !annotationOpen && quickSavedPath && (
        <output className="pin-zoom pin-quick-save">
          已快速保存到 {quickSavedPath}
        </output>
      )}
      {gifAnimation && !annotationOpen && gifSpeedHint > 0 && (
        <output className="pin-zoom">播放速度 {gifSpeed}×</output>
      )}
      {pinned && preciseZoomFeedback !== undefined && !annotationOpen && (
        <output className="pin-zoom" aria-label="贴图缩放比例">
          {preciseZoomFeedback < 0.01
            ? "小于 0.01%"
            : `${Number(preciseZoomFeedback.toFixed(2))}%`}
        </output>
      )}
      {pinned &&
        preciseZoomFeedback === undefined &&
        zoomVisible &&
        (feedbackKind === "opacity" || zoomPercent !== undefined) && (
          <output
            className="pin-zoom"
            aria-label={
              feedbackKind === "opacity" ? "贴图透明度" : "贴图缩放比例"
            }
          >
            {feedbackKind === "opacity"
              ? `透明度 ${opacity}%`
              : `${Math.round(zoomPercent!)}%`}
          </output>
        )}
      {pinned && ((!annotationOpen && error) || zoomError) && (
        <div className="pin-error" role="alert">
          {error || zoomError}
          <button onClick={() => close()}>完成</button>
        </div>
      )}
      {pinned && thumbnailError && (
        <div className="pin-thumbnail-feedback" role="alert">
          {thumbnailError}
        </div>
      )}
      {gifState?.error && (
        <div className="pin-thumbnail-feedback" role="alert">
          {gifState.error}
        </div>
      )}
    </div>
  );
}
