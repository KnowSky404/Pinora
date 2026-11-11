// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot } from "react-dom/client";
import { expect, it, vi } from "vitest";
import { SelectionWindow } from "./SelectionWindow";

const native = vi.hoisted(() => ({ invoke: vi.fn() }));
vi.mock("@tauri-apps/api/core", () => native);

it("shows the frozen screens and finishes on mouse release without duplicate Enter submission", async () => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  native.invoke.mockImplementation((command: string) => {
    if (command === "selection_init")
      return Promise.resolve({
        sessionId: 7,
        border: { width: 5, color: "#ff0000" },
        desktop: { x: -2, y: 0, width: 4, height: 1 },
        displays: [{ x: -2, y: 0, width: 2, height: 1, pngBase64: "first" }],
        initialCursor: { x: -2, y: 0 },
      });
    return Promise.resolve();
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  await act(async () => root.render(createElement(SelectionWindow)));
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "first",
  );
  expect(native.invoke).toHaveBeenCalledWith("selection_ready", {
    sessionId: 7,
  });
  const surface = container.querySelector<HTMLDivElement>('[role="dialog"]')!;
  surface.setPointerCapture = () => {};
  surface.getBoundingClientRect = () => ({
    left: 0,
    top: 0,
    width: 400,
    height: 100,
    right: 400,
    bottom: 100,
    x: 0,
    y: 0,
    toJSON() {},
  });
  await act(async () => {
    for (const [type, x, y] of [
      ["pointerdown", 0, 0],
      ["pointerup", 100, 100],
    ] as const) {
      surface.dispatchEvent(
        new MouseEvent(type, {
          button: 0,
          clientX: x,
          clientY: y,
          bubbles: true,
        }),
      );
    }
  });
  expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
    sessionId: 7,
    selection: { start: { x: -2, y: 0 }, end: { x: -1, y: 1 } },
    failed: false,
  });
  await act(async () => {
    for (const key of ["Enter", "Enter"]) {
      surface.dispatchEvent(
        new KeyboardEvent("keydown", { key, bubbles: true }),
      );
    }
  });
  expect(
    native.invoke.mock.calls.filter(
      ([command]) => command === "selection_finish",
    ),
  ).toEqual([
    [
      "selection_finish",
      {
        sessionId: 7,
        selection: { start: { x: -2, y: 0 }, end: { x: -1, y: 1 } },
        failed: false,
      },
    ],
  ]);
  expect(container.querySelector(".selection-mask")).not.toBeNull();
  expect(
    container.querySelector("#selection-cutout rect[fill=black]"),
  ).toBeNull();
  expect(container.querySelector<HTMLElement>(".selection-help")?.hidden).toBe(
    true,
  );
  expect(container.querySelector(".selection-box")).toBeNull();
  await act(async () => root.unmount());
  container.remove();
});
