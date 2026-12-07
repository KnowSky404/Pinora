// @vitest-environment jsdom
import { act, createElement, type ComponentProps } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { DEFAULT_ANNOTATION_PREFERENCES } from "./annotation";
import type { ImageLayout } from "./contracts";
import {
  SelectionOverlay,
  type DesktopRect,
  type Point,
} from "./SelectionOverlay";

let container: HTMLDivElement;
let root: Root | undefined;
let surface: HTMLDivElement;
let nextFrame: number;
let frames: Map<number, FrameRequestCallback>;
const confirm = vi.fn<(start: Point, end: Point) => void>();
const cancel = vi.fn();
const props = {
  desktop: { x: -10, y: 0, width: 20, height: 10 },
  displays: [
    { x: -10, y: 0, width: 8, height: 10 },
    { x: 2, y: 0, width: 8, height: 10 },
  ],
  initialCursor: { x: -5, y: 1 },
  onConfirm: confirm,
  onCancel: cancel,
};

beforeEach(() => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  confirm.mockClear();
  cancel.mockClear();
  nextFrame = 0;
  frames = new Map();
  vi.stubGlobal(
    "requestAnimationFrame",
    vi.fn((callback: FrameRequestCallback) => {
      frames.set(++nextFrame, callback);
      return nextFrame;
    }),
  );
  vi.stubGlobal(
    "cancelAnimationFrame",
    vi.fn((id: number) => frames.delete(id)),
  );
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
});

afterEach(async () => {
  if (root) await act(async () => root?.unmount());
  container.remove();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

async function mount(
  initialCursor = props.initialCursor,
  overrides: Partial<ComponentProps<typeof SelectionOverlay>> = {},
) {
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        initialCursor,
        ...overrides,
      }),
    ),
  );
  surface = container.querySelector<HTMLDivElement>(
    '[aria-label="截图区域选择"]',
  )!;
  expect(document.activeElement).toBe(surface);
  surface.setPointerCapture = () => {};
  surface.getBoundingClientRect = () => ({
    left: 0,
    top: 0,
    width: 200,
    height: 100,
    right: 200,
    bottom: 100,
    x: 0,
    y: 0,
    toJSON() {},
  });
}

async function key(name: string, shiftKey = false, repeat = false) {
  await act(async () =>
    surface.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: name,
        shiftKey,
        repeat,
        bubbles: true,
      }),
    ),
  );
}

async function shortcut(name: string, modifiers: KeyboardEventInit) {
  await act(async () =>
    surface.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: name,
        ...modifiers,
        bubbles: true,
        cancelable: true,
      }),
    ),
  );
}

it("switches Windows readout units while keeping the capture's native coordinates", async () => {
  await mount(props.initialCursor, {
    pixelRatio: 2,
    displays: props.displays.map((display, index) => ({
      ...display,
      scaleFactor: index === 0 ? 1.25 : 1.5,
    })),
  });
  const select = container.querySelector<HTMLSelectElement>(
    ".selection-measurement-unit select",
  )!;
  const readout = () =>
    container.querySelector(".selection-status")?.textContent;
  expect(select.value).toBe("px");
  expect(select.labels?.[0]?.textContent).toContain("选区尺寸单位");
  await shortcut("a", { ctrlKey: true });
  expect(readout()).toBe("选区 -10, 0；8 × 10 px");
  await act(async () => {
    select.focus();
    select.value = "logical";
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
  expect(readout()).toBe("选区 -10, 0 px；6.4 × 8 DIP");
  const arrow = new KeyboardEvent("keydown", {
    key: "ArrowDown",
    bubbles: true,
    cancelable: true,
  });
  await act(async () => select.dispatchEvent(arrow));
  expect(document.activeElement).toBe(select);
  expect(arrow.defaultPrevented).toBe(false);
  expect(readout()).toBe("选区 -10, 0 px；6.4 × 8 DIP");
  surface.focus();
  await shortcut("a", { ctrlKey: true });
  expect(readout()).toBe(
    "选区 -10, 0；20 × 10 px（跨不同缩放屏幕，DIP 不可用）",
  );
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: 10, y: 10 },
  );
});

async function pointer(
  type: string,
  x: number,
  y: number,
  button = 0,
  pointerId = 1,
  target = surface,
) {
  const event = new MouseEvent(type, {
    button,
    clientX: x,
    clientY: y,
    bubbles: true,
  });
  Object.defineProperty(event, "pointerId", { value: pointerId });
  await act(async () => target.dispatchEvent(event));
}

it("refreshes an unselected frame from the button and ignores an unfinished pointer or keyboard range", async () => {
  const refresh = vi.fn();
  await mount(props.initialCursor, {
    windows: [props.desktop],
    onRefresh: refresh,
  });
  const button = container.querySelector<HTMLButtonElement>(
    '[aria-keyshortcuts="F5"]',
  )!;
  await act(async () => button.click());
  expect(refresh).toHaveBeenCalledExactlyOnceWith(null);
  refresh.mockClear();
  await pointer("pointerdown", 10, 10);
  await key("F5");
  expect(refresh).not.toHaveBeenCalled();
  await pointer("pointerup", 70, 40);
  await key("F5");
  expect(refresh).toHaveBeenCalledExactlyOnceWith({
    x: -9,
    y: 1,
    width: 6,
    height: 3,
  });
  refresh.mockClear();
  await pointer("contextmenu", 10, 10, 2);
  await key(" ");
  await key("F5");
  expect(refresh).not.toHaveBeenCalled();
});

it("keeps an unavailable history replay in the normal selector", async () => {
  const show = vi.fn();
  await mount(props.initialCursor, {
    windows: [props.desktop],
    historyFailed: true,
    onShowHistory: show,
  });
  expect(surface.dataset.adjusting).toBe("false");
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "已保留当前画面",
  );
  const button = container.querySelector<HTMLButtonElement>(
    '[aria-keyshortcuts=","]',
  )!;
  await act(async () => button.click());
  expect(show).toHaveBeenCalledExactlyOnceWith(null);
  show.mockClear();
  await pointer("pointerdown", 10, 10);
  await key(",");
  expect(show).not.toHaveBeenCalled();
});

async function chooseAspect(value: string) {
  const select = container.querySelector<HTMLSelectElement>(
    ".selection-aspect select",
  )!;
  await act(async () => {
    select.value = value;
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
}

it("locks a negative-origin drag and both pointer and keyboard resizes to the chosen ratio", async () => {
  await mount();
  await chooseAspect("1:1");
  await pointer("pointerdown", 10, 10);
  await pointer("pointermove", 50, 80);
  await act(async () => {
    for (const callback of [...frames.values()]) callback(0);
    frames.clear();
  });
  expect(container.querySelector(".selection-status")?.textContent).toContain(
    "选区 -9, 1；6 × 6 pt",
  );
  await pointer("pointerup", 50, 80);
  expect(container.querySelector(".selection-status")?.textContent).toContain(
    "选区 -9, 1；6 × 6 pt",
  );

  const west = container.querySelector<HTMLDivElement>(
    '[data-resize-edge="w"]',
  )!;
  await pointer("pointerdown", 10, 40, 0, 1, west);
  await pointer("pointerup", 0, 40);
  expect(container.querySelector(".selection-status")?.textContent).toContain(
    "选区 -10, 1；7 × 7 pt",
  );
  await shortcut("ArrowDown", { ctrlKey: true, shiftKey: true });
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 1 },
    { x: -4, y: 7 },
  );
});

it("keeps keyboard anchors responsive under a ratio and leaves whole-screen selections exact", async () => {
  await mount();
  await chooseAspect("4:3");
  await key(" ");
  for (let step = 0; step < 6; step++) await key("ArrowRight");
  for (let step = 0; step < 5; step++) await key("ArrowDown");
  await key("Enter");
  expect(container.querySelector(".selection-status")?.textContent).toContain(
    "选区 -5, 1；6 × 5 pt",
  );
  await shortcut("a", { ctrlKey: true });
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: -2, y: 10 },
  );
});

it("retains a custom ratio taken from the current selection when redrawing", async () => {
  await mount();
  await pointer("pointerdown", 20, 10);
  await pointer("pointerup", 80, 60);
  await chooseAspect("current");
  expect(
    container.querySelector<HTMLSelectElement>(".selection-aspect select")
      ?.value,
  ).toBe("6:5");
  await pointer("pointerdown", 0, 0);
  await pointer("pointerup", 80, 30);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: -4, y: 5 },
  );
});

it("resizes a coprime custom ratio along the dragged edge and keyboard axis", async () => {
  await mount();
  await pointer("pointerdown", 10, 10);
  await pointer("pointerup", 120, 80);
  await chooseAspect("current");
  const east = container.querySelector<HTMLDivElement>(
    '[data-resize-edge="e"]',
  )!;
  await pointer("pointerdown", 120, 40, 0, 1, east);
  await pointer("pointerup", 130, 40);
  expect(container.querySelector(".selection-status")?.textContent).toContain(
    "选区 -9, 0；12 × 8 pt",
  );
  await shortcut("ArrowRight", { ctrlKey: true });
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -9, y: 0 },
    { x: 4, y: 8 },
  );
});

it("keeps the perpendicular center stable when a keyboard resize is reversed", async () => {
  await mount();
  await chooseAspect("1:1");
  await pointer("pointerdown", 10, 10);
  await pointer("pointerup", 70, 70);
  await shortcut("ArrowRight", { ctrlKey: true });
  await shortcut("ArrowRight", { ctrlKey: true, shiftKey: true });
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -9, y: 1 },
    { x: -3, y: 7 },
  );
});

it("preserves exact window sizes when a pointer moves along a locked edge", async () => {
  await mount();
  await chooseAspect("4:3");
  await shortcut("a", { ctrlKey: true });
  const north = container.querySelector<HTMLDivElement>(
    '[data-resize-edge="n"]',
  )!;
  await pointer("pointerdown", 40, 0, 0, 1, north);
  await pointer("pointerup", 50, 0);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: -2, y: 10 },
  );
});

const elementRectangles = [
  { x: -7, y: 0, width: 4, height: 3 },
  { x: -9, y: 0, width: 8, height: 8 },
  props.desktop,
];

async function mountElements(
  detectElements: (point: Point) => Promise<DesktopRect[]>,
) {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "performance"] });
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        windows: [props.desktop],
        detectElements,
      }),
    ),
  );
}

async function advanceQuery(milliseconds = 80) {
  await act(async () => vi.advanceTimersByTimeAsync(milliseconds));
}

async function flushPointerFrame() {
  await act(async () => {
    for (const frame of frames.values()) frame(16);
    frames.clear();
  });
}

it("keeps immediate window fallback then selects nested elements and parent levels with bounded keyboard/wheel controls", async () => {
  const detect = vi.fn().mockResolvedValue(elementRectangles);
  await mountElements(detect);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "20 × 10",
  );
  expect(detect).not.toHaveBeenCalled();
  await advanceQuery(0);
  expect(detect).toHaveBeenCalledExactlyOnceWith(props.initialCursor);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "4 × 3 pt；层级 1/3",
  );
  await key("1");
  await act(async () =>
    surface.dispatchEvent(
      new KeyboardEvent("keydown", { key: "2", ctrlKey: true, bubbles: true }),
    ),
  );
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "层级 1/3",
  );
  await key("2");
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "8 × 8 pt；层级 2/3",
  );
  for (let i = 0; i < 2; i++)
    await act(async () =>
      surface.dispatchEvent(
        new WheelEvent("wheel", { deltaY: -100, bubbles: true }),
      ),
    );
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "20 × 10 pt；层级 3/3",
  );
  await act(async () =>
    surface.dispatchEvent(
      new WheelEvent("wheel", { deltaY: 100, bubbles: true }),
    ),
  );
  await key("Enter");
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -9, y: 0 },
    { x: -1, y: 8 },
  );
  expect(detect).toHaveBeenCalledTimes(1);
});

it("confirms the selected parent on click and freezes the candidate at pointer down", async () => {
  const detect = vi.fn().mockResolvedValue(elementRectangles);
  await mountElements(detect);
  await advanceQuery();
  await key("2");
  await pointer("pointerdown", 50, 10);
  await pointer("pointerup", 50, 10);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -9, y: 0 },
    { x: -1, y: 8 },
  );
});

it("does not replace a pressed window candidate with a late element response", async () => {
  let resolve!: (rectangles: DesktopRect[]) => void;
  await mountElements(
    () =>
      new Promise((done) => {
        resolve = done;
      }),
  );
  await advanceQuery();
  await pointer("pointerdown", 50, 10);
  await act(async () => resolve(elementRectangles));
  await pointer("pointerup", 50, 10);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: 10, y: 10 },
  );
});

it("throttles continuous motion to the latest point without waiting for the pointer to stop", async () => {
  const detect = vi.fn().mockResolvedValue([]);
  await mountElements(detect);
  await advanceQuery(0);
  for (const x of [60, 70, 80, 90, 100, 110]) {
    await pointer("pointermove", x, 10);
    await flushPointerFrame();
    await advanceQuery(10);
  }
  expect(detect).toHaveBeenCalledTimes(1);
  await advanceQuery(4);
  expect(detect).toHaveBeenCalledTimes(2);
  expect(detect).toHaveBeenLastCalledWith({ x: 1, y: 1 });
});

it("briefly reuses the control and preserves the selected parent on re-query", async () => {
  const detect = vi.fn().mockResolvedValue(elementRectangles);
  await mountElements(detect);
  await advanceQuery(0);
  await key("2");
  for (const x of [40, 50, 60]) {
    await pointer("pointermove", x, 10);
    await flushPointerFrame();
    await advanceQuery(10);
  }
  expect(detect).toHaveBeenCalledTimes(1);
  await advanceQuery(130);
  expect(detect).toHaveBeenCalledTimes(2);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "8 × 8 pt；层级 2/3",
  );
  await pointer("pointermove", 130, 10);
  await flushPointerFrame();
  await advanceQuery();
  expect(detect).toHaveBeenCalledTimes(3);
  expect(detect).toHaveBeenLastCalledWith({ x: 3, y: 1 });
});

it("expires a containing panel cache to discover a nested control even after motion stops", async () => {
  const detect = vi
    .fn()
    .mockResolvedValueOnce(elementRectangles.slice(1))
    .mockResolvedValue(elementRectangles);
  await mountElements(detect);
  await advanceQuery(0);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "8 × 8",
  );
  await pointer("pointermove", 60, 10);
  await flushPointerFrame();
  await advanceQuery(159);
  expect(detect).toHaveBeenCalledTimes(1);
  await advanceQuery(1);
  expect(detect).toHaveBeenCalledTimes(2);
  // A changed leaf resets the parent level instead of retaining an accidental coarse selection.
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "4 × 3 pt；层级 1/3",
  );
});

it("never reuses a cached control across a different foreground window", async () => {
  const detect = vi.fn().mockResolvedValue(elementRectangles);
  await mountElements(detect);
  await advanceQuery(0);
  const foreground = { x: -4, y: 0, width: 3, height: 4 };
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        windows: [foreground, props.desktop],
        detectElements: detect,
      }),
    ),
  );
  await pointer("pointermove", 60, 10);
  await flushPointerFrame();
  await advanceQuery();
  expect(detect).toHaveBeenCalledTimes(2);
});

it("shows a delayed control while the pointer is still moving inside it", async () => {
  let resolve!: (rectangles: DesktopRect[]) => void;
  const detect = vi
    .fn()
    .mockImplementationOnce(
      () =>
        new Promise<DesktopRect[]>((done) => {
          resolve = done;
        }),
    )
    .mockResolvedValue(elementRectangles);
  await mountElements(detect);
  await advanceQuery(0);
  for (const x of [40, 60, 40, 60]) {
    await pointer("pointermove", x, 10);
    await flushPointerFrame();
    await advanceQuery(20);
  }
  expect(detect).toHaveBeenCalledTimes(1);
  await act(async () => resolve(elementRectangles));
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "4 × 3 pt；层级 1/3",
  );
  await advanceQuery(160);
  expect(detect).toHaveBeenCalledTimes(2);
  expect(detect).toHaveBeenLastCalledWith({ x: -4, y: 1 });
});

it("serializes hover queries and discards results that miss the latest cursor", async () => {
  let resolve!: (rectangles: DesktopRect[]) => void;
  const next = { x: -3, y: 0, width: 1, height: 4 };
  const detect = vi
    .fn()
    .mockImplementationOnce(
      () =>
        new Promise<DesktopRect[]>((done) => {
          resolve = done;
        }),
    )
    .mockResolvedValue([next, props.desktop]);
  await mountElements(detect);
  await advanceQuery();
  await pointer("pointermove", 70, 10);
  await flushPointerFrame();
  await advanceQuery(240);
  expect(detect).toHaveBeenCalledTimes(1);
  await act(async () => resolve(elementRectangles));
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "20 × 10",
  );
  await advanceQuery();
  expect(detect).toHaveBeenLastCalledWith({ x: -3, y: 1 });
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "1 × 4 pt；层级 1/2",
  );
});

it("ignores late queries during Alt and re-detects on release", async () => {
  let resolve!: (rectangles: DesktopRect[]) => void;
  const detect = vi
    .fn()
    .mockImplementationOnce(
      () =>
        new Promise<DesktopRect[]>((done) => {
          resolve = done;
        }),
    )
    .mockResolvedValue(elementRectangles);
  await mountElements(detect);
  await advanceQuery();
  await act(async () =>
    surface.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Alt", altKey: true, bubbles: true }),
    ),
  );
  await act(async () => resolve(elementRectangles));
  expect(container.querySelector(".selection-box")).toBeNull();
  await act(async () =>
    surface.dispatchEvent(
      new KeyboardEvent("keyup", { key: "Alt", bubbles: true }),
    ),
  );
  await advanceQuery();
  expect(detect).toHaveBeenCalledTimes(2);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "4 × 3",
  );
});

it("keeps free dragging when element results arrive", async () => {
  let resolve!: (rectangles: DesktopRect[]) => void;
  const detect = vi.fn(
    () =>
      new Promise<DesktopRect[]>((done) => {
        resolve = done;
      }),
  );
  await mountElements(detect);
  await advanceQuery();
  await pointer("pointerdown", 50, 20);
  await pointer("pointermove", 150, 70);
  await flushPointerFrame();
  await act(async () => resolve(elementRectangles));
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-5, 2；10 × 5",
  );
  await pointer("pointerup", 150, 70);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 2 },
    { x: 5, y: 7 },
  );
  expect(detect).toHaveBeenCalledTimes(1);
});

it.each(["locked", "unmounted", "cancelled"])(
  "ignores pending element results after the overlay is %s",
  async (transition) => {
    let resolve!: (rectangles: DesktopRect[]) => void;
    const detect = vi.fn(
      () =>
        new Promise<DesktopRect[]>((done) => {
          resolve = done;
        }),
    );
    await mountElements(detect);
    await advanceQuery();
    if (transition === "locked") {
      await act(async () =>
        root?.render(
          createElement(SelectionOverlay, {
            ...props,
            windows: [props.desktop],
            detectElements: detect,
            locked: true,
          }),
        ),
      );
    } else if (transition === "unmounted") {
      await act(async () => root?.unmount());
      root = undefined;
    } else {
      await key("Escape");
    }
    await act(async () => resolve(elementRectangles));
    await advanceQuery(240);
    expect(
      container.querySelector('[role="status"]')?.textContent ?? "",
    ).not.toContain("4 × 3");
    expect(detect).toHaveBeenCalledTimes(1);
    expect(confirm).not.toHaveBeenCalled();
  },
);

it("falls back to a selectable window on detector failure without showing an error", async () => {
  await mountElements(() => Promise.reject(new Error("provider unavailable")));
  await advanceQuery();
  expect(container.querySelector('[role="alert"]')).toBeNull();
  await key("Enter");
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: 10, y: 10 },
  );
});

it("keeps keyboard selection across screens and negative coordinates", async () => {
  await mount();
  await key(" ");
  expect(surface.dataset.keyboardCursor).toBe("true");
  expect(container.querySelector(".selection-cursor")).not.toBeNull();
  await key("ArrowRight", true);
  await key("ArrowDown");
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-5, 1；10 × 1",
  );
  await key("Enter");
  await key("Enter", false, true);
  expect(confirm).not.toHaveBeenCalled();
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 1 },
    { x: 5, y: 2 },
  );
});

it("selects the active then combined desktop, recalls geometry and adjusts each edge", async () => {
  await mount();
  const previousRegion = { x: -8, y: 2, width: 4, height: 4 };
  await act(async () =>
    root?.render(createElement(SelectionOverlay, { ...props, previousRegion })),
  );
  const status = () => container.querySelector('[role="status"]')?.textContent;

  await shortcut("a", { metaKey: true });
  expect(status()).toContain("-10, 0；8 × 10");
  await shortcut("a", { metaKey: true });
  expect(status()).toContain("-10, 0；20 × 10");
  await key("r");
  expect(status()).toContain("-8, 2；4 × 4");
  await shortcut("ArrowLeft", { ctrlKey: true });
  await shortcut("ArrowDown", { ctrlKey: true });
  await shortcut("ArrowUp", { ctrlKey: true, shiftKey: true });
  expect(status()).toContain("-9, 3；5 × 4");
  await shortcut("t", { ctrlKey: true });
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -9, y: 3 },
    { x: -4, y: 7 },
    "pin",
  );
});

it("cycles recent exact regions in both directions and ignores unrelated input", async () => {
  const newest = { x: 3, y: 1, width: 4, height: 3 };
  const middle = { x: -8, y: 2, width: 4, height: 4 };
  const oldest = { x: -3, y: 3, width: 6, height: 2 };
  await mount(props.initialCursor, {
    previousRegions: [
      { x: -11, y: 0, width: 3, height: 2 },
      newest,
      { x: -1, y: 0, width: 2, height: 2 },
      middle,
      oldest,
    ],
    previousRegion: newest,
  });
  const status = () =>
    container.querySelector(".selection-status")?.textContent;
  const guidance = () =>
    container.querySelector(".selection-help-guidance")?.textContent;
  expect(guidance()).toContain("R 较早选区 · Shift+R 较新选区");
  await key("R", true);
  expect(status()).toContain("3, 1；4 × 3");
  expect(guidance()).toContain("R 较早选区 · Shift+R 较新选区");
  await key("R", true);
  expect(status()).toContain("-3, 3；6 × 2");
  await key("r");
  expect(status()).toContain("3, 1；4 × 3");
  await key("r", false, true);
  for (const modifiers of [
    { ctrlKey: true },
    { metaKey: true },
    { altKey: true },
    { isComposing: true },
  ]) {
    await shortcut("r", modifiers);
  }
  for (const tag of ["input", "select", "textarea", "div"]) {
    const editable = document.createElement(tag);
    if (tag === "div") editable.setAttribute("contenteditable", "true");
    surface.append(editable);
    const event = new KeyboardEvent("keydown", {
      key: "r",
      bubbles: true,
      cancelable: true,
    });
    await act(async () => {
      editable.focus();
      editable.dispatchEvent(event);
    });
    expect(event.defaultPrevented).toBe(false);
    editable.remove();
  }
  await pointer("pointermove", 190, 90);
  await flushPointerFrame();
  expect(status()).toContain("3, 1；4 × 3");
  await key("r");
  expect(status()).toContain("-8, 2；4 × 4");
  await key("r");
  expect(status()).toContain("-3, 3；6 × 2");
  await key("r");
  expect(status()).toContain("3, 1；4 × 3");
  expect(confirm).not.toHaveBeenCalled();
  expect(cancel).not.toHaveBeenCalled();
});

it("starts recall from the newest after moving away and back or reselecting", async () => {
  await mount(props.initialCursor, {
    previousRegions: [
      { x: 3, y: 1, width: 4, height: 3 },
      { x: -8, y: 2, width: 4, height: 4 },
      { x: -3, y: 3, width: 6, height: 2 },
    ],
  });
  const status = () =>
    container.querySelector(".selection-status")?.textContent;
  await key("r");
  await key("r");
  await pointer("pointerdown", 30, 30);
  await pointer("pointermove", 40, 30);
  await pointer("pointermove", 30, 30);
  await pointer("pointerup", 30, 30);
  expect(status()).toContain("-8, 2；4 × 4");
  await key("r");
  expect(status()).toContain("3, 1；4 × 3");

  await key("r");
  await key("ArrowRight");
  expect(status()).toContain("-7, 2；4 × 4");
  await key("R", true);
  expect(status()).toContain("3, 1；4 × 3");

  await key("r");
  await pointer("contextmenu", 30, 30, 2);
  expect(surface.dataset.adjusting).toBe("false");
  await key("r");
  expect(status()).toContain("3, 1；4 × 3");
  expect(confirm).not.toHaveBeenCalled();
});

it("uses the frozen foreground window rather than the window under the cursor", async () => {
  await mount();
  const activeWindow = { x: -12, y: 2, width: 8, height: 5 };
  const hoveredWindow = { x: 2, y: 1, width: 4, height: 4 };
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        activeWindow,
        windows: [hoveredWindow],
      }),
    ),
  );
  await pointer("pointermove", 140, 30);
  await flushPointerFrame();
  await key("w");
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-10, 2；6 × 5",
  );
  await key("ArrowRight");
  const button = container.querySelector<HTMLButtonElement>(
    '[aria-keyshortcuts="W"]',
  )!;
  await act(async () => {
    button.focus();
    button.click();
  });
  expect(document.activeElement).toBe(surface);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 2 },
    { x: -4, y: 7 },
  );
});

it("does not offer foreground selection when unavailable or in scroll-only mode", async () => {
  await mount();
  const button = () => container.querySelector('[aria-keyshortcuts="W"]');
  expect(button()).toBeNull();
  await key("w");
  expect(surface.dataset.adjusting).toBe("false");

  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        scrollOnly: true,
        activeWindow: { x: 2, y: 1, width: 4, height: 4 },
      }),
    ),
  );
  expect(button()).toBeNull();
  await key("w");
  expect(surface.dataset.adjusting).toBe("false");
});

it("right click clears a confirmed area before it cancels the capture", async () => {
  await mount();
  await shortcut("a", { ctrlKey: true });
  await pointer("contextmenu", 20, 30, 2);
  expect(surface.dataset.adjusting).toBe("false");
  expect(cancel).not.toHaveBeenCalled();
  await pointer("contextmenu", 20, 30, 2);
  expect(cancel).toHaveBeenCalledOnce();
});

it("keeps reference lines on the pointer without changing a completed selection", async () => {
  await mount();
  await shortcut("a", { ctrlKey: true });
  await key("g");
  await pointer("pointermove", 140, 60);
  await flushPointerFrame();
  const guides = container.querySelector<HTMLElement>(".selection-guides");
  expect(guides?.style.getPropertyValue("--guide-x")).toBe("70%");
  expect(guides?.style.getPropertyValue("--guide-y")).toBe("60%");
  await key("g");
  expect(container.querySelector(".selection-guides")).toBeNull();
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: -2, y: 10 },
  );
});

it("lets the pointer update the endpoint of a keyboard-anchored selection", async () => {
  await mount();
  await key(" ");
  await key("ArrowRight", true);
  await pointer("pointermove", 30, 40);
  expect(surface.dataset.keyboardCursor).toBe("false");
  expect(container.querySelector(".selection-cursor")).toBeNull();
  await pointer("pointermove", 140, 60);
  await flushPointerFrame();
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-5, 1；9 × 5",
  );
  await key("Enter");
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 1 },
    { x: 4, y: 6 },
  );
});

it("switches cursor mode when input changes from keyboard to pointer", async () => {
  await mount();
  const crosshair = () => container.querySelector(".selection-cursor");
  expect(crosshair()).toBeNull();
  await pointer("pointermove", 60, 20);
  await flushPointerFrame();
  expect(crosshair()).toBeNull();

  await key("ArrowRight");
  expect(crosshair()).not.toBeNull();
  expect(surface.dataset.keyboardCursor).toBe("true");
  await pointer("pointermove", 70, 30);
  expect(crosshair()).toBeNull();
  expect(surface.dataset.keyboardCursor).toBe("false");
});

it("restores the pointer after keyboard correction of a zero-height drag", async () => {
  await mount();
  await pointer("pointerdown", 50, 20);
  await pointer("pointerup", 110, 20);
  await key("ArrowDown");
  expect(surface.dataset.keyboardCursor).toBe("true");

  await pointer("pointermove", 150, 70);
  expect(surface.dataset.keyboardCursor).toBe("false");
  expect(container.querySelector(".selection-cursor")).toBeNull();
  await key("Enter");
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 2 },
    { x: 1, y: 3 },
  );
});

it("rejects keyboard selections in desktop gaps and supports Escape", async () => {
  await mount({ x: 0, y: 2 });
  expect(
    container.querySelector<HTMLElement>("#selection-help")?.style.left,
  ).toBe("calc(60% + 16px)");
  for (const name of [" ", "ArrowRight", "ArrowDown", "Enter"]) await key(name);
  expect(confirm).not.toHaveBeenCalled();
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "无法确认",
  );
  await key("Escape");
  expect(cancel).toHaveBeenCalledOnce();
});

it.each([
  ["shape", "标注线宽"],
  ["text", "标注字体"],
] as const)(
  "cancels the selection when an Escape event reaches a focused %s control",
  async (defaultMenu, label) => {
    await mount();
    await act(async () =>
      root?.render(
        createElement(SelectionOverlay, {
          ...props,
          annotationPreferences: {
            ...DEFAULT_ANNOTATION_PREFERENCES,
            defaultMenu,
          },
          onPreferenceChange: vi.fn(),
        }),
      ),
    );
    await pointer("pointerdown", 50, 20);
    await pointer("pointerup", 150, 70);
    const control = container.querySelector<HTMLElement>(
      `[aria-label="${label}"]`,
    )!;
    await act(async () => control.focus());
    expect(document.activeElement).toBe(control);
    const consumed = new KeyboardEvent("keydown", {
      key: "Escape",
      bubbles: true,
      cancelable: true,
    });
    consumed.preventDefault();
    await act(async () => control.dispatchEvent(consumed));
    expect(cancel).not.toHaveBeenCalled();
    await act(async () =>
      control.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
      ),
    );
    expect(cancel).toHaveBeenCalledOnce();
    expect(confirm).not.toHaveBeenCalled();
  },
);

it("commits a numeric style with Enter and finishes the selection on the next press", async () => {
  const onPreferenceChange = vi.fn();
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, { ...props, onPreferenceChange }),
    ),
  );
  await pointer("pointerdown", 50, 20);
  await pointer("pointerup", 150, 70);
  const width = container.querySelector<HTMLInputElement>(
    '[aria-label="标注线宽"]',
  )!;
  await act(async () => {
    width.focus();
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(width, "100");
    width.dispatchEvent(new Event("input", { bubbles: true }));
  });
  const enter = (isComposing = false, keyCode = 13) =>
    act(async () =>
      width.dispatchEvent(
        new KeyboardEvent("keydown", {
          key: "Enter",
          bubbles: true,
          cancelable: true,
          isComposing,
          keyCode,
        }),
      ),
    );
  await enter(true);
  expect(document.activeElement).toBe(width);
  expect(onPreferenceChange).not.toHaveBeenCalled();
  await enter(false, 229);
  expect(document.activeElement).toBe(width);
  expect(width.value).toBe("100");
  expect(onPreferenceChange).not.toHaveBeenCalled();
  await enter();
  expect(document.activeElement).toBe(surface);
  expect(onPreferenceChange).toHaveBeenCalledExactlyOnceWith({ lineWidth: 64 });
  await key("Enter", false, true);
  expect(confirm).not.toHaveBeenCalled();
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 2 },
    { x: 5, y: 7 },
  );
});

it("adjusts reverse cross-screen drags only after left release, rejecting clicks and gaps", async () => {
  await mount();
  await pointer("pointerdown", 50, 20);
  await pointer("pointerup", 50, 20);
  await pointer("pointerdown", 90, 20);
  await pointer("pointerup", 110, 70);
  expect(confirm).not.toHaveBeenCalled();
  await pointer("pointerdown", 150, 20);
  await pointer("pointermove", 50, 70);
  await pointer("pointerup", 50, 70, 2);
  expect(confirm).not.toHaveBeenCalled();
  await pointer("pointerup", 50, 70);
  await pointer("pointerup", 60, 80);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: 5, y: 2 },
    { x: -5, y: 7 },
  );
});

it("coalesces pointer moves per frame and uses release coordinates instead of a pending frame", async () => {
  await mount();
  await pointer("pointerdown", 50, 20);
  for (const x of [60, 70, 80]) await pointer("pointermove", x, 30);
  expect(requestAnimationFrame).toHaveBeenCalledTimes(1);
  expect(frames.size).toBe(1);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-5, 2；0 × 0",
  );
  await act(async () => {
    const [id, frame] = [...frames][0];
    frames.delete(id);
    frame(16);
  });
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-5, 2；3 × 1",
  );
  await pointer("pointermove", 140, 50);
  expect(frames.size).toBe(1);
  await pointer("pointerup", 160, 80);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 2 },
    { x: 6, y: 8 },
  );
  expect(frames.size).toBe(0);
  expect(cancelAnimationFrame).toHaveBeenLastCalledWith(2);
});

it("cancels pending frames on pointer cancellation, Escape and unmount", async () => {
  await mount();
  for (const action of ["pointercancel", "Escape"]) {
    await pointer("pointerdown", 50, 20);
    await pointer("pointermove", 150, 70);
    if (action === "Escape") await key(action);
    else await pointer(action, 150, 70);
    expect(frames.size).toBe(0);
    await pointer("pointerup", 150, 70);
    expect(confirm).not.toHaveBeenCalled();
  }
  expect(cancel).toHaveBeenCalledTimes(2);
  await pointer("pointerdown", 50, 20);
  await pointer("pointermove", 150, 70);
  expect(frames.size).toBe(1);
  await act(async () => root?.unmount());
  root = undefined;
  expect(frames.size).toBe(0);
});

it("keeps the cutout bright while locking the selected area for result preparation", async () => {
  await mount();
  const mask = () => container.querySelector(".selection-mask path")!;
  expect(mask().getAttribute("fill-opacity")).toBe("0.4");
  expect(mask().getAttribute("fill-rule")).toBe("evenodd");
  expect(mask().getAttribute("d")).toBe("M0 0H20V10H0Z");
  await pointer("pointerdown", 150, 70);
  await pointer("pointermove", 50, 20);
  await act(async () => {
    for (const frame of frames.values()) frame(16);
    frames.clear();
  });
  const selection = () =>
    container.querySelector<HTMLElement>(".selection-box")!;
  expect(selection().style.left).toBe("25%");
  expect(selection().style.top).toBe("20%");
  expect(selection().style.width).toBe("50%");
  expect(selection().style.height).toBe("50%");
  expect(mask().getAttribute("d")).toBe("M0 0H20V10H0ZM5 2h10v5h-10Z");
  await pointer("pointerup", 50, 20);
  await key("ArrowLeft");
  expect(selection().style.left).toBe("20%");
  expect(mask().getAttribute("d")).toBe("M0 0H20V10H0ZM4 2h10v5h-10Z");
  await act(async () =>
    root?.render(createElement(SelectionOverlay, { ...props, locked: true })),
  );
  expect(mask().getAttribute("d")).toBe("M0 0H20V10H0ZM4 2h10v5h-10Z");
  expect(container.querySelector(".selection-toolbar")).toBeNull();
});

it("uses the configured border without changing selection geometry", async () => {
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        border: { width: 6, color: "#ff0000" },
      }),
    ),
  );
  await pointer("pointerdown", 0, 0);
  await pointer("pointermove", 50, 30);
  await act(async () => {
    for (const callback of frames.values()) callback(0);
    frames.clear();
  });
  const box = container.querySelector<HTMLElement>(".selection-outline")!;
  expect(box.style.boxShadow).toBe("inset 0 0 0 6px #ff0000");
  await pointer("pointerup", 50, 30);
  await key("Enter");
  expect(confirm).toHaveBeenCalledWith({ x: -10, y: 0 }, { x: -5, y: 3 });
});

it("opens step markings for the confirmed selection", async () => {
  await mount();
  await pointer("pointerdown", 30, 20);
  await pointer("pointerup", 60, 50);
  const step = container.querySelector<HTMLButtonElement>(
    '.selection-toolbar [aria-label="步骤标记"]',
  )!;
  await act(async () => step.click());
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -7, y: 2 },
    { x: -4, y: 5 },
    "step",
  );
});

it.each([
  ["shape", "形状", "椭圆", "ellipse"],
  ["text", "文字", "粗体", "text-bold"],
  ["step", "步骤标记", "A B C", "step-uppercase"],
  ["redact", "打码", "马赛克", "mosaic"],
] as const)(
  "shows the %s menu and hands the selected option to the editor",
  async (defaultMenu, label, optionLabel, action) => {
    await mount();
    await act(async () =>
      root?.render(
        createElement(SelectionOverlay, {
          ...props,
          annotationPreferences: {
            ...DEFAULT_ANNOTATION_PREFERENCES,
            defaultMenu,
            shape: "ellipse",
            fontStyle: "bold",
            stepStyle: "uppercase",
          },
        }),
      ),
    );
    await pointer("pointerdown", 30, 20);
    await pointer("pointerup", 60, 50);
    const toolbar = container.querySelector(".selection-toolbar")!;
    const button = toolbar.querySelector(`button[aria-label="${label}"]`)!;
    const option = toolbar.querySelector<HTMLButtonElement>(
      `button[aria-label="${optionLabel}"]`,
    )!;
    expect(button.getAttribute("aria-expanded")).toBe("true");
    expect(button.getAttribute("aria-pressed")).toBe("false");
    expect(
      toolbar.querySelectorAll('button[aria-expanded="true"]'),
    ).toHaveLength(1);
    expect(option.getAttribute("aria-pressed")).toBe("true");
    if (defaultMenu === "shape") {
      expect(button.querySelector("path")?.getAttribute("d")).toBe(
        option.querySelector("path")?.getAttribute("d"),
      );
    }
    expect(confirm).not.toHaveBeenCalled();
    await act(async () => option.click());
    expect(confirm).toHaveBeenCalledExactlyOnceWith(
      { x: -7, y: 2 },
      { x: -4, y: 5 },
      action,
    );
  },
);

it("keeps the annotation menus collapsed when no default is configured", async () => {
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        annotationPreferences: {
          ...DEFAULT_ANNOTATION_PREFERENCES,
          defaultMenu: "none",
        },
      }),
    ),
  );
  await pointer("pointerdown", 30, 20);
  await pointer("pointerup", 60, 50);
  const toolbar = container.querySelector(".selection-toolbar")!;
  expect(toolbar.querySelector(".annotation-controls")).toBeNull();
  expect(toolbar.querySelector('button[aria-expanded="true"]')).toBeNull();
  expect(toolbar.querySelector('button[aria-label="完成"]')).not.toBeNull();
});

it("lays out the shared toolbar on the target monitor and discards stale geometry", async () => {
  await mount();
  const desktop = { x: -1200, y: 0, width: 2400, height: 1000 };
  const layout = {
    window: [-850, 100, 900, 700],
    image: [130, 70, 640, 700],
    toolbar: [18, 70, 54, 570],
    panel: [72, 70, 240, 204],
    unitsPerPoint: 1.5,
    vertical: true,
  };
  let resolveOld!: (layout: ImageLayout) => void;
  const getToolbarLayout = vi
    .fn<() => Promise<ImageLayout>>()
    .mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveOld = resolve;
        }),
    )
    .mockResolvedValue(layout);
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        desktop,
        displays: [
          { ...desktop, width: 680 },
          { ...desktop, x: -520, width: 1720 },
        ],
        pixelRatio: 1.25,
        getToolbarLayout,
        annotationPreferences: {
          ...DEFAULT_ANNOTATION_PREFERENCES,
          defaultMenu: "shape",
        },
        onPreferenceChange: vi.fn(),
      }),
    ),
  );
  await pointer("pointerdown", 30, 20);
  await pointer("pointermove", 40, 30);
  await flushPointerFrame();
  expect(getToolbarLayout).not.toHaveBeenCalled();
  expect(container.querySelector(".selection-toolbar")).toBeNull();
  await pointer("pointerup", 60, 50);
  expect(getToolbarLayout).toHaveBeenCalledWith({
    x: -840,
    y: 200,
    width: 360,
    height: 300,
  });
  expect(container.querySelector(".selection-toolbar")).toBeNull();
  await key("ArrowRight");
  expect(getToolbarLayout).toHaveBeenLastCalledWith({
    x: -839,
    y: 200,
    width: 360,
    height: 300,
  });
  await act(async () => resolveOld({ ...layout, toolbar: [0, 0, 0, 0] }));
  const controls = container.querySelector<HTMLElement>(
    ".selection-toolbar .image-controls",
  )!;
  const panel = container.querySelector<HTMLElement>(
    ".selection-toolbar .image-options",
  )!;
  expect(controls.matches(".vertical[data-side=left]")).toBe(true);
  expect(controls.style.left).toBe("294.4px");
  expect(controls.style.top).toBe("136px");
  expect(controls.style.width).toBe("36px");
  expect(controls.style.height).toBe("380px");
  expect(controls.style.transform).toBe("scale(1.2)");
  expect(panel.dataset.placement).toBe("right");
  expect(panel.style.left).toBe("337.6px");
  expect(panel.style.width).toBe("160px");
  expect(panel.style.height).toBe("380px");
  expect(panel.dataset.orientation).toBe("vertical");
  const toolbar = controls.querySelector('[aria-label="截图操作栏"]')!;
  expect(
    Array.from(toolbar.querySelectorAll("button"), (item) =>
      item.getAttribute("aria-label"),
    ),
  ).toEqual([
    "移动与选择",
    "文字",
    "形状",
    "步骤标记",
    "打码",
    "撤销标注",
    "重做标注",
    "识别文字",
    "上传到图床",
    "保存",
    "贴图",
    "滚动截图",
    "完成",
  ]);
  const scroll = toolbar.querySelector<HTMLButtonElement>(
    '[aria-label="滚动截图"]',
  )!;
  expect(scroll.disabled).toBe(true);
  expect(scroll.getAttribute("aria-description")).toBe("请在同一块屏幕内框选");
  await act(async () => scroll.click());
  expect(confirm).not.toHaveBeenCalled();
  expect(toolbar.querySelector('[aria-label="撤销标注"]')).toHaveProperty(
    "disabled",
    true,
  );
  expect(controls.querySelector('[aria-label="重选"]')).toBeNull();
  expect(
    container.querySelector('[aria-label="调整选区"] [aria-label="重选"]'),
  ).not.toBeNull();
  const color = surface.querySelector<HTMLButtonElement>(
    'button[aria-label="标注颜色"]',
  )!;
  color.getBoundingClientRect = () => new DOMRect(350, 150, 39, 26);
  await act(async () => color.click());
  // The selection ends on the right monitor, while the native toolbar is on the left.
  const picker = surface.querySelector<HTMLElement>(
    ".annotation-color-picker",
  )!;
  expect(picker.style.left).toBe("350px");
});

it("requires an explicitly selected single-screen area before starting dedicated scroll capture", async () => {
  const desktop = { x: 0, y: 0, width: 800, height: 400 };
  const getToolbarLayout = vi.fn();
  const detectElements = vi.fn();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        desktop,
        displays: [
          { ...desktop, width: 400 },
          { ...desktop, x: 400, width: 400 },
        ],
        windows: [desktop],
        initialCursor: { x: 100, y: 90 },
        scrollOnly: true,
        pixelRatio: 1,
        getToolbarLayout,
        detectElements,
      }),
    ),
  );
  surface = container.querySelector<HTMLDivElement>(
    '[aria-label="滚动截图区域选择"]',
  )!;
  surface.setPointerCapture = () => {};
  surface.getBoundingClientRect = () => new DOMRect(0, 0, 800, 400);
  const primary = () =>
    container.querySelector<HTMLButtonElement>(
      ".selection-scroll-controls .primary",
    );

  await key("Enter");
  await pointer("pointerdown", 100, 90);
  await pointer("pointerup", 100, 90);
  expect(primary()).toBeNull();
  expect(container.querySelector(".selection-box")).toBeNull();

  await pointer("pointerdown", 300, 100);
  await pointer("pointerup", 500, 210);
  expect(primary()?.disabled).toBe(true);
  expect(primary()?.getAttribute("aria-description")).toBe(
    "请在同一块屏幕内框选",
  );
  await key("Enter");
  expect(confirm).not.toHaveBeenCalled();
  const reselect = [...container.querySelectorAll("button")].find(
    (button) => button.textContent === "重选",
  )!;
  await act(async () => reselect.click());
  expect(primary()).toBeNull();

  await pointer("pointerdown", 100, 90);
  await pointer("pointerup", 280, 110);
  expect(primary()?.disabled).toBe(true);
  expect(primary()?.getAttribute("aria-description")).toBe(
    "选区高度至少为 32 个物理像素",
  );
  await key("Enter");
  expect(confirm).not.toHaveBeenCalled();

  await act(async () =>
    [...container.querySelectorAll("button")]
      .find((button) => button.textContent === "重选")!
      .click(),
  );
  await key(" ");
  await key("ArrowRight", true);
  for (let step = 0; step < 4; step++) await key("ArrowDown", true);
  await key("Enter");
  expect(primary()?.disabled).toBe(false);
  expect(container.querySelector('[role="toolbar"]')).toBeNull();
  expect(getToolbarLayout).not.toHaveBeenCalled();
  expect(detectElements).not.toHaveBeenCalled();
  expect(confirm).not.toHaveBeenCalled();
  await key("Enter", false, true);
  expect(confirm).not.toHaveBeenCalled();
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: 280, y: 110 },
    { x: 290, y: 150 },
    "scroll",
  );
  await key("Escape");
  expect(cancel).toHaveBeenCalledOnce();
});

it("opens text tools in the selection panel and hands off translation only on choice", async () => {
  await mount();
  await pointer("pointerdown", 30, 20);
  await pointer("pointerup", 60, 50);
  const trigger = container.querySelector<HTMLButtonElement>(
    ".text-tools-trigger",
  )!;
  const panel = () => container.querySelector(".text-tools-panel");
  const menuButtons = () => [...panel()!.querySelectorAll("button")];
  await act(async () => trigger.click());
  expect(confirm).not.toHaveBeenCalled();
  expect(trigger.getAttribute("aria-expanded")).toBe("true");
  expect(menuButtons().map((button) => button.textContent)).toEqual([
    "OCR",
    "翻译",
  ]);
  expect(document.activeElement).toBe(menuButtons()[0]);
  const escape = () =>
    menuButtons()[0].dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      }),
    );
  await act(async () => escape());
  expect(panel()).toBeNull();
  expect(document.activeElement).toBe(trigger);
  expect(cancel).not.toHaveBeenCalled();
  await act(async () => trigger.click());
  await act(async () => menuButtons()[1].click());
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -7, y: 2 },
    { x: -4, y: 5 },
    "translate",
  );
  expect(panel()).toBeNull();
});

it("selects the frontmost hovered window with Enter and clips to the desktop", async () => {
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        windows: [
          { x: -12, y: 0, width: 8, height: 8 },
          { x: -10, y: 0, width: 20, height: 10 },
        ],
      }),
    ),
  );
  surface = container.querySelector<HTMLDivElement>(
    '[aria-label="截图区域选择"]',
  )!;
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-10, 0；6 × 8",
  );
  await key("Enter");
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: -4, y: 8 },
  );
});

it("Alt skips window selection and free dragging still uses the drawn rectangle", async () => {
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        windows: [{ x: -10, y: 0, width: 20, height: 10 }],
      }),
    ),
  );
  await act(async () =>
    surface.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Alt", altKey: true, bubbles: true }),
    ),
  );
  await key("Enter");
  expect(confirm).not.toHaveBeenCalled();
  await pointer("pointerdown", 30, 20);
  await pointer("pointerup", 70, 50);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -7, y: 2 },
    { x: -3, y: 5 },
  );
});

it("clicks a window but preserves even one-pixel free selections", async () => {
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        windows: [{ x: -8, y: 1, width: 6, height: 6 }],
      }),
    ),
  );
  await pointer("pointerdown", 50, 30);
  await pointer("pointerup", 50, 30);
  await key("Enter");
  expect(confirm).toHaveBeenLastCalledWith({ x: -8, y: 1 }, { x: -2, y: 7 });
  confirm.mockClear();
  await act(async () =>
    container.querySelector<HTMLButtonElement>('[aria-label="重选"]')!.click(),
  );
  await pointer("pointerdown", 50, 30);
  await pointer("pointerup", 60, 40);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 3 },
    { x: -4, y: 4 },
  );
});

it("resumes window hover after empty and Alt clicks without extending an unpressed selection", async () => {
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        windows: [{ x: 2, y: 1, width: 6, height: 6 }],
      }),
    ),
  );
  for (const alt of [false, true]) {
    await act(async () =>
      container
        .querySelector<HTMLButtonElement>('[aria-label="重选"]')
        ?.click(),
    );
    confirm.mockClear();
    const x = alt ? 150 : 50;
    for (const type of ["pointerdown", "pointerup"])
      await act(async () =>
        surface.dispatchEvent(
          new MouseEvent(type, {
            button: 0,
            clientX: x,
            clientY: 30,
            altKey: alt,
            bubbles: true,
          }),
        ),
      );
    await pointer("pointermove", 150, 30);
    await act(async () => {
      for (const callback of frames.values()) callback(0);
      frames.clear();
    });
    await key("Enter");
    await key("Enter");
    expect(confirm).toHaveBeenCalledExactlyOnceWith(
      { x: 2, y: 1 },
      { x: 8, y: 7 },
    );
  }
});

it("follows the initial drag, hides during a move, and submits only the final range", async () => {
  await mount();
  const toolbar = () =>
    container.querySelector<HTMLElement>(".selection-toolbar");
  await pointer("pointerdown", 20, 10);
  expect(toolbar()).toBeNull();
  await pointer("pointermove", 40, 30);
  await flushPointerFrame();
  const shape = () =>
    toolbar()?.querySelector<HTMLButtonElement>('[aria-label="椭圆"]');
  expect(toolbar()?.querySelector(".image-controls")).not.toBeNull();
  expect(
    toolbar()?.querySelector<HTMLButtonElement>('[aria-label="文字"]')
      ?.disabled,
  ).toBe(true);
  expect(shape()?.disabled).toBe(true);
  await pointer("pointermove", 50, 35);
  await flushPointerFrame();
  expect(toolbar()?.querySelector(".image-controls")).not.toBeNull();
  await pointer("pointerup", 40, 30);
  expect(shape()?.disabled).toBe(false);
  expect(container.querySelector('[role="toolbar"]')?.textContent).toContain(
    "完成",
  );
  expect(confirm).not.toHaveBeenCalled();

  await pointer("pointerdown", 30, 20);
  expect(toolbar()).toBeNull();
  await pointer("pointermove", 150, 40, 0, 2);
  await pointer("pointerup", 150, 40, 0, 2);
  await pointer("pointercancel", 150, 40, 0, 2);
  expect(cancel).not.toHaveBeenCalled();
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-8, 1；2 × 2",
  );
  await pointer("pointermove", 110, 20);
  await flushPointerFrame();
  // The same-size rectangle in the gap must not replace the last valid range.
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-8, 1；2 × 2",
  );
  await pointer("pointermove", 160, 40);
  await flushPointerFrame();
  expect(toolbar()).toBeNull();
  await pointer("pointerup", 160, 40, 2);
  await pointer("lostpointercapture", 160, 40);
  const toolbarButton = container.querySelector<HTMLButtonElement>(
    ".selection-toolbar .primary",
  )!;
  toolbarButton.focus();
  await act(async () =>
    toolbarButton.dispatchEvent(
      new KeyboardEvent("keydown", { key: "ArrowLeft", bubbles: true }),
    ),
  );
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "4, 3；2 × 2",
  );
  expect(confirm).not.toHaveBeenCalled();

  await pointer("pointerdown", 10, 60);
  await pointer("pointerup", 30, 60);
  expect(container.querySelector('[role="toolbar"]')).toBeNull();
  await pointer("pointermove", 30, 70);
  await flushPointerFrame();
  expect(container.querySelector('[role="status"]')?.textContent).toBe(
    "光标 -7, 7",
  );

  await pointer("pointerdown", 10, 60);
  await pointer("pointerup", 30, 90);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-9, 6；2 × 3",
  );
  const confirmButton = container.querySelector<HTMLButtonElement>(
    ".selection-toolbar .primary",
  )!;
  confirmButton.focus();
  await act(async () => confirmButton.click());
  expect(document.activeElement).toBe(surface);
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -9, y: 6 },
    { x: -7, y: 9 },
  );
});

it("advances to the next display when a keyboard move encounters a gap", async () => {
  await mount();
  await pointer("pointerdown", 70, 10);
  await pointer("pointerup", 90, 30);
  await key("ArrowRight");
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "1, 1；2 × 2",
  );
  await key("ArrowLeft");
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-3, 1；2 × 2",
  );
});

it("resizes by the edge or corner before confirmation and keeps the last valid range", async () => {
  await mount();
  await pointer("pointerdown", 90, 60);
  await pointer("pointerup", 60, 20);
  const status = () => container.querySelector('[role="status"]')?.textContent;
  const toolbar = () => container.querySelector(".selection-toolbar");
  const edge = (direction: string) =>
    container.querySelector<HTMLDivElement>(
      `[data-resize-edge="${direction}"]`,
    )!;

  await pointer("pointerdown", 60, 40, 0, 1, edge("w"));
  expect(toolbar()).toBeNull();
  await pointer("pointermove", 70, 40);
  await flushPointerFrame();
  expect(status()).toContain("-3, 2；2 × 4");
  await pointer("pointerup", 80, 40);
  expect(status()).toContain("-3, 2；2 × 4");
  expect(toolbar()).not.toBeNull();

  await pointer("pointerdown", 90, 60, 0, 1, edge("se"));
  await pointer("pointermove", 180, 90);
  await pointer("pointerup", 250, 120);
  expect(status()).toContain("-3, 2；13 × 8");

  await pointer("pointerdown", 199, 62, 0, 1, edge("e"));
  await pointer("pointerup", 10, 10);
  expect(status()).toContain("-3, 2；1 × 8");
  expect(confirm).not.toHaveBeenCalled();
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -3, y: 2 },
    { x: -2, y: 10 },
  );
});

it("reaches the desktop edge when a thin selection handle starts outside the outline", async () => {
  await mount();
  await pointer("pointerdown", 30, 20);
  await pointer("pointerup", 40, 30);
  const corner = container.querySelector<HTMLDivElement>(
    '[data-resize-edge="se"]',
  )!;
  await pointer("pointerdown", 50, 40, 0, 1, corner);
  await pointer("pointerup", 190, 90);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -7, y: 2 },
    { x: 10, y: 10 },
  );
});

it("snaps an outset resize handle at exposed monitor edges without snapping at shared seams", async () => {
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        displays: [
          { x: -10, y: 0, width: 10, height: 6 },
          { x: 0, y: 4, width: 10, height: 6 },
        ],
      }),
    ),
  );
  for (const [y, right] of [
    [2, 0],
    [5, -2],
  ]) {
    await pointer("pointerdown", 30, y * 10);
    await pointer("pointerup", 40, (y + 1) * 10);
    const east = container.querySelector<HTMLDivElement>(
      '[data-resize-edge="e"]',
    )!;
    await pointer("pointerdown", 50, y * 10, 0, 1, east);
    await pointer("pointerup", 90, y * 10);
    await key("Enter");
    expect(confirm).toHaveBeenLastCalledWith(
      { x: -7, y },
      { x: right, y: y + 1 },
    );
  }
});

it("moves within a tiny outline and redraws from the overhanging resize center", async () => {
  await mount();
  await pointer("pointerdown", 30, 20);
  await pointer("pointerup", 40, 30);
  const resizeCenter = () =>
    container.querySelector<HTMLDivElement>(".selection-resize-edges")!;
  await pointer("pointerdown", 39, 29, 0, 1, resizeCenter());
  await pointer("pointerup", 49, 39);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-6, 3；1 × 1",
  );

  await pointer("pointerdown", 50, 35, 0, 1, resizeCenter());
  await pointer("pointerup", 80, 60);
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 4 },
    { x: -2, y: 6 },
  );
});

it.each(["left", "right"] as const)(
  "aligns the fallback annotation panel to the toolbar on the %s",
  async (toolbarAlignment) => {
    const desktop = { x: -1200, y: 0, width: 1200, height: 750 };
    await mount(props.initialCursor, {
      desktop,
      displays: [desktop],
      toolbarAlignment,
    });
    await pointer("pointerdown", 80, 10);
    await pointer("pointerup", 120, 30);

    const toolbar = container.querySelector<HTMLElement>(
      ".selection-toolbar .image-controls",
    )!;
    const panel = container.querySelector<HTMLElement>(
      ".selection-toolbar .image-options",
    )!;
    const left = (node: HTMLElement) => parseFloat(node.style.left);
    const right = (node: HTMLElement) =>
      left(node) + parseFloat(node.style.width);
    const edge = toolbarAlignment === "left" ? left : right;
    expect(panel.dataset.alignment).toBe(toolbarAlignment);
    expect(edge(panel)).toBe(edge(toolbar));
    expect(edge(toolbar)).toBe(toolbarAlignment === "left" ? 480 : 720);
  },
);

it("insets a full-display toolbar from the resize handles when it must overlap", async () => {
  await mount();
  const desktop = { x: -1200, y: 0, width: 1200, height: 750 };
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        desktop,
        displays: [desktop],
        pixelRatio: 1.25,
      }),
    ),
  );
  await pointer("pointerdown", 0, 0);
  await pointer("pointerup", 200, 100);

  const toolbar = container.querySelector<HTMLElement>(
    ".selection-toolbar .image-controls",
  )!;
  expect(toolbar.style.top).toBe("12px");
  expect(toolbar.style.left).toBe("568px");
  expect(toolbar.querySelector<HTMLButtonElement>(".primary")?.disabled).toBe(
    false,
  );
});

it("moves to the display edge when an accelerated step overshoots and has no next display", async () => {
  await mount();
  await act(async () =>
    root?.render(
      createElement(SelectionOverlay, {
        ...props,
        displays: [props.displays[0], { x: 2, y: 6, width: 8, height: 4 }],
      }),
    ),
  );
  await pointer("pointerdown", 40, 10);
  await pointer("pointerup", 60, 30);
  await key("ArrowRight", true);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-3, 1；2 × 2",
  );
});
