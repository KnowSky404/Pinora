import { useLayoutEffect, useRef, type CSSProperties } from "react";
import {
  formatSampledColor as formatColor,
  type ColorCardRgb,
  type ColorFormat,
  type ColorTextFormat,
} from "./colorCard";
import type { DesktopRect, Point } from "./SelectionOverlay";

export { formatColor };
export type { ColorFormat, ColorTextFormat };

export const magnifierGridSizes = [5, 9, 15] as const;
export const defaultMagnifierGridSize = 9;
export type MagnifierGridSize = (typeof magnifierGridSizes)[number];

const panelTextSpace = 63;
const panelHorizontalInset = 14;
const constrainedTextSpace = 50;
export const magnifierDisplaySizes = [
  { value: "compact", label: "紧凑", width: 132, tile: 57 },
  { value: "standard", label: "标准", width: 146, tile: 81 },
  { value: "large", label: "大", width: 172, tile: 117 },
] as const;
export type MagnifierDisplaySize = (typeof magnifierDisplaySizes)[number];
export type MagnifierSize =
  MagnifierDisplaySize | { value: "custom"; pixelScale: number };
export const magnifierPixelScales = Array.from(
  { length: 15 },
  (_, index) => index + 4,
);

export const magnifierMarkers = [
  ["outline", "方框"],
  ["crosshair", "十字"],
  ["hidden", "隐藏"],
] as const;
export type MagnifierMarker = (typeof magnifierMarkers)[number][0];

export type PixelColor = ColorCardRgb;
export type FrozenImage = { bounds: DesktopRect; image: HTMLImageElement };

function isHueFormat(format: ColorTextFormat | undefined) {
  return format === "hsv" || format === "hsl" || format === "hsi";
}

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
  displaySize,
  marker,
  gridLines,
  showCoordinates = false,
  usageTips,
  temporary = false,
  physicalPixels = false,
  displayScale,
  copyFeedback,
  copyFeedbackFormat,
}: {
  image: FrozenImage;
  desktop: DesktopRect;
  point: Point;
  format: ColorTextFormat;
  gridSize: MagnifierGridSize;
  displaySize: MagnifierSize;
  marker: MagnifierMarker;
  gridLines: boolean;
  showCoordinates?: boolean;
  usageTips?: boolean;
  temporary?: boolean;
  physicalPixels?: boolean;
  displayScale: number;
  copyFeedback: string;
  copyFeedbackFormat?: ColorTextFormat;
}) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const description = useRef<HTMLSpanElement>(null);
  const swatch = useRef<HTMLSpanElement>(null);
  const { bounds, image: snapshot } = image;
  const x = ((point.x - bounds.x) / bounds.width) * 100;
  const y = ((point.y - bounds.y) / bounds.height) * 100;
  const displayWidth = bounds.width / displayScale;
  const displayHeight = bounds.height / displayScale;
  const constrained = displayWidth < 140 || displayHeight < 120;
  const custom = displaySize.value === "custom";
  const preferredTile = custom
    ? gridSize * displaySize.pixelScale
    : displaySize.tile;
  const panelWidth = Math.min(custom ? 164 : displaySize.width, displayWidth);
  const showTips =
    !constrained && (usageTips ?? displaySize.value !== "compact");
  const sample =
    showCoordinates && snapshot.naturalWidth && snapshot.naturalHeight
      ? sourcePixel(image, point)
      : undefined;
  const coordinateUnit = physicalPixels ? "px" : "pt";
  const coordinates =
    sample &&
    [
      bounds.x + sample.x * (bounds.width / snapshot.naturalWidth),
      bounds.y + sample.y * (bounds.height / snapshot.naturalHeight),
    ].map((value) =>
      physicalPixels ? Math.floor(value) : Number(value.toFixed(2)),
    );
  const colorTextSpace = isHueFormat(format)
    ? panelWidth < 90
      ? 42
      : panelWidth < 123
        ? 28
        : 14
    : format === "rgb" && panelWidth < 164
      ? panelWidth < 90
        ? 30
        : 15
      : 0;
  const feedbackTextSpace = isHueFormat(copyFeedbackFormat)
    ? panelWidth < 90
      ? 42
      : panelWidth < 140
        ? 28
        : constrained
          ? 14
          : 0
    : copyFeedback && panelWidth < 140
      ? 14
      : 0;
  const textSpace =
    (constrained ? constrainedTextSpace : panelTextSpace) +
    colorTextSpace +
    (showTips && panelWidth < 140 ? 14 : 0) +
    feedbackTextSpace +
    (coordinates ? (panelWidth < 92 ? 45 : 31) : 0);
  const availableTile = Math.max(
    0,
    Math.min(
      preferredTile,
      displayWidth - panelHorizontalInset,
      displayHeight - textSpace,
    ),
  );
  const tileSize =
    custom && availableTile >= gridSize
      ? Math.floor(availableTile / gridSize) * gridSize
      : availableTile;
  const preferredWidth = custom
    ? Math.max(164, tileSize + panelHorizontalInset)
    : displaySize.width;
  const preferredHeight = (custom ? tileSize : preferredTile) + textSpace;

  useLayoutEffect(() => {
    const color =
      canvas.current &&
      readFrozenPixel(canvas.current, { bounds, image: snapshot }, point);
    if (!description.current || !swatch.current) return;
    description.current.textContent = color
      ? formatColor(color, format)
      : "无像素";
    swatch.current.style.backgroundColor = color
      ? formatColor(color, "rgb")
      : "transparent";
  }, [bounds, snapshot, point, format, gridSize]);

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
        data-constrained={constrained}
        aria-label="像素放大镜"
        role="group"
        style={
          {
            "--magnifier-preferred-width": `${preferredWidth}px`,
            "--magnifier-preferred-height": `${preferredHeight}px`,
            "--magnifier-tile-size": `${tileSize}px`,
            left:
              x <= 50
                ? `clamp(0px, calc(${x}% + 16px), 100% - var(--magnifier-width))`
                : `max(0px, calc(${x}% - var(--magnifier-width) - 16px))`,
            top:
              y <= 50
                ? `clamp(0px, calc(${y}% + 16px), 100% - var(--magnifier-height))`
                : `max(0px, calc(${y}% - var(--magnifier-height) - 16px))`,
          } as CSSProperties
        }
      >
        <div
          className="selection-magnifier-tile"
          data-marker={marker}
          style={{ "--magnifier-grid-size": gridSize } as CSSProperties}
          aria-hidden="true"
        >
          <canvas ref={canvas} width={gridSize} height={gridSize} />
          {gridLines && <span className="selection-magnifier-grid-lines" />}
        </div>
        <div className="selection-magnifier-color">
          <span ref={swatch} className="selection-magnifier-swatch" />
          <span ref={description} />
        </div>
        {coordinates && (
          <div className="selection-magnifier-coordinates">
            <span>
              X {coordinates[0]} {coordinateUnit}
            </span>
            <span>
              Y {coordinates[1]} {coordinateUnit}
            </span>
          </div>
        )}
        <div className="selection-magnifier-feedback" aria-live="polite">
          {copyFeedback ||
            (showTips && (
              <>
                <div>Alt+方向键逐像素</div>
                <div>{temporary ? "Alt+C 复制" : "H HEX/RGB · C 复制"}</div>
              </>
            ))}
        </div>
      </div>
    </div>
  );
}
