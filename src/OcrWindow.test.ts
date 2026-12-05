// @vitest-environment jsdom
import { act, createElement, StrictMode } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { OcrWindow } from "./OcrWindow";

const native = vi.hoisted(() => ({
  invoke: vi.fn(),
  choices: vi.fn(),
  translationChoices: vi.fn(),
  closeRequested: undefined as (() => void) | undefined,
}));
vi.mock("@tauri-apps/api/core", () => ({
  invoke: (command: string, ...args: unknown[]) => {
    if (command === "ocr_choices") return native.choices();
    if (command === "translation_choices") return native.translationChoices();
    return native.invoke(command, ...args);
  },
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
  native.translationChoices.mockReset().mockResolvedValue({
    defaultId: null,
    profiles: [],
    local: { model: "", port: 11434 },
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

const choose = (select: HTMLSelectElement, value: string) =>
  act(async () => {
    select.value = value;
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });

const typeText = (text: HTMLTextAreaElement, value: string) =>
  act(async () => {
    Object.getOwnPropertyDescriptor(
      HTMLTextAreaElement.prototype,
      "value",
    )!.set!.call(text, value);
    text.dispatchEvent(new Event("input", { bubbles: true }));
  });

it("scans offline without reading OCR profiles and copies literal code text", async () => {
  const payload = "https://example.test/a?query=%3Ctag%3E";
  native.invoke
    .mockResolvedValueOnce(payload)
    .mockResolvedValueOnce(undefined)
    .mockResolvedValueOnce("");
  await act(async () =>
    root.render(
      createElement(
        StrictMode,
        {},
        createElement(OcrWindow, { barcode: true }),
      ),
    ),
  );
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("scan_codes");
  expect(native.choices).not.toHaveBeenCalled();
  expect(native.translationChoices).not.toHaveBeenCalled();
  expect(host.querySelector("select, a")).toBeNull();
  expect(host.querySelector("textarea")?.value).toBe(payload);
  await click("复制文字");
  expect(native.invoke).toHaveBeenLastCalledWith("copy_text", {
    text: payload,
  });
  await click("重新扫描");
  expect(host.querySelector('[role="status"]')?.textContent).toContain(
    "未扫描到",
  );
});

it("recognizes once on mount and copies edited multiline text from the separate window", async () => {
  native.invoke.mockImplementation(async (command: string) =>
    command === "recognize_text" ? "原生文字\n第二行" : undefined,
  );
  await act(async () =>
    root.render(createElement(StrictMode, {}, createElement(OcrWindow))),
  );
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("recognize_text", {
    choice: { kind: "local" },
  });
  expect(native.choices).toHaveBeenCalledTimes(1);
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
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("recognize_text", {
    choice: { kind: "local" },
  });

  const select = host.querySelector("select")!;
  expect(native.choices).toHaveBeenCalledTimes(1);
  expect(
    Array.from(select.options).map((option) => option.textContent),
  ).toEqual(["本地系统 OCR（默认）", "视觉服务"]);
  await choose(select, select.options[1].value);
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
  expect(select.options[2].textContent).toBe("新服务");
  expect(select.selectedOptions[0].textContent).toContain("请重新选择");
  const invokeCount = native.invoke.mock.calls.length;
  await click("重新识别");
  expect(native.invoke.mock.calls).toHaveLength(invokeCount);
  expect(text.value).toBe("远程识别结果");

  await choose(select, "local");
  native.invoke.mockResolvedValueOnce("本地重试结果");
  await click("重新识别");
  expect(native.invoke).toHaveBeenLastCalledWith("recognize_text", {
    choice: { kind: "local" },
  });
  expect(text.value).toBe("本地重试结果");
});

it("preselects the saved OCR provider and reruns that exact provider", async () => {
  const profile = {
    id: 5,
    name: "远程视觉",
    baseUrl: "https://vision.example.test/v1",
    model: "vision",
    version: "saved-profile",
  };
  native.choices.mockResolvedValue({ defaultId: 5, profiles: [profile] });
  native.invoke.mockResolvedValue("识别结果");
  await act(async () => root.render(createElement(OcrWindow)));
  const select = host.querySelector("select")!;
  expect(select.selectedOptions[0].textContent).toBe("远程视觉（默认）");
  const { id, baseUrl, model, version } = profile;
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("recognize_text", {
    choice: { kind: "remote", id, baseUrl, model, version },
    useDefault: true,
  });

  await click("重新识别");
  expect(native.invoke).toHaveBeenLastCalledWith("recognize_text", {
    choice: { kind: "remote", id, baseUrl, model, version },
  });
});

it("waits for OCR metadata and ignores an older default after focus refresh", async () => {
  const old = {
    id: 1,
    name: "旧服务",
    baseUrl: "https://old.example.test/v1",
    model: "vision",
    version: "old-version",
  };
  const fresh = {
    ...old,
    name: "新服务",
    baseUrl: "https://fresh.example.test/v1",
    version: "new-version",
  };
  let finishFirst!: (settings: {
    defaultId: number;
    profiles: (typeof old)[];
  }) => void;
  native.choices
    .mockImplementationOnce(
      () => new Promise((resolve) => (finishFirst = resolve)),
    )
    .mockResolvedValueOnce({ defaultId: 1, profiles: [fresh] });
  native.invoke.mockResolvedValue("识别结果");
  await act(async () => root.render(createElement(OcrWindow)));
  expect(native.invoke).not.toHaveBeenCalled();

  await act(async () => window.dispatchEvent(new Event("focus")));
  await act(async () => finishFirst({ defaultId: 1, profiles: [old] }));
  const { id, baseUrl, model, version } = fresh;
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("recognize_text", {
    choice: { kind: "remote", id, baseUrl, model, version },
    useDefault: true,
  });
  expect(host.querySelector("select")?.selectedOptions[0].textContent).toBe(
    "新服务（默认）",
  );
});

it("uses local OCR when provider metadata cannot be read", async () => {
  native.choices.mockRejectedValue("无法读取服务");
  native.invoke.mockResolvedValue("本机识别结果");
  await act(async () => root.render(createElement(OcrWindow)));
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("recognize_text", {
    choice: { kind: "local" },
  });
  expect(host.querySelector("textarea")?.value).toBe("本机识别结果");
});

it("recognizes locally, translates once by default, and copies independently edited translation", async () => {
  native.translationChoices.mockResolvedValue({
    defaultId: null,
    profiles: [],
    nativeAvailable: true,
    local: { model: "local-model", port: 11434 },
  });
  native.invoke
    .mockResolvedValueOnce("This is the original text.")
    .mockResolvedValueOnce("这是原文。")
    .mockResolvedValueOnce("Ceci est le texte original.");
  await act(async () =>
    root.render(
      createElement(
        StrictMode,
        {},
        createElement(OcrWindow, { translation: true }),
      ),
    ),
  );
  expect(native.translationChoices).toHaveBeenCalledTimes(1);
  expect(native.invoke.mock.calls).toEqual([
    ["recognize_text", { choice: { kind: "local" } }],
    [
      "translate_text",
      {
        text: "This is the original text.",
        targetLanguage: "zh-Hans",
        choice: { kind: "native" },
      },
    ],
  ]);
  expect(
    host.querySelector<HTMLSelectElement>('[aria-label="本次翻译配置"]')?.value,
  ).toBe("native");
  const source = host.querySelector<HTMLTextAreaElement>("#ocr-result")!;
  const result = host.querySelector<HTMLTextAreaElement>(
    "#translation-result",
  )!;
  expect(source.value).toBe("This is the original text.");
  expect(result.value).toBe("这是原文。");

  await choose(host.querySelector('[aria-label="目标语言"]')!, "fr");
  expect(result.value).toBe("");
  expect(native.invoke).toHaveBeenCalledTimes(2);
  await click("翻译");
  expect(native.invoke).toHaveBeenLastCalledWith("translate_text", {
    text: source.value,
    targetLanguage: "fr",
    choice: { kind: "native" },
  });
  expect(result.value).toBe("Ceci est le texte original.");
  await typeText(result, "Texte modifié.");
  await click("复制译文");
  expect(native.invoke).toHaveBeenLastCalledWith("copy_text", {
    text: "Texte modifié.",
  });
  expect(source.value).toBe("This is the original text.");
  source.blur();
  await act(async () =>
    document.body.dispatchEvent(
      new KeyboardEvent("keydown", { key: "c", ctrlKey: true, bubbles: true }),
    ),
  );
  expect(native.invoke).toHaveBeenLastCalledWith("copy_text", {
    text: "Texte modifié.",
  });
});

it("binds automatic remote translation to the shown profile, with no fallback on rejection", async () => {
  const profile = {
    id: 3,
    name: "默认远程翻译",
    baseUrl: "https://translation.example.test/v1",
    model: "translator",
    version: "approved-version",
  };
  native.translationChoices.mockResolvedValue({
    defaultId: profile.id,
    profiles: [profile],
    nativeAvailable: true,
  });
  native.invoke
    .mockResolvedValueOnce("Original text")
    .mockRejectedValueOnce("默认配置已变化");
  await act(async () =>
    root.render(createElement(OcrWindow, { translation: true })),
  );
  const { id, baseUrl, model, version } = profile;
  expect(native.invoke.mock.calls).toEqual([
    ["recognize_text", { choice: { kind: "local" } }],
    [
      "translate_text",
      {
        text: "Original text",
        targetLanguage: "zh-Hans",
        choice: { kind: "remote", id, baseUrl, model, version },
        useDefault: true,
      },
    ],
  ]);
  expect(host.querySelector('[role="alert"]')?.textContent).toBe(
    "默认配置已变化",
  );
  expect(host.querySelector<HTMLTextAreaElement>("#ocr-result")?.value).toBe(
    "Original text",
  );
});

it("keeps translation editable after OCR failure and uses only explicit text and a confirmed provider choice", async () => {
  native.translationChoices.mockResolvedValue({
    defaultId: null,
    profiles: [
      {
        id: 2,
        name: "翻译服务",
        baseUrl: "https://translation.example.test/v1",
        model: "text",
        version: "translation-profile",
      },
    ],
  });
  native.invoke.mockRejectedValueOnce("OCR 无法识别");
  await act(async () =>
    root.render(createElement(OcrWindow, { translation: true })),
  );
  const source = host.querySelector<HTMLTextAreaElement>("#ocr-result")!;
  expect(source.readOnly).toBe(false);
  expect(host.querySelector('[role="alert"]')?.textContent).toBe(
    "OCR 无法识别",
  );
  await typeText(source, "Text pasted manually.");
  expect(host.querySelector('[role="status"]')?.textContent).toContain(
    "请选择翻译服务",
  );
  expect(native.invoke).toHaveBeenCalledExactlyOnceWith("recognize_text", {
    choice: { kind: "local" },
  });

  const provider = host.querySelector<HTMLSelectElement>(
    '[aria-label="本次翻译配置"]',
  )!;
  await choose(provider, provider.options[1].value);
  native.invoke.mockResolvedValueOnce("手动粘贴的文字。");
  await click("翻译");
  expect(native.invoke).toHaveBeenLastCalledWith("translate_text", {
    text: "Text pasted manually.",
    targetLanguage: "zh-Hans",
    choice: {
      kind: "remote",
      id: 2,
      baseUrl: "https://translation.example.test/v1",
      model: "text",
      version: "translation-profile",
    },
  });
  expect(
    host.querySelector<HTMLTextAreaElement>("#translation-result")?.value,
  ).toBe("手动粘贴的文字。");
});

it("discards translation resolved after a source edit and sends no automatic retry", async () => {
  let finish!: (value: string) => void;
  native.translationChoices.mockResolvedValue({
    defaultId: null,
    profiles: [],
    local: { model: "local-model", port: 11434 },
  });
  native.invoke
    .mockResolvedValueOnce("Before editing")
    .mockImplementationOnce(
      () => new Promise<string>((resolve) => (finish = resolve)),
    );
  await act(async () =>
    root.render(createElement(OcrWindow, { translation: true })),
  );
  expect(native.invoke).toHaveBeenLastCalledWith("translate_text", {
    text: "Before editing",
    targetLanguage: "zh-Hans",
    choice: { kind: "local", model: "local-model", port: 11434 },
  });
  await typeText(host.querySelector("#ocr-result")!, "After editing");
  await act(async () => finish("之前"));
  expect(
    host.querySelector<HTMLTextAreaElement>("#translation-result")?.value,
  ).toBe("");
  expect(native.invoke).toHaveBeenCalledTimes(2);
  native.invoke.mockResolvedValueOnce("之后");
  await click("翻译");
  expect(native.invoke).toHaveBeenLastCalledWith("translate_text", {
    text: "After editing",
    targetLanguage: "zh-Hans",
    choice: { kind: "local", model: "local-model", port: 11434 },
  });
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
