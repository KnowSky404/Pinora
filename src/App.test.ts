// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "./App";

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

const display = {
  id: 0,
  name: "Test screen",
  x: -20,
  y: 0,
  width: 20,
  height: 10,
  scaleFactor: 2,
  rotation: 0,
  primary: true,
  coordinateSpace: "logicalPoints",
};
const capture = { displayId: 0, width: 1, height: 1, pngBase64: "first" };
let container: HTMLDivElement;
let root: Root;

function button(text: string): HTMLButtonElement {
  const found = [...container.querySelectorAll("button")].find((item) =>
    item.textContent?.includes(text),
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

describe("capture preview", () => {
  it("confirms before clearing an unrecoverable preview and passes its revision", async () => {
    let required = false;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "preview_requires_confirmation")
        return Promise.resolve({ required, revision: "7" });
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
    required = true;
    await act(async () => button("清除预览").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
    expect(container.textContent).toContain("清除当前截图？");
    await act(async () => button("取消").click());
    expect(desktop.invoke).not.toHaveBeenCalledWith(
      "clear_preview",
      expect.anything(),
    );
    expect(container.querySelector("img")).not.toBeNull();
    await act(async () => button("清除预览").click());
    await act(async () => button("继续清除").click());
    expect(desktop.invoke).toHaveBeenCalledWith("clear_preview", {
      previewRevision: "7",
      confirmed: true,
    });
    expect(container.querySelector("img")).toBeNull();
    required = false;
    await act(async () => button("截取此屏幕").click());
    await act(async () => button("清除预览").click());
    expect(desktop.invoke).toHaveBeenLastCalledWith("clear_preview", {
      previewRevision: "7",
    });
    expect(container.querySelector("dialog")?.open).toBe(false);
  });

  it("checks whether the current preview is recoverable before opening history", async () => {
    let requiresConfirmation = false;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "preview_requires_confirmation")
        return Promise.resolve({
          required: requiresConfirmation,
          revision: "7",
        });
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display" || command === "recent_open")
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
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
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
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("快捷键设置").click());
    const pinToggle = container.querySelectorAll<HTMLInputElement>(
      'input[type="checkbox"]',
    )[1];
    await act(async () => pinToggle.click());
    await act(async () => button("输出设置").click());
    await act(async () => button("快捷键设置").click());
    expect(
      container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')[1]
        .checked,
    ).toBe(false);
    await act(async () => button("关闭设置").click());
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
    await act(async () =>
      events.listeners.get("pinora://preview-saved")?.({ payload: null }),
    );
    await act(async () => button("截取此屏幕").click());
    expect(container.querySelector("dialog")?.open).toBe(false);
    await act(async () => button("贴图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("pin_clipboard");
  });

  it("preserves an unsaved preview on cancel and failure, and prevents duplicate captures", async () => {
    let fail = false;
    let finish: ((value: typeof capture) => void) | undefined;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") {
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
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );

    await act(async () => button("截取此屏幕").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
    await act(async () => button("取消").click());
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_display",
      ),
    ).toHaveLength(1);
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );

    fail = true;
    await act(async () => button("截取此屏幕").click());
    await act(async () => button("继续截图").click());
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "capture failed",
    );
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );

    fail = false;
    finish = () => {};
    await act(async () => button("截取此屏幕").click());
    await act(async () => {
      button("继续截图").click();
      button("继续截图").click();
    });
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_display",
      ),
    ).toHaveLength(3);
    expect(button("清除预览").disabled).toBe(true);
    await act(async () => finish?.({ ...capture, pngBase64: "second" }));
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "second",
    );
    expect(container.querySelector('[role="alert"]')).toBeNull();
  });

  it("keeps native actions disabled in a browser", async () => {
    desktop.isTauri.mockReturnValue(false);
    await act(async () => root.render(createElement(App)));
    expect(button("刷新显示器").disabled).toBe(true);
    expect(button("截取此屏幕").disabled).toBe(true);
    expect(button("截取整个桌面").disabled).toBe(true);
    await act(async () => button("快捷键设置").click());
    expect(container.textContent).toContain("请在桌面应用中修改设置");
    expect(desktop.invoke).not.toHaveBeenCalled();
  });

  it("keeps the old preview until a desktop capture succeeds", async () => {
    let fail = true;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      if (command === "capture_desktop")
        return fail
          ? Promise.reject(new Error("display disconnected"))
          : Promise.resolve({
              ...capture,
              displayId: null,
              pngBase64: "desktop",
            });
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
    await act(async () => button("截取整个桌面").click());
    await act(async () => button("继续截图").click());
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "display disconnected",
    );
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );
    fail = false;
    await act(async () => button("截取整个桌面").click());
    await act(async () => button("继续截图").click());
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "desktop",
    );
  });

  it("preserves the previous preview when region selection is cancelled", async () => {
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      if (command === "capture_region") return Promise.resolve(null);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
    await act(async () => button("区域截图").click());
    await act(async () => button("继续截图").click());
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );
    await act(async () => button("区域截图").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
  });

  it("restores a hidden window when a tray capture is cancelled or fails", async () => {
    let fail = false;
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      if (command === "capture_region")
        return fail
          ? Promise.reject(new Error("capture failed"))
          : Promise.resolve(null);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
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
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );
  });

  it("uses native saved state when a hidden shortcut outruns the cached save event", async () => {
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      if (command === "capture_region") return Promise.resolve(null);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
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
    expect(desktop.invoke).toHaveBeenCalledWith("capture_region");
    expect(desktop.invoke).toHaveBeenCalledWith("hide_main");
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );
  });

  it("uses native unsaved state even when the UI cached preview is already marked saved", async () => {
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      if (command === "capture_region")
        return Promise.reject(new Error("capture failed"));
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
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
    ).toHaveLength(0);
    await act(async () => button("继续截图").click());
    expect(desktop.invoke).toHaveBeenCalledWith("external_capture_failed", {
      message: "Error: capture failed",
      restoreHidden: true,
    });
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );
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
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );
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
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    expect(container.textContent).toContain("快捷键被占用");
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );
  });

  it("does not claim an old shortcut works when rollback is uncertain", async () => {
    const settings = {
      shortcutEnabled: true,
      shortcut: "CommandOrControl+Shift+Digit9",
      defaultFormat: "png",
      alwaysOnTop: false,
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
    expect(container.textContent).toContain("快捷键未生效");
    expect(container.textContent).not.toContain("快捷键已生效");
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
        if (command === "list_displays") return Promise.resolve([display]);
        if (command === "capture_display") return Promise.resolve(capture);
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
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
    expect(button("保存 JPG").classList.contains("primary")).toBe(true);
  });

  it("allows a display-list error to be retried and keeps capture disabled for an empty list", async () => {
    let listCalls = 0;
    desktop.invoke.mockImplementation((command: string) => {
      if (command !== "list_displays") return Promise.resolve();
      listCalls += 1;
      return listCalls === 1
        ? Promise.reject(new Error("permission denied"))
        : Promise.resolve([]);
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("刷新显示器").click());
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "permission denied",
    );
    await act(async () => button("刷新显示器").click());
    expect(container.querySelector('[role="alert"]')).toBeNull();
    expect(container.textContent).toContain("未发现显示器，请刷新重试");
    expect(button("截取此屏幕").disabled).toBe(true);
  });

  it("marks a preview saved only after a successful save", async () => {
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "list_displays") return Promise.resolve([display]);
      if (command === "capture_display") return Promise.resolve(capture);
      if (command === "save_preview") return Promise.resolve(false);
      return Promise.resolve();
    });
    await act(async () => root.render(createElement(App)));
    await act(async () => button("刷新显示器").click());
    await act(async () => button("截取此屏幕").click());
    await act(async () => button("复制图片").click());
    await act(async () => button("保存 PNG").click());
    await act(async () => button("截取此屏幕").click());
    expect(container.querySelector("dialog")?.open).toBe(true);
    await act(async () => button("取消").click());
    desktop.invoke.mockImplementation((command: string) => {
      if (command === "save_preview") return Promise.resolve(true);
      if (command === "capture_display") return Promise.resolve(capture);
      return Promise.resolve();
    });
    await act(async () => button("保存 JPG").click());
    await act(async () => button("截取此屏幕").click());
    expect(container.querySelector("dialog")?.open).toBe(false);
    expect(
      desktop.invoke.mock.calls.filter(
        ([command]) => command === "capture_display",
      ),
    ).toHaveLength(2);
  });
});
