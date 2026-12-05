import { useLayoutEffect, useRef, type CSSProperties } from "react";
import type { DesktopRect, Point } from "./SelectionOverlay";

export const magnifierGridSizes = [5, 9, 15] as const;
export const defaultMagnifierGridSize = 9;
export type MagnifierGridSize = (typeof magnifierGridSizes)[number];

export type PixelColor = [number, number, number];
export type ColorFormat = "hex" | "rgb";
export type FrozenImage = { bounds: DesktopRect; image: HTMLImageElement };

function sourcePixel({ bounds, image }: FrozenImage, point: Point) {
  return {
    x: Math.floor(((point.x - bounds.x) / bounds.width) * image.naturalWidth),
    y: Math.floor(((point.y - bounds.y) / bounds.height) * image.naturalHeight),
  };
}

export function moveFrozenProbe(
  frozen: FrozenImage,
  point: Point,
  delta: Point,
): Point {
  const { bounds, image } = frozen;
  const { x, y } = sourcePixel(frozen, point);
  const nextX = Math.min(image.naturalWidth - 1, Math.max(0, x + delta.x));
  const nextY = Math.min(image.naturalHeight - 1, Math.max(0, y + delta.y));
  return {
    x: bounds.x + ((nextX + 0.5) / image.naturalWidth) * bounds.width,
    y: bounds.y + ((nextY + 0.5) / image.naturalHeight) * bounds.height,
  };
}

export function formatColor(
  [red, green, blue]: PixelColor,
  format: ColorFormat,
) {
  return format === "hex"
    ? `#${[red, green, blue]
        .map((value) => value.toString(16).padStart(2, "0"))
        .join("")
        .toUpperCase()}`
    : `rgb(${red}, ${green}, ${blue})`;
}

export function readFrozenPixel(
  canvas: HTMLCanvasElement,
  frozen: FrozenImage,
  point: Point,
): PixelColor | undefined {
  const { image } = frozen;
  if (!image.naturalWidth || !image.naturalHeight) return;
  const context = canvas.getContext("2d", { willReadFrequently: true });
  if (!context) return;

  const { x, y } = sourcePixel(frozen, point);
  if (x < 0 || x >= image.naturalWidth || y < 0 || y >= image.naturalHeight)
    return;
  const tileSize = canvas.width;
  const center = (tileSize - 1) / 2;
  const left = Math.max(0, x - center);
  const top = Math.max(0, y - center);
  const width = Math.min(image.naturalWidth, x + center + 1) - left;
  const height = Math.min(image.naturalHeight, y + center + 1) - top;
  context.clearRect(0, 0, tileSize, tileSize);
  context.drawImage(
    image,
    left,
    top,
    width,
    height,
    left - x + center,
    top - y + center,
    width,
    height,
  );
  const [red, green, blue, alpha] = context.getImageData(
    center,
    center,
    1,
    1,
  ).data;
  return alpha ? [red, green, blue] : undefined;
}

export function SelectionMagnifier({
  image,
  desktop,
  point,
  format,
  gridSize,
  copyFeedback,
}: {
  image: FrozenImage;
  desktop: DesktopRect;
  point: Point;
  format: ColorFormat;
  gridSize: MagnifierGridSize;
  copyFeedback: string;
}) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const description = useRef<HTMLSpanElement>(null);
  const swatch = useRef<HTMLSpanElement>(null);
  const { bounds } = image;
  const x = ((point.x - bounds.x) / bounds.width) * 100;
  const y = ((point.y - bounds.y) / bounds.height) * 100;

  useLayoutEffect(() => {
    const color =
      canvas.current && readFrozenPixel(canvas.current, image, point);
    if (!description.current || !swatch.current) return;
    description.current.textContent = color
      ? formatColor(color, format)
      : "无像素";
    swatch.current.style.backgroundColor = color
      ? formatColor(color, "rgb")
      : "transparent";
  }, [image, point, format, gridSize]);

  return (
    <div
      className="selection-magnifier-display"
      style={{
        left: `${((bounds.x - desktop.x) / desktop.width) * 100}%`,
        top: `${((bounds.y - desktop.y) / desktop.height) * 100}%`,
        width: `${(bounds.width / desktop.width) * 100}%`,
        height: `${(bounds.height / desktop.height) * 100}%`,
      }}
    >
      <div
        className="selection-magnifier"
        aria-label="像素放大镜"
        role="group"
        style={{
          left:
            x <= 50
              ? `clamp(0px, calc(${x}% + 16px), 100% - var(--magnifier-width))`
              : `max(0px, calc(${x}% - var(--magnifier-width) - 16px))`,
          top:
            y <= 50
              ? `clamp(0px, calc(${y}% + 16px), 100% - var(--magnifier-height))`
              : `max(0px, calc(${y}% - var(--magnifier-height) - 16px))`,
        }}
      >
        <div
          className="selection-magnifier-tile"
          style={{ "--magnifier-grid-size": gridSize } as CSSProperties}
          aria-hidden="true"
        >
          <canvas ref={canvas} width={gridSize} height={gridSize} />
        </div>
        <div className="selection-magnifier-color">
          <span ref={swatch} className="selection-magnifier-swatch" />
          <span ref={description} />
        </div>
        <div className="selection-magnifier-feedback" aria-live="polite">
          {copyFeedback || (
            <>
              <div>Alt+方向键逐像素</div>
              <div>H 切换格式 · C 复制</div>
            </>
          )}
        </div>
      </div>
    </div>
  );
}
