// @vitest-environment jsdom
import { act, createElement, type ComponentProps } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { SelectionGeometryDialog } from "./SelectionGeometryDialog";

const desktop = { x: -400, y: -200, width: 800, height: 600 };
const display = { x: -400, y: -200, width: 300, height: 400 };
const onApply = vi.fn<(_: typeof desktop) => boolean>();
const onDismiss = vi.fn();
let container: HTMLDivElement;
let root: Root;

beforeEach(() => {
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
});

afterEach(async () => {
  await act(async () => root.unmount());
  container.remove();
  vi.unstubAllGlobals();
});

function input(field: string): HTMLInputElement {
  return container.querySelector<HTMLInputElement>(`input[name="${field}"]`)!;
}

async function mount(
  overrides: Partial<ComponentProps<typeof SelectionGeometryDialog>> = {},
) {
  await act(async () =>
    root.render(
      createElement(SelectionGeometryDialog, {
        initial: display,
        desktop,
        display,
        displays: [{ ...display, scaleFactor: 1.25 }],
        physicalPixels: true,
        onApply,
        onDismiss,
        ...overrides,
      }),
    ),
  );
}

async function chooseUnit(unit: string) {
  const select = container.querySelector<HTMLSelectElement>(
    'select[name="sizeUnit"]',
  )!;
  await act(async () => {
    select.value = unit;
    select.dispatchEvent(new Event("change", { bubbles: true }));
  });
  expect(select.value).toBe(unit);
}

async function editSize(width: string, height: string) {
  await act(async () => {
    for (const [field, value] of [
      ["width", width],
      ["height", height],
    ]) {
      const element = input(field);
      element.value = value;
      element.dispatchEvent(new Event("input", { bubbles: true }));
    }
  });
}

async function submit() {
  await act(async () => {
    container
      .querySelector<HTMLButtonElement>('button[type="submit"]')!
      .click();
  });
}

async function click(label: string) {
  const button = [...container.querySelectorAll("button")].find(
    (candidate) => candidate.textContent === label,
  )!;
  await act(async () => button.click());
}

async function enterPresetName(name: string) {
  const nameInput = input("presetName");
  const setValue = Object.getOwnPropertyDescriptor(
    HTMLInputElement.prototype,
    "value",
  )!.set!;
  await act(async () => {
    setValue.call(nameInput, name);
    nameInput.dispatchEvent(new Event("input", { bubbles: true }));
  });
}

it("preserves negative desktop origins and accepts a one-pixel area", async () => {
  await mount();
  expect(container.querySelector("dialog[open]")).not.toBeNull();
  expect(document.activeElement).toBe(input("x"));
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
  await mount();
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
  await mount();
  const event = new Event("cancel", { cancelable: true });
  await act(async () =>
    container.querySelector<HTMLDialogElement>("dialog")!.dispatchEvent(event),
  );
  expect(event.defaultPrevented).toBe(true);
  expect(onDismiss).toHaveBeenCalledOnce();
  expect(onApply).not.toHaveBeenCalled();
});

it("accepts decimal Windows DIP widths with a negative physical origin", async () => {
  await mount();
  await chooseUnit("logical");
  expect(input("width").value).toBe("240");
  expect(input("width").labels?.[0]?.textContent).toContain("宽度（DIP）");
  expect(input("x").labels?.[0]?.textContent).toContain("X 坐标（px）");
  await editSize("80.4", "32");
  await submit();
  expect(onApply).toHaveBeenCalledExactlyOnceWith({
    x: -400,
    y: -200,
    width: 101,
    height: 40,
  });
});

it("keeps mixed-scale values and restores the exact old units when switched back", async () => {
  await mount({
    initial: { ...display, width: 330 },
    displays: [
      { ...display, scaleFactor: 1.25 },
      { ...display, x: -100, scaleFactor: 1.5 },
    ],
  });
  await chooseUnit("logical");
  expect(input("width").value).toBe("330");
  await submit();
  expect(onApply).not.toHaveBeenCalled();
  expect(container.querySelector("[role=alert]")?.textContent).toContain(
    "重新输入宽度和高度",
  );
  await chooseUnit("px");
  expect(input("width").value).toBe("330");
  await submit();
  expect(onApply).toHaveBeenCalledExactlyOnceWith({ ...display, width: 330 });
});

it("does not reinterpret an untouched physical height after only the DIP width is edited", async () => {
  await mount({
    initial: { x: -120, y: -180, width: 30, height: 100 },
    displays: [
      { ...display, scaleFactor: 1.25 },
      { ...display, x: -100, scaleFactor: 1.5 },
    ],
  });
  await chooseUnit("logical");
  await act(async () => {
    const width = input("width");
    width.value = "12";
    width.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await submit();
  expect(input("height").value).toBe("100");
  expect(container.querySelector("[role=alert]")?.textContent).toContain(
    "重新输入高度",
  );
  expect(onApply).not.toHaveBeenCalled();
  await act(async () => {
    const height = input("height");
    height.value = "80";
    height.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await submit();
  expect(onApply).toHaveBeenCalledExactlyOnceWith({
    x: -120,
    y: -180,
    width: 15,
    height: 100,
  });
});

it("preserves the exact unchanged rect even if multiple point sizes map to the same raster pixels", async () => {
  const initial = { ...display, width: 2, height: 2 };
  await mount({ physicalPixels: false, snapshotScales: [0.4], initial });
  await chooseUnit("px");
  expect(input("width").value).toBe("1");
  expect(input("height").value).toBe("1");
  expect(input("x").labels?.[0]?.textContent).toContain("X 坐标（pt）");
  await submit();
  expect(onApply).toHaveBeenCalledExactlyOnceWith(initial);
});

it("keeps an unattainable Retina size open and preserves edits when switching back to points", async () => {
  await mount({ physicalPixels: false, snapshotScales: [2] });
  await chooseUnit("px");
  await editSize("15", "8");
  await submit();
  expect(container.querySelector("[role=alert]")?.textContent).toContain(
    "无法精确",
  );
  expect(onApply).not.toHaveBeenCalled();
  await chooseUnit("logical");
  expect(input("width").value).toBe("15");
  expect(input("height").value).toBe("8");
  await editSize("5", "4");
  await submit();
  expect(onApply).toHaveBeenCalledExactlyOnceWith({
    ...display,
    width: 5,
    height: 4,
  });
});

it("preserves exact alternate-unit geometry when a named preset is saved without applying", async () => {
  const initial = { ...display, width: 2, height: 2 };
  const onSave = vi.fn();
  await mount({
    initial,
    physicalPixels: false,
    snapshotScales: [0.4],
    presets: { entries: [], layout: "current", onSave, onRemove: vi.fn() },
  });
  await chooseUnit("px");
  expect(input("width").value).toBe("1");
  await click("保存预设");
  expect(onSave).not.toHaveBeenCalled();
  await enterPresetName("  编辑器截图  ");
  expect(input("presetName").form).toBeNull();
  await act(async () =>
    input("presetName").dispatchEvent(
      new KeyboardEvent("keydown", { key: "Enter", bubbles: true }),
    ),
  );
  expect(onApply).not.toHaveBeenCalled();
  expect(onSave).not.toHaveBeenCalled();
  await click("保存预设");
  expect(onSave).toHaveBeenCalledExactlyOnceWith("编辑器截图", initial);
  expect(onApply).not.toHaveBeenCalled();
});

it("loads a same-layout named preset exactly and requires an explicit update for a duplicate name", async () => {
  const target = { x: -350, y: -160, width: 20, height: 40 };
  const onSave = vi.fn();
  await mount({
    presets: {
      entries: [{ name: "编辑器", area: target, layout: "current" }],
      layout: "current",
      onSave,
      onRemove: vi.fn(),
    },
  });
  await chooseUnit("logical");
  const picker = container.querySelector<HTMLSelectElement>(
    ".selection-geometry-presets select",
  )!;
  await act(async () => {
    picker.value = "编辑器";
    picker.dispatchEvent(new Event("change", { bubbles: true }));
  });
  await click("载入");
  expect(input("x").value).toBe("-350");
  expect(input("y").value).toBe("-160");
  expect(input("width").value).toBe("16");
  expect(input("height").value).toBe("32");
  expect(onApply).not.toHaveBeenCalled();
  expect(onSave).not.toHaveBeenCalled();
  await click("更新预设");
  expect(onSave).toHaveBeenCalledExactlyOnceWith("编辑器", target);
  await submit();
  expect(onApply).toHaveBeenCalledExactlyOnceWith(target);
});

it("keeps an obsolete preset removable without loading or touching the current draft", async () => {
  const onRemove = vi.fn();
  await mount({
    presets: {
      entries: [{ name: "外接屏", area: display, layout: "previous" }],
      layout: "current",
      onSave: vi.fn(),
      onRemove,
    },
  });
  const picker = container.querySelector<HTMLSelectElement>(
    ".selection-geometry-presets select",
  )!;
  expect(picker.textContent).toContain("外接屏（屏幕布局不同）");
  await act(async () => {
    picker.value = "外接屏";
    picker.dispatchEvent(new Event("change", { bubbles: true }));
  });
  input("x").value = "-399";
  await click("载入");
  expect(input("x").value).toBe("-399");
  await click("删除");
  expect(onRemove).toHaveBeenCalledExactlyOnceWith("外接屏");
  expect(onApply).not.toHaveBeenCalled();
  expect(document.activeElement).toBe(input("presetName"));
});
