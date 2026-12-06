export type ColorCardRgb = readonly [number, number, number];
export const colorFormats = ["hex", "rgb", "hsv", "hsl", "hsi"] as const;
export type ColorFormat = (typeof colorFormats)[number];
export type ColorTextFormat = ColorFormat | "hexLowercase";

export function colorCardHex(rgb: ColorCardRgb) {
  return `#${rgb
    .map((value) => value.toString(16).padStart(2, "0"))
    .join("")
    .toUpperCase()}`;
}

function hsvHue(
  [red, green, blue]: ColorCardRgb,
  maximum: number,
  chroma: number,
) {
  if (chroma === 0) return 0;
  if (maximum === red) return (60 * (green - blue)) / chroma;
  if (maximum === green) return 60 * (2 + (blue - red) / chroma);
  return 60 * (4 + (red - green) / chroma);
}

function roundTenth(value: number) {
  const scaled = value * 10;
  // A computed decimal midpoint can land a few floating-point units below it.
  return Math.round(scaled + 4 * Number.EPSILON * Math.abs(scaled)) / 10;
}

function formatColorModel(
  hue: number,
  saturation: number,
  level: number,
  hueUnit: "°" | "deg" = "°",
) {
  const degrees = roundTenth(hue < 0 ? hue + 360 : hue) % 360;
  return [
    `${degrees}${hueUnit}`,
    `${roundTenth(saturation * 100)}%`,
    `${roundTenth(level * 100)}%`,
  ];
}

function colorModelComponents(
  rgb: ColorCardRgb,
  format: "hsv" | "hsl" | "hsi",
  hslHueUnit: "°" | "deg" = "°",
) {
  const maximum = Math.max(...rgb);
  const minimum = Math.min(...rgb);
  const chroma = maximum - minimum;
  if (format === "hsv")
    return formatColorModel(
      hsvHue(rgb, maximum, chroma),
      maximum === 0 ? 0 : chroma / maximum,
      maximum / 255,
    );
  if (format === "hsl") {
    const total = maximum + minimum;
    return formatColorModel(
      hsvHue(rgb, maximum, chroma),
      chroma === 0 ? 0 : chroma / Math.min(total, 510 - total),
      total / 510,
      hslHueUnit,
    );
  }
  const [red, green, blue] = rgb;
  const sum = red + green + blue;
  const hsiHue =
    chroma === 0
      ? 0
      : (Math.atan2(Math.sqrt(3) * (green - blue), 2 * red - green - blue) *
          180) /
        Math.PI;
  return formatColorModel(
    hsiHue,
    sum === 0 ? 0 : (sum - 3 * minimum) / sum,
    sum / (3 * 255),
  );
}

export function formatSampledColor(rgb: ColorCardRgb, format: ColorTextFormat) {
  if (format === "hex") return colorCardHex(rgb);
  if (format === "hexLowercase") return colorCardHex(rgb).toLowerCase();
  if (format === "rgb") return `rgb(${rgb.join(", ")})`;
  return `${format}(${colorModelComponents(rgb, format, "deg").join(", ")})`;
}

export function colorCardReadouts(rgb: ColorCardRgb) {
  return {
    rgb: formatSampledColor(rgb, "rgb"),
    hsv: colorModelComponents(rgb, "hsv").join(" · "),
    hsl: colorModelComponents(rgb, "hsl").join(" · "),
    hsi: colorModelComponents(rgb, "hsi").join(" · "),
  };
}
