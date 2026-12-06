import { useLayoutEffect, useRef } from "react";
import type { ImagePoint } from "./annotation";

const tileSize = 9;
const radius = (tileSize - 1) / 2;
const preferredDisplaySize = tileSize * 8;
const cursorGap = 12;
const quarterTurnBasis = [
  [1, 0],
  [0, 1],
  [-1, 0],
  [0, -1],
] as const;

type Orientation = { quarterTurns: 0 | 1 | 2 | 3; mirrored: boolean };
type Size = { width: number; height: number };

function sourcePixel(
  x: number,
  y: number,
  width: number,
  height: number,
  quarterTurns: Orientation["quarterTurns"],
  mirrored: boolean,
): ImagePoint {
  const [sourceX, sourceY] = [
    [x, y],
    [y, height - 1 - x],
    [width - 1 - x, height - 1 - y],
    [width - 1 - y, x],
  ][quarterTurns];
  return { x: mirrored ? width - 1 - sourceX : sourceX, y: sourceY };
}

function lensPosition(cursor: number, extent: number, size: number) {
  const beside =
    cursor <= extent / 2 ? cursor + cursorGap : cursor - size - cursorGap;
  return Math.min(extent - size, Math.max(0, beside));
}

export function PinColorMagnifier({
  source,
  width,
  height,
  orientation,
  point,
  cursor,
  viewport,
  filter,
}: {
  source: HTMLImageElement | HTMLCanvasElement;
  width: number;
  height: number;
  orientation: Orientation;
  point: ImagePoint;
  cursor: ImagePoint;
  viewport: Size;
  filter?: string;
}) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const { quarterTurns, mirrored } = orientation;
  const { x, y } = point;
  const shortSide = Math.min(viewport.width, viewport.height);
  const size = Math.min(
    preferredDisplaySize,
    shortSide,
    Math.max(tileSize, Math.floor((shortSide * 0.65) / tileSize) * tileSize),
  );
  const fits = size > 0;

  useLayoutEffect(() => {
    if (!fits) return;
    const context = canvas.current?.getContext("2d");
    if (!context) return;
    context.setTransform(1, 0, 0, 1, 0, 0);
    context.clearRect(0, 0, tileSize, tileSize);
    if (
      source instanceof HTMLImageElement
        ? !source.complete ||
          source.naturalWidth !== width ||
          source.naturalHeight !== height
        : source.width !== width || source.height !== height
    )
      return;

    const turned = quarterTurns % 2 === 1;
    const maxX = (turned ? height : width) - 1;
    const maxY = (turned ? width : height) - 1;
    if (x < 0 || x > maxX || y < 0 || y > maxY) return;

    // Inverse map the clipped output tile; opposite corners still bound a rectangle.
    const toSource = (column: number, row: number) =>
      sourcePixel(column, row, width, height, quarterTurns, mirrored);
    const first = toSource(Math.max(0, x - radius), Math.max(0, y - radius));
    const last = toSource(
      Math.min(maxX, x + radius),
      Math.min(maxY, y + radius),
    );
    const center = toSource(x, y);
    const left = Math.min(first.x, last.x);
    const top = Math.min(first.y, last.y);
    const tileWidth = Math.abs(last.x - first.x) + 1;
    const tileHeight = Math.abs(last.y - first.y) + 1;

    // Mirror in source axes, then rotate into the tile, anchored at the pixel center.
    const [cosine, sine] = quarterTurnBasis[quarterTurns];
    const flip = mirrored ? -1 : 1;
    context.imageSmoothingEnabled = false;
    context.setTransform(
      cosine * flip,
      sine * flip,
      -sine,
      cosine,
      radius + 0.5,
      radius + 0.5,
    );
    context.drawImage(
      source,
      left,
      top,
      tileWidth,
      tileHeight,
      left - center.x - 0.5,
      top - center.y - 0.5,
      tileWidth,
      tileHeight,
    );
  }, [fits, source, width, height, quarterTurns, mirrored, x, y]);

  if (!fits) return null;
  return (
    <div
      className="pin-color-magnifier"
      aria-hidden="true"
      style={{
        width: size,
        height: size,
        left: lensPosition(cursor.x, viewport.width, size),
        top: lensPosition(cursor.y, viewport.height, size),
      }}
    >
      <canvas
        ref={canvas}
        width={tileSize}
        height={tileSize}
        style={{ filter }}
      />
    </div>
  );
}
