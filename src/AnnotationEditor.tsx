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
import {
  captureAnnotationStart,
  isShapeTool,
  type CaptureAction,
  type CaptureAnnotationOption,
} from "./captureActions";
import {
  AnnotationMenu,
  DEFAULT_REDACTION_STYLE,
  type BrushShape,
} from "./AnnotationMenu";
import { AnnotationToolbarButtons } from "./CaptureToolbar";
import {
  addAnnotation,
  acceptsLineStyle,
  addPathPoint,
  annotationBounds,
  annotationFont,
  annotationRotationPivot,
  changeAnnotations,
  currentAnnotations,
  drawAnnotation,
  EMPTY_HISTORY,
  hitAnnotation,
  imagePoint,
  isPathTool,
  mergeAnnotationPreferencePatch,
  moveAnnotation,
  nextStepNumber,
  shapeColorForTool,
  stepDescription,
  stepDescriptionLayout,
  stepSeriesOptions,
  supportsBrushShape,
  supportsRotation,
  textBounds,
  unrotatedAnnotationBounds,
  usesPathPoints,
  DEFAULT_ANNOTATION_PREFERENCES,
  DEFAULT_MAGNIFICATION,
  DEFAULT_STEP_SERIES,
  MAX_ANNOTATIONS,
  MAX_STEP_NUMBER,
  MAX_STROKE_POINTS,
  MIN_STEP_NUMBER,
  type Annotation,
  type AnnotationDocument,
  type AnnotationHistory,
  type AnnotationPreferencePatch,
  type AnnotationPreferences,
  type AnnotationTool,
  type ImagePoint,
  type Magnification,
} from "./annotation";

export type AnnotationHandle = {
  flush: () => Promise<void>;
  history: () => AnnotationHistory;
  prepare: () => void;
  composeColorCard: (color: string) => Promise<string | undefined>;
  discardPaint: () => void;
  pixelSource: () => HTMLCanvasElement | HTMLImageElement | undefined;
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

function validStepNumber(value: number) {
  return (
    Number.isInteger(value) &&
    value >= MIN_STEP_NUMBER &&
    value <= MAX_STEP_NUMBER
  );
}

function stepNumberDelta({ key, code, shiftKey }: KeyboardEvent) {
  if (code === "NumpadAdd" || code === "NumpadSubtract") {
    if (shiftKey) return 0;
    return code === "NumpadAdd" ? 1 : -1;
  }
  if (key === "+") return 1;
  return !shiftKey && key === "-" ? -1 : 0;
}

function requiresAreaDrag(annotation: Annotation) {
  return (
    annotation.tool === "magnify" ||
    (supportsBrushShape(annotation.tool) && annotation.maskShape !== undefined)
  );
}

function rotationTransform(annotation?: Annotation) {
  if (!annotation?.rotation || !supportsRotation(annotation.tool)) return;
  const { x, y } = annotationRotationPivot(annotation);
  return `rotate(${annotation.rotation} ${x} ${y})`;
}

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
    settingsSuppressed?: boolean;
    initialDocument?: AnnotationDocument;
    initialHistory?: AnnotationHistory;
    incomingAction?: CaptureAction;
    preferences?: AnnotationPreferences;
    onPreferencesChange?: (update: AnnotationPreferencePatch) => void;
    onRequestOpen?: () => Promise<void>;
    fillViewport?: boolean;
    pointFromClient?: (
      point: ImagePoint,
      rect: DOMRect,
      width: number,
      height: number,
    ) => ImagePoint;
    open: boolean;
    busy: boolean;
    toolbarDisabled?: boolean;
  }
>(function AnnotationEditor(
  {
    image,
    source,
    controls,
    settingsControls,
    settingsSuppressed = false,
    initialDocument,
    initialHistory,
    incomingAction,
    preferences: initialPreferences = DEFAULT_ANNOTATION_PREFERENCES,
    onPreferencesChange,
    onRequestOpen,
    fillViewport = false,
    pointFromClient = imagePoint,
    open,
    busy,
    toolbarDisabled = busy,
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
    DEFAULT_REDACTION_STYLE.maskShape,
  );
  const [effectPreview, setEffectPreview] = useState<Annotation | null>(null);
  const [effectColor, setEffectColor] = useState<string>(
    DEFAULT_REDACTION_STYLE.color,
  );
  const [effectLineWidth, setEffectLineWidth] = useState<number>(
    DEFAULT_REDACTION_STYLE.lineWidth,
  );
  const [blockSize, setBlockSize] = useState<number>(
    DEFAULT_REDACTION_STYLE.blockSize,
  );
  const [pathWidths, setPathWidths] = useState({ highlighter: 18, eraser: 20 });
  const [brushShapes, setBrushShapes] = useState<
    Record<"highlighter" | "eraser", BrushShape>
  >({ highlighter: "freehand", eraser: "freehand" });
  const [preferredMagnification, setMagnification] = useState<Magnification>(
    DEFAULT_MAGNIFICATION,
  );
  const [activeStepSeries, setActiveStepSeries] = useState(DEFAULT_STEP_SERIES);
  const [stepStarts, setStepStarts] = useState(() => new Map<number, number>());
  const [polylinePending, setPolylinePending] = useState(false);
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
  const stepStartsRef = useRef(stepStarts);
  const textEditRef = useRef(textEdit);
  const textEditId = useRef(0);
  const canvas = useRef<HTMLCanvasElement>(null);
  const styleOnFocus = useRef<NumericStyle | null>(null);
  const draft = useRef<Annotation | null>(null);
  const polyline = useRef<Annotation | null>(null);
  const gesture = useRef<Gesture | null>(null);
  const frame = useRef(0);
  const committed = useRef(JSON.stringify(initialDocument?.operations ?? []));
  const session = useRef<Promise<void> | null>(null);
  const operations = currentAnnotations(history);
  const incoming = captureAnnotationStart(
    incomingAction,
    preferenceState.value,
  );
  const preferences = incoming?.preference
    ? mergeAnnotationPreferencePatch(preferenceState.value, incoming.preference)
    : preferenceState.value;
  const defaultTool = {
    shape: preferences.shape,
    text: "text",
    step: "step",
    redact: effect,
    none: "move",
  } as const;
  const tool =
    chosenTool ?? incoming?.tool ?? defaultTool[preferences.defaultMenu];
  // An expanded default menu leaves native image dragging available.
  const activeTool = open ? (chosenTool ?? "move") : "move";
  const visible = operations.length > 0 || activeTool !== "move";
  const shapeActive = isShapeTool(tool);
  const effectActive = tool === "mosaic" || tool === "blur";
  const stepActive = tool === "step";
  const textActive = tool === "text";
  const selection = selected !== null ? operations[selected] : undefined;
  const styled =
    textEdit?.annotation ??
    (selection?.tool === activeTool ? selection : undefined);
  const brushTool = supportsBrushShape(tool) ? tool : undefined;
  const brushShape =
    brushTool &&
    (styled ? (styled.maskShape ?? "freehand") : brushShapes[brushTool]);
  const brushMask = brushShape === "freehand" ? undefined : brushShape;
  const color =
    styled?.color ??
    (textActive
      ? preferences.textColor
      : stepActive
        ? preferences.stepColor
        : effectActive
          ? effectColor
          : shapeColorForTool(preferences, tool));
  const fontFamily =
    styled?.fontFamily ??
    (stepActive ? preferences.stepFontFamily : preferences.fontFamily);
  const fontSize =
    styled?.fontSize ??
    (stepActive ? preferences.stepFontSize : preferences.fontSize);
  const lineWidth =
    styled?.lineWidth ??
    (effectActive
      ? effectLineWidth
      : tool === "highlighter" || tool === "eraser"
        ? pathWidths[tool]
        : preferences.lineWidth);
  const lineStyle =
    (styled ? styled.lineStyle : preferences.lineStyle) ?? "solid";
  const magnification =
    styled?.tool === "magnify"
      ? (styled.magnification ?? DEFAULT_MAGNIFICATION)
      : preferredMagnification;
  const fontStyle = styled
    ? (styled.fontStyle ?? "normal")
    : stepActive
      ? (preferences.stepFontStyle ?? "normal")
      : preferences.fontStyle;
  const textAppearance = styled
    ? styled.textAppearance
    : preferences.textAppearance;
  const rotation =
    styled && supportsRotation(styled.tool)
      ? (styled.rotation ?? 0)
      : undefined;
  const stepStyle = styled?.stepStyle ?? preferences.stepStyle;
  const activeStepStart = stepStarts.get(activeStepSeries) ?? MIN_STEP_NUMBER;
  const emptyStepSeries =
    stepActive &&
    nextStepNumber(operations, activeStepSeries) === MIN_STEP_NUMBER;
  const selectedStep =
    selection?.tool === "step" && !textEdit ? selection : undefined;
  const stepSeries = stepActive
    ? stepSeriesOptions(
        operations,
        activeStepSeries,
        textEdit?.annotation.tool === "step"
          ? textEdit.annotation.stepSeries
          : undefined,
        stepStarts.keys(),
      )
    : undefined;
  const menu = shapeActive
    ? "shape"
    : textActive
      ? "text"
      : stepActive
        ? "step"
        : effectActive
          ? "redact"
          : "none";
  const pressedMenu =
    (chosenTool ?? incoming?.tool ?? activeTool) === tool ? menu : "none";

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
      if (index === textEditRef.current?.index) return;
      const current =
        index === gesture.current?.index ? draft.current : operation;
      if (current) drawAnnotation(context, current, original);
    });
    const editing = textEditRef.current?.annotation;
    if (editing?.tool === "step")
      drawAnnotation(context, { ...editing, text: "" });
    if (draft.current && gesture.current?.index == null)
      drawAnnotation(context, draft.current, original);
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
  const clearPolyline = () => {
    polyline.current = null;
    draft.current = null;
    setPolylinePending(false);
    schedulePaint();
  };
  const finishPolyline = () => {
    const operation = polyline.current;
    if (!operation) return;
    if (gesture.current) throw new Error("请先完成当前折点。");
    if (operation.points!.length < 2) {
      clearPolyline();
      return;
    }
    changeHistory(addAnnotation(historyRef.current, operation));
    clearPolyline();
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
      image.height,
    );
  const fitsStepDescription = (annotation: Annotation) =>
    annotation.tool !== "step" ||
    !annotation.text.trim() ||
    descriptionLayout(annotation).canEdit;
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
  const undo = () => {
    if (polyline.current) {
      gesture.current = null;
      clearPolyline();
      return true;
    }
    if (
      textEditRef.current?.annotation.tool === "step" &&
      textEditRef.current.index === null
    )
      finishText();
    else cancelText();
    const current = historyRef.current;
    if (textEditRef.current || current.position === 0) return false;
    setSelected(null);
    changeHistory({ ...current, position: current.position - 1 });
    return true;
  };
  const redo = () => {
    const current = historyRef.current;
    if (
      polyline.current ||
      current.position >= current.snapshots.length - 1 ||
      (textEditRef.current?.annotation.tool === "step" &&
        textEditRef.current.index === null)
    )
      return false;
    cancelText();
    setSelected(null);
    changeHistory({ ...current, position: current.position + 1 });
    return true;
  };
  const deselect = (restoreDefault = false) => {
    cancelText();
    clearPolyline();
    gesture.current = null;
    setSelected(null);
    setTool(restoreDefault ? null : "move");
  };
  const activate = (next: AnnotationTool | "shape") => {
    return Promise.resolve()
      .then(() => {
        finishPolyline();
        finishText();
        return next === "move" ? undefined : begin();
      })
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
    if (!fitsStepDescription(fitted))
      throw new Error(STEP_DESCRIPTION_SPACE_ERROR);
    return fitted;
  };
  const canChangeStepNumber = (value: number) =>
    validStepNumber(value) &&
    !busy &&
    !toolbarDisabled &&
    !gesture.current &&
    !textEditRef.current;
  const setStepStart = (value: number) => {
    if (
      !canChangeStepNumber(value) ||
      nextStepNumber(
        currentAnnotations(historyRef.current),
        activeStepSeries,
      ) !== MIN_STEP_NUMBER
    )
      return;
    const current = stepStartsRef.current;
    if ((current.get(activeStepSeries) ?? MIN_STEP_NUMBER) === value) return;
    const next = new Map(current);
    if (value === MIN_STEP_NUMBER) next.delete(activeStepSeries);
    else next.set(activeStepSeries, value);
    // Placement can follow a start-input blur within the same pointer event.
    stepStartsRef.current = next;
    setStepStarts(next);
  };
  const setSelectedStepNumber = (value: number) => {
    if (selected === null || !canChangeStepNumber(value)) return;
    const next = [...currentAnnotations(historyRef.current)];
    const step = next[selected];
    if (step?.tool !== "step" || (step.stepNumber ?? MIN_STEP_NUMBER) === value)
      return;
    try {
      next[selected] = fitStep({ ...step, stepNumber: value });
      change(next);
    } catch (cause) {
      setError(String(cause));
    }
  };
  const operation = (point: ImagePoint, style: NumericStyle): Annotation => {
    const drawingTool = tool === "move" ? "rectangle" : tool;
    const annotation: Annotation = {
      tool: drawingTool,
      start: point,
      end: point,
      color,
      lineWidth: style.lineWidth ?? lineWidth,
      ...(acceptsLineStyle(tool) && lineStyle !== "solid" ? { lineStyle } : {}),
      fontFamily,
      fontSize: style.fontSize ?? fontSize,
      text: "",
      blockSize,
      ...(usesPathPoints({ tool: drawingTool, maskShape: brushMask })
        ? { points: [point] }
        : {}),
      ...(brushMask ? { maskShape: brushMask } : {}),
      ...(effectActive ? { maskShape: effectShape } : {}),
      ...(drawingTool === "magnify" ? { magnification } : {}),
      ...((textActive || stepActive) && fontStyle !== "normal"
        ? { fontStyle }
        : {}),
      ...(textActive && preferences.textAppearance
        ? { textAppearance: preferences.textAppearance }
        : {}),
    };
    if (stepActive) {
      annotation.stepNumber = nextStepNumber(
        currentAnnotations(historyRef.current),
        activeStepSeries,
        stepStartsRef.current.get(activeStepSeries),
      );
      if (annotation.stepNumber > MAX_STEP_NUMBER)
        throw new Error(`步骤编号最多可到 ${MAX_STEP_NUMBER}。`);
      if (activeStepSeries !== DEFAULT_STEP_SERIES)
        annotation.stepSeries = activeStepSeries;
      annotation.stepStyle = stepStyle;
      return fitStep(annotation);
    }
    return annotation;
  };
  const select = (index: number) => {
    const annotation = currentAnnotations(historyRef.current)[index];
    const { tool } = annotation;
    setSelected(index);
    if (supportsBrushShape(tool)) {
      setBrushShapes((current) => ({
        ...current,
        [tool]: annotation.maskShape ?? "freehand",
      }));
    }
    if (tool === "mosaic" || tool === "blur") {
      setEffect(tool);
      setEffectShape(annotation.maskShape ?? "rectangle");
      setEffectColor(annotation.color);
      setEffectLineWidth(annotation.lineWidth);
      setBlockSize(annotation.blockSize);
    }
  };
  const updatePreferences = (patch: AnnotationPreferencePatch) => {
    setPreferenceState((current) => ({
      ...current,
      value: mergeAnnotationPreferencePatch(current.value, patch),
    }));
    onPreferencesChange?.(patch);
  };
  const updateStyle = (
    update: Partial<Annotation>,
    preference?: AnnotationPreferencePatch,
    updateSelection = true,
  ) => {
    if (update.rotation !== undefined) {
      const target = textEditRef.current?.annotation ?? styled;
      if (!target || !supportsRotation(target.tool)) return;
    }
    const applyUpdate = (annotation: Annotation) => {
      const updated = { ...annotation, ...update };
      if (
        updated.rotation !== undefined &&
        (updated.rotation === 0 || !supportsRotation(updated.tool))
      )
        delete updated.rotation;
      return updated;
    };
    if (textEditRef.current) {
      let annotation = applyUpdate(textEditRef.current.annotation);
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
    } else if (updateSelection && selected !== null && styled) {
      const next = [...currentAnnotations(historyRef.current)];
      if (next[selected]) {
        try {
          const updated = applyUpdate(next[selected]);
          next[selected] = updated.tool === "step" ? fitStep(updated) : updated;
          change(next);
        } catch (cause) {
          setError(String(cause));
          return;
        }
      }
    }
    if (polyline.current && update.rotation === undefined) {
      polyline.current = { ...polyline.current, ...update };
      draft.current = polyline.current;
      schedulePaint();
    }
    if (preference) updatePreferences(preference);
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
    const canEditSelection =
      activeTool !== "move" &&
      (next === tool ||
        (isShapeTool(next) &&
          isShapeTool(tool) &&
          !isPathTool(next) &&
          !isPathTool(tool) &&
          next !== "magnify" &&
          tool !== "magnify") ||
        ((next === "mosaic" || next === "blur") && effectActive));
    try {
      if (next !== tool) {
        finishPolyline();
        finishText();
        if (textEditRef.current) return;
      }
      if (activeTool === "move") await begin();
    } catch (cause) {
      setError(String(cause));
      return;
    }
    if (!canEditSelection) setSelected(null);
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
      canEditSelection,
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
    pixelSource: () => {
      if (gesture.current || textEditRef.current || polyline.current) return;
      const target = canvas.current;
      if (target && !target.hidden && target.dataset.painted === "true")
        return target;
      const original = source.current;
      if (
        original?.complete &&
        original.naturalWidth === image.width &&
        original.naturalHeight === image.height
      )
        return original;
    },
    prepare: () => {
      if (
        currentAnnotations(historyRef.current).length > 0 ||
        activeTool !== "move"
      )
        paint();
    },
    composeColorCard: async (color) => {
      const operations = currentAnnotations(historyRef.current);
      if (!operations.length) return;
      if (image.width !== 160 || image.height !== 100)
        throw new Error("色卡图片尺寸不正确。");

      const background = document.createElement("canvas");
      const target = document.createElement("canvas");
      background.width = target.width = image.width;
      background.height = target.height = image.height;
      const fill = background.getContext("2d");
      const context = target.getContext("2d", { willReadFrequently: true });
      if (!fill || !context) throw new Error("无法绘制色卡标注。");
      fill.fillStyle = color;
      fill.fillRect(0, 0, image.width, image.height);
      context.imageSmoothingEnabled = false;
      context.drawImage(background, 0, 0);
      for (const operation of operations)
        drawAnnotation(context, operation, background);
      return pngFromCanvas(target);
    },
    discardPaint: () => {
      const target = canvas.current;
      if (target?.dataset.painted !== "true") return;
      target.getContext("2d")?.clearRect(0, 0, target.width, target.height);
      delete target.dataset.painted;
    },
    flush: async () => {
      finishText();
      finishPolyline();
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
    if (!open || toolbarDisabled) return;
    const editByKey = (event: KeyboardEvent) => {
      if (
        event.defaultPrevented ||
        event.isComposing ||
        event.keyCode === 229 ||
        event.altKey ||
        gesture.current ||
        (event.target instanceof Element &&
          event.target.closest("input,textarea,select,[contenteditable=true]"))
      )
        return;
      if (event.ctrlKey || event.metaKey) {
        const key = event.key.toLowerCase();
        if (
          (key === "z" && (event.shiftKey ? redo() : undo())) ||
          (key === "y" && !event.shiftKey && redo())
        )
          event.preventDefault();
        return;
      }
      const delta = stepNumberDelta(event);
      if (delta) {
        if (busy || textEditRef.current || event.getModifierState("AltGraph"))
          return;
        const operations = currentAnnotations(historyRef.current);
        const step = selected === null ? undefined : operations[selected];
        if (step?.tool === "step") {
          event.preventDefault();
          setSelectedStepNumber((step.stepNumber ?? MIN_STEP_NUMBER) + delta);
        } else if (
          selected === null &&
          activeTool === "step" &&
          nextStepNumber(operations, activeStepSeries) === MIN_STEP_NUMBER
        ) {
          event.preventDefault();
          setStepStart(
            (stepStartsRef.current.get(activeStepSeries) ?? MIN_STEP_NUMBER) +
              delta,
          );
        }
        return;
      }
      if (
        selected === null ||
        textEditRef.current ||
        (event.key !== "Backspace" && event.key !== "Delete")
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
    document.addEventListener("keydown", editByKey);
    return () => document.removeEventListener("keydown", editByKey);
  });

  const point = (event: { clientX: number; clientY: number }) =>
    pointFromClient(
      { x: event.clientX, y: event.clientY },
      canvas.current!.getBoundingClientRect(),
      image.width,
      image.height,
    );
  const dragEnd = (
    annotation: Annotation,
    end: ImagePoint,
    constrain: boolean,
  ) => {
    if (!constrain || !requiresAreaDrag(annotation)) return end;
    const { start } = annotation;
    const dx = end.x - start.x;
    const dy = end.y - start.y;
    const xDirection = Math.sign(dx) || (start.x <= image.width / 2 ? 1 : -1);
    const yDirection = Math.sign(dy) || (start.y <= image.height / 2 ? 1 : -1);
    const side = Math.min(
      Math.max(Math.abs(dx), Math.abs(dy)),
      xDirection > 0 ? image.width - start.x : start.x,
      yDirection > 0 ? image.height - start.y : start.y,
    );
    return {
      x: start.x + xDirection * side,
      y: start.y + yDirection * side,
    };
  };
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
    draft.current = polyline.current;
    gesture.current = null;
    schedulePaint();
  };
  const inlineStep =
    textEdit?.annotation.tool === "step"
      ? descriptionLayout(textEdit.annotation)
      : null;
  const editingAppearance = textEdit?.annotation.textAppearance;
  const outlineInset = Math.ceil((editingAppearance?.outline?.width ?? 0) / 2);
  const editInputBounds = (annotation: Annotation) => {
    if (inlineStep) return inlineStep.input;
    const context = canvas.current?.getContext("2d") ?? undefined;
    const x = Math.max(0, annotation.start.x - outlineInset);
    const y = Math.max(0, annotation.start.y - outlineInset);
    const diagonal = annotation.rotation
      ? Math.hypot(image.width, image.height)
      : undefined;
    return {
      x,
      y,
      width: Math.max(
        1,
        Math.min(
          diagonal ?? image.width - x,
          Math.max(
            annotation.fontSize * 2 + 2,
            textBounds(annotation, context).width + annotation.fontSize / 2 + 2,
          ),
        ),
      ),
      height: Math.min(
        diagonal ?? image.height - y,
        Math.max(
          annotation.fontSize * 1.2 + 4,
          annotation.text.split("\n").length * annotation.fontSize * 1.2 + 4,
        ) +
          outlineInset * 2,
      ),
    };
  };
  const selectionRotation = rotationTransform(selection);
  const selectionBounds = selection
    ? unrotatedAnnotationBounds(
        selection,
        (selectionRotation ||
          selection.tool === "step" ||
          selection.textAppearance) &&
          selection.text
          ? (canvas.current?.getContext("2d") ?? undefined)
          : undefined,
      )
    : null;
  const editingStep = textEdit?.annotation.tool === "step";
  const inlineInput = textEdit && editInputBounds(textEdit.annotation);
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
        onContextMenu={(event) => {
          if (!polyline.current) return;
          event.preventDefault();
          event.stopPropagation();
          try {
            finishPolyline();
          } catch (cause) {
            setError(String(cause));
          }
        }}
        onKeyDown={(event) => {
          if (
            !polyline.current ||
            event.nativeEvent.isComposing ||
            (event.key !== "Enter" && event.key !== "Escape")
          )
            return;
          event.preventDefault();
          event.stopPropagation();
          try {
            if (event.key === "Escape") {
              if (gesture.current) gesture.current = null;
              clearPolyline();
            } else finishPolyline();
          } catch (cause) {
            setError(String(cause));
          }
        }}
        onPointerLeave={() => {
          if (!polyline.current || gesture.current) return;
          draft.current = polyline.current;
          schedulePaint();
        }}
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
                draft.current = polyline.current;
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
              const annotation =
                tool === "polyline" && polyline.current
                  ? polyline.current
                  : operation(origin, numericStyle);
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
          if (!current) {
            if (!polyline.current) return;
            try {
              draft.current = addPathPoint(polyline.current, point(event));
              schedulePaint();
            } catch (cause) {
              setError(String(cause));
            }
            return;
          }
          event.stopPropagation();
          if (current.pointerId !== event.pointerId) return;
          if (current.index === null && current.original.tool === "step")
            return;
          try {
            const end = point(event);
            const updated =
              current.index === null
                ? usesPathPoints(current.original)
                  ? addPathPoint(
                      current.original.tool === "polyline"
                        ? current.original
                        : (draft.current ?? current.original),
                      end,
                    )
                  : {
                      ...current.original,
                      end: dragEnd(current.original, end, event.shiftKey),
                    }
                : moveAnnotation(
                    current.original,
                    { x: end.x - current.start.x, y: end.y - current.start.y },
                    image.width,
                    image.height,
                    canvas.current?.getContext("2d") ?? undefined,
                  );
            draft.current = fitsStepDescription(updated)
              ? updated
              : current.original;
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
            const newPath =
              current.index === null && usesPathPoints(current.original);
            const newPolyline = newPath && current.original.tool === "polyline";
            const annotation =
              current.index === null
                ? newStep
                  ? current.original
                  : newPath
                    ? addPathPoint(
                        newPolyline ? current.original : draft.current,
                        end,
                      )
                    : {
                        ...current.original,
                        end: dragEnd(current.original, end, event.shiftKey),
                      }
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
            if (newPolyline) {
              if (annotation.points!.length >= MAX_STROKE_POINTS) {
                changeHistory(addAnnotation(historyRef.current, annotation));
                clearPolyline();
              } else {
                if (
                  currentAnnotations(historyRef.current).length >=
                  MAX_ANNOTATIONS
                )
                  throw new Error("最多添加 100 项标注，请先撤销部分操作。");
                polyline.current = annotation;
                gesture.current = null;
                draft.current = annotation;
                setPolylinePending(true);
                setError("");
                schedulePaint();
              }
              return;
            }
            if (!fitsStepDescription(annotation))
              throw new Error(STEP_DESCRIPTION_SPACE_ERROR);
            const newArea =
              current.index === null && requiresAreaDrag(annotation);
            const dragged = newArea
              ? annotation.start.x !== annotation.end.x &&
                annotation.start.y !== annotation.end.y
              : Math.hypot(end.x - current.start.x, end.y - current.start.y) >=
                1;
            if (newStep || newPath || dragged) {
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
            draft.current = polyline.current;
            gesture.current = null;
            schedulePaint();
            setError(String(cause));
          }
        }}
        onPointerCancel={cancelGesture}
        onLostPointerCapture={cancelGesture}
        onDoubleClick={async (event) => {
          if (busy) return;
          if (activeTool === "step" || isPathTool(activeTool)) {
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
          preserveAspectRatio={fillViewport ? "none" : "xMidYMid meet"}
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
              transform={selectionRotation}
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
          {inlineStep && textEdit && (
            <line
              aria-hidden="true"
              data-step-connector=""
              x1={inlineStep.connector.start.x}
              y1={inlineStep.connector.start.y}
              x2={inlineStep.connector.end.x}
              y2={inlineStep.connector.end.y}
              stroke={textEdit.annotation.color}
              strokeWidth={inlineStep.connector.width}
              strokeLinecap="round"
            />
          )}
          {textEdit && inlineInput && (
            <foreignObject
              {...inlineInput}
              transform={rotationTransform(textEdit.annotation)}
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
                  padding: outlineInset
                    ? `${textEdit.annotation.start.y - inlineInput.y}px ${outlineInset}px ${outlineInset}px ${textEdit.annotation.start.x - inlineInput.x}px`
                    : 0,
                  border: "1px solid #1683ff",
                  outline: "none",
                  color: textEdit.annotation.color,
                  font: annotationFont(textEdit.annotation, 1.2),
                  textAlign: inlineStep?.align,
                  background:
                    editingAppearance?.background ?? "rgb(255 255 255 / 35%)",
                  WebkitTextStroke:
                    editingAppearance?.outline &&
                    `${editingAppearance.outline.width}px ${editingAppearance.outline.color}`,
                  paintOrder: editingAppearance?.outline
                    ? "stroke fill"
                    : undefined,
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
                onBlur={(event) => {
                  if (
                    event.relatedTarget?.closest(
                      editingStep
                        ? "[data-annotation-step-series]"
                        : "[data-annotation-text-appearance]",
                    )
                  )
                    return;
                  finishText();
                }}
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
          <AnnotationToolbarButtons
            expanded={settingsSuppressed ? "none" : menu}
            pressed={pressedMenu}
            shape={shapeActive ? tool : preferences.shape}
            disabled={toolbarDisabled}
            onMove={() => {
              void activate("move");
            }}
            onPick={(category) =>
              activate(
                pressedMenu === category
                  ? "move"
                  : category === "redact"
                    ? effect
                    : category,
              )
            }
            onUndo={
              history.position > 0 || pendingStep || polylinePending
                ? undo
                : undefined
            }
            onRedo={
              history.position < history.snapshots.length - 1 &&
              !pendingStep &&
              !polylinePending
                ? redo
                : undefined
            }
          />,
          controls,
        )}
      {settings &&
        open &&
        !settingsSuppressed &&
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
              textAppearance,
              rotation,
              magnification,
            }}
            disabled={busy}
            nativeColorPicker
            stepSeries={
              stepSeries && {
                active: activeStepSeries,
                options: stepSeries.options,
                onChange: setActiveStepSeries,
                onCreate: () => {
                  if (!gesture.current && stepSeries.available !== undefined)
                    setActiveStepSeries(stepSeries.available);
                },
                canCreate: stepSeries.available !== undefined,
              }
            }
            stepNumbers={
              stepActive || selectedStep
                ? {
                    start:
                      emptyStepSeries && !textEdit
                        ? { value: activeStepStart, onChange: setStepStart }
                        : undefined,
                    selected: selectedStep
                      ? {
                          value: selectedStep.stepNumber ?? MIN_STEP_NUMBER,
                          onChange: setSelectedStepNumber,
                        }
                      : undefined,
                  }
                : undefined
            }
            onPick={chooseSubtool}
            onPaletteOrderChange={(paletteOrder) =>
              updatePreferences({ paletteOrder })
            }
            onPenWidthsChange={(penWidths) => updatePreferences({ penWidths })}
            onStyleChange={(update, preference) => {
              if (update.magnification !== undefined)
                setMagnification(update.magnification);
              if (effectActive) {
                if (update.color !== undefined) setEffectColor(update.color);
                if (update.lineWidth !== undefined)
                  setEffectLineWidth(update.lineWidth);
              }
              if (
                (tool === "eraser" || tool === "highlighter") &&
                update.lineWidth !== undefined
              ) {
                const width = update.lineWidth;
                setPathWidths((current) => ({ ...current, [tool]: width }));
              }
              updateStyle(
                update,
                preference?.textAppearance && styled ? undefined : preference,
              );
            }}
            brush={
              brushTool && brushShape
                ? {
                    shape: brushShape,
                    onChange: (shape) => {
                      setSelected(null);
                      setBrushShapes((current) => ({
                        ...current,
                        [brushTool]: shape,
                      }));
                    },
                  }
                : undefined
            }
            redaction={
              effectActive
                ? {
                    maskShape: effectShape,
                    blockSize,
                    onChange: (patch) => {
                      if (patch.maskShape !== undefined)
                        setEffectShape(patch.maskShape);
                      if (patch.blockSize !== undefined)
                        setBlockSize(patch.blockSize);
                      updateStyle(patch);
                    },
                  }
                : undefined
            }
            error={error}
          />,
          settings,
        )}
    </>
  );
});
