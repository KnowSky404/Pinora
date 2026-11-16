// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "./App";
import { APP_VERSION } from "./version";

const desktop = vi.hoisted(() => ({ invoke: vi.fn(), isTauri: vi.fn() }));
const events = vi.hoisted(() => ({
  listeners: new Map<string, (event: { payload: unknown }) => void>(),
}));
vi.mock("@tauri-apps/api/core", () => desktop);
vi.mock("@tauri-apps/api/event", () => ({
  listen: async (
    name: string,
    handler: (event: { payload: unknown }) => void,
  ) => {
    events.listeners.set(name, handler);
    return () => events.listeners.delete(name);
  },
}));

const capture = { displayId: 0, width: 1, height: 1, pngBase64: "first" };
let container: HTMLDivElement;
let root: Root;

function button(text: string): HTMLButtonElement {
  const found = [...container.querySelectorAll("button")].find((item) =>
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
  HTMLDialogElement.prototype.showModal = function () {
    this.open = true;
  };
  HTMLDialogElement.prototype.close = function () {
    this.open = false;
  };
  desktop.isTauri.mockReturnValue(true);
  desktop.invoke.mockReset();
  events.listeners.clear();
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
});

afterEach(async () => {
  await act(async () => root.unmount());
  container.remove();
});

describe("about and support", () => {
  it("shows the package version on both surfaces and opens only the logs command", async () => {
    desktop.invoke.mockResolvedValue(undefined);
    await act(async () => root.render(createElement(App)));
    expect(container.textContent).toContain(`本地优先 · ${APP_VERSION}`);
    await act(async () => button("关于").click());
    expect(container.textContent).toContain(`技术预览 ${APP_VERSION}`);
    await act(async () => button("打开日志目录").click());
    expect(desktop.invoke).toHaveBeenCalledWith("open_logs_directory");
  });

  it("marks edited previews unsaved even after a prior save event", async () => {
    desktop.invoke.mockResolvedValue(undefined);
    await act(async () => root.render(createElement(App)));
    await act(async () =>
      events.listeners.get("pinora://preview-saved")?.({ payload: null }),
    );
    await act(async () =>
      events.listeners.get("pinora://preview-edited")?.({ payload: null }),
    );
    expect(button("打开截图操作栏").disabled).toBe(false);
    await act(async () => button("开始截图").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "capture_region",
      expect.anything(),
    );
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

  it("checks whether the current preview is recoverable before opening history", async () => {
    let requiresConfirmation = false;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "preview_requires_confirmation")
        return Promise.resolve({
          required: requiresConfirmation,
          revision: "7",
        });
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
    requiresConfirmation = true;
    await act(async () => recentOpen.click());
    expect(container.querySelector("dialog")?.open).toBe(true);
    await act(async () => button("取消").click());
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "recent_open",
      expect.anything(),
    );

    await act(async () => recentOpen.click());
    await act(async () => button("继续截图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("recent_open", {
      id: "older",
      previewRevision: "7",
      confirmed: true,
    });
    requiresConfirmation = false;
    await act(async () => recentOpen.click());
    expect(desktop.invoke).toHaveBeenCalledWith("recent_open", {
      id: "older",
      previewRevision: "7",
    });
    expect(container.querySelector("dialog")?.open).toBe(false);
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
    await act(async () => button("输出设置").click());
    await act(async () => button("快捷键设置").click());
    expect(
      container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')[5]
        .checked,
    ).toBe(false);
    await act(async () => button("关闭设置").click());
    await act(async () => button("开始截图").click());
    await act(async () =>
      events.listeners.get("pinora://preview-saved")?.({ payload: null }),
    );
    await act(async () => button("开始截图").click());
    expect(container.querySelector("dialog")?.open).toBe(false);
    await act(async () => button("贴图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("pin_clipboard");
  });

  it("preserves an unsaved preview on cancel and failure, and prevents duplicate captures", async () => {
    let fail = false;
    let finish: ((value: typeof capture) => void) | undefined;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "capture_region") {
        if (fail) return Promise.reject(new Error("capture failed"));
        if (finish)
          return new Promise((resolve) => {
            finish = resolve;
          });
        return Promise.resolve(capture);
      }
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("开始截图").click());
    expect(container.querySelector("img")).toBeNull();

    await act(async () => button("开始截图").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
    await act(async () => button("取消").click());
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(1);
    expect(container.querySelector("img")).toBeNull();

    fail = true;
    await act(async () => button("开始截图").click());
    await act(async () => button("继续截图").click());
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "capture failed",
    );
    expect(container.querySelector("img")).toBeNull();

    fail = false;
    finish = () => {};
    await act(async () => button("开始截图").click());
    await act(async () => {
      button("继续截图").click();
      button("继续截图").click();
    });
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(3);
    expect(button("处理中…").disabled).toBe(true);
    await act(async () => finish?.({ ...capture, pngBase64: "second" }));
    expect(container.querySelector("img")).toBeNull();
    expect(container.querySelector('[role="alert"]')).toBeNull();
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
    await act(async () => button("继续截图").click());
    expect(container.querySelector("img")).toBeNull();
    await act(async () => button("开始截图").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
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
    await act(async () => button("取消").click());
    expect(desktop.invoke).toHaveBeenCalledWith("hide_main");
    await act(async () => request());
    await act(async () => button("继续截图").click());
    expect(
      desktop.invoke.mock.calls.filter(([command]) => command === "hide_main"),
    ).toHaveLength(2);
    fail = true;
    await act(async () => request());
    await act(async () => button("继续截图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("external_capture_failed", {
      message: "Error: capture failed",
      restoreHidden: true,
    });
    expect(container.querySelector("img")).toBeNull();
  });

  it("uses native saved state when a hidden shortcut outruns the cached save event", async () => {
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
    await act(async () =>
      events.listeners.get("pinora://capture")?.({
        payload: {
          kind: "region",
          restoreHidden: true,
          requiresConfirmation: false,
        },
      }),
    );
    expect(container.querySelector("dialog")?.open).toBe(false);
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      entry: "external",
      preflightMs: expect.any(Number),
    });
    expect(desktop.invoke).toHaveBeenCalledWith("hide_main");
    expect(container.querySelector("img")).toBeNull();
  });

  it("uses native unsaved state even when the UI cached preview is already marked saved", async () => {
    let first = true;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "capture_region" && first) {
        first = false;
        return Promise.resolve(capture);
      }
      if (command === "capture_region")
        return Promise.reject(new Error("capture failed"));
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("开始截图").click());
    await act(async () =>
      events.listeners.get("pinora://preview-saved")?.({ payload: null }),
    );
    await act(async () =>
      events.listeners.get("pinora://capture")?.({
        payload: {
          kind: "region",
          restoreHidden: true,
          requiresConfirmation: true,
        },
      }),
    );
    expect(container.querySelector("dialog")?.open).toBe(true);
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(1);
    await act(async () => button("继续截图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("external_capture_failed", {
      message: "Error: capture failed",
      restoreHidden: true,
    });
    expect(container.querySelector("img")).toBeNull();
  });

  it("keeps a replacement dialog visible when duplicate hidden requests arrive", async () => {
    desktop.invoke.mockResolvedValue(undefined);
    await act(async () => root.render(createElement(App)));
    const request = () =>
      events.listeners.get("pinora://capture")?.({
        payload: {
          kind: "region",
          restoreHidden: true,
          requiresConfirmation: true,
        },
      });
    await act(async () => {
      request();
      request();
    });
    expect(container.querySelector("dialog")?.open).toBe(true);
    expect(
      desktop.invoke.mock.calls.filter(([command]) => command === "hide_main"),
    ).toHaveLength(0);
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(0);
    await act(async () => button("取消").click());
    expect(
      desktop.invoke.mock.calls.filter(([command]) => command === "hide_main"),
    ).toHaveLength(1);
  });

  it("rejects duplicate busy requests and only undoes a main window actually raised by native confirmation", async () => {
    let finish: ((value: typeof capture) => void) | undefined;
    desktop.invoke.mockImplementation((command: string) =>
      command === "capture_region"
        ? new Promise((resolve) => {
            finish = resolve;
          })
        : Promise.resolve(),
    );
    await act(async () => root.render(createElement(App)));
    const request = (requiresConfirmation: boolean) =>
      events.listeners.get("pinora://capture")?.({
        payload: {
          kind: "region",
          restoreHidden: true,
          requiresConfirmation,
          previewRevision: "1",
        },
      });
    await act(async () => {
      request(false);
      request(true);
      request(false);
    });
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(1);
    expect(
      desktop.invoke.mock.calls.filter(([command]) => command === "hide_main"),
    ).toHaveLength(1);
    expect(container.querySelector("dialog")?.open).toBe(false);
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
    await act(async () => button("设置").click());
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
    await act(async () => button("设置").click());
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
    await act(async () => button("设置").click());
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
    await act(async () => button("设置").click());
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

  it("applies a saved default format and disabled shortcut", async () => {
    const initial = {
      shortcutEnabled: true,
      shortcut: "CommandOrControl+Shift+Digit9",
      defaultFormat: "png",
      alwaysOnTop: false,
      copyOnComplete: true,
      selectionBorderWidth: 2,
      selectionBorderColor: "#ffffff",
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
    await act(async () => button("设置").click());
    const toggle = container.querySelector<HTMLInputElement>(
      'input[type="checkbox"]',
    )!;
    await act(async () => toggle.click());
    const format = [...container.querySelectorAll("select")].find(
      (element) => element.value === "png",
    )!;
    await act(async () => {
      format.value = "jpeg";
      format.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await act(async () => button("保存设置").click());
    expect(desktop.invoke).toHaveBeenCalledWith("save_settings", {
      requested: { ...initial, shortcutEnabled: false, defaultFormat: "jpeg" },
    });
    expect(container.textContent).toContain("设置已保存。");
    await act(async () => button("开始截图").click());
    await act(async () => button("输出设置").click());
    expect(
      [...container.querySelectorAll("select")].find(
        (element) => element.value === "jpeg",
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

  it("uses saves from the result window to avoid an unnecessary replacement prompt", async () => {
    desktop.invoke.mockImplementation((command: string) =>
      Promise.resolve(command === "capture_region" ? true : undefined),
    );
    await act(async () => root.render(createElement(App)));
    await act(async () => button("开始截图").click());
    await act(async () => button("开始截图").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
    await act(async () => button("取消").click());
    await act(async () =>
      events.listeners.get("pinora://preview-saved")?.({ payload: null }),
    );
    await act(async () => button("开始截图").click());
    expect(container.querySelector("dialog")?.open).toBe(false);
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_region",
      ),
    ).toHaveLength(2);
  });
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
  await act(async () => button("输出设置").click());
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
    selectionBorderColor: "#ffffff",
  };
  const settings = {
    ...defaults,
    shortcut: "F1",
    defaultFormat: "jpeg",
    alwaysOnTop: true,
    copyOnComplete: false,
    selectionBorderWidth: 8,
    selectionBorderColor: "#ff0000",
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
  await act(async () => button("输出设置").click());
  await act(async () => button("恢复边框颜色默认设置").click());
  expect(
    container.querySelector<HTMLInputElement>('input[type="color"]')?.value,
  ).toBe("#ffffff");
  expect(
    container.querySelector<HTMLInputElement>('input[type="number"]')?.value,
  ).toBe("8");
  expect(desktop.invoke).not.toHaveBeenCalledWith(
    "save_settings",
    expect.anything(),
  );
  await act(async () => button("恢复本页默认设置").click());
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

it("shows busy feedback during preview checking and blocks duplicate or conflicting actions", async () => {
  let now = 100;
  const clock = vi.spyOn(performance, "now").mockImplementation(() => now);
  let checked:
    ((value: { required: boolean; revision: string }) => void) | undefined;
  let captured: ((value: boolean) => void) | undefined;
  desktop.invoke.mockImplementation((command: string) => {
    if (command === "preview_requires_confirmation")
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
        ([command]) => command === "preview_requires_confirmation",
      ),
    ).toHaveLength(1);
    expect(desktop.invoke).toHaveBeenCalledWith(
      "preview_requires_confirmation",
      { entry: "button" },
    );
    expect(desktop.invoke).not.toHaveBeenCalledWith("pin_clipboard");
    now = 175.3;
    await act(async () => checked?.({ required: false, revision: "7" }));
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
    if (command === "preview_requires_confirmation")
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
    Promise.resolve(
      command === "preview_requires_confirmation"
        ? { required: false, revision: "8" }
        : null,
    ),
  );
  await act(async () => button("开始截图").click());
  expect(container.querySelector('[role="alert"]')).toBeNull();
  expect(desktop.invoke).toHaveBeenCalledWith(
    "capture_region",
    expect.objectContaining({ previewRevision: "8", entry: "button" }),
  );
});

it("keeps preview check timing separate from time spent confirming replacement", async () => {
  let now = 0;
  const clock = vi.spyOn(performance, "now").mockImplementation(() => now);
  desktop.invoke.mockImplementation((command: string) => {
    if (command === "preview_requires_confirmation") {
      now = 20;
      return Promise.resolve({ required: true, revision: "9" });
    }
    return Promise.resolve(command === "capture_region" ? true : undefined);
  });
  try {
    await act(async () => root.render(createElement(App)));
    await act(async () => button("开始截图").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
    expect(button("继续截图").disabled).toBe(false);
    expect(
      desktop.invoke.mock.calls.some(
        ([command]) => command === "capture_region",
      ),
    ).toBe(false);
    now = 5000;
    await act(async () => button("继续截图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region", {
      previewRevision: "9",
      confirmed: true,
      entry: "button",
      preflightMs: 20,
    });
  } finally {
    clock.mockRestore();
  }
});
