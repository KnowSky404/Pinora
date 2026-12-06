import type { DesktopRect } from "./SelectionOverlay";
import {
  commonSelectionScale,
  selectionOverlaps,
  selectionRasterScale,
  selectionRasterSize,
  type SelectionDisplay,
  type SelectionMeasurementUnit,
} from "./selectionMeasurement";

export interface SelectionInputContext {
  desktop: DesktopRect;
  displays: SelectionDisplay[];
  physicalPixels: boolean;
  snapshotScales?: (number | undefined)[];
}

function inside(area: DesktopRect, desktop: DesktopRect) {
  return (
    area.x >= desktop.x &&
    area.y >= desktop.y &&
    area.x + area.width <= desktop.x + desktop.width &&
    area.y + area.height <= desktop.y + desktop.height
  );
}

function isNative(unit: SelectionMeasurementUnit, physicalPixels: boolean) {
  return unit === (physicalPixels ? "px" : "logical");
}

const boundaryError = "选区必须完全位于桌面边界内。";
const mixedDpiError = "选区跨不同缩放的屏幕，无法用 DIP 指定宽高。";
const unknownDpiError = "无法确定选区的屏幕缩放。";
const rasterSizeError = "在当前坐标和屏幕布局下无法精确得到指定的像素宽高。";

function windowsDipToNative(
  input: DesktopRect,
  scale: number,
  desktop: DesktopRect,
  displays: SelectionDisplay[],
): DesktopRect | string {
  const area = { ...input, ...selectionRasterSize(input, scale) };
  if (area.width <= 0 || area.height <= 0)
    return "DIP 宽高换算后至少需要一个像素。";
  if (!inside(area, desktop)) return boundaryError;
  const resultingScale = commonSelectionScale(area, displays);
  if (resultingScale === "mixed") return mixedDpiError;
  return resultingScale === scale ? area : unknownDpiError;
}

export function selectionInputToNative(
  input: DesktopRect,
  unit: SelectionMeasurementUnit,
  {
    desktop,
    displays,
    physicalPixels,
    snapshotScales = [],
  }: SelectionInputContext,
): DesktopRect | string {
  const { x, y, width, height } = input;
  const native = isNative(unit, physicalPixels);
  const validPosition = Number.isSafeInteger(x) && Number.isSafeInteger(y);
  const validSize =
    width > 0 &&
    height > 0 &&
    (physicalPixels && !native
      ? Number.isFinite(width) && Number.isFinite(height)
      : Number.isSafeInteger(width) && Number.isSafeInteger(height));
  if (!validPosition || !validSize) {
    return physicalPixels && !native
      ? "请输入整数坐标和大于零的 DIP 宽高。"
      : "请输入整数坐标和大于零的整数宽高。";
  }
  if (native) return inside(input, desktop) ? input : boundaryError;

  const origin = { x, y, width: 1, height: 1 };
  if (!inside(origin, desktop)) return boundaryError;
  if (physicalPixels) {
    const scale = commonSelectionScale(origin, displays);
    if (scale === "mixed") return mixedDpiError;
    if (scale !== undefined)
      return windowsDipToNative(input, scale, desktop, displays);
    if (displays.some((display) => selectionOverlaps(origin, display)))
      return unknownDpiError;
    for (const candidate of new Set(
      displays.map((display) => display.scaleFactor),
    )) {
      if (
        candidate === undefined ||
        !Number.isFinite(candidate) ||
        candidate <= 0
      )
        continue;
      const area = windowsDipToNative(input, candidate, desktop, displays);
      if (typeof area !== "string") return area;
    }
    return "给定坐标和显示器缩放无法换算所选的 DIP 宽高。";
  }

  const originScale = selectionRasterScale(origin, displays, snapshotScales);
  const availableWidth = desktop.x + desktop.width - x;
  const availableHeight = desktop.y + desktop.height - y;
  for (const scale of new Set([originScale, ...snapshotScales])) {
    if (scale === undefined || !Number.isFinite(scale) || scale <= 0) continue;
    const nativeSize = selectionRasterSize(input, 1 / scale);
    const area = {
      x,
      y,
      width: Math.min(nativeSize.width, availableWidth),
      height: Math.min(nativeSize.height, availableHeight),
    };
    if (area.width <= 0 || area.height <= 0) continue;
    const resultingScale = selectionRasterScale(area, displays, snapshotScales);
    if (!resultingScale) continue;
    const output = selectionRasterSize(area, resultingScale);
    if (output.width === width && output.height === height) return area;
  }
  return rasterSizeError;
}

export function selectionInputFromNative(
  area: DesktopRect,
  unit: SelectionMeasurementUnit,
  { displays, physicalPixels, snapshotScales = [] }: SelectionInputContext,
): Pick<DesktopRect, "width" | "height"> | string {
  if (isNative(unit, physicalPixels)) return area;
  if (physicalPixels) {
    const scale = commonSelectionScale(area, displays);
    if (scale === "mixed") return mixedDpiError;
    if (scale === undefined) return unknownDpiError;
    return {
      width: Number((area.width / scale).toFixed(2)),
      height: Number((area.height / scale).toFixed(2)),
    };
  }
  const scale = selectionRasterScale(area, displays, snapshotScales);
  if (!scale) return rasterSizeError;
  const size = selectionRasterSize(area, scale);
  return size.width && size.height ? size : rasterSizeError;
}
