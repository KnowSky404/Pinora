import { expect, it } from "vitest";
import {
  colorCardHex,
  colorCardReadouts,
  formatSampledColor,
} from "./colorCard";

it("formats the exact source RGB bytes and a padded uppercase HEX value", () => {
  expect(colorCardReadouts([0, 10, 255]).rgb).toBe("rgb(0, 10, 255)");
  expect(colorCardHex([0, 10, 255])).toBe("#000AFF");
});

it.each([
  [[0, 10, 255], "hex", "#000AFF"],
  [[0, 10, 255], "hexLowercase", "#000aff"],
  [[0, 10, 255], "rgb", "rgb(0, 10, 255)"],
  [[17, 12, 252], "hsv", "hsv(241.3°, 95.2%, 98.8%)"],
  [[17, 12, 252], "hsl", "hsl(241.3deg, 97.6%, 51.8%)"],
  [[84, 107, 49], "hsi", "hsi(83.2°, 38.8%, 31.4%)"],
  [[255, 0, 1], "hsv", "hsv(359.8°, 100%, 100%)"],
  [[0, 0, 0], "hsi", "hsi(0°, 0%, 0%)"],
] as const)("formats copied %j as %s", (rgb, format, expected) => {
  expect(formatSampledColor(rgb, format)).toBe(expected);
});

it.each([
  [[0, 0, 0], "0° · 0% · 0%"],
  [[128, 128, 128], "0° · 0% · 50.2%"],
  [[255, 255, 255], "0° · 0% · 100%"],
] as const)(
  "uses zero hue and saturation for achromatic %j",
  (rgb, expected) => {
    expect(colorCardReadouts(rgb)).toMatchObject({
      hsv: expected,
      hsl: expected,
      hsi: expected,
    });
  },
);

it.each([
  [[17, 12, 252], "241.3° · 95.2% · 98.8%", "241° · 87.2% · 36.7%"],
  [[191, 240, 171], "102.6° · 28.8% · 94.1%", "103.6° · 14.8% · 78.7%"],
  [[84, 107, 49], "83.8° · 54.2% · 42%", "83.2° · 38.8% · 31.4%"],
] as const)("rounds exact decimal midpoints upward for %j", (rgb, hsv, hsi) => {
  expect(colorCardReadouts(rgb)).toMatchObject({ hsv, hsi });
});

it.each([
  [[255, 0, 0], 0, 33.3],
  [[255, 255, 0], 60, 66.7],
  [[0, 255, 0], 120, 33.3],
  [[0, 255, 255], 180, 66.7],
  [[0, 0, 255], 240, 33.3],
  [[255, 0, 255], 300, 66.7],
] as const)("formats the fully saturated hue for %j", (rgb, hue, intensity) => {
  expect(colorCardReadouts(rgb)).toMatchObject({
    hsv: `${hue}° · 100% · 100%`,
    hsl: `${hue}° · 100% · 50%`,
    hsi: `${hue}° · 100% · ${intensity}%`,
  });
});

it.each([
  [[200, 51, 19], "10.6° · 90.5% · 78.4%", "9.5° · 78.9% · 35.3%"],
  [[12, 150, 82], "150.4° · 92% · 58.8%", "150.5° · 85.2% · 31.9%"],
  [[12, 51, 255], "230.4° · 95.3% · 100%", "231.4° · 88.7% · 41.6%"],
  [[255, 0, 1], "359.8° · 100% · 100%", "359.8° · 100% · 33.5%"],
] as const)(
  "computes separate HSV and HSI coordinates for %j",
  (rgb, hsv, hsi) => {
    expect(colorCardReadouts(rgb)).toMatchObject({ hsv, hsi });
  },
);

it.each([
  [[17, 12, 252], "241.3", "97.6%", "51.8%"],
  [[84, 107, 49], "83.8", "37.2%", "30.6%"],
  [[0, 1, 0], "120", "100%", "0.2%"],
  [[255, 254, 255], "300", "100%", "99.8%"],
] as const)(
  "keeps CSS syntax distinct from card formatting for HSL %j",
  (rgb, hue, saturation, lightness) => {
    expect(formatSampledColor(rgb, "hsl")).toBe(
      `hsl(${hue}deg, ${saturation}, ${lightness})`,
    );
    expect(colorCardReadouts(rgb).hsl).toBe(
      `${hue}° · ${saturation} · ${lightness}`,
    );
  },
);
