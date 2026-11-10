// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { RecentImages } from "./RecentImages";

const desktop = vi.hoisted(() => ({ invoke: vi.fn() }));
vi.mock("@tauri-apps/api/core", () => desktop);
vi.mock("@tauri-apps/api/event", () => ({
  listen: async () => () => {},
}));

let container: HTMLDivElement;
let root: Root;

beforeEach(() => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  desktop.invoke.mockReset();
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
});

afterEach(async () => {
  await act(async () => root.unmount());
  container.remove();
});

it("loads recent images, opens a selected item, and validates the capacity", async () => {
  const status = {
    entries: [
      { id: "one", capturedAtMs: 1_700_000_000_000, width: 20, height: 10 },
    ],
    limit: 10,
    directory: "/pictures/Pinora-Recent",
    pending: false,
    retryable: false,
    warning: null,
  };
  desktop.invoke.mockImplementation(
    (command: string, args?: { limit: number }) => {
      if (command === "recent_status") return Promise.resolve(status);
      if (command === "recent_thumbnail") return Promise.resolve("thumbnail");
      if (command === "recent_set_limit")
        return Promise.resolve({ ...status, limit: args?.limit });
      return Promise.resolve(null);
    },
  );
  const open = vi.fn();
  await act(async () =>
    root.render(createElement(RecentImages, { desktop: true, onOpen: open })),
  );
  expect(container.textContent).toContain("/pictures/Pinora-Recent");
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "thumbnail",
  );
  const buttons = [...container.querySelectorAll("button")];
  await act(async () =>
    buttons.find((button) => button.textContent === "打开截图")?.click(),
  );
  expect(open).toHaveBeenCalledWith("one");

  const input = container.querySelector<HTMLInputElement>(
    'input[type="number"]',
  )!;
  const setValue = Object.getOwnPropertyDescriptor(
    HTMLInputElement.prototype,
    "value",
  )!.set!;
  await act(async () => {
    setValue.call(input, "0");
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await act(async () =>
    buttons.find((button) => button.textContent === "保存数量")?.click(),
  );
  expect(container.textContent).toContain("请输入 1 到 100 之间的整数");
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "recent_set_limit",
    expect.anything(),
  );

  await act(async () => {
    setValue.call(input, "5");
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await act(async () =>
    buttons.find((button) => button.textContent === "保存数量")?.click(),
  );
  expect(desktop.invoke).toHaveBeenCalledWith("recent_set_limit", { limit: 5 });
  expect(container.textContent).toContain("近期图片设置已更新");
});
