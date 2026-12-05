// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { SelectionGeometryDialog } from "./SelectionGeometryDialog";

const desktop = { x: -400, y: -200, width: 800, height: 600 };
const display = { x: -400, y: -200, width: 300, height: 400 };
const onApply = vi.fn<(_: typeof desktop) => boolean>();
const onDismiss = vi.fn();
let container: HTMLDivElement;
let root: Root;

beforeEach(async () => {
  vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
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
  onApply.mockReset().mockReturnValue(true);
  onDismiss.mockClear();
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
  await act(async () => {
    root.render(
      createElement(SelectionGeometryDialog, {
        initial: display,
        desktop,
        display,
        physicalPixels: true,
        onApply,
        onDismiss,
      }),
    );
  });
});

afterEach(async () => {
  await act(async () => root.unmount());
  container.remove();
  vi.unstubAllGlobals();
});

function input(field: string): HTMLInputElement {
  return container.querySelector<HTMLInputElement>(`input[name="${field}"]`)!;
}

async function submit() {
  await act(async () => {
    container
      .querySelector<HTMLButtonElement>('button[type="submit"]')!
      .click();
  });
}

it("preserves negative desktop origins and accepts a one-pixel area", async () => {
  expect(container.querySelector("dialog[open]")).not.toBeNull();
  expect(container.textContent).toContain("物理像素");
  input("width").value = "1";
  input("height").value = "1";
  await submit();
  expect(onApply).toHaveBeenCalledWith({
    x: -400,
    y: -200,
    width: 1,
    height: 1,
  });
});

it("keeps invalid or entirely off-screen areas in the dialog", async () => {
  input("width").value = "1.5";
  await submit();
  expect(container.querySelector("[role=alert]")?.textContent).toContain(
    "整数",
  );
  input("width").value = "801";
  await submit();
  expect(container.querySelector("[role=alert]")?.textContent).toContain(
    "边界",
  );
  expect(onApply).not.toHaveBeenCalled();
  input("x").value = "-50";
  input("width").value = "10";
  onApply.mockReturnValue(false);
  await submit();
  expect(container.querySelector("[role=alert]")?.textContent).toContain(
    "屏幕",
  );
  expect(container.querySelector("dialog[open]")).not.toBeNull();
});

it("dismisses the dialog through native Escape without applying the area", async () => {
  const event = new Event("cancel", { cancelable: true });
  await act(async () =>
    container.querySelector<HTMLDialogElement>("dialog")!.dispatchEvent(event),
  );
  expect(event.defaultPrevented).toBe(true);
  expect(onDismiss).toHaveBeenCalledOnce();
  expect(onApply).not.toHaveBeenCalled();
});
