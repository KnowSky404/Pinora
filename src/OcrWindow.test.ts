// @vitest-environment jsdom
import { act, createElement, StrictMode } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { OcrWindow } from "./OcrWindow";

const native = vi.hoisted(() => ({
  invoke: vi.fn(),
  choices: vi.fn(),
  closeRequested: undefined as (() => void) | undefined,
}));
vi.mock("@tauri-apps/api/core", () => ({
  invoke: (command: string, ...args: unknown[]) =>
    command === "ocr_choices"
      ? native.choices()
      : native.invoke(command, ...args),
}));
vi.mock("@tauri-apps/api/event", () => ({
  listen: async (_name: string, callback: () => void) => {
    native.closeRequested = callback;
    return () => {
      if (native.closeRequested === callback) native.closeRequested = undefined;
    };
  },
}));
let host: HTMLDivElement;
let root: Root;

beforeEach(() => {
  vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
  native.invoke.mockReset().mockResolvedValue(undefined);
  native.choices.mockReset().mockResolvedValue({
    defaultId: null,
    profiles: [
      {
        id: 2,
        name: "视觉服务",
        baseUrl: "https://first.example.test/v1",
        model: "vision",
        version: "old-profile",
      },
    ],
  });
  native.closeRequested = undefined;
  host = document.createElement("div");
  document.body.append(host);
  root = createRoot(host);
});

afterEach(async () => {
  await act(async () => root.unmount());
  host.remove();
  vi.unstubAllGlobals();
});

const click = (text: string) =>
  act(async () =>
    Array.from(host.querySelectorAll("button"))
      .find((button) => button.textContent === text)!
      .click(),
  );

it("recognizes once on mount and copies edited multiline text from the separate window", async () => {
  native.invoke.mockImplementation(async (command: string) =>
    command === "recognize_text" ? "原生文字\n第二行" : undefined,
  );
  await act(async () =>
    root.render(createElement(StrictMode, {}, createElement(OcrWindow))),
  );
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("recognize_text");
  const text = host.querySelector("textarea")!;
  expect(text.value).toBe("原生文字\n第二行");
  await act(async () => {
    Object.getOwnPropertyDescriptor(
      HTMLTextAreaElement.prototype,
      "value",
    )!.set!.call(text, "编辑过的文字");
    text.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await click("复制文字");
  expect(native.invoke).toHaveBeenCalledWith("copy_text", {
    text: "编辑过的文字",
  });
  expect(host.querySelector('[role="status"]')?.textContent).toBe(
    "已复制文字。",
  );
  expect(native.invoke).not.toHaveBeenCalledWith("close_ocr");

  await act(async () => {
    text.setSelectionRange(0, 3);
    const event = new Event("copy", { bubbles: true, cancelable: true });
    text.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);
  });
  expect(native.invoke).toHaveBeenLastCalledWith("copy_text", {
    text: "编辑过",
  });

  text.blur();
  expect(document.activeElement).toBe(document.body);
  await act(async () =>
    document.body.dispatchEvent(
      new KeyboardEvent("keydown", { key: "c", ctrlKey: true, bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenLastCalledWith("copy_text", {
    text: "编辑过的文字",
  });
});

it("copies edited text above the recognition limit and rejects edits over 1 MiB", async () => {
  native.invoke.mockResolvedValueOnce("初始识别结果");
  await act(async () => root.render(createElement(OcrWindow)));
  const text = host.querySelector("textarea")!;
  const edit = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLTextAreaElement.prototype,
        "value",
      )!.set!.call(text, value);
      text.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const edited = "字".repeat(90_000);
  await edit(edited);

  await act(async () => {
    text.setSelectionRange(0, edited.length);
    const event = new Event("copy", { bubbles: true, cancelable: true });
    text.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);
  });
  expect(native.invoke).toHaveBeenLastCalledWith("copy_text", { text: edited });

  await edit("字".repeat(360_000));
  expect(text.value).toBe(edited);
  expect(host.querySelector('[role="alert"]')?.textContent).toContain("1 MiB");
  await click("复制文字");
  expect(native.invoke).toHaveBeenLastCalledWith("copy_text", { text: edited });
});

it("cuts a selection only after verifying the clipboard write", async () => {
  native.invoke
    .mockResolvedValueOnce("识别结果")
    .mockRejectedValueOnce("剪贴板暂不可用");
  await act(async () => root.render(createElement(OcrWindow)));
  const text = host.querySelector("textarea")!;
  const cut = () =>
    act(async () => {
      text.setSelectionRange(0, 2);
      const event = new Event("cut", { bubbles: true, cancelable: true });
      text.dispatchEvent(event);
      expect(event.defaultPrevented).toBe(true);
    });
  await cut();
  expect(text.value).toBe("识别结果");
  await cut();
  expect(native.invoke).toHaveBeenLastCalledWith("copy_text", { text: "识别" });
  expect(text.value).toBe("结果");
});

it("supports retry after recognition and clipboard errors", async () => {
  native.invoke
    .mockRejectedValueOnce("语言组件缺失")
    .mockResolvedValueOnce("识别结果")
    .mockRejectedValueOnce("剪贴板暂不可用")
    .mockResolvedValueOnce(undefined);
  await act(async () => root.render(createElement(OcrWindow)));
  expect(host.querySelector('[role="alert"]')?.textContent).toBe(
    "语言组件缺失",
  );
  await click("重新识别");
  await click("复制文字");
  expect(host.querySelector('[role="alert"]')?.textContent).toBe(
    "剪贴板暂不可用",
  );
  expect(host.querySelector("textarea")?.value).toBe("识别结果");
  await click("复制文字");
  expect(host.querySelector('[role="status"]')?.textContent).toBe(
    "已复制文字。",
  );
});

it("sends a remote request only on explicit action and keeps text when canceled or rejected", async () => {
  native.invoke
    .mockResolvedValueOnce("本地识别结果")
    .mockResolvedValueOnce(null)
    .mockRejectedValueOnce("远程服务不可用")
    .mockResolvedValueOnce("远程识别结果");
  await act(async () => root.render(createElement(OcrWindow)));
  const text = host.querySelector("textarea")!;
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("recognize_text");

  const select = host.querySelector("select")!;
  expect(native.choices).not.toHaveBeenCalled();
  await click("加载远程配置");
  await act(async () => {
    select.value = select.options[2].value;
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
  await click("重新识别");
  expect(native.invoke).toHaveBeenLastCalledWith("recognize_text", {
    choice: {
      kind: "remote",
      id: 2,
      baseUrl: "https://first.example.test/v1",
      model: "vision",
      version: "old-profile",
    },
  });
  expect(text.value).toBe("本地识别结果");
  expect(host.querySelector('[role="status"]')?.textContent).toBe(
    "已取消远程识别。",
  );

  await click("重新识别");
  expect(host.querySelector('[role="alert"]')?.textContent).toBe(
    "远程服务不可用",
  );
  expect(text.value).toBe("本地识别结果");

  await click("重新识别");
  expect(text.value).toBe("远程识别结果");
  const selectedProfile = select.value;
  native.choices.mockResolvedValueOnce({
    defaultId: null,
    profiles: [
      {
        id: 2,
        name: "改名后的服务",
        baseUrl: "https://first.example.test/v1",
        model: "vision",
        version: "old-profile",
      },
    ],
  });
  await act(async () => window.dispatchEvent(new Event("focus")));
  expect(select.selectedOptions[0].textContent).toBe("改名后的服务");
  expect(select.value).toBe(selectedProfile);

  native.choices.mockResolvedValueOnce({
    defaultId: null,
    profiles: [
      {
        id: 2,
        name: "新服务",
        baseUrl: "https://second.example.test/v1",
        model: "other",
        version: "new-profile",
      },
    ],
  });
  await act(async () => window.dispatchEvent(new Event("focus")));
  expect(select.options[3].textContent).toBe("新服务");
  expect(select.selectedOptions[0].textContent).toContain("请重新选择");
  const invokeCount = native.invoke.mock.calls.length;
  await click("重新识别");
  expect(native.invoke.mock.calls).toHaveLength(invokeCount);
  expect(text.value).toBe("远程识别结果");

  await act(async () => {
    select.value = "local";
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
  native.invoke.mockResolvedValueOnce("本地重试结果");
  await click("重新识别");
  expect(native.invoke).toHaveBeenLastCalledWith("recognize_text", {
    choice: { kind: "local" },
  });
  expect(text.value).toBe("本地重试结果");
});

it("blocks default clipboard writes while retrying recognition", async () => {
  let finish!: (value: string) => void;
  native.invoke
    .mockResolvedValueOnce("识别结果")
    .mockImplementationOnce(
      () => new Promise<string>((resolve) => (finish = resolve)),
    );
  await act(async () => root.render(createElement(OcrWindow)));
  await click("重新识别");
  const text = host.querySelector("textarea")!;
  expect(text.readOnly).toBe(true);
  text.setSelectionRange(0, 2);
  const event = new Event("copy", { bubbles: true, cancelable: true });
  text.dispatchEvent(event);
  expect(event.defaultPrevented).toBe(true);
  expect(native.invoke).not.toHaveBeenCalledWith(
    "copy_text",
    expect.anything(),
  );
  await act(async () => finish("新的结果"));
});

it.each([true, false])(
  "defers closing during copy (success: %s)",
  async (succeed) => {
    let finish!: (error?: string) => void;
    native.invoke.mockResolvedValueOnce("识别结果").mockImplementationOnce(
      () =>
        new Promise<void>((resolve, reject) => {
          finish = (error) => (error ? reject(error) : resolve());
        }),
    );
    await act(async () => root.render(createElement(OcrWindow)));
    await click("复制文字");
    await act(async () => native.closeRequested?.());
    expect(native.invoke).toHaveBeenCalledWith("close_ocr", {
      acknowledge: true,
    });
    await click("关闭");
    await act(async () =>
      document.body.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
      ),
    );
    expect(native.invoke).not.toHaveBeenCalledWith("close_ocr");

    await act(async () => finish(succeed ? undefined : "剪贴板暂不可用"));
    if (succeed)
      expect(
        native.invoke.mock.calls.filter(
          ([command, args]) => command === "close_ocr" && args === undefined,
        ),
      ).toHaveLength(1);
    else {
      expect(native.invoke).not.toHaveBeenCalledWith("close_ocr");
      expect(host.querySelector('[role="alert"]')?.textContent).toBe(
        "剪贴板暂不可用",
      );
      expect(host.querySelector("textarea")?.value).toBe("识别结果");
    }
  },
);

it("allows Esc to close the result window while recognition is pending", async () => {
  let finish!: (value: string) => void;
  native.invoke.mockImplementation((command: string) =>
    command === "recognize_text"
      ? new Promise<string>((resolve) => (finish = resolve))
      : Promise.resolve(),
  );
  await act(async () => root.render(createElement(OcrWindow)));
  expect(host.querySelector('[role="status"]')?.textContent).toBe("正在识别…");
  expect(document.activeElement).toBe(host.querySelector("textarea"));
  host.querySelector("textarea")!.blur();
  expect(document.activeElement).toBe(document.body);
  await act(async () =>
    document.body.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        isComposing: true,
        bubbles: true,
      }),
    ),
  );
  expect(native.invoke).not.toHaveBeenCalledWith("close_ocr");
  await act(async () =>
    document.body.dispatchEvent(
      new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenCalledWith("close_ocr");
  await act(async () => root.render(null));
  await act(async () => finish("晚返回的结果"));
  expect(host.children).toHaveLength(0);
});
