import {
  forwardRef,
  useCallback,
  useEffect,
  useImperativeHandle,
  useRef,
  useState,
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
  type Annotation,
  type AnnotationDocument,
  type AnnotationHistory,
  type AnnotationTool,
  type ImagePoint,
} from "./annotation";

export type AnnotationHandle = {
  flush: () => Promise<void>;
  history: () => AnnotationHistory;
  prepare: () => void;
  deselect: () => void;
  activate: (tool: AnnotationTool) => Promise<void>;
};
type TextEdit = { id: number; index: number | null; annotation: Annotation };
type Gesture = {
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
    onRequestOpen,
    open,
    busy,
  },
  ref,
) {
  const [tool, setTool] = useState<AnnotationTool>("move");
  const [shape, setShape] = useState<
    "line" | "arrow" | "rectangle" | "ellipse"
  >("arrow");
  const [effect, setEffect] = useState<"mosaic" | "blur">("mosaic");
  const [effectShape, setEffectShape] = useState<"rectangle" | "ellipse">(
    "rectangle",
  );
  const [effectPreview, setEffectPreview] = useState<Annotation | null>(null);
  const effectActive = tool === "mosaic" || tool === "blur";
  const [color, setColor] = useState("#ed3434");
  const [lineWidth, setLineWidth] = useState(3);
  const [fontFamily, setFontFamily] = useState("Microsoft YaHei");
  const [fontSize, setFontSize] = useState(24);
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
  const activeTool = open ? tool : "move";
  const visible = operations.length > 0 || (open && tool !== "move");
  const shapeActive =
    tool === "line" ||
    tool === "arrow" ||
    tool === "rectangle" ||
    tool === "ellipse";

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
  const deselect = () => {
    cancelText();
    draft.current = null;
    gesture.current = null;
    setSelected(null);
    setTool("move");
  };
  const activate = (next: AnnotationTool) => {
    finishText();
    return begin()
      .then(() => {
        setTool(next);
        setSelected(null);
        setError("");
      })
      .catch((cause: unknown) => setError(String(cause)));
  };
  const operation = (point: ImagePoint): Annotation => ({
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
  });
  const select = (index: number) => {
    const annotation = currentAnnotations(historyRef.current)[index];
    setSelected(index);
    if (annotation.tool === "mosaic" || annotation.tool === "blur")
      setEffect(annotation.tool);
    setEffectShape(annotation.maskShape ?? "rectangle");
    setColor(annotation.color);
    setLineWidth(annotation.lineWidth);
    setFontFamily(annotation.fontFamily);
    setFontSize(annotation.fontSize);
    setBlockSize(annotation.blockSize);
    if (
      annotation.tool === "line" ||
      annotation.tool === "arrow" ||
      annotation.tool === "rectangle" ||
      annotation.tool === "ellipse"
    )
      setShape(annotation.tool);
  };
  const updateStyle = (update: Partial<Annotation>) => {
    if (textEditRef.current) {
      const editing = {
        ...textEditRef.current,
        annotation: { ...textEditRef.current.annotation, ...update },
      };
      textEditRef.current = editing;
      setTextEdit(editing);
    } else if (selected !== null) {
      const next = [...currentAnnotations(historyRef.current)];
      if (next[selected]) {
        next[selected] = { ...next[selected], ...update };
        change(next);
      }
    }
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
        (open && tool !== "move")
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
  const selection = selected !== null ? operations[selected] : undefined;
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
              gesture.current = {
                start: origin,
                index: null,
                original: operation(origin),
                authorization,
              };
              draft.current = operation(origin);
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
          try {
            const end = point(event);
            const annotation =
              current.index === null
                ? { ...current.original, end }
                : moveAnnotation(
                    current.original,
                    { x: end.x - current.start.x, y: end.y - current.start.y },
                    image.width,
                    image.height,
                    canvas.current?.getContext("2d") ?? undefined,
                  );
            if (event.currentTarget.hasPointerCapture?.(event.pointerId))
              event.currentTarget.releasePointerCapture(event.pointerId);
            await current.authorization;
            if (gesture.current !== current) return;
            if (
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
        onPointerCancel={() => {
          draft.current = null;
          gesture.current = null;
          schedulePaint();
        }}
        onDoubleClick={async (event) => {
          if (busy) return;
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
              aria-pressed={tool === "move"}
              onClick={() => {
                finishText();
                setTool("move");
                setSelected(null);
              }}
            />
            <IconButton
              {...captureActions.text}
              disabled={busy}
              aria-pressed={tool === "text"}
              aria-expanded={tool === "text"}
              onClick={() => activate(tool === "text" ? "move" : "text")}
            />
            <IconButton
              label={captureActions.shape.label}
              path={SHAPES.find(([value]) => value === shape)![2]}
              disabled={busy}
              aria-pressed={shapeActive}
              aria-expanded={shapeActive}
              onClick={() => activate(shapeActive ? "move" : shape)}
            />
            <IconButton
              {...captureActions.redact}
              disabled={busy}
              aria-pressed={effectActive}
              aria-expanded={effectActive}
              onClick={() => activate(effectActive ? "move" : effect)}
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
                    onClick={() => {
                      setShape(value);
                      setTool(value);
                      updateStyle({ tool: value });
                    }}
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
                    value={color}
                    disabled={busy}
                    onChange={(event) => {
                      setColor(event.target.value);
                      updateStyle({ color: event.target.value });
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
                      value={lineWidth}
                      disabled={busy}
                      onChange={(event) => {
                        const value = Math.max(
                          1,
                          Math.min(64, Number(event.target.value) || 1),
                        );
                        setLineWidth(value);
                        updateStyle({ lineWidth: value });
                      }}
                    />
                  </label>
                )}
                {tool === "text" && (
                  <>
                    <label title="字体">
                      <select
                        aria-label="标注字体"
                        value={fontFamily}
                        disabled={busy}
                        onChange={(event) => {
                          setFontFamily(event.target.value);
                          updateStyle({ fontFamily: event.target.value });
                        }}
                      >
                        {[
                          "Microsoft YaHei",
                          "Arial",
                          "SimSun",
                          "sans-serif",
                          "serif",
                          "monospace",
                        ].map((font) => (
                          <option key={font}>{font}</option>
                        ))}
                      </select>
                    </label>
                    <label title="字号">
                      <input
                        type="number"
                        aria-label="标注字号"
                        min={8}
                        max={256}
                        value={fontSize}
                        disabled={busy}
                        onChange={(event) => {
                          const value = Math.max(
                            8,
                            Math.min(256, Number(event.target.value) || 8),
                          );
                          setFontSize(value);
                          updateStyle({ fontSize: value });
                        }}
                      />
                    </label>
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
                          onClick={() => {
                            setEffect(value);
                            setTool(value);
                            updateStyle({ tool: value });
                          }}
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
