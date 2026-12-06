const shapeColorTools = [
  "line",
  "arrow",
  "reverseArrow",
  "doubleArrow",
  "rectangle",
  "roundedRectangle",
  "ellipse",
  "pencil",
  "highlighter",
  "polyline",
] as const;
export type ShapeColorTool = (typeof shapeColorTools)[number];
export type AnnotationShape = ShapeColorTool | "magnify";
export type ShapeTool = AnnotationShape | "eraser";
export type AnnotationTool =
  "move" | "text" | "step" | ShapeTool | "mosaic" | "blur";
export type LineStyle = "solid" | "dashed" | "dotted";
export type Magnification = 2 | 3 | 4;
export type FontStyle = "normal" | "bold" | "italic" | "boldItalic";
export type TextAppearance = {
  background?: string;
  outline?: { color: string; width: number };
};
export type StepStyle =
  "arabic" | "roman" | "circled" | "uppercase" | "lowercase";
export type AnnotationPreferences = {
  defaultMenu: "shape" | "text" | "step" | "redact" | "none";
  shape: AnnotationShape;
  shapeColor: string;
  shapeColors?: Partial<Record<ShapeColorTool, string>>;
  paletteOrder?: number[];
  lineWidth: number;
  penWidths?: number[];
  lineStyle?: LineStyle;
  textColor: string;
  fontFamily: string;
  fontSize: number;
  fontStyle: FontStyle;
  textAppearance?: TextAppearance;
  stepColor: string;
  stepFontFamily: string;
  stepFontSize: number;
  stepFontStyle?: FontStyle;
  stepStyle: StepStyle;
  stepAutoText?: boolean;
};
export const DEFAULT_ANNOTATION_PREFERENCES: AnnotationPreferences = {
  defaultMenu: "shape",
  shape: "arrow",
  shapeColor: "#ed3434",
  lineWidth: 3,
  lineStyle: "solid",
  textColor: "#ed3434",
  fontFamily: "Microsoft YaHei",
  fontSize: 24,
  fontStyle: "normal",
  stepColor: "#ed3434",
  stepFontFamily: "Microsoft YaHei",
  stepFontSize: 24,
  stepFontStyle: "normal",
  stepStyle: "arabic",
  stepAutoText: true,
};
export type AnnotationPreferencePatch = Omit<
  Partial<AnnotationPreferences>,
  "defaultMenu" | "stepAutoText"
>;

export function supportsShapeColor(
  tool: AnnotationTool,
): tool is ShapeColorTool {
  return shapeColorTools.some((shape) => shape === tool);
}

export function shapeColorForTool(
  preferences: Pick<AnnotationPreferences, "shapeColor" | "shapeColors">,
  tool: AnnotationTool,
): string {
  return (
    (supportsShapeColor(tool) ? preferences.shapeColors?.[tool] : undefined) ??
    preferences.shapeColor
  );
}

export function mergeAnnotationPreferencePatch(
  current: AnnotationPreferences,
  patch: AnnotationPreferencePatch,
): AnnotationPreferences;
export function mergeAnnotationPreferencePatch(
  current: AnnotationPreferencePatch,
  patch: AnnotationPreferencePatch,
): AnnotationPreferencePatch;
export function mergeAnnotationPreferencePatch(
  current: AnnotationPreferencePatch,
  { shapeColors, ...patch }: AnnotationPreferencePatch,
): AnnotationPreferencePatch {
  return {
    ...current,
    ...patch,
    ...(shapeColors && {
      shapeColors: { ...current.shapeColors, ...shapeColors },
    }),
  };
}

export type ImagePoint = { x: number; y: number };
export type Annotation = {
  tool: Exclude<AnnotationTool, "move">;
  start: ImagePoint;
  end: ImagePoint;
  color: string;
  lineWidth: number;
  lineStyle?: LineStyle;
  fontFamily: string;
  fontSize: number;
  fontStyle?: FontStyle;
  textAppearance?: TextAppearance;
  text: string;
  rotation?: number;
  blockSize: number;
  maskShape?: "rectangle" | "ellipse";
  stepNumber?: number;
  stepSeries?: number;
  stepStyle?: StepStyle;
  points?: ImagePoint[];
  magnification?: Magnification;
};
export type AnnotationDocument = { operations: Annotation[] };
export type AnnotationHistory = { snapshots: Annotation[][]; position: number };
export const EMPTY_HISTORY: AnnotationHistory = {
  snapshots: [[]],
  position: 0,
};
export const MAX_ANNOTATIONS = 100;
export const MAX_PEN_WIDTH_PRESETS = 5;
export const MIN_PEN_WIDTH = 1;
export const MAX_PEN_WIDTH = 64;
export const MIN_STEP_NUMBER = 1;
export const MAX_STEP_NUMBER = 3999;
export const DEFAULT_STEP_SERIES = 1;
export const MAX_STROKE_POINTS = 256;
export const DEFAULT_MAGNIFICATION: Magnification = 2;
const MAX_HISTORY = 100;
const HIGHLIGHT_ALPHA = 0.35;

type RotatableShape = "rectangle" | "roundedRectangle" | "ellipse";

function isRotatableShape(tool: AnnotationTool): tool is RotatableShape {
  return (
    tool === "rectangle" || tool === "roundedRectangle" || tool === "ellipse"
  );
}

export function supportsRotation(
  tool: AnnotationTool,
): tool is "text" | RotatableShape {
  return tool === "text" || isRotatableShape(tool);
}

export function acceptsLineStyle(tool: AnnotationTool) {
  return (
    tool === "line" ||
    tool === "arrow" ||
    tool === "reverseArrow" ||
    tool === "doubleArrow" ||
    isRotatableShape(tool) ||
    tool === "pencil" ||
    tool === "polyline"
  );
}

export function isPathTool(tool: AnnotationTool) {
  return (
    tool === "pencil" ||
    tool === "highlighter" ||
    tool === "polyline" ||
    tool === "eraser"
  );
}

export function supportsBrushShape(
  tool: AnnotationTool,
): tool is "highlighter" | "eraser" {
  return tool === "highlighter" || tool === "eraser";
}

export function usesPathPoints({
  tool,
  maskShape,
}: Pick<Annotation, "tool" | "maskShape">) {
  return isPathTool(tool) && (!maskShape || !supportsBrushShape(tool));
}

export function addPathPoint(
  annotation: Annotation,
  point: ImagePoint,
): Annotation {
  if (Math.hypot(point.x - annotation.end.x, point.y - annotation.end.y) < 0.75)
    return annotation;
  let points = annotation.points ?? [annotation.start];
  if (points.length === MAX_STROKE_POINTS) {
    if (annotation.tool === "polyline") return annotation;
    points = points.filter(
      (_, index) => index % 2 === 0 || index === points.length - 1,
    );
  }
  return { ...annotation, points: [...points, point], end: point };
}

const ROMAN_DIGITS = [
  ["", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX"],
  ["", "X", "XX", "XXX", "XL", "L", "LX", "LXX", "LXXX", "XC"],
  ["", "C", "CC", "CCC", "CD", "D", "DC", "DCC", "DCCC", "CM"],
  ["", "M", "MM", "MMM"],
];

export function stepSeriesOptions(
  operations: readonly Annotation[],
  active: number,
  draftSeries?: number,
  configured: Iterable<number> = [],
) {
  const series = new Set([DEFAULT_STEP_SERIES, active, ...configured]);
  if (draftSeries !== undefined) series.add(draftSeries);
  for (const operation of operations) {
    if (operation.tool === "step")
      series.add(operation.stepSeries ?? DEFAULT_STEP_SERIES);
  }
  let available = DEFAULT_STEP_SERIES;
  while (series.has(available)) available++;
  return {
    options: [...series].sort((a, b) => a - b),
    available: available <= MAX_ANNOTATIONS ? available : undefined,
  };
}

export function nextStepNumber(
  operations: readonly Annotation[],
  series: number,
  start = MIN_STEP_NUMBER,
) {
  const lastNumber = operations.reduce(
    (last, operation) =>
      operation.tool === "step" &&
      (operation.stepSeries ?? DEFAULT_STEP_SERIES) === series
        ? Math.max(last, operation.stepNumber ?? MIN_STEP_NUMBER)
        : last,
    0,
  );
  return lastNumber === 0 ? start : lastNumber + 1;
}

function stepLabel(annotation: Annotation) {
  const number = annotation.stepNumber ?? MIN_STEP_NUMBER;
  if (
    annotation.stepStyle === "uppercase" ||
    annotation.stepStyle === "lowercase"
  ) {
    const first = annotation.stepStyle === "uppercase" ? 65 : 97;
    let label = "";
    for (let index = number - 1; index >= 0; index = Math.floor(index / 26) - 1)
      label = String.fromCharCode(first + (index % 26)) + label;
    return label;
  }
  return annotation.stepStyle === "roman"
    ? ROMAN_DIGITS.map(
        (digits, place) => digits[Math.floor(number / 10 ** place) % 10],
      )
        .reverse()
        .join("")
    : String(number);
}

function stepOutlineWidth(fontSize: number) {
  return Math.max(1, fontSize / 12);
}

export function currentAnnotations(history: AnnotationHistory): Annotation[] {
  return history.snapshots[history.position];
}

export function changeAnnotations(
  history: AnnotationHistory,
  operations: Annotation[],
): AnnotationHistory {
  if (operations.length > MAX_ANNOTATIONS)
    throw new Error("最多添加 100 项标注，请先撤销部分操作。");
  const snapshots = [
    ...history.snapshots.slice(0, history.position + 1),
    operations,
  ].slice(-(MAX_HISTORY + 1));
  return { snapshots, position: snapshots.length - 1 };
}

export function addAnnotation(
  history: AnnotationHistory,
  annotation: Annotation,
): AnnotationHistory {
  return changeAnnotations(history, [
    ...currentAnnotations(history),
    annotation,
  ]);
}

function stepNumberBounds(
  annotation: Annotation,
  context?: CanvasRenderingContext2D,
) {
  const label = stepLabel(annotation);
  const size = annotation.fontSize;
  let halfAdvance = (label.length * size * 0.65) / 2;
  let left = halfAdvance;
  let right = halfAdvance;
  if (context) {
    context.font = annotationFont(annotation);
    const alignment = context.textAlign;
    context.textAlign = "center";
    const metrics = context.measureText(label);
    context.textAlign = alignment;
    halfAdvance = metrics.width / 2;
    left = Math.max(0, metrics.actualBoundingBoxLeft ?? halfAdvance);
    right = Math.max(0, metrics.actualBoundingBoxRight ?? halfAdvance);
  }
  const circled = annotation.stepStyle === "circled";
  const outlineWidth = circled ? stepOutlineWidth(size) : 0;
  const height = size * (circled ? 1.5 : 1.2) + outlineWidth;
  if (circled) {
    const radius = Math.max(
      height / 2,
      Math.max(halfAdvance, left, right) + (size * 0.5 + outlineWidth) / 2,
    );
    left = radius;
    right = radius;
  }
  return {
    x: annotation.start.x - left,
    y: annotation.start.y - height / 2,
    width: left + right,
    height,
  };
}

export function stepDescription(value: string) {
  return value.replace(/[\r\n]+/g, " ");
}

export function stepDescriptionLayout(
  annotation: Annotation,
  context?: CanvasRenderingContext2D,
  imageWidth = context?.canvas?.width ?? Infinity,
  imageHeight = context?.canvas?.height ?? Infinity,
) {
  const number = stepNumberBounds(annotation, context);
  const size = annotation.fontSize;
  const gap = Math.max(8, size / 2);
  const inset = gap / 5;
  const { x: centerX, y: centerY } = annotation.start;
  const text = stepDescription(annotation.text);
  let textWidth = text.length * size;
  if (context && text) {
    const alignment = context.textAlign;
    context.textAlign = "left";
    const metrics = context.measureText(text);
    context.textAlign = alignment;
    textWidth = Math.max(metrics.width, metrics.actualBoundingBoxRight ?? 0);
  }
  const right = number.x + number.width + gap;
  const left = number.x - gap;
  const rightSpace = Math.max(0, imageWidth - right);
  const leftSpace = Math.max(0, left);
  const comfortableWidth = size * 2 + 2;
  const preferredWidth = Math.max(comfortableWidth, textWidth + size / 2 + 2);
  const minWidth = Math.max(2, size / 2);
  const height = size * 1.2;
  const inputHeight = Math.min(imageHeight, height + 4);
  const connectorWidth = stepOutlineWidth(size);
  const below = number.y + number.height + gap;
  const above = number.y - gap;
  const fitsBelow = imageHeight - below >= inputHeight;
  const fitsAbove = above >= inputHeight;
  if (
    Math.max(rightSpace, leftSpace) < Math.min(imageWidth, comfortableWidth) &&
    imageWidth >= minWidth &&
    (fitsBelow || fitsAbove)
  ) {
    const inputWidth = Math.min(imageWidth, preferredWidth);
    const inputX = Math.max(
      0,
      Math.min(centerX - inputWidth / 2, imageWidth - inputWidth),
    );
    const inputY = fitsBelow ? below : above - inputHeight;
    const x = inputX + inputWidth / 2;
    return {
      number,
      text,
      x,
      y: inputY + inputHeight / 2,
      width: Math.min(textWidth, inputWidth),
      height,
      align: "center" as const,
      input: { x: inputX, y: inputY, width: inputWidth, height: inputHeight },
      connector: {
        start: {
          x: centerX,
          y: fitsBelow ? number.y + number.height + inset : number.y - inset,
        },
        end: { x, y: fitsBelow ? below - inset : above + inset },
        width: connectorWidth,
      },
      canEdit: true,
    };
  }
  const onLeft = rightSpace < preferredWidth && leftSpace > rightSpace;
  const space = onLeft ? leftSpace : rightSpace;
  const x = onLeft ? left : right;
  const inputWidth = Math.min(preferredWidth, space);
  const inputY = Math.max(
    0,
    Math.min(centerY - inputHeight / 2, imageHeight - inputHeight),
  );
  return {
    number,
    text,
    x,
    y: inputY + inputHeight / 2,
    width: Math.min(textWidth, space),
    height,
    align: onLeft ? ("right" as const) : ("left" as const),
    input: {
      x: onLeft ? x - inputWidth : x,
      y: inputY,
      width: inputWidth,
      height: inputHeight,
    },
    connector: {
      start: {
        x: onLeft ? number.x - inset : number.x + number.width + inset,
        y: centerY,
      },
      end: { x: onLeft ? x + inset : x - inset, y: centerY },
      width: connectorWidth,
    },
    canEdit: space >= minWidth,
  };
}

export function annotationRotationPivot(annotation: Annotation): ImagePoint {
  const { tool, start, end } = annotation;
  return tool === "text"
    ? start
    : {
        x: (start.x + end.x) / 2,
        y: (start.y + end.y) / 2,
      };
}

function rotationComponents(degrees: number) {
  const angle = (degrees * Math.PI) / 180;
  // Keep axis-aligned quarter turns exact for edge hit tests and dragging.
  const quarterTurn = degrees % 90 === 0;
  const sine = Math.sin(angle);
  const cosine = Math.cos(angle);
  return quarterTurn
    ? { sine: Math.round(sine), cosine: Math.round(cosine) }
    : { sine, cosine };
}

function rotateAround(
  point: ImagePoint,
  pivot: ImagePoint,
  { sine, cosine }: ReturnType<typeof rotationComponents>,
) {
  const x = point.x - pivot.x;
  const y = point.y - pivot.y;
  return {
    x: pivot.x + x * cosine - y * sine,
    y: pivot.y + x * sine + y * cosine,
  };
}

export function unrotatedAnnotationBounds(
  annotation: Annotation,
  context?: CanvasRenderingContext2D,
) {
  if (annotation.tool === "step") {
    if (!annotation.text.trim()) return stepNumberBounds(annotation, context);
    const description = stepDescriptionLayout(annotation, context);
    const { number } = description;
    if (!description.width) return number;
    const textX =
      description.x -
      description.width * { left: 0, center: 0.5, right: 1 }[description.align];
    const textY = description.y - description.height / 2;
    const x = Math.min(number.x, textX);
    const y = Math.min(number.y, textY);
    return {
      x,
      y,
      width: Math.max(number.x + number.width, textX + description.width) - x,
      height:
        Math.max(number.y + number.height, textY + description.height) - y,
    };
  }
  if (annotation.tool === "text") return textBounds(annotation, context);
  if (annotation.points?.length) {
    const { points } = annotation;
    const x = Math.min(...points.map((point) => point.x));
    const y = Math.min(...points.map((point) => point.y));
    const radius = annotation.lineWidth / 2;
    return {
      x: x - radius,
      y: y - radius,
      width: Math.max(...points.map((point) => point.x)) - x + radius * 2,
      height: Math.max(...points.map((point) => point.y)) - y + radius * 2,
    };
  }
  return {
    x: Math.min(annotation.start.x, annotation.end.x),
    y: Math.min(annotation.start.y, annotation.end.y),
    width: Math.abs(annotation.end.x - annotation.start.x),
    height: Math.abs(annotation.end.y - annotation.start.y),
  };
}

function roundedRectangleRadius(width: number, height: number) {
  return Math.min(24, Math.min(width, height) / 5);
}

export function annotationBounds(
  annotation: Annotation,
  context?: CanvasRenderingContext2D,
) {
  const bounds = unrotatedAnnotationBounds(annotation, context);
  const { tool, rotation } = annotation;
  if (!rotation || !supportsRotation(tool)) return bounds;
  const { x, y, width, height } = bounds;
  const halfWidth = width / 2;
  const halfHeight = height / 2;
  const components = rotationComponents(rotation);
  const center = rotateAround(
    { x: x + halfWidth, y: y + halfHeight },
    annotationRotationPivot(annotation),
    components,
  );
  const cosine = Math.abs(components.cosine);
  const sine = Math.abs(components.sine);
  const radius =
    tool === "roundedRectangle" ? roundedRectangleRadius(width, height) : 0;
  const extentX =
    tool === "ellipse"
      ? Math.hypot(halfWidth * cosine, halfHeight * sine)
      : (halfWidth - radius) * cosine + (halfHeight - radius) * sine + radius;
  const extentY =
    tool === "ellipse"
      ? Math.hypot(halfWidth * sine, halfHeight * cosine)
      : (halfWidth - radius) * sine + (halfHeight - radius) * cosine + radius;
  return {
    x: center.x - extentX,
    y: center.y - extentY,
    width: extentX * 2,
    height: extentY * 2,
  };
}

function distanceToSegment(
  point: ImagePoint,
  start: ImagePoint,
  end: ImagePoint,
) {
  const dx = end.x - start.x;
  const dy = end.y - start.y;
  const length = dx * dx + dy * dy;
  const t =
    length === 0
      ? 0
      : Math.max(
          0,
          Math.min(
            1,
            ((point.x - start.x) * dx + (point.y - start.y) * dy) / length,
          ),
        );
  return Math.hypot(point.x - start.x - t * dx, point.y - start.y - t * dy);
}

function hitsEllipse(
  dx: number,
  dy: number,
  radiusX: number,
  radiusY: number,
  padding: number,
) {
  const x = Math.abs(dx);
  const y = Math.abs(dy);
  if (x > radiusX + padding || y > radiusY + padding) return false;
  if ((x / radiusX) ** 2 + (y / radiusY) ** 2 <= 1) return true;

  // Project the outside point onto the ellipse. The normalized length
  // decreases monotonically with the projection parameter.
  const squaredX = radiusX ** 2;
  const squaredY = radiusY ** 2;
  const weightedX = radiusX * x;
  const weightedY = radiusY * y;
  let low = 0;
  let high = Math.hypot(weightedX, weightedY);
  for (let iteration = 0; iteration < 48; iteration++) {
    const t = (low + high) / 2;
    if (Math.hypot(weightedX / (squaredX + t), weightedY / (squaredY + t)) > 1)
      low = t;
    else high = t;
  }
  const t = (low + high) / 2;
  return (
    Math.hypot((x * t) / (squaredX + t), (y * t) / (squaredY + t)) <= padding
  );
}

export function hitAnnotation(
  operations: Annotation[],
  point: ImagePoint,
  context?: CanvasRenderingContext2D,
  tolerance = 4,
): number | null {
  for (let index = operations.length - 1; index >= 0; index--) {
    const annotation = operations[index];
    if (
      annotation.points ||
      annotation.tool === "arrow" ||
      annotation.tool === "reverseArrow" ||
      annotation.tool === "doubleArrow" ||
      annotation.tool === "line"
    ) {
      const points = annotation.points ?? [annotation.start, annotation.end];
      if (
        points.some(
          (end, offset) =>
            distanceToSegment(point, points[Math.max(0, offset - 1)], end) <=
            Math.max(tolerance, annotation.lineWidth / 2),
        )
      )
        return index;
      continue;
    }
    const { tool } = annotation;
    const rotation = supportsRotation(tool) ? annotation.rotation : 0;
    const bounds = unrotatedAnnotationBounds(annotation, context);
    const hitPoint = rotation
      ? rotateAround(
          point,
          annotationRotationPivot(annotation),
          rotationComponents(-rotation),
        )
      : point;
    const padding =
      rotation && isRotatableShape(tool)
        ? Math.max(tolerance, annotation.lineWidth / 2)
        : tolerance;
    const radiusX = bounds.width / 2;
    const radiusY = bounds.height / 2;
    const dx = hitPoint.x - bounds.x - radiusX;
    const dy = hitPoint.y - bounds.y - radiusY;
    if (rotation && tool === "roundedRectangle") {
      const radius = roundedRectangleRadius(bounds.width, bounds.height);
      if (
        Math.hypot(
          Math.max(0, Math.abs(dx) - radiusX + radius),
          Math.max(0, Math.abs(dy) - radiusY + radius),
        ) <=
        radius + padding
      )
        return index;
      continue;
    }
    if (rotation && tool === "ellipse" && radiusX > 0 && radiusY > 0) {
      if (hitsEllipse(dx, dy, radiusX, radiusY, padding)) return index;
      continue;
    }
    if (
      tool === "magnify" ||
      (supportsBrushShape(tool) && annotation.maskShape === "ellipse")
    ) {
      const ellipsePadding = tool === "magnify" ? 0 : padding;
      if (radiusX + ellipsePadding <= 0 || radiusY + ellipsePadding <= 0)
        continue;
      if (
        (dx / (radiusX + ellipsePadding)) ** 2 +
          (dy / (radiusY + ellipsePadding)) ** 2 <=
        1
      )
        return index;
      continue;
    }
    if (
      hitPoint.x >= bounds.x - padding &&
      hitPoint.x <= bounds.x + bounds.width + padding &&
      hitPoint.y >= bounds.y - padding &&
      hitPoint.y <= bounds.y + bounds.height + padding
    )
      return index;
  }
  return null;
}

export function moveAnnotation(
  annotation: Annotation,
  delta: ImagePoint,
  width: number,
  height: number,
  context?: CanvasRenderingContext2D,
): Annotation {
  const bounds =
    annotation.tool === "step"
      ? stepNumberBounds(annotation, context)
      : annotationBounds(annotation, context);
  let minX = -bounds.x;
  let minY = -bounds.y;
  let maxX = width - bounds.x - bounds.width;
  let maxY = height - bounds.y - bounds.height;
  if (annotation.rotation && isRotatableShape(annotation.tool)) {
    const stroke = annotation.lineWidth / 2;
    const { start, end } = annotation;
    // The rotated outline and the serialized source endpoints both need to fit.
    minX = Math.max(minX + stroke, -start.x, -end.x);
    minY = Math.max(minY + stroke, -start.y, -end.y);
    maxX = Math.min(maxX - stroke, width - start.x, width - end.x);
    maxY = Math.min(maxY - stroke, height - start.y, height - end.y);
  }
  const dx = Math.max(Math.min(0, minX), Math.min(Math.max(0, maxX), delta.x));
  const dy = Math.max(Math.min(0, minY), Math.min(Math.max(0, maxY), delta.y));
  const translate = ({ x, y }: ImagePoint) => ({ x: x + dx, y: y + dy });
  return {
    ...annotation,
    start: translate(annotation.start),
    end: translate(annotation.end),
    ...(annotation.points && { points: annotation.points.map(translate) }),
  };
}

export function annotationFont(annotation: Annotation, lineHeight?: number) {
  const family = annotation.fontFamily.trim() || "sans-serif";
  const cssFamily = ["sans-serif", "serif", "monospace"].includes(family)
    ? family
    : JSON.stringify(family);
  const style =
    annotation.fontStyle === "boldItalic"
      ? "italic bold "
      : annotation.fontStyle === "bold" || annotation.fontStyle === "italic"
        ? `${annotation.fontStyle} `
        : "";
  const height = lineHeight === undefined ? "" : `/${lineHeight}`;
  return `${style}${annotation.fontSize}px${height} ${cssFamily}`;
}

export function textBounds(
  annotation: Annotation,
  context?: CanvasRenderingContext2D,
) {
  const lines = annotation.text.split("\n");
  const lineHeight = annotation.fontSize * 1.2;
  const { background, outline } = annotation.textAppearance ?? {};
  const measureInk = Boolean(background || outline || annotation.rotation);
  let left = 0;
  let top = 0;
  let right = 1;
  let bottom = lines.length * lineHeight;
  if (context) {
    if (measureInk) {
      context.save();
      context.textAlign = "left";
      context.textBaseline = "top";
    }
    context.font = annotationFont(annotation);
  }
  lines.forEach((line, index) => {
    const metrics = context?.measureText(line);
    right = Math.max(
      right,
      metrics?.width ?? line.length * annotation.fontSize,
    );
    if (measureInk && metrics) {
      left = Math.min(left, -(metrics.actualBoundingBoxLeft ?? 0));
      top = Math.min(
        top,
        index * lineHeight - (metrics.actualBoundingBoxAscent ?? 0),
      );
      right = Math.max(right, metrics.actualBoundingBoxRight ?? 0);
      bottom = Math.max(
        bottom,
        index * lineHeight + (metrics.actualBoundingBoxDescent ?? 0),
      );
    }
  });
  if (measureInk) context?.restore();
  const margin =
    (outline?.width ?? 0) / 2 +
    (background ? Math.max(2, Math.ceil(annotation.fontSize / 8)) : 0);
  return {
    x: annotation.start.x + left - margin,
    y: annotation.start.y + top - margin,
    width: right - left + margin * 2,
    height: bottom - top + margin * 2,
  };
}

export function imagePoint(
  client: ImagePoint,
  bounds: { left: number; top: number; width: number; height: number },
  width: number,
  height: number,
): ImagePoint {
  const scale = Math.min(bounds.width / width, bounds.height / height);
  if (!Number.isFinite(scale) || scale <= 0)
    throw new Error("图片显示尺寸尚未就绪，请稍后重试。");
  return {
    x: Math.max(
      0,
      Math.min(
        width,
        (client.x - bounds.left - (bounds.width - width * scale) / 2) / scale,
      ),
    ),
    y: Math.max(
      0,
      Math.min(
        height,
        (client.y - bounds.top - (bounds.height - height * scale) / 2) / scale,
      ),
    ),
  };
}

export function mosaicPixels(
  data: Uint8ClampedArray,
  width: number,
  height: number,
  blockSize: number,
) {
  const block = Math.max(2, Math.round(blockSize));
  for (let y = 0; y < height; y += block) {
    for (let x = 0; x < width; x += block) {
      const right = Math.min(width, x + block);
      const bottom = Math.min(height, y + block);
      const sums = [0, 0, 0, 0];
      for (let py = y; py < bottom; py++) {
        for (let px = x; px < right; px++) {
          const offset = (py * width + px) * 4;
          for (let channel = 0; channel < 4; channel++)
            sums[channel] += data[offset + channel];
        }
      }
      const count = (right - x) * (bottom - y);
      for (let py = y; py < bottom; py++) {
        for (let px = x; px < right; px++) {
          const offset = (py * width + px) * 4;
          for (let channel = 0; channel < 4; channel++)
            data[offset + channel] = Math.round(sums[channel] / count);
        }
      }
    }
  }
}

// Two sliding box passes keep work linear in the selected pixel count.
export function blurPixels(
  data: Uint8ClampedArray,
  width: number,
  height: number,
  radius: number,
) {
  if (
    data.length !== width * height * 4 ||
    width < 1 ||
    height < 1 ||
    !Number.isFinite(radius)
  )
    throw new Error("模糊区域无效。");
  if (data.length > 64 * 1024 * 1024)
    throw new Error("模糊区域过大，请分块处理。");
  const size = Math.max(1, Math.min(128, Math.round(radius)));
  const temporary = new Uint8ClampedArray(data.length);
  for (let pass = 0; pass < 2; pass++) {
    const source = pass === 0 ? data : temporary;
    const target = pass === 0 ? temporary : data;
    const length = pass === 0 ? width : height;
    const rows = pass === 0 ? height : width;
    for (let row = 0; row < rows; row++) {
      const sums = [0, 0, 0, 0];
      const offset = (column: number) =>
        (pass === 0 ? row * width + column : column * width + row) * 4;
      const add = (column: number, sign: number) => {
        const index = offset(column);
        const alpha = source[index + 3] / 255;
        for (let c = 0; c < 3; c++) sums[c] += source[index + c] * alpha * sign;
        sums[3] += source[index + 3] * sign;
      };
      for (let column = 0; column <= Math.min(size, length - 1); column++)
        add(column, 1);
      for (let column = 0; column < length; column++) {
        const count =
          Math.min(length - 1, column + size) - Math.max(0, column - size) + 1;
        const index = offset(column);
        for (let c = 0; c < 3; c++)
          target[index + c] = sums[3] > 0 ? (sums[c] * 255) / sums[3] : 0;
        target[index + 3] = sums[3] / count;
        if (column - size >= 0) add(column - size, -1);
        if (column + size + 1 < length) add(column + size + 1, 1);
      }
    }
  }
}

function setStrokePattern(
  context: CanvasRenderingContext2D,
  style: LineStyle | undefined,
  width: number,
) {
  if (style === "dashed") context.setLineDash([width * 4, width * 3]);
  if (style === "dotted") {
    // Keep the round caps visible and thin dots separated after pixel rounding.
    context.setLineDash([width * 0.02, Math.max(3, width * 2)]);
  }
}

function replacePixelsInClip(context: CanvasRenderingContext2D) {
  context.clip();
  context.globalCompositeOperation = "copy";
  context.globalAlpha = 1;
}

function drawMagnification(
  context: CanvasRenderingContext2D,
  annotation: Annotation,
) {
  const { x, y, width, height } = annotationBounds(annotation);
  if (width <= 0 || height <= 0) return;
  const factor = annotation.magnification ?? DEFAULT_MAGNIFICATION;
  const radiusX = width / 2;
  const radiusY = height / 2;
  const centerX = x + radiusX;
  const centerY = y + radiusY;
  context.save();
  try {
    context.beginPath();
    context.ellipse(centerX, centerY, radiusX, radiusY, 0, 0, Math.PI * 2);
    replacePixelsInClip(context);
    context.imageSmoothingEnabled = false;
    // Canvas self-draw snapshots the source first, so prior annotations
    // stay in the sampled pixels without feedback from this magnification.
    context.drawImage(
      context.canvas,
      centerX - radiusX / factor,
      centerY - radiusY / factor,
      width / factor,
      height / factor,
      x,
      y,
      width,
      height,
    );
  } finally {
    context.restore();
  }
}

function drawBrushArea(
  context: CanvasRenderingContext2D,
  annotation: Annotation,
  original?: CanvasImageSource,
) {
  const { x, y, width, height } = annotationBounds(annotation);
  if (width <= 0 || height <= 0) return;
  const erasing = annotation.tool === "eraser";
  if (erasing && !original) throw new Error("原始截图尚未加载。");
  context.save();
  try {
    context.beginPath();
    if (annotation.maskShape === "ellipse")
      context.ellipse(
        x + width / 2,
        y + height / 2,
        width / 2,
        height / 2,
        0,
        0,
        Math.PI * 2,
      );
    else context.rect(x, y, width, height);
    if (erasing) {
      replacePixelsInClip(context);
      context.drawImage(original!, 0, 0);
    } else {
      context.globalAlpha = HIGHLIGHT_ALPHA;
      context.fillStyle = annotation.color;
      context.fill();
    }
  } finally {
    context.restore();
  }
}

function drawPath(
  context: CanvasRenderingContext2D,
  annotation: Annotation,
  original?: CanvasImageSource,
) {
  const {
    tool,
    color,
    lineStyle,
    lineWidth,
    points = [annotation.start],
  } = annotation;
  if (tool === "eraser" && !original) throw new Error("原始截图尚未加载。");
  const radius = lineWidth / 2;
  context.save();
  context.beginPath();
  if (tool === "eraser") {
    // The clip is the union of circular joints and rectangles between them.
    // A single copy operation restores source alpha inside that clip.
    points.forEach((point, index) => {
      context.moveTo(point.x + radius, point.y);
      context.arc(point.x, point.y, radius, 0, Math.PI * 2);
      const previous = points[index - 1];
      if (!previous) return;
      const dx = point.x - previous.x;
      const dy = point.y - previous.y;
      const distance = Math.hypot(dx, dy);
      if (distance === 0) return;
      const x = (-dy * radius) / distance;
      const y = (dx * radius) / distance;
      context.moveTo(previous.x - x, previous.y - y);
      context.lineTo(point.x - x, point.y - y);
      context.lineTo(point.x + x, point.y + y);
      context.lineTo(previous.x + x, previous.y + y);
      context.closePath();
    });
    replacePixelsInClip(context);
    context.drawImage(original!, 0, 0);
  } else {
    if (tool === "highlighter") context.globalAlpha = HIGHLIGHT_ALPHA;
    const [start, ...rest] = points;
    if (rest.length === 0) {
      context.fillStyle = color;
      context.arc(start.x, start.y, radius, 0, Math.PI * 2);
      context.fill();
    } else {
      context.strokeStyle = color;
      context.lineWidth = lineWidth;
      context.lineCap = "round";
      context.lineJoin = "round";
      setStrokePattern(context, lineStyle, lineWidth);
      context.moveTo(start.x, start.y);
      rest.forEach((point) => context.lineTo(point.x, point.y));
      context.stroke();
    }
  }
  context.restore();
}

function drawArrowHead(
  context: CanvasRenderingContext2D,
  tip: ImagePoint,
  angle: number,
  length: number,
) {
  context.beginPath();
  context.moveTo(tip.x, tip.y);
  context.lineTo(
    tip.x - length * Math.cos(angle - Math.PI / 6),
    tip.y - length * Math.sin(angle - Math.PI / 6),
  );
  context.lineTo(
    tip.x - length * Math.cos(angle + Math.PI / 6),
    tip.y - length * Math.sin(angle + Math.PI / 6),
  );
  context.closePath();
  context.fill();
}

function rotateCanvas(
  context: CanvasRenderingContext2D,
  pivot: ImagePoint,
  rotation: number,
) {
  context.translate(pivot.x, pivot.y);
  context.rotate((rotation * Math.PI) / 180);
  context.translate(-pivot.x, -pivot.y);
}

function applyAnnotationStyle(
  context: CanvasRenderingContext2D,
  annotation: Annotation,
) {
  context.strokeStyle = annotation.color;
  context.fillStyle = annotation.color;
  context.lineWidth = annotation.lineWidth;
  context.lineCap = "round";
  context.lineJoin = "round";
  if (acceptsLineStyle(annotation.tool))
    setStrokePattern(context, annotation.lineStyle, annotation.lineWidth);
}

function drawShape(
  context: CanvasRenderingContext2D,
  annotation: Annotation,
  { x, y, width, height }: ReturnType<typeof unrotatedAnnotationBounds>,
) {
  context.save();
  try {
    if (annotation.rotation)
      rotateCanvas(
        context,
        annotationRotationPivot(annotation),
        annotation.rotation,
      );
    applyAnnotationStyle(context, annotation);
    if (annotation.tool === "rectangle") {
      context.strokeRect(x, y, width, height);
    } else if (annotation.tool === "roundedRectangle") {
      if (width <= 0 || height <= 0) return;
      const right = x + width;
      const bottom = y + height;
      const radius = roundedRectangleRadius(width, height);
      context.beginPath();
      context.moveTo(x + radius, y);
      context.arcTo(right, y, right, bottom, radius);
      context.arcTo(right, bottom, x, bottom, radius);
      context.arcTo(x, bottom, x, y, radius);
      context.arcTo(x, y, right, y, radius);
      context.closePath();
      context.stroke();
    } else {
      context.beginPath();
      context.ellipse(
        x + width / 2,
        y + height / 2,
        width / 2,
        height / 2,
        0,
        0,
        Math.PI * 2,
      );
      context.stroke();
    }
  } finally {
    context.restore();
  }
}

function drawText(context: CanvasRenderingContext2D, annotation: Annotation) {
  const { start, rotation, color, text, fontSize, textAppearance } = annotation;
  const { background, outline } = textAppearance ?? {};
  context.save();
  try {
    if (rotation) rotateCanvas(context, start, rotation);
    context.font = annotationFont(annotation);
    context.textBaseline = "top";
    context.fillStyle = color;
    if (background || outline || rotation) context.textAlign = "left";
    if (background) {
      const { x, y, width, height } = textBounds(annotation, context);
      context.fillStyle = background;
      context.fillRect(x, y, width, height);
      context.fillStyle = color;
    }
    const lines = text.split("\n");
    const y = (index: number) => start.y + index * fontSize * 1.2;
    if (outline) {
      context.lineWidth = outline.width;
      context.lineCap = "round";
      context.lineJoin = "round";
      context.strokeStyle = outline.color;
      lines.forEach((line, index) =>
        context.strokeText(line, start.x, y(index)),
      );
    }
    lines.forEach((line, index) => context.fillText(line, start.x, y(index)));
  } finally {
    context.restore();
  }
}

export function drawAnnotation(
  context: CanvasRenderingContext2D,
  annotation: Annotation,
  original?: CanvasImageSource,
) {
  const { start, end, tool } = annotation;
  if (tool === "text") {
    drawText(context, annotation);
    return;
  }
  if (tool === "magnify") {
    drawMagnification(context, annotation);
    return;
  }
  if (supportsBrushShape(tool) && annotation.maskShape) {
    drawBrushArea(context, annotation, original);
    return;
  }
  if (usesPathPoints(annotation)) {
    drawPath(context, annotation, original);
    return;
  }
  const left = Math.max(0, Math.floor(Math.min(start.x, end.x)));
  const top = Math.max(0, Math.floor(Math.min(start.y, end.y)));
  const width = Math.min(
    context.canvas.width - left,
    Math.ceil(Math.max(start.x, end.x)) - left,
  );
  const height = Math.min(
    context.canvas.height - top,
    Math.ceil(Math.max(start.y, end.y)) - top,
  );
  if (isRotatableShape(tool)) {
    const bounds = annotation.rotation
      ? unrotatedAnnotationBounds(annotation)
      : { x: left, y: top, width, height };
    drawShape(context, annotation, bounds);
    return;
  }
  if (tool === "mosaic" || tool === "blur") {
    if (width <= 0 || height <= 0) return;
    if (tool === "blur" && width * height * 4 > 64 * 1024 * 1024)
      throw new Error("模糊区域过大，请分块处理。");
    const region = context.getImageData(left, top, width, height);
    const original =
      annotation.maskShape === "ellipse"
        ? new Uint8ClampedArray(region.data)
        : null;
    if (tool === "blur")
      blurPixels(region.data, width, height, annotation.blockSize);
    else mosaicPixels(region.data, width, height, annotation.blockSize);
    if (original) {
      const bounds = annotationBounds(annotation);
      const rx = bounds.width / 2,
        ry = bounds.height / 2;
      for (let y = 0; y < height; y++) {
        for (let x = 0; x < width; x++) {
          if (
            ((left + x + 0.5 - bounds.x - rx) / rx) ** 2 +
              ((top + y + 0.5 - bounds.y - ry) / ry) ** 2 >
            1
          ) {
            const offset = (y * width + x) * 4;
            region.data.set(original.subarray(offset, offset + 4), offset);
          }
        }
      }
    }
    context.putImageData(region, left, top);
    return;
  }
  context.save();
  applyAnnotationStyle(context, annotation);
  if (tool === "step") {
    context.font = annotationFont(annotation);
    context.textAlign = "center";
    context.textBaseline = "middle";
    if (annotation.stepStyle === "circled") {
      const bounds = stepNumberBounds(annotation, context);
      const outlineWidth = stepOutlineWidth(annotation.fontSize);
      context.lineWidth = outlineWidth;
      context.beginPath();
      context.ellipse(
        start.x,
        start.y,
        (bounds.width - outlineWidth) / 2,
        (bounds.height - outlineWidth) / 2,
        0,
        0,
        Math.PI * 2,
      );
      context.stroke();
    }
    context.fillText(stepLabel(annotation), start.x, start.y);
    if (annotation.text.trim()) {
      const description = stepDescriptionLayout(annotation, context);
      if (description.width > 0) {
        const { connector } = description;
        context.lineWidth = connector.width;
        context.beginPath();
        context.moveTo(connector.start.x, connector.start.y);
        context.lineTo(connector.end.x, connector.end.y);
        context.stroke();
        context.textAlign = description.align;
        context.fillText(
          description.text,
          description.x,
          description.y,
          description.width,
        );
      }
    }
  } else {
    const angle = Math.atan2(end.y - start.y, end.x - start.x);
    const length = Math.hypot(end.x - start.x, end.y - start.y);
    const head = Math.min(length / 2, Math.max(10, annotation.lineWidth * 4));
    context.beginPath();
    context.moveTo(start.x, start.y);
    context.lineTo(end.x, end.y);
    context.stroke();
    if (tool === "arrow" || tool === "doubleArrow")
      drawArrowHead(context, end, angle, head);
    if (tool === "doubleArrow" || tool === "reverseArrow")
      drawArrowHead(context, start, angle + Math.PI, head);
  }
  context.restore();
}
