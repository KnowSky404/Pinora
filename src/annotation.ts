export type AnnotationTool =
  "move" | "text" | "arrow" | "rectangle" | "ellipse" | "mosaic";
export type ImagePoint = { x: number; y: number };
export type Annotation = {
  tool: Exclude<AnnotationTool, "move">;
  start: ImagePoint;
  end: ImagePoint;
  color: string;
  lineWidth: number;
  fontFamily: string;
  fontSize: number;
  text: string;
  blockSize: number;
};
export type AnnotationHistory = { operations: Annotation[]; position: number };
export const EMPTY_HISTORY: AnnotationHistory = { operations: [], position: 0 };
export const MAX_ANNOTATIONS = 100;

export function addAnnotation(
  history: AnnotationHistory,
  annotation: Annotation,
): AnnotationHistory {
  if (history.position >= MAX_ANNOTATIONS)
    throw new Error("最多添加 100 项标注，请先撤销部分操作。");
  const operations = [
    ...history.operations.slice(0, history.position),
    annotation,
  ];
  return { operations, position: operations.length };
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

export function drawAnnotation(
  context: CanvasRenderingContext2D,
  annotation: Annotation,
) {
  const { start, end, tool } = annotation;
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
  if (tool === "mosaic") {
    if (width <= 0 || height <= 0) return;
    const region = context.getImageData(left, top, width, height);
    mosaicPixels(region.data, width, height, annotation.blockSize);
    context.putImageData(region, left, top);
    return;
  }
  context.save();
  context.strokeStyle = annotation.color;
  context.fillStyle = annotation.color;
  context.lineWidth = annotation.lineWidth;
  context.lineCap = "round";
  context.lineJoin = "round";
  if (tool === "text") {
    const family = annotation.fontFamily.trim() || "sans-serif";
    const cssFamily = ["sans-serif", "serif", "monospace"].includes(family)
      ? family
      : JSON.stringify(family);
    context.font = `${annotation.fontSize}px ${cssFamily}`;
    context.textBaseline = "top";
    annotation.text.split("\n").forEach((line, index) => {
      context.fillText(
        line,
        start.x,
        start.y + index * annotation.fontSize * 1.2,
      );
    });
  } else if (tool === "rectangle") {
    context.strokeRect(left, top, width, height);
  } else if (tool === "ellipse") {
    context.beginPath();
    context.ellipse(
      left + width / 2,
      top + height / 2,
      width / 2,
      height / 2,
      0,
      0,
      Math.PI * 2,
    );
    context.stroke();
  } else {
    const angle = Math.atan2(end.y - start.y, end.x - start.x);
    const length = Math.hypot(end.x - start.x, end.y - start.y);
    const head = Math.min(length / 2, Math.max(10, annotation.lineWidth * 4));
    context.beginPath();
    context.moveTo(start.x, start.y);
    context.lineTo(end.x, end.y);
    context.stroke();
    context.beginPath();
    context.moveTo(end.x, end.y);
    context.lineTo(
      end.x - head * Math.cos(angle - Math.PI / 6),
      end.y - head * Math.sin(angle - Math.PI / 6),
    );
    context.lineTo(
      end.x - head * Math.cos(angle + Math.PI / 6),
      end.y - head * Math.sin(angle + Math.PI / 6),
    );
    context.closePath();
    context.fill();
  }
  context.restore();
}
