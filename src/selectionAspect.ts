import type { DesktopRect, Point } from "./SelectionOverlay";

export const selectionAspectPresets = [
  [1, 1],
  [4, 3],
  [3, 2],
  [16, 9],
  [9, 16],
] as const;

type AspectRatio = readonly [number, number];

export function reducedAspect(width: number, height: number) {
  let first = width;
  let second = height;
  while (second) [first, second] = [second, first % second];
  return `${width / first}:${height / first}`;
}

export function validAspect(
  value: string,
  desktop: DesktopRect,
): AspectRatio | undefined {
  const [width, height, ...extra] = value.split(":").map(Number);
  if (
    !extra.length &&
    Number.isSafeInteger(width) &&
    Number.isSafeInteger(height) &&
    width >= 1 &&
    width <= desktop.width &&
    height >= 1 &&
    height <= desktop.height
  )
    return [width, height];
}

function projectedSize(
  width: number,
  height: number,
  [ratioWidth, ratioHeight]: AspectRatio,
  horizontal: boolean,
) {
  return (
    ((width * ratioWidth + height * ratioHeight) /
      (ratioWidth ** 2 + ratioHeight ** 2)) *
    (horizontal ? ratioWidth : ratioHeight)
  );
}

function roundedSize(
  requested: number,
  available: readonly [number, number],
  ratio: AspectRatio,
  horizontal: boolean,
  keyboardStep = 0,
) {
  const driving = horizontal ? 0 : 1;
  const perpendicular = 1 - driving;
  const scale = ratio[perpendicular] / ratio[driving];
  const crossSize = (pixels: number) => Math.max(1, Math.round(pixels * scale));
  if (available[perpendicular] < 1) return;
  // Use the largest integer whose perpendicular size still rounds inside the desktop.
  let limit = Math.min(
    available[driving],
    Math.ceil((available[perpendicular] + 0.5) / scale) - 1,
  );
  if (crossSize(limit) > available[perpendicular]) limit--;
  if (
    limit < available[driving] &&
    crossSize(limit + 1) <= available[perpendicular]
  )
    limit++;
  if (limit < 1) return;

  const wanted = Math.round(requested) + keyboardStep;
  const pixels = keyboardStep ? wanted : Math.min(limit, Math.max(1, wanted));
  if (pixels < 1 || pixels > limit) return;
  return horizontal
    ? { width: pixels, height: crossSize(pixels) }
    : { width: crossSize(pixels), height: pixels };
}

export function aspectSelectionEnd(
  start: Point,
  pointer: Point,
  desktop: DesktopRect,
  ratio: AspectRatio,
): Point {
  if (start.x === pointer.x && start.y === pointer.y) return start;
  const [width, height] = ratio;
  const right = desktop.x + desktop.width;
  const bottom = desktop.y + desktop.height;
  const leftward =
    pointer.x === start.x ? start.x === right : pointer.x < start.x;
  const upward =
    pointer.y === start.y ? start.y === bottom : pointer.y < start.y;
  const availableWidth = leftward ? start.x - desktop.x : right - start.x;
  const availableHeight = upward ? start.y - desktop.y : bottom - start.y;
  const horizontal = width >= height;
  const size = roundedSize(
    projectedSize(
      Math.abs(pointer.x - start.x),
      Math.abs(pointer.y - start.y),
      ratio,
      horizontal,
    ),
    [availableWidth, availableHeight],
    ratio,
    horizontal,
  );
  if (!size) return start;
  return {
    x: start.x + size.width * (leftward ? -1 : 1),
    y: start.y + size.height * (upward ? -1 : 1),
  };
}

export function resizeAspectSelection(
  area: DesktopRect,
  requested: DesktopRect,
  desktop: DesktopRect,
  edge: string,
  ratio: AspectRatio,
  keyboardStep = 0,
): DesktopRect | undefined {
  const [width, height] = ratio;
  // Keep the opposite edge fixed. When dragging one edge, grow on both perpendicular sides.
  function axisLayout(
    start: number,
    size: number,
    desktopStart: number,
    desktopSize: number,
    near: boolean,
    far: boolean,
  ) {
    const end = start + size;
    const desktopEnd = desktopStart + desktopSize;
    if (near)
      return {
        available: end - desktopStart,
        origin: (size: number) => end - size,
      };
    if (far) return { available: desktopEnd - start, origin: () => start };
    // Use a stable pixel at the center so changing size parity does not drift.
    const center = start + Math.floor(size / 2);
    return {
      available: Math.min(
        2 * (center - desktopStart) + 1,
        2 * (desktopEnd - center),
      ),
      origin: (size: number) => center - Math.floor(size / 2),
    };
  }
  const x = axisLayout(
    area.x,
    area.width,
    desktop.x,
    desktop.width,
    edge.includes("w"),
    edge.includes("e"),
  );
  const y = axisLayout(
    area.y,
    area.height,
    desktop.y,
    desktop.height,
    edge.includes("n"),
    edge.includes("s"),
  );
  const horizontalEdge = edge.includes("w") || edge.includes("e");
  const verticalEdge = edge.includes("n") || edge.includes("s");
  const corner = horizontalEdge && verticalEdge;
  const horizontal = corner ? width >= height : horizontalEdge;
  const size = roundedSize(
    corner
      ? projectedSize(requested.width, requested.height, ratio, horizontal)
      : horizontal
        ? requested.width
        : requested.height,
    [x.available, y.available],
    ratio,
    horizontal,
    keyboardStep,
  );
  if (!size) return;
  return {
    x: x.origin(size.width),
    y: y.origin(size.height),
    ...size,
  };
}
