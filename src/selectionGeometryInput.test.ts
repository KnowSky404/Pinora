import { expect, it } from "vitest";
import {
  selectionInputToNative,
  type SelectionInputContext,
} from "./selectionGeometryInput";

const desktop = { x: -20, y: -10, width: 40, height: 20 };
const left = { ...desktop, width: 20, scaleFactor: 1.25 };
const right = { ...left, x: 0, scaleFactor: 1.5 };
const origin = { x: -10, y: -5 };
const windows = {
  desktop,
  displays: [left, right],
  physicalPixels: true,
} satisfies SelectionInputContext;
const mac = {
  ...windows,
  physicalPixels: false,
  snapshotScales: [1, 2],
} satisfies SelectionInputContext;

it("allows a Windows DIP candidate touching a different scale but rejects crossing or unknown DPI", () => {
  const input = { x: -20, y: -5, width: 16, height: 4 };
  expect(selectionInputToNative(input, "logical", windows)).toEqual({
    ...input,
    width: 20,
    height: 5,
  });
  expect(
    selectionInputToNative({ ...input, width: 17 }, "logical", windows),
  ).toContain("跨不同缩放");
  expect(
    selectionInputToNative(input, "logical", {
      ...windows,
      displays: [{ ...left, scaleFactor: undefined }, right],
    }),
  ).toContain("无法确定");
});

it("tries the denser monitor when the exact Retina candidate actually crosses the seam", () => {
  expect(
    selectionInputToNative({ ...origin, width: 22, height: 6 }, "px", mac),
  ).toEqual({ ...origin, width: 11, height: 3 });
  expect(
    selectionInputToNative({ ...origin, width: 20, height: 6 }, "px", mac),
  ).toContain("无法精确");
});

it("uses fractional unrounded snapshot density and rejects a rectangle solely in a gap", () => {
  const fractional = { ...mac, snapshotScales: [1.5, 2] };
  const input = { ...origin, width: 5, height: 8 };
  expect(selectionInputToNative(input, "px", fractional)).toEqual({
    ...origin,
    width: 3,
    height: 5,
  });
  expect(
    selectionInputToNative(input, "px", {
      ...fractional,
      displays: [{ ...left, width: 10 }, right],
    }),
  ).toContain("无法精确");
});

it("converts a gap-origin rectangle using the display pixels it actually intersects", () => {
  const fromGap = { x: -5, y: -5, width: 30, height: 10 };
  const gap = [{ ...left, width: 10 }, right];
  expect(
    selectionInputToNative(fromGap, "px", { ...mac, displays: gap }),
  ).toEqual({ ...fromGap, width: 15, height: 5 });
  expect(
    selectionInputToNative({ ...fromGap, width: 10, height: 4 }, "logical", {
      ...windows,
      displays: gap,
    }),
  ).toEqual({ ...fromGap, width: 15, height: 6 });
});

it("clamps the alternate candidate only when it still produces the requested raster size", () => {
  const bounds = { ...origin, width: 2, height: 2 };
  const small = {
    ...mac,
    desktop: bounds,
    displays: [bounds],
    snapshotScales: [0.4],
  };
  expect(
    selectionInputToNative({ ...bounds, width: 1, height: 1 }, "px", small),
  ).toEqual(bounds);
  expect(
    selectionInputToNative({ ...bounds, width: 2, height: 2 }, "px", small),
  ).toContain("无法精确");
});
