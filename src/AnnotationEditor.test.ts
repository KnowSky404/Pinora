// @vitest-environment jsdom
import { act, createElement, createRef } from "react";
import { createRoot } from "react-dom/client";
import { createPortal } from "react-dom";
import { IconButton } from "./IconButton";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { AnnotationEditor, type AnnotationHandle } from "./AnnotationEditor";
import { type Annotation, MAX_ANNOTATIONS } from "./annotation";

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
const pointer = (type: string, x: number, y: number) =>
  act(async () => {
    host.querySelector("canvas")!.dispatchEvent(
      new MouseEvent(type, {
        button: 0,
        bubbles: true,
        clientX: x,
        clientY: y,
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
const render = async (
  operations: Annotation[] = [],
  options: { open?: boolean; onRequestOpen?: () => Promise<void> } = {},
) => {
  await act(async () =>
    root.render(
      createElement(AnnotationEditor, {
        ref: editor,
        image: { imageId: "1", width: 200, height: 100, pngBase64: "original" },
        source: { current: original },
        controls,
        settingsControls: settings,
        initialDocument: { operations },
        open: options.open ?? true,
        onRequestOpen: options.onRequestOpen,
        busy: false,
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
    bottom: 100,
    width: 200,
    height: 100,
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
    fillText: vi.fn(),
    strokeRect: vi.fn(),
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
  expect(button("方框")).toBeNull();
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
  expect(button("方框")).toBeNull();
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
  expect(button("马赛克")).toBeNull();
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
