import {
  forwardRef,
  useCallback,
  useEffect,
  useImperativeHandle,
  useRef,
  useState,
  type PointerEvent,
  type RefObject,
} from "react";
import { createPortal } from "react-dom";
import { invoke } from "@tauri-apps/api/core";
import { IconButton } from "./IconButton";
import { captureActions } from "./captureActions";
import {
  addAnnotation,
  annotationBounds,
  annotationFont,
  changeAnnotations,
  currentAnnotations,
  drawAnnotation,
  EMPTY_HISTORY,
  hitAnnotation,
  imagePoint,
  moveAnnotation,
  DEFAULT_ANNOTATION_PREFERENCES,
  MAX_STEP_NUMBER,
  type Annotation,
  type AnnotationDocument,
  type AnnotationHistory,
  type AnnotationPreferencePatch,
  type AnnotationPreferences,
  type AnnotationTool,
  type FontStyle,
  type ImagePoint,
  type StepStyle,
} from "./annotation";

export type AnnotationHandle = {
  flush: () => Promise<void>;
  history: () => AnnotationHistory;
  prepare: () => void;
  deselect: (restoreDefault?: boolean) => void;
  activate: (tool: AnnotationTool | "shape") => Promise<void>;
};
type TextEdit = { id: number; index: number | null; annotation: Annotation };
type Gesture = {
  pointerId: number | null;
  start: ImagePoint;
  index: number | null;
  original: Annotation;
  authorization: Promise<void>;
};
const SHAPES = [
  ["line", "直线", "M4 20 20 4"],
  ["arrow", "箭头", captureActions.shape.path],
  ["rectangle", "方框", "M4 5h16v14H4z"],
  ["ellipse", "椭圆", "M12 4a10 8 0 1 0 0 16 10 8 0 1 0 0-16"],
] as const;
const FONTS = [
  "Microsoft YaHei",
  "Arial",
  "SimSun",
  "sans-serif",
  "serif",
  "monospace",
];
const FONT_STYLES = [
  ["normal", "常规"],
  ["bold", "粗体"],
  ["italic", "斜体"],
  ["boldItalic", "粗斜体"],
] as const;
const STEP_STYLES = [
  ["arabic", "1 2 3"],
  ["roman", "Ⅰ Ⅱ Ⅲ"],
  ["circled", "① ② ③"],
] as const;

function pngFromCanvas(canvas: HTMLCanvasElement): Promise<string> {
  return new Promise((resolve, reject) => {
    canvas.toBlob((blob) => {
      if (!blob) {
        reject(new Error("无法按原始分辨率导出标注，请减少标注或重试。"));
        return;
      }
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result).split(",")[1]);
      reader.onerror = () => reject(new Error("无法读取标注图片，请重试。"));
      reader.readAsDataURL(blob);
    }, "image/png");
  });
}

export const AnnotationEditor = forwardRef<
  AnnotationHandle,
  {
    image: {
      imageId: string | null;
      width: number;
      height: number;
      pngBase64: string;
    };
    source: RefObject<HTMLImageElement | null>;
    controls: HTMLElement | null;
    settingsControls?: HTMLElement | null;
    initialDocument?: AnnotationDocument;
    initialHistory?: AnnotationHistory;
    preferences?: AnnotationPreferences;
    onPreferencesChange?: (update: AnnotationPreferencePatch) => void;
    onRequestOpen?: () => Promise<void>;
    open: boolean;
    busy: boolean;
  }
>(function AnnotationEditor(
  {
    image,
    source,
    controls,
    settingsControls,
    initialDocument,
    initialHistory,
    preferences: initialPreferences = DEFAULT_ANNOTATION_PREFERENCES,
    onPreferencesChange,
    onRequestOpen,
    open,
    busy,
  },
  ref,
) {
  const [chosenTool, setTool] = useState<AnnotationTool | null>(null);
  const [preferenceState, setPreferenceState] = useState({
    source: initialPreferences,
    value: initialPreferences,
  });
  if (preferenceState.source !== initialPreferences)
    setPreferenceState({
      source: initialPreferences,
      value: initialPreferences,
    });
  const [effect, setEffect] = useState<"mosaic" | "blur">("mosaic");
  const [effectShape, setEffectShape] = useState<"rectangle" | "ellipse">(
    "rectangle",
  );
  const [effectPreview, setEffectPreview] = useState<Annotation | null>(null);
  const [effectColor, setEffectColor] = useState("#ed3434");
  const [effectLineWidth, setEffectLineWidth] = useState(3);
  const [blockSize, setBlockSize] = useState(12);
  const [history, setHistory] = useState<AnnotationHistory>(
    () =>
      initialHistory ??
      (initialDocument
        ? { snapshots: [initialDocument.operations], position: 0 }
        : EMPTY_HISTORY),
  );
  const [selected, setSelected] = useState<number | null>(null);
  const [textEdit, setTextEdit] = useState<TextEdit | null>(null);
  const [error, setError] = useState("");
  const historyRef = useRef(history);
  const textEditRef = useRef(textEdit);
  const textEditId = useRef(0);
  const canvas = useRef<HTMLCanvasElement>(null);
  const draft = useRef<Annotation | null>(null);
  const gesture = useRef<Gesture | null>(null);
  const frame = useRef(0);
  const committed = useRef(JSON.stringify(initialDocument?.operations ?? []));
  const session = useRef<Promise<void> | null>(null);
  const operations = currentAnnotations(history);
  const preferences = preferenceState.value;
  const defaultTool = {
    shape: preferences.shape,
    text: "text",
    step: "step",
    redact: effect,
    none: "move",
  } as const;
  const tool = chosenTool ?? defaultTool[preferences.defaultMenu];
  // An expanded default menu leaves native image dragging available.
  const activeTool = open ? (chosenTool ?? "move") : "move";
  const visible = operations.length > 0 || activeTool !== "move";
  const shapeActive =
    tool === "line" ||
    tool === "arrow" ||
    tool === "rectangle" ||
    tool === "ellipse";
  const effectActive = tool === "mosaic" || tool === "blur";
  const shapeArmed = shapeActive && activeTool === tool;
  const effectArmed = effectActive && activeTool === tool;
  const stepActive = tool === "step";
  const textActive = tool === "text";
  const selection = selected !== null ? operations[selected] : undefined;
  const styled =
    textEdit?.annotation ?? (selection?.tool === tool ? selection : undefined);
  const color = textActive
    ? preferences.textColor
    : stepActive
      ? preferences.stepColor
      : effectActive
        ? effectColor
        : preferences.shapeColor;
  const fontFamily = stepActive
    ? preferences.stepFontFamily
    : preferences.fontFamily;
  const fontSize = stepActive ? preferences.stepFontSize : preferences.fontSize;
  const lineWidth = effectActive ? effectLineWidth : preferences.lineWidth;

  const begin = () => {
    if (!session.current) {
      session.current = invoke<void>("begin_annotations", {
        imageId: image.imageId,
      }).catch((cause: unknown) => {
        session.current = null;
        throw cause;
      });
    }
    return session.current;
  };

  const paint = useCallback(() => {
    const target = canvas.current;
    const original = source.current;
    if (!target || !original) throw new Error("原始截图尚未加载，请稍后重试。");
    if (
      image.width * image.height * 16 + image.pngBase64.length * 2 >
      512 * 1024 * 1024
    )
      throw new Error(
        "图片过大，无法在内存预算内按原画质标注；仍可直接复制或保存原图。",
      );
    const context = target.getContext("2d", { willReadFrequently: true });
    if (!context)
      throw new Error("当前环境无法创建原始分辨率画布，请直接保存原图。");
    context.clearRect(0, 0, image.width, image.height);
    context.imageSmoothingEnabled = false;
    context.drawImage(original, 0, 0);
    currentAnnotations(historyRef.current).forEach((operation, index) => {
      if (
        index !== textEditRef.current?.index &&
        index !== gesture.current?.index
      )
        drawAnnotation(context, operation);
    });
    if (draft.current) drawAnnotation(context, draft.current);
    target.dataset.painted = "true";
  }, [image.width, image.height, image.pngBase64.length, source]);

  const schedulePaint = () => {
    if (!frame.current)
      frame.current = requestAnimationFrame(() => {
        frame.current = 0;
        setEffectPreview(
          draft.current?.tool === "mosaic" || draft.current?.tool === "blur"
            ? draft.current
            : null,
        );
        try {
          paint();
        } catch (cause) {
          setError(String(cause));
        }
      });
  };
  const changeHistory = (next: AnnotationHistory) => {
    historyRef.current = next;
    setHistory(next);
    draft.current = null;
    gesture.current = null;
    setError("");
    schedulePaint();
  };
  const change = (next: Annotation[]) => {
    try {
      changeHistory(changeAnnotations(historyRef.current, next));
    } catch (cause) {
      draft.current = null;
      gesture.current = null;
      schedulePaint();
      setError(String(cause));
    }
  };
  const finishText = () => {
    const editing = textEditRef.current;
    if (!editing) return;
    textEditRef.current = null;
    setTextEdit(null);
    if (!editing.annotation.text.trim()) {
      schedulePaint();
      return;
    }
    const next = [...currentAnnotations(historyRef.current)];
    if (editing.index === null) next.push(editing.annotation);
    else next[editing.index] = editing.annotation;
    change(next);
    setSelected(editing.index ?? next.length - 1);
  };
  const cancelText = () => {
    textEditRef.current = null;
    setTextEdit(null);
    schedulePaint();
  };
  const deselect = (restoreDefault = false) => {
    cancelText();
    draft.current = null;
    gesture.current = null;
    setSelected(null);
    setTool(restoreDefault ? null : "move");
  };
  const activate = (next: AnnotationTool | "shape") => {
    finishText();
    return begin()
      .then(() => {
        setTool(next === "shape" ? preferences.shape : next);
        setSelected(null);
        setError("");
      })
      .catch((cause: unknown) => setError(String(cause)));
  };
  const fitStep = (annotation: Annotation): Annotation => {
    const surface = canvas.current;
    const bounds = annotationBounds(
      annotation,
      surface?.dataset.painted === "true"
        ? (surface.getContext("2d") ?? undefined)
        : undefined,
    );
    if (bounds.width > image.width || bounds.height > image.height)
      throw new Error("步骤标记放不进当前截图，请减小字号或扩大截图范围。");
    const center = (value: number, size: number, span: number) =>
      Math.max(size / 2, Math.min(span - size / 2, value));
    const point = {
      x: center(annotation.start.x, bounds.width, image.width),
      y: center(annotation.start.y, bounds.height, image.height),
    };
    return { ...annotation, start: point, end: point };
  };
  const operation = (point: ImagePoint): Annotation => {
    const annotation: Annotation = {
      tool: tool === "move" ? "rectangle" : tool,
      start: point,
      end: point,
      color,
      lineWidth,
      fontFamily,
      fontSize,
      text: "",
      blockSize,
      ...(effectActive ? { maskShape: effectShape } : {}),
      ...(textActive && preferences.fontStyle !== "normal"
        ? { fontStyle: preferences.fontStyle }
        : {}),
    };
    if (stepActive) {
      annotation.stepNumber =
        1 +
        currentAnnotations(historyRef.current).reduce(
          (last, operation) => Math.max(last, operation.stepNumber ?? 0),
          0,
        );
      if (annotation.stepNumber > MAX_STEP_NUMBER)
        throw new Error(`步骤编号最多可到 ${MAX_STEP_NUMBER}。`);
      annotation.stepStyle = preferences.stepStyle;
      return fitStep(annotation);
    }
    return annotation;
  };
  const select = (index: number) => {
    const annotation = currentAnnotations(historyRef.current)[index];
    setSelected(index);
    if (annotation.tool === "mosaic" || annotation.tool === "blur") {
      setEffect(annotation.tool);
      setEffectShape(annotation.maskShape ?? "rectangle");
      setEffectColor(annotation.color);
      setEffectLineWidth(annotation.lineWidth);
      setBlockSize(annotation.blockSize);
    }
  };
  const updateStyle = (
    update: Partial<Annotation>,
    preference?: AnnotationPreferencePatch,
  ) => {
    if (preference) {
      setPreferenceState((current) => ({
        ...current,
        value: { ...current.value, ...preference },
      }));
      onPreferencesChange?.(preference);
    }
    if (textEditRef.current) {
      const editing = {
        ...textEditRef.current,
        annotation: { ...textEditRef.current.annotation, ...update },
      };
      textEditRef.current = editing;
      setTextEdit(editing);
    } else if (selected !== null && styled) {
      const next = [...currentAnnotations(historyRef.current)];
      if (next[selected]) {
        try {
          const updated = { ...next[selected], ...update };
          next[selected] = updated.tool === "step" ? fitStep(updated) : updated;
          change(next);
        } catch (cause) {
          setError(String(cause));
        }
      }
    }
  };
  const chooseSubtool = async (
    next: Exclude<AnnotationTool, "move">,
    preference?: AnnotationPreferencePatch,
  ) => {
    if (activeTool === "move") {
      try {
        await begin();
      } catch (cause) {
        setError(String(cause));
        return;
      }
    }
    if (next === "mosaic" || next === "blur") setEffect(next);
    setTool(next);
    setError("");
    updateStyle({ tool: next }, preference);
  };

  useEffect(() => {
    if (!visible) return;
    const original = source.current;
    const redraw = () => {
      try {
        paint();
      } catch (cause) {
        setError(String(cause));
      }
    };
    if (original?.complete && original.naturalWidth > 0) redraw();
    original?.addEventListener("load", redraw);
    return () => {
      original?.removeEventListener("load", redraw);
    };
  }, [paint, visible, activeTool, source]);
  useEffect(() => () => cancelAnimationFrame(frame.current), []);

  useImperativeHandle(ref, () => ({
    deselect,
    activate,
    history: () => historyRef.current,
    prepare: () => {
      if (
        currentAnnotations(historyRef.current).length > 0 ||
        activeTool !== "move"
      )
        paint();
    },
    flush: async () => {
      finishText();
      if (gesture.current)
        throw new Error("请先完成当前标注，再保存或完成截图。");
      const operations = currentAnnotations(historyRef.current);
      const signature = JSON.stringify(operations);
      if (signature === committed.current) return;
      if (!image.imageId) throw new Error("截图状态未知，请重新打开截图。");
      await begin();
      const original = source.current;
      if (!original) throw new Error("原始截图尚未加载，请稍后重试。");
      await original.decode();
      if (
        original.naturalWidth !== image.width ||
        original.naturalHeight !== image.height
      )
        throw new Error("原始截图尺寸不匹配，未输出标注。");
      paint();
      const pngBase64 = await pngFromCanvas(canvas.current!);
      await invoke("commit_annotations", {
        imageId: image.imageId,
        pngBase64,
        document: { operations },
      });
      committed.current = signature;
    },
  }));

  useEffect(() => {
    if (!open || busy || selected === null) return;
    const remove = (event: KeyboardEvent) => {
      if (event.key !== "Backspace" && event.key !== "Delete") return;
      if (
        event.isComposing ||
        event.ctrlKey ||
        event.metaKey ||
        event.altKey ||
        gesture.current ||
        textEditRef.current ||
        (event.target as HTMLElement).closest(
          "input,textarea,select,[contenteditable=true]",
        )
      )
        return;
      event.preventDefault();
      const next = currentAnnotations(historyRef.current).filter(
        (_, index) => index !== selected,
      );
      change(next);
      setSelected(null);
      canvas.current?.focus({ preventScroll: true });
    };
    document.addEventListener("keydown", remove);
    return () => document.removeEventListener("keydown", remove);
  });

  const point = (event: { clientX: number; clientY: number }) =>
    imagePoint(
      { x: event.clientX, y: event.clientY },
      canvas.current!.getBoundingClientRect(),
      image.width,
      image.height,
    );
  const hit = (position: ImagePoint) =>
    hitAnnotation(
      currentAnnotations(historyRef.current),
      position,
      canvas.current?.getContext("2d") ?? undefined,
    );
  const cancelGesture = (event: PointerEvent<HTMLCanvasElement>) => {
    const current = gesture.current;
    if (!current) return;
    event.stopPropagation();
    if (current.pointerId !== event.pointerId) return;
    draft.current = null;
    gesture.current = null;
    schedulePaint();
  };
  const selectionBounds = selection ? annotationBounds(selection) : null;
  const settings = settingsControls ?? controls;
  return (
    <>
      <canvas
        ref={canvas}
        tabIndex={-1}
        className="annotation-canvas"
        width={image.width}
        height={image.height}
        hidden={!visible}
        style={{
          pointerEvents: open || operations.length > 0 ? "auto" : "none",
          cursor: activeTool === "move" ? "move" : "crosshair",
        }}
        aria-label="截图标注画布"
        onPointerDown={(event) => {
          if (busy || event.button !== 0) return;
          if (gesture.current) {
            event.stopPropagation();
            return;
          }
          try {
            const origin = point(event);
            const index = activeTool === "move" ? hit(origin) : null;
            if (index === null && (!open || activeTool === "move")) {
              setSelected(null);
              return;
            }
            event.stopPropagation();
            event.preventDefault();
            event.currentTarget.focus({ preventScroll: true });
            finishText();
            const authorization = begin();
            void authorization.catch((cause: unknown) => {
              if (gesture.current?.authorization === authorization) {
                gesture.current = null;
                draft.current = null;
                setSelected(null);
                schedulePaint();
              }
              setError(String(cause));
            });
            if (index !== null) {
              select(index);
              const annotation = currentAnnotations(historyRef.current)[index];
              gesture.current = {
                pointerId: event.pointerId,
                start: origin,
                index,
                original: annotation,
                authorization,
              };
              draft.current = annotation;
            } else if (tool === "text") {
              const editing = {
                id: ++textEditId.current,
                index: null,
                annotation: operation(origin),
              };
              textEditRef.current = editing;
              setTextEdit(editing);
              setSelected(null);
            } else {
              const annotation = operation(origin);
              gesture.current = {
                pointerId: event.pointerId,
                start: origin,
                index: null,
                original: annotation,
                authorization,
              };
              draft.current = annotation;
              setSelected(null);
            }
            if (gesture.current)
              event.currentTarget.setPointerCapture?.(event.pointerId);
            schedulePaint();
          } catch (cause) {
            setError(String(cause));
          }
        }}
        onPointerMove={(event) => {
          const current = gesture.current;
          if (!current) return;
          event.stopPropagation();
          if (current.pointerId !== event.pointerId) return;
          if (current.index === null && current.original.tool === "step")
            return;
          try {
            const end = point(event);
            draft.current =
              current.index === null
                ? { ...current.original, end }
                : moveAnnotation(
                    current.original,
                    { x: end.x - current.start.x, y: end.y - current.start.y },
                    image.width,
                    image.height,
                    canvas.current?.getContext("2d") ?? undefined,
                  );
            schedulePaint();
          } catch (cause) {
            setError(String(cause));
          }
        }}
        onPointerUp={async (event) => {
          const current = gesture.current;
          if (!current || !draft.current) return;
          event.stopPropagation();
          if (current.pointerId !== event.pointerId) return;
          try {
            const end = point(event);
            const newStep =
              current.index === null && current.original.tool === "step";
            const annotation =
              current.index === null
                ? newStep
                  ? current.original
                  : { ...current.original, end }
                : moveAnnotation(
                    current.original,
                    { x: end.x - current.start.x, y: end.y - current.start.y },
                    image.width,
                    image.height,
                    canvas.current?.getContext("2d") ?? undefined,
                  );
            current.pointerId = null;
            if (event.currentTarget.hasPointerCapture?.(event.pointerId))
              event.currentTarget.releasePointerCapture(event.pointerId);
            await current.authorization;
            if (gesture.current !== current) return;
            if (
              newStep ||
              Math.hypot(end.x - current.start.x, end.y - current.start.y) >= 1
            ) {
              if (current.index === null) {
                try {
                  changeHistory(addAnnotation(historyRef.current, annotation));
                } catch (cause) {
                  draft.current = null;
                  gesture.current = null;
                  schedulePaint();
                  setError(String(cause));
                }
              } else {
                const next = [...currentAnnotations(historyRef.current)];
                next[current.index] = annotation;
                change(next);
              }
            } else {
              draft.current = null;
              gesture.current = null;
              schedulePaint();
            }
          } catch (cause) {
            draft.current = null;
            gesture.current = null;
            schedulePaint();
            setError(String(cause));
          }
        }}
        onPointerCancel={cancelGesture}
        onLostPointerCapture={cancelGesture}
        onDoubleClick={async (event) => {
          if (busy) return;
          if (activeTool === "step") {
            event.stopPropagation();
            return;
          }
          const index = hit(point(event));
          if (index === null) return;
          event.stopPropagation();
          try {
            if (!open) {
              if (!onRequestOpen) return;
              await onRequestOpen();
            }
            await begin();
            select(index);
            const annotation = currentAnnotations(historyRef.current)[index];
            setTool(annotation.tool);
            if (annotation.tool === "text") {
              const editing = { id: ++textEditId.current, index, annotation };
              textEditRef.current = editing;
              setTextEdit(editing);
              schedulePaint();
            }
          } catch (cause) {
            setError(String(cause));
          }
        }}
      />
      {(textEdit || effectPreview || (open && selectionBounds)) && (
        <svg
          className="annotation-overlay"
          viewBox={`0 0 ${image.width} ${image.height}`}
          preserveAspectRatio="xMidYMid meet"
          aria-label="标注编辑层"
          style={{
            position: "absolute",
            inset: 0,
            width: "100%",
            height: "100%",
            pointerEvents: "none",
          }}
        >
          {open && selectionBounds && !textEdit && (
            <rect
              x={selectionBounds.x - 2}
              y={selectionBounds.y - 2}
              width={selectionBounds.width + 4}
              height={selectionBounds.height + 4}
              fill="none"
              stroke="#1683ff"
              strokeWidth={1}
              strokeDasharray="4 3"
              vectorEffect="non-scaling-stroke"
            />
          )}
          {effectPreview &&
            (() => {
              const bounds = annotationBounds(effectPreview);
              const outline = {
                fill: "none",
                stroke: effectPreview.color,
                strokeWidth: effectPreview.lineWidth,
                strokeDasharray: "4 3",
                vectorEffect: "non-scaling-stroke",
                "aria-label": "打码选区轮廓",
              };
              return effectPreview.maskShape === "ellipse" ? (
                <ellipse
                  {...outline}
                  cx={bounds.x + bounds.width / 2}
                  cy={bounds.y + bounds.height / 2}
                  rx={bounds.width / 2}
                  ry={bounds.height / 2}
                />
              ) : (
                <rect {...outline} {...bounds} />
              );
            })()}
          {textEdit && (
            <foreignObject
              x={textEdit.annotation.start.x}
              y={textEdit.annotation.start.y}
              width={Math.max(
                1,
                Math.min(
                  image.width - textEdit.annotation.start.x,
                  Math.max(
                    textEdit.annotation.fontSize * 2 + 2,
                    annotationBounds(
                      textEdit.annotation,
                      canvas.current?.getContext("2d") ?? undefined,
                    ).width +
                      textEdit.annotation.fontSize / 2 +
                      2,
                  ),
                ),
              )}
              height={Math.min(
                image.height - textEdit.annotation.start.y,
                Math.max(
                  textEdit.annotation.fontSize * 1.2 + 4,
                  textEdit.annotation.text.split("\n").length *
                    textEdit.annotation.fontSize *
                    1.2 +
                    4,
                ),
              )}
              style={{ pointerEvents: "auto" }}
            >
              <textarea
                key={textEdit.id}
                autoFocus
                title="Enter 换行，Ctrl / Cmd + Enter 完成，Esc 取消"
                className="annotation-inline-text"
                aria-label="标注文字"
                wrap="off"
                maxLength={2000}
                value={textEdit.annotation.text}
                style={{
                  boxSizing: "border-box",
                  width: "100%",
                  height: "100%",
                  resize: "none",
                  margin: 0,
                  padding: 0,
                  border: "1px solid #1683ff",
                  outline: "none",
                  color: textEdit.annotation.color,
                  font: annotationFont(textEdit.annotation),
                  lineHeight: 1.2,
                  background: "rgb(255 255 255 / 35%)",
                  borderRadius: 2,
                }}
                onPointerDown={(event) => event.stopPropagation()}
                onDoubleClick={(event) => event.stopPropagation()}
                onChange={(event) => {
                  const editing = {
                    ...textEditRef.current!,
                    annotation: {
                      ...textEditRef.current!.annotation,
                      text: event.target.value,
                    },
                  };
                  textEditRef.current = editing;
                  setTextEdit(editing);
                }}
                onBlur={finishText}
                onKeyDown={(event) => {
                  event.stopPropagation();
                  if (event.key === "Escape") {
                    event.preventDefault();
                    cancelText();
                    canvas.current?.focus({ preventScroll: true });
                  } else if (
                    event.key === "Enter" &&
                    (event.ctrlKey || event.metaKey) &&
                    !event.nativeEvent.isComposing
                  ) {
                    event.preventDefault();
                    finishText();
                    canvas.current?.focus({ preventScroll: true });
                  }
                }}
              />
            </foreignObject>
          )}
        </svg>
      )}
      {controls &&
        open &&
        createPortal(
          <>
            <IconButton
              label="移动与选择"
              path="m12 2 3 3h-2v6h6V9l3 3-3 3v-2h-6v6h2l-3 3-3-3h2v-6H5v2l-3-3 3-3v2h6V5H9z"
              disabled={busy}
              aria-pressed={activeTool === "move"}
              onClick={() => {
                finishText();
                setTool("move");
                setSelected(null);
              }}
            />
            <IconButton
              {...captureActions.text}
              disabled={busy}
              aria-pressed={activeTool === "text"}
              aria-expanded={tool === "text"}
              onClick={() => activate(activeTool === "text" ? "move" : "text")}
            />
            <IconButton
              label={captureActions.shape.label}
              path={
                SHAPES.find(
                  ([value]) =>
                    value === (shapeActive ? tool : preferences.shape),
                )![2]
              }
              disabled={busy}
              aria-pressed={shapeArmed}
              aria-expanded={shapeActive}
              onClick={() => activate(shapeArmed ? "move" : "shape")}
            />
            <IconButton
              {...captureActions.step}
              disabled={busy}
              aria-pressed={activeTool === "step"}
              aria-expanded={stepActive}
              onClick={() => activate(activeTool === "step" ? "move" : "step")}
            />
            <IconButton
              {...captureActions.redact}
              disabled={busy}
              aria-pressed={effectArmed}
              aria-expanded={effectActive}
              onClick={() => activate(effectArmed ? "move" : effect)}
            />
            <IconButton
              label="撤销标注"
              path="M8 4 3 9l5 5 M3 9h10a7 7 0 0 1 0 14"
              disabled={busy || history.position === 0}
              onClick={() => {
                cancelText();
                setSelected(null);
                changeHistory({ ...history, position: history.position - 1 });
              }}
            />
            <IconButton
              label="重做标注"
              path="m16 4 5 5-5 5 M21 9H11a7 7 0 0 0 0 14"
              disabled={
                busy || history.position === history.snapshots.length - 1
              }
              onClick={() => {
                cancelText();
                setSelected(null);
                changeHistory({ ...history, position: history.position + 1 });
              }}
            />
          </>,
          controls,
        )}
      {settings &&
        open &&
        (tool !== "move" || error) &&
        createPortal(
          <div
            className="annotation-controls"
            role="group"
            aria-label="标注参数"
            onPointerDown={(event) => event.stopPropagation()}
          >
            {shapeActive && (
              <div
                className="annotation-tools"
                role="group"
                aria-label="选择形状"
              >
                {SHAPES.map(([value, label, path]) => (
                  <IconButton
                    key={value}
                    label={label}
                    path={path}
                    disabled={busy}
                    aria-pressed={tool === value}
                    onClick={() => chooseSubtool(value, { shape: value })}
                  />
                ))}
              </div>
            )}
            {tool !== "move" && (
              <div className="annotation-settings">
                <label
                  title={effectActive ? "选区轮廓颜色（仅框选时显示）" : "颜色"}
                >
                  <input
                    type="color"
                    aria-label={effectActive ? "选区轮廓颜色" : "标注颜色"}
                    value={styled?.color ?? color}
                    disabled={busy}
                    onChange={(event) => {
                      const value = event.target.value;
                      if (effectActive) setEffectColor(value);
                      updateStyle(
                        { color: value },
                        effectActive
                          ? undefined
                          : textActive
                            ? { textColor: value }
                            : stepActive
                              ? { stepColor: value }
                              : { shapeColor: value },
                      );
                    }}
                  />
                </label>
                {(shapeActive || effectActive) && (
                  <label
                    title={
                      effectActive ? "选区轮廓线宽（仅框选时显示）" : "线宽"
                    }
                  >
                    <input
                      type="number"
                      aria-label={effectActive ? "选区轮廓线宽" : "标注线宽"}
                      min={1}
                      max={64}
                      value={styled?.lineWidth ?? lineWidth}
                      disabled={busy}
                      onChange={(event) => {
                        const value = Math.max(
                          1,
                          Math.min(
                            64,
                            Math.round(Number(event.target.value)) || 1,
                          ),
                        );
                        if (effectActive) setEffectLineWidth(value);
                        updateStyle(
                          { lineWidth: value },
                          effectActive ? undefined : { lineWidth: value },
                        );
                      }}
                    />
                  </label>
                )}
                {stepActive && (
                  <label title="编号样式">
                    <select
                      aria-label="编号样式"
                      value={styled?.stepStyle ?? preferences.stepStyle}
                      disabled={busy}
                      onChange={(event) => {
                        const value = event.target.value as StepStyle;
                        updateStyle({ stepStyle: value }, { stepStyle: value });
                      }}
                    >
                      {STEP_STYLES.map(([value, label]) => (
                        <option key={value} value={value}>
                          {label}
                        </option>
                      ))}
                    </select>
                  </label>
                )}
                {(textActive || stepActive) && (
                  <>
                    <label title="字体">
                      <select
                        aria-label={stepActive ? "步骤标记字体" : "标注字体"}
                        value={styled?.fontFamily ?? fontFamily}
                        disabled={busy}
                        onChange={(event) => {
                          const value = event.target.value;
                          updateStyle(
                            { fontFamily: value },
                            stepActive
                              ? { stepFontFamily: value }
                              : { fontFamily: value },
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
                        aria-label={stepActive ? "步骤标记大小" : "标注字号"}
                        min={8}
                        max={256}
                        value={styled?.fontSize ?? fontSize}
                        disabled={busy}
                        onChange={(event) => {
                          const value = Math.max(
                            8,
                            Math.min(
                              256,
                              Math.round(Number(event.target.value)) || 8,
                            ),
                          );
                          updateStyle(
                            { fontSize: value },
                            stepActive
                              ? { stepFontSize: value }
                              : { fontSize: value },
                          );
                        }}
                      />
                    </label>
                    {textActive && (
                      <label title="字形">
                        <select
                          aria-label="标注字形"
                          value={
                            styled
                              ? (styled.fontStyle ?? "normal")
                              : preferences.fontStyle
                          }
                          disabled={busy}
                          onChange={(event) => {
                            const value = event.target.value as FontStyle;
                            updateStyle(
                              { fontStyle: value },
                              { fontStyle: value },
                            );
                          }}
                        >
                          {FONT_STYLES.map(([value, label]) => (
                            <option key={value} value={value}>
                              {label}
                            </option>
                          ))}
                        </select>
                      </label>
                    )}
                  </>
                )}
                {effectActive && (
                  <>
                    <div
                      className="annotation-tools"
                      role="group"
                      aria-label="像素处理模式"
                    >
                      {(["mosaic", "blur"] as const).map((value) => (
                        <IconButton
                          key={value}
                          label={value === "mosaic" ? "像素马赛克" : "模糊"}
                          path={
                            value === "mosaic"
                              ? "M3 3h6v6H3z M15 3h6v6h-6z M9 9h6v6H9z M3 15h6v6H3z M15 15h6v6h-6z"
                              : "M4 7h16 M2 12h20 M4 17h16"
                          }
                          disabled={busy}
                          aria-pressed={effect === value}
                          onClick={() => chooseSubtool(value)}
                        />
                      ))}
                    </div>
                    <div
                      className="annotation-tools"
                      role="group"
                      aria-label="打码选区形状"
                    >
                      {SHAPES.filter(
                        ([value]) =>
                          value === "rectangle" || value === "ellipse",
                      ).map(([value, label, path]) => (
                        <IconButton
                          key={value}
                          label={`打码${label}`}
                          path={path}
                          disabled={busy}
                          aria-pressed={effectShape === value}
                          onClick={() => {
                            const next = value as "rectangle" | "ellipse";
                            setEffectShape(next);
                            updateStyle({ maskShape: next });
                          }}
                        />
                      ))}
                    </div>
                    <label title="强度">
                      <input
                        type="number"
                        aria-label={
                          effect === "blur" ? "模糊半径" : "马赛克块大小"
                        }
                        min={2}
                        max={128}
                        value={blockSize}
                        disabled={busy}
                        onChange={(event) => {
                          const value = Math.max(
                            2,
                            Math.min(128, Number(event.target.value) || 2),
                          );
                          setBlockSize(value);
                          updateStyle({ blockSize: value });
                        }}
                      />
                    </label>
                  </>
                )}
              </div>
            )}
            {error && (
              <p className="annotation-error" role="alert">
                {error}
              </p>
            )}
          </div>,
          settings,
        )}
    </>
  );
});
