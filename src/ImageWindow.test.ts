// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { ImageWindow } from "./ImageWindow";
import { DEFAULT_ANNOTATION_PREFERENCES } from "./annotation";
import type { ColorFormat } from "./colorCard";

const native = vi.hoisted(() => ({ invoke: vi.fn() }));
const events = vi.hoisted(() => ({
  handlers: new Map<string, (event?: { payload?: unknown }) => void>(),
  targets: new Map<string, string | undefined>(),
  windowLabel: "pin-1",
  groupSubscription: undefined as Promise<void> | undefined,
}));
const windowEvents = vi.hoisted(
  () => new Map<string, (size: { width: number; height: number }) => void>(),
);
vi.mock("@tauri-apps/api/window", () => ({
  getCurrentWindow: () => ({
    label: events.windowLabel,
    onResized: async (
      handler: (event: { payload: { width: number; height: number } }) => void,
    ) => {
      const forward = (size: { width: number; height: number }) =>
        handler({ payload: size });
      windowEvents.set("resize", forward);
      return () => {
        if (windowEvents.get("resize") === forward)
          windowEvents.delete("resize");
      };
    },
    onScaleChanged: async (
      handler: (event: {
        payload: { size: { width: number; height: number } };
      }) => void,
    ) => {
      const forward = (size: { width: number; height: number }) =>
        handler({ payload: { size } });
      windowEvents.set("scale", forward);
      return () => {
        if (windowEvents.get("scale") === forward) windowEvents.delete("scale");
      };
    },
  }),
}));
vi.mock("@tauri-apps/api/core", () => native);
vi.mock("@tauri-apps/api/event", () => ({
  listen: async (
    name: string,
    changed: (event?: { payload?: unknown }) => void,
    options?: { target: string },
  ) => {
    events.handlers.set(name, changed);
    events.targets.set(name, options?.target);
    if (name === "pinora://pin-group-visibility")
      await events.groupSubscription;
    return () => {
      events.handlers.delete(name);
    };
  },
}));
let container: HTMLDivElement;
let root: Root;
let nextFrame = 0;
const frames = new Map<number, FrameRequestCallback>();
const originalDecode = Object.getOwnPropertyDescriptor(
  HTMLImageElement.prototype,
  "decode",
);
const originalWidth = Object.getOwnPropertyDescriptor(
  HTMLImageElement.prototype,
  "naturalWidth",
);
const originalHeight = Object.getOwnPropertyDescriptor(
  HTMLImageElement.prototype,
  "naturalHeight",
);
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
const gifLayout = {
  window: [0, 0, 400, 170],
  image: [0, 0, 200, 100],
  toolbar: [0, 104, 360, 36],
};
type GifRequest =
  { type: "frame" | "freeze"; index: number } | { type: "ack"; token: number };
function gifResponse(index: number, token: number) {
  return {
    orientation: { quarterTurns: 0, mirrored: false },
    colorFilters: { grayscale: false, inverted: false },
    layout: gifLayout,
    gifFrame: {
      index,
      token,
      delayMs: 0,
      pngBase64: index === 0 ? image.pngBase64 : "second-frame",
    },
  };
}
function button(name: string) {
  const result = [...container.querySelectorAll("button")].find(
    (item) =>
      item.getAttribute("aria-label") === name || item.textContent === name,
  );
  if (!result) throw new Error(`Missing button ${name}`);
  return result;
}
function emitPinEvent(
  name: "pin-closed" | "pin-restored" | "close-requested",
  label = events.windowLabel,
) {
  events.handlers.get(`pinora://${name}`)?.({ payload: { label } });
}
function emitPinGroupEvent(inactive: unknown, label = events.windowLabel) {
  events.handlers.get("pinora://pin-group-visibility")?.({
    payload: { label, inactive },
  });
}
function emitTemporaryPinEvent(hidden: unknown, label = events.windowLabel) {
  events.handlers.get("pinora://pin-temporary-visibility")?.({
    payload: { label, hidden },
  });
}
function emitPinSelectionEvent(selected: unknown, label = events.windowLabel) {
  events.handlers.get("pinora://pin-selection")?.({
    payload: { label, selected },
  });
}
async function openTextTool(label: "OCR" | "翻译") {
  await act(async () => button("识别文字").click());
  await act(async () => button(label).click());
}
beforeEach(() => {
  Object.defineProperty(HTMLImageElement.prototype, "decode", {
    configurable: true,
    value: vi.fn().mockResolvedValue(undefined),
  });
  Object.defineProperties(HTMLImageElement.prototype, {
    naturalWidth: { configurable: true, get: () => image.width },
    naturalHeight: { configurable: true, get: () => image.height },
  });
  events.handlers.clear();
  events.targets.clear();
  events.windowLabel = "pin-1";
  events.groupSubscription = undefined;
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
  vi.restoreAllMocks();
  if (originalDecode)
    Object.defineProperty(HTMLImageElement.prototype, "decode", originalDecode);
  else Reflect.deleteProperty(HTMLImageElement.prototype, "decode");
  if (originalWidth)
    Object.defineProperty(
      HTMLImageElement.prototype,
      "naturalWidth",
      originalWidth,
    );
  if (originalHeight)
    Object.defineProperty(
      HTMLImageElement.prototype,
      "naturalHeight",
      originalHeight,
    );
});

it("rotates from the keyboard and restores direction from pin settings without reloading annotations", async () => {
  const collapsed = {
    window: [0, 0, 100, 200],
    image: [0, 0, 100, 200],
    toolbar: [0, 0, 0, 0],
  };
  const expanded = {
    window: [0, 0, 330, 270],
    image: [0, 0, 100, 200],
    toolbar: [0, 201, 330, 34],
    panel: [0, 236, 330, 34],
  };
  native.invoke.mockImplementation(
    (command: string, options?: { action?: string }) => {
      if (command === "image_init") return Promise.resolve(image);
      if (command === "set_image_toolbar") return Promise.resolve(expanded);
      if (command === "transform_pin") {
        if (options?.action === "reset") {
          return Promise.resolve({
            orientation: { quarterTurns: 0, mirrored: false },
            layout: { ...expanded, image: [0, 0, 200, 100] },
          });
        }
        return Promise.resolve({
          orientation: { quarterTurns: 1, mirrored: false },
          layout: collapsed,
        });
      }
      return Promise.resolve();
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img");
  const canvas = container.querySelector("canvas");
  await act(async () => picture?.dispatchEvent(new Event("load")));
  await act(async () => {
    picture?.dispatchEvent(
      new KeyboardEvent("keydown", { key: "r", bubbles: true }),
    );
  });
  expect(native.invoke).toHaveBeenCalledWith("transform_pin", {
    action: "rotateClockwise",
  });
  const content = container.querySelector<HTMLElement>(".image-content");
  expect(content?.style.transform).toContain("rotate(90deg)");
  expect(content?.style.width).toBe("200%");
  expect(content?.style.height).toBe("50%");

  await act(async () =>
    picture?.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true })),
  );
  await act(async () => button("贴图设置").click());
  await act(async () => button("恢复原方向").click());
  expect(native.invoke).toHaveBeenCalledWith("transform_pin", {
    action: "reset",
  });
  expect(content?.classList.contains("transformed")).toBe(false);
  expect(container.querySelector("img")).toBe(picture);
  expect(container.querySelector("canvas")).toBe(canvas);
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_init"),
  ).toHaveLength(1);
});

it("plays finite GIF loops, acknowledges frames and freezes the selected frame into the same static pin", async () => {
  vi.useFakeTimers();
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  const requests: GifRequest[] = [];
  let token = 0;
  native.invoke.mockImplementation(
    async (
      command: string,
      args?: { imageId: string; animation: GifRequest },
    ) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          gifAnimation: { frameCount: 2, repeat: 1, firstDelayMs: 0 },
        };
      if (command === "transform_pin" && args?.animation) {
        expect(args.imageId).toBe("1");
        const request = args.animation;
        requests.push(request);
        if (request.type !== "ack") return gifResponse(request.index, ++token);
      }
    },
  );
  const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
  const frame = () =>
    container.querySelector<HTMLImageElement>(".pin-animation-frame");
  const position = () =>
    container.querySelector(".pin-animation-position")?.textContent;
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const poster = container.querySelector("img")!;
    await tick(100);
    expect(requests).toEqual([]);
    await act(async () => poster.dispatchEvent(new Event("load")));
    const pin = container.querySelector(".image-window")!;
    expect(container.querySelector("canvas")).toBeNull();
    expect(container.querySelector('[aria-label="保存"]')).toBeNull();
    expect(position()).toBe("1 / 2");
    await tick(39);
    expect(requests).toEqual([]);
    await tick(1);
    expect(frame()?.getAttribute("src")).toBe(
      "data:image/png;base64,second-frame",
    );
    expect(poster.style.visibility).toBe("hidden");
    expect(position()).toBe("2 / 2");
    await tick(40);
    expect(position()).toBe("1 / 2");
    await tick(40);
    expect(position()).toBe("2 / 2");
    await tick(40);
    expect(button("播放 GIF")).not.toBeNull();
    expect(requests).toEqual([
      { type: "frame", index: 1 },
      { type: "ack", token: 1 },
      { type: "frame", index: 0 },
      { type: "ack", token: 2 },
      { type: "frame", index: 1 },
      { type: "ack", token: 3 },
    ]);

    const input = document.createElement("input");
    pin.append(input);
    expect((await pinMagnifierKey(input, "1")).defaultPrevented).toBe(false);
    input.remove();
    expect(
      (await pinMagnifierKey(pin, "1", { isComposing: true })).defaultPrevented,
    ).toBe(false);
    await pinMagnifierKey(pin, "1");
    expect(position()).toBe("1 / 2");
    await act(async () => button("下一帧").click());
    expect(position()).toBe("2 / 2");
    await act(async () => button("固定当前帧").click());
    expect(requests.slice(-2)).toEqual([
      { type: "freeze", index: 1 },
      { type: "ack", token: 6 },
    ]);
    expect(frame()).toBeNull();
    expect(container.querySelector("img")?.getAttribute("src")).toBe(
      "data:image/png;base64,second-frame",
    );
    expect(button("保存")).not.toBeNull();
    expect(container.querySelector("canvas")).not.toBeNull();
    expect(
      native.invoke.mock.calls.filter(([command]) => command === "image_ready"),
    ).toEqual([["image_ready", { imageId: "1" }]]);
    await pinMagnifierKey(pin, "c", { ctrlKey: true });
    expect(native.invoke).toHaveBeenCalledWith("copy_preview", {
      imageId: "1",
    });
  } finally {
    vi.useRealTimers();
  }
});

it("copies the original during GIF playback without interrupting frame delivery, speed or repeats", async () => {
  vi.useFakeTimers();
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  let resolveFrame!: (result: ReturnType<typeof gifResponse>) => void;
  const pendingFrame = new Promise<ReturnType<typeof gifResponse>>(
    (resolve) => {
      resolveFrame = resolve;
    },
  );
  let resolveCopy!: () => void;
  const pendingCopy = new Promise<void>((resolve) => {
    resolveCopy = resolve;
  });
  const response = (index: number, token: number) => {
    const result = gifResponse(index, token);
    result.gifFrame.delayMs = 80;
    return result;
  };
  const requests: GifRequest[] = [];
  let frameCount = 0;
  let originalCopies = 0;
  native.invoke.mockImplementation(
    async (
      command: string,
      args?: { animation?: GifRequest; copyGif?: true },
    ) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          gifAnimation: { frameCount: 2, repeat: 1, firstDelayMs: 80 },
        };
      if (command === "transform_pin" && args?.animation) {
        requests.push(args.animation);
        if (args.animation.type === "frame") {
          if (++frameCount === 1) return pendingFrame;
          return response(args.animation.index, frameCount);
        }
      }
      if (command === "copy_preview" && args?.copyGif && ++originalCopies === 1)
        return pendingCopy;
    },
  );
  const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
  const copyCalls = () =>
    native.invoke.mock.calls.filter(([command]) => command === "copy_preview");
  const position = () =>
    container.querySelector(".pin-animation-position")?.textContent;
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () =>
      container.querySelector("img")!.dispatchEvent(new Event("load")),
    );
    const pin = container.querySelector(".image-window")!;
    const speed = container.querySelector<HTMLSelectElement>(
      ".pin-animation-speed",
    )!;
    const originalCopy = ["copy_preview", { imageId: "1", copyGif: true }];
    await pinMagnifierKey(pin, "+", { shiftKey: true });
    expect(speed.value).toBe("1.25");
    await tick(64);
    expect(requests).toEqual([{ type: "frame", index: 1 }]);

    const ignored: KeyboardEventInit[] = [
      { ctrlKey: true, shiftKey: true },
      { ctrlKey: true, altKey: true },
      { ctrlKey: true, metaKey: true },
      { metaKey: true, isComposing: true },
      { metaKey: true, repeat: true },
    ];
    for (const modifiers of ignored)
      expect(
        (await pinMagnifierKey(pin, "c", modifiers)).defaultPrevented,
      ).toBe(false);
    expect(
      (await pinMagnifierKey(speed, "c", { ctrlKey: true })).defaultPrevented,
    ).toBe(false);
    expect(copyCalls()).toEqual([]);
    expect(
      (await pinMagnifierKey(pin, "c", { metaKey: true })).defaultPrevented,
    ).toBe(true);
    expect(copyCalls()).toEqual([originalCopy]);
    expect(button("复制 GIF 动画").getAttribute("aria-disabled")).toBe("true");
    await act(async () => button("复制 GIF 动画").click());
    expect(copyCalls()).toEqual([originalCopy]);

    await act(async () => resolveFrame(response(1, 1)));
    expect(position()).toBe("2 / 2");
    await tick(64);
    expect(position()).toBe("1 / 2");
    expect(speed.value).toBe("1.25");
    expect(button("暂停播放")).not.toBeNull();
    await act(async () => resolveCopy());
    expect(container.textContent).toContain("已复制 GIF 动画。");
    await act(async () => button("复制 GIF 动画").click());
    expect(copyCalls()).toEqual([originalCopy, originalCopy]);

    await tick(64);
    expect(position()).toBe("2 / 2");
    await tick(64);
    expect(button("播放 GIF")).not.toBeNull();
    expect(container.querySelector('[aria-label="复制 GIF 动画"]')).toBeNull();
    expect(
      (await pinMagnifierKey(pin, "c", { ctrlKey: true })).defaultPrevented,
    ).toBe(true);
    expect(copyCalls()).toEqual([
      originalCopy,
      originalCopy,
      ["copy_preview", { imageId: "1", gifFrameIndex: 1 }],
    ]);
    expect(requests).toEqual([
      { type: "frame", index: 1 },
      { type: "ack", token: 1 },
      { type: "frame", index: 0 },
      { type: "ack", token: 2 },
      { type: "frame", index: 1 },
      { type: "ack", token: 3 },
    ]);
  } finally {
    vi.useRealTimers();
  }
});

it.each(["closed", "inactive"] as const)(
  "suspends GIF delivery while the pin is %s, acknowledging stale frames and restoring playback in place",
  async (reason) => {
    vi.useFakeTimers();
    vi.spyOn(document, "hidden", "get").mockReturnValue(false);
    let resolveFrame!: (result: ReturnType<typeof gifResponse>) => void;
    const staleFrame = new Promise<ReturnType<typeof gifResponse>>(
      (resolve) => {
        resolveFrame = resolve;
      },
    );
    let frameCount = 0;
    const requests: GifRequest[] = [];
    native.invoke.mockImplementation(
      async (command: string, args?: { animation: GifRequest }) => {
        if (command === "image_init")
          return {
            ...image,
            layout: gifLayout,
            gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60 },
          };
        if (command === "close_image") emitPinEvent("pin-closed");
        if (command === "transform_pin" && args?.animation) {
          requests.push(args.animation);
          if (args.animation.type === "frame") {
            if (++frameCount === 1) return staleFrame;
            return gifResponse(args.animation.index, frameCount);
          }
        }
      },
    );
    const tick = (ms: number) =>
      act(async () => vi.advanceTimersByTimeAsync(ms));
    try {
      await act(async () =>
        root.render(createElement(ImageWindow, { pinned: true })),
      );
      const pin = container.querySelector(".image-window")!;
      const suspend = () =>
        reason === "closed"
          ? pinMagnifierKey(pin, "Escape")
          : act(async () => emitPinGroupEvent(true));
      const resume = () =>
        act(async () => {
          if (reason === "closed") emitPinEvent("pin-restored");
          else emitPinGroupEvent(false);
        });
      const poster = container.querySelector("img")!;
      await act(async () => poster.dispatchEvent(new Event("load")));
      await tick(60);
      expect(requests).toEqual([{ type: "frame", index: 1 }]);
      await suspend();
      if (reason === "closed")
        expect(native.invoke).toHaveBeenLastCalledWith("close_image");
      expect(pin.hasAttribute("inert")).toBe(true);
      await pinMagnifierKey(pin, "c", { ctrlKey: true });
      await pinMagnifierKey(pin, "2");
      expect(
        native.invoke.mock.calls.filter(
          ([command]) => command === "copy_preview",
        ),
      ).toEqual([]);

      await act(async () => resolveFrame(gifResponse(1, 1)));
      await tick(600);
      expect(requests).toEqual([
        { type: "frame", index: 1 },
        { type: "ack", token: 1 },
      ]);
      expect(container.querySelector(".pin-animation-frame")).toBeNull();

      await resume();
      expect(pin.hasAttribute("inert")).toBe(false);
      expect(container.querySelector("img")).toBe(poster);
      await tick(60);
      const frame = container.querySelector(".pin-animation-frame");
      expect(frame).not.toBeNull();
      expect(requests.slice(2)).toEqual([
        { type: "frame", index: 1 },
        { type: "ack", token: 2 },
      ]);

      await act(async () => button("暂停播放").click());
      await suspend();
      await resume();
      await tick(600);
      expect(container.querySelector(".pin-animation-frame")).toBe(frame);
      expect(button("播放 GIF")).not.toBeNull();
      expect(frameCount).toBe(2);
      expect(
        native.invoke.mock.calls.filter(
          ([command]) => command === "image_ready",
        ),
      ).toEqual([["image_ready", { imageId: "1" }]]);
    } finally {
      vi.useRealTimers();
    }
  },
);

it("retries an immediately unavailable GIF frame on the normal playback interval", async () => {
  vi.useFakeTimers();
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  const requestedFrames: number[] = [];
  native.invoke.mockImplementation(
    async (command: string, args?: { animation: GifRequest }) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60 },
        };
      if (command === "transform_pin" && args?.animation.type === "frame") {
        requestedFrames.push(args.animation.index);
        if (requestedFrames.length === 1) return null;
        return gifResponse(args.animation.index, requestedFrames.length);
      }
    },
  );
  const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () =>
      container.querySelector("img")?.dispatchEvent(new Event("load")),
    );
    await tick(60);
    expect(requestedFrames).toEqual([1]);
    await tick(59);
    expect(requestedFrames).toEqual([1]);
    await tick(1);
    expect(requestedFrames).toEqual([1, 1]);
    expect(container.querySelector(".pin-animation-frame")).not.toBeNull();
    expect(button("暂停播放")).not.toBeNull();
  } finally {
    vi.useRealTimers();
  }
});

it("resumes GIF playback when a temporarily unavailable frame arrives before the group event", async () => {
  vi.useFakeTimers();
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  let reportUnavailable!: (result: null) => void;
  const unavailable = new Promise<null>((resolve) => {
    reportUnavailable = resolve;
  });
  let frameRequests = 0;
  native.invoke.mockImplementation(
    async (command: string, args?: { animation: GifRequest }) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60 },
        };
      if (command === "transform_pin" && args?.animation.type === "frame") {
        if (++frameRequests === 1) return unavailable;
        return gifResponse(args.animation.index, frameRequests);
      }
    },
  );
  const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () =>
      container.querySelector("img")?.dispatchEvent(new Event("load")),
    );
    await tick(60);
    expect(frameRequests).toBe(1);
    await act(async () => reportUnavailable(null));
    expect(button("暂停播放")).not.toBeNull();

    await act(async () => emitPinGroupEvent(true));
    await tick(600);
    expect(frameRequests).toBe(1);
    await act(async () => emitPinGroupEvent(false));
    await tick(60);
    expect(frameRequests).toBe(2);
    expect(container.querySelector(".pin-animation-frame")).not.toBeNull();
    expect(button("暂停播放")).not.toBeNull();
  } finally {
    vi.useRealTimers();
  }
});

it("waits for the scoped group subscription and keeps an inactive pin mounted", async () => {
  let finishSubscription!: () => void;
  events.groupSubscription = new Promise((resolve) => {
    finishSubscription = resolve;
  });
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return { ...image, pinGroupInactive: true };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  expect(events.targets.get("pinora://pin-group-visibility")).toBe("pin-1");
  expect(native.invoke).not.toHaveBeenCalledWith("image_init");
  await act(async () => finishSubscription());

  const pin = container.querySelector(".image-window")!;
  const poster = container.querySelector("img")!;
  expect(pin.hasAttribute("inert")).toBe(true);
  await act(async () => {
    emitPinGroupEvent(false, "pin-other");
    emitPinGroupEvent("false");
    emitPinEvent("pin-restored");
  });
  expect(pin.hasAttribute("inert")).toBe(true);
  await pinMagnifierKey(pin, "Escape");
  await pinMagnifierKey(pin, "c", { ctrlKey: true });
  expect(
    native.invoke.mock.calls.filter(([command]) =>
      ["close_image", "copy_preview"].includes(command),
    ),
  ).toEqual([]);
  await act(async () => emitPinEvent("close-requested"));
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "close_image"),
  ).toEqual([["close_image", { acknowledge: true }]]);

  await act(async () => emitPinEvent("pin-closed"));
  await act(async () => emitPinGroupEvent(false));
  expect(pin.hasAttribute("inert")).toBe(true);
  await act(async () => emitPinEvent("pin-restored"));
  expect(pin.hasAttribute("inert")).toBe(false);
  expect(container.querySelector("img")).toBe(poster);
});

it("moves the current pin only after choosing a destination and retains the draft and choice on rollback", async () => {
  mockAnnotationCanvas();
  let rejectMove!: (message: string) => void;
  const failedMove = new Promise<never>((_, reject) => {
    rejectMove = reject;
  });
  let moves = 0;
  native.invoke.mockImplementation(
    async (command: string, args?: { request: { action: string } }) => {
      if (command === "image_init") return { ...image, layout: gifLayout };
      if (command === "set_image_toolbar") return gifLayout;
      if (command === "pin_group_membership") {
        if (args?.request.action === "list")
          return {
            currentId: 7,
            groups: [
              { id: 7, title: "当前" },
              { id: 0, title: "默认" },
              { id: 3, title: "工作" },
            ],
          };
        if (++moves === 1) return failedMove;
        emitPinGroupEvent(true);
      }
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const original = container.querySelector("img")!;
  await act(async () => original.dispatchEvent(new Event("load")));
  const canvas = await drawRectangle();
  await act(async () => button("文字").click());
  await act(async () =>
    canvas.dispatchEvent(
      new MouseEvent("pointerdown", {
        bubbles: true,
        button: 0,
        clientX: 10,
        clientY: 10,
      }),
    ),
  );
  const draft = container.querySelector<HTMLTextAreaElement>(
    'textarea[aria-label="标注文字"]',
  )!;
  await act(async () => {
    Object.getOwnPropertyDescriptor(
      HTMLTextAreaElement.prototype,
      "value",
    )?.set?.call(draft, "继续编辑");
    draft.dispatchEvent(new Event("input", { bubbles: true }));
    draft.focus();
  });
  const opener = button("移动到分组");
  await act(async () => {
    opener.dispatchEvent(
      new MouseEvent("pointerdown", { bubbles: true, button: 0 }),
    );
    opener.click();
  });
  const choose = () =>
    container.querySelector<HTMLSelectElement>('[aria-label="目标分组"]')!;
  expect(Array.from(choose().options, ({ value }) => value)).toEqual([
    "",
    "0",
    "3",
  ]);
  expect(button("确认移动").disabled).toBe(true);
  expect(container.querySelector("textarea")).toBe(draft);
  await act(async () => {
    choose().value = "0";
    choose().dispatchEvent(new Event("change", { bubbles: true }));
  });
  await act(async () => button("确认移动").click());
  await act(async () => original.click());
  await pinMagnifierKey(container.querySelector(".image-window")!, "Escape");
  expect(choose().value).toBe("0");
  await act(async () => emitPinGroupEvent(true));
  expect(choose()).toBeNull();
  await act(async () => {
    emitPinGroupEvent(false);
    rejectMove("暂时无法移动");
  });
  expect(choose().value).toBe("0");
  expect(container.querySelector('[role="alert"]')?.textContent).toBe(
    "暂时无法移动",
  );
  expect(container.querySelector("textarea")).toBe(draft);
  expect(draft.value).toBe("继续编辑");

  await act(async () => button("确认移动").click());
  expect(choose()).toBeNull();
  expect(opener.disabled).toBe(true);
  await act(async () => emitPinGroupEvent(false));
  expect(choose()).toBeNull();
  expect(container.querySelector("textarea")).toBe(draft);
  expect(container.querySelector("img")).toBe(original);
  expect(button("撤销标注").disabled).toBe(false);
  expect(
    native.invoke.mock.calls.filter(
      ([command]) => command === "pin_group_membership",
    ),
  ).toEqual([
    ["pin_group_membership", { request: { action: "list" } }],
    ["pin_group_membership", { request: { action: "move", id: 0 } }],
    ["pin_group_membership", { request: { action: "move", id: 0 } }],
  ]);
  expect(native.invoke.mock.calls.map(([command]) => command)).not.toContain(
    "commit_annotations",
  );
});

it("offers group movement on an animated pin, retries listing, and dismisses on Escape without closing the pin", async () => {
  let lists = 0;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        layout: gifLayout,
        gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60000 },
      };
    if (command === "set_image_toolbar") return gifLayout;
    if (command === "pin_group_membership") {
      if (++lists === 1) throw "无法读取分组";
      return {
        currentId: 0,
        groups: [
          { id: 0, title: "默认" },
          { id: 1, title: "工作" },
        ],
      };
    }
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  await act(async () => picture.dispatchEvent(new Event("load")));
  await act(async () => button("移动到分组").click());
  expect(container.querySelector('[role="alert"]')?.textContent).toBe(
    "无法读取分组",
  );
  await act(async () => button("重试读取分组").click());
  const select = container.querySelector<HTMLSelectElement>(
    '[aria-label="目标分组"]',
  )!;
  expect(document.activeElement).toBe(select);
  await pinMagnifierKey(select, "Escape");
  expect(container.querySelector('[aria-label="目标分组"]')).toBeNull();
  const opener = button("移动到分组");
  await act(async () => opener.click());
  await pinMagnifierKey(container.querySelector(".image-window")!, "Escape");
  expect(container.querySelector('[aria-label="目标分组"]')).toBeNull();
  expect(button("暂停播放")).not.toBeNull();
  expect(native.invoke.mock.calls.map(([command]) => command)).not.toContain(
    "close_image",
  );
  await pinMagnifierKey(opener, "Escape");
  expect(native.invoke).toHaveBeenCalledWith("close_image");
});

it("omits the group move control on the screenshot editor", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(container.querySelector('[aria-label="移动到分组"]')).toBeNull();
  expect(container.querySelector('[aria-label="贴图显隐"]')).toBeNull();
  expect(native.invoke.mock.calls.map(([command]) => command)).not.toContain(
    "pin_group_membership",
  );
});

it.each(["still", "gif", "thumbnail", "region"] as const)(
  "offers independent temporary visibility actions for a %s pin",
  async (mode) => {
    vi.spyOn(document, "hidden", "get").mockReturnValue(false);
    mockAnnotationCanvas();
    let failRestore = true;
    native.invoke.mockImplementation(
      async (command: string, args?: { action: string }) => {
        if (command === "image_init")
          return {
            ...image,
            layout: gifLayout,
            ...(mode === "gif" && {
              gifAnimation: {
                frameCount: 2,
                repeat: null,
                firstDelayMs: 60_000,
              },
            }),
            ...(mode === "thumbnail" && { thumbnail: true }),
            ...(mode === "region" && {
              thumbnail: true,
              thumbnailRegion: { x: 2, y: 3, width: 50, height: 25 },
            }),
          };
        if (
          command === "set_pin_behavior" &&
          args?.action === "restoreTemporarilyHiddenPins" &&
          failRestore
        )
          throw "无法显示临时隐藏的贴图。";
      },
    );
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const picture = container.querySelector("img")!;
    await act(async () => picture.dispatchEvent(new Event("load")));
    const canvas = container.querySelector("canvas");
    let draft: HTMLTextAreaElement | null = null;
    if (mode === "still" && canvas) {
      await act(async () => button("文字").click());
      vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue(
        new DOMRect(0, 0, image.width, image.height),
      );
      await act(async () =>
        canvas.dispatchEvent(
          new MouseEvent("pointerdown", {
            bubbles: true,
            button: 0,
            clientX: 30,
            clientY: 20,
          }),
        ),
      );
      draft = container.querySelector('textarea[aria-label="标注文字"]');
      expect(draft).not.toBeNull();
      await act(async () => draft!.focus());
    }
    const opener = button("贴图显隐");
    await act(async () => {
      opener.dispatchEvent(
        new MouseEvent("pointerdown", { bubbles: true, button: 0 }),
      );
      opener.click();
    });
    expect(opener.getAttribute("aria-expanded")).toBe("true");
    await act(async () => button("独显当前贴图").click());
    await act(async () => button("显示临时隐藏贴图").click());
    expect(container.querySelector('[role="alert"]')?.textContent).toBe(
      "无法显示临时隐藏的贴图。",
    );
    failRestore = false;
    await act(async () => button("显示临时隐藏贴图").click());
    expect(container.querySelector('[role="alert"]')).toBeNull();
    expect(container.querySelector("img")).toBe(picture);
    if (draft) expect(container.querySelector("textarea")).toBe(draft);
    if (mode === "gif") expect(button("暂停播放")).not.toBeNull();
    expect(
      native.invoke.mock.calls.filter(
        ([command]) => command === "set_pin_behavior",
      ),
    ).toEqual([
      ["set_pin_behavior", { action: "hideOtherPins" }],
      ["set_pin_behavior", { action: "restoreTemporarilyHiddenPins" }],
      ["set_pin_behavior", { action: "restoreTemporarilyHiddenPins" }],
    ]);
    expect(
      native.invoke.mock.calls.some(
        ([command]) => command === "commit_annotations",
      ),
    ).toBe(false);
  },
);

it("renders authoritative pin selection and exposes native multiselect actions on the image toolbar", async () => {
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        layout: gifLayout,
        gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60_000 },
      };
    if (command === "set_pin_behavior") return null;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  await act(async () => picture.dispatchEvent(new Event("load")));
  const marker = () => container.querySelector('[aria-label="当前贴图已选中"]');
  const invokeSelection = (action: string) => ["set_pin_behavior", { action }];
  const actions = () =>
    native.invoke.mock.calls.filter(
      ([command]) => command === "set_pin_behavior",
    );
  expect(events.targets.get("pinora://pin-selection")).toBe("pin-1");
  await act(async () => button("贴图显隐").click());
  expect(button("仅显示所选贴图").getAttribute("aria-disabled")).toBe("true");
  await act(async () => button("仅显示所选贴图").click());
  expect(actions()).toEqual([]);

  await act(async () => button("选中当前贴图").click());
  expect(actions()).toEqual([invokeSelection("togglePinSelection")]);
  expect(marker()).toBeNull();
  await act(async () => {
    emitPinSelectionEvent(true, "pin-other");
    emitPinSelectionEvent("true");
  });
  expect(marker()).toBeNull();
  await act(async () => emitPinSelectionEvent(true));
  expect(marker()?.classList.contains("pin-selection-marker")).toBe(true);
  expect(
    container.querySelector(".image-window")?.getAttribute("data-pin-selected"),
  ).toBe("true");
  expect(button("仅显示所选贴图").hasAttribute("aria-disabled")).toBe(false);
  await act(async () => button("仅显示所选贴图").click());
  await act(async () => button("全选可见贴图").click());
  await act(async () => button("取消选中当前贴图").click());
  expect(marker()).not.toBeNull();
  await act(async () => button("清除贴图选择").click());
  await act(async () => emitPinSelectionEvent(false));
  expect(marker()).toBeNull();
  expect(actions()).toEqual([
    invokeSelection("togglePinSelection"),
    invokeSelection("showSelectedPins"),
    invokeSelection("selectAllPins"),
    invokeSelection("togglePinSelection"),
    invokeSelection("clearPinSelection"),
  ]);
  expect(button("暂停播放")).not.toBeNull();
});

it.each([false, true])(
  "selects plain pins with only the platform's exact modifier (macOS: %s)",
  async (mac) => {
    vi.spyOn(navigator, "platform", "get").mockReturnValue(
      mac ? "MacIntel" : "Win32",
    );
    vi.spyOn(document, "hidden", "get").mockReturnValue(false);
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const pin = container.querySelector(".image-window")!;
    const picture = container.querySelector("img")!;
    await act(async () => picture.dispatchEvent(new Event("load")));
    const correct = mac ? { metaKey: true } : { ctrlKey: true };
    const wrong = mac ? { ctrlKey: true } : { metaKey: true };
    const actions = () =>
      native.invoke.mock.calls.filter(
        ([command]) => command === "set_pin_behavior",
      );
    function mouse(type: string, details: MouseEventInit = {}) {
      picture.dispatchEvent(
        new PointerEvent(type, {
          pointerId: 1,
          pointerType: "mouse",
          isPrimary: true,
          button: 0,
          clientX: 8,
          clientY: 8,
          bubbles: true,
          cancelable: true,
          ...details,
        }),
      );
    }
    const click = (modifiers: MouseEventInit, detail = 1) =>
      act(async () => {
        mouse("pointerdown", modifiers);
        mouse("pointerup", modifiers);
        mouse("click", { ...modifiers, detail });
      });
    await click(wrong);
    await click({ ...wrong, ...correct });
    await click({ ...correct, shiftKey: true });
    await act(async () => {
      mouse("pointerdown", correct);
      mouse("pointermove", { ...correct, clientX: 32 });
      mouse("pointermove", correct);
      mouse("pointerup", correct);
      mouse("click", { ...correct, detail: 1 });
    });
    expect(actions()).toEqual([]);
    expect(native.invoke).not.toHaveBeenCalledWith("drag_image");

    await click(correct);
    await click(correct, 2);
    await act(async () => mouse("dblclick", { detail: 2 }));
    expect(actions()).toEqual([
      ["set_pin_behavior", { action: "togglePinSelection" }],
    ]);
    expect(native.invoke).not.toHaveBeenCalledWith("close_image");
    expect((await pinMagnifierKey(pin, "a", wrong)).defaultPrevented).toBe(
      false,
    );
    expect(
      (await pinMagnifierKey(pin, "a", { ...correct, isComposing: true }))
        .defaultPrevented,
    ).toBe(false);
    expect((await pinMagnifierKey(pin, "a", correct)).defaultPrevented).toBe(
      true,
    );
    await pinMagnifierKey(pin, "a", { ...correct, repeat: true });
    expect(actions()).toEqual([
      ["set_pin_behavior", { action: "togglePinSelection" }],
      ["set_pin_behavior", { action: "selectAllPins" }],
    ]);

    await click({});
    await click({}, 2);
    await act(async () => mouse("dblclick", { detail: 2 }));
    expect(native.invoke).toHaveBeenCalledWith("close_image");
  },
);

it("selects a collapsed pin through its painted annotation canvas without starting an edit or drag", async () => {
  vi.spyOn(navigator, "platform", "get").mockReturnValue("Win32");
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  mockAnnotationCanvas();
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        annotations: {
          operations: [
            {
              tool: "rectangle",
              start: { x: 20, y: 10 },
              end: { x: 60, y: 40 },
              color: "#ed3434",
              lineWidth: 3,
              fontFamily: "Arial",
              fontSize: 24,
              text: "",
              blockSize: 12,
            },
          ],
        },
      };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  await act(async () => picture.dispatchEvent(new Event("load")));
  const canvas =
    container.querySelector<HTMLCanvasElement>(".annotation-canvas")!;
  expect(canvas.hidden).toBe(false);
  expect(canvas.style.pointerEvents).toBe("auto");
  expect(container.querySelector('[role="toolbar"]')).toBeNull();
  await act(async () => {
    for (const type of ["pointerdown", "pointerup", "click"]) {
      canvas.dispatchEvent(
        new PointerEvent(type, {
          button: 0,
          bubbles: true,
          cancelable: true,
          ctrlKey: true,
          detail: 1,
          pointerId: 1,
          pointerType: "mouse",
          isPrimary: true,
          clientX: 20,
          clientY: 15,
        }),
      );
    }
  });
  expect(native.invoke).toHaveBeenCalledWith("set_pin_behavior", {
    action: "togglePinSelection",
  });
  expect(
    native.invoke.mock.calls.some(([command]) =>
      ["begin_annotations", "drag_image", "close_image"].includes(command),
    ),
  ).toBe(false);
});

it("preserves normal annotation text input and leaves selection untouched when the pin loses focus", async () => {
  vi.spyOn(navigator, "platform", "get").mockReturnValue("Win32");
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  mockAnnotationCanvas();
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return { ...image, layout: gifLayout, pinSelected: true };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const pin = container.querySelector(".image-window")!;
  const picture = container.querySelector("img")!;
  await act(async () => picture.dispatchEvent(new Event("load")));
  await act(async () => button("文字").click());
  const canvas = container.querySelector("canvas")!;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue(
    new DOMRect(0, 0, 200, 100),
  );
  await act(async () =>
    canvas.dispatchEvent(
      new PointerEvent("pointerdown", {
        bubbles: true,
        cancelable: true,
        pointerType: "mouse",
        pointerId: 1,
        button: 0,
        ctrlKey: true,
        clientX: 12,
        clientY: 12,
      }),
    ),
  );
  const draft = container.querySelector('textarea[aria-label="标注文字"]')!;
  expect(draft).not.toBeNull();
  expect(
    (await pinMagnifierKey(draft, "a", { ctrlKey: true })).defaultPrevented,
  ).toBe(false);
  expect(
    (await pinMagnifierKey(pin, "a", { ctrlKey: true })).defaultPrevented,
  ).toBe(false);
  await act(async () => window.dispatchEvent(new Event("blur")));
  expect(pin.getAttribute("data-pin-selected")).toBe("true");
  expect(
    native.invoke.mock.calls.some(
      ([command]) => command === "set_pin_behavior",
    ),
  ).toBe(false);
});

it.each([true, false])(
  "keeps the latest scoped selection (%s) from being overwritten by image init",
  async (selected) => {
    let finishInit!: (result: typeof image & { pinSelected: boolean }) => void;
    const pending = new Promise((resolve) => {
      finishInit = resolve;
    });
    native.invoke.mockImplementation(async (command: string) => {
      if (command === "image_init") return pending;
    });
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () => emitPinSelectionEvent(selected));
    await act(async () => finishInit({ ...image, pinSelected: !selected }));
    expect(
      container
        .querySelector(".image-window")
        ?.hasAttribute("data-pin-selected"),
    ).toBe(selected);
  },
);

it("scopes temporary visibility independently of grouping and closing and keeps abandoned GIF frames acknowledged", async () => {
  vi.useFakeTimers();
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  let deliver!: (result: ReturnType<typeof gifResponse>) => void;
  const pending = new Promise<ReturnType<typeof gifResponse>>((resolve) => {
    deliver = resolve;
  });
  let requests = 0;
  native.invoke.mockImplementation(
    async (command: string, args?: { animation: GifRequest }) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60 },
        };
      if (command === "transform_pin" && args?.animation.type === "frame") {
        if (++requests === 1) return pending;
        return gifResponse(args.animation.index, requests);
      }
    },
  );
  const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const pin = container.querySelector(".image-window")!;
    const picture = container.querySelector("img")!;
    await act(async () => picture.dispatchEvent(new Event("load")));
    expect(events.targets.get("pinora://pin-temporary-visibility")).toBe(
      "pin-1",
    );
    await tick(60);
    await act(async () => {
      emitTemporaryPinEvent(true, "pin-other");
      emitTemporaryPinEvent("true");
    });
    expect(pin.hasAttribute("inert")).toBe(false);
    await act(async () => emitTemporaryPinEvent(true));
    expect(pin.hasAttribute("inert")).toBe(true);
    await act(async () => deliver(gifResponse(1, 1)));
    expect(native.invoke).toHaveBeenCalledWith("transform_pin", {
      imageId: "1",
      animation: { type: "ack", token: 1 },
    });
    expect(container.querySelector(".pin-animation-frame")).toBeNull();
    await act(async () => {
      emitPinGroupEvent(true);
      emitPinEvent("pin-closed");
      emitTemporaryPinEvent(false);
    });
    await tick(600);
    expect(requests).toBe(1);
    expect(pin.hasAttribute("inert")).toBe(true);
    await act(async () => emitPinGroupEvent(false));
    expect(pin.hasAttribute("inert")).toBe(true);
    await act(async () => emitPinEvent("pin-restored"));
    expect(pin.hasAttribute("inert")).toBe(false);
    await tick(60);
    expect(requests).toBe(2);
    expect(container.querySelector(".pin-animation-frame")).not.toBeNull();
    expect(container.querySelector("img")).toBe(picture);
  } finally {
    vi.useRealTimers();
  }
});

it.each([true, false])(
  "defers native close during a move (rolled back: %s)",
  async (rolledBack) => {
    let settleMove!: () => void;
    const move = new Promise<void>((resolve, reject) => {
      settleMove = () => {
        if (rolledBack) reject("移动取消");
        else resolve();
      };
    });
    native.invoke.mockImplementation(
      async (command: string, args?: { request: { action: string } }) => {
        if (command === "image_init") return { ...image, layout: gifLayout };
        if (command === "pin_group_membership") {
          if (args?.request.action === "list")
            return {
              currentId: 0,
              groups: [
                { id: 0, title: "默认" },
                { id: 1, title: "工作" },
              ],
            };
          emitPinGroupEvent(true);
          return move;
        }
      },
    );
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () =>
      container.querySelector("img")?.dispatchEvent(new Event("load")),
    );
    await act(async () => button("移动到分组").click());
    const select = container.querySelector<HTMLSelectElement>(
      '[aria-label="目标分组"]',
    )!;
    await act(async () => {
      select.value = "1";
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await act(async () => button("确认移动").click());
    await act(async () => {
      emitPinEvent("close-requested");
      emitPinEvent("close-requested");
    });
    const closeCalls = () =>
      native.invoke.mock.calls.filter(([command]) => command === "close_image");
    expect(closeCalls()).toEqual([]);
    await act(async () => settleMove());
    const acknowledged = [["close_image", { acknowledge: true }]];
    expect(closeCalls()).toEqual(rolledBack ? [] : acknowledged);
    await act(async () => emitPinGroupEvent(false));
    expect(closeCalls()).toEqual(
      rolledBack
        ? [["close_image", { acknowledge: true }], ["close_image"]]
        : acknowledged,
    );
  },
);

it("loads a parked GIF without starting playback and restricts close and restore to its own window", async () => {
  vi.useFakeTimers();
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        layout: gifLayout,
        gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60 },
        pinClosed: true,
      };
    if (command === "transform_pin") return gifResponse(1, 1);
  });
  const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const pin = container.querySelector(".image-window")!;
    const poster = container.querySelector("img")!;
    expect(pin.hasAttribute("inert")).toBe(true);
    await act(async () => poster.dispatchEvent(new Event("load")));
    for (const event of [
      "pin-closed",
      "pin-restored",
      "close-requested",
      "preview-changed",
    ])
      expect(events.targets.get(`pinora://${event}`)).toBe(events.windowLabel);

    await act(async () => emitPinEvent("pin-restored", "pin-other"));
    await tick(600);
    expect(pin.hasAttribute("inert")).toBe(true);
    expect(
      native.invoke.mock.calls.some(([command]) => command === "transform_pin"),
    ).toBe(false);

    await act(async () => emitPinEvent("pin-restored"));
    await act(async () => {
      emitPinEvent("pin-closed", "pin-other");
      emitPinEvent("close-requested", "pin-other");
      events.handlers.get("pinora://preview-changed")?.({
        payload: "editor-retirement",
      });
    });
    expect(pin.hasAttribute("inert")).toBe(false);
    expect(
      native.invoke.mock.calls.some(([command]) => command === "close_image"),
    ).toBe(false);
    await tick(60);
    expect(native.invoke).toHaveBeenCalledWith("transform_pin", {
      imageId: "1",
      animation: { type: "frame", index: 1 },
    });
    expect(container.querySelector("img")).toBe(poster);
  } finally {
    vi.useRealTimers();
  }
});

it.each([false, true])(
  "prefers a newer own-window event over in-flight pinClosed=%s metadata",
  async (pinClosed) => {
    let resolveInit!: (result: typeof image & { pinClosed: boolean }) => void;
    const response = new Promise((resolve) => {
      resolveInit = resolve;
    });
    native.invoke.mockImplementation(async (command: string) => {
      if (command === "image_init") return response;
    });
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    expect(native.invoke).toHaveBeenCalledWith("image_init");
    await act(async () =>
      emitPinEvent(pinClosed ? "pin-restored" : "pin-closed"),
    );
    await act(async () => resolveInit({ ...image, pinClosed }));
    const pin = container.querySelector(".image-window")!;
    expect(pin.hasAttribute("inert")).toBe(!pinClosed);
    expect(container.querySelector("img")).not.toBeNull();
  },
);

it.each([undefined, false, true])(
  "loads temporary visibility with the scoped event taking priority (%s)",
  async (hidden) => {
    let resolveInit!: (
      result: typeof image & { pinTemporarilyHidden: boolean },
    ) => void;
    const response = new Promise((resolve) => {
      resolveInit = resolve;
    });
    native.invoke.mockImplementation(async (command: string) => {
      if (command === "image_init") return response;
    });
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    expect(native.invoke).toHaveBeenCalledWith("image_init");
    if (hidden !== undefined)
      await act(async () => emitTemporaryPinEvent(hidden));
    await act(async () =>
      resolveInit({ ...image, pinTemporarilyHidden: hidden !== true }),
    );
    const pin = container.querySelector(".image-window")!;
    expect(pin.hasAttribute("inert")).toBe(hidden ?? true);
    expect(container.querySelector("img")).not.toBeNull();
    await act(async () => emitTemporaryPinEvent(false));
    expect(pin.hasAttribute("inert")).toBe(false);
  },
);

it.each(["closed", "inactive"] as const)(
  "retains the other suspension reason when an in-flight snapshot is stale for %s",
  async (reason) => {
    let resolveInit!: (
      result: typeof image & {
        pinClosed: boolean;
        pinGroupInactive: boolean;
      },
    ) => void;
    const response = new Promise((resolve) => {
      resolveInit = resolve;
    });
    native.invoke.mockImplementation(async (command: string) => {
      if (command === "image_init") return response;
    });
    const restore = (reason: "closed" | "inactive") =>
      act(async () => {
        if (reason === "closed") emitPinEvent("pin-restored");
        else emitPinGroupEvent(false);
      });
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    expect(native.invoke).toHaveBeenCalledWith("image_init");
    await restore(reason);
    await act(async () =>
      resolveInit({
        ...image,
        pinClosed: true,
        pinGroupInactive: true,
      }),
    );
    const pin = container.querySelector(".image-window")!;
    expect(pin.hasAttribute("inert")).toBe(true);
    await restore(reason === "closed" ? "inactive" : "closed");
    expect(pin.hasAttribute("inert")).toBe(false);
  },
);

it("copies and saves the displayed paused GIF frame without freezing the animation", async () => {
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  const layout = { ...gifLayout, panel: [0, 140, 360, 30] };
  const saves = [false, true];
  native.invoke.mockImplementation(
    async (command: string, args?: { animation: GifRequest }) => {
      if (command === "image_init")
        return {
          ...image,
          layout,
          gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60000 },
        };
      if (args?.animation?.type === "frame")
        return gifResponse(args.animation.index, 17);
      if (command === "save_preview") return saves.shift();
      if (command === "quick_save_preview") return "saved-frame.png";
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const poster = container.querySelector("img")!;
  await act(async () => poster.dispatchEvent(new Event("load")));
  const pin = container.querySelector(".image-window")!;
  expect(container.querySelector('[aria-label="输出当前帧"]')).toBeNull();
  expect(
    (await pinMagnifierKey(pin, "s", { ctrlKey: true })).defaultPrevented,
  ).toBe(false);

  await act(async () => button("暂停播放").click());
  const copyShortcut = await pinMagnifierKey(pin, "c", { ctrlKey: true });
  expect(copyShortcut.defaultPrevented).toBe(true);
  expect(native.invoke).toHaveBeenCalledWith("copy_preview", {
    imageId: "1",
    gifFrameIndex: 0,
  });
  expect(container.textContent).toContain("已复制当前帧。");

  await act(async () => button("下一帧").click());
  await act(async () => button("输出当前帧").click());
  expect(button("输出当前帧").getAttribute("aria-expanded")).toBe("true");
  expect(container.querySelector('[aria-label="当前帧输出"]')).not.toBeNull();
  expect(container.querySelector(".pin-animation-position")?.textContent).toBe(
    "2 / 2",
  );
  expect(
    container.querySelector(".pin-animation-frame")?.getAttribute("src"),
  ).toBe("data:image/png;base64,second-frame");
  const saveArgs = {
    imageId: "1",
    gifFrameIndex: 1,
    timestamp: expect.any(String),
  };

  await act(async () => button("保存当前帧").click());
  expect(native.invoke).toHaveBeenCalledWith("save_preview", saveArgs);
  expect(container.textContent).not.toContain("已保存当前帧。");
  expect(button("输出当前帧").getAttribute("aria-expanded")).toBe("true");

  expect(
    (await pinMagnifierKey(pin, "s", { metaKey: true })).defaultPrevented,
  ).toBe(true);
  expect(native.invoke).toHaveBeenLastCalledWith("save_preview", saveArgs);
  expect(container.textContent).toContain("已保存当前帧。");

  expect(
    (await pinMagnifierKey(pin, "S", { metaKey: true, shiftKey: true }))
      .defaultPrevented,
  ).toBe(true);
  expect(native.invoke).toHaveBeenLastCalledWith(
    "quick_save_preview",
    saveArgs,
  );
  expect(container.textContent).toContain("saved-frame.png");
  await act(async () => button("快速保存当前帧").click());
  expect(native.invoke).toHaveBeenLastCalledWith(
    "quick_save_preview",
    saveArgs,
  );

  await act(async () => button("复制当前帧").click());
  expect(native.invoke).toHaveBeenLastCalledWith("copy_preview", {
    imageId: "1",
    gifFrameIndex: 1,
  });
  expect(button("播放 GIF")).not.toBeNull();
  expect(button("固定当前帧")).not.toBeNull();
  expect(container.querySelector("canvas")).toBeNull();
  expect(container.querySelector(".image-content > img")).toBe(poster);
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "transform_pin"),
  ).toEqual([
    ["transform_pin", { imageId: "1", animation: { type: "frame", index: 1 } }],
    ["transform_pin", { imageId: "1", animation: { type: "ack", token: 17 } }],
  ]);
});

it("waits for paused GIF frame requests and acknowledgements before allowing output", async () => {
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  let finishAck!: () => void;
  const pendingAck = new Promise<void>((resolve) => {
    finishAck = resolve;
  });
  native.invoke.mockImplementation(
    async (command: string, args?: { animation: GifRequest }) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          gifAnimation: { frameCount: 3, repeat: null, firstDelayMs: 60000 },
        };
      if (args?.animation?.type === "frame")
        return gifResponse(args.animation.index, args.animation.index);
      if (args?.animation?.type === "ack" && args.animation.token === 1)
        return pendingAck;
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  await act(async () => button("暂停播放").click());
  await act(async () => button("输出当前帧").click());
  const pin = container.querySelector(".image-window")!;
  await pinMagnifierKey(pin, "2");
  expect(container.querySelector(".pin-animation-position")?.textContent).toBe(
    "2 / 3",
  );
  expect(button("复制当前帧").getAttribute("aria-disabled")).toBe("true");
  await pinMagnifierKey(pin, "2");
  await act(async () => button("复制当前帧").click());
  expect(
    (await pinMagnifierKey(pin, "c", { ctrlKey: true })).defaultPrevented,
  ).toBe(false);
  expect(native.invoke).not.toHaveBeenCalledWith(
    "copy_preview",
    expect.anything(),
  );

  await act(async () => finishAck());
  expect(container.querySelector(".pin-animation-position")?.textContent).toBe(
    "3 / 3",
  );
  const ignoredKeys: KeyboardEventInit[] = [
    { ctrlKey: true, shiftKey: true },
    { ctrlKey: true, metaKey: true },
    { ctrlKey: true, altKey: true },
    { ctrlKey: true, isComposing: true },
    { ctrlKey: true, repeat: true },
  ];
  for (const keys of ignoredKeys)
    expect((await pinMagnifierKey(pin, "c", keys)).defaultPrevented).toBe(
      false,
    );
  expect(
    (
      await pinMagnifierKey(container.querySelector("select")!, "c", {
        ctrlKey: true,
      })
    ).defaultPrevented,
  ).toBe(false);
  expect(native.invoke).not.toHaveBeenCalledWith(
    "copy_preview",
    expect.anything(),
  );
  const accepted = await pinMagnifierKey(pin, "c", { metaKey: true });
  expect(accepted.defaultPrevented).toBe(true);
  expect(native.invoke).toHaveBeenLastCalledWith("copy_preview", {
    imageId: "1",
    gifFrameIndex: 2,
  });
});

it("acks a stale GIF frame after pausing and reconciles static init after a lost freeze reply", async () => {
  vi.useFakeTimers();
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  let animated = true;
  let resolveFrame!: (result: ReturnType<typeof gifResponse>) => void;
  const pending = new Promise<ReturnType<typeof gifResponse>>((resolve) => {
    resolveFrame = resolve;
  });
  const requests: GifRequest[] = [];
  native.invoke.mockImplementation(
    async (command: string, args?: { animation: GifRequest }) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          ...(animated && {
            gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 50 },
          }),
        };
      if (command === "transform_pin" && args?.animation) {
        requests.push(args.animation);
        if (args.animation.type === "frame") return pending;
        if (args.animation.type === "freeze") {
          animated = false;
          throw new Error("lost GIF freeze reply");
        }
      }
    },
  );
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () =>
      container.querySelector("img")!.dispatchEvent(new Event("load")),
    );
    await act(async () => vi.advanceTimersByTimeAsync(50));
    await act(async () => button("暂停播放").click());
    await act(async () => vi.advanceTimersByTimeAsync(300));
    expect(requests).toEqual([{ type: "frame", index: 1 }]);
    await act(async () => resolveFrame(gifResponse(1, 9)));
    expect(requests).toEqual([
      { type: "frame", index: 1 },
      { type: "ack", token: 9 },
    ]);
    expect(container.querySelector(".pin-animation-frame")).toBeNull();
    expect(
      container.querySelector(".pin-animation-position")?.textContent,
    ).toBe("1 / 2");

    await act(async () => button("固定当前帧").click());
    expect(requests.at(-1)).toEqual({ type: "freeze", index: 0 });
    expect(
      native.invoke.mock.calls.filter(([command]) => command === "image_init"),
    ).toHaveLength(2);
    expect(container.querySelector(".pin-animation-toolbar")).toBeNull();
    expect(button("保存")).not.toBeNull();
    expect(container.querySelector("img")?.getAttribute("src")).toBe(
      `data:image/png;base64,${image.pngBase64}`,
    );
    await act(async () =>
      container.querySelector("img")!.dispatchEvent(new Event("load")),
    );
    expect(
      native.invoke.mock.calls.filter(([command]) => command === "image_ready"),
    ).toHaveLength(1);
  } finally {
    vi.useRealTimers();
  }
});

it("rescales the running GIF frame remainder and waits for the current frame acknowledgement", async () => {
  vi.useFakeTimers();
  vi.spyOn(document, "hidden", "get").mockReturnValue(false);
  let resolveFrame!: (result: ReturnType<typeof gifResponse>) => void;
  const frame = new Promise<ReturnType<typeof gifResponse>>((resolve) => {
    resolveFrame = resolve;
  });
  let resolveAck!: () => void;
  const ack = new Promise<void>((resolve) => {
    resolveAck = resolve;
  });
  const requests: GifRequest[] = [];
  native.invoke.mockImplementation(
    async (command: string, args?: { animation: GifRequest }) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          gifAnimation: { frameCount: 3, repeat: null, firstDelayMs: 200 },
        };
      if (command === "transform_pin" && args?.animation) {
        requests.push(args.animation);
        if (args.animation.type === "frame")
          return args.animation.index === 1
            ? frame
            : gifResponse(args.animation.index, 22);
        if (args.animation.type === "ack" && args.animation.token === 21)
          return ack;
      }
    },
  );
  const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
  const rate = () =>
    container.querySelector<HTMLSelectElement>('[aria-label="播放速度"]')!;
  const choose = (value: string) =>
    act(async () => {
      rate().value = value;
      rate().dispatchEvent(new Event("change", { bubbles: true }));
    });
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () =>
      container.querySelector("img")!.dispatchEvent(new Event("load")),
    );
    expect(rate().value).toBe("1");
    await tick(100);
    await choose("2");
    await tick(49);
    expect(requests).toEqual([]);
    await tick(1);
    expect(requests).toEqual([{ type: "frame", index: 1 }]);

    await choose("0.5");
    await tick(500);
    expect(requests).toHaveLength(1);
    const decoded = gifResponse(1, 21);
    decoded.gifFrame.delayMs = 120;
    await act(async () => resolveFrame(decoded));
    expect(
      container.querySelector(".pin-animation-position")?.textContent,
    ).toBe("2 / 3");
    await tick(300);
    expect(requests).toEqual([
      { type: "frame", index: 1 },
      { type: "ack", token: 21 },
    ]);
    await act(async () => resolveAck());
    await tick(239);
    expect(requests).toHaveLength(2);
    await tick(1);
    expect(requests.slice(2)).toEqual([
      { type: "frame", index: 2 },
      { type: "ack", token: 22 },
    ]);
  } finally {
    vi.useRealTimers();
  }
});

it("changes paused GIF speed by keyboard and wheel while keeping opacity and collapsed shift zoom", async () => {
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        layout: gifLayout,
        gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 1000 },
      };
    if (command === "image_zoom") return 108;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  const pin = container.querySelector(".image-window")!;
  const surface = container.querySelector<HTMLElement>(".image-surface")!;
  const rate = () =>
    container.querySelector<HTMLSelectElement>('[aria-label="播放速度"]')!;
  async function wheel(options: WheelEventInit) {
    const event = new WheelEvent("wheel", {
      bubbles: true,
      cancelable: true,
      ...options,
    });
    await act(async () => surface.dispatchEvent(event));
    return event;
  }
  const zoomCalls = () =>
    native.invoke.mock.calls.filter(([command]) => command === "image_zoom");
  await act(async () => button("暂停播放").click());
  expect([...rate().options].map((option) => option.value)).toEqual([
    "0.25",
    "0.5",
    "0.75",
    "1",
    "1.25",
    "1.5",
    "2",
    "3",
    "4",
  ]);
  await pinMagnifierKey(pin, "+", { shiftKey: true });
  expect(rate().value).toBe("1.25");
  await pinMagnifierKey(pin, "+", { code: "NumpadAdd" });
  expect(rate().value).toBe("1.5");
  await pinMagnifierKey(pin, "-", { code: "NumpadSubtract" });
  await pinMagnifierKey(pin, "+", { repeat: true });
  expect((await pinMagnifierKey(rate(), "+")).defaultPrevented).toBe(false);
  expect(
    (await pinMagnifierKey(pin, "+", { isComposing: true })).defaultPrevented,
  ).toBe(false);
  expect(rate().value).toBe("1.25");

  for (let part = 0; part < 4; part += 1)
    expect((await wheel({ deltaY: -10 })).defaultPrevented).toBe(true);
  expect(rate().value).toBe("1.5");
  await wheel({ deltaY: 80, ctrlKey: true });
  expect(surface.style.opacity).toBe("0.95");
  expect(rate().value).toBe("1.5");
  expect((await wheel({ deltaY: -80, shiftKey: true })).defaultPrevented).toBe(
    false,
  );
  await flushFrame();
  expect(zoomCalls()).toHaveLength(0);
  expect(button("播放 GIF")).not.toBeNull();

  await act(async () =>
    pin.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  expect(rate()).toBeNull();
  await pinMagnifierKey(pin, "+");
  expect(container.querySelector(".pin-zoom")?.textContent).toBe("播放速度 2×");
  expect((await wheel({ deltaX: -80, shiftKey: true })).defaultPrevented).toBe(
    true,
  );
  await flushFrame();
  expect(zoomCalls()).toHaveLength(1);
  expect(
    container.querySelector('[aria-label="贴图缩放比例"]')?.textContent,
  ).toBe("108%");
  expect(
    native.invoke.mock.calls.some(([command]) => command === "transform_pin"),
  ).toBe(false);
});

it("toggles pin color filters independently and keeps the source editor mounted", async () => {
  let grayscale = false;
  let inverted = false;
  native.invoke.mockImplementation(
    (command: string, options?: { action?: string }) => {
      if (command === "image_init") return Promise.resolve(image);
      if (command === "transform_pin") {
        if (options?.action === "toggleGrayscale") grayscale = !grayscale;
        if (options?.action === "toggleInvert") inverted = !inverted;
        return Promise.resolve({
          orientation: { quarterTurns: 0, mirrored: false },
          colorFilters: { grayscale, inverted },
          layout: null,
        });
      }
      return Promise.resolve();
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  const canvas = container.querySelector("canvas");
  const content = container.querySelector<HTMLElement>(".image-content")!;
  const filter = () => content.style.getPropertyValue("--pin-color-filter");
  const key = (key: string, ctrlKey = false) =>
    act(async () =>
      picture.dispatchEvent(
        new KeyboardEvent("keydown", { key, ctrlKey, bubbles: true }),
      ),
    );
  await act(async () => picture.dispatchEvent(new Event("load")));
  await key("5");
  expect(native.invoke).toHaveBeenCalledWith("transform_pin", {
    action: "toggleGrayscale",
  });
  expect(filter()).toBe("grayscale(1)");

  await act(async () =>
    picture.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true })),
  );
  await act(async () => button("贴图设置").click());
  expect(button("灰度").getAttribute("aria-pressed")).toBe("true");
  await act(async () => button("反色").click());
  expect(native.invoke).toHaveBeenCalledWith("transform_pin", {
    action: "toggleInvert",
  });
  expect(button("反色").getAttribute("aria-pressed")).toBe("true");
  expect(filter()).toBe("grayscale(1) invert(1)");
  expect(content.style.transform).toBe("");
  expect(button("恢复原方向").disabled).toBe(true);

  await key("c", true);
  expect(native.invoke).toHaveBeenCalledWith("copy_preview", { imageId: "1" });
  await act(async () => button("灰度").click());
  expect(button("灰度").getAttribute("aria-pressed")).toBe("false");
  expect(filter()).toBe("invert(1)");
  await key("6");
  expect(filter()).toBe("");
  expect(container.querySelector("img")).toBe(picture);
  expect(container.querySelector("canvas")).toBe(canvas);
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_init"),
  ).toHaveLength(1);
});

it("keeps the chosen transparent-area background when the pin toolbar closes or the image rotates", async () => {
  native.invoke.mockImplementation((command: string) => {
    if (command === "image_init") return Promise.resolve(image);
    if (command === "transform_pin")
      return Promise.resolve({
        orientation: { quarterTurns: 1, mirrored: false },
        layout: null,
      });
    return Promise.resolve();
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  const canvas = container.querySelector("canvas");
  const surface = container.querySelector(".image-surface")!;
  const background = () => surface.getAttribute("data-pin-background");
  const mode = () =>
    container.querySelector<HTMLSelectElement>(
      'select[aria-label="透明区域背景"]',
    );
  const toggleToolbar = () =>
    act(async () =>
      picture.dispatchEvent(
        new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
      ),
    );
  const setBackground = (value: string) =>
    act(async () => {
      const select = mode()!;
      select.value = value;
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });

  await act(async () => picture.dispatchEvent(new Event("load")));
  expect(background()).toBe("transparent");
  expect(mode()).toBeNull();
  await toggleToolbar();
  await act(async () => button("贴图设置").click());
  expect(mode()?.value).toBe("transparent");

  native.invoke.mockClear();
  await setBackground("checkerboard-dark");
  expect(background()).toBe("checkerboard-dark");
  await setBackground("checkerboard-light");
  expect(background()).toBe("checkerboard-light");
  expect(native.invoke).not.toHaveBeenCalled();

  await toggleToolbar();
  expect(mode()).toBeNull();
  expect(background()).toBe("checkerboard-light");
  await act(async () =>
    picture.dispatchEvent(
      new KeyboardEvent("keydown", { key: "r", bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("transform_pin", {
    action: "rotateClockwise",
  });
  expect(
    container.querySelector<HTMLElement>(".image-content")?.style.transform,
  ).toContain("rotate(90deg)");
  expect(background()).toBe("checkerboard-light");

  await toggleToolbar();
  expect(mode()?.value).toBe("checkerboard-light");
  native.invoke.mockClear();
  await setBackground("transparent");
  expect(background()).toBe("transparent");
  expect(native.invoke).not.toHaveBeenCalled();
  expect(container.querySelector("img")).toBe(picture);
  expect(container.querySelector("canvas")).toBe(canvas);
});

it("does not offer or render a pin background in the capture editor", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const surface = container.querySelector(".image-surface")!;
  expect(surface.hasAttribute("data-pin-background")).toBe(false);
  expect(container.querySelector('[aria-label="透明区域背景"]')).toBeNull();
  expect(container.querySelector('[aria-label="贴图设置"]')).toBeNull();
});

it("starts each new pin with its supplied default and keeps local background changes in that pin", async () => {
  let defaultBackground = "checkerboard-dark";
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? { ...image, pinBackground: defaultBackground }
        : undefined,
    ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { key: "first", pinned: true })),
  );
  const activeBackground = () =>
    container
      .querySelector(".image-surface")
      ?.getAttribute("data-pin-background");
  expect(activeBackground()).toBe("checkerboard-dark");
  const picture = container.querySelector("img")!;
  await act(async () => picture.dispatchEvent(new Event("load")));
  await act(async () =>
    picture.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  await act(async () => button("贴图设置").click());
  const select = container.querySelector<HTMLSelectElement>(
    'select[aria-label="透明区域背景"]',
  )!;
  expect(select.value).toBe("checkerboard-dark");
  await act(async () => {
    select.value = "transparent";
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
  expect(activeBackground()).toBe("transparent");

  defaultBackground = "checkerboard-light";
  await act(async () =>
    root.render(createElement(ImageWindow, { key: "second", pinned: true })),
  );
  expect(activeBackground()).toBe("checkerboard-light");
});

it("sets per-pin stacking, passthrough and visibility from pin settings", async () => {
  native.invoke.mockImplementation(
    (command: string, options?: { action?: string }) => {
      if (command === "image_init")
        return Promise.resolve({ ...image, alwaysOnTop: true });
      if (command === "set_pin_behavior") {
        return Promise.resolve(
          options?.action === "toggleAlwaysOnTop" ? false : null,
        );
      }
      return Promise.resolve();
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img");
  await act(async () => picture?.dispatchEvent(new Event("load")));
  await act(async () =>
    picture?.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true })),
  );
  await act(async () => button("贴图设置").click());
  const onTop = button("置顶");
  expect(onTop.getAttribute("aria-pressed")).toBe("true");
  await act(async () => onTop.click());
  expect(native.invoke).toHaveBeenCalledWith("set_pin_behavior", {
    action: "toggleAlwaysOnTop",
  });
  expect(onTop.getAttribute("aria-pressed")).toBe("false");
  const passthrough = button("点击穿透");
  expect(passthrough.title).toContain("恢复点击");
  await act(async () => passthrough.click());
  expect(native.invoke).toHaveBeenCalledWith("set_pin_behavior", {
    action: "clickThrough",
  });
  await act(async () => button("贴图设置").click());
  await act(async () => button("隐藏贴图").click());
  expect(native.invoke).toHaveBeenCalledWith("set_pin_behavior", {
    action: "hide",
  });
  expect(
    native.invoke.mock.calls.some(([command]) => command === "close_image"),
  ).toBe(false);
  expect(container.querySelector("img")).toBe(picture);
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
  expect(button("滚动截图").nextElementSibling).toBe(button("完成"));
  expect(container.querySelector('[aria-label="复制"]')).toBeNull();
  expect(container.querySelector('[aria-label="标注工具"]')).toBeNull();
  expect(container.querySelectorAll('[aria-label="保存"]')).toHaveLength(1);
  expect(container.querySelector('[aria-label="保存 PNG"]')).toBeNull();
  expect(container.querySelector('[aria-label="保存 JPG"]')).toBeNull();
  await act(async () => button("保存").click());
  expect(native.invoke).toHaveBeenCalledWith("save_preview", {
    imageId: "1",
    timestamp: expect.stringMatching(/^\d{14}$/),
  });
  expect(container.textContent).not.toContain("图片已保存");
  expect(container.querySelector("img")).not.toBeNull();
  native.invoke.mockImplementation((command: string) =>
    command === "save_preview"
      ? Promise.reject("disk full")
      : Promise.resolve(),
  );
  await act(async () => button("保存").click());
  expect(container.querySelector('[role="alert"]')?.textContent).toBe(
    "disk full",
  );
  expect(container.textContent).not.toContain("图片已保存");
  expect(container.querySelector("img")).not.toBeNull();
});

it.each([false, true])(
  "quick saves on the local shortcut while retaining the image when pinned=%s",
  async (pinned) => {
    const path = "/home/test/Downloads/Pinora/Pinora_20261205100102.png";
    native.invoke.mockImplementation((command: string) =>
      Promise.resolve(
        command === "image_init"
          ? image
          : command === "quick_save_preview"
            ? path
            : undefined,
      ),
    );
    await act(async () => root.render(createElement(ImageWindow, { pinned })));
    const preview = container.querySelector("img");
    await act(async () => preview?.dispatchEvent(new Event("load")));
    await act(async () => {
      for (const repeat of [false, true]) {
        preview?.dispatchEvent(
          new KeyboardEvent("keydown", {
            key: "S",
            metaKey: true,
            shiftKey: true,
            repeat,
            bubbles: true,
          }),
        );
      }
    });
    expect(native.invoke).toHaveBeenCalledWith("quick_save_preview", {
      imageId: "1",
      timestamp: expect.stringMatching(/^\d{14}$/),
    });
    expect(
      native.invoke.mock.calls.filter(
        ([command]) => command === "quick_save_preview",
      ),
    ).toHaveLength(1);
    expect(
      container.querySelector('output, [role="status"]')?.textContent,
    ).toContain(path);
    expect(container.querySelector("img")).toBe(preview);
    expect(native.invoke).not.toHaveBeenCalledWith(
      "close_image",
      expect.anything(),
    );
    if (!pinned) {
      await act(async () =>
        button("保存").dispatchEvent(
          new MouseEvent("click", { bubbles: true, shiftKey: true }),
        ),
      );
      expect(
        native.invoke.mock.calls.filter(
          ([command]) => command === "quick_save_preview",
        ),
      ).toHaveLength(2);
    }
  },
);

it("opens the offline scan mode from the image text tools", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  await act(async () => button("识别文字").click());
  await act(async () => button("扫描二维码或条码").click());
  expect(native.invoke).toHaveBeenCalledWith("open_ocr", {
    imageId: "1",
    mode: "barcode",
  });
});

it("clears a saved screenshot when native retires its editor", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "save_preview" ? true : undefined),
  );
  await act(async () => button("保存").click());
  expect(container.textContent).not.toContain("图片已保存");
  const retired = events.handlers.get("pinora://preview-changed") as
    ((event: { payload: string }) => void) | undefined;
  await act(async () => retired?.({ payload: "2" }));
  expect(container.querySelector("img")).toBeNull();
  expect(native.invoke).toHaveBeenCalledWith("image_init", {
    clearedGeneration: "2",
  });
  expect(native.invoke.mock.calls.map(([command]) => command)).not.toContain(
    "close_image",
  );
});

it("uses the selected style and reports a preference write failure in the editor", async () => {
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        annotationPreferences: {
          ...DEFAULT_ANNOTATION_PREFERENCES,
          lineWidth: 13,
        },
        annotationPreferenceWarning:
          "无法保存标注偏好。当前截图仍使用所选样式。",
      };
    if (command === "image_ready") return "shape";
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  expect(button("形状").getAttribute("aria-pressed")).toBe("true");
  expect(
    container.querySelector<HTMLInputElement>('[aria-label="标注线宽"]')?.value,
  ).toBe("13");
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "无法保存标注偏好",
  );
});

it("renders the selected annotation state before the native editor is shown", async () => {
  let showEditor: ((action: string) => void) | undefined;
  native.invoke.mockImplementation((command: string) => {
    if (command === "image_init")
      return Promise.resolve({ ...image, initialAction: "step-uppercase" });
    if (command === "image_ready")
      return new Promise<string>((resolve) => (showEditor = resolve));
    return Promise.resolve();
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  expect(showEditor).toBeDefined();
  const toolbar = container.querySelector('[role="toolbar"]');
  expect(toolbar?.getAttribute("aria-label")).toBe("截图操作栏");
  expect(button("步骤标记").getAttribute("aria-pressed")).toBe("true");
  expect(button("A B C").getAttribute("aria-pressed")).toBe("true");
  expect(native.invoke).not.toHaveBeenCalledWith("begin_annotations", {
    imageId: "1",
  });
  await act(async () => showEditor?.("step-uppercase"));
  expect(container.querySelector('[role="toolbar"]')).toBe(toolbar);
  expect(button("步骤标记").getAttribute("aria-pressed")).toBe("true");
  expect(button("A B C").getAttribute("aria-pressed")).toBe("true");
  expect(native.invoke).toHaveBeenCalledWith("begin_annotations", {
    imageId: "1",
  });
});

it("keeps the editor color picker in sync while color edits stay out of image shortcuts", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  const trigger = button("标注颜色");
  expect(trigger.textContent).toBe("");
  expect(document.querySelector(".annotation-color-hex")).toBeNull();
  await act(async () => trigger.click());
  const picker = document.querySelector<HTMLInputElement>(
    '[aria-label="选择标注颜色"]',
  )!;
  const hex = document.querySelector<HTMLInputElement>(
    ".annotation-color-hex",
  )!;
  const setValue = (input: HTMLInputElement, value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(input, value);
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });
  await setValue(picker, "#117733");
  expect(hex.value).toBe("#117733");
  expect(native.invoke).toHaveBeenCalledWith("save_annotation_preferences", {
    updates: [{ shapeColors: { arrow: "#117733" } }],
  });
  await act(async () => hex.focus());
  await setValue(hex, "#bad");
  await act(async () => {
    for (const key of ["Enter", "c"]) {
      hex.dispatchEvent(
        new KeyboardEvent("keydown", {
          key,
          ctrlKey: true,
          bubbles: true,
          cancelable: true,
        }),
      );
    }
  });
  expect(hex.value).toBe("#117733");
  expect(document.activeElement).toBe(hex);
  await act(async () =>
    hex.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
  expect(document.querySelector(".annotation-color-picker")).toBeNull();
  expect(document.activeElement).toBe(trigger);
  expect(native.invoke).not.toHaveBeenCalledWith(
    "copy_preview",
    expect.anything(),
  );
  expect(native.invoke).not.toHaveBeenCalledWith(
    "close_image",
    expect.anything(),
  );
});

it("uploads from the initial selection action and offers a dismissible copy fallback", async () => {
  let copied!: () => void;
  const url = "https://microbin.example.com/file/example";
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return image;
    if (command === "image_ready") return "upload";
    if (command === "upload_image")
      return { url, copied: false, copyFailed: true };
    if (command === "copy_image_host_link")
      return new Promise<void>((resolve) => {
        copied = resolve;
      });
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  expect(native.invoke).toHaveBeenCalledWith("upload_image", {
    imageId: "1",
    timestamp: expect.stringMatching(/^\d{14}$/),
  });
  expect(container.textContent).toContain("图片已上传，可从这里复制链接");
  expect(
    container.querySelector<HTMLInputElement>('[aria-label="已上传的图片链接"]')
      ?.value,
  ).toBe(url);
  await act(async () => button("复制图片链接").click());
  expect(native.invoke).toHaveBeenCalledWith("copy_image_host_link", {
    imageId: "1",
    url,
    format: "url",
  });
  expect((button("完成") as HTMLButtonElement).disabled).toBe(true);
  await act(async () => button("完成").click());
  expect(native.invoke.mock.calls.map(([command]) => command)).not.toContain(
    "close_image",
  );
  await act(async () => copied());
  expect(container.textContent).toContain("已复制图片链接");
  await act(async () => button("关闭上传结果").click());
  expect(container.querySelector('[aria-label="已上传的图片链接"]')).toBeNull();
  expect(container.querySelector("img")).not.toBeNull();
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "upload_image"),
  ).toHaveLength(1);
});

it("closes a pin on Escape when its upload fallback is hidden", async () => {
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return { ...image, imageId: "pin-1" };
    if (command === "upload_image")
      return {
        url: "https://example.com/file/image",
        copied: false,
        copyFailed: false,
      };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const surface = container.querySelector(".image-window")!;
  const toggleToolbar = () =>
    surface.dispatchEvent(
      new MouseEvent("contextmenu", {
        bubbles: true,
        cancelable: true,
      }),
    );
  await act(async () => toggleToolbar());
  expect(container.querySelector('[aria-label="滚动截图"]')).toBeNull();
  await act(async () => button("上传到图床").click());
  expect(
    container.querySelector('[aria-label="已上传的图片链接"]'),
  ).not.toBeNull();
  await act(async () => toggleToolbar());
  expect(container.querySelector('[aria-label="已上传的图片链接"]')).toBeNull();
  await act(async () =>
    surface.dispatchEvent(
      new KeyboardEvent("keydown", {
        bubbles: true,
        key: "Escape",
      }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("close_image");
});

it.each(["close", "group switch"])(
  "keeps a pin's live text edit, history and opacity through a %s",
  async (reason) => {
    mockAnnotationCanvas();
    const hasWindowFocus = vi.spyOn(document, "hasFocus").mockReturnValue(true);
    native.invoke.mockImplementation(
      async (command: string, args?: unknown) => {
        if (command === "image_init") return { ...image, layout: gifLayout };
        if (command === "close_image" && !args) {
          (document.activeElement as HTMLElement).blur();
          emitPinEvent("pin-closed");
        }
      },
    );
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const original = container.querySelector("img")!;
    await act(async () => original.dispatchEvent(new Event("load")));
    const surface = container.querySelector<HTMLElement>(".image-surface")!;
    await act(async () =>
      surface.dispatchEvent(
        new WheelEvent("wheel", { bubbles: true, deltaY: 12, ctrlKey: true }),
      ),
    );
    expect(surface.style.opacity).toBe("0.95");
    const canvas = await drawRectangle();
    expect(button("撤销标注").disabled).toBe(false);
    await act(async () => button("文字").click());
    await act(async () =>
      canvas.dispatchEvent(
        new MouseEvent("pointerdown", {
          bubbles: true,
          button: 0,
          clientX: 10,
          clientY: 10,
        }),
      ),
    );
    const input = container.querySelector<HTMLTextAreaElement>(
      'textarea[aria-label="标注文字"]',
    )!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLTextAreaElement.prototype,
        "value",
      )?.set?.call(input, "待继续编辑");
      input.dispatchEvent(new Event("input", { bubbles: true }));
      input.focus();
    });
    expect(document.activeElement).toBe(input);
    if (reason === "close") {
      await act(async () => emitPinEvent("close-requested"));
      expect(
        native.invoke.mock.calls.filter(
          ([command]) => command === "close_image",
        ),
      ).toEqual([["close_image", { acknowledge: true }], ["close_image"]]);
    } else {
      hasWindowFocus.mockReturnValue(false);
      await act(async () => input.blur());
      expect(container.querySelector("textarea")).toBe(input);
      await act(async () => emitPinGroupEvent(true));
    }
    expect(document.activeElement).toBe(document.body);
    expect(
      container.querySelector(".image-window")!.hasAttribute("inert"),
    ).toBe(true);
    expect(container.querySelector("textarea")).toBe(input);
    expect(native.invoke).not.toHaveBeenCalledWith(
      "commit_annotations",
      expect.anything(),
    );
    hasWindowFocus.mockReturnValue(true);
    await act(async () => {
      if (reason === "close") emitPinEvent("pin-restored");
      else emitPinGroupEvent(false);
    });
    expect(document.activeElement).toBe(input);
    expect(input.value).toBe("待继续编辑");
    expect(container.querySelector("img")).toBe(original);
    expect(container.querySelector("canvas")).toBe(canvas);
    expect(surface.style.opacity).toBe("0.95");
    expect(button("撤销标注").disabled).toBe(false);
  },
);

it.each([true, false])(
  "limits Shift+Escape permanent close to eligible pins (GIF: %s)",
  async (gif) => {
    vi.spyOn(document, "hidden", "get").mockReturnValue(false);
    native.invoke.mockImplementation(async (command: string) => {
      if (command === "image_init")
        return {
          ...image,
          layout: gifLayout,
          ...(gif && {
            gifAnimation: { frameCount: 2, repeat: null, firstDelayMs: 60_000 },
          }),
        };
    });
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () =>
      container.querySelector("img")!.dispatchEvent(new Event("load")),
    );
    const pin = container.querySelector(".image-window")!;
    const ignored: KeyboardEventInit[] = [
      { isComposing: true },
      { ctrlKey: true },
      { altKey: true },
      { metaKey: true },
      { repeat: true },
    ];
    for (const modifiers of ignored)
      await pinMagnifierKey(pin, "Escape", { shiftKey: true, ...modifiers });
    const input = document.createElement("input");
    pin.append(input);
    await pinMagnifierKey(input, "Escape", { shiftKey: true });
    input.remove();
    expect(
      native.invoke.mock.calls.filter(([command]) => command === "close_image"),
    ).toEqual([]);
    expect(
      (await pinMagnifierKey(pin, "Escape", { shiftKey: true }))
        .defaultPrevented,
    ).toBe(true);
    expect(
      native.invoke.mock.calls.filter(([command]) => command === "close_image"),
    ).toEqual([["close_image", { discard: true }]]);
  },
);

it("keeps the toolbar busy until output ends and can pin and close without the main window", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  let done: (() => void) | undefined;
  native.invoke.mockImplementation((command: string) =>
    command === "save_preview"
      ? new Promise<void>((resolve) => {
          done = resolve;
        })
      : Promise.resolve(),
  );
  await act(async () => {
    button("保存").click();
    button("保存").click();
  });
  expect(button("完成").disabled).toBe(true);
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "save_preview"),
  ).toHaveLength(1);
  await act(async () => done?.());
  await act(async () => button("贴图").click());
  expect(native.invoke).toHaveBeenCalledWith("pin_preview", { imageId: "1" });
  await act(async () => button("完成").click());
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
  await act(async () => button("完成").click());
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
  await act(async () => button("完成").click());
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  await act(async () => rejectClose?.("旧截图关闭失败"));
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(container.textContent).not.toContain("不复制直接完成");
  await act(async () => button("完成").click());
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
    button("完成").click();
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
  await act(async () => button("完成").click());
  expect(container.querySelector('[role="alert"]')?.textContent).toBe(
    "剪贴板不可用",
  );
  expect(button("完成").disabled).toBe(false);
  fail = false;
  await act(async () => button("完成").click());
  expect(native.invoke).toHaveBeenLastCalledWith("close_image", {
    imageId: "1",
    skipCopy: false,
  });
  fail = true;
  await act(async () => button("完成").click());
  await act(async () => button("不复制直接完成").click());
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
  await act(async () => button("不复制直接完成").click());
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
  expect(container.textContent).not.toContain("不复制直接完成");
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "image_init" ? image : undefined),
  );
  await act(async () => button("重新读取").click());
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "first",
  );
  await act(async () => button("完成").click());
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
  await act(async () => button("完成").click());
  expect(native.invoke).toHaveBeenLastCalledWith("close_image", {
    imageId: "2",
    skipCopy: false,
  });
});

it("keeps a pin image-only, drags after movement, and uses the shared toolbar on right click", async () => {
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
  expect(native.invoke).toHaveBeenCalledWith("set_image_toolbar", {
    open: true,
  });
  expect(container.querySelector('[role="toolbar"]')).not.toBeNull();
  expect(native.invoke).not.toHaveBeenCalledWith("image_context_menu");
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
});

it("refreshes the saved annotation menu when a pin toolbar is reopened", async () => {
  const layout = {
    window: [0, 0, 400, 180],
    image: [0, 0, 200, 100],
    toolbar: [0, 100, 352, 36],
  };
  let preferences = DEFAULT_ANNOTATION_PREFERENCES;
  native.invoke.mockImplementation(
    (command: string, args?: { open: boolean }) =>
      Promise.resolve(
        command === "image_init"
          ? image
          : command === "set_image_toolbar" && args?.open
            ? { ...layout, annotationPreferences: preferences }
            : null,
      ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const toggleToolbar = () =>
    container.firstElementChild?.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    );
  await act(async () => toggleToolbar());
  expect(container.querySelector('[aria-label="形状选项"]')).not.toBeNull();
  await act(async () => toggleToolbar());
  preferences = { ...preferences, defaultMenu: "text", fontSize: 48 };
  await act(async () => toggleToolbar());
  expect(container.querySelector('[aria-label="形状选项"]')).toBeNull();
  expect(
    container.querySelector('[aria-label="文字选项"] [aria-label="粗体"]'),
  ).not.toBeNull();
  expect(
    container.querySelector<HTMLInputElement>('[aria-label="标注字号"]')?.value,
  ).toBe("48");
});

it("coalesces pending style changes and waits for them when closing a busy pin from the OS", async () => {
  const saves: (() => void)[] = [];
  let finishCopy!: () => void;
  native.invoke.mockImplementation((command: string) => {
    if (command === "save_annotation_preferences")
      return new Promise<void>((resolve) => saves.push(resolve));
    if (command === "copy_preview")
      return new Promise<void>((resolve) => {
        finishCopy = resolve;
      });
    return Promise.resolve(command === "image_init" ? image : undefined);
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.firstElementChild?.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  await act(async () => button("方框").click());
  await act(async () => button("直线").click());
  await act(async () => button("椭圆").click());
  await act(async () =>
    container.firstElementChild?.dispatchEvent(
      new KeyboardEvent("keydown", { key: "c", ctrlKey: true, bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("copy_preview", { imageId: "1" });
  await act(async () => emitPinEvent("close-requested"));
  expect(native.invoke).toHaveBeenCalledWith("close_image", {
    acknowledge: true,
  });
  await act(async () => finishCopy());
  expect(saves).toHaveLength(1);
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
  await act(async () => saves[0]());
  expect(saves).toHaveLength(2);
  expect(native.invoke).toHaveBeenLastCalledWith(
    "save_annotation_preferences",
    {
      updates: [{ shape: "ellipse" }],
    },
  );
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
  await act(async () => saves[1]());
  expect(native.invoke).toHaveBeenCalledWith("close_image");
});

it("completes an already requested close when temporary hiding arrives during a preference save", async () => {
  let finishSave!: () => void;
  const save = new Promise<void>((resolve) => {
    finishSave = resolve;
  });
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return { ...image, layout: gifLayout };
    if (command === "save_annotation_preferences") return save;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () => button("方框").click());
  expect(native.invoke).toHaveBeenCalledWith("save_annotation_preferences", {
    updates: [{ shape: "rectangle" }],
  });
  await act(async () => emitPinEvent("close-requested"));
  expect(native.invoke).toHaveBeenCalledWith("close_image", {
    acknowledge: true,
  });
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
  await act(async () => emitTemporaryPinEvent(true));
  await act(async () => finishSave());
  expect(native.invoke).toHaveBeenCalledWith("close_image");
});

it.each(["temporary", "inactive", "closed"] as const)(
  "completes a queued native close after busy work only when the pin is %s",
  async (reason) => {
    let finishCopy!: () => void;
    const pending = new Promise<void>((resolve) => {
      finishCopy = resolve;
    });
    native.invoke.mockImplementation(async (command: string) => {
      if (command === "image_init") return image;
      if (command === "copy_preview") return pending;
    });
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const pin = container.querySelector(".image-window")!;
    await act(async () =>
      container.querySelector("img")!.dispatchEvent(new Event("load")),
    );
    await pinMagnifierKey(pin, "c", { ctrlKey: true });
    expect(native.invoke).toHaveBeenCalledWith("copy_preview", {
      imageId: "1",
    });
    await act(async () => emitPinEvent("close-requested"));
    const closeCalls = () =>
      native.invoke.mock.calls.filter(([command]) => command === "close_image");
    const acknowledged = ["close_image", { acknowledge: true }];
    expect(closeCalls()).toEqual([acknowledged]);

    await act(async () => {
      emitTemporaryPinEvent(true);
      if (reason === "inactive") emitPinGroupEvent(true);
      if (reason === "closed") emitPinEvent("pin-closed");
    });
    expect(pin.hasAttribute("inert")).toBe(true);
    await act(async () => finishCopy());
    await pinMagnifierKey(pin, "c", { ctrlKey: true });
    expect(
      native.invoke.mock.calls.filter(
        ([command]) => command === "copy_preview",
      ),
    ).toHaveLength(1);
    expect(closeCalls()).toEqual(
      reason === "temporary" ? [acknowledged, ["close_image"]] : [acknowledged],
    );
  },
);

it("accepts an own native close that arrives after temporary hiding", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const pin = container.querySelector(".image-window")!;
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  await act(async () => emitTemporaryPinEvent(true));
  expect(pin.hasAttribute("inert")).toBe(true);
  const closeCalls = () =>
    native.invoke.mock.calls.filter(([command]) => command === "close_image");
  await pinMagnifierKey(pin, "Escape");
  await act(async () => emitPinEvent("close-requested", "pin-other"));
  expect(closeCalls()).toEqual([]);
  await act(async () => emitPinEvent("close-requested"));
  expect(closeCalls()).toEqual([
    ["close_image", { acknowledge: true }],
    ["close_image"],
  ]);
});

it("retains distinct shape color deltas during a pending preference save", async () => {
  const saves: (() => void)[] = [];
  native.invoke.mockImplementation((command: string) => {
    if (command === "save_annotation_preferences")
      return new Promise<void>((resolve) => saves.push(resolve));
    if (command === "image_init")
      return Promise.resolve({
        ...image,
        annotationPreferences: {
          ...DEFAULT_ANNOTATION_PREFERENCES,
          shapeColors: { line: "#226644" },
        },
      });
    return Promise.resolve(undefined);
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  const pick = async (label: string) => {
    await act(async () => button("标注颜色").click());
    await act(async () =>
      document
        .querySelector<HTMLButtonElement>(`[aria-label="${label}"]`)!
        .click(),
    );
  };
  await act(async () => button("方框").click());
  expect(saves).toHaveLength(1);
  await pick("紫色");
  await act(async () => button("椭圆").click());
  await pick("蓝色");
  await act(async () => button("方框").click());
  await pick("黄色");
  expect(saves).toHaveLength(1);
  await act(async () => saves[0]());
  expect(saves).toHaveLength(2);
  const updates = native.invoke.mock.calls
    .filter(([command]) => command === "save_annotation_preferences")
    .map(([, payload]) => payload.updates);
  expect(updates[0]).toEqual([{ shape: "rectangle" }]);
  expect(updates[1]).toHaveLength(2);
  expect(updates[1]).toEqual(
    expect.arrayContaining([
      { shape: "rectangle" },
      { shapeColors: { rectangle: "#ffcc00", ellipse: "#007aff" } },
    ]),
  );
  await act(async () => saves[1]());
  await act(async () => button("直线").click());
  const swatch = button("标注颜色").querySelector<HTMLElement>(
    ".annotation-color-swatch",
  )!;
  expect(swatch.style.backgroundColor).toBe("rgb(34, 102, 68)");
  await act(async () => saves[2]());
});

it("keeps the pin toolbar usable when OCR reports a recoverable error", async () => {
  let ocrReady = false;
  native.invoke.mockImplementation((command: string) => {
    if (command === "open_ocr" && !ocrReady)
      return Promise.reject(new Error("文字识别正在进行，请稍后重试。"));
    return Promise.resolve(command === "image_init" ? image : undefined);
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.firstElementChild?.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  await openTextTool("OCR");
  expect(
    container.querySelector(".image-feedback [role='alert']")?.textContent,
  ).toContain("请稍后重试");
  expect(container.querySelector(".pin-error")).toBeNull();
  expect(button("识别文字").disabled).toBe(false);
  ocrReady = true;
  await openTextTool("OCR");
  expect(native.invoke).toHaveBeenLastCalledWith("open_ocr", { imageId: "1" });
});

it("keeps the editor open to show a style save failure during Done", async () => {
  let rejectSave!: (error: Error) => void;
  native.invoke.mockImplementation((command: string) => {
    if (command === "save_annotation_preferences")
      return new Promise((_, reject) => {
        rejectSave = reject;
      });
    return Promise.resolve(command === "image_init" ? image : undefined);
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () => button("方框").click());
  await act(async () => button("完成").click());
  await act(async () => rejectSave(new Error("settings write failed")));
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "settings write failed",
  );
  expect(native.invoke).not.toHaveBeenCalledWith(
    "close_image",
    expect.anything(),
  );
  await act(async () => button("完成").click());
  expect(native.invoke).toHaveBeenCalledWith("close_image", {
    imageId: "1",
    skipCopy: false,
  });
});

async function openPinZoom() {
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  await act(async () =>
    container
      .querySelector(".image-window")!
      .dispatchEvent(
        new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
      ),
  );
  await act(async () => button("贴图设置").click());
  return container.querySelector<HTMLFormElement>(".pin-precise-zoom")!;
}

async function enterPinZoom(form: HTMLFormElement, value: string) {
  const input = form.querySelector("input")!;
  await act(async () => {
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(input, value);
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
  return input;
}

function thumbnailRestoreButton() {
  return container.querySelector<HTMLButtonElement>(".pin-thumbnail-restore");
}

async function openPinColor(bounds: DOMRect) {
  const picture = container.querySelector("img")!;
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue(bounds);
  await act(async () => button("取色").click());
  return container.querySelector<HTMLDivElement>(".pin-color-overlay")!;
}

function colorCardInput() {
  return container.querySelector<HTMLInputElement>('[aria-label="色卡颜色值"]');
}

function enterColorCard(color: string) {
  return act(async () => {
    const input = colorCardInput()!;
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(input, color);
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
}

const colorCardImage = {
  ...image,
  width: 160,
  colorCard: [18, 52, 86] as const,
};

it("keeps ordinary pin settings free of color-card controls", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  expect(colorCardInput()).toBeNull();
});

it.each([
  { mode: "ordinary", preview: {} },
  { mode: "whole thumbnail", preview: { thumbnail: true } },
  {
    mode: "region thumbnail",
    preview: {
      thumbnail: true,
      thumbnailRegion: { x: 8, y: 4, width: 20, height: 40 },
    },
  },
])(
  "copies original text only by its explicit shortcuts and toolbar action in a $mode pin",
  async ({ preview }) => {
    native.invoke.mockImplementation(async (command: string) => {
      if (command === "image_init")
        return { ...image, ...preview, canCopySourceText: true };
    });
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    await act(async () =>
      container.querySelector("img")!.dispatchEvent(new Event("load")),
    );
    const pin = container.querySelector(".image-window")!;
    const key = (options: KeyboardEventInit) =>
      pinMagnifierKey(pin, "c", options);
    expect((await key({ ctrlKey: true })).defaultPrevented).toBe(true);
    expect(
      (await key({ metaKey: true, shiftKey: true })).defaultPrevented,
    ).toBe(true);
    expect(
      container.querySelector('.pin-color-magnifier-feedback[role="status"]')
        ?.textContent,
    ).toBe("已复制原文。");
    expect(
      (await key({ ctrlKey: true, shiftKey: true })).defaultPrevented,
    ).toBe(true);
    await act(async () =>
      pin.dispatchEvent(
        new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
      ),
    );
    const copy = button("复制原文");
    expect(copy.getAttribute("aria-keyshortcuts")).toBe(
      "Control+Shift+C Meta+Shift+C",
    );
    await act(async () => copy.click());
    expect(
      container.querySelector(".image-feedback [role='status']")?.textContent,
    ).toBe("已复制原文。");
    expect(
      native.invoke.mock.calls.filter(
        ([command]) => command === "copy_preview",
      ),
    ).toEqual([
      ["copy_preview", { imageId: "1" }],
      ["copy_preview", { imageId: "1", sourceText: true }],
      ["copy_preview", { imageId: "1", sourceText: true }],
      ["copy_preview", { imageId: "1", sourceText: true }],
    ]);
  },
);

it("keeps legacy image copying and refreshes source-copy capability from native metadata", async () => {
  let enabled: true | undefined;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return { ...image, ...(enabled && { canCopySourceText: enabled }) };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const pin = container.querySelector<HTMLDivElement>(".image-window")!;
  const shortcut = () =>
    pinMagnifierKey(pin, "C", { ctrlKey: true, shiftKey: true });
  const copy = () => container.querySelector('[aria-label="复制原文"]');
  const refresh = () =>
    act(async () => events.handlers.get("pinora://preview-changed")?.());
  expect(copy()).toBeNull();
  await shortcut();
  enabled = true;
  await refresh();
  expect(copy()).not.toBeNull();
  await shortcut();
  enabled = undefined;
  await refresh();
  expect(copy()).toBeNull();
  await shortcut();
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "copy_preview"),
  ).toEqual([
    ["copy_preview", { imageId: "1" }],
    ["copy_preview", { imageId: "1", sourceText: true }],
    ["copy_preview", { imageId: "1" }],
  ]);
});

it("leaves text editing, selected text and active picking or cropping in charge of their keyboard events", async () => {
  mockAnnotationCanvas();
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return { ...image, canCopySourceText: true };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const zoom = await openPinZoom();
  const pin = container.querySelector<HTMLDivElement>(".image-window")!;
  const shortcut = (target: Element = pin, modifiers: KeyboardEventInit = {}) =>
    pinMagnifierKey(target, "C", {
      ctrlKey: true,
      shiftKey: true,
      ...modifiers,
    });
  const input = zoom.querySelector("input")!;
  await act(async () => input.focus());
  expect((await shortcut(input)).defaultPrevented).toBe(false);
  expect((await shortcut(pin, { isComposing: true })).defaultPrevented).toBe(
    false,
  );
  expect((await shortcut(pin, { repeat: true })).defaultPrevented).toBe(false);
  expect((await shortcut(pin, { altKey: true })).defaultPrevented).toBe(false);

  const selection = document.getSelection()!;
  const range = document.createRange();
  selection.removeAllRanges();
  range.selectNodeContents(button("复制原文"));
  selection.addRange(range);
  try {
    expect(selection.isCollapsed).toBe(false);
    expect((await shortcut()).defaultPrevented).toBe(false);
  } finally {
    selection.removeAllRanges();
  }

  const bounds = new DOMRect(0, 0, 200, 100);
  const picture = container.querySelector("img")!;
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue(bounds);
  vi.spyOn(picture, "complete", "get").mockReturnValue(true);
  await act(async () => pin.focus());
  await pinMagnifierPointer(picture, "pointermove", 10, 10);
  await pinMagnifierKey(pin, "Alt", { altKey: true });
  expect(pinMagnifierCanvas()).not.toBeNull();
  expect((await shortcut()).defaultPrevented).toBe(false);
  const color = await openPinColor(bounds);
  expect((await shortcut(color)).defaultPrevented).toBe(false);
  await pinMagnifierKey(color, "Escape");
  const crop = await openPinCrop(bounds);
  expect((await shortcut(crop)).defaultPrevented).toBe(false);
  await pinMagnifierKey(crop, "Escape");
  expect(
    native.invoke.mock.calls.some(([command]) => command === "copy_preview"),
  ).toBe(false);
  expect((await shortcut()).defaultPrevented).toBe(true);
  expect(native.invoke).toHaveBeenCalledWith("copy_preview", {
    imageId: "1",
    sourceText: true,
  });
});

it("reports a failed source text copy on a compact pin and allows a retry", async () => {
  let rejectCopy!: (error: Error) => void;
  const pending = new Promise<never>((_, reject) => {
    rejectCopy = reject;
  });
  let fail = true;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return { ...image, thumbnail: true, canCopySourceText: true };
    if (command === "copy_preview" && fail) return pending;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  const pin = container.querySelector(".image-window")!;
  const shortcut = () =>
    pinMagnifierKey(pin, "C", { ctrlKey: true, shiftKey: true });
  expect((await shortcut()).defaultPrevented).toBe(true);
  expect((await shortcut()).defaultPrevented).toBe(false);
  await act(async () => rejectCopy(new Error("剪贴板暂时无法写入")));
  expect(
    container.querySelector('.pin-color-magnifier-feedback[role="alert"]')
      ?.textContent,
  ).toContain("剪贴板暂时无法写入");
  expect(container.querySelector(".pin-error")).toBeNull();
  fail = false;
  expect((await shortcut()).defaultPrevented).toBe(true);
  expect(
    container.querySelector('.pin-color-magnifier-feedback[role="status"]')
      ?.textContent,
  ).toBe("已复制原文。");
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "copy_preview"),
  ).toEqual([
    ["copy_preview", { imageId: "1", sourceText: true }],
    ["copy_preview", { imageId: "1", sourceText: true }],
  ]);
});

it("keeps source-copy toolbar focus available for retrying after a pending write fails", async () => {
  let rejectCopy!: (error: Error) => void;
  const pending = new Promise<never>((_, reject) => {
    rejectCopy = reject;
  });
  let writePending = true;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return { ...image, canCopySourceText: true };
    if (command === "copy_preview" && writePending) return pending;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const copy = button("复制原文");
  await act(async () => {
    copy.focus();
    copy.click();
  });
  expect(copy.disabled).toBe(false);
  expect(copy.getAttribute("aria-disabled")).toBe("true");
  expect(document.activeElement).toBe(copy);
  await act(async () => copy.click());
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "copy_preview"),
  ).toHaveLength(1);
  await act(async () => rejectCopy(new Error("剪贴板暂时无法写入")));
  expect(copy.getAttribute("aria-disabled")).toBe("false");
  expect(document.activeElement).toBe(copy);
  writePending = false;
  await act(async () => copy.click());
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "copy_preview"),
  ).toHaveLength(2);
});

it("updates the same color card without another readiness handshake or a stale metadata reload", async () => {
  vi.spyOn(HTMLImageElement.prototype, "naturalWidth", "get").mockReturnValue(
    colorCardImage.width,
  );
  const originalImage = {
    ...colorCardImage,
    orientation: { quarterTurns: 1, mirrored: true },
  };
  let started = false;
  let resolveOldInit!: (result: typeof originalImage) => void;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") {
      if (!started) {
        started = true;
        return originalImage;
      }
      return new Promise<typeof originalImage>((resolve) => {
        resolveOldInit = resolve;
      });
    }
    if (command === "transform_pin")
      return { colorCard: { rgb: [17, 34, 51], pngBase64: "recolored" } };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const picture = container.querySelector("img")!;
  expect(colorCardInput()?.value).toBe("#123456");
  const hsl = container.querySelector<HTMLInputElement>(
    '[aria-label="色卡 HSL"]',
  )!;
  expect(hsl.readOnly).toBe(true);
  expect(hsl.value).toBe("210° · 65.4% · 20.4%");
  const transformed = picture.parentElement?.style.transform;
  expect(transformed).toContain("rotate(90deg)");
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  await enterColorCard("#123");
  expect(hsl.value).toBe("210° · 65.4% · 20.4%");
  const enter = new KeyboardEvent("keydown", {
    key: "Enter",
    bubbles: true,
    cancelable: true,
  });
  await act(async () => {
    hsl.focus();
    hsl.dispatchEvent(enter);
    hsl.dispatchEvent(
      new KeyboardEvent("keydown", { key: "c", ctrlKey: true, bubbles: true }),
    );
  });
  expect(enter.defaultPrevented).toBe(true);
  expect(native.invoke).not.toHaveBeenCalledWith(
    "transform_pin",
    expect.anything(),
  );
  await act(async () => button("应用色卡颜色").click());
  expect(native.invoke).toHaveBeenCalledWith("transform_pin", {
    imageId: "1",
    colorCard: { rgb: [17, 34, 51] },
  });
  await act(async () => resolveOldInit(originalImage));
  expect(colorCardInput()?.value).toBe("#112233");
  expect(hsl.value).toBe("210° · 50% · 13.3%");
  expect(container.querySelector("img")).toBe(picture);
  expect(picture.src).toBe("data:image/png;base64,recolored");
  expect(picture.parentElement?.style.transform).toBe(transformed);
  await act(async () => picture.dispatchEvent(new Event("load")));
  const commands = native.invoke.mock.calls.map(([command]) => command);
  expect(commands.filter((command) => command === "image_ready")).toHaveLength(
    1,
  );
  expect(
    commands.filter((command) => command === "set_image_toolbar"),
  ).toHaveLength(1);
  expect(commands).not.toContain("copy_preview");
  expect(commands).not.toContain("commit_annotations");
});

it("flushes and recomposites editable annotations before changing a color-card source", async () => {
  const drawImage = mockAnnotationCanvas();
  vi.spyOn(HTMLImageElement.prototype, "naturalWidth", "get").mockReturnValue(
    colorCardImage.width,
  );
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return colorCardImage;
    if (command === "transform_pin")
      return { colorCard: { rgb: [170, 187, 204], pngBase64: "recolored" } };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  await act(async () => button("贴图设置").click());
  await act(async () => button("形状").click());
  await act(async () => button("方框").click());
  const canvas = container.querySelector("canvas")!;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
    left: 0,
    top: 0,
    width: colorCardImage.width,
    height: colorCardImage.height,
  } as DOMRect);
  await pickPinCrop(canvas, 30, 20, 55, 40);
  await act(async () => button("贴图设置").click());
  native.invoke.mockClear();
  await pickPinCrop(canvas, 30, 20, 35, 25);
  await enterColorCard("abc");
  await act(async () => button("应用色卡颜色").click());

  const outputs = () =>
    native.invoke.mock.calls.filter(
      ([command]) =>
        command === "commit_annotations" || command === "transform_pin",
    );
  expect(outputs()).toEqual([
    [
      "commit_annotations",
      {
        imageId: "1",
        pngBase64: "cG5n",
        document: {
          operations: [
            expect.objectContaining({
              tool: "rectangle",
              start: { x: 35, y: 25 },
              end: { x: 60, y: 45 },
            }),
          ],
        },
      },
    ],
    [
      "transform_pin",
      {
        imageId: "1",
        colorCard: { rgb: [170, 187, 204], annotatedPngBase64: "cG5n" },
      },
    ],
  ]);
  const initialCommit = outputs()[0][1];
  expect(drawImage).toHaveBeenCalledWith(
    expect.objectContaining({ width: 160, height: 100 }),
    0,
    0,
  );
  expect(container.querySelector("canvas")).toBe(canvas);
  expect(colorCardInput()?.value).toBe("#AABBCC");
  const picture = container.querySelector("img")!;
  expect(picture.src).toBe("data:image/png;base64,recolored");
  expect(drawImage).toHaveBeenLastCalledWith(picture, 0, 0);
  await act(async () => button("贴图设置").click());
  const copy = () =>
    act(async () =>
      canvas.dispatchEvent(
        new KeyboardEvent("keydown", {
          key: "c",
          ctrlKey: true,
          bubbles: true,
        }),
      ),
    );
  await act(async () => button("撤销标注").click());
  await act(async () => button("撤销标注").click());
  await copy();
  expect(outputs()[2]).toEqual([
    "commit_annotations",
    { imageId: "1", pngBase64: "cG5n", document: { operations: [] } },
  ]);
  await act(async () => button("重做标注").click());
  await act(async () => button("重做标注").click());
  await copy();
  expect(outputs()[3]).toEqual(["commit_annotations", initialCommit]);
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_ready"),
  ).toHaveLength(0);
});

it("retains a failed color-card draft and recovers from a committed preview decoding error", async () => {
  vi.spyOn(HTMLImageElement.prototype, "naturalWidth", "get").mockReturnValue(
    colorCardImage.width,
  );
  let rejectNative = true;
  native.invoke.mockImplementation(
    async (command: string, args?: { colorCard?: { rgb: number[] } }) => {
      if (command === "image_init") return colorCardImage;
      if (command === "transform_pin") {
        if (rejectNative) throw new Error("暂时无法更新色卡");
        const rgb = args?.colorCard?.rgb;
        return {
          colorCard: {
            rgb,
            pngBase64: rgb?.[0] === 17 ? "bad-preview" : "recovered",
          },
        };
      }
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const picture = container.querySelector("img")!;
  vi.mocked(picture.decode).mockImplementation(function (
    this: HTMLImageElement,
  ) {
    return this.src.includes("bad-preview")
      ? Promise.reject(new Error("无法读取新色卡预览"))
      : Promise.resolve();
  });
  await enterColorCard("123");
  await act(async () => button("应用色卡颜色").click());
  expect(colorCardInput()?.value).toBe("123");
  expect(picture.src).toBe("data:image/png;base64,first");
  expect(
    container.querySelector(".pin-color-card-error")?.textContent,
  ).toContain("暂时无法更新色卡");

  rejectNative = false;
  await act(async () => button("应用色卡颜色").click());
  expect(picture.src).toBe("data:image/png;base64,bad-preview");
  expect(colorCardInput()?.value).toBe("#112233");
  expect(
    container.querySelector(".pin-color-card-error")?.textContent,
  ).toContain("无法读取新色卡预览");
  await act(async () => picture.dispatchEvent(new Event("error")));
  await enterColorCard("456");
  await act(async () => button("应用色卡颜色").click());
  expect(colorCardInput()?.value).toBe("#445566");
  expect(picture.src).toBe("data:image/png;base64,recovered");
  expect(container.querySelector(".pin-color-card-error")).toBeNull();
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_ready"),
  ).toHaveLength(1);
});

async function pinMagnifierKey(
  target: Element,
  key: string,
  options: KeyboardEventInit = {},
  type = "keydown",
) {
  const event = new KeyboardEvent(type, {
    key,
    bubbles: true,
    cancelable: true,
    ...options,
  });
  await act(async () => {
    target.dispatchEvent(event);
  });
  return event;
}

function pinMagnifierPointer(
  target: Element,
  type: string,
  clientX: number,
  clientY: number,
  options: PointerEventInit = {},
) {
  return act(async () => {
    target.dispatchEvent(
      new PointerEvent(type, {
        clientX,
        clientY,
        bubbles: true,
        ...options,
      }),
    );
  });
}

function pinMagnifierCanvas() {
  return container.querySelector<HTMLCanvasElement>(
    ".pin-color-magnifier canvas",
  );
}

it("holds Alt on a focused pin and uses the lens pixel for Option-C without changing picture copy", async () => {
  const drawImage = mockAnnotationCanvas();
  let completeColorCopy!: (value: string) => void;
  native.invoke.mockImplementation(
    async (command: string, args?: { colorSample?: unknown }) => {
      if (command === "image_init")
        return {
          ...image,
          orientation: { quarterTurns: 1, mirrored: true },
          colorFilters: { inverted: true },
        };
      if (command === "copy_preview" && args?.colorSample)
        return new Promise<string>((resolve) => {
          completeColorCopy = resolve;
        });
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  Object.defineProperty(picture, "complete", { value: true });
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue({
    left: 300,
    top: 50,
    width: 300,
    height: 420,
  } as DOMRect);
  await act(async () => picture.dispatchEvent(new Event("load")));
  const pin = container.querySelector(".image-window")!;
  const surface = container.querySelector(".image-surface")!;
  native.invoke.mockClear();
  await pinMagnifierPointer(surface, "pointerdown", 450.6, 250.6, {
    buttons: 1,
  });
  await pinMagnifierPointer(surface, "pointerup", 450.6, 250.6);
  const alt = await pinMagnifierKey(pin, "Alt", {
    code: "AltLeft",
    altKey: true,
  });
  expect(alt.defaultPrevented).toBe(true);
  expect(pinMagnifierCanvas()?.width).toBe(9);
  expect(pinMagnifierCanvas()?.style.filter).toBe("invert(1)");
  expect(drawImage).toHaveBeenCalledWith(
    picture,
    100,
    45,
    9,
    9,
    -4.5,
    -4.5,
    9,
    9,
  );
  expect(native.invoke).not.toHaveBeenCalled();

  await pinMagnifierKey(pin, "ç", { code: "KeyC", altKey: true });
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("copy_preview", {
    imageId: "1",
    colorSample: { x: 50, y: 95, format: "hex" },
  });
  expect(pinMagnifierCanvas()).toBeNull();
  await pinMagnifierKey(pin, "ç", {
    code: "KeyC",
    altKey: true,
    repeat: true,
  });
  await pinMagnifierKey(pin, "Alt", { code: "AltLeft" }, "keyup");
  await act(async () => completeColorCopy("#A1B2C3"));
  expect(pinMagnifierCanvas()).toBeNull();
  expect(
    container.querySelector(".pin-color-magnifier-feedback")?.textContent,
  ).toContain("#A1B2C3");
  await pinMagnifierKey(pin, "c", { code: "KeyC", ctrlKey: true });
  await pinMagnifierKey(pin, "c", { code: "KeyC", metaKey: true });
  expect(native.invoke.mock.calls.slice(1)).toEqual([
    ["copy_preview", { imageId: "1" }],
    ["copy_preview", { imageId: "1" }],
  ]);
});

it("keeps the transient lens out of gutters, drags and inactive pins after wheel zoom", async () => {
  mockAnnotationCanvas();
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return image;
    if (command === "image_zoom") return 150;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  Object.defineProperty(picture, "complete", { value: true });
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue({
    left: 0,
    top: 0,
    width: 200,
    height: 150,
  } as DOMRect);
  await act(async () => picture.dispatchEvent(new Event("load")));
  const pin = container.querySelector(".image-window")!;
  const surface = container.querySelector(".image-surface")!;
  await act(async () => {
    surface.dispatchEvent(
      new WheelEvent("wheel", { deltaY: -30, bubbles: true, cancelable: true }),
    );
  });
  await flushFrame();
  expect(native.invoke).toHaveBeenCalledWith("image_zoom", {
    factor: expect.any(Number),
  });
  native.invoke.mockClear();
  const altDown = () => pinMagnifierKey(pin, "Alt", { altKey: true });
  await pinMagnifierPointer(surface, "pointermove", 15, 75);
  await altDown();
  expect(pinMagnifierCanvas()).not.toBeNull();
  await pinMagnifierPointer(surface, "pointermove", 15, 11, { altKey: true });
  expect(pinMagnifierCanvas()).toBeNull();
  await pinMagnifierKey(pin, "c", { code: "KeyC", altKey: true });
  expect(native.invoke).not.toHaveBeenCalled();
  await pinMagnifierPointer(surface, "pointermove", 2, 25, { altKey: true });
  expect(pinMagnifierCanvas()).not.toBeNull();
  await act(async () => window.dispatchEvent(new FocusEvent("blur")));
  expect(pinMagnifierCanvas()).toBeNull();
  await pinMagnifierPointer(surface, "pointermove", 2, 25);
  await altDown();
  expect(pinMagnifierCanvas()).not.toBeNull();
  await pinMagnifierPointer(surface, "pointerdown", 2, 25, {
    altKey: true,
    buttons: 1,
  });
  expect(pinMagnifierCanvas()).toBeNull();
  await altDown();
  expect(pinMagnifierCanvas()).toBeNull();
});

it("samples actual oriented pixels on click or C and leaves hover and gutters free of IPC", async () => {
  const copiedColors = {
    hex: "#123abc",
    rgb: "rgb(18, 58, 188)",
    hsv: "hsv(225.9°, 90.4%, 73.7%)",
    hsl: "hsl(225.9deg, 82.5%, 40.4%)",
    hsi: "hsi(227°, 79.5%, 34.5%)",
  };
  let finishHueCopy!: () => void;
  native.invoke.mockImplementation(
    async (
      command: string,
      args?: { colorSample?: { format: ColorFormat } },
    ) => {
      if (command === "image_init")
        return {
          ...image,
          orientation: { quarterTurns: 1, mirrored: true },
          layout: {
            window: [0, 0, 500, 500],
            image: [0, 0, 300, 420],
            toolbar: [0, 420, 380, 36],
            panel: [0, 456, 380, 44],
          },
        };
      if (command === "copy_preview" && args?.colorSample) {
        if (args.colorSample.format === "hsv")
          return new Promise<string>((resolve) => {
            finishHueCopy = () => resolve(copiedColors.hsv);
          });
        return copiedColors[args.colorSample.format];
      }
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  await act(async () => picture.dispatchEvent(new Event("load")));
  await act(async () => button("贴图设置").click());
  const overlay = await openPinColor({
    left: 300,
    top: 50,
    width: 300,
    height: 420,
  } as DOMRect);
  expect(document.activeElement).toBe(overlay);
  const readout = container.querySelector(".pin-color-reading")!;
  const format = container.querySelector<HTMLSelectElement>(
    '[aria-label="取色格式"]',
  )!;
  expect([...format.options].map(({ value }) => value)).toEqual([
    "hex",
    "rgb",
    "hsv",
    "hsl",
    "hsi",
  ]);
  const copies = () =>
    native.invoke.mock.calls.filter(([command]) => command === "copy_preview");
  const point = (type: string, x: number, y: number) =>
    act(async () =>
      overlay.dispatchEvent(
        new PointerEvent(type, {
          clientX: x,
          clientY: y,
          bubbles: true,
          cancelable: true,
        }),
      ),
    );
  const key = (
    key: string,
    target: EventTarget = overlay,
    extra?: KeyboardEventInit,
  ) =>
    act(async () =>
      target.dispatchEvent(
        new KeyboardEvent("keydown", {
          key,
          bubbles: true,
          cancelable: true,
          ...extra,
        }),
      ),
    );

  await point("pointermove", 345, 50);
  expect(readout.textContent).toContain("像素 0, 0");
  await point("click", 341, 100);
  await point("pointermove", 555, 200);
  await key("c");
  await point("pointermove", 450.6, 250.6);
  expect(readout.textContent).toContain("像素 50, 95");
  expect(copies()).toHaveLength(0);

  await point("click", 450.6, 250.6);
  expect(copies()[0]).toEqual([
    "copy_preview",
    { imageId: "1", colorSample: { x: 50, y: 95, format: "hex" } },
  ]);
  expect(readout.textContent).toContain("已复制 #123abc");
  expect(
    container.querySelector<HTMLElement>(".pin-color-swatch")?.style
      .backgroundColor,
  ).toBe("rgb(18, 58, 188)");
  await key("Shift");
  await key("Tab", overlay, { shiftKey: true });
  const releaseShift = (target: EventTarget = overlay) =>
    act(async () =>
      target.dispatchEvent(
        new KeyboardEvent("keyup", { key: "Shift", bubbles: true }),
      ),
    );
  await releaseShift();
  expect(format.value).toBe("hex");
  await key("Shift");
  await releaseShift();
  expect(format.value).toBe("rgb");
  expect(copies()).toHaveLength(1);
  await key("c");
  expect(copies()[1]).toEqual([
    "copy_preview",
    { imageId: "1", colorSample: { x: 50, y: 95, format: "rgb" } },
  ]);
  expect(readout.textContent).toContain("已复制 rgb(18, 58, 188)");

  for (const model of ["hsv", "hsl", "hsi"] as const) {
    const before = copies().length;
    await act(async () => {
      format.focus();
      format.value = model;
      format.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await key("Shift", format);
    await key("Tab", format, { shiftKey: true });
    await releaseShift(format);
    expect(format.value).toBe(model);
    expect(document.activeElement).toBe(format);
    expect(copies()).toHaveLength(before);
    await key("c", format);
    expect(copies()[before]).toEqual([
      "copy_preview",
      { imageId: "1", colorSample: { x: 50, y: 95, format: model } },
    ]);
    if (model === "hsv") {
      expect(format.disabled).toBe(true);
      await key("Shift");
      await releaseShift();
      expect(format.value).toBe("hsv");
      await act(async () => finishHueCopy());
    }
    expect(readout.textContent).toContain(`已复制 ${copiedColors[model]}`);
    const swatch = readout.querySelector<HTMLElement>(".pin-color-swatch");
    if (model === "hsl")
      expect(swatch?.style.backgroundColor).toBe("rgb(18, 58, 188)");
    else expect(swatch).toBeNull();
    await key("Shift", format);
    await releaseShift(format);
    expect(format.value).toBe("hex");
  }

  await key("r");
  await key("c", overlay, { ctrlKey: true });
  await act(async () => {
    overlay.dispatchEvent(
      new WheelEvent("wheel", {
        deltaY: -50,
        ctrlKey: true,
        bubbles: true,
        cancelable: true,
      }),
    );
    overlay.dispatchEvent(
      new MouseEvent("dblclick", {
        shiftKey: true,
        bubbles: true,
        cancelable: true,
      }),
    );
    overlay.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    );
    overlay.dispatchEvent(
      new PointerEvent("pointerout", { relatedTarget: picture, bubbles: true }),
    );
  });
  await key("c");
  expect(copies()).toHaveLength(5);
  expect(
    native.invoke.mock.calls.some(([command]) =>
      [
        "transform_pin",
        "drag_image",
        "close_image",
        "set_image_toolbar",
        "image_zoom",
      ].includes(command),
    ),
  ).toBe(false);

  await key("Escape");
  expect(container.querySelector(".pin-color-overlay")).toBeNull();
  await key("Escape", picture, { repeat: true });
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
  await key("c", picture, { ctrlKey: true });
  expect(copies()[5]).toEqual(["copy_preview", { imageId: "1" }]);
  expect(container.querySelector("img")).toBe(picture);
});

it("samples exact integer pixel edges at the native 1:1 display size", async () => {
  vi.spyOn(HTMLImageElement.prototype, "naturalWidth", "get").mockReturnValue(
    49,
  );
  vi.spyOn(HTMLImageElement.prototype, "naturalHeight", "get").mockReturnValue(
    49,
  );
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return { ...image, width: 49, height: 49 };
    if (command === "copy_preview") return "#000000";
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const overlay = await openPinColor({
    left: 0,
    top: 0,
    width: 49,
    height: 49,
  } as DOMRect);
  await act(async () =>
    overlay.dispatchEvent(
      new MouseEvent("click", { clientX: 1, clientY: 1, bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("copy_preview", {
    imageId: "1",
    colorSample: { x: 1, y: 1, format: "hex" },
  });
});

it("flushes edited annotations only for a color copy and keeps the sampled pixel ready to retry", async () => {
  const drawImage = mockAnnotationCanvas();
  const annotation = {
    tool: "rectangle",
    start: { x: 20, y: 10 },
    end: { x: 60, y: 40 },
    color: "#ed3434",
    lineWidth: 3,
    fontFamily: "Arial",
    fontSize: 24,
    text: "",
    blockSize: 12,
  };
  let fail = true;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return { ...image, annotations: { operations: [annotation] } };
    if (command === "copy_preview") {
      if (fail) throw new Error("暂时无法复制颜色");
      return "#FFFFFF";
    }
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const canvas = container.querySelector("canvas")!;
  const bounds = { left: 0, top: 0, width: 200, height: 100 } as DOMRect;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue(bounds);
  await pickPinCrop(canvas, 30, 20, 40, 30);
  const overlay = await openPinColor(bounds);
  await act(async () =>
    overlay.dispatchEvent(
      new PointerEvent("pointermove", {
        clientX: 40.5,
        clientY: 25.5,
        bubbles: true,
      }),
    ),
  );
  const outputCalls = () =>
    native.invoke.mock.calls.filter(
      ([command]) =>
        command === "commit_annotations" || command === "copy_preview",
    );
  expect(outputCalls()).toHaveLength(0);

  await pinMagnifierKey(overlay, "Alt", { code: "AltRight", altKey: true });
  expect(pinMagnifierCanvas()?.width).toBe(9);
  expect(drawImage).toHaveBeenCalledWith(
    canvas,
    36,
    21,
    9,
    9,
    -4.5,
    -4.5,
    9,
    9,
  );
  expect(outputCalls()).toHaveLength(0);
  await pinMagnifierKey(overlay, "ç", { code: "KeyC", altKey: true });
  await pinMagnifierKey(overlay, "Alt", { code: "AltRight" }, "keyup");
  expect(pinMagnifierCanvas()).toBeNull();
  const request = {
    imageId: "1",
    colorSample: { x: 40, y: 25, format: "hex" },
  };
  expect(outputCalls()).toEqual([
    [
      "commit_annotations",
      {
        imageId: "1",
        pngBase64: "cG5n",
        document: {
          operations: [
            { ...annotation, start: { x: 30, y: 20 }, end: { x: 70, y: 50 } },
          ],
        },
      },
    ],
    ["copy_preview", request],
  ]);
  expect(
    container.querySelector('.pin-color-error[role="alert"]')?.textContent,
  ).toContain("暂时无法复制颜色");
  expect(container.querySelector(".pin-error")).toBeNull();
  fail = false;
  await act(async () =>
    overlay.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "c",
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
  expect(outputCalls()[2]).toEqual(["copy_preview", request]);
  expect(container.querySelector(".pin-color-error")).toBeNull();
  expect(container.querySelector(".pin-color-reading")?.textContent).toContain(
    "已复制 #FFFFFF",
  );
  expect(container.querySelector(".pin-color-overlay")).toBe(overlay);
  expect(container.querySelector("canvas")).toBe(canvas);
});

async function openPinCrop(bounds: DOMRect) {
  await act(async () => button("裁剪区域").click());
  const overlay = container.querySelector<HTMLDivElement>(".pin-crop-overlay")!;
  vi.spyOn(overlay, "getBoundingClientRect").mockReturnValue(bounds);
  return overlay;
}

function cropPointer(
  overlay: HTMLElement,
  type: string,
  x: number,
  y: number,
  button = 0,
) {
  overlay.dispatchEvent(
    new PointerEvent(type, {
      button,
      clientX: x,
      clientY: y,
      pointerId: 1,
      bubbles: true,
      cancelable: true,
    }),
  );
}

async function pickPinCrop(
  overlay: HTMLElement,
  x: number,
  y: number,
  endX: number,
  endY: number,
) {
  await act(async () => {
    cropPointer(overlay, "pointerdown", x, y);
    cropPointer(overlay, "pointermove", endX, endY);
    cropPointer(overlay, "pointerup", endX, endY);
  });
}

it("rounds out an unletterboxed crop, flushes edits only on confirmation and keeps the source pin", async () => {
  mockAnnotationCanvas();
  const annotation = {
    tool: "rectangle",
    start: { x: 20, y: 10 },
    end: { x: 60, y: 40 },
    color: "#ed3434",
    lineWidth: 3,
    fontFamily: "Arial",
    fontSize: 24,
    text: "",
    blockSize: 12,
  };
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return { ...image, annotations: { operations: [annotation] } };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const picture = container.querySelector("img")!;
  const canvas = container.querySelector("canvas")!;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
    left: 0,
    top: 0,
    width: 200,
    height: 100,
  } as DOMRect);
  await pickPinCrop(canvas, 30, 20, 40, 30);

  const bounds = { left: 100, top: 40, width: 240, height: 240 } as DOMRect;
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue(bounds);
  const overlay = await openPinCrop(bounds);
  expect(document.activeElement).toBe(overlay);
  await pickPinCrop(overlay, 112.6, 70, 160.6, 176.2);
  await pickPinCrop(overlay, 112.6, 112.6, 160.6, 112.6);
  expect(button("裁剪为新贴图").disabled).toBe(true);

  await pickPinCrop(overlay, 112.6, 112.6, 160.6, 176.2);
  const mark = overlay.querySelector<HTMLElement>(".pin-crop-selection")!;
  expect(mark.parentElement?.className).toBe("pin-crop-frame");
  expect(mark.parentElement?.style.top).toBe("25%");
  expect(mark.parentElement?.style.height).toBe("50%");
  expect(mark.style.left).toBe("5%");
  expect(mark.style.top).toBe("10%");
  expect(parseFloat(mark.style.width)).toBeCloseTo(20.5);
  expect(mark.style.height).toBe("54%");
  await act(async () => {
    overlay.dispatchEvent(
      new KeyboardEvent("keydown", { key: "r", bubbles: true }),
    );
    overlay.dispatchEvent(
      new WheelEvent("wheel", {
        deltaY: -50,
        ctrlKey: true,
        bubbles: true,
        cancelable: true,
      }),
    );
    overlay.dispatchEvent(
      new MouseEvent("dblclick", {
        shiftKey: true,
        bubbles: true,
        cancelable: true,
      }),
    );
    overlay.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    );
  });
  expect(
    native.invoke.mock.calls.filter(([command]) =>
      [
        "commit_annotations",
        "transform_pin",
        "image_zoom",
        "drag_image",
        "close_image",
      ].includes(command),
    ),
  ).toHaveLength(0);
  await act(async () => button("裁剪为新贴图").click());
  expect(
    native.invoke.mock.calls.filter(
      ([command]) =>
        command === "commit_annotations" || command === "transform_pin",
    ),
  ).toEqual([
    [
      "commit_annotations",
      {
        imageId: "1",
        pngBase64: "cG5n",
        document: {
          operations: [
            { ...annotation, start: { x: 30, y: 20 }, end: { x: 70, y: 50 } },
          ],
        },
      },
    ],
    [
      "transform_pin",
      { imageId: "1", crop: { x: 10, y: 10, width: 41, height: 54 } },
    ],
  ]);
  expect(container.querySelector(".pin-crop-overlay")).toBeNull();
  expect(button("裁剪区域")).not.toBeNull();
  expect(container.querySelector("img")).toBe(picture);
  expect(container.querySelector("canvas")).toBe(canvas);
});

it("keeps a rotated thumbnail crop selected after failure and retries the oriented pixel rectangle", async () => {
  let fail = true;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        thumbnail: true,
        orientation: { quarterTurns: 1, mirrored: true },
        layout: {
          window: [0, 0, 500, 500],
          image: [0, 0, 300, 420],
          toolbar: [0, 420, 380, 36],
          panel: [0, 456, 380, 44],
        },
      };
    if (command === "transform_pin" && fail) throw new Error("无法创建新贴图");
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  await act(async () => picture.dispatchEvent(new Event("load")));
  await act(async () => button("贴图设置").click());
  const bounds = { left: 300, top: 50, width: 300, height: 420 } as DOMRect;
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue(bounds);
  const overlay = await openPinCrop(bounds);
  await pickPinCrop(overlay, 450.6, 250.6, 315, 10);
  await act(async () =>
    overlay.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Enter",
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
  const request = { imageId: "1", crop: { x: 0, y: 0, width: 51, height: 96 } };
  expect(native.invoke).toHaveBeenCalledWith("transform_pin", request);
  expect(container.querySelector(".pin-crop-selection")).not.toBeNull();
  expect(
    container.querySelector('.pin-crop-controls [role="alert"]')?.textContent,
  ).toContain("无法创建新贴图");
  fail = false;
  await act(async () => button("裁剪为新贴图").click());
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "transform_pin"),
  ).toEqual([
    ["transform_pin", request],
    ["transform_pin", request],
  ]);
  expect(container.querySelector(".pin-crop-selection")).toBeNull();
  expect(button("恢复贴图尺寸").getAttribute("aria-pressed")).toBe("true");
  expect(container.querySelector("img")).toBe(picture);
});

it("cancels a pin crop with Escape and leaves the source alone during key repeat", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const bounds = { left: 0, top: 0, width: 200, height: 100 } as DOMRect;
  const picture = container.querySelector("img")!;
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue(bounds);
  const overlay = await openPinCrop(bounds);
  await act(async () => {
    cropPointer(overlay, "pointerdown", 10, 12);
    cropPointer(overlay, "pointermove", 25, 32);
  });
  expect(button("裁剪为新贴图").disabled).toBe(true);
  const escape = (target: Element, repeat = false) =>
    act(async () =>
      target.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", repeat, bubbles: true }),
      ),
    );
  await escape(overlay);
  expect(container.querySelector(".pin-crop-overlay")).toBeNull();
  await escape(picture, true);
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
  expect(native.invoke).not.toHaveBeenCalledWith(
    "transform_pin",
    expect.anything(),
  );
  await escape(picture);
  expect(native.invoke).toHaveBeenCalledWith("close_image");
});

it("applies a strict oriented region thumbnail without changing its source or output", async () => {
  const orientation = { quarterTurns: 1, mirrored: true };
  let fail = true;
  native.invoke.mockImplementation(
    async (command: string, args?: { thumbnailRegion?: unknown }) => {
      if (command === "image_init") return { ...image, orientation };
      if (command === "image_zoom") {
        if (args?.thumbnailRegion && fail) throw new Error("无法调整窗口");
        return 100;
      }
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const surface = container.querySelector<HTMLDivElement>(".image-window")!;
  const picture = container.querySelector("img")!;
  const canvas = container.querySelector("canvas")!;
  const originalSource = picture.src;
  const content = picture.parentElement!;
  const originalTransform = content.style.transform;
  const zoomCalls = () =>
    native.invoke.mock.calls.filter(([command]) => command === "image_zoom");
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue(
    new DOMRect(30, 40, 200, 300),
  );
  await act(async () => button("区域缩略图").click());
  const overlay = container.querySelector<HTMLDivElement>(
    '[aria-label="贴图区域缩略图选区"]',
  )!;
  expect(document.activeElement).toBe(overlay);
  await pickPinCrop(overlay, 55, 40, 205, 340);
  await act(async () => button("应用区域缩略图").click());
  expect(zoomCalls()).toHaveLength(0);
  expect(overlay.parentElement?.textContent).toContain(
    "请选择小于整张贴图的区域",
  );

  await pickPinCrop(overlay, 70, 70, 130, 100);
  await act(async () => button("应用区域缩略图").click());
  const crop = {
    imageId: "1",
    thumbnailRegion: { x: 10, y: 20, width: 40, height: 20 },
  };
  expect(zoomCalls()).toEqual([["image_zoom", crop]]);
  expect(container.querySelector(".pin-crop-overlay")).toBe(overlay);
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "无法调整窗口",
  );
  expect(thumbnailRestoreButton()).toBeNull();

  fail = false;
  await act(async () => button("应用区域缩略图").click());
  expect(zoomCalls()).toEqual([
    ["image_zoom", crop],
    ["image_zoom", crop],
  ]);
  expect(container.querySelector(".pin-crop-overlay")).toBeNull();
  const full = container.querySelector<HTMLElement>(
    ".pin-thumbnail-source[data-visible-part]",
  )!;
  expect(full.style.left).toBe("-25%");
  expect(full.style.top).toBe("-100%");
  expect(full.style.width).toBe("250%");
  expect(full.style.height).toBe("1000%");
  expect(full.querySelector("img")).toBe(picture);
  expect(full.querySelector("canvas")).toBe(canvas);
  expect(picture.src).toBe(originalSource);
  expect(content.style.transform).toBe(originalTransform);

  const key = (value: string, modifiers: KeyboardEventInit = {}) =>
    act(async () =>
      surface.dispatchEvent(
        new KeyboardEvent("keydown", {
          key: value,
          ...modifiers,
          bubbles: true,
          cancelable: true,
        }),
      ),
    );
  await key("r");
  await key("c", { ctrlKey: true });
  await key("s", { ctrlKey: true });
  await act(async () =>
    picture.dispatchEvent(
      new WheelEvent("wheel", {
        deltaY: -60,
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
  await flushFrame();
  expect(native.invoke).toHaveBeenCalledWith("copy_preview", { imageId: "1" });
  expect(native.invoke).toHaveBeenCalledWith("save_preview", {
    imageId: "1",
    timestamp: expect.any(String),
  });
  expect(
    native.invoke.mock.calls.some(([command]) => command === "transform_pin"),
  ).toBe(false);
  expect(zoomCalls()).toHaveLength(2);
  await key("Enter");
  expect(zoomCalls()[2]).toEqual(["image_zoom", { thumbnail: false }]);
  expect(thumbnailRestoreButton()).toBeNull();
  expect(container.querySelector("[data-visible-part]")).toBeNull();
  expect(container.querySelector("img")).toBe(picture);
  expect(container.querySelector("canvas")).toBe(canvas);
  expect(content.style.transform).toBe(originalTransform);
});

it("preserves ordinary early context clicks and submits only completed right-drags", async () => {
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return image;
    if (command === "image_zoom") return 100;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue(
    new DOMRect(0, 0, 200, 100),
  );
  await act(async () => picture.dispatchEvent(new Event("load")));
  const send = (type: string, x: number, y: number) =>
    act(async () => cropPointer(picture, type, x, y, 2));
  const context = () =>
    act(async () =>
      picture.dispatchEvent(
        new MouseEvent("contextmenu", {
          button: 2,
          bubbles: true,
          cancelable: true,
        }),
      ),
    );
  const toolbarCalls = () =>
    native.invoke.mock.calls.filter(
      ([command]) => command === "set_image_toolbar",
    );
  const zoomCalls = () =>
    native.invoke.mock.calls.filter(([command]) => command === "image_zoom");
  await send("pointerdown", 10, 10);
  await context();
  expect(toolbarCalls()).toHaveLength(0);
  await send("pointerup", 12, 11);
  await context();
  expect(toolbarCalls()).toEqual([["set_image_toolbar", { open: true }]]);
  expect(zoomCalls()).toHaveLength(0);

  await send("pointerdown", 10, 10);
  await send("pointermove", 100, 60);
  expect(
    container.querySelector(".pin-crop-overlay[data-right-drag]"),
  ).not.toBeNull();
  await send("pointercancel", 100, 60);
  await context();
  expect(container.querySelector(".pin-crop-overlay")).toBeNull();
  expect(toolbarCalls()).toHaveLength(1);
  expect(zoomCalls()).toHaveLength(0);

  await send("pointerdown", 10, 10);
  await context();
  await send("pointermove", 180, 50);
  expect(zoomCalls()).toHaveLength(0);
  await send("pointerup", 210, 70);
  await context();
  expect(toolbarCalls()).toEqual([
    ["set_image_toolbar", { open: true }],
    ["set_image_toolbar", { open: false }],
  ]);
  expect(zoomCalls()).toEqual([
    [
      "image_zoom",
      {
        imageId: "1",
        thumbnailRegion: { x: 10, y: 10, width: 190, height: 60 },
      },
    ],
  ]);
  expect(container.querySelector(".pin-crop-overlay")).toBeNull();
  expect(thumbnailRestoreButton()).not.toBeNull();
});

it("loads a physical region against the clipped viewport and collapses its toolbar before dragging", async () => {
  const region = { x: 70, y: 30, width: 100, height: 50 };
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        physicalPixels: true,
        thumbnail: true,
        thumbnailRegion: region,
        layout: {
          window: [0, 0, 400, 200],
          image: [0, 0, 200, 100],
          toolbar: [0, 105, 360, 36],
          panel: [0, 146, 360, 44],
        },
      };
    if (command === "image_zoom") return 100;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const surface = container.querySelector<HTMLDivElement>(".image-surface")!;
  const picture = container.querySelector<HTMLImageElement>("img")!;
  vi.spyOn(surface, "getBoundingClientRect").mockReturnValue(
    new DOMRect(0, 0, 200, 100),
  );
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue(
    new DOMRect(-140, -60, 400, 200),
  );
  await act(async () => picture.dispatchEvent(new Event("load")));
  expect(container.querySelector(".source-pixels")).toBeNull();
  expect(native.invoke).toHaveBeenCalledWith("image_ready", { imageId: "1" });
  await act(async () => button("贴图设置").click());
  expect(button("裁剪区域").disabled).toBe(true);
  expect(button("取色").disabled).toBe(true);
  expect(button("应用缩放").disabled).toBe(true);
  expect(button("识别完整贴图").disabled).toBe(false);
  expect(button("保存完整贴图").disabled).toBe(false);
  expect(container.querySelector('[aria-label="上传到图床"]')).toBeNull();
  expect(container.querySelector(".pin-settings")?.textContent).toContain(
    "复制和保存使用完整贴图",
  );
  await act(async () => {
    cropPointer(surface, "pointerdown", 50, 60);
    cropPointer(surface, "pointermove", 80, 70);
  });
  expect(native.invoke.mock.calls.slice(-2)).toEqual([
    ["set_image_toolbar", { open: false }],
    ["drag_image"],
  ]);
  await act(async () => thumbnailRestoreButton()?.click());
  expect(native.invoke).toHaveBeenCalledWith("image_zoom", {
    thumbnail: false,
  });
  expect(
    container.querySelector(".image-surface[data-thumbnail-region]"),
  ).toBeNull();
});

it("offers Q only for a region and dismisses a temporary crop toolbar before closing the pin", async () => {
  let region = false;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return region
        ? {
            ...image,
            thumbnail: true,
            thumbnailRegion: { x: 5, y: 2, width: 1, height: 80 },
          }
        : image;
    if (command === "set_image_toolbar") return null;
  });
  const renderPin = async () => {
    await act(async () =>
      root.render(
        createElement(ImageWindow, { pinned: true, key: String(region) }),
      ),
    );
    await act(async () =>
      container.querySelector("img")!.dispatchEvent(new Event("load")),
    );
  };
  async function key(value: string, modifiers: KeyboardEventInit = {}) {
    const event = new KeyboardEvent("keydown", {
      key: value,
      ...modifiers,
      bubbles: true,
      cancelable: true,
    });
    await act(async () =>
      container.querySelector(".image-window")!.dispatchEvent(event),
    );
    return event;
  }
  const confirmation = () =>
    container.querySelector('[aria-label="确认裁剪此贴图"]');
  const toolbars = () =>
    native.invoke.mock.calls.filter(
      ([command]) => command === "set_image_toolbar",
    );
  await renderPin();
  expect((await key("q")).defaultPrevented).toBe(false);
  expect(confirmation()).toBeNull();
  expect(toolbars()).toHaveLength(0);

  region = true;
  await renderPin();
  expect((await key("q", { ctrlKey: true })).defaultPrevented).toBe(false);
  await key("q", { repeat: true });
  await key("q", { isComposing: true });
  expect(confirmation()).toBeNull();
  expect(toolbars()).toHaveLength(0);
  expect((await key("q")).defaultPrevented).toBe(true);
  expect(confirmation()?.contains(document.activeElement)).toBe(true);
  expect(document.activeElement).toBe(button("取消"));
  expect(toolbars()).toEqual([["set_image_toolbar", { open: true }]]);
  expect((await key("Escape")).defaultPrevented).toBe(true);
  expect(confirmation()).toBeNull();
  expect(toolbars()).toEqual([
    ["set_image_toolbar", { open: true }],
    ["set_image_toolbar", { open: false }],
  ]);
  expect(
    container.querySelector(".image-surface[data-thumbnail-region]"),
  ).not.toBeNull();
  expect(document.activeElement).toBe(container.querySelector(".image-window"));
  await key("Escape", { repeat: true });
  expect(
    native.invoke.mock.calls.some(
      ([command]) => command === "transform_pin" || command === "close_image",
    ),
  ).toBe(false);
});

it("crops the stored region in place after explicit confirmation, resets history and recovers a delayed preview", async () => {
  mockAnnotationCanvas();
  const annotation = {
    tool: "rectangle",
    start: { x: 20, y: 10 },
    end: { x: 60, y: 40 },
    color: "#ed3434",
    lineWidth: 3,
    fontFamily: "Arial",
    fontSize: 24,
    text: "",
    blockSize: 12,
  };
  const region = { x: 12, y: 14, width: 20, height: 10 };
  const layout = {
    window: [0, 0, 400, 200],
    image: [30, 20, 20, 10],
    toolbar: [0, 40, 360, 36],
    panel: [0, 80, 360, 44],
  };
  const replacement = {
    width: region.width,
    height: region.height,
    pngBase64: "cropped",
  };
  let fail = true;
  let decoded = false;
  const replaced = (element: HTMLImageElement) =>
    element.src.endsWith(",cropped");
  Object.defineProperties(HTMLImageElement.prototype, {
    naturalWidth: {
      configurable: true,
      get(this: HTMLImageElement) {
        return replaced(this) ? (decoded ? replacement.width : 0) : image.width;
      },
    },
    naturalHeight: {
      configurable: true,
      get(this: HTMLImageElement) {
        return replaced(this)
          ? decoded
            ? replacement.height
            : 0
          : image.height;
      },
    },
    decode: {
      configurable: true,
      value: vi.fn(async function (this: HTMLImageElement) {
        if (replaced(this) && !decoded) throw new Error("preview is decoding");
      }),
    },
  });
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        thumbnail: true,
        thumbnailRegion: region,
        orientation: { quarterTurns: 1, mirrored: true },
        colorFilters: { grayscale: true, inverted: true },
        colorCard: [4, 18, 38],
        annotations: { operations: [annotation] },
        layout,
      };
    if (command === "transform_pin") {
      if (fail) throw new Error("暂时无法裁剪");
      return {
        orientation: { quarterTurns: 0, mirrored: false },
        colorFilters: { grayscale: false, inverted: false },
        layout,
        replacement,
      };
    }
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const oldPreview = container.querySelector("img")!;
  const oldCanvas = container.querySelector("canvas")!;
  await act(async () => oldPreview.dispatchEvent(new Event("load")));
  const box = container.querySelector<HTMLDivElement>(".image-surface")!;
  const layoutBefore = box.getAttribute("style");
  expect(oldCanvas.hidden).toBe(false);
  const invokeCrop = () => act(async () => button("裁剪此贴图").click());
  const confirmation = () =>
    container.querySelector(".pin-thumbnail-crop-confirmation");
  const crops = () =>
    native.invoke.mock.calls.filter(([command]) => command === "transform_pin");
  await invokeCrop();
  expect(confirmation()?.textContent).toContain("区域内标注将合入图像");
  expect(crops()).toHaveLength(0);
  await invokeCrop();
  expect(crops()).toEqual([
    ["transform_pin", { imageId: "1", cropThumbnail: true }],
  ]);
  expect(
    confirmation()?.querySelector('[role="alert"]')?.textContent,
  ).toContain("暂时无法裁剪");
  expect(box.hasAttribute("data-thumbnail-region")).toBe(true);
  expect(container.querySelector("img")).toBe(oldPreview);
  expect(container.querySelector("canvas")).toBe(oldCanvas);
  expect(
    native.invoke.mock.calls.some(
      ([command]) => command === "set_image_toolbar",
    ),
  ).toBe(false);
  fail = false;
  await invokeCrop();

  const newPreview = container.querySelector("img")!;
  const newCanvas = container.querySelector("canvas")!;
  expect(newPreview).not.toBe(oldPreview);
  expect(newPreview.getAttribute("src")).toBe("data:image/png;base64,cropped");
  expect(newCanvas).not.toBe(oldCanvas);
  expect([newCanvas.width, newCanvas.height, newCanvas.hidden]).toEqual([
    20,
    10,
    true,
  ]);
  expect(newPreview.parentElement?.classList.contains("transformed")).toBe(
    false,
  );
  expect(box.getAttribute("style")).toBe(layoutBefore);
  expect(box.hasAttribute("data-thumbnail-region")).toBe(false);
  expect(confirmation()).toBeNull();
  expect(box.hasAttribute("data-cropped-pin")).toBe(true);
  expect(box.hasAttribute("data-tiny-cropped-pin")).toBe(false);
  expect(button("撤销标注").disabled).toBe(true);
  expect(
    container.querySelector(".pin-thumbnail-feedback")?.textContent,
  ).toContain("贴图已裁剪");
  decoded = true;
  await act(async () => newPreview.dispatchEvent(new Event("load")));
  expect(container.querySelector(".pin-thumbnail-feedback")).toBeNull();

  await act(async () => button("贴图设置").click());
  expect(colorCardInput()).toBeNull();
  await act(async () => button("保存").click());
  expect(native.invoke).toHaveBeenCalledWith("save_preview", {
    imageId: "1",
    timestamp: expect.any(String),
  });
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_ready"),
  ).toEqual([["image_ready", { imageId: "1" }]]);
  expect(
    native.invoke.mock.calls.some(
      ([command]) => command === "commit_annotations",
    ),
  ).toBe(false);
});

it("clears original text copy when an in-place crop replaces the pin source", async () => {
  const thumbnailRegion = {
    x: 0,
    y: 1,
    width: image.width,
    height: image.height - 1,
  };
  const layout = {
    window: [0, 0, 400, 210],
    image: [0, 0, thumbnailRegion.width, thumbnailRegion.height],
    toolbar: [0, 100, 360, 36],
    panel: [0, 140, 360, 50],
  };
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        thumbnail: true,
        thumbnailRegion,
        layout,
        canCopySourceText: true,
      };
    if (command === "transform_pin")
      return {
        orientation: { quarterTurns: 0, mirrored: false },
        colorFilters: { grayscale: false, inverted: false },
        layout,
        replacement: {
          width: thumbnailRegion.width,
          height: thumbnailRegion.height,
          pngBase64: "cropped",
        },
      };
  });
  Object.defineProperty(HTMLImageElement.prototype, "naturalHeight", {
    configurable: true,
    get(this: HTMLImageElement) {
      return this.src.endsWith(",cropped")
        ? thumbnailRegion.height
        : image.height;
    },
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  expect(button("复制原文")).not.toBeNull();
  for (let step = 0; step < 2; step += 1)
    await act(async () => button("裁剪此贴图").click());
  expect(container.querySelector('[aria-label="复制原文"]')).toBeNull();
  await pinMagnifierKey(container.querySelector(".image-window")!, "C", {
    ctrlKey: true,
    shiftKey: true,
  });
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "copy_preview"),
  ).toEqual([["copy_preview", { imageId: "1" }]]);
});

it("samples the full painted viewport when a cropped pin is loaded at a rounded aspect ratio", async () => {
  Object.defineProperties(HTMLImageElement.prototype, {
    naturalWidth: { configurable: true, get: () => 1 },
    naturalHeight: { configurable: true, get: () => 2 },
  });
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return { ...image, width: 1, height: 2, croppedPin: true };
    if (command === "copy_preview") return "#102030";
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  expect(
    container.querySelector(
      ".image-surface[data-cropped-pin][data-tiny-cropped-pin]",
    ),
  ).not.toBeNull();
  expect(
    container.querySelector(".image-surface[data-thumbnail-region]"),
  ).toBeNull();
  const picker = await openPinColor(new DOMRect(0, 0, 2, 3));
  await act(async () =>
    picker.dispatchEvent(
      new MouseEvent("click", { clientX: 0.1, clientY: 2.8, bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("copy_preview", {
    imageId: "1",
    colorSample: { x: 0, y: 1, format: "hex" },
  });
});

it("flushes annotations before entering thumbnail mode, then keeps exact zoom and source output available", async () => {
  mockAnnotationCanvas();
  const annotation = {
    tool: "rectangle",
    start: { x: 20, y: 10 },
    end: { x: 60, y: 40 },
    color: "#ed3434",
    lineWidth: 3,
    fontFamily: "Arial",
    fontSize: 24,
    text: "",
    blockSize: 12,
  };
  let showThumbnail!: (scale: number) => void;
  const entering = new Promise<number>((resolve) => {
    showThumbnail = resolve;
  });
  native.invoke.mockImplementation(
    async (
      command: string,
      args?: { thumbnail?: boolean; percent?: number },
    ) => {
      if (command === "image_init")
        return { ...image, annotations: { operations: [annotation] } };
      if (command === "image_zoom") {
        if (args?.thumbnail) return entering;
        return args?.percent ?? 100;
      }
      if (command === "quick_save_preview") return "saved.png";
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await openPinZoom();
  const picture = container.querySelector("img")!;
  const canvas = container.querySelector("canvas")!;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
    left: 0,
    top: 0,
    width: 200,
    height: 100,
  } as DOMRect);
  await act(async () => {
    canvas.dispatchEvent(
      new MouseEvent("pointerdown", {
        button: 0,
        clientX: 30,
        clientY: 20,
        bubbles: true,
      }),
    );
    canvas.dispatchEvent(
      new MouseEvent("pointerup", {
        button: 0,
        clientX: 40,
        clientY: 30,
        bubbles: true,
      }),
    );
  });
  expect(button("缩略显示").getAttribute("aria-pressed")).toBe("false");
  await act(async () => button("缩略显示").click());
  expect(thumbnailRestoreButton()).toBeNull();
  expect(
    native.invoke.mock.calls.filter(([command]) =>
      ["commit_annotations", "set_image_toolbar", "image_zoom"].includes(
        command,
      ),
    ),
  ).toEqual([
    ["set_image_toolbar", { open: true }],
    [
      "commit_annotations",
      {
        imageId: "1",
        pngBase64: "cG5n",
        document: {
          operations: [
            { ...annotation, start: { x: 30, y: 20 }, end: { x: 70, y: 50 } },
          ],
        },
      },
    ],
    ["set_image_toolbar", { open: false }],
    ["image_zoom", { thumbnail: true }],
  ]);
  await act(async () => showThumbnail(40));
  expect(thumbnailRestoreButton()).not.toBeNull();

  await act(async () =>
    picture.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  const fromThumbnail =
    container.querySelector<HTMLFormElement>(".pin-precise-zoom")!;
  expect(button("恢复贴图尺寸").getAttribute("aria-pressed")).toBe("true");
  await enterPinZoom(fromThumbnail, "60");
  await act(async () => button("应用缩放").click());
  expect(native.invoke).toHaveBeenCalledWith("image_zoom", { percent: 60 });
  expect(thumbnailRestoreButton()).not.toBeNull();

  await act(async () => {
    picture.dispatchEvent(
      new KeyboardEvent("keydown", { key: "c", ctrlKey: true, bubbles: true }),
    );
  });
  await act(async () => {
    picture.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "s",
        ctrlKey: true,
        shiftKey: true,
        bubbles: true,
      }),
    );
  });
  expect(native.invoke).toHaveBeenCalledWith("copy_preview", { imageId: "1" });
  expect(native.invoke).toHaveBeenCalledWith("quick_save_preview", {
    imageId: "1",
    timestamp: expect.stringMatching(/^\d{14}$/),
  });
  expect(
    native.invoke.mock.calls.filter(
      ([command]) => command === "commit_annotations",
    ),
  ).toHaveLength(1);
  expect(container.querySelector("img")).toBe(picture);
  expect(container.querySelector("canvas")).toBe(canvas);

  await act(async () => thumbnailRestoreButton()?.click());
  expect(native.invoke).toHaveBeenCalledWith("image_zoom", {
    thumbnail: false,
  });
  expect(thumbnailRestoreButton()).toBeNull();
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
});

it("uses Shift-double-click on annotations, waits for a sent wheel resize and restores on double-click", async () => {
  mockAnnotationCanvas();
  let finishWheel!: (scale: number) => void;
  const wheelResize = new Promise<number>((resolve) => {
    finishWheel = resolve;
  });
  native.invoke.mockImplementation(
    async (
      command: string,
      args?: { factor?: number; thumbnail?: boolean },
    ) => {
      if (command === "image_init")
        return {
          ...image,
          annotations: {
            operations: [
              {
                tool: "rectangle",
                start: { x: 20, y: 10 },
                end: { x: 60, y: 40 },
                color: "#ed3434",
                lineWidth: 3,
                fontFamily: "Arial",
                fontSize: 24,
                text: "",
                blockSize: 12,
              },
            ],
          },
        };
      if (command === "image_zoom")
        return args?.factor ? wheelResize : args?.thumbnail ? 30 : 100;
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  const canvas = container.querySelector("canvas")!;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
    left: 0,
    top: 0,
    width: 200,
    height: 100,
  } as DOMRect);
  const wheel = () =>
    canvas.dispatchEvent(
      new WheelEvent("wheel", { deltaY: -70, bubbles: true, cancelable: true }),
    );
  const double = (x: number, y: number, shiftKey = false) =>
    act(async () =>
      canvas.dispatchEvent(
        new MouseEvent("dblclick", {
          clientX: x,
          clientY: y,
          shiftKey,
          bubbles: true,
          cancelable: true,
        }),
      ),
    );
  await act(async () => wheel());
  await flushFrame();
  await act(async () => wheel());
  await double(30, 20, true);
  expect(native.invoke).not.toHaveBeenCalledWith("image_zoom", {
    thumbnail: true,
  });
  await act(async () => finishWheel(105));
  await flushFrame();
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_zoom"),
  ).toEqual([
    ["image_zoom", { factor: expect.any(Number) }],
    ["image_zoom", { thumbnail: true }],
  ]);
  expect(thumbnailRestoreButton()).not.toBeNull();
  await act(async () => {
    canvas.dispatchEvent(
      new MouseEvent("pointerdown", {
        button: 0,
        clientX: 30,
        clientY: 20,
        bubbles: true,
      }),
    );
    canvas.dispatchEvent(
      new MouseEvent("pointermove", {
        button: 0,
        clientX: 40,
        clientY: 20,
        bubbles: true,
      }),
    );
  });
  expect(native.invoke).toHaveBeenCalledWith("drag_image");
  await act(async () => wheel());
  await flushFrame();
  expect(
    native.invoke.mock.calls.filter(
      ([command, args]) => command === "image_zoom" && args.factor,
    ),
  ).toHaveLength(2);

  await double(30, 20);
  expect(native.invoke).toHaveBeenCalledWith("image_zoom", {
    thumbnail: false,
  });
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
  await double(100, 55);
  expect(native.invoke).toHaveBeenCalledWith("close_image");
});

it("hydrates an expanded thumbnail from native state and reopens its settings after a failed restore", async () => {
  const compact = {
    window: [0, 0, 130, 1],
    image: [0, 0, 130, 1],
    toolbar: [0, 0, 0, 0],
  };
  const expanded = {
    ...compact,
    window: [0, 0, 350, 170],
    toolbar: [0, 0, 350, 36],
    panel: [0, 36, 350, 36],
  };
  let fail = true;
  native.invoke.mockImplementation(
    async (command: string, args?: { open?: boolean }) => {
      if (command === "image_init")
        return { ...image, thumbnail: true, layout: expanded };
      if (command === "set_image_toolbar")
        return args?.open ? expanded : compact;
      if (command === "image_zoom") {
        if (fail) throw new Error("恢复尺寸失败");
        return 100;
      }
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  expect(thumbnailRestoreButton()).toBeNull();
  await act(async () => button("贴图设置").click());
  expect(button("恢复贴图尺寸").getAttribute("aria-pressed")).toBe("true");
  await act(async () => button("恢复贴图尺寸").click());
  expect(
    native.invoke.mock.calls.filter(
      ([command]) =>
        command === "set_image_toolbar" || command === "image_zoom",
    ),
  ).toEqual([
    ["set_image_toolbar", { open: false }],
    ["image_zoom", { thumbnail: false }],
    ["set_image_toolbar", { open: true }],
  ]);
  expect(button("恢复贴图尺寸").getAttribute("aria-pressed")).toBe("true");
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "恢复尺寸失败",
  );
  fail = false;
  await act(async () => button("恢复贴图尺寸").click());
  expect(thumbnailRestoreButton()).toBeNull();
  expect(container.querySelector(".pin-settings")).toBeNull();
});

it("loads a narrow native thumbnail with a focusable compact restore action", async () => {
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        thumbnail: true,
        layout: {
          window: [0, 0, 160, 1],
          image: [0, 0, 160, 1],
          toolbar: [0, 0, 0, 0],
        },
      };
    if (command === "image_zoom") return 100;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  const restore = thumbnailRestoreButton()!;
  expect(restore.parentElement).toBe(container.firstElementChild);
  await act(async () => restore.focus());
  expect(document.activeElement).toBe(restore);
  await act(async () => restore.click());
  expect(native.invoke).toHaveBeenCalledWith("image_zoom", {
    thumbnail: false,
  });
  expect(container.querySelector('[role="toolbar"]')).toBeNull();
  expect(document.activeElement).toBe(container.firstElementChild);
});

it("reports a failed thumbnail entry without blocking a retry from the image", async () => {
  let fail = true;
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return image;
    if (command === "image_zoom") {
      if (fail) throw new Error("暂时无法缩略显示");
      return 30;
    }
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  await act(async () => picture.dispatchEvent(new Event("load")));
  const enter = () =>
    act(async () =>
      picture.dispatchEvent(
        new MouseEvent("dblclick", {
          shiftKey: true,
          bubbles: true,
          cancelable: true,
        }),
      ),
    );
  await enter();
  expect(thumbnailRestoreButton()).toBeNull();
  expect(container.querySelector(".pin-error")).toBeNull();
  expect(
    container.querySelector('.pin-thumbnail-feedback[role="alert"]')
      ?.textContent,
  ).toContain("暂时无法缩略显示");
  fail = false;
  await enter();
  expect(thumbnailRestoreButton()).not.toBeNull();
  expect(container.querySelector(".pin-thumbnail-feedback")).toBeNull();
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_zoom"),
  ).toEqual([
    ["image_zoom", { thumbnail: true }],
    ["image_zoom", { thumbnail: true }],
  ]);
});

it("applies a decimal pin zoom after collapsing and reads back an immediate native resize", async () => {
  const layout = (width: number, height: number) => ({
    window: [0, 0, width, height],
    image: [0, 0, width, height],
    toolbar: [0, 0, 200, 36],
    panel: [0, 36, 200, 36],
    vertical: false,
  });
  let height = 65;
  let width = 130;
  native.invoke.mockImplementation((command: string) => {
    if (command === "image_init")
      return Promise.resolve({ ...image, physicalPixels: true });
    if (command === "set_image_toolbar")
      return Promise.resolve(layout(width, height));
    if (command === "image_zoom") {
      width = 133;
      height = 67;
      windowEvents.get("resize")?.({ width, height });
      return Promise.resolve(66.5);
    }
    return Promise.resolve();
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const form = await openPinZoom();
  expect(form.querySelector("input")?.value).toBe("65");
  expect(button("应用缩放").disabled).toBe(true);
  await enterPinZoom(form, "65.00");
  expect(button("应用缩放").disabled).toBe(true);
  await act(async () =>
    form.dispatchEvent(
      new Event("submit", { bubbles: true, cancelable: true }),
    ),
  );
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_zoom",
    expect.anything(),
  );
  await enterPinZoom(form, "66.25");
  expect(button("应用缩放").disabled).toBe(false);
  await act(async () => button("应用缩放").click());
  expect(
    native.invoke.mock.calls.filter(
      ([command]) =>
        command === "set_image_toolbar" || command === "image_zoom",
    ),
  ).toEqual([
    ["set_image_toolbar", { open: true }],
    ["set_image_toolbar", { open: false }],
    ["image_zoom", { percent: 66.25 }],
  ]);
  expect(container.querySelector(".pin-settings")).toBeNull();
  expect(
    container.querySelector<HTMLElement>(".image-surface")?.style.width,
  ).toBe("133px");
  expect(container.querySelector(".pin-zoom")?.textContent).toBe("66.5%");
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_init"),
  ).toHaveLength(1);
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "first",
  );
});

it("applies physical width to the rotated source, and restores the draft when zoom fails", async () => {
  const layout = {
    window: [0, 0, 200, 400],
    image: [0, 0, 100, 200],
    toolbar: [100, 0, 36, 400],
    panel: [136, 0, 64, 400],
    vertical: true,
  };
  native.invoke.mockImplementation((command: string) => {
    if (command === "image_init")
      return Promise.resolve({
        ...image,
        orientation: { quarterTurns: 1, mirrored: false },
      });
    if (command === "set_image_toolbar") return Promise.resolve(layout);
    if (command === "image_zoom") return Promise.reject("缩放暂不可用");
    return Promise.resolve();
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const form = await openPinZoom();
  const mode = form.querySelector("select")!;
  await act(async () => {
    mode.value = "width";
    mode.dispatchEvent(new Event("change", { bubbles: true }));
  });
  expect(form.querySelector("input")?.value).toBe("100");
  await enterPinZoom(form, "801");
  await act(async () => button("应用缩放").click());
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "800%",
  );
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_zoom",
    expect.anything(),
  );
  await enterPinZoom(form, "150");
  await act(async () => button("应用缩放").click());
  expect(
    native.invoke.mock.calls.filter(
      ([command]) =>
        command === "set_image_toolbar" || command === "image_zoom",
    ),
  ).toEqual([
    ["set_image_toolbar", { open: true }],
    ["set_image_toolbar", { open: false }],
    ["image_zoom", { percent: 150 }],
    ["set_image_toolbar", { open: true }],
  ]);
  const reopened =
    container.querySelector<HTMLFormElement>(".pin-precise-zoom")!;
  expect(reopened).not.toBeNull();
  expect(reopened.querySelector("select")?.value).toBe("width");
  expect(reopened.querySelector("input")?.value).toBe("150");
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "缩放暂不可用",
  );
  const escape = new KeyboardEvent("keydown", {
    key: "Escape",
    cancelable: true,
    bubbles: true,
  });
  await act(async () => reopened.querySelector("input")!.dispatchEvent(escape));
  expect(escape.defaultPrevented).toBe(true);
  expect(reopened.querySelector("input")?.value).toBe("100");
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
});

it("keeps the panel open when a precise height would exceed the other physical axis cap", async () => {
  const source = { ...image, width: 6000, height: 5000 };
  Object.defineProperties(HTMLImageElement.prototype, {
    naturalWidth: { configurable: true, get: () => source.width },
    naturalHeight: { configurable: true, get: () => source.height },
  });
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "image_init" ? source : undefined),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const form = await openPinZoom();
  const mode = form.querySelector("select")!;
  await act(async () => {
    mode.value = "height";
    mode.dispatchEvent(new Event("change", { bubbles: true }));
  });
  await enterPinZoom(form, "30000");
  await act(async () => button("应用缩放").click());
  expect(form.querySelector("input")?.value).toBe("30000");
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "27307 px",
  );
  expect(native.invoke).not.toHaveBeenCalledWith("set_image_toolbar", {
    open: false,
  });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_zoom",
    expect.anything(),
  );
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
    container.querySelector(".image-surface")?.dispatchEvent(event);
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
    container.querySelector(".image-surface")?.dispatchEvent(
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
  for (const name of [
    "移动与选择",
    "文字",
    "形状",
    "打码",
    "保存",
    "贴图",
    "完成",
  ]) {
    expect(button(name).querySelector("svg")).not.toBeNull();
    expect(button(name).title).toBe(
      name === "保存" ? "保存（Shift+点击快速保存，Ctrl/⌘+Shift+S）" : name,
    );
  }
});

it("draws the selection border in the editor and a separate pin border on the image surface", async () => {
  native.invoke.mockResolvedValue({
    ...image,
    border: { width: 6, color: "#ff0000" },
    pinBorder: { width: 3, color: "#123456", lineStyle: "dashed" },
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
  expect(container.querySelector(".pin-border")).toBeNull();
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  expect(
    container.querySelector<HTMLElement>(".image-surface")?.style.outline,
  ).toBe("");
  const pinBorder = container.querySelector<HTMLElement>(
    ".image-surface > .pin-border",
  )!;
  expect(pinBorder.style.outline).toBe("3px dashed #123456");
  expect(pinBorder.style.outlineOffset).toBe("-3px");
  expect(container.querySelector("img")?.src).toBe(
    "data:image/png;base64,first",
  );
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
    container
      .querySelector(".image-surface")
      ?.dispatchEvent(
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
  expect(container.querySelector(".pin-zoom")).toBeNull();
  await act(async () => windowEvents.get("scale")?.({ width: 60, height: 30 }));
  expect(container.querySelector(".pin-zoom")).toBeNull();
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
  expect(button("保存").disabled).toBe(true);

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

  native.invoke.mockClear();
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  expect(native.invoke).toHaveBeenCalledWith("image_init", {
    consumedGeneration: "1",
  });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_ready",
    expect.anything(),
  );

  native.invoke.mockClear();
  let resolveStaleLoad!: (value: typeof image) => void;
  native.invoke.mockImplementation(
    (command: string, args?: { clearedGeneration?: string }) => {
      if (command === "image_init" && !args)
        return new Promise((resolve) => {
          resolveStaleLoad = resolve;
        });
      if (command === "image_init")
        expect(container.querySelector("img")).toBeNull();
      return Promise.resolve();
    },
  );
  const previewChanged = events.handlers.get("pinora://preview-changed") as
    ((event?: { payload: string }) => void) | undefined;
  await act(async () => previewChanged?.());
  await act(async () => previewChanged?.());
  expect(native.invoke).toHaveBeenCalledTimes(1);
  await act(async () => previewChanged?.({ payload: "2" }));
  expect(container.querySelector("img")).toBeNull();
  expect(native.invoke).not.toHaveBeenCalledWith("image_init", {
    clearedGeneration: "2",
  });
  await act(async () => resolveStaleLoad(image));
  expect(container.querySelector("img")).toBeNull();
  expect(native.invoke).toHaveBeenCalledWith("image_init", {
    consumedGeneration: "1",
  });
  expect(native.invoke).toHaveBeenCalledWith("image_init", {
    clearedGeneration: "2",
  });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_ready",
    expect.anything(),
  );
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? { ...image, imageId: "2", pngBase64: "replacement" }
        : undefined,
    ),
  );
  await act(async () => previewChanged?.());
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "replacement",
  );
});

it.each(["1", "3"])(
  "releases a retired editor image when its decode settles under generation %s",
  async (imageId) => {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: false })),
    );
    const oldImage = container.querySelector<HTMLImageElement>("img")!;
    let finishDecode!: () => void;
    vi.spyOn(oldImage, "decode").mockImplementationOnce(
      () =>
        new Promise<void>((resolve) => {
          finishDecode = resolve;
        }),
    );
    await act(async () => oldImage.dispatchEvent(new Event("load")));
    native.invoke.mockClear();
    const previewChanged = events.handlers.get("pinora://preview-changed") as
      ((event?: { payload: string }) => void) | undefined;
    await act(async () => previewChanged?.({ payload: "2" }));
    native.invoke.mockImplementation((command: string) =>
      Promise.resolve(
        command === "image_init"
          ? { ...image, imageId, pngBase64: "newer" }
          : undefined,
      ),
    );
    await act(async () => previewChanged?.());
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "newer",
    );
    expect(native.invoke).not.toHaveBeenCalledWith("image_init", {
      clearedGeneration: "2",
    });
    await act(async () => finishDecode());
    expect(native.invoke).toHaveBeenCalledWith("image_init", {
      clearedGeneration: "2",
    });
  },
);

function mockAnnotationCanvas() {
  const drawImage = vi.fn();
  vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockImplementation(
    function (this: HTMLCanvasElement) {
      return {
        canvas: this,
        clearRect: vi.fn(),
        drawImage,
        fillRect: vi.fn(),
        setTransform: vi.fn(),
        save: vi.fn(),
        restore: vi.fn(),
        strokeRect: vi.fn(),
        measureText: vi.fn((value: string) => ({ width: value.length * 10 })),
      } as unknown as CanvasRenderingContext2D;
    },
  );
  vi.spyOn(HTMLCanvasElement.prototype, "toBlob").mockImplementation(
    (callback) => callback(new Blob(["png"], { type: "image/png" })),
  );
  vi.spyOn(FileReader.prototype, "readAsDataURL").mockImplementation(function (
    this: FileReader,
  ) {
    Object.defineProperty(this, "result", {
      value: "data:image/png;base64,cG5n",
    });
    this.dispatchEvent(new ProgressEvent("load"));
  });
  return drawImage;
}
async function drawRectangle() {
  const original = container.querySelector("img")!;
  Object.defineProperties(original, {
    naturalWidth: { configurable: true, value: 200 },
    naturalHeight: { configurable: true, value: 100 },
  });
  await act(async () => button("形状").click());
  await act(async () => button("方框").click());
  const canvas = container.querySelector("canvas")!;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
    x: 0,
    y: 0,
    left: 0,
    top: 0,
    right: 100,
    bottom: 50,
    width: 100,
    height: 50,
    toJSON: () => ({}),
  });
  await act(async () => {
    canvas.dispatchEvent(
      new MouseEvent("pointerdown", {
        bubbles: true,
        button: 0,
        clientX: 10,
        clientY: 5,
      }),
    );
    canvas.dispatchEvent(
      new MouseEvent("pointerup", {
        bubbles: true,
        button: 0,
        clientX: 30,
        clientY: 20,
      }),
    );
  });
  await flushFrame();
  return canvas;
}

it("commits original-resolution annotation before output, keeps history, and flushes shortcut pin", async () => {
  mockAnnotationCanvas();
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const canvas = await drawRectangle();
  expect([canvas.width, canvas.height]).toEqual([200, 100]);
  expect(button("撤销标注").disabled).toBe(false);
  await act(async () => button("保存").click());
  const commands = native.invoke.mock.calls.map(([command]) => command);
  expect(commands.indexOf("commit_annotations")).toBeLessThan(
    commands.indexOf("save_preview"),
  );
  expect(native.invoke).toHaveBeenCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: {
      operations: [
        expect.objectContaining({
          tool: "rectangle",
          start: { x: 20, y: 10 },
          end: { x: 60, y: 40 },
        }),
      ],
    },
  });
  expect(button("撤销标注").disabled).toBe(false);
  native.invoke.mockClear();
  await act(async () => events.handlers.get("pinora://pin-requested")?.());
  expect(native.invoke).toHaveBeenCalledWith("pin_preview", { imageId: "1" });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "commit_annotations",
    expect.anything(),
  );
  await act(async () => button("撤销标注").click());
  expect(button("重做标注").disabled).toBe(false);
  native.invoke.mockClear();
  await act(async () => button("保存").click());
  expect(native.invoke).toHaveBeenCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: [] },
  });
  expect(native.invoke).toHaveBeenCalledWith("save_preview", {
    imageId: "1",
    timestamp: expect.stringMatching(/^\d{14}$/),
  });
});

it("restores undo and redo when a retired editor reloads the same image", async () => {
  mockAnnotationCanvas();
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await drawRectangle();
  await act(async () => button("撤销标注").click());
  const previewChanged = events.handlers.get("pinora://preview-changed") as
    ((event?: { payload: string }) => void) | undefined;
  native.invoke.mockResolvedValueOnce(null);
  await act(async () => previewChanged?.());
  expect(button("重做标注").disabled).toBe(false);
  await act(async () => previewChanged?.({ payload: "2" }));
  expect(container.querySelector("img")).toBeNull();
  await act(async () => previewChanged?.());
  expect(button("重做标注").disabled).toBe(false);
  await act(async () => button("重做标注").click());
  expect(button("撤销标注").disabled).toBe(false);
});

it("keeps edits after commit failure and never outputs an old image", async () => {
  mockAnnotationCanvas();
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await drawRectangle();
  native.invoke.mockImplementation((command: string) =>
    command === "commit_annotations"
      ? Promise.reject("标注暂存失败")
      : Promise.resolve(),
  );
  native.invoke.mockClear();
  await act(async () => button("保存").click());
  expect(native.invoke).not.toHaveBeenCalledWith(
    "save_preview",
    expect.anything(),
  );
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "标注暂存失败",
  );
  expect(button("撤销标注").disabled).toBe(false);
  native.invoke.mockResolvedValue(undefined);
  await act(async () => button("完成").click());
  expect(native.invoke).toHaveBeenCalledWith(
    "commit_annotations",
    expect.anything(),
  );
  expect(native.invoke).toHaveBeenCalledWith("close_image", {
    imageId: "1",
    skipCopy: false,
  });
});

it("does not hijack text-copy or Escape inside annotation inputs", async () => {
  mockAnnotationCanvas();
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () => button("文字").click());
  const canvas = container.querySelector("canvas")!;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
    left: 0,
    top: 0,
    width: 200,
    height: 100,
  } as DOMRect);
  await act(async () =>
    canvas.dispatchEvent(
      new MouseEvent("pointerdown", {
        button: 0,
        clientX: 10,
        clientY: 10,
        bubbles: true,
      }),
    ),
  );
  const input = container.querySelector('textarea[aria-label="标注文字"]')!;
  native.invoke.mockClear();
  await act(async () => {
    input.dispatchEvent(
      new KeyboardEvent("keydown", { bubbles: true, key: "c", ctrlKey: true }),
    );
    input.dispatchEvent(
      new KeyboardEvent("keydown", { bubbles: true, key: "Escape" }),
    );
  });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "copy_preview",
    expect.anything(),
  );
  expect(native.invoke).not.toHaveBeenCalledWith(
    "close_image",
    expect.anything(),
  );
});

it("waits for decoding and matches Windows physical layout without waiting for hidden rAF", async () => {
  vi.stubGlobal("devicePixelRatio", 1.25);
  vi.stubGlobal("innerWidth", 720);
  vi.stubGlobal("innerHeight", 320);
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? {
            ...image,
            physicalPixels: true,
            layout: {
              window: [0, 0, 900, 400],
              image: [25, 0, 200, 100],
              toolbar: [0, 108, 450, 220],
            },
          }
        : undefined,
    ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const original = container.querySelector("img")!;
  vi.spyOn(original, "getBoundingClientRect").mockReturnValue({
    x: 20,
    y: 0,
    left: 20,
    top: 0,
    right: 180,
    bottom: 80,
    width: 160,
    height: 80,
    toJSON: () => ({}),
  });
  let decoded: (() => void) | undefined;
  Object.defineProperty(original, "decode", {
    configurable: true,
    value: () =>
      new Promise<void>((resolve) => {
        decoded = resolve;
      }),
  });
  await act(async () => original.dispatchEvent(new Event("load")));
  expect(native.invoke).not.toHaveBeenCalledWith("image_ready", {
    imageId: "1",
  });
  expect(
    container.querySelector<HTMLElement>(".image-surface")?.style.width,
  ).toBe("160px");
  await act(async () => decoded?.());
  expect(frames.size).toBe(0);
  expect(native.invoke).toHaveBeenCalledWith("image_ready", { imageId: "1" });
});

it("rejects decoded source dimensions that differ from the screenshot contract", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const original = container.querySelector("img")!;
  Object.defineProperty(original, "naturalWidth", {
    configurable: true,
    value: 100,
  });
  await act(async () => original.dispatchEvent(new Event("load")));
  expect(native.invoke).not.toHaveBeenCalledWith("image_ready", {
    imageId: "1",
  });
  expect(native.invoke).toHaveBeenCalledWith("image_ready", {
    imageId: "1",
    failed: true,
  });
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "原始尺寸",
  );
});

it("does not show an editor after its pending image decode was unmounted", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const original = container.querySelector("img")!;
  let decoded: (() => void) | undefined;
  Object.defineProperty(original, "decode", {
    configurable: true,
    value: () =>
      new Promise<void>((resolve) => {
        decoded = resolve;
      }),
  });
  await act(async () => original.dispatchEvent(new Event("load")));
  await act(async () => root.unmount());
  await act(async () => decoded?.());
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_ready",
    expect.anything(),
  );
});

it("does not enable annotation tools when native draft protection cannot be reserved", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  native.invoke.mockImplementation((command: string) =>
    command === "begin_annotations"
      ? Promise.reject("标注保护失败")
      : Promise.resolve(),
  );
  await act(async () => button("文字").click());
  expect(native.invoke).toHaveBeenCalledWith("begin_annotations", {
    imageId: "1",
  });
  expect(button("文字").getAttribute("aria-pressed")).toBe("false");
  expect(container.querySelector('[aria-label="标注字号"]')).toBeNull();
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "标注保护失败",
  );
});

it("keeps displayed editor pixels unscaled after monitor DPR changes and removes listeners", async () => {
  const media: { query: string; change?: () => void; removed: boolean }[] = [];
  vi.stubGlobal("matchMedia", (query: string) => {
    const current = {
      query,
      change: undefined as (() => void) | undefined,
      removed: false,
    };
    media.push(current);
    return {
      addEventListener: (_event: string, changed: () => void) => {
        current.change = changed;
      },
      removeEventListener: (_event: string, changed: () => void) => {
        if (current.change === changed) current.removed = true;
      },
    };
  });
  vi.stubGlobal("devicePixelRatio", 1.25);
  vi.stubGlobal("innerWidth", 720);
  vi.stubGlobal("innerHeight", 320);
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? {
            ...image,
            physicalPixels: true,
            layout: {
              window: [0, 0, 900, 400],
              image: [25, 0, 200, 100],
              toolbar: [0, 108, 450, 220],
            },
          }
        : undefined,
    ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const original = container.querySelector("img")!;
  vi.spyOn(original, "getBoundingClientRect").mockReturnValue({
    x: 20,
    y: 0,
    left: 20,
    top: 0,
    right: 180,
    bottom: 80,
    width: 160,
    height: 80,
    toJSON: () => ({}),
  });
  await act(async () => original.dispatchEvent(new Event("load")));
  expect(native.invoke).toHaveBeenCalledWith("image_ready", { imageId: "1" });
  native.invoke.mockClear();
  const surface = container.querySelector<HTMLElement>(".image-surface")!;
  expect(surface.style.width).toBe("160px");
  const controls = container.querySelector<HTMLElement>(".image-controls")!;
  expect(controls.style.width).toBe("380px");
  expect(controls.style.height).toBe("36px");
  await act(async () => {
    vi.stubGlobal("devicePixelRatio", 2);
    media[0].change?.();
  });
  expect(surface.style.width).toBe("100px");
  expect(surface.style.transform).toBe("translate(12.5px, 0px)");
  expect(controls.style.width).toBe("380px");
  expect(controls.style.maxWidth).toBe("100vw");
  expect(media[0].removed).toBe(true);
  expect(media[1].query).toBe("(resolution: 2dppx)");
  await act(async () => {
    vi.stubGlobal("devicePixelRatio", 1.5);
    window.dispatchEvent(new Event("resize"));
  });
  expect(parseFloat(surface.style.width) * 1.5).toBeCloseTo(200);
  expect(media[1].removed).toBe(true);
  expect(media[2].query).toBe("(resolution: 1.5dppx)");
  const canvas = container.querySelector("canvas")!;
  expect([canvas.width, canvas.height]).toEqual([200, 100]);
  expect(native.invoke).not.toHaveBeenCalledWith(
    "image_ready",
    expect.anything(),
  );
  await act(async () => root.unmount());
  expect(media[2].removed).toBe(true);
  await act(async () => {
    vi.stubGlobal("devicePixelRatio", 3);
    media[2].change?.();
    window.dispatchEvent(new Event("resize"));
  });
  expect(media).toHaveLength(3);
});

it("prepares the transparent native shell before checking a hidden viewport", async () => {
  vi.stubGlobal("devicePixelRatio", 1.25);
  vi.stubGlobal("innerWidth", 10);
  vi.stubGlobal("innerHeight", 10);
  const layout = {
    window: [0, 0, 900, 400],
    image: [25, 0, 200, 100],
    toolbar: [0, 108, 450, 220],
  };
  native.invoke.mockImplementation((command: string) => {
    if (command === "image_init")
      return Promise.resolve({ ...image, physicalPixels: true, layout });
    if (command === "image_prepare") {
      expect(
        (container.firstElementChild as HTMLElement).style.visibility,
      ).toBe("hidden");
      vi.stubGlobal("innerWidth", 720);
      vi.stubGlobal("innerHeight", 320);
    }
    return Promise.resolve();
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const original = container.querySelector("img")!;
  vi.spyOn(original, "getBoundingClientRect").mockReturnValue({
    width: 160,
    height: 80,
  } as DOMRect);
  await act(async () => original.dispatchEvent(new Event("load")));
  const commands = native.invoke.mock.calls.map(([command]) => command);
  expect(commands.indexOf("image_prepare")).toBeLessThan(
    commands.indexOf("image_ready"),
  );
  expect(native.invoke).toHaveBeenCalledWith("image_prepare", { imageId: "1" });
  expect(native.invoke).toHaveBeenCalledWith("image_ready", { imageId: "1" });
  expect((container.firstElementChild as HTMLElement).style.visibility).toBe(
    "",
  );
  expect(document.activeElement).toBe(container.firstElementChild);
});

it("rejects a real displayed image mismatch after native viewport preparation", async () => {
  vi.stubGlobal("devicePixelRatio", 1.25);
  vi.stubGlobal("innerWidth", 720);
  vi.stubGlobal("innerHeight", 320);
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? {
            ...image,
            physicalPixels: true,
            layout: {
              window: [0, 0, 900, 400],
              image: [0, 0, 200, 100],
              toolbar: [0, 108, 450, 220],
            },
          }
        : undefined,
    ),
  );
  vi.useFakeTimers();
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: false })),
    );
    const original = container.querySelector("img")!;
    vi.spyOn(original, "getBoundingClientRect").mockReturnValue({
      width: 158,
      height: 80,
    } as DOMRect);
    await act(async () => original.dispatchEvent(new Event("load")));
    await act(async () => vi.advanceTimersByTimeAsync(2100));
    expect(native.invoke).toHaveBeenCalledWith("image_prepare", {
      imageId: "1",
    });
    expect(native.invoke).not.toHaveBeenCalledWith("image_ready", {
      imageId: "1",
    });
    expect(native.invoke).toHaveBeenCalledWith("image_ready", {
      imageId: "1",
      failed: true,
      viewport: [720, 320, 1.25, 158, 80],
    });
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "显示比例尚未稳定",
    );
  } finally {
    vi.useRealTimers();
  }
});

it("expands a small pin for the shared toolbar and restores its image-only bounds", async () => {
  const layout = {
    window: [50, 100, 400, 300],
    image: [20, 0, 200, 100],
    toolbar: [0, 108, 360, 176],
  };
  native.invoke.mockImplementation(
    (command: string, args?: { open?: boolean }) =>
      Promise.resolve(
        command === "image_init"
          ? { ...image, imageId: "pin-1" }
          : command === "set_image_toolbar"
            ? args?.open
              ? layout
              : null
            : undefined,
      ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const original = container.querySelector("img")!;
  Object.defineProperty(original, "complete", {
    configurable: true,
    value: true,
  });
  await act(async () => original.dispatchEvent(new Event("load")));
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_ready"),
  ).toHaveLength(1);
  const toggle = () =>
    container.firstElementChild?.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    );
  await act(async () => toggle());
  expect(native.invoke).toHaveBeenCalledWith("set_image_toolbar", {
    open: true,
  });
  expect(container.querySelector('[role="toolbar"]')).not.toBeNull();
  expect(button("贴图")).not.toBeNull();
  for (const label of ["移动与选择", "文字", "形状", "打码", "完成"])
    expect(button(label).querySelector("svg")).not.toBeNull();
  expect(
    container.querySelector<HTMLElement>(".image-surface")?.style.width,
  ).toBe("50%");
  await act(async () => toggle());
  expect(native.invoke).toHaveBeenCalledWith("set_image_toolbar", {
    open: false,
  });
  expect(container.querySelector('[role="toolbar"]')).toBeNull();
  expect(
    container.querySelector<HTMLElement>(".image-surface")?.style.width,
  ).toBe("");
  expect(container.querySelector("img")?.src).toContain("first");
  await act(async () => toggle());
  await act(async () => button("贴图").click());
  expect(container.querySelector('[role="toolbar"]')).toBeNull();
  expect(document.activeElement).toBe(container.firstElementChild);
  await act(async () =>
    document.activeElement?.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("close_image");
  expect(native.invoke).not.toHaveBeenCalledWith(
    "pin_preview",
    expect.anything(),
  );
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "image_ready"),
  ).toHaveLength(1);
});

it("restores editable pin objects over the source image and commits moved objects before saving", async () => {
  mockAnnotationCanvas();
  const annotation = {
    tool: "rectangle",
    start: { x: 20, y: 10 },
    end: { x: 60, y: 40 },
    color: "#ed3434",
    lineWidth: 3,
    fontFamily: "Arial",
    fontSize: 24,
    text: "",
    blockSize: 12,
  };
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? {
            ...image,
            imageId: "pin-1",
            pngBase64: "source-pixels",
            annotations: { operations: [annotation] },
          }
        : undefined,
    ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.firstElementChild?.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  const canvas = container.querySelector("canvas")!;
  vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
    left: 0,
    top: 0,
    width: 200,
    height: 100,
  } as DOMRect);
  await act(async () =>
    canvas.dispatchEvent(
      new MouseEvent("pointerdown", {
        button: 0,
        clientX: 30,
        clientY: 20,
        bubbles: true,
      }),
    ),
  );
  await act(async () =>
    canvas.dispatchEvent(
      new MouseEvent("pointerup", {
        button: 0,
        clientX: 40,
        clientY: 30,
        bubbles: true,
      }),
    ),
  );
  expect(native.invoke).not.toHaveBeenCalledWith("drag_image");
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "save_preview" ? true : undefined),
  );
  await act(async () => button("保存").click());
  expect(native.invoke).toHaveBeenCalledWith("commit_annotations", {
    imageId: "pin-1",
    pngBase64: "cG5n",
    document: {
      operations: [
        { ...annotation, start: { x: 30, y: 20 }, end: { x: 70, y: 50 } },
      ],
    },
  });
  expect(native.invoke).toHaveBeenCalledWith("save_preview", {
    imageId: "pin-1",
    timestamp: expect.stringMatching(/^\d{14}$/),
  });
  expect(container.querySelector("img")?.src).toContain("source-pixels");
  expect(container.textContent).toContain("图片已保存");
});

it("shows even 100% at the centre only while zooming and hides after the final request settles", async () => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    let done: ((percent: number) => void) | undefined;
    native.invoke.mockImplementation((command: string) =>
      command === "image_zoom"
        ? new Promise<number>((resolve) => {
            done = resolve;
          })
        : Promise.resolve(),
    );
    const wheel = () =>
      container.querySelector(".image-surface")?.dispatchEvent(
        new WheelEvent("wheel", {
          deltaY: -10,
          bubbles: true,
          cancelable: true,
        }),
      );
    await act(async () => wheel());
    await flushFrame();
    await act(async () => vi.advanceTimersByTimeAsync(1000));
    await act(async () => done?.(100));
    expect(container.querySelector(".pin-zoom")?.textContent).toBe("100%");
    await act(async () => vi.advanceTimersByTimeAsync(600));
    await act(async () => wheel());
    await flushFrame();
    await act(async () => vi.advanceTimersByTimeAsync(800));
    expect(container.querySelector(".pin-zoom")?.textContent).toBe("100%");
    await act(async () => done?.(101));
    await act(async () => vi.advanceTimersByTimeAsync(699));
    expect(container.querySelector(".pin-zoom")?.textContent).toBe("101%");
    await act(async () => vi.advanceTimersByTimeAsync(1));
    expect(container.querySelector(".pin-zoom")).toBeNull();
  } finally {
    vi.useRealTimers();
  }
});

it("keeps a collapsed pin on exact physical pixels across right-click and native resize", async () => {
  vi.stubGlobal("devicePixelRatio", 1.25);
  vi.stubGlobal("innerWidth", 160);
  vi.stubGlobal("innerHeight", 80);
  const collapsed = {
    window: [0, 0, 201, 101],
    image: [0, 0, 201, 101],
    toolbar: [0, 0, 0, 0],
    panel: [0, 0, 0, 0],
  };
  const expanded = {
    window: [0, 0, 350, 400],
    image: [10, 10, 201, 101],
    toolbar: [0, 120, 330, 45],
    panel: [0, 170, 330, 170],
  };
  Object.defineProperties(HTMLImageElement.prototype, {
    naturalWidth: { configurable: true, get: () => 201 },
    naturalHeight: { configurable: true, get: () => 101 },
  });
  native.invoke.mockImplementation(
    (command: string, args?: { open?: boolean }) =>
      Promise.resolve(
        command === "image_init"
          ? {
              ...image,
              width: 201,
              height: 101,
              imageId: "pin-9",
              physicalPixels: true,
              layout: collapsed,
            }
          : command === "set_image_toolbar"
            ? args?.open
              ? expanded
              : collapsed
            : undefined,
      ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  const picture = container.querySelector("img")!;
  vi.spyOn(picture, "getBoundingClientRect").mockReturnValue({
    width: 160.8,
    height: 80.8,
  } as DOMRect);
  await act(async () => picture.dispatchEvent(new Event("load")));
  expect(native.invoke).toHaveBeenCalledWith("image_prepare", {
    imageId: "pin-9",
  });
  const surface = container.querySelector<HTMLElement>(".image-surface")!;
  expect(surface.style.width).toBe("160.8px");
  expect(surface.style.height).toBe("80.8px");
  expect(container.querySelector(".source-pixels")).not.toBeNull();
  const toggle = () =>
    container.firstElementChild?.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    );
  await act(async () => toggle());
  expect(surface.style.width).toBe("160.8px");
  await act(async () =>
    button("保存").dispatchEvent(new MouseEvent("dblclick", { bubbles: true })),
  );
  expect(native.invoke).not.toHaveBeenCalledWith("close_image");
  await act(async () => toggle());
  expect(surface.style.width).toBe("160.8px");
  expect(container.querySelector("img")).toBe(picture);
  await act(async () =>
    windowEvents.get("resize")?.({ width: 203, height: 103 }),
  );
  expect(surface.style.width).toBe("162.4px");
  expect(surface.style.height).toBe("82.4px");
  expect(container.querySelector(".source-pixels")).toBeNull();
  expect(container.querySelector(".pin-zoom")).toBeNull();
});

it("renders side toolbars as a column with a separate parameter panel", async () => {
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? {
            ...image,
            layout: {
              window: [0, 0, 500, 600],
              image: [0, 0, 200, 100],
              toolbar: [210, 0, 36, 264],
              panel: [252, 0, 248, 136],
              vertical: true,
            },
          }
        : undefined,
    ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(container.querySelector(".image-controls.vertical")).not.toBeNull();
  expect(
    container
      .querySelector('[role="toolbar"]')
      ?.getAttribute("aria-orientation"),
  ).toBe("vertical");
  expect(button("保存").querySelector("svg")?.getAttribute("width")).toBe("16");
  const panel = container.querySelector<HTMLElement>(".image-options");
  expect(panel?.dataset.orientation).toBe("vertical");
  expect(panel?.style.left).toBe("50.4%");
  expect(panel?.style.height).toBe("44%");
});

it("does not restore a stale zoom hint after reopening the toolbar or cancelling a wheel burst", async () => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
  try {
    native.invoke.mockImplementation((command: string) =>
      Promise.resolve(
        command === "image_init"
          ? image
          : command === "image_zoom"
            ? 100
            : null,
      ),
    );
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const wheel = (deltaY: number) =>
      container
        .querySelector(".image-surface")
        ?.dispatchEvent(
          new WheelEvent("wheel", { deltaY, bubbles: true, cancelable: true }),
        );
    const toggle = () =>
      container.firstElementChild?.dispatchEvent(
        new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
      );
    await act(async () => wheel(-10));
    await flushFrame();
    expect(container.querySelector(".pin-zoom")?.textContent).toBe("100%");
    await act(async () => toggle());
    await act(async () => toggle());
    await act(async () => vi.advanceTimersByTimeAsync(1000));
    expect(container.querySelector(".pin-zoom")).toBeNull();
    await act(async () => wheel(-10));
    await flushFrame();
    expect(container.querySelector(".pin-zoom")).not.toBeNull();
    native.invoke.mockClear();
    await act(async () => {
      wheel(-10);
      wheel(10);
    });
    await flushFrame();
    await act(async () => vi.advanceTimersByTimeAsync(1000));
    expect(container.querySelector(".pin-zoom")).toBeNull();
    expect(native.invoke).not.toHaveBeenCalledWith(
      "image_zoom",
      expect.anything(),
    );
  } finally {
    vi.useRealTimers();
  }
});

it("constrains parameters beside the actual toolbar after a DPI change", async () => {
  vi.stubGlobal("devicePixelRatio", 2);
  vi.stubGlobal("innerWidth", 448);
  vi.stubGlobal("innerHeight", 384);
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "image_init"
        ? {
            ...image,
            physicalPixels: true,
            layout: {
              window: [128, 0, 896, 768],
              image: [0, 0, 360, 768],
              toolbar: [372, 0, 72, 528],
              panel: [368, 0, 528, 272],
              vertical: true,
            },
          }
        : undefined,
    ),
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const check = () => {
    const toolbar =
      container.querySelector<HTMLElement>(".image-controls")!.style;
    const panel = container.querySelector<HTMLElement>(".image-options")!.style;
    const tx = parseFloat(toolbar.left),
      tw = parseFloat(toolbar.width);
    const px = parseFloat(panel.left),
      pw = parseFloat(panel.width);
    expect(px >= tx + tw || px + pw <= tx).toBe(true);
    expect(px).toBeGreaterThanOrEqual(0);
    expect(px + pw).toBeLessThanOrEqual(window.innerWidth);
  };
  check();
  await act(async () => {
    vi.stubGlobal("devicePixelRatio", 3.5);
    window.dispatchEvent(new Event("resize"));
  });
  check();
});

it("projects a region toolbar at the monitor layout scale before showing the editor", async () => {
  vi.stubGlobal("devicePixelRatio", 1.25);
  native.invoke.mockImplementation(async (command: string) =>
    command === "image_init"
      ? {
          ...image,
          physicalPixels: true,
          layout: {
            window: [-182, 40, 730, 600],
            image: [40, 0, 400, 600],
            toolbar: [18, 70, 54, 570],
            panel: [72, 70, 540, 204],
            vertical: true,
            unitsPerPoint: 1.5,
          },
        }
      : undefined,
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const controls = container.querySelector<HTMLElement>(".image-controls")!;
  expect(controls.style.left).toBe("14.4px");
  expect(controls.style.top).toBe("56px");
  expect(controls.style.width).toBe("36px");
  expect(controls.style.height).toBe("380px");
  expect(controls.style.transform).toBe("scale(1.2)");
  expect(controls.firstElementChild?.getAttribute("data-density")).toBe(
    "regular",
  );
  const panel = container.querySelector<HTMLElement>(".image-options")!;
  expect(panel.style.left).toBe("57.6px");
  expect(panel.style.width).toBe("360px");
  expect(panel.style.transform).toBe("scale(1.2)");
});

it("keeps the native panel side when the viewport rounds down at fractional DPI", async () => {
  vi.stubGlobal("devicePixelRatio", 1.25);
  vi.stubGlobal("innerWidth", 352);
  vi.stubGlobal("innerHeight", 339);
  native.invoke.mockImplementation(async (command: string) =>
    command === "image_init"
      ? {
          ...image,
          height: 201,
          physicalPixels: true,
          layout: {
            window: [0, 0, 440, 424],
            image: [0, 0, 200, 201],
            toolbar: [0, 209, 440, 45],
            panel: [0, 254, 440, 170],
            vertical: false,
          },
        }
      : undefined,
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const panel = container.querySelector<HTMLElement>(".image-options")!;
  expect(panel.dataset.placement).toBe("below");
  expect(parseFloat(panel.style.top)).toBeCloseTo(203.2);
  expect(parseFloat(panel.style.height)).toBeCloseTo(135.8);
});

it.each([
  ["recognize", undefined],
  ["translate", "translation"],
] as const)(
  "opens %s after selection and restores editor shortcuts",
  async (action, mode) => {
    native.invoke.mockImplementation(async (command: string) => {
      if (command === "image_init") return image;
      if (command === "image_ready") return action;
    });
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: false })),
    );
    expect(native.invoke).not.toHaveBeenCalledWith(
      "open_ocr",
      expect.anything(),
    );
    await act(async () =>
      container.querySelector("img")?.dispatchEvent(new Event("load")),
    );
    expect(native.invoke).toHaveBeenCalledWith("open_ocr", {
      imageId: "1",
      ...(mode && { mode }),
    });
    expect(native.invoke).not.toHaveBeenCalledWith(
      "close_image",
      expect.anything(),
    );
    expect(container.querySelector("textarea")).toBeNull();

    const editor = container.querySelector<HTMLElement>(".image-window")!;
    editor.blur();
    expect(document.activeElement).toBe(document.body);
    window.dispatchEvent(new Event("focus"));
    expect(document.activeElement).toBe(editor);
    await act(async () =>
      document.activeElement!.dispatchEvent(
        new KeyboardEvent("keydown", {
          key: "c",
          ctrlKey: true,
          bubbles: true,
        }),
      ),
    );
    expect(native.invoke).toHaveBeenCalledWith("copy_preview", {
      imageId: "1",
    });

    button("保存").focus();
    window.dispatchEvent(new Event("focus"));
    expect(document.activeElement).toBe(button("保存"));
  },
);

it("keeps the source available after flushing annotations, during a pending translation launch", async () => {
  mockAnnotationCanvas();
  let settleCommit!: () => void;
  let settleOpen!: () => void;
  native.invoke.mockImplementation((command: string) => {
    if (command === "commit_annotations")
      return new Promise<void>((resolve) => {
        settleCommit = resolve;
      });
    if (command === "open_ocr")
      return new Promise<void>((resolve) => {
        settleOpen = resolve;
      });
    return Promise.resolve(command === "image_init" ? image : undefined);
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await drawRectangle();
  await act(async () => button("识别文字").click());
  expect(button("识别文字").getAttribute("aria-expanded")).toBe("true");
  expect(native.invoke).not.toHaveBeenCalledWith("open_ocr", expect.anything());
  await act(async () =>
    button("翻译").dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
  expect(document.activeElement).toBe(button("识别文字"));
  expect(button("识别文字").getAttribute("aria-expanded")).toBe("false");
  expect(native.invoke).not.toHaveBeenCalledWith(
    "close_image",
    expect.anything(),
  );

  await openTextTool("翻译");
  expect(native.invoke).not.toHaveBeenCalledWith("open_ocr", expect.anything());
  expect(button("保存").disabled).toBe(true);
  await act(async () => settleCommit());
  expect(native.invoke).toHaveBeenCalledWith("open_ocr", {
    imageId: "1",
    mode: "translation",
  });
  expect(button("识别文字").disabled).toBe(true);
  expect(button("撤销标注").disabled).toBe(false);
  expect(button("保存").disabled).toBe(false);
  await act(async () => button("保存").click());
  expect(native.invoke).toHaveBeenCalledWith("save_preview", {
    imageId: "1",
    timestamp: expect.stringMatching(/^\d{14}$/),
  });
  await act(async () => settleOpen());
  expect(button("识别文字").disabled).toBe(false);
});

it("keeps a new editor independent of an older pending text result", async () => {
  let rejectOld!: (message: string) => void;
  let resolveNew!: () => void;
  let nextImage = image;
  native.invoke.mockImplementation(
    (command: string, args?: { imageId?: string }) => {
      if (command === "image_init") return Promise.resolve(nextImage);
      if (command === "open_ocr") {
        return new Promise<void>((resolve, reject) => {
          if (args?.imageId === "1") rejectOld = reject;
          else resolveNew = resolve;
        });
      }
      return Promise.resolve();
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await openTextTool("OCR");
  expect(button("识别文字").disabled).toBe(true);

  nextImage = { ...image, imageId: "2", pngBase64: "second" };
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  expect(button("识别文字").disabled).toBe(false);
  await openTextTool("翻译");
  expect(native.invoke).toHaveBeenCalledWith("open_ocr", {
    imageId: "2",
    mode: "translation",
  });
  await act(async () => rejectOld("旧截图识别失败"));
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(button("识别文字").disabled).toBe(true);
  await act(async () => resolveNew());
  expect(button("识别文字").disabled).toBe(false);
});

it("reports OCR window creation failure on the editor and allows retry", async () => {
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return image;
    if (command === "open_ocr") throw new Error("无法打开窗口");
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await openTextTool("OCR");
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "无法打开窗口",
  );
  expect(container.querySelector("img")).not.toBeNull();
  expect(button("识别文字").disabled).toBe(false);
});

it.each([1.25, 1.5, 1.75, 2.5, 1.25 - 1e-7])(
  "uses native viewport preparation while keeping image pixels exact at DPR %s",
  async (ratio) => {
    const width = Math.floor(901 / ratio);
    const height = Math.floor(401 / ratio);
    vi.stubGlobal("devicePixelRatio", ratio);
    vi.stubGlobal("innerWidth", width);
    vi.stubGlobal("innerHeight", height);
    native.invoke.mockImplementation(async (command: string) =>
      command === "image_init"
        ? {
            ...image,
            physicalPixels: true,
            layout: {
              window: [0, 0, 901, 401],
              image: [0, 0, 200, 100],
              toolbar: [0, 110, 400, 45],
            },
          }
        : undefined,
    );
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: false })),
    );
    const original = container.querySelector("img")!;
    vi.spyOn(original, "getBoundingClientRect").mockReturnValue({
      width: 200 / ratio,
      height: 100 / ratio,
    } as DOMRect);
    await act(async () => original.dispatchEvent(new Event("load")));
    expect(native.invoke).toHaveBeenCalledWith("image_ready", { imageId: "1" });
    expect(container.querySelector('[role="alert"]')).toBeNull();
  },
);

it("opens OCR from the pin toolbar while the image controls remain usable", async () => {
  mockAnnotationCanvas();
  native.invoke.mockImplementation(async (command: string) =>
    command === "image_init" ? { ...image, imageId: "pin-1" } : null,
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  await act(async () =>
    container.firstElementChild!.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  expect(container.querySelector(".pin-settings")).toBeNull();
  await act(async () => button("贴图设置").click());
  expect(container.querySelector(".pin-settings")).not.toBeNull();
  await openTextTool("OCR");
  expect(native.invoke).toHaveBeenCalledWith("open_ocr", { imageId: "pin-1" });
  expect(container.querySelector(".pin-settings")).toBeNull();
  await act(async () => button("文字").click());
  expect(container.querySelector('[aria-label="标注字号"]')).not.toBeNull();
});

it("adjusts pin opacity with Ctrl+wheel, clamps it, and leaves normal zoom available", async () => {
  vi.useFakeTimers();
  try {
    await act(async () =>
      root.render(createElement(ImageWindow, { pinned: true })),
    );
    const wheel = (deltaY: number, ctrlKey = true) =>
      container.querySelector(".image-surface")!.dispatchEvent(
        new WheelEvent("wheel", {
          deltaY,
          ctrlKey,
          bubbles: true,
          cancelable: true,
        }),
      );
    await act(async () => wheel(100));
    expect(
      container.querySelector<HTMLElement>(".image-surface")!.style.opacity,
    ).toBe("0.95");
    expect(container.querySelector(".pin-zoom")?.textContent).toBe(
      "透明度 95%",
    );
    for (let i = 0; i < 30; i++) await act(async () => wheel(100));
    expect(
      container.querySelector<HTMLElement>(".image-surface")!.style.opacity,
    ).toBe("0.2");
    await act(async () =>
      container.firstElementChild!.dispatchEvent(
        new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
      ),
    );
    await act(async () => wheel(-100));
    expect(container.querySelector(".pin-zoom")?.textContent).toBe(
      "透明度 25%",
    );
    await act(async () => button("贴图设置").click());
    expect(
      container.querySelector<HTMLInputElement>('[aria-label="贴图透明度"]')!
        .value,
    ).toBe("25");
    await act(async () => vi.advanceTimersByTimeAsync(701));
    expect(container.querySelector(".pin-zoom")).toBeNull();
    expect(native.invoke).not.toHaveBeenCalledWith(
      "image_zoom",
      expect.anything(),
    );
  } finally {
    vi.useRealTimers();
  }
});

it.each([
  {
    id: "3",
    window: [1163, 731],
    css: [931, 586],
    source: [1163, 508],
    bounds: [930.4000244140624, 406.3999938964844],
  },
  {
    id: "4",
    window: [1123, 736],
    css: [899, 590],
    source: [1123, 513],
    bounds: [898.4000244140625, 410.3999938964844],
  },
  {
    id: "6",
    window: [1566, 702],
    css: [1254, 562],
    source: [1566, 649],
    bounds: [1252.800048828125, 519.2000122070313],
  },
  {
    id: "10",
    window: [400, 311],
    css: [320, 250],
    source: [399, 88],
    bounds: [319.20001220703125, 70.4000015258789],
  },
])(
  "accepts device log image $id without waiting on rounded CSS viewport dimensions",
  async (sample) => {
    vi.stubGlobal("devicePixelRatio", 1.25);
    vi.stubGlobal("innerWidth", sample.css[0]);
    vi.stubGlobal("innerHeight", sample.css[1]);
    Object.defineProperties(HTMLImageElement.prototype, {
      naturalWidth: { configurable: true, get: () => sample.source[0] },
      naturalHeight: { configurable: true, get: () => sample.source[1] },
    });
    native.invoke.mockImplementation(async (command: string) =>
      command === "image_init"
        ? {
            ...image,
            width: sample.source[0],
            height: sample.source[1],
            physicalPixels: true,
            layout: {
              window: [0, 0, ...sample.window],
              image: [0, 0, ...sample.source],
              toolbar: [0, 0, 400, 45],
            },
          }
        : undefined,
    );
    vi.useFakeTimers();
    try {
      await act(async () =>
        root.render(createElement(ImageWindow, { pinned: false })),
      );
      const original = container.querySelector("img")!;
      vi.spyOn(original, "getBoundingClientRect").mockReturnValue({
        width: sample.bounds[0],
        height: sample.bounds[1],
      } as DOMRect);
      await act(async () => original.dispatchEvent(new Event("load")));
      expect(native.invoke).toHaveBeenCalledWith("image_prepare", {
        imageId: "1",
      });
      expect(native.invoke).toHaveBeenCalledWith("image_ready", {
        imageId: "1",
      });
      expect(container.querySelector('[role="alert"]')).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  },
);

it("preserves the screenshot and reports a failed native WebView bounds check", async () => {
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init")
      return {
        ...image,
        physicalPixels: true,
        layout: {
          window: [0, 0, 400, 311],
          image: [0, 0, 200, 100],
          toolbar: [0, 108, 400, 45],
        },
      };
    if (command === "image_prepare")
      throw new Error(
        "截图视图原生边界校验失败 expected=400x311 actual=400x310",
      );
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  await act(async () =>
    container.querySelector("img")!.dispatchEvent(new Event("load")),
  );
  expect(native.invoke).not.toHaveBeenCalledWith("image_ready", {
    imageId: "1",
  });
  expect(native.invoke).toHaveBeenCalledWith(
    "image_ready",
    expect.objectContaining({ imageId: "1", failed: true }),
  );
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "原生边界校验失败",
  );
  expect(container.querySelector("img")).not.toBeNull();
});

it("activates the chosen tool after the editor is ready and only drags in move mode", async () => {
  mockAnnotationCanvas();
  let finishHandoff!: (action: "text") => void;
  const handoff = new Promise<"text">((resolve) => {
    finishHandoff = resolve;
  });
  let finishActivation!: () => void;
  const activation = new Promise<void>((resolve) => {
    finishActivation = resolve;
  });
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return { ...image, initialAction: "text" };
    if (command === "image_ready") return handoff;
    if (command === "begin_annotations") return activation;
    if (command === "drag_image")
      return {
        window: [40, 60, 400, 300],
        image: [0, 0, 200, 100],
        toolbar: [0, 106, 320, 36],
      };
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const photo = container.querySelector("img")!;
  await act(async () => photo.dispatchEvent(new Event("load")));
  const surface = container.querySelector<HTMLElement>(".image-window")!;
  expect(surface.style.visibility).toBe("");
  expect(surface.hasAttribute("inert")).toBe(true);
  expect(button("保存").disabled).toBe(false);
  expect(button("滚动截图").disabled).toBe(false);
  expect(button("撤销标注").disabled).toBe(true);
  expect(button("文字").getAttribute("aria-pressed")).toBe("true");
  await act(async () => button("保存").click());
  expect(native.invoke).not.toHaveBeenCalledWith(
    "save_preview",
    expect.anything(),
  );
  await act(async () => events.handlers.get("pinora://pin-requested")?.());
  expect(native.invoke).not.toHaveBeenCalledWith(
    "pin_preview",
    expect.anything(),
  );
  await act(async () => events.handlers.get("pinora://preview-changed")?.());
  expect(surface.hasAttribute("inert")).toBe(true);
  await act(async () => finishHandoff("text"));
  expect(surface.hasAttribute("inert")).toBe(true);
  expect(button("文字").getAttribute("aria-pressed")).toBe("true");
  await act(async () => finishActivation());
  expect(surface.hasAttribute("inert")).toBe(false);
  expect(button("文字").getAttribute("aria-pressed")).toBe("true");
  expect(
    native.invoke.mock.calls.filter(
      ([command]) => command === "begin_annotations",
    ),
  ).toEqual([["begin_annotations", { imageId: "1" }]]);
  const drag = async (target: Element) => {
    await act(async () => {
      target.dispatchEvent(
        new MouseEvent("pointerdown", {
          button: 0,
          clientX: 10,
          bubbles: true,
        }),
      );
      target.dispatchEvent(
        new MouseEvent("pointermove", { clientX: 20, bubbles: true }),
      );
      target.dispatchEvent(
        new MouseEvent("pointerup", { clientX: 20, bubbles: true }),
      );
    });
  };
  const canvas = container.querySelector("canvas")!;
  canvas.getBoundingClientRect = () =>
    new DOMRect(0, 0, image.width, image.height);
  await drag(canvas);
  expect(native.invoke).not.toHaveBeenCalledWith(
    "drag_image",
    expect.anything(),
  );
  await act(async () => button("移动与选择").click());
  await drag(photo);
  expect(
    native.invoke.mock.calls.filter(([command]) => command === "drag_image"),
  ).toEqual([["drag_image", { imageId: "1" }]]);
  expect(photo.closest<HTMLElement>(".image-surface")?.style.width).toBe("50%");
  await act(async () => photo.dispatchEvent(new Event("load")));
  expect(button("文字").getAttribute("aria-pressed")).toBe("false");
});

it("flushes the matching editor for background replacement", async () => {
  mockAnnotationCanvas();
  let failCommit = true;
  native.invoke.mockImplementation(
    async (command: string, args?: { requestId?: string }) => {
      if (command === "commit_annotations" && failCommit)
        throw new Error("无法提交旧标注");
      if (command === "image_init") return image;
      if (command === "replacement_ready" && args?.requestId === "stalled")
        return new Promise(() => {});
    },
  );
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const replace = events.handlers.get("pinora://replacement-requested") as
    ((event: { payload: [string, string] }) => void) | undefined;
  await act(async () => replace?.({ payload: ["7", "older"] }));
  expect(native.invoke).toHaveBeenCalledWith("replacement_ready", {
    requestId: "7",
    imageId: "older",
    error: expect.any(String),
  });
  await drawRectangle();
  await act(async () => replace?.({ payload: ["failed", "1"] }));
  expect(native.invoke).toHaveBeenCalledWith("replacement_ready", {
    requestId: "failed",
    imageId: "1",
    error: expect.stringContaining("无法提交旧标注"),
  });
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "无法提交旧标注",
  );
  failCommit = false;
  await act(async () => replace?.({ payload: ["8", "1"] }));
  const commands = native.invoke.mock.calls.map(([command]) => command);
  expect(native.invoke).toHaveBeenCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: [expect.objectContaining({ tool: "rectangle" })] },
  });
  expect(commands.indexOf("commit_annotations")).toBeLessThan(
    commands.lastIndexOf("replacement_ready"),
  );
  expect(native.invoke).toHaveBeenCalledWith("replacement_ready", {
    requestId: "8",
    imageId: "1",
    error: undefined,
  });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "close_image",
    expect.anything(),
  );
  expect(native.invoke).not.toHaveBeenCalledWith(
    "copy_preview",
    expect.anything(),
  );
  vi.useFakeTimers();
  try {
    await act(async () => replace?.({ payload: ["stalled", "1"] }));
    expect(button("完成").disabled).toBe(true);
    await act(async () => vi.advanceTimersByTimeAsync(30_000));
    expect(button("完成").disabled).toBe(false);
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "暂存超时",
    );
  } finally {
    vi.useRealTimers();
  }
});

it("starts one scroll capture from the editor and allows its replacement handshake", async () => {
  mockAnnotationCanvas();
  let cancel!: () => void;
  const capture = new Promise<null>((resolve) => {
    cancel = () => resolve(null);
  });
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return image;
    if (command === "start_scroll_capture") return capture;
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const photo = container.querySelector("img")!;
  await act(async () => photo.dispatchEvent(new Event("load")));
  await drawRectangle();
  const scroll = button("滚动截图");
  await act(async () => {
    scroll.click();
    scroll.click();
  });
  expect(
    native.invoke.mock.calls.filter(
      ([command]) => command === "start_scroll_capture",
    ),
  ).toEqual([["start_scroll_capture", { imageId: "1" }]]);
  expect(container.querySelector(".image-window")?.hasAttribute("inert")).toBe(
    true,
  );

  const replace = events.handlers.get("pinora://replacement-requested") as
    ((event: { payload: [string, string] }) => void) | undefined;
  await act(async () => replace?.({ payload: ["scroll", "1"] }));
  expect(native.invoke).toHaveBeenCalledWith("commit_annotations", {
    imageId: "1",
    pngBase64: "cG5n",
    document: { operations: [expect.objectContaining({ tool: "rectangle" })] },
  });
  expect(native.invoke).toHaveBeenCalledWith("replacement_ready", {
    requestId: "scroll",
    imageId: "1",
    error: undefined,
  });
  expect(scroll.disabled).toBe(true);
  await act(async () => cancel());
  expect(scroll.disabled).toBe(false);
  expect(container.querySelector("img")).toBe(photo);
  expect(button("撤销标注").disabled).toBe(false);
  expect(native.invoke).not.toHaveBeenCalledWith(
    "copy_preview",
    expect.anything(),
  );
});

it("keeps the source editor available if starting scroll capture fails", async () => {
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "image_init") return image;
    if (command === "start_scroll_capture") throw new Error("无法开始滚动截图");
  });
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  const photo = container.querySelector("img")!;
  await act(async () => photo.dispatchEvent(new Event("load")));
  await act(async () => button("滚动截图").click());
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "无法开始滚动截图",
  );
  expect(container.querySelector("img")).toBe(photo);
  expect(button("滚动截图").disabled).toBe(false);
});
