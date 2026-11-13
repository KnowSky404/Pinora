// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { SelectionOverlay, type Point } from "./SelectionOverlay";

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
