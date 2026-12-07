// @vitest-environment jsdom
import { act, createElement, createRef } from "react";
import { createRoot } from "react-dom/client";
import { createPortal } from "react-dom";
import { IconButton } from "./IconButton";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { AnnotationEditor, type AnnotationHandle } from "./AnnotationEditor";
import {
  currentAnnotations,
  DEFAULT_ANNOTATION_PREFERENCES,
  MAX_ANNOTATIONS,
  MAX_STEP_NUMBER,
  type Annotation,
  type AnnotationPreferencePatch,
  type AnnotationPreferences,
} from "./annotation";

const native = vi.hoisted(() => ({
  invoke: vi.fn().mockResolvedValue(undefined),
}));
vi.mock("@tauri-apps/api/core", () => native);

const rectangle: Annotation = {
  tool: "rectangle",
  start: { x: 10, y: 10 },
  end: { x: 60, y: 40 },
  color: "#ff0000",
  lineWidth: 3,
  fontFamily: "Arial",
  fontSize: 20,
  text: "",
  blockSize: 12,
};
let host: HTMLDivElement;
let controls: HTMLDivElement;
let settings: HTMLDivElement;
let root: ReturnType<typeof createRoot>;
let editor: ReturnType<typeof createRef<AnnotationHandle>>;
let context: Record<string, unknown>;
let frames: Map<number, FrameRequestCallback>;
let original: HTMLImageElement;
let frame: number;
const button = (label: string) =>
  document.querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!;
const flushFrame = () =>
  act(async () => {
    const pending = [...frames.values()];
    frames.clear();
    for (const callback of pending) callback(0);
  });
const pointer = (
  type: string,
  x: number,
  y: number,
  pointerId = 1,
  shiftKey = false,
) =>
  act(async () => {
    host.querySelector("canvas")!.dispatchEvent(
      new PointerEvent(type, {
        button: 0,
        bubbles: true,
        clientX: x,
        clientY: y,
        pointerId,
        shiftKey,
      }),
    );
  });
const text = (value: string) =>
  act(async () => {
    const input = host.querySelector("textarea")!;
    Object.getOwnPropertyDescriptor(
      HTMLTextAreaElement.prototype,
      "value",
    )!.set!.call(input, value);
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
const confirmText = () =>
  act(async () =>
    host.querySelector("textarea")!.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Enter",
        ctrlKey: true,
        bubbles: true,
      }),
    ),
  );
const setStepSize = (value: string) =>
  act(async () => {
    const input = settings.querySelector<HTMLInputElement>(
      '[aria-label="步骤标记大小"]',
    )!;
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(input, value);
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
const stepFontStyle = () =>
  settings.querySelector<HTMLSelectElement>('[aria-label="步骤标记字形"]')!;
const setStepFontStyle = (value: string) =>
  act(async () => {
    const select = stepFontStyle();
    select.value = value;
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
const stepSeries = () =>
  settings.querySelector<HTMLSelectElement>('[aria-label="步骤编号序列"]')!;
const createStepSeries = () =>
  settings.querySelector<HTMLButtonElement>(
    "[data-annotation-step-series] button",
  )!;
const setStepSeries = (id: number) =>
  act(async () => {
    const select = stepSeries();
    select.focus();
    select.value = String(id);
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
const placeStep = async (x: number, y = 40) => {
  await pointer("pointerdown", x, y);
  await pointer("pointerup", x, y);
};
const stepNumberInput = (label: "起始编号" | "当前步骤编号") =>
  settings.querySelector<HTMLInputElement>(`[aria-label="${label}"]`);
const writeStepNumber = (input: HTMLInputElement, value: string) =>
  act(async () => {
    input.focus();
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(input, value);
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
async function stepKey(
  key: string,
  options?: KeyboardEventInit,
  target?: Element,
) {
  const event = new KeyboardEvent("keydown", {
    key,
    bubbles: true,
    cancelable: true,
    ...options,
  });
  await act(async () => {
    (target ?? host.querySelector("canvas")!).dispatchEvent(event);
  });
  return event.defaultPrevented;
}
const render = async (
  operations: Annotation[] = [],
  options: {
    open?: boolean;
    busy?: boolean;
    height?: number;
    onRequestOpen?: () => Promise<void>;
    preferences?: AnnotationPreferences;
    onPreferencesChange?: (update: AnnotationPreferencePatch) => void;
  } = {},
) => {
  const height = options.height ?? 100;
  await act(async () =>
    root.render(
      createElement(AnnotationEditor, {
        ref: editor,
        image: { imageId: "1", width: 200, height, pngBase64: "original" },
        source: { current: original },
        controls,
        settingsControls: settings,
        initialDocument: { operations },
        open: options.open ?? true,
        onRequestOpen: options.onRequestOpen,
        preferences: options.preferences,
        onPreferencesChange: options.onPreferencesChange,
        busy: options.busy ?? false,
      }),
    ),
  );
  vi.spyOn(
    host.querySelector("canvas")!,
    "getBoundingClientRect",
  ).mockReturnValue({
    x: 0,
    y: 0,
    left: 0,
    top: 0,
    right: 200,
    bottom: height,
    width: 200,
    height,
    toJSON: () => ({}),
  });
  await flushFrame();
};
beforeEach(() => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    configurable: true,
    value: true,
  });
  native.invoke.mockClear();
  frame = 0;
  frames = new Map();
  vi.stubGlobal("requestAnimationFrame", (callback: FrameRequestCallback) => {
    frames.set(++frame, callback);
    return frame;
  });
  vi.stubGlobal("cancelAnimationFrame", (id: number) => frames.delete(id));
  host = document.createElement("div");
  controls = document.createElement("div");
  settings = document.createElement("div");
  document.body.append(host, controls, settings);
  root = createRoot(host);
  editor = createRef<AnnotationHandle>();
  original = document.createElement("img");
  Object.defineProperties(original, {
    naturalWidth: { value: 200 },
    naturalHeight: { value: 100 },
    decode: { value: vi.fn().mockResolvedValue(undefined) },
  });
  context = {
    canvas: undefined,
    clearRect: vi.fn(),
    drawImage: vi.fn(),
    save: vi.fn(),
    restore: vi.fn(),
    translate: vi.fn(),
    rotate: vi.fn(),
    setLineDash: vi.fn(),
    fillText: vi.fn(),
    strokeText: vi.fn(),
    fillRect: vi.fn(),
    strokeRect: vi.fn(),
    rect: vi.fn(),
    beginPath: vi.fn(),
    ellipse: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    closePath: vi.fn(),
    arc: vi.fn(),
    clip: vi.fn(),
    fill: vi.fn(),
    stroke: vi.fn(),
    measureText: vi.fn((value: string) => ({ width: value.length * 10 })),
  };
  vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockImplementation(
    function (this: HTMLCanvasElement) {
      context.canvas = this;
      return context as unknown as CanvasRenderingContext2D;
    },
  );
  vi.spyOn(HTMLCanvasElement.prototype, "toBlob").mockImplementation(
    (callback) => callback(new Blob(["png"], { type: "image/png" })),
  );
});

it("keeps pencil and eraser strokes editable and exports the same vectors at source resolution", async () => {
  await render([rectangle], {
    preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, lineStyle: "dotted" },
  });
  await act(async () => button("铅笔").click());
  expect(
    settings.querySelector<HTMLSelectElement>('[aria-label="标注线型"]')?.value,
  ).toBe("dotted");
  await pointer("pointerdown", 20, 20);
  await pointer("pointermove", 80, 40);
  await pointer("pointermove", 60, 65);
  await pointer("pointerup", 20, 22);
  await act(async () => button("荧光笔").click());
  expect(settings.querySelector('[aria-label="标注线型"]')).toBeNull();
  await pointer("pointerdown", 110, 20);
  await pointer("pointerup", 110, 20);
  await act(async () => button("橡皮擦").click());
  expect(settings.querySelector('[aria-label="标注颜色"]')).toBeNull();
  expect(settings.querySelector('[aria-label="橡皮擦宽度"]')).not.toBeNull();
  await pointer("pointerdown", 40, 15);
  await pointer("pointermove", 40, 45);
  await pointer("pointerup", 40, 45);
  await flushFrame();
  expect(context.clip).toHaveBeenCalled();
  expect(context.arc).toHaveBeenCalledWith(110, 20, 9, 0, Math.PI * 2);
  const current = () => currentAnnotations(editor.current!.history());
  expect(current().map(({ tool }) => tool)).toEqual([
    "rectangle",
    "pencil",
    "highlighter",
    "eraser",
  ]);
  expect(current()[1].points).toEqual([
    { x: 20, y: 20 },
    { x: 80, y: 40 },
    { x: 60, y: 65 },
    { x: 20, y: 22 },
  ]);
  expect(current().map(({ lineStyle }) => lineStyle)).toEqual([
    undefined,
    "dotted",
    undefined,
    undefined,
  ]);
  await act(async () =>
    host.querySelector("canvas")!.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "z",
        bubbles: true,
        ctrlKey: true,
      }),
    ),
  );
  expect(current().at(-1)?.tool).toBe("highlighter");
  await act(async () =>
    host.querySelector("canvas")!.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "z",
        bubbles: true,
        metaKey: true,
        shiftKey: true,
      }),
    ),
  );
  expect(current().at(-1)?.tool).toBe("eraser");
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: current() },
  });
});

it("drags, moves and reselects shaped brushes while keeping freehand separate", async () => {
  const onPreferencesChange = vi.fn();
  await render([], { onPreferencesChange });
  const shape = () =>
    settings.querySelector<HTMLSelectElement>('[aria-label="笔刷形状"]')!;
  const choose = (value: string) =>
    act(async () => {
      const select = shape();
      select.value = value;
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
  const drag = async (
    x: number,
    y: number,
    endX: number,
    endY: number,
    shiftKey = false,
  ) => {
    await pointer("pointerdown", x, y);
    await pointer("pointermove", endX, endY, 1, shiftKey);
    await pointer("pointerup", endX, endY, 1, shiftKey);
  };
  const current = () => currentAnnotations(editor.current!.history());
  await act(async () => button("荧光笔").click());
  expect(shape().value).toBe("freehand");
  onPreferencesChange.mockClear();
  await choose("rectangle");
  expect(onPreferencesChange).not.toHaveBeenCalled();
  expect(settings.querySelector('[aria-label="标注线宽"]')).toBeNull();
  await drag(20, 15, 70, 50);
  await drag(75, 60, 90, 60);
  expect(current()).toMatchObject([
    {
      tool: "highlighter",
      maskShape: "rectangle",
      start: { x: 20, y: 15 },
      end: { x: 70, y: 50 },
    },
  ]);
  expect(current()[0]).not.toHaveProperty("points");

  await act(async () => button("橡皮擦").click());
  expect(shape().value).toBe("freehand");
  await choose("ellipse");
  await drag(180, 30, 130, 5, true);
  const originalEraser = current()[1];
  expect(originalEraser).toMatchObject({
    tool: "eraser",
    maskShape: "ellipse",
    start: { x: 180, y: 30 },
    end: { x: 150, y: 0 },
  });
  expect(originalEraser).not.toHaveProperty("points");

  await act(async () => button("移动与选择").click());
  await drag(165, 15, 170, 20);
  expect(current()[1]).toEqual({
    ...originalEraser,
    start: { x: 185, y: 35 },
    end: { x: 155, y: 5 },
  });
  await act(async () => button("撤销标注").click());
  expect(current()[1]).toEqual(originalEraser);
  await act(async () => button("重做标注").click());
  await pointer("dblclick", 170, 20);
  expect(button("橡皮擦").getAttribute("aria-pressed")).toBe("true");
  expect(shape().value).toBe("ellipse");
  const beforeModeChange = current();
  await choose("freehand");
  expect(current()).toBe(beforeModeChange);
  expect(settings.querySelector('[aria-label="橡皮擦宽度"]')).not.toBeNull();
  await drag(90, 40, 110, 60);
  expect(current()[2]).toMatchObject({
    tool: "eraser",
    points: [
      { x: 90, y: 40 },
      { x: 110, y: 60 },
    ],
  });
  expect(current()[2]).not.toHaveProperty("maskShape");
  await act(async () => button("荧光笔").click());
  expect(shape().value).toBe("rectangle");
  await drag(10, 85, 30, 85, true);
  await drag(190, 65, 190, 89, true);
  await drag(10, 85, 10, 85, true);
  expect(current().slice(3)).toMatchObject([
    { start: { x: 10, y: 85 }, end: { x: 30, y: 65 } },
    { start: { x: 190, y: 65 }, end: { x: 166, y: 89 } },
  ]);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: current() },
  });
});

it("draws and edits movable magnification lenses while keeping the factor local", async () => {
  const onPreferencesChange = vi.fn();
  await render([], { onPreferencesChange });
  const factor = () =>
    settings.querySelector<HTMLSelectElement>('[aria-label="放大倍数"]')!;
  const chooseFactor = (value: string) =>
    act(async () => {
      const select = factor();
      select.value = value;
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
  const drag = async (
    x: number,
    y: number,
    endX: number,
    endY: number,
    shift = false,
  ) => {
    await pointer("pointerdown", x, y);
    await pointer("pointermove", endX, endY, 1, shift);
    await pointer("pointerup", endX, endY, 1, shift);
  };
  const operations = () => currentAnnotations(editor.current!.history());

  await act(async () => button("局部放大").click());
  expect(factor().value).toBe("2");
  expect(onPreferencesChange).toHaveBeenCalledExactlyOnceWith({
    shape: "magnify",
  });
  onPreferencesChange.mockClear();
  await chooseFactor("3");
  expect(onPreferencesChange).not.toHaveBeenCalled();

  await drag(10, 10, 50, 10);
  await pointer("pointerdown", 45, 45);
  await pointer("pointermove", 60, 65);
  await pointer("pointercancel", 60, 65);
  await pointer("pointerup", 60, 65);
  expect(operations()).toHaveLength(0);
  await drag(45, 85, 71, 85, true);
  expect(operations()).toMatchObject([
    {
      tool: "magnify",
      magnification: 3,
      start: { x: 45, y: 85 },
      end: { x: 71, y: 59 },
    },
  ]);
  expect(operations()[0]).not.toHaveProperty("points");
  expect(operations()[0]).not.toHaveProperty("maskShape");

  await act(async () => button("移动与选择").click());
  await drag(58, 72, 68, 77);
  await drag(68, 77, 70, 73);
  expect(operations()[0]).toMatchObject({
    magnification: 3,
    start: { x: 57, y: 86 },
    end: { x: 83, y: 60 },
  });
  await pointer("dblclick", 70, 73);
  expect(factor().value).toBe("3");
  await chooseFactor("4");
  expect(operations()[0].magnification).toBe(4);
  expect(onPreferencesChange).not.toHaveBeenCalled();
  await act(async () => button("撤销标注").click());
  expect(operations()[0].magnification).toBe(3);
  await act(async () => button("重做标注").click());
  expect(operations()[0].magnification).toBe(4);

  await pointer("dblclick", 70, 73);
  expect(factor().value).toBe("4");
  const edited = operations();
  await act(async () => button("椭圆").click());
  expect(operations()).toBe(edited);
  expect(factor()).toBeNull();
  await drag(105, 30, 125, 50);
  expect(operations()[1].tool).toBe("ellipse");
  expect(operations()[1]).not.toHaveProperty("magnification");

  await act(async () => button("局部放大").click());
  expect(factor().value).toBe("4");
  await drag(136, 20, 151, 43);
  expect(operations()[2]).toMatchObject({
    tool: "magnify",
    magnification: 4,
    end: { x: 151, y: 43 },
  });
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: operations() },
  });
});

it("creates and exports a reverse arrow without swapping the stored drag endpoints", async () => {
  const onPreferencesChange = vi.fn();
  await render([], { onPreferencesChange });
  const reverse = button("反向箭头");
  await act(async () => reverse.click());
  expect(reverse.getAttribute("aria-pressed")).toBe("true");
  expect(onPreferencesChange).toHaveBeenCalledExactlyOnceWith({
    shape: "reverseArrow",
  });
  await pointer("pointerdown", 20, 15);
  await pointer("pointerup", 65, 35);
  const operations = currentAnnotations(editor.current!.history());
  expect(operations).toMatchObject([
    { tool: "reverseArrow", start: { x: 20, y: 15 }, end: { x: 65, y: 35 } },
  ]);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations },
  });
});

it("commits only clicked polyline vertices, supports cancellation, and flushes pending geometry for output", async () => {
  await render();
  await act(async () => button("折线").click());
  expect(button("标注使用提示").getAttribute("aria-description")).toBe(
    "点击添加折点，按 Enter 或右键完成",
  );
  const click = async (x: number, y: number) => {
    await pointer("pointerdown", x, y);
    await pointer("pointerup", x, y);
  };
  const press = (key: string) =>
    act(async () => {
      host
        .querySelector("canvas")!
        .dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true }));
    });
  const current = () => currentAnnotations(editor.current!.history());
  await click(15, 15);
  await click(70, 15);
  await press("Escape");
  expect(current()).toHaveLength(0);
  await click(30, 20);
  await click(90, 20);
  await pointer("pointermove", 130, 40);
  await press("Enter");
  expect(current()[0].points).toEqual([
    { x: 30, y: 20 },
    { x: 90, y: 20 },
  ]);
  await click(20, 60);
  await click(60, 90);
  await act(async () => editor.current!.flush());
  expect(current()[1].points).toEqual([
    { x: 20, y: 60 },
    { x: 60, y: 90 },
  ]);
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: current() },
  });
});
afterEach(async () => {
  await act(async () => root.unmount());
  host.remove();
  controls.remove();
  settings.remove();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

it("flattens icon tools and types on the image while exporting source pixels with editable vectors", async () => {
  await render();
  expect(controls.querySelector("textarea")).toBeNull();
  expect(button("文字").querySelector("svg")).not.toBeNull();
  expect(button("方框")).not.toBeNull();
  expect(host.querySelector("canvas")!.hidden).toBe(true);
  expect(native.invoke).not.toHaveBeenCalled();
  await act(async () => button("文字").click());
  expect(settings.querySelector('[aria-label="标注字号"]')).not.toBeNull();
  await pointer("pointerdown", 20, 15);
  expect(host.querySelector("foreignObject")).not.toBeNull();
  await text("111");
  await confirmText();
  await flushFrame();
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: {
      operations: [
        expect.objectContaining({
          tool: "text",
          text: "111",
          start: { x: 20, y: 15 },
        }),
      ],
    },
  });
  expect(context.drawImage).toHaveBeenLastCalledWith(original, 0, 0);
  expect([
    host.querySelector("canvas")!.width,
    host.querySelector("canvas")!.height,
  ]).toEqual([200, 100]);
});

it("moves existing shapes, changes their parameters on double click, and undoes object edits", async () => {
  await render([rectangle]);
  await pointer("pointerdown", 20, 20);
  await pointer("pointermove", 40, 30);
  await pointer("pointerup", 40, 30);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [
          expect.objectContaining({
            start: { x: 30, y: 20 },
            end: { x: 80, y: 50 },
          }),
        ],
      },
    }),
  );
  await pointer("dblclick", 40, 30);
  expect(button("方框").getAttribute("aria-pressed")).toBe("true");
  await act(async () => button("撤销标注").click());
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({ document: { operations: [rectangle] } }),
  );
});

it("rotates selected shapes and clears their angle in the same edit when converting to an arrow", async () => {
  const onPreferencesChange = vi.fn();
  await render([rectangle], { onPreferencesChange });
  const angle = () =>
    settings.querySelector<HTMLInputElement>('[aria-label="旋转角度"]')!;
  const operations = () => currentAnnotations(editor.current!.history());
  const outline = () => host.querySelector(".annotation-overlay rect")!;
  const setAngle = (value: string) =>
    act(async () => {
      const input = angle();
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(input, value);
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });

  expect(angle()).toBeNull();
  await pointer("dblclick", 20, 20);
  expect(angle().value).toBe("0");
  await setAngle("90");
  expect(operations()[0]).toEqual({ ...rectangle, rotation: 90 });
  expect(outline().getAttribute("transform")).toBe("rotate(90 35 25)");
  expect(outline().getAttribute("width")).toBe("54");
  expect(onPreferencesChange).not.toHaveBeenCalled();

  await act(async () => button("圆角矩形").click());
  expect(operations()[0]).toMatchObject({
    tool: "roundedRectangle",
    rotation: 90,
  });
  expect(angle().value).toBe("90");
  await act(async () => button("椭圆").click());
  expect(operations()[0]).toMatchObject({ tool: "ellipse", rotation: 90 });
  expect(angle().value).toBe("90");

  await act(async () => button("移动与选择").click());
  await pointer("pointerdown", 35, 47);
  await pointer("pointermove", 47, 52);
  await pointer("pointerup", 47, 52);
  expect(operations()[0]).toMatchObject({
    start: { x: 22, y: 15 },
    end: { x: 72, y: 45 },
    rotation: 90,
  });
  await pointer("pointerdown", 47, 52);
  await pointer("pointermove", 1, 52);
  await pointer("pointerup", 1, 52);
  const moved = operations()[0];
  expect(moved).toMatchObject({
    tool: "ellipse",
    start: { x: 0, y: 15 },
    end: { x: 50, y: 45 },
    rotation: 90,
  });
  await pointer("dblclick", 25, 52);
  expect(angle().value).toBe("90");
  expect(outline().getAttribute("transform")).toBe("rotate(90 25 30)");

  const beforeConversion = editor.current!.history().position;
  await act(async () => button("箭头").click());
  expect(editor.current!.history().position).toBe(beforeConversion + 1);
  expect(operations()[0].tool).toBe("arrow");
  expect(operations()[0]).not.toHaveProperty("rotation");
  expect(angle()).toBeNull();
  expect(outline().hasAttribute("transform")).toBe(false);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: operations() },
  });

  await act(async () => button("撤销标注").click());
  expect(operations()[0]).toEqual(moved);
  await act(async () => editor.current!.flush());
  expect(context.translate).toHaveBeenCalledWith(25, 30);
  expect(context.rotate).toHaveBeenCalledWith(Math.PI / 2);
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: [moved] },
  });

  await pointer("dblclick", 25, 52);
  expect(angle().value).toBe("90");
  await setAngle("0");
  expect(operations()[0]).not.toHaveProperty("rotation");
  expect(outline().hasAttribute("transform")).toBe(false);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: operations() },
  });
  expect(onPreferencesChange.mock.calls.map(([patch]) => patch)).toEqual([
    { shape: "roundedRectangle" },
    { shape: "ellipse" },
    { shape: "arrow" },
  ]);
});

it("uses the displayed shape style for new strokes without overwriting the saved default", async () => {
  const onPreferencesChange = vi.fn();
  const color = "#2266ff";
  await render([{ ...rectangle, color, lineWidth: 8 }], {
    onPreferencesChange,
  });
  await pointer("dblclick", 20, 20);
  const swatch = settings.querySelector<HTMLElement>(
    '[aria-label="标注颜色"] .annotation-color-swatch',
  )!;
  const expectedSwatch = document.createElement("span");
  expectedSwatch.style.backgroundColor = color;
  expect(swatch.style.backgroundColor).toBe(
    expectedSwatch.style.backgroundColor,
  );
  await pointer("pointerdown", 100, 50);
  await pointer("pointerup", 130, 80);
  expect(currentAnnotations(editor.current!.history())[1]).toMatchObject({
    color,
    lineWidth: 8,
  });
  expectedSwatch.style.backgroundColor =
    DEFAULT_ANNOTATION_PREFERENCES.shapeColor;
  expect(swatch.style.backgroundColor).toBe(
    expectedSwatch.style.backgroundColor,
  );
  expect(onPreferencesChange).not.toHaveBeenCalled();
});

it("retains sibling ink defaults and falls back to the legacy color after switching tools", async () => {
  const mark = { ...rectangle, color: "#2266ff" };
  const onPreferencesChange = vi.fn();
  await render([mark], {
    preferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      shapeColor: "#225544",
      shapeColors: { ellipse: "#111188" },
    },
    onPreferencesChange,
  });
  const swatch = () =>
    settings.querySelector<HTMLElement>(
      '[aria-label="标注颜色"] .annotation-color-swatch',
    )!.style.backgroundColor;
  await pointer("dblclick", 20, 20);
  expect(swatch()).toBe("rgb(34, 102, 255)");
  await act(async () => button("标注颜色").click());
  await act(async () => button("紫色").click());
  expect(onPreferencesChange).toHaveBeenCalledExactlyOnceWith({
    shapeColors: { rectangle: "#af52de" },
  });
  const operations = () => currentAnnotations(editor.current!.history());
  expect(operations()).toEqual([{ ...mark, color: "#af52de" }]);
  await act(async () => button("撤销标注").click());
  expect(operations()).toEqual([mark]);
  expect(swatch()).toBe("rgb(175, 82, 222)");

  for (const [label, expected] of [
    ["椭圆", "rgb(17, 17, 136)"],
    ["方框", "rgb(175, 82, 222)"],
    ["直线", "rgb(34, 85, 68)"],
  ]) {
    await act(async () => button(label).click());
    expect(swatch()).toBe(expected);
    expect(operations()).toEqual([mark]);
  }
  await pointer("pointerdown", 100, 50);
  await pointer("pointerup", 130, 80);
  expect(operations()[1]).toMatchObject({ tool: "line", color: "#225544" });
});

const penWidthSlot = (index: number, width: number) =>
  button(`画笔 ${index}，${width} 像素`);

it("edits width presets without changing the selected vector and applies a different preset through undo", async () => {
  const onPreferencesChange = vi.fn();
  await render([rectangle], {
    preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, penWidths: [3, 9] },
    onPreferencesChange,
  });
  await pointer("dblclick", 20, 20);
  const originalHistory = editor.current!.history();
  await act(async () => penWidthSlot(1, 3).click());
  expect(editor.current!.history()).toBe(originalHistory);
  expect(onPreferencesChange).not.toHaveBeenCalled();

  await act(async () => {
    const slot = penWidthSlot(1, 3);
    slot.focus();
    slot.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "ArrowUp",
        bubbles: true,
        cancelable: true,
      }),
    );
  });
  expect(document.activeElement).toBe(penWidthSlot(1, 4));
  await act(async () =>
    penWidthSlot(2, 9).dispatchEvent(
      new WheelEvent("wheel", { deltaY: -1, bubbles: true, cancelable: true }),
    ),
  );
  expect(onPreferencesChange.mock.calls.map(([patch]) => patch)).toEqual([
    { penWidths: [4, 9] },
    { penWidths: [4, 10] },
  ]);
  expect(editor.current!.history()).toBe(originalHistory);
  expect(currentAnnotations(originalHistory)).toEqual([rectangle]);

  await act(async () => penWidthSlot(2, 10).click());
  const updatedHistory = editor.current!.history();
  expect(updatedHistory.position).toBe(originalHistory.position + 1);
  expect(currentAnnotations(updatedHistory)).toEqual([
    { ...rectangle, lineWidth: 10 },
  ]);
  expect(onPreferencesChange).toHaveBeenLastCalledWith({ lineWidth: 10 });
  await act(async () => penWidthSlot(2, 10).click());
  expect(onPreferencesChange).toHaveBeenCalledTimes(3);
  expect(editor.current!.history()).toBe(updatedHistory);
  await act(async () => button("撤销标注").click());
  expect(currentAnnotations(editor.current!.history())).toEqual([rectangle]);
  expect(penWidthSlot(1, 4)).not.toBeNull();
  expect(penWidthSlot(2, 10)).not.toBeNull();
});

it("applies presets to a freehand highlighter without changing the shared default width", async () => {
  const onPreferencesChange = vi.fn();
  await render([], {
    preferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      lineWidth: 7,
      penWidths: [12, 24],
    },
    onPreferencesChange,
  });
  await act(async () => button("荧光笔").click());
  onPreferencesChange.mockClear();
  await act(async () => penWidthSlot(1, 12).click());
  expect(onPreferencesChange).not.toHaveBeenCalled();
  await pointer("pointerdown", 30, 20);
  await pointer("pointerup", 70, 20);
  expect(currentAnnotations(editor.current!.history())).toMatchObject([
    { tool: "highlighter", lineWidth: 12 },
  ]);
  await act(async () => button("直线").click());
  await pointer("pointerdown", 70, 40);
  await pointer("pointerup", 120, 80);
  expect(currentAnnotations(editor.current!.history())[1]).toMatchObject({
    tool: "line",
    lineWidth: 7,
  });
  expect(onPreferencesChange.mock.calls.map(([patch]) => patch)).toEqual([
    { shape: "line" },
  ]);
});

it("arms a new shape from the passive menu without changing an arrow selected for movement", async () => {
  const onPreferencesChange = vi.fn();
  await render([{ ...rectangle, tool: "arrow" }], { onPreferencesChange });
  await pointer("pointerdown", 20, 16);
  await pointer("pointerup", 40, 26);
  const moved = editor.current!.history();
  expect(currentAnnotations(moved)).toMatchObject([
    { tool: "arrow", start: { x: 30, y: 20 } },
  ]);
  await act(async () => button("方框").click());
  expect(editor.current!.history()).toBe(moved);
  expect(onPreferencesChange).toHaveBeenCalledExactlyOnceWith({
    shape: "rectangle",
  });
  await pointer("pointerdown", 100, 50);
  await pointer("pointerup", 130, 80);
  expect(
    currentAnnotations(editor.current!.history()).map(({ tool }) => tool),
  ).toEqual(["arrow", "rectangle"]);
});

it("reopens text at its original position and cancels a draft without closing the image", async () => {
  const annotation = {
    ...rectangle,
    tool: "text" as const,
    text: "old",
    end: rectangle.start,
  };
  await render([annotation]);
  await pointer("dblclick", 15, 15);
  expect(host.querySelector("textarea")!.value).toBe("old");
  await text("edited");
  await confirmText();
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: { operations: [expect.objectContaining({ text: "edited" })] },
    }),
  );
  await pointer("pointerdown", 150, 50);
  await text("draft");
  await act(async () =>
    host
      .querySelector("textarea")!
      .dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
      ),
  );
  expect(host.querySelector("textarea")).toBeNull();
  const calls = native.invoke.mock.calls.length;
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenCalledTimes(calls);
});

it("rejects a new shape at the object limit without leaving an unflushable draft", async () => {
  const objects = Array.from({ length: MAX_ANNOTATIONS }, () => ({
    ...rectangle,
    start: { x: 0, y: 0 },
    end: { x: 2, y: 2 },
  }));
  await render(objects);
  await act(async () => button("形状").click());
  await act(async () => button("方框").click());
  await pointer("pointerdown", 100, 50);
  await pointer("pointermove", 150, 80);
  await pointer("pointerup", 150, 80);
  expect(settings.querySelector('[role="alert"]')!.textContent).toContain(
    "100",
  );
  await act(async () => editor.current!.flush());
  expect(
    native.invoke.mock.calls.some(
      ([command]) => command === "commit_annotations",
    ),
  ).toBe(false);
});

it("commits the active inline text before an immediate toolbar output and prepares restored vectors synchronously", async () => {
  await render([{ ...rectangle, tool: "text", text: "restored" }]);
  (context.fillText as ReturnType<typeof vi.fn>).mockClear();
  editor.current!.prepare();
  expect(host.querySelector("canvas")!.dataset.painted).toBe("true");
  expect(context.fillText).toHaveBeenCalledWith("restored", 10, 10);
  await act(async () => button("文字").click());
  await pointer("pointerdown", 130, 50);
  await text("just typed");
  await act(async () => editor.current!.flush());
  expect(host.querySelector("textarea")).toBeNull();
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [
          expect.objectContaining({ text: "restored" }),
          expect.objectContaining({ text: "just typed" }),
        ],
      },
    }),
  );
  const calls = native.invoke.mock.calls.length;
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenCalledTimes(calls);
});

it("preserves restored objects when native editing protection fails", async () => {
  await render([rectangle]);
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "begin_annotations") throw new Error("editing unavailable");
  });
  await pointer("pointerdown", 20, 20);
  await pointer("pointermove", 40, 30);
  await pointer("pointerup", 40, 30);
  expect(settings.querySelector('[role="alert"]')!.textContent).toContain(
    "editing unavailable",
  );
  expect(button("撤销标注").disabled).toBe(true);
  await act(async () => editor.current!.flush());
  expect(
    native.invoke.mock.calls.some(
      ([command]) => command === "commit_annotations",
    ),
  ).toBe(false);
  await pointer("dblclick", 20, 20);
  expect(button("方框").getAttribute("aria-pressed")).toBe("false");
  native.invoke.mockResolvedValue(undefined);
});

it("keeps portaled toolbar pointer events out of image dragging and preserves caller handlers", async () => {
  const imagePointerDown = vi.fn();
  const toolbarPointerDown = vi.fn();
  const clicked = vi.fn();
  await act(async () =>
    root.render(
      createElement(
        "div",
        { onPointerDown: imagePointerDown },
        createPortal(
          createElement(IconButton, {
            label: "portal tool",
            path: "M1 1h2",
            onPointerDown: toolbarPointerDown,
            onClick: clicked,
          }),
          controls,
        ),
      ),
    ),
  );
  const tool = button("portal tool");
  await act(async () => {
    tool.dispatchEvent(
      new MouseEvent("pointerdown", { button: 0, bubbles: true }),
    );
    tool.dispatchEvent(
      new MouseEvent("pointerup", { button: 0, bubbles: true }),
    );
    tool.click();
  });
  expect(imagePointerDown).not.toHaveBeenCalled();
  expect(toolbarPointerDown).toHaveBeenCalledOnce();
  expect(clicked).toHaveBeenCalledOnce();
});

it("moves restored objects with the toolbar closed and opens it before double click editing", async () => {
  const open = vi.fn().mockResolvedValue(undefined);
  await render([{ ...rectangle, tool: "text", text: "111" }], {
    open: false,
    onRequestOpen: open,
  });
  const canvas = host.querySelector("canvas")!;
  expect(canvas.style.pointerEvents).toBe("auto");
  expect(controls.querySelector("button")).toBeNull();
  await pointer("pointerdown", 20, 20);
  await pointer("pointermove", 40, 30);
  await pointer("pointerup", 40, 30);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [expect.objectContaining({ start: { x: 30, y: 20 } })],
      },
    }),
  );
  expect(open).not.toHaveBeenCalled();
  await pointer("dblclick", 40, 30);
  expect(open).toHaveBeenCalledOnce();
  expect(host.querySelector("textarea")!.value).toBe("111");
});

it("leaves closed pin blank areas available for native dragging", async () => {
  await render([rectangle], { open: false });
  const pointerDown = vi.fn();
  host.addEventListener("pointerdown", pointerDown);
  await pointer("pointerdown", 150, 80);
  expect(pointerDown).toHaveBeenCalledOnce();
  expect(pointerDown.mock.calls[0][0].defaultPrevented).toBe(false);
  expect(native.invoke).not.toHaveBeenCalled();
  host.removeEventListener("pointerdown", pointerDown);
});

it("draws text and overlapping shapes inside an existing object when a drawing tool is active", async () => {
  await render([rectangle]);
  await act(async () => button("文字").click());
  await pointer("pointerdown", 20, 20);
  expect(host.querySelector("textarea")).not.toBeNull();
  await text("inside");
  await confirmText();
  await act(async () => button("形状").click());
  await act(async () => button("方框").click());
  await pointer("pointerdown", 20, 20);
  await pointer("pointermove", 50, 35);
  await pointer("pointerup", 50, 35);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [
          rectangle,
          expect.objectContaining({ tool: "text", text: "inside" }),
          expect.objectContaining({
            tool: "rectangle",
            start: { x: 20, y: 20 },
            end: { x: 50, y: 35 },
          }),
        ],
      },
    }),
  );
});

it("restores image keyboard focus after text confirmation or cancellation and leaves toolbar focus alone on blur", async () => {
  await render();
  await act(async () => button("文字").click());
  await pointer("pointerdown", 20, 20);
  await text("confirmed");
  await confirmText();
  expect(document.activeElement).toBe(host.querySelector("canvas"));
  await pointer("pointerdown", 150, 50);
  await act(async () =>
    host
      .querySelector("textarea")!
      .dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
      ),
  );
  expect(document.activeElement).toBe(host.querySelector("canvas"));
  await pointer("pointerdown", 150, 50);
  await text("blurred");
  const font = settings.querySelector<HTMLInputElement>(
    '[aria-label="标注字号"]',
  )!;
  await act(async () => font.focus());
  expect(document.activeElement).toBe(font);
  expect(host.querySelector("textarea")).toBeNull();
});

it("uses rendered text width when dragging a closed pin vertically", async () => {
  const annotation = {
    ...rectangle,
    tool: "text" as const,
    text: "iiiiiiiiii",
    fontSize: 24,
    start: { x: 30, y: 10 },
    end: { x: 30, y: 10 },
  };
  await render([annotation], { open: false });
  await pointer("pointerdown", 35, 15);
  await pointer("pointermove", 35, 20);
  await pointer("pointerup", 35, 20);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [expect.objectContaining({ start: { x: 30, y: 15 } })],
      },
    }),
  );
});

it("disables implicit text wrapping and exports explicit newlines as separate source-pixel lines", async () => {
  await render();
  await act(async () => button("文字").click());
  await pointer("pointerdown", 170, 10);
  const input = host.querySelector("textarea")!;
  expect(input.getAttribute("wrap")).toBe("off");
  await text("long first line\nsecond line");
  await act(async () =>
    input.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Enter",
        shiftKey: true,
        bubbles: true,
      }),
    ),
  );
  expect(host.querySelector("textarea")).toBe(input);
  await confirmText();
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [
          expect.objectContaining({ text: "long first line\nsecond line" }),
        ],
      },
    }),
  );
  expect(context.fillText).toHaveBeenCalledWith("long first line", 170, 10);
  expect(context.fillText).toHaveBeenCalledWith("second line", 170, 38.8);
});

it("does not replace the source fallback when full-resolution painting fails its memory budget", async () => {
  await act(async () =>
    root.render(
      createElement(AnnotationEditor, {
        ref: editor,
        image: {
          imageId: "1",
          width: 8000,
          height: 8000,
          pngBase64: "original",
        },
        source: { current: original },
        controls,
        settingsControls: settings,
        initialDocument: { operations: [rectangle] },
        open: true,
        busy: false,
      }),
    ),
  );
  expect(() => editor.current!.prepare()).toThrow("内存预算");
  expect(host.querySelector("canvas")!.dataset.painted).toBeUndefined();
  expect(context.drawImage).not.toHaveBeenCalled();
  await original.decode();
  expect(original.naturalWidth).toBe(200);
  expect(original.decode).toHaveBeenCalledOnce();
});

it.each(["Delete", "Backspace"])(
  "deletes a selected object with %s and restores it through undo/redo",
  async (key) => {
    await render([{ ...rectangle, tool: "text", text: "111" }]);
    await pointer("pointerdown", 20, 20);
    await pointer("pointerup", 20, 20);
    await act(async () =>
      host.querySelector("canvas")!.dispatchEvent(
        new KeyboardEvent("keydown", {
          key,
          bubbles: true,
          cancelable: true,
        }),
      ),
    );
    await act(async () => editor.current!.flush());
    expect(native.invoke).toHaveBeenLastCalledWith(
      "commit_annotations",
      expect.objectContaining({ document: { operations: [] } }),
    );
    await act(async () => button("撤销标注").click());
    await act(async () => editor.current!.flush());
    expect(native.invoke).toHaveBeenLastCalledWith(
      "commit_annotations",
      expect.objectContaining({
        document: { operations: [expect.objectContaining({ text: "111" })] },
      }),
    );
    await act(async () => button("重做标注").click());
    await act(async () => editor.current!.flush());
    expect(native.invoke).toHaveBeenLastCalledWith(
      "commit_annotations",
      expect.objectContaining({ document: { operations: [] } }),
    );
  },
);

it("leaves deletion in text/parameter inputs and IME composition alone", async () => {
  await render([rectangle]);
  await pointer("pointerdown", 20, 20);
  await pointer("pointerup", 20, 20);
  const input = document.createElement("input");
  controls.append(input);
  await act(async () =>
    input.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Delete",
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
  await act(async () =>
    host.querySelector("canvas")!.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Backspace",
        isComposing: true,
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
  await act(async () => editor.current!.flush());
  expect(
    native.invoke.mock.calls.some(
      ([command]) => command === "commit_annotations",
    ),
  ).toBe(false);
});

it("starts at two characters, grows to measured multiline content and focuses each new location", async () => {
  await render();
  await act(async () => button("文字").click());
  await pointer("pointerdown", 10, 10);
  const first = host.querySelector("textarea")!;
  expect(document.activeElement).toBe(first);
  expect(
    Number(host.querySelector("foreignObject")!.getAttribute("width")),
  ).toBe(50);
  await text("first line\nsecond");
  expect(
    Number(host.querySelector("foreignObject")!.getAttribute("width")),
  ).toBe(114);
  expect(
    Number(host.querySelector("foreignObject")!.getAttribute("height")),
  ).toBeCloseTo(61.6);
  for (const modifiers of [
    {},
    { shiftKey: true },
    { ctrlKey: true, isComposing: true },
  ]) {
    const key = new KeyboardEvent("keydown", {
      key: "Enter",
      bubbles: true,
      cancelable: true,
      ...modifiers,
    });
    await act(async () => {
      first.dispatchEvent(key);
    });
    expect(key.defaultPrevented).toBe(false);
    expect(host.querySelector("textarea")).toBe(first);
  }
  await pointer("pointerdown", 80, 20);
  const second = host.querySelector("textarea")!;
  expect(second).not.toBe(first);
  expect(document.activeElement).toBe(second);
  await text("B");
  await act(async () => {
    second.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Enter",
        metaKey: true,
        bubbles: true,
      }),
    );
  });
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [
          expect.objectContaining({ text: "first line\nsecond" }),
          expect.objectContaining({ text: "B", start: { x: 80, y: 20 } }),
        ],
      },
    }),
  );
});

it("shows rectangle or ellipse redaction outlines only while dragging and persists the mask", async () => {
  context.getImageData = vi.fn(
    (_x: number, _y: number, w: number, h: number) => ({
      data: new Uint8ClampedArray(w * h * 4),
    }),
  );
  context.putImageData = vi.fn();
  await render();
  await act(async () => button("打码").click());
  expect(button("马赛克").getAttribute("aria-pressed")).toBe("true");
  for (const shape of ["rectangle", "ellipse"] as const) {
    await act(async () =>
      button(shape === "ellipse" ? "打码椭圆" : "打码方框").click(),
    );
    await pointer("pointerdown", 50, 50);
    await pointer("pointermove", 10, 10);
    await flushFrame();
    const outline = host.querySelector('[aria-label="打码选区轮廓"]')!;
    expect(outline.tagName.toLowerCase()).toBe(
      shape === "ellipse" ? "ellipse" : "rect",
    );
    expect(outline.getAttribute("stroke")).toBe("#ed3434");
    expect(outline.getAttribute("stroke-width")).toBe("3");
    await pointer("pointerup", 10, 10);
    await flushFrame();
    expect(host.querySelector('[aria-label="打码选区轮廓"]')).toBeNull();
  }
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [
          expect.objectContaining({ maskShape: "rectangle" }),
          expect.objectContaining({ maskShape: "ellipse" }),
        ],
      },
    }),
  );
  expect(context.strokeRect).not.toHaveBeenCalled();
});

it("shows the stored shape without authorizing edits and remembers only explicit preference changes", async () => {
  const onPreferencesChange = vi.fn();
  await render([rectangle], {
    preferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      shape: "ellipse",
      shapeColor: "#225544",
      lineWidth: 8,
    },
    onPreferencesChange,
  });
  expect(button("椭圆").getAttribute("aria-pressed")).toBe("true");
  expect(native.invoke).not.toHaveBeenCalled();
  await pointer("dblclick", 20, 20);
  expect(button("方框").getAttribute("aria-pressed")).toBe("true");
  expect(onPreferencesChange).not.toHaveBeenCalled();
  await act(async () => button("椭圆").click());
  expect(onPreferencesChange).toHaveBeenCalledWith({ shape: "ellipse" });
});

it.each(["dashed", "dotted"] as const)(
  "keeps a legacy shape solid when selected and changes it to %s through undo and export",
  async (style) => {
    const onPreferencesChange = vi.fn();
    await render([rectangle], {
      preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, lineStyle: style },
      onPreferencesChange,
    });
    const lineStyle = settings.querySelector<HTMLSelectElement>(
      '[aria-label="标注线型"]',
    )!;
    expect(lineStyle.value).toBe(style);
    await pointer("dblclick", 20, 20);
    expect(lineStyle.value).toBe("solid");
    await act(async () => {
      lineStyle.value = style;
      lineStyle.dispatchEvent(new Event("change", { bubbles: true }));
    });
    expect(onPreferencesChange).toHaveBeenCalledExactlyOnceWith({
      lineStyle: style,
    });
    expect(currentAnnotations(editor.current!.history())[0].lineStyle).toBe(
      style,
    );
    await act(async () => button("撤销标注").click());
    expect(
      currentAnnotations(editor.current!.history())[0].lineStyle,
    ).toBeUndefined();
    await act(async () => button("重做标注").click());
    await act(async () => editor.current!.flush());
    if (style === "dashed")
      expect(context.setLineDash).toHaveBeenCalledWith([12, 9]);
    expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
      imageId: "1",
      pngBase64: "cG5n",
      document: { operations: [{ ...rectangle, lineStyle: style }] },
    });
    await pointer("pointerdown", 80, 40);
    await pointer("pointerup", 120, 80);
    expect(currentAnnotations(editor.current!.history())[1]).toMatchObject({
      tool: "rectangle",
      lineStyle: style,
    });
  },
);

it.each([
  ["shape", "形状", "标注颜色", "标注线宽"],
  ["text", "文字", "标注颜色", "标注字号"],
  ["step", "步骤标记", "标注颜色", "步骤标记大小"],
  ["redact", "打码", "选区轮廓颜色", "选区轮廓线宽"],
] as const)(
  "reports the passive %s menu as expanded while the move tool remains pressed",
  async (defaultMenu, label, colorLabel, sizeLabel) => {
    await render([], {
      preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, defaultMenu },
    });
    const menu = button(label);
    const move = button("移动与选择");
    const colorSelector = `[aria-label="${colorLabel}"]`;
    const sizeSelector = `[aria-label="${sizeLabel}"]`;
    const color = settings.querySelector(colorSelector);
    const size = settings.querySelector(sizeSelector);
    expect(color).not.toBeNull();
    expect(size).not.toBeNull();
    expect(menu.getAttribute("aria-expanded")).toBe("true");
    expect(menu.getAttribute("aria-pressed")).toBe("false");
    expect(move.getAttribute("aria-pressed")).toBe("true");
    await act(async () => menu.click());
    expect(menu.getAttribute("aria-expanded")).toBe("true");
    expect(menu.getAttribute("aria-pressed")).toBe("true");
    expect(move.getAttribute("aria-pressed")).toBe("false");
    expect(settings.querySelector(colorSelector)).toBe(color);
    expect(settings.querySelector(sizeSelector)).toBe(size);
  },
);

it.each([
  ["shape", "方框"],
  ["text", "粗体"],
  ["step", "A B C"],
  ["redact", "模糊"],
] as const)(
  "authorizes an explicit choice in the passive %s menu before drawing",
  async (defaultMenu, label) => {
    await render([], {
      preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, defaultMenu },
    });
    const canvas = host.querySelector("canvas")!;
    expect(canvas.hidden).toBe(true);
    expect(native.invoke).not.toHaveBeenCalled();
    let authorize!: () => void;
    native.invoke.mockImplementationOnce(
      () =>
        new Promise<void>((resolve) => {
          authorize = resolve;
        }),
    );
    await act(async () => button(label).click());
    expect(native.invoke).toHaveBeenCalledExactlyOnceWith("begin_annotations", {
      imageId: "1",
    });
    expect(canvas.hidden).toBe(true);
    await act(async () => authorize());
    expect(button(label).getAttribute("aria-pressed")).toBe("true");
    expect(canvas.hidden).toBe(false);
  },
);

it("opens the remembered text style and paints it on the exported image", async () => {
  await render([], {
    preferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      defaultMenu: "text",
      textColor: "#224466",
      fontFamily: "serif",
      fontSize: 32,
      fontStyle: "boldItalic",
    },
  });
  expect(button("方框")).toBeNull();
  expect(host.querySelector("canvas")!.hidden).toBe(true);
  expect(native.invoke).not.toHaveBeenCalled();
  await act(async () => button("文字").click());
  await pointer("pointerdown", 20, 25);
  await text("标题");
  await confirmText();
  await act(async () => editor.current!.flush());
  expect(context.font).toBe("italic bold 32px serif");
  expect(context.fillStyle).toBe("#224466");
  expect(context.fillText).toHaveBeenCalledWith("标题", 20, 25);
});

function moveRedSwatchRight() {
  const red = button("红色");
  return act(async () => {
    red.focus();
    red.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "ArrowRight",
        altKey: true,
        bubbles: true,
        cancelable: true,
      }),
    );
  });
}

it("reorders the selected shape palette without changing its color or vector history", async () => {
  const mark = { ...rectangle, color: "#ed3434" };
  const onPreferencesChange = vi.fn();
  await render([mark], { onPreferencesChange });
  await pointer("dblclick", 20, 20);
  const history = editor.current!.history();
  const trigger = button("标注颜色");
  await act(async () => trigger.click());
  await moveRedSwatchRight();

  const colors = () =>
    [...document.querySelectorAll(".annotation-color-presets button")].map(
      (item) => item.getAttribute("aria-label"),
    );
  expect(colors().slice(0, 2)).toEqual(["橙色", "红色"]);
  expect(button("红色").getAttribute("aria-pressed")).toBe("true");
  expect(document.activeElement).toBe(button("红色"));
  expect(editor.current!.history()).toBe(history);
  expect(currentAnnotations(history)).toEqual([mark]);
  expect(onPreferencesChange).toHaveBeenCalledExactlyOnceWith({
    paletteOrder: [1, 0, 2, 3, 4, 5, 6, 7],
  });

  await act(async () =>
    button("红色").dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
  await act(async () => trigger.click());
  expect(colors().slice(0, 2)).toEqual(["橙色", "红色"]);
  const reset = document.querySelector<HTMLButtonElement>(
    ".annotation-color-reset",
  )!;
  expect(reset.textContent).toBe("恢复默认色板");
  await act(async () => reset.click());
  expect(colors().slice(0, 2)).toEqual(["红色", "橙色"]);
  expect(onPreferencesChange).toHaveBeenLastCalledWith({
    paletteOrder: [0, 1, 2, 3, 4, 5, 6, 7],
  });
  expect(editor.current!.history()).toBe(history);
  await act(async () => editor.current!.flush());
  expect(native.invoke).not.toHaveBeenCalledWith(
    "commit_annotations",
    expect.anything(),
  );
});

it("reorders the shared palette from a text draft without committing or recoloring it", async () => {
  const onPreferencesChange = vi.fn();
  await render([], {
    onPreferencesChange,
    preferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      textAppearance: { background: "#ed3434" },
    },
  });
  await act(async () => button("文字").click());
  await pointer("pointerdown", 30, 20);
  await text("未提交文字");
  const textarea = host.querySelector("textarea")!;
  const history = editor.current!.history();
  await act(async () => button("文字背景颜色").click());
  await moveRedSwatchRight();
  expect(onPreferencesChange).toHaveBeenCalledExactlyOnceWith({
    paletteOrder: [1, 0, 2, 3, 4, 5, 6, 7],
  });
  expect(host.querySelector("textarea")).toBe(textarea);
  expect(textarea.value).toBe("未提交文字");
  expect(textarea.style.background).toBe("rgb(237, 52, 52)");
  expect(editor.current!.history()).toBe(history);
  expect(currentAnnotations(history)).toHaveLength(0);
});

it("edits text appearance on an existing annotation and exports independently of text defaults", async () => {
  const original: Annotation = {
    ...rectangle,
    tool: "text",
    start: { x: 20, y: 25 },
    end: { x: 20, y: 25 },
    text: "标题",
  };
  const untouched: Annotation = {
    ...original,
    start: { x: 80, y: 25 },
    end: { x: 80, y: 25 },
    text: "正文",
  };
  const onPreferencesChange = vi.fn();
  await render([original, untouched], {
    preferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      textAppearance: { background: "#ffff00" },
    },
    onPreferencesChange,
  });
  await act(async () =>
    host
      .querySelector("canvas")!
      .dispatchEvent(
        new MouseEvent("dblclick", { bubbles: true, clientX: 25, clientY: 30 }),
      ),
  );
  const input = host.querySelector("textarea")!;
  expect(input.value).toBe("标题");
  expect(button("文字底色").getAttribute("aria-pressed")).toBe("false");
  await act(async () => button("文字底色").focus());
  await act(async () => button("文字底色").click());
  await act(async () => button("文字描边").click());
  expect(host.querySelector("textarea")).toBe(input);
  expect(input.style.background).toBe("rgb(255, 255, 255)");
  await act(async () => input.focus());
  // Some platforms leave the textarea focused when clicking the picker trigger.
  await act(async () => button("文字背景颜色").click());
  const picker = document.querySelector(
    '[role="dialog"][aria-label="文字背景颜色"]',
  )!;
  expect(settings.contains(picker)).toBe(false);
  expect(picker.contains(document.activeElement)).toBe(true);
  expect(host.querySelector("textarea")).toBe(input);
  await act(async () => button("黄色").click());
  expect(input.style.background).toBe("rgb(255, 204, 0)");
  const width = settings.querySelector<HTMLInputElement>(
    '[aria-label="文字描边宽度"]',
  )!;
  await act(async () => {
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(width, "5");
    width.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await confirmText();
  await act(async () => editor.current!.flush());

  const [changed, second] = currentAnnotations(editor.current!.history());
  expect(changed.textAppearance).toEqual({
    background: "#ffcc00",
    outline: { color: "#000000", width: 5 },
  });
  expect(second).toEqual(untouched);
  expect(onPreferencesChange).not.toHaveBeenCalled();
  expect(context.fillRect).toHaveBeenCalled();
  expect(context.strokeText).toHaveBeenCalledWith("标题", 20, 25);
  expect(native.invoke).toHaveBeenCalledWith(
    "commit_annotations",
    expect.objectContaining({ document: { operations: [changed, untouched] } }),
  );
  await act(async () => button("撤销标注").click());
  expect(currentAnnotations(editor.current!.history())).toEqual([
    original,
    untouched,
  ]);
});

it("rotates inline and selected text about its original anchor and preserves the result when moved or re-edited", async () => {
  const onPreferencesChange = vi.fn();
  await render([], { onPreferencesChange });
  const angle = () =>
    settings.querySelector<HTMLInputElement>('[aria-label="旋转角度"]')!;
  const inline = () => host.querySelector("foreignObject")!;
  const operations = () => currentAnnotations(editor.current!.history());
  const setAngle = (value: string) =>
    act(async () => {
      const input = angle();
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(input, value);
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });

  await act(async () => button("文字").click());
  expect(angle()).toBeNull();
  await pointer("pointerdown", 195, 28);
  await text("rotate");
  const editorInput = host.querySelector("textarea")!;
  expect(angle().value).toBe("0");
  expect(inline().getAttribute("width")).toBe("5");
  await act(async () => angle().focus());
  expect(host.querySelector("textarea")).toBe(editorInput);
  await setAngle("90");
  expect(operations()).toHaveLength(0);
  expect(inline().getAttribute("transform")).toBe("rotate(90 195 28)");
  expect(Number(inline().getAttribute("width"))).toBeGreaterThan(60);
  await act(async () => editorInput.focus());
  await confirmText();
  const selection = host.querySelector(".annotation-overlay rect")!;
  expect(selection.getAttribute("transform")).toBe("rotate(90 195 28)");
  expect(selection.getAttribute("width")).toBe("64");
  expect(operations()[0]).toMatchObject({
    start: { x: 195, y: 28 },
    text: "rotate",
    rotation: 90,
  });

  await setAngle("-30");
  expect(operations()[0].rotation).toBe(-30);
  await act(async () => button("撤销标注").click());
  expect(operations()[0].rotation).toBe(90);
  await act(async () => button("重做标注").click());
  expect(operations()[0].rotation).toBe(-30);
  await act(async () => button("撤销标注").click());

  await act(async () => button("移动与选择").click());
  await pointer("pointerdown", 183, 45);
  await pointer("pointermove", 163, 49);
  await pointer("pointerup", 163, 49);
  expect(operations()[0]).toMatchObject({
    start: { x: 175, y: 32 },
    rotation: 90,
  });
  await pointer("dblclick", 163, 49);
  expect(angle().value).toBe("90");
  expect(inline().getAttribute("transform")).toBe("rotate(90 175 32)");
  await setAngle("0");
  expect(inline().hasAttribute("transform")).toBe(false);
  expect(inline().getAttribute("width")).toBe("25");
  await confirmText();
  expect(operations()[0]).not.toHaveProperty("rotation");
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: operations() },
  });

  await act(async () => button("撤销标注").click());
  expect(operations()[0].rotation).toBe(90);
  await act(async () => editor.current!.flush());
  expect(context.translate).toHaveBeenCalledWith(175, 32);
  expect(context.rotate).toHaveBeenCalledWith(Math.PI / 2);
  expect(native.invoke).toHaveBeenLastCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: operations() },
  });
  expect(onPreferencesChange).not.toHaveBeenCalled();
});

it("opens a focused step description by default and commits each number and text together", async () => {
  await render();
  await act(async () => button("步骤标记").click());
  await pointer("pointerdown", 30, 30);
  await pointer("pointerup", 30, 30);
  await flushFrame();
  const input = host.querySelector<HTMLTextAreaElement>(
    '[aria-label="步骤说明"]',
  )!;
  expect(input).toBe(document.activeElement);
  expect(context.fillText).toHaveBeenCalledWith("1", 30, 30);
  const operations = () => currentAnnotations(editor.current!.history());
  expect(operations()).toEqual([]);

  await text("打开设置");
  for (const modifiers of [{ isComposing: true }, { keyCode: 229 }]) {
    const event = new KeyboardEvent("keydown", {
      key: "Enter",
      cancelable: true,
      bubbles: true,
      ...modifiers,
    });
    await act(async () => input.dispatchEvent(event));
    expect(event.defaultPrevented).toBe(false);
    expect(document.activeElement).toBe(input);
  }
  await pointer("pointerdown", 80, 70);
  await pointer("pointerup", 80, 70);
  const second = host.querySelector("textarea")!;
  expect(second).toBe(document.activeElement);
  expect(second).not.toBe(input);
  expect(operations()).toMatchObject([{ stepNumber: 1, text: "打开设置" }]);

  await text("保存");
  await act(async () =>
    second.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Enter", bubbles: true }),
    ),
  );
  expect(operations()).toMatchObject([
    { stepNumber: 1, text: "打开设置" },
    { stepNumber: 2, text: "保存" },
  ]);
  await act(async () => button("撤销标注").click());
  expect(operations()).toMatchObject([{ stepNumber: 1, text: "打开设置" }]);
  await act(async () => button("重做标注").click());
  expect(operations()).toHaveLength(2);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({ document: { operations: operations() } }),
  );
  expect(context.fillText).toHaveBeenCalledWith("保存", 97, 70, 20);
});

it("keeps the number when a description is cancelled and lets an existing step be reopened", async () => {
  await render();
  await act(async () => button("步骤标记").click());
  await pointer("pointerdown", 195, 40);
  await pointer("pointerup", 195, 40);
  const input = host.querySelector("foreignObject")!;
  expect(Number(input.getAttribute("x"))).toBeLessThan(195);
  expect(input.querySelector("textarea")?.style.textAlign).toBe("right");
  expect(host.querySelector("[data-step-connector]")).not.toBeNull();
  await text("取消这段说明");
  await act(async () =>
    input
      .querySelector("textarea")!
      .dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
      ),
  );
  const operations = () => currentAnnotations(editor.current!.history());
  expect(operations()).toMatchObject([{ stepNumber: 1, text: "" }]);
  expect(host.querySelector("[data-step-connector]")).toBeNull();
  await act(async () => button("移动与选择").click());
  await pointer("dblclick", 195, 40);
  const description = "确认下一步操作".repeat(6);
  await text(description);
  await act(async () => editor.current!.flush());
  expect(operations()).toMatchObject([
    { stepNumber: 1, text: description, start: { x: 195, y: 40 } },
  ]);
  expect(context.fillText).toHaveBeenCalledWith("1", 195, 40);
  expect(context.fillText).toHaveBeenCalledWith(description, 178, 40, 178);
  await act(async () => button("撤销标注").click());
  expect(operations()).toMatchObject([{ stepNumber: 1, text: "" }]);
});

it("places a connector and description below a step when neither horizontal side is wide enough", async () => {
  vi.mocked(
    context.measureText as CanvasRenderingContext2D["measureText"],
  ).mockImplementation(
    (value) =>
      ({ width: value === "1" ? 196 : value.length * 10 }) as TextMetrics,
  );
  await render();
  await act(async () => button("步骤标记").click());
  await pointer("pointerdown", 100, 15);
  await pointer("pointerup", 100, 15);
  expect(document.activeElement).toBe(host.querySelector("textarea"));
  const input = host.querySelector("foreignObject")!;
  const connector = host.querySelector("[data-step-connector]")!;
  const startY = Number(connector.getAttribute("y1"));
  const endY = Number(connector.getAttribute("y2"));
  const inputY = Number(input.getAttribute("y"));
  expect(startY).toBeGreaterThan(15);
  expect(endY).toBeGreaterThan(startY);
  expect(inputY).toBeGreaterThan(endY);
  expect(
    Number(input.getAttribute("x")) + Number(input.getAttribute("width")) / 2,
  ).toBe(100);
  await text("确认位置");
  await act(async () => editor.current!.flush());
  expect(context.moveTo).toHaveBeenCalledWith(100, startY);
  expect(context.lineTo).toHaveBeenCalledWith(100, endY);
  expect(context.fillText).toHaveBeenCalledWith("1", 100, 15);
  expect(context.fillText).toHaveBeenCalledWith(
    "确认位置",
    100,
    inputY + Number(input.getAttribute("height")) / 2,
    40,
  );

  await act(async () => button("移动与选择").click());
  await pointer("pointerdown", 100, 15);
  await pointer("pointermove", 100, 50);
  await pointer("pointerup", 100, 50);
  expect(currentAnnotations(editor.current!.history())).toMatchObject([
    { text: "确认位置", start: { x: 100, y: 15 } },
  ]);
  expect(settings.querySelector('[role="alert"]')?.textContent).toContain(
    "步骤说明放不进当前截图",
  );
});

it("retains a number and explains when a narrow crop has no room for its description", async () => {
  vi.mocked(
    context.measureText as CanvasRenderingContext2D["measureText"],
  ).mockReturnValue({ width: 196 } as TextMetrics);
  await render();
  await act(async () => button("步骤标记").click());
  await pointer("pointerdown", 100, 50);
  await pointer("pointerup", 100, 50);
  expect(host.querySelector("textarea")).toBeNull();
  expect(settings.querySelector('[role="alert"]')?.textContent).toContain(
    "步骤说明放不进当前截图",
  );
  const operations = currentAnnotations(editor.current!.history());
  expect(operations).toMatchObject([{ stepNumber: 1, text: "" }]);
  await act(async () => editor.current!.flush());
  expect(context.fillText).toHaveBeenCalledWith("1", 100, 50);
});

it("activates the default step menu on click and preserves numbering through undo, redo, and export", async () => {
  const onPreferencesChange = vi.fn();
  const preferences: AnnotationPreferences = {
    ...DEFAULT_ANNOTATION_PREFERENCES,
    defaultMenu: "step",
    stepStyle: "circled",
    stepColor: "#225544",
    stepFontFamily: "Arial",
    stepFontSize: 20,
    stepFontStyle: "italic",
    stepAutoText: false,
  };
  await render([], { preferences, onPreferencesChange });
  const circled = button("① ② ③");
  const roman = button("Ⅰ Ⅱ Ⅲ");
  expect(circled.getAttribute("aria-pressed")).toBe("true");
  expect(stepFontStyle().value).toBe("italic");
  expect(host.querySelector("canvas")!.hidden).toBe(true);
  expect(native.invoke).not.toHaveBeenCalled();
  await act(async () => button("步骤标记").click());
  const click = async (x: number) => {
    await pointer("pointerdown", x, 40);
    await pointer("pointerup", x, 40);
  };
  const numbers = () =>
    currentAnnotations(editor.current!.history()).map(
      ({ stepNumber }) => stepNumber,
    );
  await click(30);
  expect(host.querySelector("textarea")).toBeNull();
  await click(70);
  expect(numbers()).toEqual([1, 2]);
  await act(async () => button("撤销标注").click());
  expect(numbers()).toEqual([1]);
  await act(async () => button("重做标注").click());
  expect(numbers()).toEqual([1, 2]);
  await act(async () => button("撤销标注").click());
  await act(async () => roman.click());
  expect(onPreferencesChange).toHaveBeenCalledWith({ stepStyle: "roman" });
  expect(roman.getAttribute("aria-pressed")).toBe("true");
  await setStepFontStyle("boldItalic");
  expect(onPreferencesChange).toHaveBeenCalledWith({
    stepFontStyle: "boldItalic",
  });
  await click(100);
  expect(numbers()).toEqual([1, 2]);
  expect(button("重做标注").disabled).toBe(true);
  await act(async () => editor.current!.flush());
  expect(context.fillText).toHaveBeenCalledWith("1", 30, 40);
  expect(context.fillText).toHaveBeenCalledWith("II", 100, 40);
  expect(context.font).toBe('italic bold 20px "Arial"');
  expect(context.ellipse).toHaveBeenCalledWith(
    30,
    40,
    15,
    15,
    0,
    0,
    Math.PI * 2,
  );
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [
          expect.objectContaining({
            tool: "step",
            stepNumber: 1,
            stepStyle: "circled",
            color: "#225544",
            fontFamily: "Arial",
            fontSize: 20,
            fontStyle: "italic",
          }),
          expect.objectContaining({
            tool: "step",
            stepNumber: 2,
            stepStyle: "roman",
            fontStyle: "boldItalic",
          }),
        ],
      },
    }),
  );
});

it("numbers each live step series independently and preserves series through undo, redo, and commit", async () => {
  const onPreferencesChange = vi.fn();
  await render([], {
    preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, stepAutoText: false },
    onPreferencesChange,
  });
  await act(async () => button("步骤标记").click());
  await placeStep(30);
  await placeStep(70);
  const historyBeforeSwitch = editor.current!.history();
  native.invoke.mockClear();
  await act(async () => createStepSeries().click());
  expect(stepSeries().value).toBe("2");
  expect(editor.current!.history()).toBe(historyBeforeSwitch);
  expect(onPreferencesChange).not.toHaveBeenCalled();
  expect(native.invoke).not.toHaveBeenCalled();
  const operations = () => currentAnnotations(editor.current!.history());
  const numbering = () =>
    operations().map(({ stepSeries, stepNumber }) => [stepSeries, stepNumber]);
  await placeStep(110);
  await setStepSeries(1);
  await placeStep(150);
  expect(numbering()).toEqual([
    [undefined, 1],
    [undefined, 2],
    [2, 1],
    [undefined, 3],
  ]);
  await act(async () => button("撤销标注").click());
  await act(async () => button("撤销标注").click());
  expect([...stepSeries().options].map(({ value }) => value)).toEqual(["1"]);
  await act(async () => button("重做标注").click());
  await act(async () => button("重做标注").click());
  expect(numbering()).toEqual([
    [undefined, 1],
    [undefined, 2],
    [2, 1],
    [undefined, 3],
  ]);
  await act(async () => button("撤销标注").click());
  await setStepSeries(2);
  await act(async () => button("撤销标注").click());
  expect(stepSeries().value).toBe("2");
  await placeStep(160);
  expect(numbering()).toEqual([
    [undefined, 1],
    [undefined, 2],
    [2, 1],
  ]);
  expect(button("重做标注").disabled).toBe(true);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({ document: { operations: operations() } }),
  );
  const document = native.invoke.mock.lastCall?.[1]?.document;
  expect(JSON.parse(JSON.stringify(document)).operations[0]).not.toHaveProperty(
    "stepSeries",
  );
});

it("changes the series for the next marker without committing or reassigning an open step description", async () => {
  await render();
  await act(async () => button("步骤标记").click());
  await act(async () => createStepSeries().click());
  await placeStep(30, 30);
  const draft = host.querySelector("textarea")!;
  expect(document.activeElement).toBe(draft);
  await text("第二组");
  const mouseDown = new MouseEvent("mousedown", {
    button: 0,
    bubbles: true,
    cancelable: true,
  });
  await act(async () => {
    const create = createStepSeries();
    create.dispatchEvent(mouseDown);
    create.click();
  });
  expect(mouseDown.defaultPrevented).toBe(true);
  expect(document.activeElement).toBe(draft);
  expect(stepSeries().value).toBe("3");
  await act(async () => {
    const create = createStepSeries();
    create.focus();
    create.click();
  });
  expect(stepSeries().value).toBe("4");
  expect(host.querySelector("textarea")).toBe(draft);
  expect(draft.value).toBe("第二组");
  expect(currentAnnotations(editor.current!.history())).toEqual([]);
  await placeStep(90, 75);
  await text("第四组");
  await confirmText();
  expect(currentAnnotations(editor.current!.history())).toMatchObject([
    { stepNumber: 1, stepSeries: 2, text: "第二组" },
    { stepNumber: 1, stepSeries: 4, text: "第四组" },
  ]);
});

it("restores sparse series from saved markers and applies the number limit per series", async () => {
  const maxStep = {
    ...rectangle,
    tool: "step",
    stepStyle: "arabic",
    stepNumber: MAX_STEP_NUMBER,
  } as const;
  await render([maxStep, { ...maxStep, stepSeries: 7, stepNumber: 2 }], {
    preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, stepAutoText: false },
  });
  await act(async () => button("步骤标记").click());
  expect(stepSeries().value).toBe("1");
  expect([...stepSeries().options].map(({ value }) => value)).toEqual([
    "1",
    "7",
  ]);
  await placeStep(100);
  expect(settings.textContent).toContain(`步骤编号最多可到 ${MAX_STEP_NUMBER}`);
  await setStepSeries(7);
  await placeStep(120);
  await act(async () => createStepSeries().click());
  expect(stepSeries().value).toBe("2");
  expect([...stepSeries().options].map(({ value }) => value)).toEqual([
    "1",
    "2",
    "7",
  ]);
  await placeStep(160);
  expect(currentAnnotations(editor.current!.history()).slice(2)).toMatchObject([
    { stepNumber: 3, stepSeries: 7 },
    { stepNumber: 1, stepSeries: 2 },
  ]);
});

it("disables new step series after all 100 IDs are in use", async () => {
  const operations = Array.from(
    { length: MAX_ANNOTATIONS },
    (_, index): Annotation => ({
      ...rectangle,
      tool: "step",
      stepNumber: 1,
      stepSeries: index === 0 ? undefined : index + 1,
      stepStyle: "arabic",
    }),
  );
  await render(operations, {
    preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, defaultMenu: "step" },
  });
  expect(stepSeries().options).toHaveLength(MAX_ANNOTATIONS);
  expect(createStepSeries().disabled).toBe(true);
  await setStepSeries(100);
  expect(stepSeries().value).toBe("100");
  expect(currentAnnotations(editor.current!.history())).toEqual(operations);
});

it("applies per-series starting numbers on placement, including numbers committed by canvas focus", async () => {
  const onPreferencesChange = vi.fn();
  await render([], {
    preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, stepAutoText: false },
    onPreferencesChange,
  });
  await act(async () => button("步骤标记").click());
  const operations = () => currentAnnotations(editor.current!.history());
  const start = stepNumberInput("起始编号")!;
  expect(start.value).toBe("1");
  for (const invalid of ["0", "1.5", "4000"]) {
    await writeStepNumber(start, invalid);
    await stepKey("Enter", {}, start);
    expect(start.value).toBe("1");
  }
  await writeStepNumber(start, "12");
  expect(operations()).toEqual([]);
  await placeStep(40);
  expect(operations()).toMatchObject([{ stepNumber: 12 }]);
  expect(stepNumberInput("起始编号")).toBeNull();
  expect(await stepKey("+", { code: "Equal", shiftKey: true })).toBe(false);
  await placeStep(80);
  expect(operations()[1].stepNumber).toBe(13);

  await act(async () => createStepSeries().click());
  const secondStart = stepNumberInput("起始编号")!;
  expect(secondStart.value).toBe("1");
  await writeStepNumber(secondStart, "37");
  await stepKey("Enter", {}, secondStart);
  await setStepSeries(1);
  expect([...stepSeries().options].map(({ value }) => value)).toEqual([
    "1",
    "2",
  ]);
  await act(async () => createStepSeries().click());
  expect(stepSeries().value).toBe("3");
  await setStepSeries(2);
  expect(stepNumberInput("起始编号")?.value).toBe("37");
  const canvas = host.querySelector("canvas")!;
  await act(async () => canvas.focus());
  expect(await stepKey("-", { code: "NumpadSubtract" })).toBe(true);
  expect(stepNumberInput("起始编号")?.value).toBe("36");
  await placeStep(130);
  expect(operations()[2]).toMatchObject({ stepSeries: 2, stepNumber: 36 });
  await act(async () => button("撤销标注").click());
  expect(stepNumberInput("起始编号")?.value).toBe("36");
  expect(operations()).toHaveLength(2);
  expect(onPreferencesChange).not.toHaveBeenCalled();
});

it("adjusts only the selected step while using Move and keeps the history and number limits", async () => {
  const first = {
    ...rectangle,
    tool: "step",
    stepStyle: "arabic",
    stepNumber: 1,
    stepSeries: 2,
    start: { x: 30, y: 40 },
    end: { x: 30, y: 40 },
  } as const;
  const operations = () => currentAnnotations(editor.current!.history());
  const adjacent = {
    ...first,
    stepNumber: 2,
    start: { x: 70, y: 40 },
    end: { x: 70, y: 40 },
  };
  const last = {
    ...first,
    stepNumber: MAX_STEP_NUMBER - 1,
    stepSeries: 7,
    start: { x: 150, y: 40 },
    end: { x: 150, y: 40 },
  };
  await render([first, adjacent, last]);
  await placeStep(30);
  expect(stepNumberInput("当前步骤编号")?.value).toBe("1");
  expect(await stepKey("-", { code: "Minus" })).toBe(true);
  expect(editor.current!.history().position).toBe(0);
  expect(await stepKey("+", { code: "Equal", shiftKey: true })).toBe(true);
  expect(operations()).toEqual([{ ...first, stepNumber: 2 }, adjacent, last]);
  await act(async () => button("撤销标注").click());
  expect(operations()[0]).toEqual(first);
  await act(async () => button("重做标注").click());
  expect(operations()[0]).toMatchObject({ stepSeries: 2, stepNumber: 2 });
  await placeStep(150);
  expect(await stepKey("+", { code: "NumpadAdd" })).toBe(true);
  expect(operations()[2]).toMatchObject({ stepSeries: 7, stepNumber: 3999 });
  const numberedHistory = editor.current!.history();
  expect(await stepKey("+", { code: "NumpadAdd" })).toBe(true);
  expect(editor.current!.history()).toBe(numberedHistory);
  await render([first, adjacent, last], { busy: true });
  expect(await stepKey("-", { code: "NumpadSubtract" })).toBe(false);
  expect(editor.current!.history()).toBe(numberedHistory);
});

it("commits a typed step number once and fits its wider label to the canvas", async () => {
  const marker = {
    ...rectangle,
    tool: "step",
    stepStyle: "arabic",
    stepNumber: 1,
    start: { x: 16, y: 40 },
    end: { x: 16, y: 40 },
  } as const;
  await render([marker]);
  await placeStep(16);
  const number = stepNumberInput("当前步骤编号")!;
  await writeStepNumber(number, "1200");
  expect(currentAnnotations(editor.current!.history())).toEqual([marker]);
  expect(await stepKey("+", { code: "Equal", shiftKey: true }, number)).toBe(
    false,
  );
  await stepKey("Enter", {}, number);
  const history = editor.current!.history();
  const [renumbered] = currentAnnotations(history);
  expect(history.position).toBe(1);
  expect(renumbered.stepNumber).toBe(1200);
  expect(renumbered.start.x).toBeGreaterThan(marker.start.x);
  expect(renumbered.end).toEqual(renumbered.start);
  await act(async () => editor.current!.flush());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({ document: { operations: [renumbered] } }),
  );
});

it("leaves step-number keys alone during text entry, modified keys, and a live gesture", async () => {
  await render();
  await act(async () => button("步骤标记").click());
  expect(await stepKey("+", { altKey: true })).toBe(false);
  expect(await stepKey("+", { ctrlKey: true })).toBe(false);
  expect(await stepKey("+", { metaKey: true })).toBe(false);
  expect(await stepKey("+", { isComposing: true })).toBe(false);
  expect(await stepKey("+", { code: "NumpadAdd", shiftKey: true })).toBe(false);
  await pointer("pointerdown", 30, 30);
  expect(await stepKey("+", { code: "NumpadAdd" })).toBe(false);
  await pointer("pointerup", 30, 30);
  const input = host.querySelector("textarea")!;
  expect(stepNumberInput("起始编号")).toBeNull();
  expect(stepNumberInput("当前步骤编号")).toBeNull();
  expect(await stepKey("+", { shiftKey: true }, input)).toBe(false);
  expect(await stepKey("-", { code: "Minus" })).toBe(false);
  await text("A+B-C");
  await confirmText();
  expect(currentAnnotations(editor.current!.history())).toMatchObject([
    { stepNumber: 1, text: "A+B-C" },
  ]);
});

it("places an uncircled step using the measured ink on both sides", async () => {
  vi.mocked(
    context.measureText as CanvasRenderingContext2D["measureText"],
  ).mockReturnValue({
    width: 190,
    actualBoundingBoxLeft: 84,
    actualBoundingBoxRight: 114,
  } as TextMetrics);
  await render([], {
    preferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      stepStyle: "roman",
      stepFontStyle: "italic",
      stepAutoText: false,
    },
  });
  await act(async () => button("步骤标记").click());
  await pointer("pointerdown", 100, 50);
  await pointer("pointerup", 100, 50);
  expect(currentAnnotations(editor.current!.history())).toMatchObject([
    { stepNumber: 1, start: { x: 86, y: 50 } },
  ]);
});

it("keeps the full circled outline inside the export after placement, movement, and resizing at an edge", async () => {
  const preferences: AnnotationPreferences = {
    ...DEFAULT_ANNOTATION_PREFERENCES,
    stepStyle: "circled",
    stepAutoText: false,
  };
  delete preferences.stepFontStyle;
  await render([], { preferences });
  await act(async () => button("步骤标记").click());
  expect(stepFontStyle().value).toBe("normal");
  await pointer("pointerdown", 0, 0);
  await pointer("pointerup", 0, 0);
  await act(async () => editor.current!.flush());
  expect(context.ellipse).toHaveBeenLastCalledWith(
    19,
    19,
    18,
    18,
    0,
    0,
    Math.PI * 2,
  );
  expect(context.lineWidth).toBe(2);

  await act(async () => button("移动与选择").click());
  await pointer("pointerdown", 19, 19);
  await pointer("pointermove", 200, 100);
  await pointer("pointerup", 200, 100);
  await act(async () => editor.current!.flush());
  expect(context.ellipse).toHaveBeenLastCalledWith(
    181,
    81,
    18,
    18,
    0,
    0,
    Math.PI * 2,
  );
  await pointer("dblclick", 181, 81);
  await setStepSize("48");
  await setStepFontStyle("bold");
  await act(async () => editor.current!.flush());
  expect(context.ellipse).toHaveBeenLastCalledWith(
    162,
    62,
    36,
    36,
    0,
    0,
    Math.PI * 2,
  );
  expect(context.lineWidth).toBe(4);
  expect(native.invoke).toHaveBeenLastCalledWith(
    "commit_annotations",
    expect.objectContaining({
      document: {
        operations: [
          expect.objectContaining({
            start: { x: 162, y: 62 },
            stepStyle: "circled",
            fontSize: 48,
            fontStyle: "bold",
          }),
        ],
      },
    }),
  );
});

it("rejects oversized step placements and resizes without discarding valid marks", async () => {
  const onPreferencesChange = vi.fn();
  await render([], {
    height: 20,
    preferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      stepStyle: "circled",
      stepAutoText: false,
    },
    onPreferencesChange,
  });
  const operations = () => currentAnnotations(editor.current!.history());
  const warning = () => settings.querySelector('[role="alert"]')?.textContent;
  await act(async () => button("步骤标记").click());
  await pointer("pointerdown", 40, 10);
  await pointer("pointerup", 40, 10);
  expect(warning()).toContain("请减小字号");
  expect(operations()).toEqual([]);

  await setStepSize("1");
  expect(
    settings.querySelector<HTMLInputElement>('[aria-label="步骤标记大小"]')
      ?.value,
  ).toBe("1");
  expect(onPreferencesChange).not.toHaveBeenCalled();
  await setStepSize("12");
  await pointer("pointerdown", 40, 10);
  await pointer("pointerup", 40, 10);
  expect(warning()).toBeUndefined();
  expect(operations()).toMatchObject([{ stepNumber: 1, fontSize: 12 }]);
  await act(async () => button("移动与选择").click());
  await pointer("dblclick", 40, 10);
  const validHistory = editor.current!.history();
  await setStepSize("24");
  expect(warning()).toContain("请减小字号");
  expect(editor.current!.history()).toBe(validHistory);
  expect(onPreferencesChange).toHaveBeenCalledExactlyOnceWith({
    stepFontSize: 12,
  });
  await act(async () => button("移动与选择").click());
  await act(async () => button("步骤标记").click());
  expect(
    settings.querySelector<HTMLInputElement>('[aria-label="步骤标记大小"]')!
      .value,
  ).toBe("12");
});

it("refreshes local annotation preferences in place without replacing the editing history", async () => {
  const preferences: AnnotationPreferences = {
    ...DEFAULT_ANNOTATION_PREFERENCES,
    defaultMenu: "step",
    stepAutoText: false,
  };
  await render([], { preferences });
  await act(async () => button("步骤标记").click());
  await setStepSize("18");
  await pointer("pointerdown", 30, 40);
  await pointer("pointerup", 30, 40);
  const originalHistory = editor.current!.history();
  expect(currentAnnotations(originalHistory)).toMatchObject([{ fontSize: 18 }]);

  await render([], {
    preferences: { ...preferences, stepFontSize: 36, stepStyle: "roman" },
  });
  expect(editor.current!.history()).toBe(originalHistory);
  expect(
    settings.querySelector<HTMLInputElement>('[aria-label="步骤标记大小"]')!
      .value,
  ).toBe("36");
  await setStepSize("30");
  await pointer("pointerdown", 70, 40);
  await pointer("pointerup", 70, 40);
  expect(currentAnnotations(editor.current!.history())).toMatchObject([
    { fontSize: 18, stepStyle: "arabic" },
    { fontSize: 30, stepStyle: "roman" },
  ]);
});

it("uses the size committed by canvas focus for the first step marker", async () => {
  await render([], {
    preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, stepAutoText: false },
  });
  await act(async () => button("步骤标记").click());
  const size = settings.querySelector<HTMLInputElement>(
    '[aria-label="步骤标记大小"]',
  )!;
  await act(async () => size.focus());
  await setStepSize("20.7");
  await pointer("pointerdown", 70, 40);
  await pointer("pointerup", 70, 40);
  expect(size.value).toBe("21");
  expect(currentAnnotations(editor.current!.history())).toMatchObject([
    { fontSize: 21 },
  ]);
});

it("commits only on release of the touch that started a step gesture", async () => {
  await render([], {
    preferences: { ...DEFAULT_ANNOTATION_PREFERENCES, stepAutoText: false },
  });
  await act(async () => button("步骤标记").click());
  const canvas = host.querySelector("canvas")!;
  Object.defineProperties(canvas, {
    hasPointerCapture: { value: () => true },
    releasePointerCapture: {
      value: (pointerId: number) =>
        canvas.dispatchEvent(
          new PointerEvent("lostpointercapture", { bubbles: true, pointerId }),
        ),
    },
  });
  const operations = () => currentAnnotations(editor.current!.history());
  await pointer("pointerdown", 30, 40, 1);
  await pointer("pointerdown", 60, 50, 2);
  await pointer("pointermove", 70, 60, 2);
  await pointer("pointerup", 70, 60, 2);
  await pointer("pointercancel", 70, 60, 2);
  await pointer("lostpointercapture", 70, 60, 2);
  expect(operations()).toEqual([]);
  await pointer("pointerup", 30, 40, 1);
  expect(operations()).toMatchObject([
    { stepNumber: 1, start: { x: 30, y: 40 } },
  ]);

  await pointer("pointerdown", 70, 60, 1);
  await pointer("lostpointercapture", 70, 60, 1);
  await pointer("pointerup", 70, 60, 1);
  expect(operations()).toHaveLength(1);
});
