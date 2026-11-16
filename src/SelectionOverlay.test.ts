// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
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

async function mount(initialCursor = props.initialCursor) {
  await act(async () =>
    root?.render(createElement(SelectionOverlay, { ...props, initialCursor })),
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

async function key(name: string, shiftKey = false) {
  await act(async () =>
    surface.dispatchEvent(
      new KeyboardEvent("keydown", { key: name, shiftKey, bubbles: true }),
    ),
  );
}

async function pointer(type: string, x: number, y: number, button = 0) {
  await act(async () =>
    surface.dispatchEvent(
      new MouseEvent(type, {
        button,
        clientX: x,
        clientY: y,
        bubbles: true,
      }),
    ),
  );
}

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
    "4 × 3；层级 1/3",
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
    "8 × 8；层级 2/3",
  );
  for (let i = 0; i < 2; i++)
    await act(async () =>
      surface.dispatchEvent(
        new WheelEvent("wheel", { deltaY: -100, bubbles: true }),
      ),
    );
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "20 × 10；层级 3/3",
  );
  await act(async () =>
    surface.dispatchEvent(
      new WheelEvent("wheel", { deltaY: 100, bubbles: true }),
    ),
  );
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
    "8 × 8；层级 2/3",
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
    "4 × 3；层级 1/3",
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

it("serializes hover queries and discards old positions while eventually querying the latest cursor", async () => {
  let resolve!: (rectangles: DesktopRect[]) => void;
  const next = { x: -5, y: 0, width: 3, height: 4 };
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
  await pointer("pointermove", 60, 10);
  await flushPointerFrame();
  await advanceQuery(240);
  expect(detect).toHaveBeenCalledTimes(1);
  await act(async () => resolve(elementRectangles));
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "20 × 10",
  );
  await advanceQuery();
  expect(detect).toHaveBeenLastCalledWith({ x: -4, y: 1 });
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "3 × 4；层级 1/2",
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
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -10, y: 0 },
    { x: 10, y: 10 },
  );
});

it("keeps keyboard selection across screens and negative coordinates", async () => {
  await mount();
  await key(" ");
  await key("ArrowRight", true);
  await key("ArrowDown");
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-5, 1；10 × 1",
  );
  await key("Enter");
  expect(confirm).toHaveBeenCalledExactlyOnceWith(
    { x: -5, y: 1 },
    { x: 5, y: 2 },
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

it("finishes reverse cross-screen drags on left release, rejecting clicks, gaps and other buttons", async () => {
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

it("dims outside selected pixels and keeps a full dimmed backdrop on submission", async () => {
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
  await key("ArrowLeft");
  expect(selection().style.left).toBe("20%");
  expect(mask().getAttribute("d")).toBe("M0 0H20V10H0ZM4 2h11v5h-11Z");
  await act(async () =>
    root?.render(createElement(SelectionOverlay, { ...props, locked: true })),
  );
  expect(mask().getAttribute("d")).toBe("M0 0H20V10H0Z");
  expect(container.querySelector(".selection-box")).toBeNull();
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
  const box = container.querySelector<HTMLElement>(".selection-box")!;
  expect(box.style.borderWidth).toBe("6px");
  expect(box.style.borderColor).toBe("rgb(255, 0, 0)");
  await pointer("pointerup", 50, 30);
  expect(confirm).toHaveBeenCalledWith({ x: -10, y: 0 }, { x: -5, y: 3 });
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
  expect(confirm).toHaveBeenLastCalledWith({ x: -8, y: 1 }, { x: -2, y: 7 });
  confirm.mockClear();
  await pointer("pointerdown", 50, 30);
  await pointer("pointerup", 60, 40);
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
    expect(confirm).toHaveBeenCalledExactlyOnceWith(
      { x: 2, y: 1 },
      { x: 8, y: 7 },
    );
  }
});
