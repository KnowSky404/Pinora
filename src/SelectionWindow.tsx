import { useCallback, useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import type {
  ImageLayout,
  MagnifierPreferences,
  SelectionBorder,
  ToolbarAlignment,
} from "./contracts";
import {
  DEFAULT_ANNOTATION_PREFERENCES,
  mergeAnnotationPreferencePatch,
  shapeColorForTool,
  type AnnotationPreferencePatch,
  type AnnotationPreferences,
  type ShapeColorTool,
} from "./annotation";
import type { CaptureAction } from "./captureActions";
import type {
  ColorTextFormat,
  FrozenImage,
  PixelColor,
} from "./SelectionMagnifier";
import {
  SelectionOverlay,
  type DesktopRect,
  type Point,
} from "./SelectionOverlay";
import {
  SelectionHistoryReplay,
  type HistoryPosition,
  type ReplayAction,
} from "./SelectionHistoryReplay";
import type { SelectionDisplay } from "./selectionMeasurement";
import {
  geometryPresetLayout,
  upsertGeometryPreset,
  type GeometryPreset,
} from "./selectionGeometryPresets";

interface SelectionInfo {
  sessionId: number;
  desktop: DesktopRect;
  displays: (SelectionDisplay & { pngBase64: string })[];
  initialCursor: Point;
  windows?: DesktopRect[];
  border: SelectionBorder;
  annotationPreferences?: AnnotationPreferences;
  physicalPixels?: boolean;
  elementDetection?: boolean;
  pickerLowercaseHex?: boolean;
  magnifierPreferences?: MagnifierPreferences;
  toolbarAlignment?: ToolbarAlignment;
  scrollOnly?: boolean;
  previousRegion?: DesktopRect;
  previousRegions?: DesktopRect[];
  initialRegion?: DesktopRect;
  initialRegionUnavailable?: boolean;
  refreshFrom?: number;
  refreshFailed?: boolean;
  refreshAnnotationUpdates?: AnnotationPreferencePatch[];
  historyAvailable?: boolean;
  historyReplay?: boolean;
  historyPosition?: HistoryPosition;
  historyFailed?: boolean;
  historyScreen?: DesktopRect;
  activeWindow?: DesktopRect;
}

type FrameTransition =
  | { type: "refresh"; region: DesktopRect | null }
  | { type: "history"; action: "show"; region: DesktopRect | null }
  | { type: "history"; action: ReplayAction; region: null };

interface ClearSelection {
  clearToken: string;
  completing?: boolean;
}

export function SelectionWindow() {
  const [info, setInfo] = useState<SelectionInfo>();
  const [error, setError] = useState("");
  const [clear, setClear] = useState<ClearSelection>();
  const clearToken = clear?.clearToken;
  const [dimmed, setDimmed] = useState(false);
  const [aspectPreset, setAspectPreset] = useState("");
  const [presets, setPresets] = useState<GeometryPreset[]>([]);
  useEffect(() => {
    function preventReload(event: KeyboardEvent) {
      if (
        event.key === "F5" ||
        ((event.ctrlKey || event.metaKey) &&
          !event.altKey &&
          event.key.toLowerCase() === "r")
      )
        event.preventDefault();
    }
    window.addEventListener("keydown", preventReload, true);
    return () => window.removeEventListener("keydown", preventReload, true);
  }, []);
  useEffect(() => {
    if (!info && clearToken) {
      // Effects run after React has removed the previous session's image elements.
      void invoke("selection_cleared", { clearToken }).catch((cause: unknown) =>
        setError(String(cause)),
      );
    }
  }, [info, clearToken]);
  useEffect(() => {
    let active = true;
    let expected: number | null | undefined;
    let currentSession: number | undefined;
    async function load() {
      const loading = expected;
      try {
        const value = await invoke<SelectionInfo | null>("selection_init");
        if (
          active &&
          value &&
          (expected === undefined || value.sessionId === expected)
        ) {
          currentSession = value.sessionId;
          setError("");
          setInfo(value);
        }
      } catch (cause) {
        if (active && loading === expected) setError(String(cause));
      }
    }
    const subscription = listen<number | ClearSelection | { dim: true }>(
      "pinora://selection-session",
      ({ payload }) => {
        if (!active) return;
        if (typeof payload !== "number") {
          if ("dim" in payload) {
            if (currentSession !== undefined) setDimmed(true);
            return;
          }
          expected = null;
          currentSession = undefined;
          setInfo(undefined);
          setClear(payload);
          setError("");
          return;
        }
        expected = payload;
        if (payload === currentSession) return;
        currentSession = undefined;
        setDimmed(false);
        setInfo(undefined);
        setClear(undefined);
        setError("");
        void load();
      },
    );
    void subscription
      .then(() => {
        if (active) void load();
      })
      .catch((cause: unknown) => {
        if (active) setError(String(cause));
      });
    return () => {
      active = false;
      void subscription.then((unlisten) => unlisten()).catch(() => {});
    };
  }, []);
  return info ? (
    <SelectionSession
      key={info.sessionId}
      info={info}
      dimmed={dimmed}
      initialAspect={aspectPreset}
      onAspectChange={setAspectPreset}
      presets={presets}
      onSavePreset={(preset) =>
        setPresets((entries) => upsertGeometryPreset(entries, preset))
      }
      onRemovePreset={(name) =>
        setPresets((entries) =>
          entries.filter((preset) => preset.name !== name),
        )
      }
    />
  ) : clear?.completing ? (
    <div className="selection-overlay selection-completing">
      <p className="selection-help" role="status">
        {error || "正在完成截图…"}
      </p>
    </div>
  ) : (
    <p role="status">{error || "正在准备截图…"}</p>
  );
}

function sameNumberList(left: number[], right: number[]) {
  return (
    left.length === right.length &&
    left.every((value, index) => value === right[index])
  );
}

function samePaletteOrder(left?: number[], right?: number[]) {
  if (left && right) return sameNumberList(left, right);
  return (left ?? right)?.every((value, index) => value === index) ?? true;
}

function SelectionSession({
  info,
  dimmed,
  initialAspect,
  onAspectChange,
  presets,
  onSavePreset,
  onRemovePreset,
}: {
  info: SelectionInfo;
  dimmed: boolean;
  initialAspect: string;
  onAspectChange: (value: string) => void;
  presets: GeometryPreset[];
  onSavePreset: (preset: GeometryPreset) => void;
  onRemovePreset: (name: string) => void;
}) {
  const [error, setError] = useState("");
  const [submission, setSubmission] = useState<
    CaptureAction | "complete" | FrameTransition
  >();
  const frameSubmission =
    typeof submission === "object" ? submission : undefined;
  const [snapshotScales, setSnapshotScales] =
    useState<(number | undefined)[]>();
  const selectionReady = snapshotScales !== undefined;
  const initialPreferences =
    info.annotationPreferences ?? DEFAULT_ANNOTATION_PREFERENCES;
  const [carriedUpdates] = useState<AnnotationPreferencePatch>(() =>
    info.refreshFrom === undefined
      ? {}
      : (info.refreshAnnotationUpdates ?? []).reduce(
          mergeAnnotationPreferencePatch,
          {},
        ),
  );
  const [preferences, setPreferences] = useState(() =>
    mergeAnnotationPreferencePatch(initialPreferences, carriedUpdates),
  );
  const annotationUpdates = useRef(carriedUpdates);
  const detectElements = useCallback(
    (point: Point) =>
      invoke<DesktopRect[]>("selection_elements", {
        sessionId: info.sessionId,
        point,
      }),
    [info.sessionId],
  );
  const getToolbarLayout = useCallback(
    (area: DesktopRect) =>
      invoke<ImageLayout>("selection_toolbar_layout", {
        sessionId: info.sessionId,
        area,
      }),
    [info.sessionId],
  );
  const [pixelRatio, setPixelRatio] = useState(window.devicePixelRatio);
  const background = useRef<HTMLDivElement>(null);
  const frozenImageAt = useCallback(
    (point: Point): FrozenImage | undefined => {
      const images = background.current?.querySelectorAll("img");
      for (let index = info.displays.length - 1; index >= 0; index--) {
        const bounds = info.displays[index];
        const image = images?.[index];
        if (
          image?.naturalWidth &&
          point.x >= bounds.x &&
          point.x < bounds.x + bounds.width &&
          point.y >= bounds.y &&
          point.y < bounds.y + bounds.height
        )
          return { bounds, image };
      }
    },
    [info.displays],
  );
  const copyColor = useCallback(
    (rgb: PixelColor, format: ColorTextFormat) =>
      invoke<void>("selection_copy_color", {
        sessionId: info.sessionId,
        rgb,
        format,
      }),
    [info.sessionId],
  );
  const ready = useRef(false);
  const timings = useRef<{ decodeMs: number; viewportStarted: number } | null>(
    null,
  );
  const finished = useRef(false);
  function finish(
    selection: { start: Point; end: Point; action?: CaptureAction } | null,
    transition?: FrameTransition,
  ) {
    if (finished.current) return;
    if (transition && (!selectionReady || dimmed || info.scrollOnly)) return;
    if (info.historyReplay && (selection || transition?.type === "refresh"))
      return;
    if (
      transition?.type === "history" &&
      (transition.action === "show"
        ? info.historyReplay || !info.historyAvailable
        : !info.historyReplay ||
          (transition.action !== "return" && !info.historyPosition))
    )
      return;
    finished.current = true;
    if (info.historyReplay) setError("");
    setSubmission(transition ?? selection?.action ?? "complete");
    const updates = (
      Object.keys(
        annotationUpdates.current,
      ) as (keyof AnnotationPreferencePatch)[]
    ).flatMap<AnnotationPreferencePatch>((field) => {
      if (field === "shapeColors") {
        const shapeColors = Object.fromEntries(
          Object.entries(annotationUpdates.current.shapeColors ?? {}).filter(
            ([tool, color]) =>
              color.toLowerCase() !==
              shapeColorForTool(
                initialPreferences,
                tool as ShapeColorTool,
              ).toLowerCase(),
          ),
        );
        return Object.keys(shapeColors).length ? [{ shapeColors }] : [];
      }
      const changed =
        field === "paletteOrder"
          ? !samePaletteOrder(
              annotationUpdates.current.paletteOrder,
              initialPreferences.paletteOrder,
            )
          : field === "penWidths"
            ? !sameNumberList(
                annotationUpdates.current.penWidths ?? [],
                initialPreferences.penWidths ?? [],
              )
            : annotationUpdates.current[field] !== initialPreferences[field];
      return changed ? [{ [field]: annotationUpdates.current[field] }] : [];
    });
    void invoke("selection_finish", {
      sessionId: info.sessionId,
      selection: selection && {
        ...selection,
        ...(updates.length > 0 && { annotationUpdates: updates }),
      },
      failed: false,
      ...(transition?.type === "refresh" && {
        refresh: { region: transition.region, annotationUpdates: updates },
      }),
      ...(transition?.type === "history" && {
        history: {
          action: transition.action,
          region: transition.region,
          annotationUpdates: transition.action === "show" ? updates : [],
        },
      }),
    }).catch((cause: unknown) => {
      finished.current = false;
      setSubmission(undefined);
      setError(String(cause));
    });
  }

  useEffect(() => {
    let active = true;
    const images = [...(background.current?.querySelectorAll("img") ?? [])];
    const decodeStarted = performance.now();
    void Promise.all(images.map((image) => image.decode()))
      .then(async () => {
        if (!active) return;
        const decodedAt = performance.now();
        const timing = (timings.current ??= {
          decodeMs: Math.round(decodedAt - decodeStarted),
          viewportStarted: decodedAt,
        });
        // WebView2 can resize after the HWND; innerWidth/Height round to whole CSS pixels.
        const deadline = performance.now() + 2000;
        while (
          active &&
          info.physicalPixels &&
          (Math.abs(
            window.innerWidth * window.devicePixelRatio - info.desktop.width,
          ) > Math.max(1, window.devicePixelRatio / 2) ||
            Math.abs(
              window.innerHeight * window.devicePixelRatio -
                info.desktop.height,
            ) > Math.max(1, window.devicePixelRatio / 2))
        ) {
          if (performance.now() >= deadline)
            throw new Error("截图显示尺寸与屏幕不匹配，请重试。");
          await new Promise((resolve) => setTimeout(resolve, 16));
        }
        if (
          active &&
          info.physicalPixels &&
          pixelRatio !== window.devicePixelRatio
        ) {
          setPixelRatio(window.devicePixelRatio);
          return;
        }
        if (active && !ready.current) {
          ready.current = true;
          await invoke("selection_ready", {
            sessionId: info.sessionId,
            decodeMs: timing.decodeMs,
            viewportMs: Math.round(performance.now() - timing.viewportStarted),
          });
          if (active) {
            setSnapshotScales(
              info.displays.map((display, index) => {
                const image = images[index];
                if (!image?.naturalWidth || !image.naturalHeight) return;
                return Math.max(
                  image.naturalWidth / display.width,
                  image.naturalHeight / display.height,
                );
              }),
            );
          }
        }
      })
      .catch((cause: unknown) => {
        if (active && !finished.current) {
          finished.current = true;
          setError(String(cause));
          void invoke("selection_finish", {
            sessionId: info.sessionId,
            selection: null,
            failed: true,
          }).catch(() => {});
        }
      });
    return () => {
      active = false;
    };
  }, [info, pixelRatio]);

  const desktop = info.desktop;
  const layout =
    snapshotScales && !info.scrollOnly && !info.historyReplay
      ? geometryPresetLayout(
          desktop,
          info.displays,
          !!info.physicalPixels,
          snapshotScales,
        )
      : undefined;
  return (
    <>
      <div className="selection-background" ref={background} aria-hidden="true">
        {info.displays.map((display, index) => (
          <img
            key={index}
            alt=""
            src={`data:image/png;base64,${display.pngBase64}`}
            style={
              info.physicalPixels
                ? {
                    left: 0,
                    top: 0,
                    width: display.width,
                    height: display.height,
                    transform: `translate(${(display.x - desktop.x) / pixelRatio}px, ${(display.y - desktop.y) / pixelRatio}px) scale(${1 / pixelRatio})`,
                    transformOrigin: "top left",
                    imageRendering: "pixelated",
                  }
                : {
                    left: `${((display.x - desktop.x) / desktop.width) * 100}%`,
                    top: `${((display.y - desktop.y) / desktop.height) * 100}%`,
                    width: `${(display.width / desktop.width) * 100}%`,
                    height: `${(display.height / desktop.height) * 100}%`,
                  }
            }
          />
        ))}
      </div>
      {info.historyReplay ? (
        <SelectionHistoryReplay
          desktop={desktop}
          display={info.historyScreen ?? desktop}
          ready={selectionReady}
          locked={submission !== undefined || dimmed}
          position={info.historyPosition}
          pending={
            frameSubmission?.type === "history" &&
            frameSubmission.action !== "show"
              ? frameSubmission.action
              : undefined
          }
          error={error}
          onNavigate={(action) =>
            finish(null, { type: "history", action, region: null })
          }
          onCancel={() => finish(null)}
        />
      ) : (
        <SelectionOverlay
          desktop={desktop}
          pixelRatio={info.physicalPixels ? pixelRatio : undefined}
          displays={info.displays}
          scrollOnly={info.scrollOnly}
          previousRegion={info.previousRegion}
          previousRegions={info.previousRegions}
          initialRegion={info.initialRegion}
          initialRegionUnavailable={info.initialRegionUnavailable}
          refreshFailed={info.refreshFailed}
          refreshing={frameSubmission?.type === "refresh"}
          historyPending={frameSubmission?.type === "history"}
          historyFailed={info.historyFailed}
          activeWindow={info.activeWindow}
          frozenImageAt={selectionReady ? frozenImageAt : undefined}
          pickerLowercaseHex={info.pickerLowercaseHex}
          magnifierPreferences={info.magnifierPreferences}
          toolbarAlignment={info.toolbarAlignment}
          onCopyColor={copyColor}
          initialCursor={info.initialCursor}
          windows={info.windows}
          detectElements={
            !info.scrollOnly && info.elementDetection && selectionReady
              ? detectElements
              : undefined
          }
          getToolbarLayout={info.scrollOnly ? undefined : getToolbarLayout}
          snapshotScales={snapshotScales}
          geometryPresets={
            layout
              ? {
                  entries: presets,
                  layout,
                  onSave: (name, area) => onSavePreset({ name, area, layout }),
                  onRemove: onRemovePreset,
                }
              : undefined
          }
          initialAspect={initialAspect}
          onAspectChange={onAspectChange}
          toolbarLayoutReady={selectionReady}
          onCancel={() => finish(null)}
          onConfirm={(start, end, action) =>
            finish({ start, end, ...(action && { action }) })
          }
          onRefresh={
            selectionReady && !info.scrollOnly
              ? (area) => finish(null, { type: "refresh", region: area })
              : undefined
          }
          onShowHistory={
            selectionReady && !info.scrollOnly && info.historyAvailable
              ? (area) =>
                  finish(null, {
                    type: "history",
                    action: "show",
                    region: area,
                  })
              : undefined
          }
          error={error}
          border={info.border}
          annotationPreferences={preferences}
          onPreferenceChange={(patch) => {
            if (finished.current) return;
            setError("");
            annotationUpdates.current = mergeAnnotationPreferencePatch(
              annotationUpdates.current,
              patch,
            );
            setPreferences((current) =>
              mergeAnnotationPreferencePatch(current, patch),
            );
          }}
          locked={submission !== undefined}
          handoffAction={
            typeof submission === "string" && submission !== "complete"
              ? submission
              : undefined
          }
          dimmed={dimmed}
        />
      )}
    </>
  );
}
