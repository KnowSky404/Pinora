import { expect, it } from "vitest";
import {
  geometryPresetLayout,
  geometryPresetLimit,
  upsertGeometryPreset,
} from "./selectionGeometryPresets";

const desktop = { x: -800, y: -250, width: 1600, height: 900 };
const display = { ...desktop, scaleFactor: 1.25, pngBase64: "privatePixels" };

it("uses native coordinates and density to match layouts without including frozen pixels", () => {
  const native = geometryPresetLayout(desktop, [display], true, [1])!;
  expect(native).not.toContain("privatePixels");
  expect(
    geometryPresetLayout(
      desktop,
      [{ ...display, scaleFactor: 1.5 }],
      true,
      [1],
    ),
  ).not.toBe(native);
  expect(
    geometryPresetLayout(
      { ...desktop, x: -801 },
      [{ ...display, x: -801 }],
      true,
      [1],
    ),
  ).not.toBe(native);
  expect(geometryPresetLayout(desktop, [display], false, [2])).not.toBe(
    geometryPresetLayout(desktop, [display], false, [1]),
  );
  expect(geometryPresetLayout(desktop, [display], false, [])).toBeUndefined();
});

it("keeps the named list bounded without evicting existing names and supports explicit replacement", () => {
  const presets = Array.from({ length: geometryPresetLimit }, (_, index) => ({
    layout: "current",
    area: desktop,
    name: `Preset ${index}`,
  }));
  const target = { ...desktop, width: 240, height: 180 };
  expect(
    upsertGeometryPreset(presets, {
      layout: "other",
      area: target,
      name: "New",
    }),
  ).toBe(presets);
  const updated = upsertGeometryPreset(presets, {
    layout: "other",
    area: target,
    name: presets[2].name,
  });
  expect(updated).toHaveLength(geometryPresetLimit);
  expect(updated[2]).toEqual({ ...presets[2], layout: "other", area: target });
  expect(presets[2].area).toBe(desktop);
});
