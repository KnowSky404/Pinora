// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import {
  magnifierDisplaySizes,
  SelectionMagnifier,
} from "./SelectionMagnifier";

const desktop = { x: -300, y: -100, width: 800, height: 640 };
const paint = {
  clearRect: vi.fn(),
  drawImage: vi.fn(),
  getImageData: vi.fn(() => ({
    data: Uint8ClampedArray.of(255, 255, 255, 255),
  })),
};
let root: Root;
let container: HTMLDivElement;
let image: HTMLImageElement;

beforeEach(() => {
  vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
  vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(
    paint as unknown as CanvasRenderingContext2D,
  );
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
  image = document.createElement("img");
  Object.defineProperties(image, {
    naturalWidth: { value: 256 },
    naturalHeight: { value: 224 },
  });
});

afterEach(async () => {
  await act(async () => root.unmount());
  container.remove();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

it("preserves standard panel dimensions and reserves space for full RGB on compact panels", async () => {
  const props = {
    desktop,
    image: { bounds: { x: -300, y: -100, width: 256, height: 224 }, image },
    point: { x: -280, y: -90 },
    gridSize: 9,
    marker: "outline",
    gridLines: false,
    displayScale: 1,
    copyFeedback: "",
  } as const;
  await act(async () =>
    root.render(
      createElement(SelectionMagnifier, {
        ...props,
        displaySize: magnifierDisplaySizes[1],
        format: "hex",
      }),
    ),
  );
  const panel = container.querySelector<HTMLDivElement>(
    ".selection-magnifier",
  )!;
  expect(panel.style.getPropertyValue("--magnifier-preferred-width")).toBe(
    "146px",
  );
  expect(panel.style.getPropertyValue("--magnifier-preferred-height")).toBe(
    "144px",
  );
  expect(panel.style.getPropertyValue("--magnifier-tile-size")).toBe("81px");
  expect(panel.querySelector(".selection-magnifier-color")?.textContent).toBe(
    "#FFFFFF",
  );

  await act(async () =>
    root.render(
      createElement(SelectionMagnifier, {
        ...props,
        displaySize: magnifierDisplaySizes[1],
        format: "hex",
        temporary: true,
      }),
    ),
  );
  expect(panel.textContent).toContain("Alt+C 复制");
  expect(panel.textContent).not.toContain("H HEX/RGB");
  expect(panel.style.getPropertyValue("--magnifier-preferred-height")).toBe(
    "144px",
  );

  await act(async () =>
    root.render(
      createElement(SelectionMagnifier, {
        ...props,
        displaySize: magnifierDisplaySizes[0],
        format: "rgb",
      }),
    ),
  );
  expect(panel.style.getPropertyValue("--magnifier-preferred-height")).toBe(
    "135px",
  );
  expect(panel.style.getPropertyValue("--magnifier-tile-size")).toBe("57px");
  expect(panel.textContent).not.toContain("Alt+方向键");
  expect(panel.querySelector(".selection-magnifier-color")?.textContent).toBe(
    "rgb(255, 255, 255)",
  );
});

it("reports the sampled native desktop position across physical and Retina coordinates", async () => {
  const props = {
    desktop,
    point: { x: -289.25, y: -83.125 },
    gridSize: 9,
    displaySize: magnifierDisplaySizes[1],
    marker: "outline",
    gridLines: false,
    format: "hex",
    displayScale: 1,
    copyFeedback: "",
    showCoordinates: true,
  } as const;
  const check = async (
    width: number,
    height: number,
    physicalPixels: boolean,
  ) => {
    await act(async () =>
      root.render(
        createElement(SelectionMagnifier, {
          ...props,
          image: { bounds: { x: -300, y: -100, width, height }, image },
          physicalPixels,
        }),
      ),
    );
    return [
      ...container.querySelectorAll(".selection-magnifier-coordinates span"),
    ].map((span) => span.textContent);
  };
  expect(await check(256, 224, true)).toEqual(["X -290 px", "Y -84 px"]);
  expect(await check(128, 112, false)).toEqual(["X -289.5 pt", "Y -83.5 pt"]);
});

it.each([
  ["hsv", "hsv(210°, 79.1%, 33.7%)"],
  ["hsl", "hsl(210deg, 65.4%, 20.4%)"],
  ["hsi", "hsi(210°, 65.4%, 20.4%)"],
] as const)(
  "reserves narrow %s readout and feedback space and keeps the RGB swatch",
  async (format, value) => {
    paint.getImageData.mockReturnValueOnce({
      data: Uint8ClampedArray.of(18, 52, 86, 255),
    });
    await act(async () =>
      root.render(
        createElement(SelectionMagnifier, {
          desktop,
          image: {
            bounds: { x: -300, y: -100, width: 100, height: 160 },
            image,
          },
          point: { x: -280, y: -90 },
          gridSize: 9,
          marker: "outline",
          gridLines: false,
          displayScale: 1,
          displaySize: magnifierDisplaySizes[0],
          format,
          copyFeedback: `已复制 ${value}`,
          copyFeedbackFormat: format,
        }),
      ),
    );
    const panel = container.querySelector<HTMLDivElement>(
      ".selection-magnifier",
    )!;
    expect(panel.querySelector(".selection-magnifier-color")?.textContent).toBe(
      value,
    );
    expect(
      panel.querySelector<HTMLElement>(".selection-magnifier-swatch")?.style
        .backgroundColor,
    ).toBe("rgb(18, 52, 86)");
    expect(
      panel.querySelector(".selection-magnifier-feedback")?.textContent,
    ).toBe(`已复制 ${value}`);
    expect(panel.style.getPropertyValue("--magnifier-tile-size")).toBe("54px");
  },
);

it("sizes custom cells without resampling and keeps copy feedback independent of usage tips", async () => {
  const props = {
    desktop,
    image: { bounds: { x: -300, y: -100, width: 400, height: 400 }, image },
    point: { x: -280, y: -90 },
    gridSize: 15,
    marker: "outline",
    gridLines: true,
    format: "hex",
    displayScale: 1,
    copyFeedback: "",
  } as const;
  await act(async () =>
    root.render(
      createElement(SelectionMagnifier, {
        ...props,
        displaySize: { value: "custom", pixelScale: 18 },
      }),
    ),
  );
  const panel = container.querySelector<HTMLDivElement>(
    ".selection-magnifier",
  )!;
  expect(panel.style.getPropertyValue("--magnifier-tile-size")).toBe("270px");
  expect(panel.querySelector("canvas")).toMatchObject({
    width: 15,
    height: 15,
  });
  expect(panel.textContent).toContain("Alt+方向键");
  const reads = paint.getImageData.mock.calls.length;
  await act(async () =>
    root.render(
      createElement(SelectionMagnifier, {
        ...props,
        displaySize: { value: "custom", pixelScale: 4 },
        showCoordinates: true,
        usageTips: false,
        copyFeedback: "已复制 #FFFFFF",
      }),
    ),
  );
  expect(panel.style.getPropertyValue("--magnifier-tile-size")).toBe("60px");
  expect(panel.querySelector("canvas")).toMatchObject({
    width: 15,
    height: 15,
  });
  expect(panel.textContent).not.toContain("Alt+方向键");
  expect(panel.textContent).toContain("已复制 #FFFFFF");
  expect(paint.getImageData).toHaveBeenCalledTimes(reads);
  await act(async () =>
    root.render(
      createElement(SelectionMagnifier, {
        ...props,
        image: {
          ...props.image,
          bounds: { ...props.image.bounds, width: 240, height: 240 },
        },
        displaySize: { value: "custom", pixelScale: 18 },
        displayScale: 2,
        showCoordinates: true,
      }),
    ),
  );
  expect(panel.style.getPropertyValue("--magnifier-tile-size")).toBe("30px");
  expect(panel.dataset.constrained).toBe("true");
  expect(panel.textContent).not.toContain("Alt+方向键");
});

it.each([
  [0, 0, "clamp", "clamp"],
  [255, 0, "max", "clamp"],
  [0, 223, "clamp", "max"],
  [255, 223, "max", "max"],
])(
  "caps the large lens at corner %i/%i of a scaled secondary screen",
  async (x, y, horizontal, vertical) => {
    const bounds = { x: -156, y: -80, width: 256, height: 224 };
    await act(async () =>
      root.render(
        createElement(SelectionMagnifier, {
          desktop,
          image: { bounds, image },
          point: { x: bounds.x + x, y: bounds.y + y },
          gridSize: 15,
          displaySize: magnifierDisplaySizes[2],
          marker: "hidden",
          gridLines: true,
          displayScale: 3.2,
          format: "hex",
          copyFeedback: "已复制 #FFFFFF",
        }),
      ),
    );
    const panel = container.querySelector<HTMLDivElement>(
      ".selection-magnifier",
    )!;
    expect(panel.parentElement?.style.left).toBe("18%");
    expect(panel.parentElement?.style.width).toBe("32%");
    expect(panel.dataset.constrained).toBe("true");
    expect(panel.style.left.startsWith(horizontal)).toBe(true);
    expect(panel.style.top.startsWith(vertical)).toBe(true);
    expect(panel.style.getPropertyValue("--magnifier-tile-size")).toBe("6px");
    expect(panel.textContent).toContain("已复制 #FFFFFF");
    expect(panel.textContent).not.toContain("Alt+方向键");
    expect(panel.querySelector("canvas")).toMatchObject({
      width: 15,
      height: 15,
    });
    expect(
      panel
        .querySelector(".selection-magnifier-tile")
        ?.getAttribute("data-marker"),
    ).toBe("hidden");
  },
);
