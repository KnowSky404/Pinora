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
import { shapeOptions, type CaptureAnnotationOption } from "./captureActions";
import { AnnotationMenu, AnnotationMenuButtons } from "./AnnotationMenu";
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
  stepDescription,
  stepDescriptionLayout,
  DEFAULT_ANNOTATION_PREFERENCES,
  MAX_ANNOTATIONS,
  MAX_STEP_NUMBER,
  type Annotation,
  type AnnotationDocument,
  type AnnotationHistory,
  type AnnotationPreferencePatch,
  type AnnotationPreferences,
  type AnnotationTool,
  type ImagePoint,
} from "./annotation";

export type AnnotationHandle = {
  flush: () => Promise<void>;
  history: () => AnnotationHistory;
  prepare: () => void;
  deselect: (restoreDefault?: boolean) => void;
  activateOption: (option: CaptureAnnotationOption) => Promise<void>;
  activate: (tool: AnnotationTool | "shape") => Promise<void>;
};
type TextEdit = { id: number; index: number | null; annotation: Annotation };
type NumericStyle = Partial<Pick<Annotation, "fontSize" | "lineWidth">>;
type Gesture = {
  pointerId: number | null;
  start: ImagePoint;
  index: number | null;
  original: Annotation;
  authorization: Promise<void>;
};
const STEP_DESCRIPTION_SPACE_ERROR =
  "步骤说明放不进当前截图，请减小字号或扩大截图范围。";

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
  const styleOnFocus = useRef<NumericStyle | null>(null);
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
  const stepActive = tool === "step";
  const textActive = tool === "text";
  const selection = selected !== null ? operations[selected] : undefined;
  const styled =
    textEdit?.annotation ??
    (selection?.tool === activeTool ? selection : undefined);
  const color =
    styled?.color ??
    (textActive
      ? preferences.textColor
      : stepActive
        ? preferences.stepColor
        : effectActive
          ? effectColor
          : preferences.shapeColor);
  const fontFamily =
    styled?.fontFamily ??
    (stepActive ? preferences.stepFontFamily : preferences.fontFamily);
  const fontSize =
    styled?.fontSize ??
    (stepActive ? preferences.stepFontSize : preferences.fontSize);
  const lineWidth =
    styled?.lineWidth ??
    (effectActive ? effectLineWidth : preferences.lineWidth);
  const lineStyle =
    (styled ? styled.lineStyle : preferences.lineStyle) ?? "solid";
  const fontStyle = styled
    ? (styled.fontStyle ?? "normal")
    : stepActive
      ? (preferences.stepFontStyle ?? "normal")
      : preferences.fontStyle;
  const stepStyle = styled?.stepStyle ?? preferences.stepStyle;
  const menu = shapeActive
    ? "shape"
    : textActive
      ? "text"
      : stepActive
        ? "step"
        : effectActive
          ? "redact"
          : "none";
  const pressedMenu = activeTool === tool ? menu : "none";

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
    const editing = textEditRef.current?.annotation;
    if (editing?.tool === "step")
      drawAnnotation(context, { ...editing, text: "" });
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
  const descriptionLayout = (annotation: Annotation) =>
    stepDescriptionLayout(
      annotation,
      canvas.current?.getContext("2d") ?? undefined,
      image.width,
    );
  const openText = (annotation: Annotation, index: number | null = null) => {
    if (annotation.tool === "step" && !descriptionLayout(annotation).canEdit)
      return false;
    const editing = { id: ++textEditId.current, index, annotation };
    textEditRef.current = editing;
    setTextEdit(editing);
    schedulePaint();
    return true;
  };
  const cancelText = () => {
    textEditRef.current = null;
    setTextEdit(null);
    schedulePaint();
  };
  const finishText = (discard = false) => {
    const editing = textEditRef.current;
    if (!editing) return;
    let { annotation } = editing;
    const next = [...currentAnnotations(historyRef.current)];
    if (annotation.tool === "step") {
      if (
        editing.index !== null &&
        (discard || next[editing.index] === annotation)
      ) {
        cancelText();
        return;
      }
      try {
        annotation = fitStep({
          ...annotation,
          text: discard || !annotation.text.trim() ? "" : annotation.text,
        });
      } catch (cause) {
        setError(String(cause));
        return;
      }
    } else if (discard || !annotation.text.trim()) {
      cancelText();
      return;
    }
    cancelText();
    if (
      annotation.tool === "step" &&
      editing.index !== null &&
      JSON.stringify(next[editing.index]) === JSON.stringify(annotation)
    )
      return;
    if (editing.index === null) next.push(annotation);
    else next[editing.index] = annotation;
    change(next);
    setSelected(editing.index ?? next.length - 1);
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
      { ...annotation, text: "" },
      annotation.text || surface?.dataset.painted === "true"
        ? (surface?.getContext("2d") ?? undefined)
        : undefined,
    );
    if (bounds.width > image.width || bounds.height > image.height)
      throw new Error("步骤标记放不进当前截图，请减小字号或扩大截图范围。");
    const shiftInto = (
      position: number,
      start: number,
      size: number,
      span: number,
    ) => position + Math.max(-start, Math.min(span - start - size, 0));
    const point = {
      x: shiftInto(annotation.start.x, bounds.x, bounds.width, image.width),
      y: shiftInto(annotation.start.y, bounds.y, bounds.height, image.height),
    };
    const fitted = { ...annotation, start: point, end: point };
    if (fitted.text.trim() && !descriptionLayout(fitted).canEdit)
      throw new Error(STEP_DESCRIPTION_SPACE_ERROR);
    return fitted;
  };
  const operation = (point: ImagePoint, style: NumericStyle): Annotation => {
    const annotation: Annotation = {
      tool: tool === "move" ? "rectangle" : tool,
      start: point,
      end: point,
      color,
      lineWidth: style.lineWidth ?? lineWidth,
      ...(shapeActive && lineStyle === "dashed" ? { lineStyle } : {}),
      fontFamily,
      fontSize: style.fontSize ?? fontSize,
      text: "",
      blockSize,
      ...(effectActive ? { maskShape: effectShape } : {}),
      ...((textActive || stepActive) && fontStyle !== "normal"
        ? { fontStyle }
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
      annotation.stepStyle = stepStyle;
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
    if (textEditRef.current) {
      let annotation = { ...textEditRef.current.annotation, ...update };
      if (annotation.tool === "step") {
        try {
          annotation = fitStep(annotation);
          if (!descriptionLayout(annotation).canEdit)
            throw new Error(STEP_DESCRIPTION_SPACE_ERROR);
        } catch (cause) {
          setError(String(cause));
          return;
        }
        schedulePaint();
      }
      const editing = {
        ...textEditRef.current,
        annotation,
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
          return;
        }
      }
    }
    if (preference) {
      setPreferenceState((current) => ({
        ...current,
        value: { ...current.value, ...preference },
      }));
      onPreferencesChange?.(preference);
    }
    if (styleOnFocus.current) {
      if (update.fontSize !== undefined)
        styleOnFocus.current.fontSize = update.fontSize;
      if (update.lineWidth !== undefined)
        styleOnFocus.current.lineWidth = update.lineWidth;
    }
  };
  const chooseSubtool = async (option: CaptureAnnotationOption) => {
    const next = option.tool;
    const preference = "preference" in option ? option.preference : undefined;
    if (activeTool === "move") {
      try {
        await begin();
      } catch (cause) {
        setError(String(cause));
        return;
      }
      setSelected(null);
    }
    if (next === "mosaic" || next === "blur") setEffect(next);
    setTool(next);
    setError("");
    updateStyle(
      {
        tool: next,
        ...(preference &&
          "fontStyle" in preference && { fontStyle: preference.fontStyle }),
        ...(preference &&
          "stepStyle" in preference && { stepStyle: preference.stepStyle }),
      },
      preference,
    );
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
    activateOption: chooseSubtool,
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
      if (gesture.current || textEditRef.current)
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
  const inlineStep =
    textEdit?.annotation.tool === "step"
      ? descriptionLayout(textEdit.annotation)
      : null;
  const editInputBounds = (annotation: Annotation) => {
    if (inlineStep) {
      const { x, y, align, inputWidth: width } = inlineStep;
      const height = Math.min(image.height, inlineStep.height + 4);
      return {
        x: align === "right" ? x - width : x,
        y: Math.max(0, Math.min(y, image.height - height)),
        width,
        height,
      };
    }
    const context = canvas.current?.getContext("2d") ?? undefined;
    return {
      x: annotation.start.x,
      y: annotation.start.y,
      width: Math.max(
        1,
        Math.min(
          image.width - annotation.start.x,
          Math.max(
            annotation.fontSize * 2 + 2,
            annotationBounds(annotation, context).width +
              annotation.fontSize / 2 +
              2,
          ),
        ),
      ),
      height: Math.min(
        image.height - annotation.start.y,
        Math.max(
          annotation.fontSize * 1.2 + 4,
          annotation.text.split("\n").length * annotation.fontSize * 1.2 + 4,
        ),
      ),
    };
  };
  const selectionBounds = selection
    ? annotationBounds(
        selection,
        selection.tool === "step" && selection.text
          ? (canvas.current?.getContext("2d") ?? undefined)
          : undefined,
      )
    : null;
  const editingStep = textEdit?.annotation.tool === "step";
  const pendingStep = editingStep && textEdit.index === null;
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
            const numericStyle: NumericStyle = {};
            // A focused number input commits on blur before React renders its new value.
            styleOnFocus.current = numericStyle;
            try {
              event.currentTarget.focus({ preventScroll: true });
            } finally {
              styleOnFocus.current = null;
            }
            finishText();
            if (textEditRef.current) return;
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
              openText(operation(origin, numericStyle));
              setSelected(null);
            } else {
              const annotation = operation(origin, numericStyle);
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
                  const autoText =
                    newStep && preferences.stepAutoText !== false;
                  if (autoText) {
                    if (
                      currentAnnotations(historyRef.current).length >=
                      MAX_ANNOTATIONS
                    )
                      throw new Error(
                        "最多添加 100 项标注，请先撤销部分操作。",
                      );
                    if (openText(annotation)) {
                      draft.current = null;
                      gesture.current = null;
                      setError("");
                      return;
                    }
                  }
                  changeHistory(addAnnotation(historyRef.current, annotation));
                  if (autoText) setError(STEP_DESCRIPTION_SPACE_ERROR);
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
            if (
              (annotation.tool === "text" || annotation.tool === "step") &&
              !openText(annotation, index)
            )
              setError(STEP_DESCRIPTION_SPACE_ERROR);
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
              {...editInputBounds(textEdit.annotation)}
              style={{ pointerEvents: "auto" }}
            >
              <textarea
                key={textEdit.id}
                autoFocus
                title={
                  editingStep
                    ? "Enter 完成，Esc 取消说明"
                    : "Enter 换行，Ctrl / Cmd + Enter 完成，Esc 取消"
                }
                className="annotation-inline-text"
                aria-label={editingStep ? "步骤说明" : "标注文字"}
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
                  font: annotationFont(textEdit.annotation, 1.2),
                  textAlign: inlineStep?.align,
                  background: "rgb(255 255 255 / 35%)",
                  borderRadius: 2,
                }}
                onPointerDown={(event) => event.stopPropagation()}
                onDoubleClick={(event) => event.stopPropagation()}
                onChange={(event) => {
                  if (textEditRef.current?.id !== textEdit.id) return;
                  const editing = {
                    ...textEditRef.current,
                    annotation: {
                      ...textEditRef.current.annotation,
                      text: editingStep
                        ? stepDescription(event.target.value)
                        : event.target.value,
                    },
                  };
                  textEditRef.current = editing;
                  setTextEdit(editing);
                }}
                onBlur={() => finishText()}
                onKeyDown={(event) => {
                  event.stopPropagation();
                  if (
                    event.nativeEvent.isComposing ||
                    event.nativeEvent.keyCode === 229
                  )
                    return;
                  if (event.key === "Escape") {
                    event.preventDefault();
                    finishText(true);
                    canvas.current?.focus({ preventScroll: true });
                  } else if (
                    event.key === "Enter" &&
                    (editingStep || event.ctrlKey || event.metaKey)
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
            <AnnotationMenuButtons
              expanded={menu}
              pressed={pressedMenu}
              shape={shapeActive ? tool : preferences.shape}
              disabled={busy}
              onPick={(category) =>
                activate(
                  pressedMenu === category
                    ? "move"
                    : category === "redact"
                      ? effect
                      : category,
                )
              }
            />
            <IconButton
              label="撤销标注"
              path="M8 4 3 9l5 5 M3 9h10a7 7 0 0 1 0 14"
              disabled={busy || (history.position === 0 && !pendingStep)}
              onClick={() => {
                if (
                  textEditRef.current?.annotation.tool === "step" &&
                  textEditRef.current.index === null
                )
                  finishText();
                else cancelText();
                const current = historyRef.current;
                if (textEditRef.current || current.position === 0) return;
                setSelected(null);
                changeHistory({ ...current, position: current.position - 1 });
              }}
            />
            <IconButton
              label="重做标注"
              path="m16 4 5 5-5 5 M21 9H11a7 7 0 0 0 0 14"
              disabled={
                busy ||
                history.position === history.snapshots.length - 1 ||
                pendingStep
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
        createPortal(
          <AnnotationMenu
            menu={menu}
            preferences={preferences}
            shape={shapeActive ? tool : preferences.shape}
            effect={effectActive ? tool : effect}
            style={{
              color,
              lineWidth,
              lineStyle,
              fontFamily,
              fontSize,
              fontStyle,
              stepStyle,
            }}
            disabled={busy}
            nativeColorPicker
            onPick={chooseSubtool}
            onStyleChange={(update, preference) => {
              if (effectActive) {
                if (update.color !== undefined) setEffectColor(update.color);
                if (update.lineWidth !== undefined)
                  setEffectLineWidth(update.lineWidth);
              }
              updateStyle(update, preference);
            }}
            extraSettings={
              effectActive && (
                <>
                  <div
                    className="annotation-tools"
                    role="group"
                    aria-label="打码选区形状"
                  >
                    {shapeOptions
                      .filter(
                        ([value]) =>
                          value === "rectangle" || value === "ellipse",
                      )
                      .map(([value, label, path]) => (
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
              )
            }
            error={error}
          />,
          settings,
        )}
    </>
  );
});
