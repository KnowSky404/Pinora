// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { ImageWindow } from "./ImageWindow";

const native = vi.hoisted(() => ({ invoke: vi.fn() }));
const events = vi.hoisted(() => ({
  changed: undefined as (() => void) | undefined,
}));
vi.mock("@tauri-apps/api/core", () => native);
vi.mock("@tauri-apps/api/event", () => ({
  listen: async (_: string, changed: () => void) => {
    events.changed = changed;
    return () => {
      events.changed = undefined;
    };
  },
}));
let container: HTMLDivElement;
let root: Root;
const image = { displayId: null, width: 200, height: 100, pngBase64: "first" };
function button(name: string) {
  const result = [...container.querySelectorAll("button")].find(
    (item) => item.textContent === name,
  );
  if (!result) throw new Error(`Missing button ${name}`);
  return result;
}
beforeEach(() => {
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
});

it("offers output beside the image and reports save cancellation and failure accurately", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  expect(container.querySelector('[role="toolbar"]')).not.toBeNull();
  await act(async () =>
    container.querySelector("img")?.dispatchEvent(new Event("load")),
  );
  expect(native.invoke).toHaveBeenCalledWith("image_ready");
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
  expect(native.invoke).toHaveBeenCalledWith("pin_preview");
  await act(async () => button("关闭").click());
  expect(native.invoke).toHaveBeenCalledWith("close_image");
});

it("loads the next screenshot in a reused result window", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: false })),
  );
  native.invoke.mockResolvedValue({ ...image, pngBase64: "second" });
  await act(async () => events.changed?.());
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "second",
  );
});

it("renders a pin as only an image and closes it with Escape or a context click", async () => {
  await act(async () =>
    root.render(createElement(ImageWindow, { pinned: true })),
  );
  expect(container.querySelector("img")?.alt).toBe("置顶图片");
  expect(container.querySelector("button")).toBeNull();
  expect(container.querySelector('[role="toolbar"]')).toBeNull();
  await act(async () =>
    container
      .querySelector(".image-surface")
      ?.dispatchEvent(
        new MouseEvent("pointerdown", { button: 0, bubbles: true }),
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
    container.firstElementChild?.dispatchEvent(
      new MouseEvent("contextmenu", { bubbles: true, cancelable: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("close_image");
});
