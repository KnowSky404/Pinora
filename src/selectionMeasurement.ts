import type { DesktopRect } from "./SelectionOverlay";

export type SelectionDisplay = DesktopRect & { scaleFactor?: number };
export type SelectionMeasurementUnit = "px" | "logical";

type Size = Pick<DesktopRect, "width" | "height">;

export function selectionOverlaps(area: DesktopRect, display: DesktopRect) {
  return (
    Math.max(area.x, display.x) <
      Math.min(area.x + area.width, display.x + display.width) &&
    Math.max(area.y, display.y) <
      Math.min(area.y + area.height, display.y + display.height)
  );
}

export function commonSelectionScale(
  area: DesktopRect,
  displays: SelectionDisplay[],
): number | "mixed" | undefined {
  let scale: number | undefined;
  for (const display of displays) {
    if (!selectionOverlaps(area, display)) continue;
    const factor = display.scaleFactor;
    if (factor === undefined || !Number.isFinite(factor) || factor <= 0) return;
    if (scale !== undefined && scale !== factor) return "mixed";
    scale = factor;
  }
  return scale;
}

export function selectionRasterScale(
  area: DesktopRect,
  displays: SelectionDisplay[],
  snapshotScales: (number | undefined)[],
) {
  let scale = 0;
  for (const [index, display] of displays.entries()) {
    if (!selectionOverlaps(area, display)) continue;
    const density = snapshotScales[index];
    if (density === undefined || !Number.isFinite(density) || density <= 0)
      return;
    scale = Math.max(scale, density);
  }
  return scale || undefined;
}

export function selectionRasterSize(area: Size, scale: number): Size {
  return {
    width: Math.round(area.width * scale),
    height: Math.round(area.height * scale),
  };
}

export function selectionMeasurement(
  area: DesktopRect,
  {
    physicalPixels,
    unit,
    displays,
    outputSize,
  }: {
    physicalPixels: boolean;
    unit: SelectionMeasurementUnit;
    displays: SelectionDisplay[];
    outputSize?: Size;
  },
) {
  const position = `选区 ${area.x}, ${area.y}`;
  const dimensions = `${area.width} × ${area.height}`;
  if (physicalPixels) {
    if (unit === "px") return `${position}；${dimensions} px`;
    const scale = commonSelectionScale(area, displays);
    if (scale === "mixed")
      return `${position}；${dimensions} px（跨不同缩放屏幕，DIP 不可用）`;
    if (scale === undefined)
      return `${position}；${dimensions} px（屏幕缩放未知，DIP 不可用）`;
    const width = Number((area.width / scale).toFixed(2));
    const height = Number((area.height / scale).toFixed(2));
    return `${position} px；${width} × ${height} DIP`;
  }
  const output = outputSize
    ? `输出 ${outputSize.width} × ${outputSize.height} px`
    : undefined;
  if (unit === "px") {
    return output
      ? `${position} pt；${output}`
      : `${position}；${dimensions} pt（输出像素不可用）`;
  }
  return `${position}；${dimensions} pt${output ? `；${output}` : ""}`;
}
