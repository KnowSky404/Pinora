// @vitest-environment jsdom
import { act, createElement, createRef } from "react";
import { createRoot } from "react-dom/client";
import { expect, it, vi } from "vitest";
import { AnnotationEditor, type AnnotationHandle } from "./AnnotationEditor";

const native = vi.hoisted(() => ({
  invoke: vi.fn().mockResolvedValue(undefined),
}));
vi.mock("@tauri-apps/api/core", () => native);

it("rejects a shape after 100 text annotations without blocking full-resolution output", async () => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    configurable: true,
    value: true,
  });
  const frames = new Map<number, FrameRequestCallback>();
  let frame = 0;
  vi.stubGlobal("requestAnimationFrame", (callback: FrameRequestCallback) => {
    frames.set(++frame, callback);
    return frame;
  });
  vi.stubGlobal("cancelAnimationFrame", (id: number) => frames.delete(id));
  const host = document.createElement("div");
  const controls = document.createElement("div");
  document.body.append(host, controls);
  const root = createRoot(host);
  const editor = createRef<AnnotationHandle>();
  const original = document.createElement("img");
  Object.defineProperties(original, {
    naturalWidth: { value: 200 },
    naturalHeight: { value: 100 },
    decode: { value: vi.fn().mockResolvedValue(undefined) },
  });
  const context = {
    canvas: undefined as unknown as HTMLCanvasElement,
    clearRect: vi.fn(),
    drawImage: vi.fn(),
    save: vi.fn(),
    restore: vi.fn(),
    fillText: vi.fn(),
    strokeRect: vi.fn(),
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
  const flushFrame = async () =>
    act(async () => {
      const pending = [...frames.values()];
      frames.clear();
      for (const callback of pending) callback(0);
    });
  const button = (label: string) =>
    [...controls.querySelectorAll("button")].find(
      (item) => item.textContent === label,
    )!;
  try {
    await act(async () =>
      root.render(
        createElement(AnnotationEditor, {
          ref: editor,
          image: {
            imageId: "1",
            width: 200,
            height: 100,
            pngBase64: "original",
          },
          source: { current: original },
          controls,
          open: true,
          busy: false,
        }),
      ),
    );
    await act(async () => button("文字").click());
    const text = controls.querySelector("textarea")!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLTextAreaElement.prototype,
        "value",
      )!.set!.call(text, "A");
      text.dispatchEvent(new Event("input", { bubbles: true }));
    });
    const canvas = host.querySelector("canvas")!;
    vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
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
    await act(async () => {
      for (let index = 0; index < 100; index++)
        canvas.dispatchEvent(
          new MouseEvent("pointerdown", {
            button: 0,
            bubbles: true,
            clientX: 10 + index,
            clientY: 10,
          }),
        );
    });
    await flushFrame();
    context.fillText.mockClear();
    await act(async () => button("方框").click());
    await flushFrame();
    expect(context.fillText).toHaveBeenCalledTimes(100);
    await act(async () => {
      canvas.dispatchEvent(
        new MouseEvent("pointerdown", {
          button: 0,
          bubbles: true,
          clientX: 10,
          clientY: 10,
        }),
      );
      canvas.dispatchEvent(
        new MouseEvent("pointermove", {
          button: 0,
          bubbles: true,
          clientX: 50,
          clientY: 30,
        }),
      );
    });
    await flushFrame();
    expect(context.strokeRect).toHaveBeenCalled();
    await act(async () =>
      canvas.dispatchEvent(
        new MouseEvent("pointerup", {
          button: 0,
          bubbles: true,
          clientX: 50,
          clientY: 30,
        }),
      ),
    );
    expect(controls.querySelector('[role="alert"]')?.textContent).toContain(
      "100",
    );
    context.fillText.mockClear();
    context.strokeRect.mockClear();
    await flushFrame();
    expect(controls.querySelector('[role="alert"]')?.textContent).toContain(
      "100",
    );
    await act(async () => editor.current!.flush());
    expect(context.strokeRect).not.toHaveBeenCalled();
    expect(
      context.fillText.mock.calls.filter(([value]) => value === "A").length,
    ).toBeGreaterThanOrEqual(100);
    expect(context.drawImage).toHaveBeenLastCalledWith(original, 0, 0);
    expect([canvas.width, canvas.height]).toEqual([200, 100]);
    expect(native.invoke).toHaveBeenCalledWith("commit_annotations", {
      imageId: "1",
      pngBase64: "cG5n",
    });
  } finally {
    await act(async () => root.unmount());
    host.remove();
    controls.remove();
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  }
});
