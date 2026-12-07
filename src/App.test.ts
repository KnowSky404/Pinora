// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "./App";
import {
  DEFAULT_MAGNIFIER_PREFERENCES,
  type EditableSettings,
  type PinBackground,
  type PinGroupRequest,
  type PinGroups,
} from "./contracts";
import { APP_VERSION } from "./version";

const desktop = vi.hoisted(() => ({ invoke: vi.fn(), isTauri: vi.fn() }));
const events = vi.hoisted(() => ({
  listeners: new Map<string, (event: { payload: unknown }) => void>(),
  targets: new Map<string, string | undefined>(),
}));
vi.mock("@tauri-apps/api/core", () => desktop);
vi.mock("@tauri-apps/api/event", () => ({
  listen: async (
    name: string,
    handler: (event: { payload: unknown }) => void,
    options?: { target: string },
  ) => {
    events.listeners.set(name, handler);
    events.targets.set(name, options?.target);
    return () => {
      if (events.listeners.get(name) === handler) {
        events.listeners.delete(name);
        events.targets.delete(name);
      }
    };
  },
}));

const defaultPinBorder = { width: 1, color: "#286447", lineStyle: "solid" };
const capture = { displayId: 0, width: 1, height: 1, pngBase64: "first" };
let container: HTMLDivElement;
let root: Root;

function button(
  text: string,
  within: ParentNode = container,
): HTMLButtonElement {
  const found = [...within.querySelectorAll("button")].find((item) =>
    (item.getAttribute("aria-label") ?? item.textContent)?.includes(text),
  );
  if (!found) throw new Error(`Button not found: ${text}`);
  return found;
}

beforeEach(() => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  Object.defineProperties(HTMLDialogElement.prototype, {
    showModal: {
      configurable: true,
      value: function (this: HTMLDialogElement) {
        this.open = true;
      },
    },
    close: {
      configurable: true,
      value: function (this: HTMLDialogElement) {
        this.open = false;
      },
    },
  });
  desktop.isTauri.mockReturnValue(true);
  desktop.invoke.mockReset();
  events.listeners.clear();
  events.targets.clear();
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
});

afterEach(async () => {
  await act(async () => root.unmount());
  container.remove();
});

it("edits, confirms removal, and adds MicroBin under remote services", async () => {
  const empty = {
    baseUrl: "",
    username: "",
    hasPassword: false,
    enabled: false,
    copyLink: false,
  };
  let settings = {
    ...empty,
    baseUrl: "https://microbin.example.com",
    hasPassword: true,
    copyLink: true,
  };
  desktop.invoke.mockImplementation(
    async (
      command: string,
      args?: { change: { action: string } & typeof settings },
    ) => {
      if (command !== "image_host_settings") return undefined;
      if (args?.change.action === "remove") settings = empty;
      if (args?.change.action === "save")
        settings = { ...settings, ...args.change };
      return settings;
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("常规设置").click());
  expect(desktop.invoke).not.toHaveBeenCalledWith("image_host_settings");
  await act(async () => button("远程服务").click());
  expect(container.querySelector("#microbin-url")).toBeNull();
  await act(async () => button("编辑 MicroBin").click());
  const dialog = container.querySelector<HTMLDialogElement>("dialog[open]")!;
  expect(dialog.querySelector("h2")?.id).toBe(
    dialog.getAttribute("aria-labelledby"),
  );
  const password =
    dialog.querySelector<HTMLInputElement>("#microbin-password")!;
  expect(password.type).toBe("password");
  expect(password.value).toBe("");
  await act(async () => {
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(password, "unsaved-password");
    password.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await act(async () =>
    events.listeners.get("pinora://open-settings")?.({ payload: null }),
  );
  await act(async () => button("远程服务").click());
  expect(container.querySelector("dialog")).toBeNull();
  await act(async () => button("编辑 MicroBin").click());
  expect(
    container.querySelector<HTMLInputElement>("#microbin-password")?.value,
  ).toBe("");
  await act(async () =>
    container
      .querySelector("dialog")!
      .dispatchEvent(new Event("cancel", { cancelable: true })),
  );
  expect(container.querySelector("dialog")).toBeNull();

  await act(async () => button("编辑 MicroBin").click());
  await act(async () =>
    container.querySelector<HTMLInputElement>('input[name="enabled"]')!.click(),
  );
  await act(async () => button("保存图床设置").click());
  expect(desktop.invoke).toHaveBeenCalledWith("image_host_settings", {
    change: {
      action: "save",
      baseUrl: settings.baseUrl,
      username: "",
      enabled: true,
      copyLink: true,
    },
  });
  expect(container.textContent).toContain("图床设置已保存");
  expect(container.querySelector("dialog")).toBeNull();

  await act(async () => button("删除 MicroBin").click());
  expect(container.querySelector("dialog[open]")).not.toBeNull();
  await act(async () => button("取消").click());
  expect(desktop.invoke).not.toHaveBeenCalledWith("image_host_settings", {
    change: { action: "remove" },
  });
  await act(async () => button("删除 MicroBin").click());
  await act(async () => button("确认删除").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("image_host_settings", {
    change: { action: "remove" },
  });
  await act(async () => button("添加 MicroBin").click());
  expect(
    container.querySelector<HTMLInputElement>("#microbin-url")?.value,
  ).toBe("");
  expect(
    container.querySelector<HTMLInputElement>('input[name="copyLink"]')
      ?.checked,
  ).toBe(false);
});

it("reads and changes login startup independently of saved settings", async () => {
  let registered:
    "disabled" | "registered" | "stale" | "blocked" | "other_installation" =
    "disabled";
  desktop.invoke.mockImplementation(
    (command: string, args?: { enabled: boolean }) => {
      if (command !== "login_startup") return Promise.resolve();
      if (args) registered = args.enabled ? "registered" : "disabled";
      return Promise.resolve(registered);
    },
  );
  await act(async () => root.render(createElement(App)));
  expect(desktop.invoke).not.toHaveBeenCalledWith("login_startup");
  await act(async () => button("常规设置").click());
  expect(desktop.invoke).toHaveBeenCalledWith("login_startup");
  const checkbox = container.querySelector<HTMLInputElement>(
    'input[aria-describedby="login-startup-hint"]',
  )!;
  expect(checkbox.checked).toBe(false);

  await act(async () => checkbox.click());
  expect(desktop.invoke).toHaveBeenCalledWith("login_startup", {
    enabled: true,
  });
  expect(checkbox.checked).toBe(true);

  desktop.invoke.mockRejectedValueOnce(new Error("权限不足"));
  await act(async () => checkbox.click());
  expect(checkbox.checked).toBe(true);
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "权限不足",
  );

  await act(async () => checkbox.click());
  expect(desktop.invoke).toHaveBeenCalledWith("login_startup", {
    enabled: false,
  });
  expect(checkbox.checked).toBe(false);
  expect(container.querySelector('[role="alert"]')).toBeNull();

  registered = "stale";
  await act(async () => button("截图").click());
  let resolveRegistration: (registration: typeof registered) => void = () => {};
  desktop.invoke.mockImplementationOnce(
    () =>
      new Promise<typeof registered>((resolve) => {
        resolveRegistration = resolve;
      }),
  );
  await act(async () => button("常规设置").click());
  const reopened = container.querySelector<HTMLInputElement>(
    'input[aria-describedby="login-startup-hint"]',
  )!;
  expect(reopened.disabled).toBe(true);
  await act(async () => resolveRegistration(registered));
  expect(reopened.checked).toBe(true);
  expect(reopened.disabled).toBe(false);
  expect(container.textContent).toContain("现有启动项与当前安装不一致");
  await act(async () => reopened.click());
  expect(reopened.checked).toBe(false);

  let rejectChange: (cause: Error) => void = () => {};
  desktop.invoke.mockImplementationOnce(
    () =>
      new Promise((_, reject) => {
        rejectChange = reject;
      }),
  );
  await act(async () =>
    events.listeners.get("pinora://window-error")?.({ payload: "窗口错误" }),
  );
  await act(async () => reopened.click());
  await act(async () => button("截图").click());
  await act(async () => rejectChange(new Error("系统拒绝更新")));
  expect(container.textContent).toContain("窗口错误");
  expect(container.textContent).toContain("系统拒绝更新");
  await act(async () => button("关闭提示").click());
  expect(container.textContent).toContain("窗口错误");
  expect(container.textContent).not.toContain("系统拒绝更新");

  await act(async () => button("常规设置").click());
  let finishChange: (registration: string) => void = () => {};
  desktop.invoke.mockImplementationOnce(
    () =>
      new Promise<string>((resolve) => {
        finishChange = resolve;
      }),
  );
  await act(async () =>
    container
      .querySelector<HTMLInputElement>(
        'input[aria-describedby="login-startup-hint"]',
      )!
      .click(),
  );
  await act(async () => button("截图").click());
  await act(async () => button("常规设置").click());
  const duringWrite = container.querySelector<HTMLInputElement>(
    'input[aria-describedby="login-startup-hint"]',
  )!;
  expect(duringWrite.disabled).toBe(true);
  await act(async () => {
    registered = "registered";
    finishChange(registered);
  });
  expect(duringWrite.checked).toBe(true);
  expect(duringWrite.disabled).toBe(false);

  registered = "blocked";
  await act(async () => button("截图").click());
  await act(async () => button("常规设置").click());
  expect(container.textContent).toContain(
    "Windows 已在「启动应用」中禁用 Pinora",
  );

  registered = "other_installation";
  await act(async () => button("截图").click());
  await act(async () => button("常规设置").click());
  const otherInstallation = container.querySelector<HTMLInputElement>(
    'input[aria-describedby="login-startup-hint"]',
  )!;
  expect(otherInstallation.checked).toBe(false);
  expect(otherInstallation.disabled).toBe(true);
  expect(container.textContent).toContain("另一安装或路径已占用启动项");
  desktop.invoke.mockClear();
  await act(async () => otherInstallation.click());
  expect(desktop.invoke).not.toHaveBeenCalled();
});

it("sets independent OCR and translation defaults on saved providers", async () => {
  const first = {
    id: 0,
    name: "旧配置",
    baseUrl: "https://api.example.test/v1",
    model: "vision",
    translationEnabled: false,
  };
  const second = {
    id: 1,
    name: "备用服务",
    baseUrl: "https://other.example.test/v1",
    model: "vision2",
    version: "saved-profile",
    translationEnabled: true,
  };
  const inputProfile = {
    id: null,
    name: second.name,
    baseUrl: second.baseUrl,
    model: second.model,
    apiKey: "fixture-key",
  };
  let settings = {
    defaultId: null as number | null,
    translationDefaultId: null as number | null,
    profiles: [first],
  };
  let failTest = true;
  desktop.invoke.mockImplementation(
    async (
      command: string,
      args?: { change: { action: string; id?: number } },
    ) => {
      if (command !== "remote_ocr_settings") return undefined;
      switch (args?.change.action) {
        case "test":
          if (failTest) throw new Error("模型不支持图像输入");
          break;
        case "save":
          settings = { ...settings, profiles: [first, second] };
          break;
        case "setDefault":
          settings = { ...settings, defaultId: args.change.id ?? null };
          break;
        case "setTranslationDefault":
          settings = {
            ...settings,
            translationDefaultId: args.change.id ?? null,
          };
          break;
        case "remove":
          settings = {
            defaultId: null,
            translationDefaultId: null,
            profiles: [first],
          };
          break;
      }
      return settings;
    },
  );
  await act(async () => root.render(createElement(App)));
  expect(desktop.invoke).not.toHaveBeenCalledWith("remote_ocr_settings");
  await act(async () => button("远程服务").click());
  const select = () =>
    container.querySelector<HTMLSelectElement>("#ocr-default-profile")!;
  const translationSelect = () =>
    container.querySelector<HTMLSelectElement>("#translation-default-profile")!;
  const input = (name: string) =>
    container.querySelector<HTMLInputElement>(`input[name="${name}"]`)!;
  expect(select().value).toBe("");
  expect(container.querySelector("input[name='apiKey']")).toBeNull();
  await act(async () => button("添加远程 OCR").click());
  input("name").value = second.name;
  input("baseUrl").value = second.baseUrl;
  input("model").value = second.model;
  input("apiKey").value = inputProfile.apiKey;
  await act(async () => input("translationEnabled").click());
  expect(input("apiKey").type).toBe("password");

  await act(async () => button("测试模型").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("remote_ocr_settings", {
    change: { action: "test", profile: inputProfile },
  });
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "模型不支持图像输入",
  );
  failTest = false;
  await act(async () => button("测试模型").click());
  expect(container.textContent).toContain("模型正确识别了样图");
  expect(input("apiKey").value).toBe(inputProfile.apiKey);
  await act(async () => {
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(input("model"), "edited");
    input("model").dispatchEvent(new Event("input", { bubbles: true }));
  });
  expect(container.textContent).not.toContain("模型正确识别了样图");
  input("model").value = second.model;
  expect([...select().options].map((option) => option.value)).toEqual([
    "",
    "0",
  ]);

  await act(async () => button("保存远程 OCR").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("remote_ocr_settings", {
    change: {
      action: "save",
      profile: { ...inputProfile, translationEnabled: true },
    },
  });
  expect(container.querySelector("dialog")).toBeNull();
  await act(async () => button("编辑 备用服务").click());
  expect(input("baseUrl").value).toBe(second.baseUrl);
  expect(input("apiKey").value).toBe("");
  expect(input("translationEnabled").checked).toBe(true);
  await act(async () => button("取消").click());

  await act(async () => {
    select().value = "1";
    select().dispatchEvent(new Event("change", { bubbles: true }));
  });
  expect(desktop.invoke).not.toHaveBeenCalledWith("remote_ocr_settings", {
    change: {
      action: "setDefault",
      id: 1,
      baseUrl: second.baseUrl,
      model: second.model,
      version: second.version,
    },
  });
  await act(async () => button("应用默认 OCR").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("remote_ocr_settings", {
    change: {
      action: "setDefault",
      id: 1,
      baseUrl: second.baseUrl,
      model: second.model,
      version: second.version,
    },
  });
  expect(select().value).toBe("1");
  expect(select().selectedOptions[0].textContent).toContain(second.baseUrl);
  expect(select().selectedOptions[0].textContent).toContain(second.model);
  expect(
    [...translationSelect().options].map((option) => option.value),
  ).toEqual(["", "1"]);
  await act(async () => {
    translationSelect().value = "1";
    translationSelect().dispatchEvent(new Event("change", { bubbles: true }));
  });
  await act(async () => button("应用默认翻译").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("remote_ocr_settings", {
    change: {
      action: "setTranslationDefault",
      id: 1,
      baseUrl: second.baseUrl,
      model: second.model,
      version: second.version,
    },
  });
  expect(select().value).toBe("1");

  await act(async () => button("删除 备用服务").click());
  expect(container.querySelector("dialog")?.textContent).toContain(
    "默认识别将切回本地系统 OCR",
  );
  expect(container.querySelector("dialog")?.textContent).toContain(
    "默认翻译将切回本机优先",
  );
  await act(async () => button("取消").click());
  expect(desktop.invoke).not.toHaveBeenCalledWith("remote_ocr_settings", {
    change: { action: "remove", id: 1 },
  });
  await act(async () => button("删除 备用服务").click());
  await act(async () => button("确认删除").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("remote_ocr_settings", {
    change: { action: "remove", id: 1 },
  });
  expect(select().value).toBe("");
  expect(translationSelect().value).toBe("");
  expect(container.querySelector(".service-list")?.textContent).not.toContain(
    second.name,
  );
});

it("configures and clears an optional loopback translation model", async () => {
  let settings = { model: "", port: 11434, nativeAvailable: true };
  desktop.invoke.mockImplementation(
    async (
      command: string,
      args?: { change: { model: string; port: number } },
    ) => {
      if (command !== "translation_settings") return undefined;
      if (args?.change) settings = { ...settings, ...args.change };
      return settings;
    },
  );
  await act(async () => root.render(createElement(App)));
  expect(desktop.invoke).not.toHaveBeenCalledWith("translation_settings");
  await act(async () => button("远程服务").click());
  const model = container.querySelector<HTMLInputElement>(
    'input[name="localTranslationModel"]',
  )!;
  const port = container.querySelector<HTMLInputElement>(
    'input[name="localTranslationPort"]',
  )!;
  expect(port.value).toBe("11434");
  expect(container.textContent).toContain("当前系统支持苹果翻译");
  const edit = (element: HTMLInputElement, value: string) => {
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(element, value);
    element.dispatchEvent(new Event("input", { bubbles: true }));
  };
  await act(async () => {
    edit(model, " fixture-model ");
    edit(port, "8081");
  });
  await act(async () => button("保存本机翻译").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("translation_settings", {
    change: { model: "fixture-model", port: 8081 },
  });
  expect(model.value).toBe("fixture-model");
  await act(async () => edit(model, ""));
  await act(async () => button("保存本机翻译").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("translation_settings", {
    change: { model: "", port: 8081 },
  });
});

it("allows removal of an unreadable profile without enabling it for OCR", async () => {
  let defaultId: number | null = 0;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { change: { action: string } }) => {
      if (command !== "remote_ocr_settings") return undefined;
      if (args?.change.action === "setDefault") defaultId = null;
      return {
        defaultId,
        profiles:
          args?.change.action === "remove"
            ? []
            : [
                {
                  id: 0,
                  name: "无法读取的配置 (0)",
                  baseUrl: "",
                  model: "",
                  unreadable: true,
                },
              ],
      };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("远程服务").click());
  const defaultChoice = container.querySelector<HTMLSelectElement>(
    "#ocr-default-profile",
  )!;
  expect(defaultChoice.value).toBe("0");
  expect(defaultChoice.selectedOptions[0].disabled).toBe(true);
  await act(async () => {
    defaultChoice.value = "";
    defaultChoice.dispatchEvent(new Event("change", { bubbles: true }));
  });
  await act(async () => button("应用默认 OCR").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("remote_ocr_settings", {
    change: { action: "setDefault", id: null },
  });
  expect(defaultChoice.value).toBe("");
  expect(
    container.querySelector('[aria-label="编辑 无法读取的配置 (0)"]'),
  ).toBeNull();
  await act(async () => button("删除 无法读取的配置 (0)").click());
  await act(async () => button("确认删除").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("remote_ocr_settings", {
    change: { action: "remove", id: 0 },
  });
  expect(button("添加远程 OCR").disabled).toBe(false);
});

it("restores the OCR list from saved credentials after a settings read error", async () => {
  let failRecovery = true;
  let recovered = false;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { change: { action: string } }) => {
      if (command !== "remote_ocr_settings") return undefined;
      if (args?.change.action === "recover") {
        if (failRecovery) return Promise.reject("无法访问系统凭据存储。");
        recovered = true;
      }
      if (args?.change.action === "setDefault")
        return { defaultId: null, profiles: [] };
      if (recovered) return { defaultId: null, profiles: [] };
      return Promise.reject(
        "远程 OCR 配置列表需要恢复：发现未登记的系统凭据。",
      );
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("远程服务").click());
  expect(button("添加远程 OCR").disabled).toBe(true);

  await act(async () => button("从系统凭据恢复配置").click());
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "无法访问系统凭据存储",
  );
  await act(async () => button("切回本地 OCR").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("remote_ocr_settings", {
    change: { action: "setDefault", id: null },
  });
  expect(container.textContent).toContain("已更新默认 OCR。");
  failRecovery = false;
  await act(async () => button("从系统凭据恢复配置").click());
  expect(desktop.invoke).toHaveBeenCalledWith("remote_ocr_settings", {
    change: { action: "recover" },
  });
  expect(button("添加远程 OCR").disabled).toBe(false);
});

it("keeps settings enabled when recovery completes after a newer visit", async () => {
  const settings = { defaultId: null, profiles: [] };
  let failRead = true;
  let finish!: (value: typeof settings) => void;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { change: { action: string } }) => {
      if (command !== "remote_ocr_settings") return undefined;
      if (args?.change.action === "recover") {
        const result = await new Promise<typeof settings>((resolve) => {
          finish = resolve;
        });
        failRead = false;
        return result;
      }
      if (failRead) return Promise.reject("远程 OCR 配置列表需要恢复。");
      return settings;
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("远程服务").click());
  expect(
    Array.from(container.querySelectorAll("button")).some(
      ({ textContent }) => textContent === "切回本地 OCR",
    ),
  ).toBe(false);
  await act(async () => button("从系统凭据恢复配置").click());
  await act(async () => button("截图").click());
  await act(async () => button("远程服务").click());
  expect(button("添加远程 OCR").disabled).toBe(true);
  await act(async () => finish(settings));
  expect(button("添加远程 OCR").disabled).toBe(false);
});

it("waits for settings to refresh before enabling the default selector", async () => {
  const settings = { defaultId: null, profiles: [] };
  desktop.invoke.mockImplementation(async (command: string) =>
    command === "remote_ocr_settings" ? settings : undefined,
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("远程服务").click());
  const select = () =>
    container.querySelector<HTMLSelectElement>("#ocr-default-profile")!;
  expect(select().disabled).toBe(false);
  await act(async () => button("截图").click());

  let finish!: (value: typeof settings) => void;
  desktop.invoke.mockImplementation(async (command: string) => {
    if (command === "remote_ocr_settings")
      return new Promise<typeof settings>((resolve) => {
        finish = resolve;
      });
  });
  await act(async () => button("远程服务").click());
  expect(select().disabled).toBe(true);
  await act(async () => finish(settings));
  expect(select().disabled).toBe(false);
});

it("discards a completed model test after the form was replaced", async () => {
  const settings = { defaultId: null, profiles: [] };
  let finish!: () => void;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { change: { action: string } }) => {
      if (command !== "remote_ocr_settings") return undefined;
      if (args?.change.action === "test")
        await new Promise<void>((resolve) => {
          finish = resolve;
        });
      return settings;
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("远程服务").click());
  await act(async () => button("添加远程 OCR").click());
  for (const [name, value] of Object.entries({
    name: "草稿",
    baseUrl: "https://example.test/v1",
    model: "vision",
    apiKey: "fixture-key",
  })) {
    container.querySelector<HTMLInputElement>(`input[name="${name}"]`)!.value =
      value;
  }
  await act(async () => button("测试模型").click());
  expect(container.textContent).toContain("正在测试模型");
  const dialog = container.querySelector<HTMLDialogElement>("dialog[open]")!;
  await act(async () => button("关闭", dialog).click());
  expect(container.querySelector("dialog")).toBeNull();
  await act(async () => button("截图").click());
  await act(async () => button("远程服务").click());
  await act(async () => finish());
  await act(async () => button("添加远程 OCR").click());
  expect(
    container.querySelector<HTMLInputElement>('input[name="model"]')?.value,
  ).toBe("");
  expect(container.textContent).not.toContain("模型正确识别了样图");
});

describe("about and support", () => {
  it("shows the package version on both surfaces and opens only the logs command", async () => {
    desktop.invoke.mockResolvedValue(undefined);
    await act(async () => root.render(createElement(App)));
    expect(container.textContent).toContain(`本地优先 · ${APP_VERSION}`);
    await act(async () => button("关于").click());
    const about = button("打开日志目录").closest("section");
    expect(about?.querySelector("h2")?.textContent).toBe(
      `Pinora · ${APP_VERSION.includes("-") ? "技术预览 " : ""}${APP_VERSION}`,
    );
    await act(async () => button("打开日志目录").click());
    expect(desktop.invoke).toHaveBeenCalledWith("open_logs_directory");
  });

  it("retains access to the edited preview if background preparation fails", async () => {
    desktop.invoke.mockImplementation((command: string) =>
      command === "prepare_preview_replacement"
        ? Promise.reject(new Error("上一张截图暂存失败"))
        : Promise.resolve(),
    );
    await act(async () => root.render(createElement(App)));
    await act(async () =>
      events.listeners.get("pinora://preview-edited")?.({ payload: null }),
    );
    await act(async () => button("开始截图").click());
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "上一张截图暂存失败",
    );
    expect(button("打开截图操作栏").disabled).toBe(false);
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "capture_region",
      expect.anything(),
    );
  });

  it("saves a retained screenshot as PNG without opening the editor", async () => {
    desktop.invoke.mockImplementation((command: string) =>
      Promise.resolve(command === "save_preview" ? true : undefined),
    );
    await act(async () => root.render(createElement(App)));
    await act(async () =>
      events.listeners.get("pinora://preview-edited")?.({ payload: null }),
    );
    await act(async () => button("保存截图为 PNG").click());
    expect(desktop.invoke).toHaveBeenCalledWith("save_preview", {
      format: "png",
      timestamp: expect.stringMatching(/^\d{14}$/),
    });
    expect(desktop.invoke).not.toHaveBeenCalledWith("open_preview");
    expect(container.textContent).toContain("已保存截图。");
  });

  it("reports a logs-directory error and allows retry", async () => {
    desktop.invoke.mockImplementation((command: string) =>
      command === "open_logs_directory"
        ? Promise.reject(new Error("日志目录不可用"))
        : Promise.resolve(undefined),
    );
    await act(async () => root.render(createElement(App)));
    await act(async () => button("关于").click());
    await act(async () => button("打开日志目录").click());
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "日志目录不可用",
    );
    expect(button("打开日志目录").disabled).toBe(false);
  });

  it("disables native logs access in browser previews", async () => {
    desktop.isTauri.mockReturnValue(false);
    await act(async () => root.render(createElement(App)));
    await act(async () => button("关于").click());
    expect(button("打开日志目录").disabled).toBe(true);
  });
});

it("retries a failed automatic copy from the main window without loading the editor", async () => {
  desktop.invoke.mockResolvedValue(undefined);
  await act(async () => root.render(createElement(App)));
  await act(async () =>
    events.listeners.get("pinora://capture-copy-failed")?.({ payload: "8" }),
  );
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "截图已保留",
  );
  desktop.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "capture_region" ? null : undefined),
  );
  await act(async () => button("开始截图").click());
  await act(async () => button("重试复制截图").click());
  expect(desktop.invoke).toHaveBeenCalledWith("copy_preview", {
    copyRetryId: "8",
  });
  expect(desktop.invoke).not.toHaveBeenCalledWith("open_preview");
  expect(container.textContent).not.toContain("重试复制截图");
  expect(container.textContent).toContain("已复制图片");
});

it("clears a retry notice only when that capture is copied elsewhere", async () => {
  desktop.invoke.mockResolvedValue(undefined);
  await act(async () => root.render(createElement(App)));
  await act(async () =>
    events.listeners.get("pinora://capture-copy-failed")?.({ payload: "8" }),
  );
  await act(async () =>
    events.listeners.get("pinora://capture-copy-recovered")?.({ payload: "7" }),
  );
  expect(container.textContent).toContain("重试复制截图");
  await act(async () =>
    events.listeners.get("pinora://capture-copy-recovered")?.({ payload: "8" }),
  );
  expect(container.textContent).not.toContain("重试复制截图");
});

describe("capture preview", () => {
  it("keeps screenshot content and output controls out of the main menu", async () => {
    desktop.invoke.mockImplementation((command: string) =>
      Promise.resolve(command === "capture_region" ? true : undefined),
    );
    await act(async () => root.render(createElement(App)));
    expect(container.textContent).not.toContain("打开截图操作栏");
    await act(async () => button("开始截图").click());
    expect(container.querySelector("img")).toBeNull();
    expect(container.textContent).not.toContain("截图预览");
    expect(container.textContent).not.toContain("保存 PNG");
    expect(container.textContent).not.toContain("清除预览");
    await act(async () => button("打开截图操作栏").click());
    expect(desktop.invoke).toHaveBeenCalledWith("open_preview");
    await act(async () => button("从剪贴板贴图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("pin_clipboard");
  });

  it("opens history in one request so the native code can retain the selected entry before replacement", async () => {
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "prepare_preview_replacement")
        return Promise.resolve("7");
      if (command === "capture_region" || command === "recent_open")
        return Promise.resolve(capture);
      if (command === "recent_status")
        return Promise.resolve({
          entries: [{ id: "older", capturedAtMs: 1, width: 1, height: 1 }],
          limit: 10,
          directory: "/recent",
          pending: false,
          retryable: false,
          warning: null,
        });
      if (command === "recent_thumbnail") return Promise.resolve("thumbnail");
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("开始截图").click());
    await act(async () => button("近期图片").click());
    const recentOpen = [...container.querySelectorAll("button")].find(
      (item) => item.textContent === "打开截图",
    )!;
    await act(async () => recentOpen.click());
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "prepare_preview_replacement",
      {},
    );
    expect(desktop.invoke).toHaveBeenCalledWith("recent_open", { id: "older" });
    expect(container.querySelector("dialog")).toBeNull();
  });

  it("preserves shortcut drafts across sidebar pages and accepts saves from the result window", async () => {
    const settings = {
      shortcutEnabled: true,
      shortcut: "F1",
      pinShortcutEnabled: true,
      pinShortcut: "F3",
      defaultFormat: "png",
      alwaysOnTop: false,
      copyOnComplete: true,
      selectionBorderWidth: 2,
      selectionBorderColor: "#ffffff",
      pinBorder: defaultPinBorder,
      annotationDefaultMenu: "shape",
    };
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "get_settings")
        return Promise.resolve({
          settings,
          configError: null,
          shortcutError: null,
          warning: null,
          shortcutActive: true,
          pinShortcutActive: true,
          initializing: false,
          onTopActive: false,
        });
      if (command === "capture_region") return Promise.resolve(capture);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("快捷键设置").click());
    const pinToggle = container.querySelectorAll<HTMLInputElement>(
      'input[type="checkbox"]',
    )[5];
    await act(async () => pinToggle.click());
    await act(async () => button("截图与输出").click());
    await act(async () => button("快捷键设置").click());
    expect(
      container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')[5]
        .checked,
    ).toBe(false);
    await act(async () => button("关闭设置").click());
    await act(async () => button("开始截图").click());
    await act(async () => button("开始截图").click());
    expect(container.querySelector("dialog")).toBeNull();
    await act(async () => button("贴图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("pin_clipboard");
  });

  it("keeps native actions disabled in a browser", async () => {
    desktop.isTauri.mockReturnValue(false);
    await act(async () => root.render(createElement(App)));
    expect(button("开始截图").disabled).toBe(true);
    await act(async () => button("快捷键设置").click());
    expect(container.textContent).toContain("请在桌面应用中修改设置");
    expect(desktop.invoke).not.toHaveBeenCalled();
  });

  it("preserves the previous preview when region selection is cancelled", async () => {
    let first = true;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "capture_region") {
        const result = first ? capture : null;
        first = false;
        return Promise.resolve(result);
      }
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("开始截图").click());
    await act(async () => button("开始截图").click());
    expect(container.querySelector("img")).toBeNull();
    await act(async () => button("开始截图").click());
    expect(button("打开截图操作栏").disabled).toBe(false);
  });

  it("restores a hidden window when a tray capture is cancelled or fails", async () => {
    let fail = false;
    let first = true;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "capture_region" && first) {
        first = false;
        return Promise.resolve(capture);
      }
      if (command === "capture_region")
        return fail
          ? Promise.reject(new Error("capture failed"))
          : Promise.resolve(null);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("开始截图").click());
    const request = () =>
      events.listeners.get("pinora://capture")?.({
        payload: { kind: "region", restoreHidden: true },
      });
    await act(async () => request());
    expect(
      desktop.invoke.mock.calls.filter(([command]) => command === "hide_main"),
    ).toHaveLength(1);
    fail = true;
    await act(async () => request());
    expect(desktop.invoke).toHaveBeenCalledWith("external_capture_failed", {
      message: "Error: capture failed",
      restoreHidden: true,
    });
    expect(container.querySelector("img")).toBeNull();
  });

  it("uses the native preflight revision and coalesces duplicate shortcut requests", async () => {
    let finish: ((value: typeof capture) => void) | undefined;
    desktop.invoke.mockImplementation((command: string) =>
      command === "capture_region"
        ? new Promise((resolve) => {
            finish = resolve;
          })
        : Promise.resolve(),
    );
    await act(async () => root.render(createElement(App)));
    const request = () =>
      events.listeners.get("pinora://capture")?.({
        payload: {
          kind: "region",
          restoreHidden: true,
          previewRevision: "1",
        },
      });
    await act(async () => {
      request();
      request();
      request();
    });
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(1);
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "prepare_preview_replacement",
      expect.anything(),
    );
    expect(desktop.invoke).not.toHaveBeenCalledWith("hide_main");
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      previewRevision: "1",
      entry: "external",
      preflightMs: expect.any(Number),
    });
    await act(async () => finish?.(capture));
    expect(container.querySelector("img")).toBeNull();
  });

  it("reports tray startup failure and keeps a main-window exit action", async () => {
    desktop.invoke.mockImplementation((command: string) =>
      command === "runtime_status"
        ? Promise.resolve({ trayAvailable: false, trayError: "tray failed" })
        : Promise.resolve(),
    );
    await act(async () => root.render(createElement(App)));
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "tray failed",
    );
    await act(async () => button("退出").click());
    expect(desktop.invoke).toHaveBeenCalledWith("exit_app");
  });

  it("shows shortcut conflicts without claiming settings were saved", async () => {
    const settings = {
      shortcutEnabled: true,
      shortcut: "CommandOrControl+Shift+Digit9",
      defaultFormat: "png",
      alwaysOnTop: false,
      copyOnComplete: true,
      selectionBorderWidth: 2,
      selectionBorderColor: "#ffffff",
      pinBorder: defaultPinBorder,
      annotationDefaultMenu: "shape",
      pinShortcutEnabled: true,
      pinShortcut: "CommandOrControl+Shift+Digit0",
    };
    const status = {
      settings,
      configError: null,
      shortcutError: null,
      warning: null,
      shortcutActive: true,
      initializing: false,
      onTopActive: false,
    };
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "get_settings") return Promise.resolve(status);
      if (command === "save_settings")
        return Promise.resolve({
          ...status,
          shortcutError: "shortcut occupied",
        });
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("快捷键设置").click());
    await act(async () => button("保存设置").click());
    expect(container.textContent).toContain("shortcut occupied");
    expect(container.textContent).not.toContain("设置已保存。");
    expect(
      container.querySelector<HTMLInputElement>('input[maxlength="100"]')
        ?.value,
    ).toBe(settings.shortcut);
  });

  it("reports a startup shortcut conflict while keeping capture available", async () => {
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "get_settings")
        return Promise.resolve({
          settings: {
            shortcutEnabled: true,
            shortcut: "CommandOrControl+Shift+Digit9",
            defaultFormat: "png",
            alwaysOnTop: false,
            copyOnComplete: true,
            selectionBorderWidth: 2,
            selectionBorderColor: "#ffffff",
            pinBorder: defaultPinBorder,
            annotationDefaultMenu: "shape",
            pinShortcutEnabled: true,
            pinShortcut: "CommandOrControl+Shift+Digit0",
          },
          configError: null,
          shortcutError: "快捷键被占用",
          warning: null,
          shortcutActive: false,
          initializing: false,
          onTopActive: false,
        });
      if (command === "capture_region") return Promise.resolve(capture);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    expect(container.textContent).toContain("快捷键被占用");
    await act(async () => button("开始截图").click());
    expect(container.querySelector("img")).toBeNull();
  });

  it("retries saved F1/F3 registrations after a conflict is released", async () => {
    const settings = {
      shortcutEnabled: true,
      shortcut: "F1",
      pinShortcutEnabled: true,
      pinShortcut: "F3",
      defaultFormat: "png",
      alwaysOnTop: false,
      copyOnComplete: true,
      selectionBorderWidth: 2,
      selectionBorderColor: "#ffffff",
      pinBorder: defaultPinBorder,
      annotationDefaultMenu: "shape",
    };
    const status = {
      settings,
      defaults: settings,
      configError: null,
      shortcutError: "快捷键 F3 已被其他程序占用",
      shortcutActive: false,
      pinShortcutActive: false,
      initializing: false,
    };
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "get_settings") return Promise.resolve(status);
      if (command === "save_settings")
        return Promise.resolve({
          ...status,
          shortcutError: null,
          shortcutActive: true,
          pinShortcutActive: true,
        });
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("快捷键").click());
    expect(container.textContent).toContain("快捷键 F3 已被其他程序占用");
    expect(container.textContent).toContain("解除占用后再次保存即可重试");
    expect(container.textContent).toContain(
      "注册成功也不保证能收到被其他软件拦截的按键",
    );
    await act(async () => button("保存设置").click());
    expect(desktop.invoke).toHaveBeenCalledWith("save_settings", {
      requested: settings,
    });
    expect(container.textContent).toContain("截图快捷键已注册：F1");
    expect(container.textContent).toContain("贴图快捷键已注册：F3");
    expect(container.textContent).not.toContain("快捷键 F3 已被其他程序占用");
    expect(container.textContent).toContain("设置已保存。");
    const enabled = container.querySelector<HTMLInputElement>(
      'input[type="checkbox"]',
    )!;
    await act(async () => enabled.click());
    expect(container.textContent).toContain("截图快捷键已注册：F1");
    await act(async () => button("截图与输出").click());
    expect(container.textContent).not.toContain("截图快捷键已注册：F1");
    await act(async () => button("快捷键").click());
    expect(container.textContent).toContain("截图快捷键已注册：F1");
  });

  it("does not claim an old shortcut works when rollback is uncertain", async () => {
    const settings = {
      shortcutEnabled: true,
      shortcut: "CommandOrControl+Shift+Digit9",
      defaultFormat: "png",
      alwaysOnTop: false,
      copyOnComplete: true,
      selectionBorderWidth: 2,
      selectionBorderColor: "#ffffff",
      pinBorder: defaultPinBorder,
      annotationDefaultMenu: "shape",
      pinShortcutEnabled: true,
      pinShortcut: "CommandOrControl+Shift+Digit0",
    };
    const status = {
      settings,
      configError: null,
      shortcutError: null,
      warning: null,
      shortcutActive: true,
      initializing: false,
      onTopActive: false,
    };
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "get_settings") return Promise.resolve(status);
      if (command === "save_settings")
        return Promise.resolve({
          ...status,
          shortcutActive: false,
          shortcutError: "系统注册状态无法确认",
        });
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("快捷键设置").click());
    await act(async () => button("保存设置").click());
    expect(container.textContent).toContain("系统注册状态无法确认");
    expect(container.textContent).toContain("快捷键未注册");
    expect(container.textContent).not.toContain("快捷键已注册");
  });

  it("disables settings writes when the existing configuration cannot be read", async () => {
    desktop.invoke.mockImplementation((command: string) =>
      command === "get_settings"
        ? Promise.resolve({
            settings: {
              shortcutEnabled: true,
              shortcut: "CommandOrControl+Shift+Digit9",
              defaultFormat: "png",
              alwaysOnTop: false,
              copyOnComplete: true,
              selectionBorderWidth: 2,
              selectionBorderColor: "#ffffff",
              pinBorder: defaultPinBorder,
              annotationDefaultMenu: "shape",
              pinShortcutEnabled: true,
              pinShortcut: "CommandOrControl+Shift+Digit0",
            },
            configError: "unsupported version",
            shortcutError: null,
            warning: null,
            shortcutActive: false,
            initializing: false,
            onTopActive: false,
          })
        : Promise.resolve(),
    );
    await act(async () => root.render(createElement(App)));
    await act(async () => button("快捷键设置").click());
    expect(container.textContent).toContain("unsupported version");
    expect(button("保存设置").disabled).toBe(true);
    expect(
      desktop.invoke.mock.calls.some(
        ([command]) => command === "save_settings",
      ),
    ).toBe(false);
  });

  it("reloads a repaired startup configuration and replaces the placeholder draft", async () => {
    const settings = {
      shortcutEnabled: true,
      shortcut: "F1",
      defaultFormat: "png",
      alwaysOnTop: true,
      copyOnComplete: true,
      pinBorder: defaultPinBorder,
      pinShortcutEnabled: true,
      pinShortcut: "F2",
    };
    const broken = {
      settings: { ...settings, shortcut: "CommandOrControl+Shift+Digit9" },
      configError: "配置损坏",
      canReloadConfig: true,
      shortcutError: null,
      warning: null,
      shortcutActive: false,
      pinShortcutActive: false,
      initializing: false,
      onTopActive: false,
    };
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "get_settings") return Promise.resolve(broken);
      if (command === "reload_settings")
        return Promise.resolve({
          ...broken,
          settings,
          configError: null,
          canReloadConfig: false,
          shortcutActive: true,
        });
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("快捷键设置").click());
    expect(button("保存设置").disabled).toBe(true);
    await act(async () => button("修复文件后重新读取设置").click());
    expect(container.textContent).toContain("设置已重新读取");
    expect(
      [...container.querySelectorAll("input")].some(
        (item) => item.value === "F1",
      ),
    ).toBe(true);
    expect(desktop.invoke).toHaveBeenCalledWith("reload_settings");
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "save_settings",
      expect.anything(),
    );
  });

  it.each(["jpeg", "webp"])("persists %s", async (defaultFormat) => {
    const initial = {
      shortcutEnabled: true,
      shortcut: "CommandOrControl+Shift+Digit9",
      defaultFormat: "png",
      alwaysOnTop: false,
      copyOnComplete: true,
      selectionBorderWidth: 2,
      selectionBorderColor: "#ffffff",
      pinBorder: defaultPinBorder,
      annotationDefaultMenu: "shape",
      pinShortcutEnabled: true,
      pinShortcut: "CommandOrControl+Shift+Digit0",
    };
    const status = {
      settings: initial,
      configError: null,
      shortcutError: null,
      warning: null,
      shortcutActive: true,
      initializing: false,
      onTopActive: false,
    };
    desktop.invoke.mockImplementation(
      (command: string, args?: { requested: typeof initial }) => {
        if (command === "get_settings") return Promise.resolve(status);
        if (command === "save_settings")
          return Promise.resolve({
            ...status,
            settings: args?.requested,
            shortcutActive: false,
          });
        if (command === "capture_region") return Promise.resolve(capture);
        return Promise.resolve();
      },
    );
    await act(async () => root.render(createElement(App)));
    await act(async () => button("快捷键设置").click());
    const toggle = container.querySelector<HTMLInputElement>(
      'input[type="checkbox"]',
    )!;
    await act(async () => toggle.click());
    const format = [...container.querySelectorAll("select")].find(
      (element) => element.value === "png",
    )!;
    await act(async () => {
      format.value = defaultFormat;
      format.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await act(async () => button("保存设置").click());
    expect(desktop.invoke).toHaveBeenCalledWith("save_settings", {
      requested: { ...initial, shortcutEnabled: false, defaultFormat },
    });
    expect(container.textContent).toContain("设置已保存。");
    await act(async () => button("开始截图").click());
    await act(async () => button("截图与输出").click());
    expect(
      [...container.querySelectorAll("select")].find(
        (element) => element.value === defaultFormat,
      ),
    ).toBeDefined();
  });

  it("offers only region capture without requiring display discovery", async () => {
    desktop.invoke.mockImplementation((command: string) =>
      command === "capture_region"
        ? Promise.reject(new Error("permission denied"))
        : Promise.resolve(),
    );
    await act(async () => root.render(createElement(App)));
    expect(button("开始截图").disabled).toBe(false);
    expect(container.textContent).not.toContain("截取整个桌面");
    await act(async () => button("开始截图").click());
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "permission denied",
    );
    expect(button("开始截图").disabled).toBe(false);
    expect(
      desktop.invoke.mock.calls.some(
        ([command]) => command === "list_displays",
      ),
    ).toBe(false);
  });
});

it("saves JPEG quality and restores its default without changing the output format", async () => {
  const defaults = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    jpegQuality: 90,
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: defaultPinBorder,
    annotationDefaultMenu: "shape",
  };
  const current = { ...defaults, defaultFormat: "jpeg" };
  desktop.invoke.mockImplementation(
    (command: string, args?: { requested: typeof defaults }) => {
      if (command === "get_settings" || command === "save_settings")
        return Promise.resolve({
          settings: args?.requested ?? current,
          defaults,
          configError: null,
          initializing: false,
        });
      return Promise.resolve();
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());

  const input = container.querySelector<HTMLInputElement>(
    'input[type="range"]',
  )!;
  expect([input.min, input.max, input.value]).toEqual(["1", "100", "90"]);
  expect(input.closest("label")?.textContent).toContain("默认 90");
  const setInputValue = Object.getOwnPropertyDescriptor(
    HTMLInputElement.prototype,
    "value",
  )!.set!;
  await act(async () => {
    setInputValue.call(input, "42");
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...current, jpegQuality: 42 },
  });

  const reset = container.querySelector<HTMLButtonElement>(
    'button[aria-label="恢复 JPG 画质默认设置"]',
  )!;
  await act(async () => reset.click());
  expect(input.value).toBe("90");
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: current,
  });
});

it("previews and saves a whole-pixel export corner radius and restores the square default", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) saved = args.requested;
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults: legacy,
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const radius = container.querySelector<HTMLInputElement>(
    "#output-corner-radius",
  )!;
  const sample = container.querySelector<HTMLElement>(".output-corner-sample")!;
  const sampleShape = sample.querySelector("span")!;
  const format = [...container.querySelectorAll("select")].find((select) =>
    select.closest("label")?.textContent?.includes("默认保存格式"),
  )!;
  const inputRadius = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(radius, value);
      radius.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect([radius.value, radius.min, radius.max, radius.step]).toEqual([
    "0",
    "0",
    "8192",
    "1",
  ]);
  expect(sample.dataset.format).toBe("png");
  expect(parseInt(sampleShape.style.borderRadius, 10)).toBe(0);
  await save();
  expect(saved).not.toHaveProperty("outputCornerRadius");

  desktop.invoke.mockClear();
  for (const invalid of ["", "1.5", "8193"]) {
    await inputRadius(invalid);
    await save();
    expect(radius.value).toBe(invalid);
    expect(radius.getAttribute("aria-invalid")).toBe("true");
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "0 到 8192",
    );
  }
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "save_settings",
    expect.anything(),
  );
  await inputRadius("12");
  expect(sampleShape.style.borderRadius).toBe("12px");
  expect(radius.getAttribute("aria-invalid")).toBe("false");

  await act(async () => {
    format.value = "jpeg";
    format.dispatchEvent(new Event("change", { bubbles: true }));
  });
  expect(sample.dataset.format).toBe("jpeg");
  expect(sampleShape.style.borderRadius).toBe("12px");
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, defaultFormat: "jpeg", outputCornerRadius: 12 },
  });

  await act(async () => button("恢复导出圆角默认设置").click());
  expect(radius.value).toBe("0");
  expect(parseInt(sampleShape.style.borderRadius, 10)).toBe(0);
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, defaultFormat: "jpeg", outputCornerRadius: 0 },
  });
  await inputRadius("24");
  await act(async () => button("恢复本页默认设置").click());
  expect(radius.value).toBe("0");
  expect(sample.dataset.format).toBe("png");
  await save();
  expect(saved.outputCornerRadius).toBe(0);
});

it("saves and resets the file export border independently from the corner radius", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    outputCornerRadius: 12,
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) saved = args.requested;
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults: { ...legacy, outputCornerRadius: 0 },
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const width = container.querySelector<HTMLInputElement>(
    "#output-border-width",
  )!;
  const color = container.querySelector<HTMLInputElement>(
    "#output-border-color",
  )!;
  const radius = container.querySelector<HTMLInputElement>(
    "#output-corner-radius",
  )!;
  const ring = container.querySelector<HTMLElement>(
    ".output-corner-sample > span",
  )!;
  const image = ring.querySelector("span")!;
  const change = (input: HTMLInputElement, value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(input, value);
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect([width.value, width.min, width.max, width.step]).toEqual([
    "0",
    "0",
    "1024",
    "1",
  ]);
  expect(color.value).toBe("#ffffff");
  await save();
  expect(saved).not.toHaveProperty("outputBorder");

  await change(color, "#112233");
  await save();
  expect(saved.outputBorder).toEqual({ width: 0, color: "#112233" });

  desktop.invoke.mockClear();
  for (const invalid of ["", "1.5", "1025"]) {
    await change(width, invalid);
    await save();
    expect(width.value).toBe(invalid);
    expect(width.getAttribute("aria-invalid")).toBe("true");
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "0 到 1024",
    );
  }
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "save_settings",
    expect.anything(),
  );
  expect(saved.outputBorder?.width).toBe(0);

  await change(width, "8");
  expect(ring.style.borderWidth).toBe("6px");
  expect(ring.style.borderColor).toBe("rgb(17, 34, 51)");
  expect(ring.style.borderRadius).toBe("18px");
  expect(image.style.borderRadius).toBe("12px");
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, outputBorder: { width: 8, color: "#112233" } },
  });

  await act(async () => button("恢复导出圆角默认设置").click());
  expect([radius.value, width.value, color.value]).toEqual([
    "0",
    "8",
    "#112233",
  ]);
  expect(parseInt(ring.style.borderRadius, 10)).toBe(0);
  await change(radius, "12");
  await act(async () => button("恢复导出边框默认设置").click());
  expect([radius.value, width.value, color.value]).toEqual([
    "12",
    "0",
    "#ffffff",
  ]);
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, outputBorder: { width: 0, color: "#ffffff" } },
  });

  await change(width, "9");
  await change(color, "#225544");
  await act(async () => button("恢复本页默认设置").click());
  expect([radius.value, width.value, color.value]).toEqual([
    "0",
    "0",
    "#ffffff",
  ]);
  await save();
  expect(saved.outputBorder).toEqual({ width: 0, color: "#ffffff" });
});

it("validates and saves the export shadow separately from the border and corners", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "webp",
    outputCornerRadius: 9,
    outputBorder: { width: 5, color: "#c0d0e0" },
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) saved = args.requested;
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults: legacy,
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const width = container.querySelector<HTMLInputElement>(
    "#output-shadow-width",
  )!;
  const color = container.querySelector<HTMLInputElement>(
    "#output-shadow-color",
  )!;
  const opacity = container.querySelector<HTMLInputElement>(
    "#output-shadow-opacity",
  )!;
  const sample = container.querySelector<HTMLElement>(".output-corner-sample")!;
  const ring = sample.querySelector("span")!;
  const change = (input: HTMLInputElement, value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(input, value);
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect([width.value, color.value, opacity.value]).toEqual([
    "0",
    "#000000",
    "50",
  ]);
  expect([width.min, width.max, width.step]).toEqual(["0", "1024", "1"]);
  expect([opacity.min, opacity.max, opacity.step]).toEqual(["0", "100", "1"]);
  expect(ring.style.boxShadow).toBe("");
  await save();
  expect(saved).not.toHaveProperty("outputShadow");

  await change(color, "#224466");
  await change(opacity, "65");
  await save();
  expect(saved.outputShadow).toEqual({
    width: 0,
    color: "#224466",
    opacity: 65,
  });
  expect(ring.style.boxShadow).toBe("");

  desktop.invoke.mockClear();
  await change(width, "1.5");
  await save();
  expect(width.value).toBe("1.5");
  expect(width.getAttribute("aria-invalid")).toBe("true");
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "0 到 1024",
  );
  await change(width, "14");
  await change(opacity, "");
  await save();
  expect(opacity.value).toBe("");
  expect(opacity.getAttribute("aria-invalid")).toBe("true");
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "0 到 100",
  );
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "save_settings",
    expect.anything(),
  );

  await change(opacity, "65");
  expect(sample.dataset.format).toBe("webp");
  expect(sample.style.padding).toBe("10px");
  expect(ring.style.boxShadow).toContain("0 0 10px");
  expect(ring.style.borderRadius).toBe("14px");
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: {
      ...legacy,
      outputShadow: { width: 14, color: "#224466", opacity: 65 },
    },
  });

  await change(opacity, "0");
  expect(width.value).toBe("14");
  expect(parseInt(sample.style.padding, 10)).toBe(0);
  expect(ring.style.boxShadow).toBe("");
  await save();
  expect(saved.outputShadow).toEqual({
    width: 14,
    color: "#224466",
    opacity: 0,
  });
  await act(async () => button("恢复导出阴影默认设置").click());
  expect([width.value, color.value, opacity.value]).toEqual([
    "0",
    "#000000",
    "50",
  ]);
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: {
      ...legacy,
      outputShadow: { width: 0, color: "#000000", opacity: 50 },
    },
  });

  await change(width, "14");
  await act(async () => button("恢复本页默认设置").click());
  expect([width.value, color.value, opacity.value]).toEqual([
    "0",
    "#000000",
    "50",
  ]);
  await save();
  expect(saved.outputShadow).toEqual({
    width: 0,
    color: "#000000",
    opacity: 50,
  });
});

it("composites the sample on a chosen export background and disables it without changing the other styles", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "webp",
    outputCornerRadius: 9,
    outputBorder: { width: 5, color: "#c0d0e0" },
    outputShadow: { width: 6, color: "#000000", opacity: 50 },
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) saved = args.requested;
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults: legacy,
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const enabled = container.querySelector<HTMLInputElement>(
    "#export-background-enabled",
  )!;
  const color = container.querySelector<HTMLInputElement>(
    "#export-background-color",
  )!;
  const sample = container.querySelector<HTMLElement>(".output-corner-sample")!;
  const ring = sample.querySelector("span")!;
  const toggle = () => act(async () => enabled.click());
  const choose = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(color, value);
      color.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect(enabled.checked).toBe(false);
  expect(color.disabled).toBe(true);
  expect(sample.style.backgroundColor).toBe("");
  await save();
  expect(saved).not.toHaveProperty("exportBackgroundColor");

  await toggle();
  expect(color.disabled).toBe(false);
  expect(color.value).toBe("#ffffff");
  await choose("#224466");
  expect(sample.style.backgroundColor).toBe("rgb(34, 68, 102)");
  expect(ring.style.borderRadius).toBe("14px");
  expect(ring.style.borderWidth).toBe("5px");
  expect(ring.style.boxShadow).toContain("0 0 6px");
  expect(saved).not.toHaveProperty("exportBackgroundColor");
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, exportBackgroundColor: "#224466" },
  });

  await toggle();
  expect(color.disabled).toBe(true);
  expect(sample.style.backgroundColor).toBe("");
  expect(saved.exportBackgroundColor).toBe("#224466");
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, exportBackgroundColor: "" },
  });

  await toggle();
  await act(async () => button("恢复导出背景默认设置").click());
  expect(enabled.checked).toBe(false);
  await toggle();
  await act(async () => button("恢复本页默认设置").click());
  expect(enabled.checked).toBe(false);
  await save();
  expect(saved.exportBackgroundColor).toBe("");
});

it("preserves a quick save directory, reports native validation, and restores the default", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  const customDirectory = "/tmp/示例 项目/截图 ";
  const repairedDirectory = "C:\\示例 项目\\截图";
  let saved = legacy;
  let needsReload = false;
  const status = () => ({
    settings: saved,
    defaults: legacy,
    configError: needsReload ? "配置损坏" : null,
    canReloadConfig: needsReload,
    initializing: false,
  });
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "get_settings") return status();
      if (command === "save_settings") {
        if (args?.requested.quickSaveDirectory === "relative/截图")
          throw new Error("快速保存目录必须为绝对路径。");
        saved = args!.requested;
        return status();
      }
      if (command === "reload_settings") {
        saved = { ...saved, quickSaveDirectory: repairedDirectory };
        needsReload = false;
        return status();
      }
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const path = container.querySelector<HTMLInputElement>(
    "#quick-save-directory",
  )!;
  const inputPath = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(path, value);
      path.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect(path.value).toBe("");
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: legacy,
  });
  expect(saved).not.toHaveProperty("quickSaveDirectory");

  await inputPath("relative/截图");
  await save();
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "快速保存目录必须为绝对路径。",
  );
  expect(path.value).toBe("relative/截图");
  expect(saved).not.toHaveProperty("quickSaveDirectory");

  await inputPath(customDirectory);
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, quickSaveDirectory: customDirectory },
  });
  expect(path.value).toBe(customDirectory);

  needsReload = true;
  await act(async () =>
    events.listeners.get("pinora://settings-changed")?.({ payload: null }),
  );
  await act(async () => button("修复文件后重新读取设置").click());
  expect(path.value).toBe(repairedDirectory);
  await act(async () => button("恢复快速保存目录默认设置").click());
  expect(path.value).toBe("");
  expect(saved.quickSaveDirectory).toBe(repairedDirectory);
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, quickSaveDirectory: "" },
  });

  await inputPath(customDirectory);
  await act(async () => button("恢复本页默认设置").click());
  expect(path.value).toBe("");
});

it("saves an exact quick save path template independently of the fixed directory", async () => {
  const fixedDirectory = "/tmp/示例 固定";
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    quickSaveDirectory: fixedDirectory,
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  const defaults = { ...legacy, quickSaveDirectory: "" };
  const valid = "%PINORA_DIR%/${REGION}/示例 截图_$$和%%";
  const invalid = "${}";
  let saved = legacy;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) {
        if (args.requested.quickSaveDirectoryPattern === invalid)
          throw new Error("快速保存路径模板语法无效。");
        saved = args.requested;
      }
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults,
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const pattern = container.querySelector<HTMLInputElement>(
    "#quick-save-directory-pattern",
  )!;
  const fixed = container.querySelector<HTMLInputElement>(
    "#quick-save-directory",
  )!;
  const inputPattern = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(pattern, value);
      pattern.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect(pattern.value).toBe("");
  expect(pattern.placeholder).toBe("截图归档");
  expect(pattern.labels?.[0].textContent).toBe("快速保存路径模板");
  const hint = container.querySelector(
    `#${pattern.getAttribute("aria-describedby")}`,
  )?.textContent;
  expect(hint).toContain("系统下载目录");
  expect(hint).toContain("目标文件夹须已存在");
  expect(hint).toContain("模板优先于固定目录");
  expect(hint).toContain("留空使用固定目录");
  expect(
    container.querySelector("#quick-save-directory-hint")?.textContent,
  ).toContain("目录和路径模板都留空时，使用「下载/Pinora」");
  for (const syntax of ["%VAR%", "$VAR", "${VAR}", "%%", "$$"]) {
    expect(hint).toContain(syntax);
  }
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: legacy,
  });
  expect(saved).not.toHaveProperty("quickSaveDirectoryPattern");

  await inputPattern(valid);
  expect(saved).not.toHaveProperty("quickSaveDirectoryPattern");
  await save();
  expect(saved).toEqual({ ...legacy, quickSaveDirectoryPattern: valid });
  expect(pattern.value).toBe(valid);
  expect(fixed.value).toBe(fixedDirectory);

  await inputPattern(invalid);
  await save();
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "快速保存路径模板语法无效。",
  );
  expect(pattern.value).toBe(invalid);
  expect(saved.quickSaveDirectoryPattern).toBe(valid);
  await act(async () => button("恢复快速保存路径默认模板").click());
  expect(pattern.value).toBe("");
  expect(fixed.value).toBe(fixedDirectory);
  await save();
  expect(saved).toEqual({ ...legacy, quickSaveDirectoryPattern: "" });

  await inputPattern(valid);
  await act(async () => button("恢复本页默认设置").click());
  expect(pattern.value).toBe("");
  expect(fixed.value).toBe("");
  await save();
  expect(saved.quickSaveDirectoryPattern).toBe("");
  expect(saved.quickSaveDirectory).toBe("");
});

it("saves the exact filename template and clears a rejected draft through either reset", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "webp",
    quickSaveDirectory: "/tmp/示例 项目",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  const valid = "截图_$$和日期_$yyyy-MM-dd$_$seq$";
  const invalid = "截图_$unknown$";
  let saved = legacy;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) {
        if (args.requested.outputNameTemplate === invalid)
          throw new Error("图片文件名模板含有未知变量。");
        saved = args.requested;
      }
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults: legacy,
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const template = container.querySelector<HTMLInputElement>(
    "#output-name-template",
  )!;
  const inputTemplate = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(template, value);
      template.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect(template.value).toBe("");
  expect(template.placeholder).toBe("Pinora_$yyyyMMddhhmmss$");
  expect(template.labels?.[0].textContent).toBe("图片文件名模板");
  expect(template.getAttribute("aria-describedby")).toBe(
    "output-name-template-hint",
  );
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: legacy,
  });
  expect(saved).not.toHaveProperty("outputNameTemplate");

  await inputTemplate(valid);
  expect(saved).not.toHaveProperty("outputNameTemplate");
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, outputNameTemplate: valid },
  });
  expect(template.value).toBe(valid);

  await inputTemplate(invalid);
  await save();
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "图片文件名模板含有未知变量。",
  );
  expect(template.value).toBe(invalid);
  expect(saved.outputNameTemplate).toBe(valid);
  await act(async () => button("恢复图片文件名默认模板").click());
  expect(template.value).toBe("");
  expect(saved.outputNameTemplate).toBe(valid);
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, outputNameTemplate: "" },
  });

  await inputTemplate(valid);
  await act(async () => button("恢复本页默认设置").click());
  expect(template.value).toBe("");
  await save();
  expect(saved.outputNameTemplate).toBe("");
});

it("saves the picker HEX case and restores uppercase per setting or page", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  const defaults = { ...legacy, pickerLowercaseHex: false };
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) saved = args.requested;
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults,
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const select =
    container.querySelector<HTMLSelectElement>("#picker-hex-case")!;
  const chooseLowercase = () =>
    act(async () => {
      select.value = "lowercase";
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());

  expect(select.value).toBe("uppercase");
  await save();
  expect(saved).not.toHaveProperty("pickerLowercaseHex");
  await chooseLowercase();
  expect(saved.pickerLowercaseHex).toBeUndefined();
  await save();
  expect(saved.pickerLowercaseHex).toBe(true);

  await act(async () => button("恢复取色 HEX 大小写默认设置").click());
  expect(select.value).toBe("uppercase");
  expect(saved.pickerLowercaseHex).toBe(true);
  await save();
  expect(saved.pickerLowercaseHex).toBe(false);

  await chooseLowercase();
  await save();
  await act(async () => button("恢复本页默认设置").click());
  expect(select.value).toBe("uppercase");
  await save();
  expect(saved.pickerLowercaseHex).toBe(false);
});

it("saves screenshot magnifier defaults and restores the group or page", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  const defaults = {
    ...legacy,
    magnifierPreferences: DEFAULT_MAGNIFIER_PREFERENCES,
  };
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) saved = args.requested;
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults,
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const group = container.querySelector(
    '[role="group"][aria-labelledby="magnifier-preferences-heading"]',
  )!;
  const control = <T extends HTMLInputElement | HTMLSelectElement>(
    title: string,
    element: "input" | "select",
  ) =>
    [...group.querySelectorAll("label")]
      .find((label) => label.textContent?.startsWith(title))
      ?.querySelector<T>(element);
  const select = (title: string) => control<HTMLSelectElement>(title, "select");
  const checkbox = (title: string) =>
    control<HTMLInputElement>(title, "input")!;
  const choose = (title: string, value: string) =>
    act(async () => {
      const field = select(title)!;
      field.value = value;
      field.dispatchEvent(new Event("change", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());

  expect(select("默认显示放大镜")?.value).toBe("manual");
  expect(select("放大镜网格")?.value).toBe("9");
  expect(select("放大镜大小")?.value).toBe("standard");
  expect(select("每格显示像素")).toBeUndefined();
  expect(select("中心标记")?.value).toBe("outline");
  expect(select("放大镜用法提示")?.value).toBe("automatic");
  expect(checkbox("显示网格线").checked).toBe(false);
  expect(checkbox("显示屏幕坐标").checked).toBe(false);
  await save();
  expect(saved).not.toHaveProperty("magnifierPreferences");

  await choose("默认显示放大镜", "automatic");
  await choose("放大镜网格", "15");
  await choose("放大镜大小", "custom");
  expect(select("每格显示像素")?.value).toBe("9");
  await choose("每格显示像素", "18");
  await choose("中心标记", "crosshair");
  await choose("放大镜用法提示", "hide");
  await act(async () => checkbox("显示网格线").click());
  await act(async () => checkbox("显示屏幕坐标").click());
  expect(saved).not.toHaveProperty("magnifierPreferences");
  await save();
  expect(saved.magnifierPreferences).toEqual({
    visibility: "automatic",
    gridSize: 15,
    size: "custom",
    pixelScale: 18,
    marker: "crosshair",
    gridLines: true,
    showCoordinates: true,
    usageTips: "hide",
  });

  await act(async () => button("恢复截图放大镜默认设置").click());
  expect(saved.magnifierPreferences?.visibility).toBe("automatic");
  expect(select("每格显示像素")).toBeUndefined();
  await save();
  expect(saved.magnifierPreferences).toEqual(DEFAULT_MAGNIFIER_PREFERENCES);

  await choose("默认显示放大镜", "disabled");
  await save();
  expect(saved.magnifierPreferences?.visibility).toBe("disabled");
  await act(async () => button("恢复本页默认设置").click());
  await save();
  expect(saved.magnifierPreferences).toEqual(DEFAULT_MAGNIFIER_PREFERENCES);
});

it("defaults copied file paths to text and restores the saved preference through reload and reset", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  let needsReload = false;
  const status = () => ({
    settings: saved,
    defaults: legacy,
    configError: needsReload ? "配置损坏" : null,
    canReloadConfig: needsReload,
    initializing: false,
  });
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "get_settings") return status();
      if (command === "save_settings" && args) {
        saved = args.requested;
        return status();
      }
      if (command === "reload_settings") {
        needsReload = false;
        return status();
      }
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const checkbox = container.querySelector<HTMLInputElement>(
    "#paste-file-paths-as-text",
  )!;
  const toggle = () => act(async () => checkbox.click());
  const save = () => act(async () => button("保存设置").click());
  expect(checkbox.checked).toBe(true);
  expect(checkbox.labels?.[0].textContent).toBe("文件路径贴为文字");
  const hint = container.querySelector(
    `#${checkbox.getAttribute("aria-describedby")}`,
  )?.textContent;
  expect(hint).toContain(
    "PNG、JPEG、BMP、ICO、TGA、TIFF 和 GIF 文件首次贴出图片",
  );
  expect(hint).toContain("多帧 GIF 可播放");
  expect(hint).toContain("同一次复制的图片文件再次贴出时会显示完整路径");
  expect(hint).toContain("非图片文件直接贴出完整路径");
  await save();
  expect(saved).not.toHaveProperty("pasteFilePathsAsText");

  await toggle();
  expect(checkbox.checked).toBe(false);
  expect(saved).not.toHaveProperty("pasteFilePathsAsText");
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, pasteFilePathsAsText: false },
  });

  await toggle();
  expect(checkbox.checked).toBe(true);
  needsReload = true;
  await act(async () =>
    events.listeners.get("pinora://settings-changed")?.({ payload: null }),
  );
  await act(async () => button("修复文件后重新读取设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("reload_settings");
  expect(checkbox.checked).toBe(false);
  await act(async () => button("恢复文件路径贴为文字默认设置").click());
  expect(checkbox.checked).toBe(true);
  expect(saved.pasteFilePathsAsText).toBe(false);
  await save();
  expect(saved.pasteFilePathsAsText).toBe(true);

  await toggle();
  await act(async () => button("恢复本页默认设置").click());
  expect(checkbox.checked).toBe(true);
  await save();
  expect(saved.pasteFilePathsAsText).toBe(true);
});

it("saves the pin thumbnail size in logical pixels and restores its default", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    pinBackground: "checkerboard-dark",
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) saved = args.requested;
      if (command === "get_settings" || command === "save_settings")
        return {
          settings: saved,
          defaults: legacy,
          configError: null,
          initializing: false,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const size = container.querySelector<HTMLInputElement>(
    "#pin-thumbnail-size",
  )!;
  const choose = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(size, value);
      size.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect([size.value, size.min, size.max, size.step]).toEqual([
    "160",
    "32",
    "1024",
    "1",
  ]);
  await save();
  expect(saved).not.toHaveProperty("pinThumbnailSize");

  desktop.invoke.mockClear();
  for (const invalid of ["", "31", "32.5", "1025"]) {
    await choose(invalid);
    await save();
    expect(size.value).toBe(invalid);
    expect(size.getAttribute("aria-invalid")).toBe("true");
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "32 到 1024",
    );
  }
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "save_settings",
    expect.anything(),
  );
  for (const limit of [32, 1024]) {
    await choose(String(limit));
    expect(size.getAttribute("aria-invalid")).toBe("false");
    await save();
    expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
      requested: { ...legacy, pinThumbnailSize: limit },
    });
    expect(size.value).toBe(String(limit));
  }

  await act(async () => button("恢复贴图缩略尺寸默认设置").click());
  expect(size.value).toBe("160");
  expect(saved.pinThumbnailSize).toBe(1024);
  await save();
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...legacy, pinThumbnailSize: 160 },
  });
  await choose("500");
  await act(async () => button("恢复本页默认设置").click());
  expect(size.value).toBe("160");
  await save();
  expect(saved.pinThumbnailSize).toBe(160);
});

it("validates, reloads and restores the recoverable closed pin limit", async () => {
  const legacy: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  let saved = legacy;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "save_settings" && args) saved = args.requested;
      if (
        ["get_settings", "save_settings", "reload_settings"].includes(command)
      )
        return {
          settings: saved,
          defaults: legacy,
          configError: null,
          initializing: false,
          canReloadConfig: true,
        };
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const limit = container.querySelector<HTMLInputElement>(
    "#recoverable-closed-pins",
  )!;
  const choose = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(limit, value);
      limit.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const save = () => act(async () => button("保存设置").click());
  expect(limit.labels?.[0].textContent).toBe("可恢复的关闭贴图数量");
  expect([limit.value, limit.min, limit.max, limit.step]).toEqual([
    "1",
    "0",
    "10",
    "1",
  ]);
  const hint = container.querySelector(
    `#${limit.getAttribute("aria-describedby")}`,
  )?.textContent;
  expect(hint).toContain("设为 0 会关闭恢复功能");
  expect(hint).toContain("最早关闭的贴图");
  await save();
  expect(saved).not.toHaveProperty("recoverableClosedPins");

  desktop.invoke.mockClear();
  for (const invalid of ["", "-1", "1.5", "11"]) {
    await choose(invalid);
    await save();
    expect(limit.value).toBe(invalid);
    expect(limit.getAttribute("aria-invalid")).toBe("true");
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "0 到 10 的整数",
    );
  }
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "save_settings",
    expect.anything(),
  );

  for (const count of [0, 10]) {
    await choose(String(count));
    expect(limit.getAttribute("aria-invalid")).toBe("false");
    await save();
    expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
      requested: { ...legacy, recoverableClosedPins: count },
    });
    expect(limit.value).toBe(String(count));
  }
  await choose("3");
  await act(async () => button("修复文件后重新读取设置").click());
  expect(limit.value).toBe("10");
  await act(async () => button("恢复可恢复的关闭贴图数量默认设置").click());
  expect(limit.value).toBe("1");
  expect(saved.recoverableClosedPins).toBe(10);
  await save();
  expect(saved.recoverableClosedPins).toBe(1);

  await choose("6");
  await act(async () => button("恢复本页默认设置").click());
  expect(limit.value).toBe("1");
  await save();
  expect(saved.recoverableClosedPins).toBe(1);
});

it("saves, reloads and resets the default background for new pins", async () => {
  const initial: EditableSettings = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    stepAutoText: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: { ...defaultPinBorder, lineStyle: "solid" },
    annotationDefaultMenu: "shape",
  };
  const defaults = { ...initial, pinBackground: "transparent" };
  const repaired = {
    ...initial,
    defaultFormat: "webp",
    pinBackground: "checkerboard-light",
  };
  const status = {
    settings: initial,
    defaults,
    configError: null,
    initializing: false,
  };
  let needsReload = false;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { requested: EditableSettings }) => {
      if (command === "get_settings")
        return needsReload
          ? { ...status, configError: "配置损坏", canReloadConfig: true }
          : status;
      if (command === "save_settings")
        return { ...status, settings: args?.requested };
      if (command === "reload_settings") {
        needsReload = false;
        return { ...status, settings: repaired };
      }
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const select = container.querySelector<HTMLSelectElement>(
    'select[aria-label="新贴图默认背景"]',
  )!;
  const choose = (value: PinBackground) =>
    act(async () => {
      select.value = value;
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
  expect(select.value).toBe("transparent");
  await choose("checkerboard-dark");
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "save_settings",
    expect.anything(),
  );
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...initial, pinBackground: "checkerboard-dark" },
  });

  needsReload = true;
  await act(async () =>
    events.listeners.get("pinora://settings-changed")?.({ payload: null }),
  );
  expect(select.value).toBe("checkerboard-dark");
  await act(async () => button("修复文件后重新读取设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("reload_settings");
  expect(select.value).toBe("checkerboard-light");
  await act(async () => button("恢复新贴图背景默认设置").click());
  expect(select.value).toBe("transparent");
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: { ...repaired, pinBackground: "transparent" },
  });
  await choose("checkerboard-light");
  await act(async () => button("恢复本页默认设置").click());
  expect(select.value).toBe("transparent");
});

it("saves the complete-copy opt-out and restores its default without discarding other settings", async () => {
  const defaults = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#ffffff",
    pinBorder: defaultPinBorder,
    annotationDefaultMenu: "shape",
  };
  desktop.invoke.mockImplementation(
    (command: string, args?: { requested: typeof defaults }) => {
      if (command === "get_settings" || command === "save_settings")
        return Promise.resolve({
          settings: args?.requested ?? defaults,
          defaults,
          configError: null,
          initializing: false,
        });
      return Promise.resolve();
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const checkbox = [
    ...container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]'),
  ].find((input) =>
    input.parentElement?.textContent?.includes("完成截图时复制到剪贴板"),
  )!;
  expect(checkbox.checked).toBe(true);
  await act(async () => checkbox.click());
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenCalledWith("save_settings", {
    requested: { ...defaults, copyOnComplete: false },
  });
  await act(async () => button("恢复完成截图复制默认设置").click());
  expect(checkbox.checked).toBe(true);
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: defaults,
  });
});

it("restores backend defaults per field or page without saving unrelated drafts", async () => {
  const defaults = {
    shortcutEnabled: true,
    shortcut: "CommandOrControl+Shift+Digit9",
    pinShortcutEnabled: true,
    pinShortcut: "CommandOrControl+Shift+Digit0",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#286447",
    toolbarAlignment: "right",
    pinBorder: defaultPinBorder,
    annotationDefaultMenu: "shape",
  };
  const settings = {
    ...defaults,
    shortcut: "F1",
    defaultFormat: "jpeg",
    alwaysOnTop: true,
    copyOnComplete: false,
    selectionBorderWidth: 8,
    selectionBorderColor: "#ff0000",
    pinBorder: defaultPinBorder,
    annotationDefaultMenu: "text",
  };
  desktop.invoke.mockImplementation(
    (command: string, args?: { requested: typeof settings }) => {
      if (command === "get_settings" || command === "save_settings")
        return Promise.resolve({
          settings: args?.requested ?? settings,
          defaults,
          configError: null,
          initializing: false,
        });
      return Promise.resolve();
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const annotationMenu = [...container.querySelectorAll("select")].find(
    (select) =>
      select.parentElement?.textContent?.includes("默认展开的标注菜单"),
  )!;
  const alignment = [...container.querySelectorAll("select")].find((select) =>
    select.labels?.[0]?.textContent?.includes("操作栏对齐"),
  )!;
  expect(alignment.value).toBe("right");
  expect(annotationMenu.value).toBe("text");
  await act(async () => {
    annotationMenu.value = "step";
    annotationMenu.dispatchEvent(new Event("change", { bubbles: true }));
    alignment.value = "left";
    alignment.dispatchEvent(new Event("change", { bubbles: true }));
  });
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenCalledWith("save_settings", {
    requested: {
      ...settings,
      annotationDefaultMenu: "step",
      toolbarAlignment: "left",
    },
  });
  desktop.invoke.mockClear();
  await act(async () => button("恢复边框颜色默认设置").click());
  expect(
    [...container.querySelectorAll("label")]
      .find((label) => label.textContent?.includes("截图边框颜色"))
      ?.querySelector("input")?.value,
  ).toBe("#286447");
  expect(
    [...container.querySelectorAll("label")]
      .find((label) => label.textContent?.includes("截图边框粗细"))
      ?.querySelector("input")?.value,
  ).toBe("8");
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "save_settings",
    expect.anything(),
  );
  await act(async () => button("恢复本页默认设置").click());
  expect(annotationMenu.value).toBe("shape");
  expect(alignment.value).toBe("right");
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenCalledWith("save_settings", {
    requested: { ...defaults, shortcut: "F1" },
  });
  await act(async () => button("快捷键设置").click());
  await act(async () => button("恢复截图快捷键默认设置").click());
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: defaults,
  });
});

it("defaults step descriptions to enabled and saves or restores the setting", async () => {
  const settings = {
    shortcutEnabled: true,
    shortcut: "CommandOrControl+Shift+Digit9",
    pinShortcutEnabled: true,
    pinShortcut: "CommandOrControl+Shift+Digit0",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    selectionBorderWidth: 2,
    selectionBorderColor: "#286447",
    pinBorder: defaultPinBorder,
    annotationDefaultMenu: "shape",
  };
  desktop.invoke.mockImplementation(
    (command: string, args?: { requested: typeof settings }) => {
      if (command === "get_settings" || command === "save_settings")
        return Promise.resolve({
          settings: args?.requested ?? settings,
          defaults: { ...settings, stepAutoText: true },
          configError: null,
          initializing: false,
        });
      return Promise.resolve();
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());
  const toggle = Array.from(
    container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]'),
  ).find((input) => input.parentElement?.textContent === "添加步骤后输入说明")!;
  expect(toggle.checked).toBe(true);
  await act(async () => toggle.click());
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenCalledWith("save_settings", {
    requested: expect.objectContaining({ stepAutoText: false }),
  });
  expect(toggle.checked).toBe(false);
  await act(async () => button("恢复步骤说明默认设置").click());
  expect(toggle.checked).toBe(true);
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: expect.objectContaining({ stepAutoText: true }),
  });
});

it("saves and restores pin border controls independently of the selection border", async () => {
  const defaults = {
    shortcutEnabled: true,
    shortcut: "F1",
    pinShortcutEnabled: true,
    pinShortcut: "F2",
    defaultFormat: "png",
    alwaysOnTop: false,
    copyOnComplete: true,
    selectionBorderWidth: 6,
    selectionBorderColor: "#112233",
    pinBorder: defaultPinBorder,
    annotationDefaultMenu: "shape",
  };
  desktop.invoke.mockImplementation(
    (command: string, args?: { requested: typeof defaults }) => {
      if (command === "get_settings" || command === "save_settings")
        return Promise.resolve({
          settings: args?.requested ?? defaults,
          defaults,
          configError: null,
          initializing: false,
        });
      return Promise.resolve();
    },
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("截图与输出").click());

  const label = (text: string) =>
    [...container.querySelectorAll("label")].find((item) =>
      item.textContent?.includes(text),
    )!;
  const width = label("贴图边框宽度").querySelector("input")!;
  const color = label("贴图边框颜色").querySelector("input")!;
  const lineStyle = label("贴图边框线型").querySelector("select")!;
  expect([width.value, color.value, lineStyle.value]).toEqual([
    "1",
    "#286447",
    "solid",
  ]);

  const setInputValue = Object.getOwnPropertyDescriptor(
    HTMLInputElement.prototype,
    "value",
  )!.set!;
  await act(async () => {
    setInputValue.call(width, "4");
    width.dispatchEvent(new Event("input", { bubbles: true }));
    setInputValue.call(color, "#abcdef");
    color.dispatchEvent(new Event("input", { bubbles: true }));
    lineStyle.value = "dashed";
    lineStyle.dispatchEvent(new Event("change", { bubbles: true }));
  });
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: {
      ...defaults,
      pinBorder: { width: 4, color: "#abcdef", lineStyle: "dashed" },
    },
  });

  await act(async () => button("恢复贴图边框默认设置").click());
  await act(async () => button("保存设置").click());
  expect(desktop.invoke).toHaveBeenLastCalledWith("save_settings", {
    requested: defaults,
  });
});

it("shows busy feedback during preview checking and blocks duplicate or conflicting actions", async () => {
  let now = 100;
  const clock = vi.spyOn(performance, "now").mockImplementation(() => now);
  let checked: ((revision: string) => void) | undefined;
  let captured: ((value: boolean) => void) | undefined;
  desktop.invoke.mockImplementation((command: string) => {
    if (command === "prepare_preview_replacement")
      return new Promise((resolve) => {
        checked = resolve;
      });
    if (command === "capture_region")
      return new Promise((resolve) => {
        captured = resolve;
      });
    return Promise.resolve();
  });
  try {
    await act(async () => root.render(createElement(App)));
    const start = button("开始截图");
    const clipboard = button("从剪贴板贴图");
    await act(async () => {
      start.click();
      start.click();
      clipboard.click();
    });
    expect(button("处理中…").disabled).toBe(true);
    expect(clipboard.disabled).toBe(true);
    expect(container.querySelector(".toolbar")?.getAttribute("aria-busy")).toBe(
      "true",
    );
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "prepare_preview_replacement",
      ),
    ).toHaveLength(1);
    expect(desktop.invoke).toHaveBeenCalledWith("prepare_preview_replacement", {
      entry: "button",
    });
    expect(desktop.invoke).not.toHaveBeenCalledWith("pin_clipboard");
    now = 175.3;
    await act(async () => checked?.("7"));
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      previewRevision: "7",
      entry: "button",
      preflightMs: 75,
    });
    expect(button("处理中…").disabled).toBe(true);
    await act(async () => captured?.(true));
    expect(button("开始截图").disabled).toBe(false);
  } finally {
    clock.mockRestore();
  }
});

it("restores controls after a failed preview check and permits a retry", async () => {
  let rejectCheck: ((reason: Error) => void) | undefined;
  desktop.invoke.mockImplementation((command: string) => {
    if (command === "prepare_preview_replacement")
      return new Promise((_, reject) => {
        rejectCheck = reject;
      });
    return Promise.resolve();
  });
  await act(async () => root.render(createElement(App)));
  await act(async () => button("开始截图").click());
  expect(button("处理中…").disabled).toBe(true);
  await act(async () => rejectCheck?.(new Error("preview check failed")));
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "preview check failed",
  );
  expect(button("开始截图").disabled).toBe(false);
  expect(
    desktop.invoke.mock.calls.some(([command]) => command === "capture_region"),
  ).toBe(false);
  desktop.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "prepare_preview_replacement" ? "8" : null),
  );
  await act(async () => button("开始截图").click());
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(desktop.invoke).toHaveBeenCalledWith(
    "capture_region",
    expect.objectContaining({ previewRevision: "8", entry: "button" }),
  );
});

describe("delayed capture", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "performance"] });
    desktop.invoke.mockImplementation((command: string) =>
      Promise.resolve(command === "prepare_preview_replacement" ? "7" : null),
    );
  });

  afterEach(() => vi.useRealTimers());

  async function startDelay() {
    await act(async () => root.render(createElement(App)));
    await act(async () => {
      const select = container.querySelector<HTMLSelectElement>(
        '[aria-labelledby="capture-heading"] select',
      )!;
      select.value = "3";
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await act(async () => button("开始截图").click());
  }

  async function openCustomCapture(delay: string) {
    await act(async () => button("自定义截图").click());
    const dialog = container.querySelector<HTMLDialogElement>("dialog[open]")!;
    expect(dialog.querySelector("h2")?.textContent).toBe("自定义截图");
    for (const [key, value] of Object.entries({
      x: "-35",
      y: "-20",
      width: "100",
      height: "60",
      delay,
    }))
      dialog.querySelector<HTMLInputElement>(`input[name="${key}"]`)!.value =
        value;
    return dialog;
  }

  it("keeps invalid custom geometry editable and closes an immediate request before authorized capture", async () => {
    await act(async () => root.render(createElement(App)));
    const standardDelay = container.querySelector<HTMLSelectElement>(
      '[aria-labelledby="capture-heading"] select',
    )!;
    await act(async () => {
      standardDelay.value = "10";
      standardDelay.dispatchEvent(new Event("change", { bubbles: true }));
    });
    const dialog = await openCustomCapture("0");
    const width = dialog.querySelector<HTMLInputElement>(
      'input[name="width"]',
    )!;
    width.value = "4294967296";
    await act(async () => button("开始自定义截图").click());
    expect(dialog.open).toBe(true);
    expect(dialog.querySelector('[role="alert"]')?.textContent).toContain(
      "正整数宽高",
    );
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "prepare_preview_replacement",
      expect.anything(),
    );
    let authorize!: (revision: string) => void;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "prepare_preview_replacement")
        return new Promise((done) => {
          authorize = done;
        });
      if (command === "capture_region")
        expect(container.querySelector("dialog[open]")).toBeNull();
      return Promise.resolve(null);
    });
    width.value = "100";
    await act(async () => button("开始自定义截图").click());
    expect(container.querySelector("dialog")).toBeNull();
    await act(async () => authorize("12"));
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      previewRevision: "12",
      entry: "button",
      preflightMs: expect.any(Number),
      initialRegion: { x: -35, y: -20, width: 100, height: 60 },
    });
    expect(standardDelay.value).toBe("10");
  });

  it("cancels a one-shot delay before preflight and starts a fractional retry at its deadline", async () => {
    await act(async () => root.render(createElement(App)));
    await openCustomCapture("1.5");
    await act(async () => button("开始自定义截图").click());
    expect(container.textContent).toContain("2 秒后开始截图");
    await act(async () => button("取消延时截图").click());
    await act(async () => vi.advanceTimersByTimeAsync(2000));
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "prepare_preview_replacement",
      expect.anything(),
    );
    await openCustomCapture("1.5");
    await act(async () => button("开始自定义截图").click());
    await act(async () => vi.advanceTimersByTimeAsync(1499));
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "prepare_preview_replacement",
      expect.anything(),
    );
    await act(async () => vi.advanceTimersByTimeAsync(1));
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      previewRevision: "7",
      entry: "button",
      preflightMs: expect.any(Number),
      initialRegion: { x: -35, y: -20, width: 100, height: 60 },
    });
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(1);
  });

  it("dismisses an open custom draft for an external capture without sending its geometry", async () => {
    await act(async () => root.render(createElement(App)));
    await openCustomCapture("10");
    await act(async () =>
      events.listeners.get("pinora://capture")?.({
        payload: { kind: "region", previewRevision: "8" },
      }),
    );
    expect(container.querySelector("dialog")).toBeNull();
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      previewRevision: "8",
      entry: "external",
      preflightMs: expect.any(Number),
    });
  });

  it("updates the countdown and performs preflight only at the deadline", async () => {
    await startDelay();
    const status = container.querySelector('[role="status"]');
    expect(status?.textContent).toBe("3 秒后开始截图");
    expect(button("等待截图…").disabled).toBe(true);
    await act(async () => vi.advanceTimersByTimeAsync(2000));
    expect(status?.textContent).toBe("1 秒后开始截图");
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "prepare_preview_replacement",
      expect.anything(),
    );
    await act(async () => vi.advanceTimersByTimeAsync(1000));
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      previewRevision: "7",
      entry: "button",
      preflightMs: expect.any(Number),
    });
    expect(button("开始截图").disabled).toBe(false);
    expect(container.textContent).not.toContain("取消延时截图");
  });

  it("cancels the countdown and lets the global shortcut run immediately", async () => {
    await startDelay();
    await act(async () => button("取消延时截图").click());
    await act(async () => vi.advanceTimersByTimeAsync(3000));
    const commands = desktop.invoke.mock.calls.map(([command]) => command);
    expect(commands).not.toContain("prepare_preview_replacement");
    expect(commands).not.toContain("capture_region");

    await act(async () => button("开始截图").click());
    await act(async () =>
      events.listeners.get("pinora://capture")?.({
        payload: { kind: "region", previewRevision: "8" },
      }),
    );
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      previewRevision: "8",
      entry: "external",
      preflightMs: expect.any(Number),
    });
    await act(async () => vi.advanceTimersByTimeAsync(3000));
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(1);
  });

  it("clears the pending capture when the main view unmounts", async () => {
    await startDelay();
    await act(async () => root.render(null));
    await act(async () => vi.advanceTimersByTimeAsync(3000));
    expect(desktop.invoke.mock.calls.map(([command]) => command)).not.toContain(
      "prepare_preview_replacement",
    );
  });
});

it("creates an editable transparent whiteboard with explicit dimensions", async () => {
  desktop.invoke.mockResolvedValue(undefined);
  await act(async () => root.render(createElement(App)));
  await act(async () => button("新建白板").click());
  const dialog = container.querySelector<HTMLDialogElement>("dialog[open]")!;
  dialog.querySelector<HTMLInputElement>('input[name="width"]')!.value = "640";
  dialog.querySelector<HTMLSelectElement>('select[name="background"]')!.value =
    "transparent";
  await act(async () => button("创建并编辑").click());
  expect(desktop.invoke).toHaveBeenCalledWith("open_whiteboard", {
    width: 640,
    height: 600,
    transparent: true,
  });
  expect(container.querySelector("dialog")).toBeNull();
  expect(button("打开截图操作栏").disabled).toBe(false);
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "capture_region",
    expect.anything(),
  );
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "copy_preview",
    expect.anything(),
  );
});

it("opens the native image picker and recovers pins without the tray", async () => {
  desktop.invoke.mockImplementation((command: string) =>
    Promise.resolve(command === "restore_pins" ? 2 : undefined),
  );
  await act(async () => root.render(createElement(App)));
  await act(async () => button("从图片文件贴图").click());
  expect(desktop.invoke).toHaveBeenCalledWith("pin_image_file");
  await act(async () => button("恢复贴图").click());
  expect(desktop.invoke).toHaveBeenCalledWith("restore_pins");
  expect(desktop.invoke).not.toHaveBeenCalledWith("restore_pins", {
    recentlyClosed: true,
  });
  expect(container.textContent).toContain("已恢复 2 张贴图。");
});

it("lists, creates and explicitly switches pin groups using the native selection", async () => {
  let snapshot: PinGroups = {
    currentId: 0,
    groups: [{ id: 0, title: "默认分组" }],
  };
  desktop.invoke.mockImplementation(
    async (command: string, args?: { request: PinGroupRequest }) => {
      const request = args?.request;
      if (command !== "pin_groups" || !request) return;
      if (request.action === "create") {
        const group = { id: snapshot.groups.length, title: request.title };
        snapshot = { ...snapshot, groups: [...snapshot.groups, group] };
      } else if (request.action === "switch")
        snapshot = { ...snapshot, currentId: request.id };
      return snapshot;
    },
  );
  await act(async () => root.render(createElement(App)));
  const region = container.querySelector(
    'section[aria-labelledby="pin-groups-heading"]',
  )!;
  const titleInput = region.querySelector<HTMLInputElement>("input")!;
  const name = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(titleInput, value);
      titleInput.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const create = () => act(async () => button("创建分组", region).click());
  const current = () =>
    region.querySelector('[aria-pressed="true"]')?.textContent;
  expect(current()).toBe("默认分组");
  expect(titleInput.maxLength).toBe(40);
  for (const invalid of ["  ", "📌".repeat(20) + "X"]) {
    await name(invalid);
    expect(button("创建分组", region).disabled).toBe(true);
    await create();
  }
  await name("  项目 A  ");
  await create();
  expect(titleInput.value).toBe("");
  expect(current()).toBe("默认分组");
  await name("项目 B");
  await create();
  expect(current()).toBe("默认分组");
  await act(async () => button("项目 B", region).click());
  expect(current()).toBe("项目 B");
  await act(async () => button("项目 A", region).click());
  expect(current()).toBe("项目 A");
  await act(async () => button("默认分组", region).click());
  expect(current()).toBe("默认分组");
  expect(
    desktop.invoke.mock.calls.filter(([command]) => command === "pin_groups"),
  ).toEqual([
    ["pin_groups", { request: { action: "list" } }],
    ["pin_groups", { request: { action: "create", title: "项目 A" } }],
    ["pin_groups", { request: { action: "create", title: "项目 B" } }],
    ["pin_groups", { request: { action: "switch", id: 2 } }],
    ["pin_groups", { request: { action: "switch", id: 1 } }],
    ["pin_groups", { request: { action: "switch", id: 0 } }],
  ]);
});

it("refreshes the canonical tray selection, ignoring a superseded initial group list", async () => {
  const groups = [
    { id: 0, title: "默认分组" },
    { id: 1, title: "工作" },
  ];
  let resolveInitial!: (snapshot: PinGroups) => void;
  const initial = new Promise<PinGroups>((resolve) => {
    resolveInitial = resolve;
  });
  let reads = 0;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { request: PinGroupRequest }) => {
      if (command !== "pin_groups" || args?.request.action !== "list") return;
      expect(events.targets.get("pinora://pin-groups-changed")).toBe("main");
      if (++reads === 1) return initial;
      if (reads === 2) return { currentId: 1, groups };
      throw "暂时无法读取分组。";
    },
  );
  await act(async () => root.render(createElement(App)));
  const refresh = events.listeners.get("pinora://pin-groups-changed")!;
  const panel = container.querySelector(
    'section[aria-labelledby="pin-groups-heading"]',
  )!;
  const active = () =>
    panel.querySelector('[aria-pressed="true"]')?.textContent;
  expect(reads).toBe(1);
  await act(async () => refresh({ payload: null }));
  expect(active()).toBe("工作");
  await act(async () => resolveInitial({ currentId: 0, groups }));
  expect(active()).toBe("工作");
  await act(async () => refresh({ payload: null }));
  expect(reads).toBe(3);
  expect(active()).toBe("工作");
  expect(panel.querySelector('[role="alert"]')?.textContent).toBe(
    "暂时无法读取分组。",
  );
  await act(async () => root.render(null));
  expect(events.listeners.has("pinora://pin-groups-changed")).toBe(false);
  await act(async () => refresh({ payload: null }));
  expect(reads).toBe(3);
});

it("coalesces tray refreshes during a group mutation and discards its superseded background list", async () => {
  const groups = [
    { id: 0, title: "默认分组" },
    { id: 1, title: "工作" },
    { id: 2, title: "个人" },
  ];
  let resolveOldList!: (snapshot: PinGroups) => void;
  const oldList = new Promise<PinGroups>((resolve) => {
    resolveOldList = resolve;
  });
  let resolveSwitch!: (snapshot: PinGroups) => void;
  const switchResult = new Promise<PinGroups>((resolve) => {
    resolveSwitch = resolve;
  });
  let reads = 0;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { request: PinGroupRequest }) => {
      if (command !== "pin_groups") return;
      if (args?.request.action === "list") {
        if (++reads === 1) return { currentId: 0, groups };
        if (reads === 2) return oldList;
        return { currentId: 2, groups };
      }
      if (args?.request.action === "switch") return switchResult;
    },
  );
  await act(async () => root.render(createElement(App)));
  const refresh = events.listeners.get("pinora://pin-groups-changed")!;
  const panel = container.querySelector(
    'section[aria-labelledby="pin-groups-heading"]',
  )!;
  const active = () =>
    panel.querySelector('[aria-pressed="true"]')?.textContent;
  await act(async () => refresh({ payload: null }));
  await act(async () => button("工作", panel).click());
  await act(async () => {
    refresh({ payload: null });
    refresh({ payload: null });
    refresh({ payload: null });
  });
  expect(reads).toBe(2);
  expect(active()).toBe("默认分组");
  await act(async () => resolveSwitch({ currentId: 1, groups }));
  expect(reads).toBe(3);
  expect(active()).toBe("个人");
  await act(async () => resolveOldList({ currentId: 0, groups }));
  expect(active()).toBe("个人");
  expect(
    desktop.invoke.mock.calls.filter(([command]) => command === "pin_groups"),
  ).toEqual([
    ["pin_groups", { request: { action: "list" } }],
    ["pin_groups", { request: { action: "list" } }],
    ["pin_groups", { request: { action: "switch", id: 1 } }],
    ["pin_groups", { request: { action: "list" } }],
  ]);
});

it("keeps the current pin group during a failed or pending switch and permits retry", async () => {
  const initial: PinGroups = {
    currentId: 0,
    groups: [
      { id: 0, title: "默认分组" },
      { id: 1, title: "工作" },
      { id: 2, title: "个人" },
    ],
  };
  let failSwitch!: (error: string) => void;
  const pendingSwitch = new Promise<PinGroups>((_, reject) => {
    failSwitch = reject;
  });
  let listCount = 0;
  let switchCount = 0;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { request: PinGroupRequest }) => {
      const request = args?.request;
      if (command !== "pin_groups" || !request) return;
      if (request.action === "list") {
        if (++listCount === 1) throw new Error("暂时无法读取分组");
        return initial;
      }
      if (request.action === "switch") {
        if (++switchCount === 1) return pendingSwitch;
        return { ...initial, currentId: request.id };
      }
    },
  );
  await act(async () => root.render(createElement(App)));
  const region = container.querySelector(
    'section[aria-labelledby="pin-groups-heading"]',
  )!;
  expect(region.querySelector('[role="alert"]')?.textContent).toContain(
    "暂时无法读取分组",
  );
  await act(async () => button("重新读取分组", region).click());
  const current = () =>
    region.querySelector('[aria-pressed="true"]')?.textContent;
  await act(async () => button("工作", region).click());
  expect(current()).toBe("默认分组");
  expect(region.getAttribute("aria-busy")).toBe("true");
  await act(async () => button("个人", region).click());
  expect(switchCount).toBe(1);
  await act(async () => failSwitch("无法切换贴图分组，请重试。"));
  expect(current()).toBe("默认分组");
  expect(region.querySelector('[role="alert"]')?.textContent).toBe(
    "无法切换贴图分组，请重试。",
  );
  await act(async () => button("工作", region).click());
  expect(current()).toBe("工作");
  expect(region.querySelector('[role="alert"]')).toBeNull();
  expect(switchCount).toBe(2);
});

it("manages an independent pin group without changing the active group", async () => {
  let snapshot: PinGroups = {
    currentId: 10,
    groups: [
      { id: 0, title: "默认分组" },
      { id: 10, title: "工作" },
      { id: 42, title: "个人" },
      { id: 55, title: "归档" },
    ],
  };
  let deleteAllowed = false;
  desktop.invoke.mockImplementation(
    async (command: string, args?: { request: PinGroupRequest }) => {
      const request = args?.request;
      if (command !== "pin_groups" || !request) return;
      switch (request.action) {
        case "rename":
          if (request.title === "工作") throw "已存在同名分组。";
          snapshot = {
            ...snapshot,
            groups: snapshot.groups.map((group) =>
              group.id === request.id
                ? { ...group, title: request.title }
                : group,
            ),
          };
          break;
        case "reorder":
          snapshot = {
            ...snapshot,
            groups: request.ids.map((id) =>
              snapshot.groups.find((group) => group.id === id)!,
            ),
          };
          break;
        case "delete":
          if (!deleteAllowed) throw "分组内仍有贴图。";
          snapshot = {
            ...snapshot,
            groups: snapshot.groups.filter(({ id }) => id !== request.id),
          };
          break;
      }
      return snapshot;
    },
  );
  await act(async () => root.render(createElement(App)));
  const panel = container.querySelector(
    'section[aria-labelledby="pin-groups-heading"]',
  )!;
  await act(async () => button("管理分组", panel).click());
  const dialog = panel.querySelector("dialog[open]")!;
  const target = dialog.querySelector("select")!;
  const title = dialog.querySelector("input")!;
  const select = (id: number) =>
    act(async () => {
      target.value = String(id);
      target.dispatchEvent(new Event("change", { bubbles: true }));
    });
  const amend = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(title, value);
      title.dispatchEvent(new Event("input", { bubbles: true }));
    });
  const press = (name: string) => act(async () => button(name, dialog).click());
  const active = () =>
    panel.querySelector('[aria-pressed="true"]')?.textContent;
  const order = () => Array.from(target.options, ({ value }) => Number(value));
  const error = () => dialog.querySelector('[role="alert"]')?.textContent;

  expect(target.value).toBe("10");
  expect(button("删除分组", dialog).disabled).toBe(true);
  await select(0);
  expect(button("删除分组", dialog).disabled).toBe(true);
  expect(button("上移分组", dialog).disabled).toBe(true);
  expect(button("下移分组", dialog).disabled).toBe(false);
  await select(55);
  expect(button("下移分组", dialog).disabled).toBe(true);
  await select(42);
  expect(active()).toBe("工作");
  expect(title.value).toBe("个人");
  expect(title.maxLength).toBe(40);
  await amend("📌".repeat(21));
  expect(button("保存分组名称", dialog).disabled).toBe(true);
  await amend(" 工作 ");
  await press("保存分组名称");
  expect(error()).toBe("已存在同名分组。");
  expect(title.value).toBe(" 工作 ");
  expect(target.selectedOptions[0].textContent).toBe("个人");

  await amend("  个人项目  ");
  await press("保存分组名称");
  expect(title.value).toBe("个人项目");
  expect(target.selectedOptions[0].textContent).toBe("个人项目");
  expect(error()).toBeUndefined();
  await press("上移分组");
  expect(order()).toEqual([0, 42, 10, 55]);
  expect(target.value).toBe("42");
  await press("下移分组");
  expect(order()).toEqual([0, 10, 42, 55]);
  expect(active()).toBe("工作");

  await press("删除分组");
  expect(error()).toBe("分组内仍有贴图。");
  expect(order()).toEqual([0, 10, 42, 55]);
  expect(target.value).toBe("42");
  deleteAllowed = true;
  await press("删除分组");
  expect(order()).toEqual([0, 10, 55]);
  expect(active()).toBe("工作");
  expect(target.value).toBe("10");
  expect(error()).toBeUndefined();
  await press("关闭分组管理");
  expect(panel.querySelector("dialog")).toBeNull();
  expect(
    desktop.invoke.mock.calls.filter(([command]) => command === "pin_groups"),
  ).toEqual([
    ["pin_groups", { request: { action: "list" } }],
    ["pin_groups", { request: { action: "rename", id: 42, title: "工作" } }],
    [
      "pin_groups",
      { request: { action: "rename", id: 42, title: "个人项目" } },
    ],
    ["pin_groups", { request: { action: "reorder", ids: [0, 42, 10, 55] } }],
    ["pin_groups", { request: { action: "reorder", ids: [0, 10, 42, 55] } }],
    ["pin_groups", { request: { action: "delete", id: 42 } }],
    ["pin_groups", { request: { action: "delete", id: 42 } }],
  ]);
});

it.each([
  [1, "已恢复最近关闭的贴图。"],
  [0, "没有最近关闭的贴图可恢复。"],
])(
  "reports %i recovered pins from the recently closed action",
  async (count, message) => {
    desktop.invoke.mockImplementation((command: string) =>
      Promise.resolve(command === "restore_pins" ? count : undefined),
    );
    await act(async () => root.render(createElement(App)));
    await act(async () => button("恢复最近关闭的贴图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("restore_pins", {
      recentlyClosed: true,
    });
    expect(desktop.invoke).not.toHaveBeenCalledWith("restore_pins");
    expect(container.textContent).toContain(message);
  },
);

it("restores off-screen pins separately and reports the native result", async () => {
  const restore = vi
    .fn<() => Promise<number>>()
    .mockResolvedValueOnce(0)
    .mockResolvedValueOnce(3)
    .mockRejectedValueOnce("无法读取显示器布局。");
  desktop.invoke.mockImplementation(async (command: string) => {
    if (command === "restore_pins") return restore();
  });
  await act(async () => root.render(createElement(App)));
  const recover = () => act(async () => button("恢复离屏贴图").click());
  await recover();
  expect(container.textContent).toContain("没有离屏贴图可恢复。");

  await recover();
  expect(container.textContent).toContain("已恢复 3 张离屏贴图。");

  await recover();
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "无法读取显示器布局。",
  );
  expect(container.textContent).not.toContain("已恢复 3 张离屏贴图。");
  expect(button("恢复离屏贴图").disabled).toBe(false);
  expect(
    desktop.invoke.mock.calls.filter(([command]) => command === "restore_pins"),
  ).toEqual([
    ["restore_pins", { offScreen: true }],
    ["restore_pins", { offScreen: true }],
    ["restore_pins", { offScreen: true }],
  ]);
});

it("restores temporarily hidden pins separately and lets the user retry after failure", async () => {
  const restore = vi
    .fn<() => Promise<number>>()
    .mockRejectedValueOnce("未能恢复临时隐藏的贴图。")
    .mockResolvedValueOnce(2)
    .mockResolvedValueOnce(0);
  desktop.invoke.mockImplementation(async (command: string) => {
    if (command === "restore_pins") return restore();
  });
  await act(async () => root.render(createElement(App)));
  const restoreButton = button("显示临时隐藏贴图");
  const click = () => act(async () => restoreButton.click());

  await click();
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "未能恢复临时隐藏的贴图。",
  );
  expect(restoreButton.disabled).toBe(false);
  await click();
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(container.textContent).toContain("已恢复 2 张临时隐藏的贴图。");
  await click();
  expect(container.textContent).toContain("当前分组没有临时隐藏的贴图。");
  expect(
    desktop.invoke.mock.calls.filter(([command]) => command === "restore_pins"),
  ).toEqual(Array(3).fill(["restore_pins", { temporarilyHidden: true }]));
});
