export type ColorCardRgb = readonly [number, number, number];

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

function formatColorModel(hue: number, saturation: number, level: number) {
  const degrees = roundTenth(hue < 0 ? hue + 360 : hue) % 360;
  return `${degrees}° · ${roundTenth(saturation * 100)}% · ${roundTenth(level * 100)}%`;
}

export function colorCardReadouts(rgb: ColorCardRgb) {
  const [red, green, blue] = rgb;
  const maximum = Math.max(...rgb);
  const minimum = Math.min(...rgb);
  const chroma = maximum - minimum;
  const sum = red + green + blue;
  const hsiHue =
    chroma === 0
      ? 0
      : (Math.atan2(Math.sqrt(3) * (green - blue), 2 * red - green - blue) *
          180) /
        Math.PI;

  return {
    rgb: `rgb(${red}, ${green}, ${blue})`,
    hsv: formatColorModel(
      hsvHue(rgb, maximum, chroma),
      maximum === 0 ? 0 : chroma / maximum,
      maximum / 255,
    ),
    hsi: formatColorModel(
      hsiHue,
      sum === 0 ? 0 : (sum - 3 * minimum) / sum,
      sum / (3 * 255),
    ),
  };
}
