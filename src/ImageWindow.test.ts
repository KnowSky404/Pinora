// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { ImageWindow } from "./ImageWindow";

const native = vi.hoisted(() => ({ invoke: vi.fn() }));
const events = vi.hoisted(() => ({
  handlers: new Map<string, () => void>(),
}));
const windowEvents = vi.hoisted(
  () => new Map<string, (size: { width: number; height: number }) => void>(),
);
vi.mock("@tauri-apps/api/window", () => ({
  getCurrentWindow: () => ({
    onResized: async (
      handler: (event: { payload: { width: number; height: number } }) => void,
    ) => {
      windowEvents.set("resize", (size) => handler({ payload: size }));
      return () => windowEvents.delete("resize");
    },
    onScaleChanged: async (
      handler: (event: {
        payload: { size: { width: number; height: number } };
      }) => void,
    ) => {
      windowEvents.set("scale", (size) => handler({ payload: { size } }));
      return () => windowEvents.delete("scale");
    },
  }),
}));
vi.mock("@tauri-apps/api/core", () => native);
vi.mock("@tauri-apps/api/event", () => ({
  listen: async (name: string, changed: () => void) => {
    events.handlers.set(name, changed);
    return () => {
      events.handlers.delete(name);
    };
  },
}));
let container: HTMLDivElement;
let root: Root;
let nextFrame = 0;
const frames = new Map<number, FrameRequestCallback>();
async function flushFrame() {
  await act(async () => {
    const pending = [...frames.values()];
    frames.clear();
    for (const callback of pending) callback(0);
  });
}
const image = {
  displayId: null,
  width: 200,
  height: 100,
  pngBase64: "first",
  imageId: "1",
};
function button(name: string) {
  const result = [...container.querySelectorAll("button")].find(
    (item) =>
      item.getAttribute("aria-label") === name || item.textContent === name,
  );
  if (!result) throw new Error(`Missing button ${name}`);
  return result;
}
beforeEach(() => {
  events.handlers.clear();
  windowEvents.clear();
  frames.clear();
  vi.stubGlobal("requestAnimationFrame", (callback: FrameRequestCallback) => {
    frames.set(++nextFrame, callback);
    return nextFrame;
  });
  vi.stubGlobal("cancelAnimationFrame", (id: number) => frames.delete(id));
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  native.invoke
    .mockReset()
    .mockImplementation((command: string) =>
      Promise.resolve(command === "image_init" ? image : undefined),
    );
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
});
afterEach(async () => {
  await act(async () => root.unmount());
  container.remove();
  vi.unstubAllGlobals();
});

it("offers output beside the image and reports save cancellation and failure accurately", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(container.querySelector('[role="toolbar"]')).not.toBeNull();
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  expect(native.invoke).toHaveBeenCalledWith("image_ready", { imageId: "1" });
  await act(async () => button("复制").click());
  expect(native.invoke).toHaveBeenCalledWith("copy_preview");
  expect(container.textContent).toContain("已复制图片");
  await act(async () => button("保存 PNG").click());
  expect(container.textContent).not.toContain("图片已保存");
  native.invoke.mockImplementation((command: string) =>
    command === "save_preview"
      ? Promise.reject("disk full")
      : Promise.resolve(),
  );
  await act(async () => button("保存 JPG").click());
  expect(container.querySelector('[role="alert"]')?.textContent).toBe(
    "disk full",
  );
  expect(container.textContent).not.toContain("图片已保存");
});

it("keeps the toolbar busy until output ends and can pin and close without the main window", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  let done: (() => void) | undefined;
  native.invoke.mockImplementation((command: string) =>
    command === "copy_preview"
      ? new Promise<void>((resolve) => {
          done = resolve;
        })
      : Promise.resolve(),
  );
  await act(async () => {
    button("复制").click();
    button("复制").click();
  });
  expect(button("关闭").disabled).toBe(true);
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "copy_preview"),
  ).toHaveLength(1);
  await act(async () => done?.());
  await act(async () => button("贴图").click());
  expect(native.invoke).toHaveBeenCalledWith("pin_preview", { imageId: "1" });
  await act(async () => button("关闭").click());
  expect(native.invoke).toHaveBeenCalledWith("close_image", {
    imageId: "1",
    skipCopy: false,
  });
});

it("loads the next screenshot in a reused result window", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const oldImage = container.querySelector("img")!;
  native.invoke.mockResolvedValue({
    ...image,
    pngBase64: "second",
    imageId: "2",
  });
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "second",
  );
  await act(async () => oldImage.dispatchEvent(new Event("error")));
  expect(container.querySelector('[role="alert"]')).toBeNull();
  await act(async () => button("关闭").click());
  expect(native.invoke).toHaveBeenCalledWith("close_image", {
    imageId: "2",
    skipCopy: false,
  });
});

it("shows archive progress and failure for the current result", async () => {
  let pending = true;
  native.invoke.mockImplementation((command: string) => {
    if (command === "image_init") return Promise.resolve(image);
    if (command === "recent_feedback")
      return Promise.resolve({ pending, retryable: !pending, warning: null });
    return Promise.resolve();
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(container.textContent).toContain("正在暂存截图");
  expect(native.invoke).toHaveBeenCalledWith("recent_feedback", {
    imageId: "1",
  });
  pending = false;
  await act(async () => events.handlers.get("pinora://recent-changed")?.());
  expect(container.textContent).toContain("暂存失败，请在近期图片中重试");
});

it("ignores an older archive response after a newer update", async () => {
  let first:
    | ((value: { pending: boolean; retryable: boolean; warning: null }) => void)
    | undefined;
  let requests = 0;
  native.invoke.mockImplementation((command: string) => {
    if (command === "image_init") return Promise.resolve(image);
    if (command === "recent_feedback") {
      requests++;
      if (requests === 1)
        return new Promise((resolve) => {
          first = resolve;
        });
      return Promise.resolve({
        pending: false,
        retryable: false,
        warning: null,
      });
    }
    return Promise.resolve();
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () => events.handlers.get("pinora://recent-changed")?.());
  await act(async () =>
    first?.({ pending: true, retryable: false, warning: null }),
  );
  expect(container.textContent).not.toContain("正在暂存截图");
});

it("ignores a failed close for an older result after a new result arrives", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  let rejectClose: ((reason: string) => void) | undefined;
  native.invoke.mockImplementation((command: string) => {
    if (command === "close_image")
      return new Promise((_, reject) => {
        rejectClose = reject;
      });
    if (command === "image_init")
      return Promise.resolve({ ...image, imageId: "2", pngBase64: "second" });
    return Promise.resolve();
  });
  await act(async () => button("关闭").click());
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  await act(async () => rejectClose?.("旧截图关闭失败"));
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(container.textContent).not.toContain("不复制直接关闭");
  await act(async () => button("关闭").click());
  expect(native.invoke).toHaveBeenLastCalledWith("close_image", {
    imageId: "2",
    skipCopy: false,
  });
  await act(async () => rejectClose?.("退出测试"));
});

it("copies on button, Escape and native close without duplicating pending requests", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  let done: (() => void) | undefined;
  native.invoke.mockImplementation((command: string) =>
    command === "close_image"
      ? new Promise<void>((resolve) => {
          done = resolve;
        })
      : Promise.resolve(),
  );
  await act(async () => {
    button("关闭").click();
    events.handlers.get("pinora://close-requested")?.();
  });
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "close_image"),
  ).toHaveLength(1);
  expect(native.invoke).toHaveBeenCalledWith("close_image", {
    imageId: "1",
    skipCopy: false,
  });
  await act(async () => done?.());
  await act(async () =>
    container.firstElementChild?.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
    ),
  );
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "close_image"),
  ).toHaveLength(2);
  await act(async () => done?.());
  await act(async () => events.handlers.get("pinora://close-requested")?.());
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "close_image"),
  ).toHaveLength(3);
  await act(async () => done?.());
});

it("keeps the result open after a clipboard failure and offers retry or explicit close", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  let fail = true;
  native.invoke.mockImplementation(
    (command: string, args?: { skipCopy?: boolean }) =>
      command === "close_image" && !args?.skipCopy && fail
        ? Promise.reject("剪贴板不可用")
        : Promise.resolve(),
  );
  await act(async () => button("关闭").click());
  expect(container.querySelector('[role="alert"]')?.textContent).toBe(
    "剪贴板不可用",
  );
  expect(button("关闭").disabled).toBe(false);
  fail = false;
  await act(async () => button("关闭").click());
  expect(native.invoke).toHaveBeenLastCalledWith("close_image", {
    imageId: "1",
    skipCopy: false,
  });
  fail = true;
  await act(async () => button("关闭").click());
  await act(async () => button("不复制直接关闭").click());
  expect(native.invoke).toHaveBeenLastCalledWith("close_image", {
    imageId: "1",
    skipCopy: true,
  });
});

it("offers a direct close when the result cannot initialize", async () => {
  native.invoke.mockImplementation((command: string) =>
    command === "image_init"
      ? Promise.resolve({ imageId: "1", error: "图片无法读取" })
      : Promise.resolve(),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(container.querySelector('[role="alert"]')?.textContent).toBe(
    "图片无法读取",
  );
  expect(native.invoke).toHaveBeenCalledWith("image_ready", {
    imageId: "1",
    failed: true,
  });
  await act(async () => button("不复制直接关闭").click());
  expect(native.invoke).toHaveBeenLastCalledWith("close_image", {
    imageId: "1",
    skipCopy: true,
  });
});

it("never closes an unidentified result after an IPC failure and can retry", async () => {
  native.invoke.mockImplementation((command: string) =>
    command === "image_init" ? Promise.reject("IPC 断开") : Promise.resolve(),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(native.invoke).toHaveBeenCalledWith("image_ready", {
    imageId: null,
    failed: true,
  });
  expect(container.textContent).not.toContain("不复制直接关闭");
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "image_init" ? image : undefined),
  );
  await act(async () => button("重新读取").click());
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "first",
  );
  await act(async () => button("关闭").click());
  expect(native.invoke).toHaveBeenLastCalledWith("close_image", {
    imageId: "1",
    skipCopy: false,
  });
});

it("ignores an older initialization failure after a new result arrives", async () => {
  let rejectOld: ((reason: string) => void) | undefined;
  let loads = 0;
  native.invoke.mockImplementation((command: string) => {
    if (command !== "image_init") return Promise.resolve();
    if (++loads === 1)
      return new Promise((_, reject) => {
        rejectOld = reject;
      });
    return Promise.resolve({ ...image, imageId: "2", pngBase64: "second" });
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  await act(async () => rejectOld?.("旧的初始化失败"));
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "second",
  );
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(native.invoke).not.toHaveBeenCalledWith("image_ready", {
    imageId: null,
  });
  await act(async () => button("关闭").click());
  expect(native.invoke).toHaveBeenLastCalledWith("close_image", {
    imageId: "2",
    skipCopy: false,
  });
});

it("keeps a pin image-only, waits for movement before dragging, and offers close gestures", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  expect(container.querySelector("img")?.alt).toBe("置顶图片");
  expect(container.querySelector("button")).toBeNull();
  expect(container.querySelector('[role="toolbar"]')).toBeNull();
  const surface = container.querySelector(".image-surface")!;
  await act(async () =>
    surface.dispatchEvent(
      new MouseEvent("pointerdown", {
        button: 0,
        clientX: 10,
        clientY: 10,
        bubbles: true,
      }),
    ),
  );
  expect(native.invoke).not.toHaveBeenCalledWith("drag_image");
  await act(async () =>
    surface.dispatchEvent(
      new MouseEvent("pointermove", {
        clientX: 11,
        clientY: 11,
        bubbles: true,
      }),
    ),
  );
  expect(native.invoke).not.toHaveBeenCalledWith("drag_image");
  await act(async () =>
    surface.dispatchEvent(
      new MouseEvent("pointermove", {
        clientX: 14,
        clientY: 10,
        bubbles: true,
      }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("drag_image");
  await act(async () =>
    container.firstElementChild?.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("close_image");
  native.invoke.mockClear();
  await act(async () =>
    surface.dispatchEvent(
      new MouseEvent("dblclick", { button: 0, bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("close_image");
  native.invoke.mockClear();
  await act(async () =>
    container.firstElementChild?.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("image_context_menu");
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
});

it("zooms only pins and coalesces wheel movement while native resizing is pending", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  let finish: ((percent: number) => void) | undefined;
  native.invoke.mockImplementation((command: string) =>
    command === "image_zoom"
      ? new Promise<number>((resolve) => {
          finish = resolve;
        })
      : Promise.resolve(),
  );
  const wheel = (deltaY: number) => {
    const event = new WheelEvent("wheel", {
      deltaY,
      bubbles: true,
      cancelable: true,
    });
    container.firstElementChild?.dispatchEvent(event);
    return event;
  };
  await act(async () => {
    expect(wheel(-100).defaultPrevented).toBe(true);
  });
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_zoom"),
  ).toHaveLength(0);
  await flushFrame();
  await act(async () => {
    wheel(100);
    wheel(100);
  });
  let calls = native.invoke.mock.calls.filter(
    ([command]) => command === "image_zoom",
  );
  expect(calls).toHaveLength(1);
  expect(calls[0][1].factor).toBeGreaterThan(1);
  await act(async () => finish?.(110));
  expect(container.querySelector(".pin-zoom")?.textContent).toBe("110%");
  await flushFrame();
  calls = native.invoke.mock.calls.filter(
    ([command]) => command === "image_zoom",
  );
  expect(calls).toHaveLength(2);
  expect(calls[1][1].factor).toBeLessThan(1);
  await act(async () => finish?.(30));
  expect(container.querySelector(".pin-zoom")?.textContent).toBe("30%");
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  native.invoke.mockClear();
  await act(async () => {
    wheel(-100);
  });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_zoom",
    expect.anything(),
  );
});

it("clears a recovered pin zoom error without hiding an image initialization error", async () => {
  let failZoom = true;
  let failImage = false;
  native.invoke.mockImplementation((command: string) => {
    if (command === "image_init")
      return Promise.resolve(
        failImage ? { imageId: null, error: "图片无法读取" } : image,
      );
    if (command === "image_zoom" && failZoom) return Promise.reject("缩放失败");
    return Promise.resolve();
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const zoom = () =>
    container.firstElementChild?.dispatchEvent(
      new WheelEvent("wheel", {
        deltaY: -100,
        bubbles: true,
        cancelable: true,
      }),
    );
  await act(async () => {
    zoom();
  });
  await flushFrame();
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "缩放失败",
  );
  failZoom = false;
  await act(async () => {
    zoom();
  });
  await flushFrame();
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(container.querySelector("img")).not.toBeNull();

  failImage = true;
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "图片无法读取",
  );
  await act(async () => {
    zoom();
  });
  await flushFrame();
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "图片无法读取",
  );
});

it("uses the native image and floating toolbar bounds and labels every icon", async () => {
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? {
            ...image,
            layout: {
              window: [50, 100, 400, 300],
              image: [20, 0, 200, 100],
              toolbar: [0, 108, 360, 112],
            },
          }
        : undefined,
    ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const surface = container.querySelector<HTMLElement>(".image-surface")!;
  expect(surface.style.left).toBe("5%");
  expect(surface.style.top).toBe("0%");
  const controls = container.querySelector<HTMLElement>(".image-controls")!;
  expect(controls.style.top).toBe("36%");
  for (const name of ["复制", "保存 PNG", "保存 JPG", "贴图", "关闭"]) {
    expect(button(name).querySelector("svg")).not.toBeNull();
    expect(button(name).title).toBe(name);
  }
});

it("draws the configured border only in the screenshot editor", async () => {
  native.invoke.mockResolvedValue({
    ...image,
    border: { width: 6, color: "#ff0000" },
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(
    container.querySelector<HTMLElement>(".image-surface")?.style.outline,
  ).toBe("6px solid #ff0000");
  expect(
    container.querySelector<HTMLElement>(".image-surface")?.style.outlineOffset,
  ).toBe("-6px");
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  expect(
    container.querySelector<HTMLElement>(".image-surface")?.style.outline,
  ).toBe("");
});

it("reports decode failure with its current identity so native code can release the mask", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("error")),
  );
  expect(native.invoke).toHaveBeenCalledWith("image_ready", {
    imageId: "1",
    failed: true,
  });
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "图片无法显示",
  );
});

it("combines a wheel burst in one frame and cancels pending zoom when the pin is replaced", async () => {
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "image_init" ? image : 100),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const wheel = (deltaY: number) =>
    container.firstElementChild?.dispatchEvent(
      new WheelEvent("wheel", { deltaY, bubbles: true, cancelable: true }),
    );
  await act(async () => {
    wheel(-100);
    wheel(100);
  });
  await flushFrame();
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_zoom",
    expect.anything(),
  );
  await act(async () => {
    wheel(-1);
    wheel(-1);
    wheel(-1);
  });
  await flushFrame();
  expect(native.invoke).toHaveBeenCalledWith("image_zoom", {
    factor: Math.exp(0.003),
  });
  native.invoke.mockClear();
  await act(async () => {
    wheel(-100);
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await flushFrame();
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_zoom",
    expect.anything(),
  );
});

it("refreshes the percentage when native size or monitor DPI changes", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    windowEvents.get("resize")?.({ width: 220, height: 110 }),
  );
  expect(container.querySelector(".pin-zoom")?.textContent).toBe("110%");
  await act(async () => windowEvents.get("scale")?.({ width: 60, height: 30 }));
  expect(container.querySelector(".pin-zoom")?.textContent).toBe("30%");
  await act(async () => root.unmount());
  expect(windowEvents.size).toBe(0);
});

it("keeps the prewarmed editor idle until a real screenshot arrives", async () => {
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "image_init" ? null : undefined),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(container.querySelector("img")).toBeNull();
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_ready",
    expect.anything(),
  );
  expect(button("复制").disabled).toBe(true);

  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "image_init" ? image : undefined),
  );
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "first",
  );
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  expect(native.invoke).toHaveBeenCalledWith("image_ready", { imageId: "1" });
});
