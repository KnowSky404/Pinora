// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot } from "react-dom/client";
import { expect, it, vi } from "vitest";
import { SelectionWindow } from "./SelectionWindow";

const native = vi.hoisted(() => ({ invoke: vi.fn() }));
vi.mock("@tauri-apps/api/core", () => native);

it("shows the frozen screens and completes one keyboard selection", async () => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  native.invoke.mockImplementation((command: string) => {
    if (command === "selection_init")
      return Promise.resolve({
        sessionId: 7,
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
  const surface = container.querySelector('[role="dialog"]')!;
  await act(async () => {
    for (const key of [" ", "ArrowRight", "ArrowDown", "Enter", "Enter"]) {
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
  await act(async () => root.unmount());
  container.remove();
});
