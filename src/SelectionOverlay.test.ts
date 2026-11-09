// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot } from "react-dom/client";
import { expect, it, vi } from "vitest";
import { SelectionOverlay, type Point } from "./SelectionOverlay";

it("selects across screens by keyboard, rejects gaps, and supports reverse mouse drags", async () => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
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
  await act(async () => root.render(createElement(SelectionOverlay, props)));
  const surface = container.querySelector<HTMLDivElement>(
    '[aria-label="截图区域选择"]',
  );
  if (!surface) throw new Error("Selection surface missing");
  expect(document.activeElement).toBe(surface);
  const key = async (name: string, shiftKey = false) => {
    await act(async () =>
      surface.dispatchEvent(
        new KeyboardEvent("keydown", { key: name, shiftKey, bubbles: true }),
      ),
    );
  };
  await key(" ");
  await key("ArrowRight", true);
  await key("ArrowDown");
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "-5, 1；10 × 1",
  );
  await key("Enter");
  expect(confirm).toHaveBeenCalledWith({ x: -5, y: 1 }, { x: 5, y: 2 });

  await act(async () => root.unmount());
  const gapRoot = createRoot(container);
  await act(async () =>
    gapRoot.render(
      createElement(SelectionOverlay, {
        ...props,
        initialCursor: { x: 0, y: 2 },
      }),
    ),
  );
  const gapSurface = container.querySelector<HTMLDivElement>(
    '[aria-label="截图区域选择"]',
  );
  if (!gapSurface) throw new Error("Selection surface missing");
  expect(
    container.querySelector<HTMLElement>("#selection-help")?.style.left,
  ).toBe("calc(60% + 16px)");
  for (const name of [" ", "ArrowRight", "ArrowDown", "Enter"]) {
    await act(async () =>
      gapSurface.dispatchEvent(
        new KeyboardEvent("keydown", { key: name, bubbles: true }),
      ),
    );
  }
  expect(confirm).toHaveBeenCalledTimes(1);
  expect(container.querySelector('[role="status"]')?.textContent).toContain(
    "无法确认",
  );
  await act(async () =>
    gapSurface.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
    ),
  );
  expect(cancel).toHaveBeenCalledTimes(1);

  gapSurface.setPointerCapture = () => {};
  gapSurface.getBoundingClientRect = () => ({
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
  for (const [event, x, y] of [
    ["pointerdown", 150, 20],
    ["pointermove", 50, 70],
    ["pointerup", 50, 70],
  ] as const) {
    await act(async () =>
      gapSurface.dispatchEvent(
        new MouseEvent(event, {
          button: 0,
          clientX: x,
          clientY: y,
          bubbles: true,
        }),
      ),
    );
  }
  await act(async () =>
    gapSurface.dispatchEvent(
      new KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true }),
    ),
  );
  await act(async () =>
    gapSurface.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Enter", bubbles: true }),
    ),
  );
  expect(confirm).toHaveBeenLastCalledWith({ x: 5, y: 2 }, { x: -4, y: 7 });
  await act(async () => gapRoot.unmount());
  container.remove();
});
