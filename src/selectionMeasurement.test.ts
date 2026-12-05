import { expect, it } from "vitest";
import { selectionMeasurement } from "./selectionMeasurement";

const left = { x: -12, y: -4, width: 10, height: 30, scaleFactor: 1.5 };
const right = { x: 2, y: -4, width: 28, height: 30, scaleFactor: 1.5 };
const area = { x: -8, y: -2, width: 19, height: 7 };

it("scales a negative-origin selection across same-scale monitors and their gap", () => {
  expect(
    selectionMeasurement(area, {
      physicalPixels: true,
      unit: "logical",
      displays: [right, left],
    }),
  ).toBe("选区 -8, -2 px；12.67 × 4.67 DIP");
});

it("ignores a different scale across a boundary where no neighbor pixels are selected", () => {
  expect(
    selectionMeasurement(
      { ...area, width: 10 },
      {
        physicalPixels: true,
        unit: "logical",
        displays: [left, { ...right, scaleFactor: 1.25 }],
      },
    ),
  ).toBe("选区 -8, -2 px；6.67 × 4.67 DIP");
});

it.each([undefined, 0, Infinity, NaN])(
  "keeps the exact physical size when an intersecting monitor reports %s",
  (scaleFactor) => {
    expect(
      selectionMeasurement(area, {
        physicalPixels: true,
        unit: "logical",
        displays: [left, { ...right, scaleFactor }],
      }),
    ).toBe("选区 -8, -2；19 × 7 px（屏幕缩放未知，DIP 不可用）");
  },
);

it("reports mixed scales in physical pixels while logical mode is selected", () => {
  expect(
    selectionMeasurement(area, {
      physicalPixels: true,
      unit: "logical",
      displays: [left, { ...right, scaleFactor: 1.25 }],
    }),
  ).toBe("选区 -8, -2；19 × 7 px（跨不同缩放屏幕，DIP 不可用）");
});
