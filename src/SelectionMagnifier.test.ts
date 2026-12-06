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
    expect(panel.style.getPropertyValue("--magnifier-tile-size")).toBe("20px");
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
