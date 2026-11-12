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
import {
  addAnnotation,
  drawAnnotation,
  EMPTY_HISTORY,
  imagePoint,
  type Annotation,
  type AnnotationHistory,
  type AnnotationTool,
  type ImagePoint,
} from "./annotation";

export type AnnotationHandle = { flush: () => Promise<void> };
const TOOLS: [AnnotationTool, string][] = [
  ["move", "移动"],
  ["text", "文字"],
  ["arrow", "箭头"],
  ["rectangle", "方框"],
  ["ellipse", "椭圆"],
  ["mosaic", "马赛克"],
];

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
    open: boolean;
    busy: boolean;
  }
>(function AnnotationEditor({ image, source, controls, open, busy }, ref) {
  const [tool, setTool] = useState<AnnotationTool>("move");
  const [color, setColor] = useState("#ed3434");
  const [lineWidth, setLineWidth] = useState(3);
  const [fontFamily, setFontFamily] = useState("Microsoft YaHei");
  const [fontSize, setFontSize] = useState(24);
  const [text, setText] = useState("");
  const [blockSize, setBlockSize] = useState(12);
  const [history, setHistory] = useState<AnnotationHistory>(EMPTY_HISTORY);
  const [error, setError] = useState("");
  const historyRef = useRef(history);
  const canvas = useRef<HTMLCanvasElement>(null);
  const draft = useRef<Annotation | null>(null);
  const start = useRef<ImagePoint | null>(null);
  const frame = useRef(0);
  const committed = useRef("[]");
  const activeTool = open ? tool : "move";
  const visible = history.position > 0 || activeTool !== "move";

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
    for (const operation of historyRef.current.operations.slice(
      0,
      historyRef.current.position,
    ))
      drawAnnotation(context, operation);
    if (draft.current) drawAnnotation(context, draft.current);
  }, [image.width, image.height, image.pngBase64.length, source]);

  const schedulePaint = () => {
    if (!frame.current)
      frame.current = requestAnimationFrame(() => {
        frame.current = 0;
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
    start.current = null;
    setError("");
    schedulePaint();
  };
  const add = (annotation: Annotation) => {
    try {
      changeHistory(addAnnotation(historyRef.current, annotation));
    } catch (cause) {
      draft.current = null;
      start.current = null;
      schedulePaint();
      setError(String(cause));
    }
  };
  const operation = (point: ImagePoint): Annotation => ({
    tool: tool === "move" ? "rectangle" : tool,
    start: point,
    end: point,
    color,
    lineWidth,
    fontFamily,
    fontSize,
    text,
    blockSize,
  });
  useEffect(() => {
    start.current = null;
    draft.current = null;
    if (!visible) return;
    const original = source.current;
    const redraw = () => {
      try {
        paint();
        setError("");
      } catch (cause) {
        setError(String(cause));
      }
    };
    const pending = requestAnimationFrame(redraw);
    original?.addEventListener("load", redraw);
    return () => {
      cancelAnimationFrame(pending);
      original?.removeEventListener("load", redraw);
    };
  }, [paint, visible, activeTool, source]);
  useEffect(() => () => cancelAnimationFrame(frame.current), []);

  useImperativeHandle(
    ref,
    () => ({
      flush: async () => {
        if (start.current) throw new Error("请先完成当前标注，再复制或保存。");
        const operations = historyRef.current.operations.slice(
          0,
          historyRef.current.position,
        );
        const signature = JSON.stringify(operations);
        if (signature === committed.current) return;
        if (!image.imageId) throw new Error("截图状态未知，请重新打开截图。");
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
        });
        committed.current = signature;
      },
    }),
    [image.imageId, image.width, image.height, paint, source],
  );

  const point = (event: { clientX: number; clientY: number }) =>
    imagePoint(
      { x: event.clientX, y: event.clientY },
      canvas.current!.getBoundingClientRect(),
      image.width,
      image.height,
    );
  return (
    <>
      <canvas
        ref={canvas}
        className="annotation-canvas"
        width={image.width}
        height={image.height}
        hidden={!visible}
        style={{ pointerEvents: activeTool === "move" ? "none" : "auto" }}
        aria-label="截图标注画布"
        onPointerDown={(event) => {
          if (activeTool === "move" || busy || event.button !== 0) return;
          event.stopPropagation();
          event.preventDefault();
          try {
            const origin = point(event);
            if (tool === "text") {
              if (!text.trim()) {
                setError("请先输入文字，再点击图片放置。");
                return;
              }
              add(operation(origin));
            } else {
              start.current = origin;
              draft.current = operation(origin);
              event.currentTarget.setPointerCapture?.(event.pointerId);
            }
          } catch (cause) {
            setError(String(cause));
          }
        }}
        onPointerMove={(event) => {
          if (!start.current || !draft.current) return;
          event.stopPropagation();
          try {
            draft.current = { ...draft.current, end: point(event) };
            schedulePaint();
          } catch (cause) {
            setError(String(cause));
          }
        }}
        onPointerUp={(event) => {
          if (!start.current || !draft.current) return;
          event.stopPropagation();
          try {
            const annotation = { ...draft.current, end: point(event) };
            if (event.currentTarget.hasPointerCapture?.(event.pointerId))
              event.currentTarget.releasePointerCapture(event.pointerId);
            if (
              Math.hypot(
                annotation.end.x - annotation.start.x,
                annotation.end.y - annotation.start.y,
              ) >= 1
            )
              add(annotation);
            else {
              start.current = null;
              draft.current = null;
              schedulePaint();
            }
          } catch (cause) {
            start.current = null;
            draft.current = null;
            setError(String(cause));
          }
        }}
        onPointerCancel={() => {
          start.current = null;
          draft.current = null;
          schedulePaint();
        }}
      />
      {controls &&
        open &&
        createPortal(
          <div
            className="annotation-controls"
            role="group"
            aria-label="标注工具"
            onPointerDown={(event) => event.stopPropagation()}
          >
            <div className="annotation-tools">
              {TOOLS.map(([value, label]) => (
                <button
                  key={value}
                  type="button"
                  aria-pressed={tool === value}
                  disabled={busy}
                  onClick={() => {
                    setTool(value);
                    start.current = null;
                    draft.current = null;
                  }}
                >
                  {label}
                </button>
              ))}
              <button
                type="button"
                aria-label="撤销标注"
                disabled={busy || history.position === 0}
                onClick={() =>
                  changeHistory({ ...history, position: history.position - 1 })
                }
              >
                撤销
              </button>
              <button
                type="button"
                aria-label="重做标注"
                disabled={
                  busy || history.position === history.operations.length
                }
                onClick={() =>
                  changeHistory({ ...history, position: history.position + 1 })
                }
              >
                重做
              </button>
            </div>
            <div className="annotation-settings">
              {tool !== "move" && tool !== "mosaic" && (
                <label>
                  颜色
                  <input
                    type="color"
                    aria-label="标注颜色"
                    value={color}
                    disabled={busy}
                    onChange={(event) => setColor(event.target.value)}
                  />
                </label>
              )}
              {(tool === "arrow" ||
                tool === "rectangle" ||
                tool === "ellipse") && (
                <label>
                  线宽
                  <input
                    type="number"
                    aria-label="标注线宽"
                    min={1}
                    max={64}
                    value={lineWidth}
                    disabled={busy}
                    onChange={(event) =>
                      setLineWidth(
                        Math.max(
                          1,
                          Math.min(64, Number(event.target.value) || 1),
                        ),
                      )
                    }
                  />
                </label>
              )}
              {tool === "text" && (
                <>
                  <label>
                    字体
                    <input
                      aria-label="标注字体"
                      list="annotation-fonts"
                      value={fontFamily}
                      maxLength={80}
                      disabled={busy}
                      onChange={(event) => setFontFamily(event.target.value)}
                    />
                  </label>
                  <datalist id="annotation-fonts">
                    <option>Microsoft YaHei</option>
                    <option>Arial</option>
                    <option>SimSun</option>
                    <option>sans-serif</option>
                    <option>serif</option>
                    <option>monospace</option>
                  </datalist>
                  <label>
                    字号
                    <input
                      type="number"
                      aria-label="标注字号"
                      min={8}
                      max={256}
                      value={fontSize}
                      disabled={busy}
                      onChange={(event) =>
                        setFontSize(
                          Math.max(
                            8,
                            Math.min(256, Number(event.target.value) || 8),
                          ),
                        )
                      }
                    />
                  </label>
                </>
              )}
              {tool === "mosaic" && (
                <label>
                  像素块
                  <input
                    type="number"
                    aria-label="马赛克块大小"
                    min={2}
                    max={128}
                    value={blockSize}
                    disabled={busy}
                    onChange={(event) =>
                      setBlockSize(
                        Math.max(
                          2,
                          Math.min(128, Number(event.target.value) || 2),
                        ),
                      )
                    }
                  />
                </label>
              )}
            </div>
            {tool === "text" ? (
              <label className="annotation-text">
                文字内容
                <textarea
                  aria-label="标注文字"
                  rows={2}
                  maxLength={2000}
                  value={text}
                  disabled={busy}
                  placeholder="输入文字后点击图片放置"
                  onChange={(event) => setText(event.target.value)}
                />
              </label>
            ) : (
              <p className="annotation-hint">
                {tool === "move"
                  ? "移动模式：拖动图片移动窗口。"
                  : "在图片上拖动绘制；按原始像素无损输出。"}
              </p>
            )}
            {error && (
              <p className="annotation-error" role="alert">
                {error}
              </p>
            )}
          </div>,
          controls,
        )}
    </>
  );
});
