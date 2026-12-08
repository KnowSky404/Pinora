import { expect, it, vi } from "vitest";
import {
  addAnnotation,
  addPathPoint,
  annotationBounds,
  annotationRotationPivot,
  drawAnnotation,
  currentAnnotations,
  changeAnnotations,
  hitAnnotation,
  moveAnnotation,
  textBounds,
  supportsRotation,
  unrotatedAnnotationBounds,
  EMPTY_HISTORY,
  imagePoint,
  MAX_ANNOTATIONS,
  MAX_STROKE_POINTS,
  mosaicPixels,
  blurPixels,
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

it("renders the text backing and outline before the foreground at source pixel positions", () => {
  const context = {
    canvas: { width: 200, height: 100 },
    save: vi.fn(),
    restore: vi.fn(),
    fillRect: vi.fn(),
    strokeText: vi.fn(),
    fillText: vi.fn(),
    measureText: vi.fn((line: string) => ({ width: line.length * 10 })),
  };
  const canvas = context as unknown as CanvasRenderingContext2D;
  const legacy: Annotation = {
    ...rectangle,
    tool: "text",
    start: { x: 20, y: 25 },
    fontSize: 20,
    text: "abc\nd",
  };
  drawAnnotation(canvas, legacy);
  expect(context.fillRect).not.toHaveBeenCalled();
  expect(context.strokeText).not.toHaveBeenCalled();
  expect(context.fillText.mock.calls).toEqual([
    ["abc", 20, 25],
    ["d", 20, 49],
  ]);
  context.fillText.mockClear();

  const styled: Annotation = {
    ...legacy,
    textAppearance: {
      background: "#ffffff",
      outline: { color: "#000000", width: 4 },
    },
  };
  drawAnnotation(canvas, styled);
  expect(annotationBounds(styled, canvas)).toEqual({
    x: 15,
    y: 20,
    width: 40,
    height: 58,
  });
  expect(hitAnnotation([styled], { x: 16, y: 21 }, canvas, 0)).toBe(0);
  expect(context.fillRect).toHaveBeenCalledExactlyOnceWith(15, 20, 40, 58);
  expect(context.strokeText.mock.calls).toEqual([
    ["abc", 20, 25],
    ["d", 20, 49],
  ]);
  expect(context.strokeText.mock.invocationCallOrder[0]).toBeGreaterThan(
    context.fillRect.mock.invocationCallOrder[0],
  );
  expect(context.fillText.mock.invocationCallOrder[0]).toBeGreaterThan(
    context.strokeText.mock.invocationCallOrder[0],
  );
  expect(canvas.strokeStyle).toBe("#000000");
  expect(canvas.lineWidth).toBe(4);
  expect(canvas.fillStyle).toBe(legacy.color);
});

it("rotates both lines and their appearance around the source anchor without moving later drawings", () => {
  const context = {
    canvas: { width: 200, height: 150 },
    save: vi.fn(),
    restore: vi.fn(),
    translate: vi.fn(),
    rotate: vi.fn(),
    fillRect: vi.fn(),
    strokeText: vi.fn(),
    fillText: vi.fn(),
    strokeRect: vi.fn(),
    measureText: vi.fn((line: string) => ({ width: line.length * 10 })),
  };
  const canvas = context as unknown as CanvasRenderingContext2D;
  const rotated: Annotation = {
    ...rectangle,
    tool: "text",
    start: { x: 90, y: 25 },
    end: { x: 90, y: 25 },
    fontSize: 20,
    text: "abc\nd",
    rotation: 90,
    textAppearance: {
      background: "#ffffff",
      outline: { color: "#000000", width: 4 },
    },
  };
  drawAnnotation(canvas, rotated);
  expect(context.translate.mock.calls).toEqual([
    [90, 25],
    [-90, -25],
  ]);
  expect(context.rotate).toHaveBeenCalledExactlyOnceWith(Math.PI / 2);
  expect(context.fillRect).toHaveBeenCalledExactlyOnceWith(85, 20, 40, 58);
  expect(context.strokeText.mock.calls).toEqual([
    ["abc", 90, 25],
    ["d", 90, 49],
  ]);
  expect(context.fillText.mock.calls).toEqual(context.strokeText.mock.calls);
  expect(context.rotate.mock.invocationCallOrder[0]).toBeLessThan(
    context.fillRect.mock.invocationCallOrder[0],
  );
  expect(context.restore.mock.invocationCallOrder.at(-1)).toBeGreaterThan(
    context.fillText.mock.invocationCallOrder[1],
  );
  drawAnnotation(canvas, rectangle);
  expect(context.strokeRect).toHaveBeenCalledExactlyOnceWith(2, 1, 6, 4);
  expect(context.rotate).toHaveBeenCalledOnce();
  drawAnnotation(canvas, { ...rotated, rotation: 0 });
  expect(context.rotate).toHaveBeenCalledOnce();
});

it("clamps quarter-turn text by its rotated bounds and preserves its source anchor on re-edit", () => {
  const start = { x: 65, y: 35 };
  const text: Annotation = {
    ...rectangle,
    tool: "text",
    start,
    end: start,
    fontSize: 20,
    text: "ab\na",
    rotation: 90,
  };
  expect(textBounds(text)).toEqual({ x: 65, y: 35, width: 40, height: 48 });
  expect(annotationBounds(text)).toEqual({
    x: 17,
    y: 35,
    width: 48,
    height: 40,
  });
  expect(annotationBounds({ ...text, rotation: -90 })).toEqual({
    x: 65,
    y: -5,
    width: 48,
    height: 40,
  });
  const moved = moveAnnotation(text, { x: -100, y: 100 }, 100, 100);
  expect(moved).toEqual({
    ...text,
    start: { x: 48, y: 60 },
    end: { x: 48, y: 60 },
  });
  expect(annotationBounds(moved)).toEqual({
    x: 0,
    y: 60,
    width: 48,
    height: 40,
  });
});

it("picks oblique text inside the rotated box and ignores its AABB corners", () => {
  const start = { x: 50, y: 50 };
  const text: Annotation = {
    ...rectangle,
    tool: "text",
    start,
    end: start,
    fontSize: 20,
    text: "ab",
    rotation: 45,
  };
  const bounds = annotationBounds(text);
  const corner = { x: bounds.x + 0.5, y: bounds.y + 0.5 };
  expect(bounds.width).toBeCloseTo(64 * Math.SQRT1_2);
  expect(bounds.height).toBeCloseTo(64 * Math.SQRT1_2);
  expect(hitAnnotation([text], corner, undefined, 0)).toBeNull();
  expect(hitAnnotation([text], { x: 50, y: 65 }, undefined, 0)).toBe(0);
});

it("includes unbacked italic glyph overhang for rotated picking while preserving horizontal bounds", () => {
  const context = {
    save: vi.fn(),
    restore: vi.fn(),
    measureText: vi.fn(() => ({
      width: 30,
      actualBoundingBoxLeft: 4,
      actualBoundingBoxRight: 36,
      actualBoundingBoxAscent: 3,
      actualBoundingBoxDescent: 30,
    })),
  } as unknown as CanvasRenderingContext2D;
  const text: Annotation = {
    ...rectangle,
    tool: "text",
    start: { x: 20, y: 25 },
    fontSize: 20,
    fontStyle: "italic",
    text: "f",
  };
  const rotated = { ...text, rotation: 90 };
  expect(textBounds(text, context)).toEqual({
    x: 20,
    y: 25,
    width: 30,
    height: 24,
  });
  expect(textBounds(rotated, context)).toEqual({
    x: 16,
    y: 22,
    width: 40,
    height: 33,
  });
  expect(hitAnnotation([rotated], { x: 20, y: 22 }, context, 0)).toBe(0);
});

it.each(["rectangle", "roundedRectangle", "ellipse"] as const)(
  "rotates a fractional %s about its source midpoint and preserves the legacy snapped zero-angle drawing",
  (tool) => {
    const context = {
      canvas: { width: 200, height: 150 },
      save: vi.fn(),
      restore: vi.fn(),
      translate: vi.fn(),
      rotate: vi.fn(),
      beginPath: vi.fn(),
      moveTo: vi.fn(),
      arcTo: vi.fn(),
      ellipse: vi.fn(),
      closePath: vi.fn(),
      stroke: vi.fn(),
      strokeRect: vi.fn(),
      setLineDash: vi.fn(),
    };
    const canvas = context as unknown as CanvasRenderingContext2D;
    const shape: Annotation = {
      ...rectangle,
      tool,
      start: { x: 30.5, y: 12.25 },
      end: { x: 10.5, y: 4.25 },
      lineStyle: "dashed",
      rotation: 90,
    };
    expect(supportsRotation(tool)).toBe(true);
    expect(annotationRotationPivot(shape)).toEqual({ x: 20.5, y: 8.25 });
    drawAnnotation(canvas, shape);
    drawAnnotation(canvas, { ...shape, rotation: 0 });
    expect(context.translate.mock.calls).toEqual([
      [20.5, 8.25],
      [-20.5, -8.25],
    ]);
    expect(context.rotate).toHaveBeenCalledExactlyOnceWith(Math.PI / 2);
    expect(context.restore).toHaveBeenCalledTimes(2);
    expect(context.setLineDash.mock.calls).toEqual([[[12, 9]], [[12, 9]]]);
    if (tool === "rectangle") {
      expect(context.strokeRect.mock.calls).toEqual([
        [10.5, 4.25, 20, 8],
        [10, 4, 21, 9],
      ]);
    } else if (tool === "roundedRectangle") {
      expect(context.arcTo).toHaveBeenNthCalledWith(
        1,
        30.5,
        4.25,
        30.5,
        12.25,
        1.6,
      );
      expect(context.arcTo).toHaveBeenNthCalledWith(5, 31, 4, 31, 13, 1.8);
    } else {
      expect(context.ellipse.mock.calls).toEqual([
        [20.5, 8.25, 10, 4, 0, 0, Math.PI * 2],
        [20.5, 8.5, 10.5, 4.5, 0, 0, Math.PI * 2],
      ]);
    }
  },
);

it("uses the real ellipse and rounded corner extents and picks a visibly wide rotated stroke", () => {
  const shape: Annotation = {
    ...rectangle,
    start: { x: 40, y: 50 },
    end: { x: 100, y: 70 },
    rotation: 45,
  };
  expect(supportsRotation("text")).toBe(true);
  for (const tool of ["line", "arrow", "mosaic", "magnify"] as const)
    expect(supportsRotation(tool)).toBe(false);
  const ellipseExtent = Math.sqrt(500);
  expect(annotationBounds({ ...shape, tool: "ellipse" }).width).toBeCloseTo(
    2 * ellipseExtent,
  );
  const roundedExtent = 32 * Math.SQRT1_2 + 4;
  expect(
    annotationBounds({ ...shape, tool: "roundedRectangle" }).height,
  ).toBeCloseTo(2 * roundedExtent);
  expect(annotationBounds(shape).width).toBeCloseTo(80 * Math.SQRT1_2);
  const turned = { ...shape, rotation: 90 };
  const corner = { x: 80, y: 30 };
  expect(hitAnnotation([turned], corner, undefined, 0)).toBe(0);
  expect(
    hitAnnotation(
      [{ ...turned, tool: "roundedRectangle" }],
      corner,
      undefined,
      0,
    ),
  ).toBeNull();
  expect(
    hitAnnotation([{ ...turned, tool: "ellipse" }], corner, undefined, 0),
  ).toBeNull();
  const ellipse: Annotation = { ...turned, tool: "ellipse", lineWidth: 64 };
  expect(hitAnnotation([ellipse], { x: 105, y: 60 })).toBe(0);
  expect(hitAnnotation([ellipse], { x: 113, y: 60 })).toBeNull();
  const flat: Annotation = {
    ...turned,
    tool: "ellipse",
    end: { x: turned.start.x, y: turned.end.y },
  };
  expect(annotationBounds(flat)).toEqual({
    x: 30,
    y: 60,
    width: 20,
    height: 0,
  });
  expect(hitAnnotation([flat], { x: 40, y: 60 }, undefined, 0)).toBe(0);
});

it("picks a thick oblique ellipse at its real stroke distance rather than inflated axes", () => {
  const ellipse: Annotation = {
    ...rectangle,
    tool: "ellipse",
    start: { x: 71, y: 100 },
    end: { x: 191, y: 110 },
    lineWidth: 32,
    rotation: 33,
  };
  const painted = { x: 167.77, y: 147.2 };
  expect(hitAnnotation([ellipse], painted)).toBe(0);
  expect(hitAnnotation([{ ...ellipse, lineWidth: 8 }], painted)).toBeNull();
  const outside = { x: 165, y: 151.5 };
  expect(hitAnnotation([ellipse], outside)).toBeNull();
  expect(hitAnnotation([ellipse], outside, undefined, 20)).toBe(0);
  expect(hitAnnotation([ellipse], { x: 131, y: 105 })).toBe(0);
});

it("clamps a turned shape to both painted edges and raw source coordinates needed by export", () => {
  const shape: Annotation = {
    ...rectangle,
    start: { x: 50, y: 65 },
    end: { x: 150, y: 85 },
    rotation: 90,
  };
  expect(annotationBounds(shape)).toEqual({
    x: 90,
    y: 25,
    width: 20,
    height: 100,
  });
  const moved = moveAnnotation(shape, { x: -200, y: 200 }, 200, 160);
  expect(moved.start).toEqual({ x: 0, y: 98.5 });
  expect(moved.end).toEqual({ x: 100, y: 118.5 });
  const oriented = annotationBounds(moved);
  expect(oriented.y + oriented.height + moved.lineWidth / 2).toBe(160);
  const reset = { ...moved, rotation: 0 };
  expect(annotationBounds(reset)).toEqual(unrotatedAnnotationBounds(moved));
  expect(annotationBounds(reset)).toEqual({
    x: 0,
    y: 98.5,
    width: 100,
    height: 20,
  });
  expect(moveAnnotation(reset, { x: -30, y: 200 }, 200, 160).end).toEqual({
    x: 100,
    y: 160,
  });
});

it("hits and moves actual path segments while capping long freehand strokes", () => {
  const start = { x: 10, y: 10 };
  const original: Annotation = {
    ...rectangle,
    tool: "pencil",
    start,
    end: start,
    points: [start],
  };
  const angle = addPathPoint(addPathPoint(original, { x: 70, y: 10 }), {
    x: 70,
    y: 60,
  });
  expect(hitAnnotation([angle], { x: 70, y: 42 })).toBe(0);
  expect(hitAnnotation([angle], { x: 40, y: 40 })).toBeNull();
  const moved = moveAnnotation(angle, { x: -100, y: 5 }, 100, 100);
  expect(moved.points).toEqual([
    { x: 1.5, y: 15 },
    { x: 61.5, y: 15 },
    { x: 61.5, y: 65 },
  ]);
  expect(moved.start).toEqual(moved.points?.[0]);
  expect(moved.end).toEqual(moved.points?.at(-1));
  let long = original;
  for (let index = 0; index < 3000; index++)
    long = addPathPoint(long, { x: index + 20, y: 15 });
  expect(long.points?.length).toBeLessThanOrEqual(MAX_STROKE_POINTS);
  expect(long.points?.[0]).toEqual(start);
  expect(long.points?.at(-1)).toEqual({ x: 3019, y: 15 });
});

it("draws rounded geometry and two solid arrowheads on a dashed shaft", () => {
  const context = {
    canvas: { width: 40, height: 40 },
    save: vi.fn(),
    restore: vi.fn(),
    beginPath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    arcTo: vi.fn(),
    closePath: vi.fn(),
    stroke: vi.fn(),
    fill: vi.fn(),
    setLineDash: vi.fn(),
  };
  const canvas = context as unknown as CanvasRenderingContext2D;
  drawAnnotation(canvas, { ...rectangle, tool: "roundedRectangle" });
  expect(context.arcTo).toHaveBeenCalledTimes(4);
  expect(context.arcTo).toHaveBeenNthCalledWith(1, 8, 1, 8, 5, 0.8);
  context.moveTo.mockClear();
  drawAnnotation(canvas, {
    ...rectangle,
    tool: "doubleArrow",
    lineStyle: "dashed",
  });
  expect(context.setLineDash).toHaveBeenCalledExactlyOnceWith([12, 9]);
  expect(context.moveTo.mock.calls).toEqual([
    [2, 1],
    [8, 5],
    [2, 1],
  ]);
  expect(context.fill).toHaveBeenCalledTimes(2);
});

it("draws the only arrowhead at the start of a reversed arrow", () => {
  const context = {
    canvas: { width: 40, height: 40 },
    save: vi.fn(),
    restore: vi.fn(),
    beginPath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    closePath: vi.fn(),
    stroke: vi.fn(),
    fill: vi.fn(),
    setLineDash: vi.fn(),
  };
  const arrow: Annotation = {
    ...rectangle,
    tool: "reverseArrow",
    lineStyle: "dotted",
  };
  drawAnnotation(context as unknown as CanvasRenderingContext2D, arrow);
  expect(context.moveTo.mock.calls).toEqual([
    [2, 1],
    [2, 1],
  ]);
  expect(context.setLineDash).toHaveBeenCalledExactlyOnceWith([0.06, 6]);
  expect(context.stroke).toHaveBeenCalledOnce();
  expect(context.fill).toHaveBeenCalledOnce();
  expect(hitAnnotation([arrow], { x: 5, y: 3 }, undefined, 1)).toBe(0);
});

it("fills a rectangular highlight and restores original pixels inside an elliptical eraser", () => {
  const context = {
    save: vi.fn(),
    restore: vi.fn(),
    beginPath: vi.fn(),
    rect: vi.fn(),
    ellipse: vi.fn(),
    clip: vi.fn(),
    drawImage: vi.fn(),
    fill: vi.fn(),
    globalAlpha: 1,
    globalCompositeOperation: "source-over",
  };
  const canvas = context as unknown as CanvasRenderingContext2D;
  const original = {} as CanvasImageSource;
  drawAnnotation(canvas, {
    ...rectangle,
    tool: "highlighter",
    maskShape: "rectangle",
  });
  expect(context.rect).toHaveBeenCalledExactlyOnceWith(2, 1, 6, 4);
  expect(context.fill).toHaveBeenCalledOnce();
  expect(context.globalAlpha).toBe(0.35);

  const eraser: Annotation = {
    ...rectangle,
    tool: "eraser",
    maskShape: "ellipse",
  };
  drawAnnotation(canvas, eraser, original);
  expect(context.ellipse).toHaveBeenCalledExactlyOnceWith(
    5,
    3,
    3,
    2,
    0,
    0,
    Math.PI * 2,
  );
  expect(context.drawImage).toHaveBeenCalledExactlyOnceWith(original, 0, 0);
  expect(context.clip.mock.invocationCallOrder[0]).toBeLessThan(
    context.drawImage.mock.invocationCallOrder[0],
  );
  expect(context.globalCompositeOperation).toBe("copy");
  expect(context.globalAlpha).toBe(1);
  expect(context.restore).toHaveBeenCalledTimes(2);
  expect(hitAnnotation([eraser], { x: 5, y: 3 }, undefined, 0)).toBe(0);
  expect(hitAnnotation([eraser], { x: 2, y: 1 }, undefined, 0)).toBeNull();

  drawAnnotation(canvas, { ...eraser, end: eraser.start });
  expect(context.drawImage).toHaveBeenCalledOnce();
});

it("hits the magnification ellipse, falls through its corners, and preserves zoom when dragging", () => {
  const magnify: Annotation = {
    ...rectangle,
    tool: "magnify",
    magnification: 4,
  };
  expect(annotationBounds(magnify)).toEqual({
    x: 2,
    y: 1,
    width: 6,
    height: 4,
  });
  expect(hitAnnotation([rectangle, magnify], { x: 5, y: 3 })).toBe(1);
  expect(hitAnnotation([rectangle, magnify], { x: 2, y: 3 })).toBe(1);
  expect(hitAnnotation([rectangle, magnify], { x: 2, y: 1 })).toBe(0);
  expect(hitAnnotation([magnify], { x: 1.99, y: 3 })).toBeNull();
  expect(
    hitAnnotation([{ ...magnify, end: magnify.start }], magnify.start),
  ).toBeNull();
  expect(moveAnnotation(magnify, { x: 200, y: -200 }, 16, 12)).toEqual({
    ...magnify,
    start: { x: 10, y: 0 },
    end: { x: 16, y: 4 },
  });
});

it.each([
  [undefined, 7.5, 6.25, 12, 6],
  [3, 9.5, 7.25, 8, 4],
  [4, 10.5, 7.75, 6, 3],
] as const)(
  "draws the %s magnifier from a centered composited crop with exact source geometry",
  (magnification, sourceX, sourceY, sourceWidth, sourceHeight) => {
    const surface = { width: 36, height: 28 };
    const context = {
      canvas: surface,
      save: vi.fn(),
      restore: vi.fn(),
      beginPath: vi.fn(),
      ellipse: vi.fn(),
      clip: vi.fn(),
      imageSmoothingEnabled: true,
      globalCompositeOperation: "source-over",
      globalAlpha: 0.4,
      drawImage: vi.fn(() => {
        expect(context.imageSmoothingEnabled).toBe(false);
        expect(context.globalCompositeOperation).toBe("copy");
        expect(context.globalAlpha).toBe(1);
      }),
    };
    const canvas = context as unknown as CanvasRenderingContext2D;
    const lens: Annotation = {
      ...rectangle,
      tool: "magnify",
      start: { x: 25.5, y: 15.25 },
      end: { x: 1.5, y: 3.25 },
      magnification,
    };
    drawAnnotation(canvas, { ...lens, end: { ...lens.end, x: lens.start.x } });
    expect(context.drawImage).not.toHaveBeenCalled();
    drawAnnotation(canvas, lens);
    expect(context.ellipse).toHaveBeenCalledExactlyOnceWith(
      13.5,
      9.25,
      12,
      6,
      0,
      0,
      Math.PI * 2,
    );
    expect(context.drawImage).toHaveBeenCalledExactlyOnceWith(
      surface,
      sourceX,
      sourceY,
      sourceWidth,
      sourceHeight,
      1.5,
      3.25,
      24,
      12,
    );
    expect(context.clip.mock.invocationCallOrder[0]).toBeLessThan(
      context.drawImage.mock.invocationCallOrder[0],
    );
    expect(context.restore).toHaveBeenCalledOnce();
  },
);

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

it("bounds object count and keeps undo/redo for moves and edits without raster copies", () => {
  const first = addAnnotation(EMPTY_HISTORY, rectangle);
  const second = addAnnotation(first, { ...rectangle, tool: "ellipse" });
  const edited = changeAnnotations(second, [
    { ...rectangle, text: "edited" },
    currentAnnotations(second)[1],
  ]);
  expect(
    currentAnnotations({ ...edited, position: edited.position - 1 })[0].text,
  ).toBe("test");
  expect(currentAnnotations(edited)[0].text).toBe("edited");
  const replaced = addAnnotation(
    { ...edited, position: 1 },
    { ...rectangle, tool: "arrow" },
  );
  expect(
    currentAnnotations(replaced).map((operation) => operation.tool),
  ).toEqual(["rectangle", "arrow"]);
  expect(currentAnnotations(first)).toHaveLength(1);
  expect(() =>
    addAnnotation(
      { snapshots: [Array(MAX_ANNOTATIONS).fill(rectangle)], position: 0 },
      rectangle,
    ),
  ).toThrow("100");
  let history = first;
  for (let index = 0; index < 120; index++)
    history = changeAnnotations(history, [
      { ...rectangle, text: String(index) },
    ]);
  expect(history.snapshots).toHaveLength(101);
});

it("hits the frontmost object, matches arrow segments, and clamps movement to source bounds", () => {
  const text = {
    ...rectangle,
    tool: "text" as const,
    start: { x: 10, y: 10 },
    end: { x: 10, y: 10 },
    text: "111",
    fontSize: 10,
  };
  expect(hitAnnotation([rectangle, text], { x: 12, y: 12 })).toBe(1);
  const arrow = {
    ...rectangle,
    tool: "arrow" as const,
    start: { x: 0, y: 0 },
    end: { x: 50, y: 50 },
  };
  expect(hitAnnotation([arrow], { x: 20, y: 21 })).toBe(0);
  expect(hitAnnotation([arrow], { x: 0, y: 50 })).toBeNull();
  expect(moveAnnotation(rectangle, { x: -100, y: 100 }, 20, 10)).toMatchObject({
    start: { x: 0, y: 6 },
    end: { x: 6, y: 10 },
  });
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
    "blur",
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

it("measures narrow text and preserves existing overflow on an untouched movement axis", () => {
  const annotation = {
    ...rectangle,
    tool: "text" as const,
    text: "iiiiiiiiii",
    fontSize: 24,
    start: { x: 30, y: 10 },
    end: { x: 30, y: 10 },
  };
  const context = {
    measureText: vi.fn(() => ({ width: 80 })),
  } as unknown as CanvasRenderingContext2D;
  expect(
    moveAnnotation(annotation, { x: 0, y: 5 }, 200, 100, context),
  ).toMatchObject({ start: { x: 30, y: 15 } });
  expect(context.font).toBe('24px "Arial"');
  vi.mocked(context.measureText).mockReturnValue({ width: 350 } as TextMetrics);
  expect(
    moveAnnotation(annotation, { x: 0, y: 5 }, 200, 100, context),
  ).toMatchObject({ start: { x: 30, y: 15 } });
  expect(
    moveAnnotation(annotation, { x: -20, y: 0 }, 200, 100, context),
  ).toMatchObject({ start: { x: 10, y: 10 } });
  expect(
    moveAnnotation(annotation, { x: 20, y: 0 }, 200, 100, context),
  ).toMatchObject({ start: { x: 30, y: 10 } });
});

it("keeps a slanted step glyph inside the image when moved to an edge", () => {
  const context = {
    textAlign: "start",
    measureText: () => ({
      width: 10,
      actualBoundingBoxLeft: 5,
      actualBoundingBoxRight: 8,
    }),
  } as unknown as CanvasRenderingContext2D;
  const step: Annotation = {
    ...rectangle,
    tool: "step",
    start: { x: 20, y: 20 },
    end: { x: 20, y: 20 },
    text: "",
    fontStyle: "italic",
    stepNumber: 1,
    stepStyle: "uppercase",
  };

  expect(
    moveAnnotation(step, { x: 100, y: 0 }, 100, 80, context),
  ).toMatchObject({
    start: { x: 92, y: 20 },
  });
  expect(
    moveAnnotation(step, { x: -100, y: 0 }, 100, 80, context),
  ).toMatchObject({
    start: { x: 5, y: 20 },
  });
  expect(context.textAlign).toBe("start");
});

it.each([
  ["uppercase", ["A", "Z", "AA", "AAA"]],
  ["lowercase", ["a", "z", "aa", "aaa"]],
] as const)(
  "draws %s step labels past the first alphabet",
  (stepStyle, labels) => {
    const context = {
      canvas: { width: 20, height: 10 },
      save: vi.fn(),
      restore: vi.fn(),
      fillText: vi.fn(),
    };
    for (const stepNumber of [1, 26, 27, 703])
      drawAnnotation(context as unknown as CanvasRenderingContext2D, {
        ...rectangle,
        tool: "step",
        text: "",
        stepStyle,
        stepNumber,
      });
    expect(context.fillText.mock.calls.map(([label]) => label)).toEqual(labels);
  },
);

it("moves a step by its number and places its description on the available side", () => {
  const context = {
    canvas: { width: 100, height: 80 },
    textAlign: "start",
    measureText: (label: string) => ({ width: label.length * 10 }),
    save: vi.fn(),
    restore: vi.fn(),
    fillText: vi.fn(),
    beginPath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    stroke: vi.fn(),
  } as unknown as CanvasRenderingContext2D;
  const step: Annotation = {
    ...rectangle,
    tool: "step",
    fontSize: 20,
    start: { x: 20, y: 20 },
    end: { x: 20, y: 20 },
    text: "确认",
    stepNumber: 1,
    stepStyle: "arabic",
  };
  const moved = moveAnnotation(step, { x: 100, y: 0 }, 100, 80, context);
  expect(moved.start).toEqual({ x: 95, y: 20 });
  expect(hitAnnotation([moved], { x: 75, y: 20 }, context)).toBe(0);
  drawAnnotation(context, moved);
  expect(context.fillText).toHaveBeenCalledWith("1", 95, 20);
  expect(context.fillText).toHaveBeenCalledWith("确认", 80, 20, 20);
  expect(context.moveTo).toHaveBeenCalledWith(88, 20);
  expect(context.lineTo).toHaveBeenCalledWith(82, 20);

  const movedBack = moveAnnotation(moved, { x: -100, y: 0 }, 100, 80, context);
  expect(movedBack.start).toEqual({ x: 5, y: 20 });
  expect(hitAnnotation([movedBack], { x: 30, y: 20 }, context)).toBe(0);
  drawAnnotation(context, movedBack);
  expect(context.fillText).toHaveBeenCalledWith("确认", 20, 20, 20);
  expect(context.moveTo).toHaveBeenCalledWith(12, 20);
  expect(context.lineTo).toHaveBeenCalledWith(18, 20);
});

it("blurs pixels in linear passes with alpha-aware color and bounded scratch memory", () => {
  const pixels = new Uint8ClampedArray([
    0, 0, 0, 255, 255, 255, 255, 255, 0, 0, 0, 255,
  ]);
  blurPixels(pixels, 3, 1, 1);
  expect([...pixels]).toEqual([
    128, 128, 128, 255, 85, 85, 85, 255, 128, 128, 128, 255,
  ]);
  const transparent = new Uint8ClampedArray([255, 0, 0, 0, 0, 0, 255, 255]);
  blurPixels(transparent, 2, 1, 1);
  expect([...transparent]).toEqual([0, 0, 255, 128, 0, 0, 255, 128]);
  expect(() => blurPixels(pixels, 0, 1, 1)).toThrow("无效");
});

it("draws and selects a diagonal line without an arrowhead", () => {
  const context = {
    canvas: { width: 10, height: 10 },
    save: vi.fn(),
    restore: vi.fn(),
    beginPath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    stroke: vi.fn(),
    fill: vi.fn(),
  };
  const line = {
    ...rectangle,
    tool: "line" as const,
    start: { x: 0, y: 0 },
    end: { x: 10, y: 10 },
    lineWidth: 1,
  };
  drawAnnotation(context as unknown as CanvasRenderingContext2D, line);
  expect(context.stroke).toHaveBeenCalledOnce();
  expect(context.fill).not.toHaveBeenCalled();
  expect(hitAnnotation([line], { x: 5, y: 5 }, undefined, 1)).toBe(0);
  expect(hitAnnotation([line], { x: 0, y: 9 }, undefined, 1)).toBeNull();
});

it.each(["line", "arrow", "rectangle", "ellipse"] as const)(
  "applies dashes only to the %s stroke and keeps legacy drawing solid",
  (tool) => {
    const context = {
      canvas: { width: 20, height: 10 },
      save: vi.fn(),
      restore: vi.fn(),
      setLineDash: vi.fn(),
      strokeRect: vi.fn(),
      beginPath: vi.fn(),
      ellipse: vi.fn(),
      moveTo: vi.fn(),
      lineTo: vi.fn(),
      stroke: vi.fn(),
      closePath: vi.fn(),
      fill: vi.fn(),
    };
    const surface = context as unknown as CanvasRenderingContext2D;
    drawAnnotation(surface, { ...rectangle, tool });
    expect(context.setLineDash).not.toHaveBeenCalled();
    drawAnnotation(surface, { ...rectangle, tool, lineStyle: "dashed" });
    expect(context.setLineDash).toHaveBeenCalledExactlyOnceWith([12, 9]);
    const stroke = tool === "rectangle" ? context.strokeRect : context.stroke;
    const dashOrder = context.setLineDash.mock.invocationCallOrder[0];
    expect(dashOrder).toBeGreaterThan(context.save.mock.invocationCallOrder[1]);
    expect(dashOrder).toBeLessThan(stroke.mock.invocationCallOrder[1]);
    expect(stroke.mock.invocationCallOrder[1]).toBeLessThan(
      context.restore.mock.invocationCallOrder[1],
    );
    expect(context.fill).toHaveBeenCalledTimes(tool === "arrow" ? 2 : 0);
  },
);

const dottedStrokes = (["pencil", "polyline", "line"] as const).flatMap(
  (tool) => [1, 2, 3, 8].map((width) => ({ tool, width })),
);

it.each(dottedStrokes)(
  "strokes the dotted $tool path at width $width with rounded dots and restores the canvas state",
  ({ tool, width: lineWidth }) => {
    const context = {
      canvas: { width: 20, height: 10 },
      lineCap: "butt",
      save: vi.fn(),
      restore: vi.fn(),
      setLineDash: vi.fn(),
      beginPath: vi.fn(),
      moveTo: vi.fn(),
      lineTo: vi.fn(),
      stroke: vi.fn(),
    };
    const middle = { x: 4, y: 3 };
    drawAnnotation(context as unknown as CanvasRenderingContext2D, {
      ...rectangle,
      tool,
      lineWidth,
      lineStyle: "dotted",
      ...(tool !== "line" && {
        points: [rectangle.start, middle, rectangle.end],
      }),
    });
    expect(context.lineCap).toBe("round");
    const gap = lineWidth === 1 ? 3 : 2 * lineWidth;
    expect(context.setLineDash).toHaveBeenCalledExactlyOnceWith([
      0.02 * lineWidth,
      gap,
    ]);
    expect(context.moveTo).toHaveBeenCalledExactlyOnceWith(2, 1);
    expect(context.lineTo.mock.calls).toEqual(
      tool === "line"
        ? [[8, 5]]
        : [
            [4, 3],
            [8, 5],
          ],
    );
    expect(context.stroke).toHaveBeenCalledOnce();
    expect(context.restore).toHaveBeenCalledOnce();
    expect(context.stroke.mock.invocationCallOrder[0]).toBeLessThan(
      context.restore.mock.invocationCallOrder[0],
    );
  },
);

it("masks both redaction effects to an ellipse and never paints an outline into output", () => {
  for (const tool of ["mosaic", "blur"] as const) {
    const original = new Uint8ClampedArray(8 * 6 * 4);
    for (let i = 0; i < original.length; i += 4)
      original.set([i % 251, 100, 200, 255], i);
    let output: Uint8ClampedArray;
    const context = {
      canvas: { width: 20, height: 20 },
      getImageData: vi.fn(() => ({ data: new Uint8ClampedArray(original) })),
      putImageData: vi.fn((region: { data: Uint8ClampedArray }) => {
        output = region.data;
      }),
      stroke: vi.fn(),
      strokeRect: vi.fn(),
    };
    const annotation = {
      ...rectangle,
      tool,
      maskShape: "ellipse" as const,
      start: { x: 10, y: 8 },
      end: { x: 2, y: 2 },
    };
    drawAnnotation(context as unknown as CanvasRenderingContext2D, annotation);
    expect(context.getImageData).toHaveBeenCalledWith(2, 2, 8, 6);
    expect(output!.slice(0, 4)).toEqual(original.slice(0, 4));
    const middle = (3 * 8 + 4) * 4;
    expect(output!.slice(middle, middle + 4)).not.toEqual(
      original.slice(middle, middle + 4),
    );
    const first = output!.slice();
    drawAnnotation(context as unknown as CanvasRenderingContext2D, {
      ...annotation,
      color: "#00ff00",
      lineWidth: 64,
    });
    expect(output!).toEqual(first);
    expect(context.stroke).not.toHaveBeenCalled();
    expect(context.strokeRect).not.toHaveBeenCalled();
  }
});
