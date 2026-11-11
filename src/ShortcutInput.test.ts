// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { recordedShortcut, ShortcutInput } from "./ShortcutInput";

const native = vi.hoisted(() => ({ invoke: vi.fn() }));
const events = vi.hoisted(() => ({
  recorded: undefined as ((event: { payload: string }) => void) | undefined,
}));
vi.mock("@tauri-apps/api/core", () => native);
vi.mock("@tauri-apps/api/event", () => ({
  listen: async (
    _name: string,
    callback: (event: { payload: string }) => void,
  ) => {
    events.recorded = callback;
    return () => {
      events.recorded = undefined;
    };
  },
}));
let container: HTMLDivElement;
let root: Root;
const change = vi.fn();
beforeEach(() => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  native.invoke.mockReset().mockResolvedValue(undefined);
  change.mockReset();
  events.recorded = undefined;
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
});
afterEach(async () => {
  await act(async () => root.unmount());
  container.remove();
});
async function mount(value = "CommandOrControl+Shift+Digit9") {
  await act(async () =>
    root.render(
      createElement(ShortcutInput, {
        label: "截图快捷键",
        value,
        onChange: change,
      }),
    ),
  );
}
async function key(code: string, options: KeyboardEventInit = {}) {
  await act(async () =>
    container.querySelector("input")!.dispatchEvent(
      new KeyboardEvent("keydown", {
        code,
        key: code,
        bubbles: true,
        ...options,
      }),
    ),
  );
}

it("records function keys and platform modifiers after suspending global actions", async () => {
  await mount();
  await act(async () => container.querySelector("button")!.click());
  expect(native.invoke).toHaveBeenCalledWith("set_shortcut_recording", {
    recording: true,
  });
  expect(document.activeElement).toBe(container.querySelector("input"));
  await key("ControlLeft", { ctrlKey: true });
  expect(change).not.toHaveBeenCalled();
  await key("F2", { ctrlKey: true, shiftKey: true });
  expect(change).toHaveBeenCalledExactlyOnceWith("Control+Shift+F2");
  expect(native.invoke).toHaveBeenLastCalledWith("set_shortcut_recording", {
    recording: false,
  });
  expect(
    recordedShortcut({
      code: "Digit9",
      metaKey: true,
      altKey: true,
      ctrlKey: false,
      shiftKey: false,
      repeat: false,
    }),
  ).toBe("Super+Alt+Digit9");
  expect(
    recordedShortcut({
      code: "PrintScreen",
      metaKey: false,
      altKey: false,
      ctrlKey: false,
      shiftKey: false,
      repeat: false,
    }),
  ).toBe("PrintScreen");
});

it("cancels on Escape, ignores repeats and composing input, and resumes on blur", async () => {
  await mount("F1");
  const record = container.querySelector("button")!;
  await act(async () => record.click());
  await key("F2", { repeat: true });
  await key("KeyA", { isComposing: true });
  await key("Escape", { key: "Escape" });
  expect(change).not.toHaveBeenCalled();
  expect(container.querySelector("input")!.value).toBe("F1");
  await act(async () => record.click());
  await act(async () => container.querySelector("input")!.blur());
  expect(native.invoke).toHaveBeenLastCalledWith("set_shortcut_recording", {
    recording: false,
  });
});

it("selects a base key and modifiers without typing and keeps custom text available", async () => {
  await mount();
  const select = container.querySelector("select")!;
  await act(async () => {
    select.value = "F1";
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
  expect(change).toHaveBeenLastCalledWith("CommandOrControl+Shift+F1");
  await mount("F1");
  await act(async () =>
    container
      .querySelectorAll<HTMLInputElement>('input[type="checkbox"]')[1]
      .click(),
  );
  expect(change).toHaveBeenLastCalledWith("Alt+F1");
  expect(container.querySelector("input")!.readOnly).toBe(false);
});

it("reports suspension failure without entering recording or changing the binding", async () => {
  await mount("F1");
  native.invoke.mockRejectedValue("无法暂停快捷键");
  await act(async () => container.querySelector("button")!.click());
  expect(container.querySelector('[role="alert"]')?.textContent).toContain(
    "无法暂停快捷键",
  );
  await key("F2");
  expect(change).not.toHaveBeenCalled();
});

it("records a system-intercepted binding once and ignores native events outside recording", async () => {
  await mount("F1");
  await act(async () => events.recorded?.({ payload: "F2" }));
  expect(change).not.toHaveBeenCalled();
  await act(async () => container.querySelector("button")!.click());
  await act(async () => {
    events.recorded?.({ payload: "shift+control+Digit9" });
    events.recorded?.({ payload: "shift+control+Digit9" });
  });
  await key("Digit9", { ctrlKey: true, shiftKey: true });
  expect(change).toHaveBeenCalledExactlyOnceWith("shift+control+Digit9");
});

it("stops recording when the native window loses focus", async () => {
  await mount("F1");
  await act(async () => container.querySelector("button")!.click());
  await act(async () => window.dispatchEvent(new Event("blur")));
  await key("F2");
  expect(change).not.toHaveBeenCalled();
  expect(native.invoke).toHaveBeenLastCalledWith("set_shortcut_recording", {
    recording: false,
  });
});
