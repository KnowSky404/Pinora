import type { DesktopRect } from "./SelectionOverlay";
import type { SelectionDisplay } from "./selectionMeasurement";

export const geometryPresetLimit = 8;
export const geometryPresetNameLimit = 40;

export interface GeometryPreset {
  name: string;
  area: DesktopRect;
  layout: string;
}

export interface GeometryPresetControls {
  entries: GeometryPreset[];
  layout: string;
  onSave: (name: string, area: DesktopRect) => void;
  onRemove: (name: string) => void;
}

export function geometryPresetLayout(
  desktop: DesktopRect,
  displays: SelectionDisplay[],
  physicalPixels: boolean,
  snapshotScales: (number | undefined)[],
) {
  const rect = ({ x, y, width, height }: DesktopRect) => [x, y, width, height];
  const screens = [];
  for (const [index, display] of displays.entries()) {
    const scale = physicalPixels ? display.scaleFactor : snapshotScales[index];
    if (scale === undefined || !Number.isFinite(scale) || scale <= 0) return;
    screens.push([...rect(display), scale]);
  }
  if (screens.length)
    return JSON.stringify([physicalPixels, rect(desktop), screens]);
}

export function upsertGeometryPreset(
  entries: GeometryPreset[],
  preset: GeometryPreset,
): GeometryPreset[] {
  const existing = entries.findIndex(({ name }) => name === preset.name);
  if (existing !== -1)
    return entries.map((entry, index) => (index === existing ? preset : entry));
  return entries.length < geometryPresetLimit ? [...entries, preset] : entries;
}
