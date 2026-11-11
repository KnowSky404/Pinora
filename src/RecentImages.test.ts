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
  vi.unstubAllGlobals();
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

it("offers config recovery before retrying a retained failed screenshot", async () => {
  let repaired = false;
  const reload = vi.fn(async () => {
    repaired = true;
  });
  const status = {
    entries: [],
    limit: 10,
    directory: "/recent",
    pending: false,
    retryable: true,
    warning: "当前截图未暂存",
  };
  desktop.invoke.mockImplementation((command: string) => {
    if (command === "recent_status" && !repaired)
      return Promise.reject("无法读取设置");
    if (command === "recent_status" || command === "recent_retry")
      return Promise.resolve(status);
    return Promise.resolve(null);
  });
  await act(async () =>
    root.render(
      createElement(RecentImages, {
        desktop: true,
        onOpen: vi.fn(),
        configError: "设置损坏",
        canReloadConfig: true,
        onReloadSettings: reload,
      }),
    ),
  );
  expect(container.textContent).toContain("当前截图仍可复制或另存");
  await act(async () =>
    [...container.querySelectorAll("button")]
      .find((button) => button.textContent?.includes("重新读取设置"))
      ?.click(),
  );
  expect(reload).toHaveBeenCalledOnce();
  await act(async () =>
    [...container.querySelectorAll("button")]
      .find((button) => button.textContent?.includes("重试暂存当前截图"))
      ?.click(),
  );
  expect(desktop.invoke).toHaveBeenCalledWith("recent_retry");
});

it("limits thumbnail requests and releases images when they leave the viewport", async () => {
  const observers: { show: (visible: boolean) => void }[] = [];
  vi.stubGlobal(
    "IntersectionObserver",
    class {
      constructor(callback: IntersectionObserverCallback) {
        observers.push({
          show: (visible) =>
            callback(
              [{ isIntersecting: visible } as IntersectionObserverEntry],
              this as unknown as IntersectionObserver,
            ),
        });
      }
      observe() {}
      disconnect() {}
    },
  );
  const pending = new Map<string, (value: string) => void>();
  desktop.invoke.mockImplementation(
    (command: string, args?: { id: string }) => {
      if (command === "recent_status")
        return Promise.resolve({
          entries: Array.from({ length: 10 }, (_, index) => ({
            id: String(index),
            capturedAtMs: 1,
            width: 1,
            height: 1,
          })),
          limit: 10,
          directory: "/recent",
          pending: false,
          retryable: false,
          warning: null,
        });
      if (command === "recent_thumbnail")
        return new Promise<string>((resolve) => pending.set(args!.id, resolve));
      return Promise.resolve();
    },
  );
  await act(async () =>
    root.render(
      createElement(RecentImages, { desktop: true, onOpen: vi.fn() }),
    ),
  );
  await act(async () => observers.forEach((observer) => observer.show(true)));
  expect(pending.size).toBe(8);
  await act(async () => observers[0].show(false));
  expect(pending.size).toBe(8);
  await act(async () => pending.get("0")?.("first"));
  expect(pending.has("8")).toBe(true);
  await act(async () => {
    for (const [id, resolve] of pending) resolve(`image-${id}`);
  });
  expect(container.querySelectorAll(".recent-thumbnail img")).toHaveLength(8);
  expect(container.querySelector('[src*="first"]')).toBeNull();
});

it("cleans individual or all images and routes each default reset through the native guards", async () => {
  const status = {
    entries: [{ id: "one", capturedAtMs: 1, width: 1, height: 1 }],
    limit: 5,
    defaultLimit: 10,
    directory: "/recent",
    pending: false,
    retryable: false,
    warning: null,
  };
  desktop.invoke.mockImplementation((command: string) => {
    if (command === "recent_status") return Promise.resolve(status);
    if (command === "recent_thumbnail") return Promise.resolve("thumbnail");
    return Promise.resolve(null);
  });
  await act(async () =>
    root.render(
      createElement(RecentImages, { desktop: true, onOpen: vi.fn() }),
    ),
  );
  const click = async (label: string) =>
    act(async () => {
      const target = [...container.querySelectorAll("button")].find(
        (button) => button.textContent === label,
      );
      if (!target) throw new Error(`Missing ${label}`);
      target.click();
    });
  await click("恢复默认数量");
  expect(desktop.invoke).toHaveBeenCalledWith("recent_set_limit", {
    limit: 10,
  });
  await click("恢复默认目录");
  expect(desktop.invoke).toHaveBeenCalledWith("recent_choose_directory", {
    reset: true,
  });
  await click("清理图片");
  expect(desktop.invoke).toHaveBeenCalledWith("recent_remove", { id: "one" });
  expect(container.querySelectorAll(".recent-item")).toHaveLength(1);
  desktop.invoke.mockImplementation((command: string) =>
    command === "recent_remove"
      ? Promise.resolve({ ...status, entries: [] })
      : Promise.resolve(null),
  );
  await click("一键清空");
  expect(desktop.invoke).toHaveBeenCalledWith("recent_remove");
  expect(container.textContent).toContain("暂无近期图片");
});

it("puts opening the directory immediately before the right-aligned clear action and reports failures", async () => {
  desktop.invoke.mockImplementation((command: string) => {
    if (command === "recent_status")
      return Promise.resolve({
        entries: [],
        limit: 10,
        directory: "/recent",
        pending: false,
      });
    if (command === "open_recent_directory")
      return Promise.reject("目录不可用");
    return Promise.resolve();
  });
  await act(async () =>
    root.render(
      createElement(RecentImages, { desktop: true, onOpen: vi.fn() }),
    ),
  );
  const actions = container.querySelector(".recent-actions")!;
  expect(
    [...actions.querySelectorAll("button")].map((button) => button.textContent),
  ).toEqual(["打开所在目录", "一键清空"]);
  const open = actions.querySelector("button")!;
  expect(open.disabled).toBe(false);
  await act(async () => open.click());
  expect(desktop.invoke).toHaveBeenCalledWith("open_recent_directory");
  expect(container.querySelector('[role="alert"]')?.textContent).toBe(
    "目录不可用",
  );
});
