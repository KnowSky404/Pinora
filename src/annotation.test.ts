import { expect, it, vi } from "vitest";
import {
  addAnnotation,
  drawAnnotation,
  EMPTY_HISTORY,
  imagePoint,
  MAX_ANNOTATIONS,
  mosaicPixels,
  type Annotation,
} from "./annotation";

const rectangle: Annotation = {
  tool: "rectangle",
  start: { x: 2, y: 1 },
  end: { x: 8, y: 5 },
  color: "#ff0011",
  lineWidth: 3,
  fontFamily: "Arial",
  fontSize: 22,
  text: "test",
  blockSize: 3,
};

it("maps a scaled or letterboxed preview to original pixels and clips to image bounds", () => {
  expect(
    imagePoint(
      { x: 50, y: 50 },
      { left: 0, top: 0, width: 100, height: 100 },
      200,
      100,
    ),
  ).toEqual({ x: 100, y: 50 });
  expect(
    imagePoint(
      { x: -10, y: 999 },
      { left: 0, top: 0, width: 100, height: 50 },
      200,
      100,
    ),
  ).toEqual({ x: 0, y: 100 });
  expect(() =>
    imagePoint(
      { x: 1, y: 1 },
      { left: 0, top: 0, width: 0, height: 0 },
      200,
      100,
    ),
  ).toThrow("尚未就绪");
});

it("keeps bounded vector history and discards redo only when a new operation is added", () => {
  const first = addAnnotation(EMPTY_HISTORY, rectangle);
  const second = addAnnotation(first, { ...rectangle, tool: "ellipse" });
  const undone = { ...second, position: 1 };
  expect(undone.operations[1].tool).toBe("ellipse");
  const replaced = addAnnotation(undone, { ...rectangle, tool: "arrow" });
  expect(replaced.operations.map((operation) => operation.tool)).toEqual([
    "rectangle",
    "arrow",
  ]);
  expect(first.operations).toHaveLength(1);
  expect(() =>
    addAnnotation(
      {
        position: MAX_ANNOTATIONS,
        operations: Array(MAX_ANNOTATIONS).fill(rectangle),
      },
      rectangle,
    ),
  ).toThrow("100");
});

it("pixelates complete and edge blocks without mixing or resizing neighboring pixels", () => {
  const pixels = new Uint8ClampedArray([
    0, 0, 0, 255, 100, 100, 100, 255, 200, 200, 200, 255, 0, 0, 0, 255, 100,
    100, 100, 255, 240, 240, 240, 255,
  ]);
  mosaicPixels(pixels, 3, 2, 2);
  expect([...pixels]).toEqual([
    50, 50, 50, 255, 50, 50, 50, 255, 220, 220, 220, 255, 50, 50, 50, 255, 50,
    50, 50, 255, 220, 220, 220, 255,
  ]);
});

it("draws all tools in source pixels and only reads the chosen mosaic region", () => {
  const context = {
    canvas: { width: 20, height: 10 },
    save: vi.fn(),
    restore: vi.fn(),
    strokeRect: vi.fn(),
    beginPath: vi.fn(),
    ellipse: vi.fn(),
    stroke: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    closePath: vi.fn(),
    fill: vi.fn(),
    fillText: vi.fn(),
    getImageData: vi.fn(() => ({ data: new Uint8ClampedArray(6 * 4 * 4) })),
    putImageData: vi.fn(),
  };
  for (const tool of [
    "rectangle",
    "ellipse",
    "arrow",
    "text",
    "mosaic",
  ] as const)
    drawAnnotation(context as unknown as CanvasRenderingContext2D, {
      ...rectangle,
      tool,
    });
  expect(context.strokeRect).toHaveBeenCalledWith(2, 1, 6, 4);
  expect(context.ellipse).toHaveBeenCalledWith(5, 3, 3, 2, 0, 0, Math.PI * 2);
  expect(context.fillText).toHaveBeenCalledWith("test", 2, 1);
  expect(context.getImageData).toHaveBeenCalledWith(2, 1, 6, 4);
  expect(context.putImageData).toHaveBeenCalledWith(expect.anything(), 2, 1);
  expect(context.save).toHaveBeenCalledTimes(4);
  expect(context.restore).toHaveBeenCalledTimes(4);
  for (const family of ["sans-serif", "serif", "monospace", ""]) {
    drawAnnotation(context as unknown as CanvasRenderingContext2D, {
      ...rectangle,
      tool: "text",
      fontFamily: family,
    });
    expect((context as unknown as CanvasRenderingContext2D).font).toBe(
      `22px ${family || "sans-serif"}`,
    );
  }
});
