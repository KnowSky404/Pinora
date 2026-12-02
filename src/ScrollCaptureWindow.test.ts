// @vitest-environment jsdom
import { act, createElement, StrictMode } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { ScrollCaptureWindow } from "./ScrollCaptureWindow";

const native = vi.hoisted(() => ({ invoke: vi.fn() }));
vi.mock("@tauri-apps/api/core", () => native);

let container: HTMLDivElement;
let root: Root | null;
const frame = { state: "capturing", width: 240, height: 600, frameCount: 3 };

beforeEach(() => {
  vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
  vi.useFakeTimers();
  native.invoke.mockReset();
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
});

afterEach(async () => {
  await act(async () => root?.unmount());
  container.remove();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

async function mount() {
  await act(async () =>
    root?.render(
      createElement(StrictMode, null, createElement(ScrollCaptureWindow)),
    ),
  );
}

const button = (label: string) =>
  Array.from(container.querySelectorAll("button")).find(
    (element) => element.textContent === label,
  )!;
const status = () => container.querySelector('[role="status"]')?.textContent;
const alert = () => container.querySelector('[role="alert"]')?.textContent;
const advance = (duration: number) =>
  act(async () => vi.advanceTimersByTimeAsync(duration));
const escape = (repeat = false) =>
  window.dispatchEvent(
    new KeyboardEvent("keydown", {
      key: "Escape",
      repeat,
      bubbles: true,
      cancelable: true,
    }),
  );

it("starts the renderer once, serializes sampling and submits finish once", async () => {
  let resolveStatus!: (value: typeof frame) => void;
  native.invoke
    .mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveStatus = resolve;
        }),
    )
    .mockResolvedValueOnce(frame)
    .mockResolvedValue(undefined);
  await mount();
  expect(button("完成").disabled).toBe(true);
  expect(status()).toBe("正在准备采集…");
  await advance(1000);
  expect(native.invoke.mock.calls).toEqual([["scroll_capture_status"]]);
  await act(async () => resolveStatus(frame));
  expect(status()).toBe("在选区内向下滚动，等帧数增加后继续。");
  expect(container.textContent).toContain("240 × 600 · 3 帧");
  await advance(349);
  expect(native.invoke).toHaveBeenCalledTimes(1);
  await advance(1);
  expect(native.invoke).toHaveBeenCalledTimes(2);

  await act(async () => {
    button("完成").click();
    button("完成").click();
    escape();
  });
  expect(status()).toBe("正在生成长图…");
  expect(button("取消").disabled).toBe(true);
  await advance(1000);
  expect(native.invoke.mock.calls).toEqual([
    ["scroll_capture_status"],
    ["scroll_capture_status"],
    ["scroll_capture_finish", { cancel: false }],
  ]);
});

it.each(["limit", "stopped"])(
  "allows finishing after sampling stops (%s)",
  async (state) => {
    native.invoke.mockImplementation((command) =>
      Promise.resolve(
        command === "scroll_capture_status"
          ? { ...frame, state, message: "采集已停止。" }
          : undefined,
      ),
    );
    await mount();
    await advance(1000);
    expect(native.invoke.mock.calls).toEqual([["scroll_capture_status"]]);
    expect(button("完成").disabled).toBe(false);
    expect(status()).toBe("采集已停止。");
    await act(async () => button("完成").click());
    expect(native.invoke).toHaveBeenCalledWith("scroll_capture_finish", {
      cancel: false,
    });
  },
);

it("retries a failed status and lets Escape retry a failed cancel", async () => {
  native.invoke
    .mockRejectedValueOnce("连接中断")
    .mockResolvedValueOnce({ ...frame, state: "unmatched" })
    .mockRejectedValueOnce("取消失败")
    .mockResolvedValueOnce(frame)
    .mockResolvedValue(undefined);
  await mount();
  expect(alert()).toContain("连接中断");
  await advance(350);
  expect(alert()).toBeUndefined();
  expect(status()).toBe("拼接未对齐。滚回上次拼接处，再小幅滚动。");
  await act(async () => escape(true));
  expect(native.invoke).toHaveBeenCalledTimes(2);
  await act(async () => escape());
  expect(alert()).toContain("取消失败");
  expect(button("完成").disabled).toBe(false);
  expect(button("取消").disabled).toBe(false);
  await act(async () => escape());
  expect(status()).toBe("正在取消…");
  expect(native.invoke.mock.calls).toEqual([
    ["scroll_capture_status"],
    ["scroll_capture_status"],
    ["scroll_capture_finish", { cancel: true }],
    ["scroll_capture_status"],
    ["scroll_capture_finish", { cancel: true }],
  ]);
});

it("cannot finish before a frame and cleans up scheduled status and Escape on unmount", async () => {
  native.invoke.mockResolvedValue({
    state: "starting",
    width: 0,
    height: 0,
    frameCount: 0,
  });
  await mount();
  await act(async () => button("完成").click());
  await act(async () => root?.unmount());
  root = null;
  await advance(1000);
  await act(async () => escape());
  expect(native.invoke.mock.calls).toEqual([["scroll_capture_status"]]);
});

it("explains unchanged frames and requires an explicit first-frame output", async () => {
  native.invoke
    .mockResolvedValueOnce({
      state: "waitingForScroll",
      width: 240,
      height: 480,
      frameCount: 1,
    })
    .mockResolvedValue(undefined);
  await mount();
  expect(status()).toContain("未检测到滚动");
  expect(container.textContent).toContain("240 × 480 · 1 帧");
  expect(button("完成").disabled).toBe(true);
  await act(async () => button("完成").click());
  expect(native.invoke.mock.calls).toEqual([["scroll_capture_status"]]);

  await act(async () => button("使用首帧").click());
  expect(status()).toBe("正在生成截图…");
  expect(native.invoke).toHaveBeenLastCalledWith("scroll_capture_finish", {
    cancel: false,
    useFirstFrame: true,
  });
});

it("shows headless controls and refreshes after starting or continuing capture", async () => {
  const shortcuts = ["Ctrl+Shift+7", "Ctrl+Shift+8"] as const;
  let current = {
    state: "starting",
    width: 0,
    height: 0,
    frameCount: 0,
    paused: true,
    shortcuts,
  };
  native.invoke.mockImplementation(async (command: string) => {
    if (command === "scroll_capture_status") return current;
    if (command === "scroll_capture_resume")
      current = { ...current, paused: false };
  });
  await mount();
  expect(status()).toBe("开始后在目标窗口向下滚动。");
  expect(
    [...container.querySelectorAll("kbd")].map((key) => key.textContent),
  ).toEqual(shortcuts);
  expect(button("开始采集").disabled).toBe(false);

  await act(async () => {
    const start = button("开始采集");
    start.click();
    start.click();
  });
  expect(button("开始采集")).toBeUndefined();
  expect(status()).toBe("正在准备采集…");
  expect(native.invoke.mock.calls).toEqual([
    ["scroll_capture_status"],
    ["scroll_capture_resume"],
    ["scroll_capture_status"],
  ]);

  current = {
    ...current,
    state: "capturing",
    width: 240,
    height: 480,
    frameCount: 1,
    paused: true,
  };
  await advance(350);
  expect(status()).toBe("采集已暂停。");
  expect(button("继续采集").disabled).toBe(false);
  expect(button("完成").disabled).toBe(true);
  expect(button("使用首帧").disabled).toBe(false);
  await act(async () => button("继续采集").click());
  expect(native.invoke).toHaveBeenCalledWith("scroll_capture_resume");
  expect(button("继续采集")).toBeUndefined();
});

it("allows retrying resume after an error", async () => {
  const paused = {
    ...frame,
    paused: true,
    shortcuts: ["Ctrl+Shift+7", "Ctrl+Shift+8"],
  };
  native.invoke
    .mockResolvedValueOnce(paused)
    .mockRejectedValueOnce("无法隐藏控制条")
    .mockResolvedValueOnce(paused)
    .mockResolvedValueOnce(undefined)
    .mockResolvedValueOnce({ ...paused, paused: false });
  await mount();
  await act(async () => button("继续采集").click());
  expect(alert()).toContain("无法隐藏控制条");
  expect(button("继续采集").disabled).toBe(false);
  await act(async () => button("继续采集").click());
  expect(button("继续采集")).toBeUndefined();
});

it("keeps headless review results available when capture cannot resume", async () => {
  native.invoke.mockResolvedValue({
    ...frame,
    state: "limit",
    paused: true,
    shortcuts: ["Ctrl+Shift+7", "Ctrl+Shift+8"],
  });
  await mount();
  expect(button("继续采集")).toBeUndefined();
  expect(button("完成").disabled).toBe(false);
  expect(button("取消").disabled).toBe(false);
});
