// @vitest-environment jsdom
import { act, createElement } from "react";
import { createRoot } from "react-dom/client";
import { expect, it, vi } from "vitest";
import { DEFAULT_ANNOTATION_PREFERENCES } from "./annotation";
import {
  DEFAULT_MAGNIFIER_PREFERENCES,
  type MagnifierPreferences,
} from "./contracts";
import { SelectionWindow } from "./SelectionWindow";

const native = vi.hoisted(() => ({ invoke: vi.fn(), listen: vi.fn() }));
vi.mock("@tauri-apps/api/core", () => native);
vi.mock("@tauri-apps/api/event", () => native);

const whiteboardButtons = (container: HTMLElement) =>
  [...container.querySelectorAll("button")].filter((button) =>
    ["白色白板", "透明白板"].includes(button.textContent ?? ""),
  );

const swappedPalette = [1, 0, 2, 3, 4, 5, 6, 7];

it.each([
  {
    flow: "confirm",
    cancel: false,
    initialOrder: undefined,
    moves: ["ArrowRight"],
    expectedOrder: swappedPalette,
  },
  {
    flow: "cancel",
    cancel: true,
    initialOrder: undefined,
    moves: ["ArrowRight"],
    expectedOrder: swappedPalette,
  },
  {
    flow: "return to stock",
    cancel: false,
    initialOrder: undefined,
    moves: ["ArrowRight", "ArrowLeft"],
    expectedOrder: undefined,
  },
  {
    flow: "return to saved order",
    cancel: false,
    initialOrder: swappedPalette,
    moves: ["ArrowLeft", "ArrowRight"],
    expectedOrder: undefined,
  },
])(
  "stages only changed palette orders without recoloring for $flow",
  async ({ cancel, initialOrder, moves, expectedOrder }) => {
    vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
    HTMLImageElement.prototype.decode = () => Promise.resolve();
    native.listen.mockResolvedValue(() => {});
    const desktop = { x: 0, y: 0, width: 400, height: 200 };
    native.invoke.mockReset().mockImplementation(async (command: string) => {
      if (command === "selection_init")
        return {
          sessionId: 93,
          desktop,
          displays: [{ ...desktop, pngBase64: "live" }],
          initialCursor: { x: 20, y: 24 },
          initialRegion: { x: 20, y: 24, width: 100, height: 80 },
          annotationPreferences: initialOrder
            ? { ...DEFAULT_ANNOTATION_PREFERENCES, paletteOrder: initialOrder }
            : undefined,
        };
    });
    const container = document.createElement("div");
    document.body.append(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(createElement(SelectionWindow)));
      const trigger = container.querySelector<HTMLButtonElement>(
        'button[aria-label="标注颜色"]',
      )!;
      await act(async () => trigger.click());
      const firstColor = () =>
        container
          .querySelector(".annotation-color-presets button")
          ?.getAttribute("aria-label");
      expect(firstColor()).toBe(initialOrder ? "橙色" : "红色");
      const red = container.querySelector<HTMLButtonElement>(
        'button[aria-label="红色"]',
      )!;
      await act(async () => red.focus());
      for (const key of moves) {
        await act(async () =>
          red.dispatchEvent(
            new KeyboardEvent("keydown", {
              key,
              altKey: true,
              bubbles: true,
              cancelable: true,
            }),
          ),
        );
      }
      expect(firstColor()).toBe(
        expectedOrder || initialOrder ? "橙色" : "红色",
      );
      expect(trigger.getAttribute("aria-description")).toBe("红色");
      expect(
        native.invoke.mock.calls.some(
          ([command]) =>
            command === "save_annotation_preferences" ||
            command === "selection_finish",
        ),
      ).toBe(false);
      await act(async () =>
        red.dispatchEvent(
          new KeyboardEvent("keydown", {
            key: "Escape",
            bubbles: true,
            cancelable: true,
          }),
        ),
      );
      expect(container.querySelector(".annotation-color-picker")).toBeNull();
      expect(native.invoke).not.toHaveBeenCalledWith(
        "selection_finish",
        expect.anything(),
      );
      await act(async () =>
        container
          .querySelector<HTMLButtonElement>(
            `button[aria-label="${cancel ? "取消" : "完成"}"]`,
          )!
          .click(),
      );
      expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
        sessionId: 93,
        selection: cancel
          ? null
          : {
              start: { x: 20, y: 24 },
              end: { x: 120, y: 104 },
              ...(expectedOrder && {
                annotationUpdates: [{ paletteOrder: expectedOrder }],
              }),
            },
        failed: false,
      });
    } finally {
      await act(async () => root.unmount());
      container.remove();
      vi.unstubAllGlobals();
    }
  },
);

it.each([
  { initial: undefined, carried: [3, 8], expected: [3, 8] },
  { initial: undefined, carried: [], expected: undefined },
  { initial: [3, 8], carried: [3, 8], expected: undefined },
  { initial: [3, 8], carried: [], expected: [] },
])(
  "reports only changed pen-width presets after a snapshot refresh ($initial -> $carried)",
  async ({ initial, carried, expected }) => {
    vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
    HTMLImageElement.prototype.decode = () => Promise.resolve();
    native.listen.mockResolvedValue(() => {});
    const desktop = { x: 0, y: 0, width: 400, height: 200 };
    const start = { x: 20, y: 24 };
    const end = { x: 120, y: 104 };
    native.invoke.mockReset().mockImplementation(async (command: string) => {
      if (command === "selection_init")
        return {
          sessionId: 93,
          refreshFrom: 92,
          desktop,
          displays: [{ ...desktop, pngBase64: "live" }],
          initialCursor: start,
          initialRegion: { ...start, width: 100, height: 80 },
          annotationPreferences: {
            ...DEFAULT_ANNOTATION_PREFERENCES,
            penWidths: initial,
          },
          refreshAnnotationUpdates: [{ penWidths: carried }],
        };
    });
    const container = document.createElement("div");
    document.body.append(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(createElement(SelectionWindow)));
      await act(async () =>
        container
          .querySelector<HTMLButtonElement>('button[aria-label="完成"]')!
          .click(),
      );
      expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
        sessionId: 93,
        selection: {
          start,
          end,
          ...(expected !== undefined && {
            annotationUpdates: [{ penWidths: expected }],
          }),
        },
        failed: false,
      });
      expect(native.invoke).not.toHaveBeenCalledWith(
        "save_annotation_preferences",
        expect.anything(),
      );
    } finally {
      await act(async () => root.unmount());
      container.remove();
      vi.unstubAllGlobals();
    }
  },
);

it.each(["confirm", "refresh", "cancel"] as const)(
  "carries per-tool colors and drops reverted keys on selection %s",
  async (flow) => {
    vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
    HTMLImageElement.prototype.decode = () => Promise.resolve();
    native.listen.mockResolvedValue(() => {});
    const desktop = { x: 0, y: 0, width: 400, height: 200 };
    const start = { x: 20, y: 24 };
    const end = { x: 120, y: 104 };
    const region = { ...start, width: 100, height: 80 };
    const pencil = { shapeColors: { pencil: "#af52de" } };
    native.invoke.mockReset().mockImplementation(async (command: string) => {
      if (command === "selection_init")
        return {
          sessionId: 93,
          refreshFrom: 92,
          desktop,
          displays: [{ ...desktop, pngBase64: "live" }],
          initialCursor: start,
          initialRegion: region,
          annotationPreferences: {
            ...DEFAULT_ANNOTATION_PREFERENCES,
            shapeColors: { arrow: "#007AFF", rectangle: "#ffffff" },
          },
          refreshAnnotationUpdates: [
            pencil,
            { shapeColors: { arrow: "#ff9500" } },
          ],
        };
    });
    const container = document.createElement("div");
    document.body.append(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(createElement(SelectionWindow)));
      const button = (label: string) =>
        container.querySelector<HTMLButtonElement>(
          `button[aria-label="${label}"]`,
        )!;
      const color = button("标注颜色");
      expect(color.getAttribute("aria-description")).toBe("橙色");
      await act(async () => color.click());
      await act(async () => button("蓝色").click());
      expect(color.getAttribute("aria-description")).toBe("蓝色");
      expect(native.invoke).not.toHaveBeenCalledWith(
        "save_annotation_preferences",
        expect.anything(),
      );
      await act(async () => {
        if (flow === "refresh") {
          window.dispatchEvent(
            new KeyboardEvent("keydown", {
              key: "F5",
              bubbles: true,
              cancelable: true,
            }),
          );
        } else button(flow === "cancel" ? "取消" : "完成").click();
      });
      expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
        sessionId: 93,
        selection:
          flow === "confirm"
            ? { start, end, annotationUpdates: [pencil] }
            : null,
        failed: false,
        ...(flow === "refresh" && {
          refresh: { region, annotationUpdates: [pencil] },
        }),
      });
    } finally {
      await act(async () => root.unmount());
      container.remove();
      vi.unstubAllGlobals();
    }
  },
);

it.each([
  ["白色白板", "whiteboard"],
  ["透明白板", "transparentWhiteboard"],
])(
  "opens %s at the adjusted live selection with its pending annotation preferences",
  async (label, action) => {
    vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
    HTMLImageElement.prototype.decode = () => Promise.resolve();
    native.listen.mockResolvedValue(() => {});
    const desktop = { x: -200, y: -50, width: 400, height: 200 };
    const area = { x: -25, y: -30, width: 10, height: 12 };
    let markReady!: () => void;
    const ready = new Promise<void>((resolve) => {
      markReady = resolve;
    });
    native.invoke.mockReset().mockImplementation(async (command: string) => {
      if (command === "selection_ready") return ready;
      if (command === "selection_init")
        return {
          sessionId: 91,
          desktop,
          displays: [{ ...desktop, pngBase64: "live" }],
          initialCursor: { x: 0, y: 0 },
          initialRegion: area,
        };
    });
    const container = document.createElement("div");
    document.body.append(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(createElement(SelectionWindow)));
      expect(whiteboardButtons(container)).toHaveLength(0);
      await act(async () => markReady());
      const surface =
        container.querySelector<HTMLDivElement>(".selection-overlay")!;
      const width = container.querySelector<HTMLInputElement>(
        '[aria-label="标注线宽"]',
      )!;
      await act(async () => {
        Object.getOwnPropertyDescriptor(
          HTMLInputElement.prototype,
          "value",
        )!.set!.call(width, "12");
        width.dispatchEvent(new Event("input", { bubbles: true }));
        surface.dispatchEvent(
          new KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true }),
        );
      });
      const choices = whiteboardButtons(container);
      expect(choices).toHaveLength(2);
      expect(choices.every((button) => !button.disabled)).toBe(true);
      await act(async () => {
        choices.find((button) => button.textContent === label)!.click();
        choices.find((button) => button.textContent !== label)!.click();
      });
      expect(
        native.invoke.mock.calls.filter(
          ([command]) => command === "selection_finish",
        ),
      ).toEqual([
        [
          "selection_finish",
          {
            sessionId: 91,
            selection: {
              start: { x: -24, y: -30 },
              end: { x: -14, y: -18 },
              action,
              annotationUpdates: [{ lineWidth: 12 }],
            },
            failed: false,
          },
        ],
      ]);
      expect(whiteboardButtons(container)).toHaveLength(0);
    } finally {
      await act(async () => root.unmount());
      container.remove();
      vi.unstubAllGlobals();
    }
  },
);

it.each([
  { limit: "白板宽高各不能超过 8192 像素", width: 4097, height: 12 },
  { limit: "白板最多为 6400 万像素", width: 4001, height: 4000 },
])(
  "uses the largest intersecting raster density for $limit and keeps cancel available",
  async ({ limit, width, height }) => {
    vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
    HTMLImageElement.prototype.decode = () => Promise.resolve();
    const desktop = {
      x: -5000,
      y: 0,
      width: 10_000,
      height: Math.max(200, height),
    };
    const naturalWidth = vi
      .spyOn(HTMLImageElement.prototype, "naturalWidth", "get")
      .mockImplementation(function (this: HTMLImageElement) {
        return this.src.endsWith("retina") ? 10_000 : 5_000;
      });
    const naturalHeight = vi
      .spyOn(HTMLImageElement.prototype, "naturalHeight", "get")
      .mockImplementation(function (this: HTMLImageElement) {
        return desktop.height * (this.src.endsWith("retina") ? 2 : 1);
      });
    native.listen.mockResolvedValue(() => {});
    native.invoke.mockReset().mockImplementation(async (command: string) => {
      if (command === "selection_init")
        return {
          sessionId: 92,
          desktop,
          displays: [
            { ...desktop, width: 5000, pngBase64: "standard" },
            { ...desktop, x: 0, width: 5000, pngBase64: "retina" },
          ],
          initialCursor: { x: -5, y: 20 },
          initialRegion: { x: 2 - width, y: 0, width, height },
        };
    });
    const container = document.createElement("div");
    document.body.append(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(createElement(SelectionWindow)));
      const choices = whiteboardButtons(container);
      expect(choices).toHaveLength(2);
      expect(choices.every((button) => button.disabled)).toBe(true);
      expect(container.textContent).toContain(limit);
      const surface =
        container.querySelector<HTMLDivElement>(".selection-overlay")!;
      await act(async () =>
        surface.dispatchEvent(
          new KeyboardEvent("keydown", {
            key: "ArrowRight",
            ctrlKey: true,
            shiftKey: true,
            bubbles: true,
          }),
        ),
      );
      expect(
        container.querySelector(".selection-status")?.textContent,
      ).toContain(`${(width - 1) * 2} × ${height * 2} px`);
      expect(
        whiteboardButtons(container).every((button) => !button.disabled),
      ).toBe(true);
      await act(async () =>
        surface.dispatchEvent(
          new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
        ),
      );
      expect(
        native.invoke.mock.calls.filter(
          ([command]) => command === "selection_finish",
        ),
      ).toEqual([
        ["selection_finish", { sessionId: 92, selection: null, failed: false }],
      ]);
    } finally {
      await act(async () => root.unmount());
      container.remove();
      naturalWidth.mockRestore();
      naturalHeight.mockRestore();
      vi.unstubAllGlobals();
    }
  },
);

it("replays the original crop read-only, returns to the live draft, and repeats geometry on live pixels", async () => {
  vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  let publish!: (event: { payload: number | { clearToken: string } }) => void;
  native.listen.mockImplementation(
    async (_name: string, listener: typeof publish) => {
      publish = listener;
      return () => {};
    },
  );
  const desktop = { x: -200, y: -100, width: 400, height: 200 };
  const left = { x: -200, y: 0, width: 200, height: 100 };
  const right = { x: 0, y: -100, width: 200, height: 100 };
  const area = { x: -25, y: 25, width: 10, height: 12 };
  const previous = { x: -1, y: -50, width: 25, height: 12 };
  const live = {
    desktop,
    displays: [
      { ...left, pngBase64: "left-live" },
      { ...right, pngBase64: "right-live" },
    ],
    initialCursor: { x: -100, y: 30 },
    initialRegion: area,
    previousRegion: previous,
    historyAvailable: true,
    annotationPreferences: {
      ...DEFAULT_ANNOTATION_PREFERENCES,
      defaultMenu: "shape",
    },
  };
  let sessionId = 81;
  let readyReplay!: () => void;
  const replayReady = new Promise<void>((done) => {
    readyReplay = done;
  });
  native.invoke.mockReset().mockImplementation((command: string) => {
    if (command === "selection_init") {
      if (sessionId === 82)
        return Promise.resolve({
          sessionId,
          desktop,
          displays: [{ ...previous, pngBase64: "exact-historic-png" }],
          historyReplay: true,
          historyScreen: left,
          initialCursor: { x: -100, y: 30 },
        });
      return Promise.resolve({
        ...live,
        sessionId,
        ...(sessionId === 83 && {
          refreshFrom: 82,
          refreshAnnotationUpdates: [{ lineWidth: 12 }],
        }),
      });
    }
    if (command === "selection_ready" && sessionId === 82) return replayReady;
    if (command === "selection_toolbar_layout")
      return Promise.resolve({
        window: [-200, -100, 400, 200],
        image: [175, 125, 10, 12],
        toolbar: [12, 138, 380, 36],
        panel: [12, 176, 380, 20],
        unitsPerPoint: 1,
      });
    return Promise.resolve();
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  const surface = () =>
    container.querySelector<HTMLDivElement>(".selection-overlay")!;
  const finishes = () =>
    native.invoke.mock.calls.filter(
      ([command]) => command === "selection_finish",
    );
  const lineWidth = () =>
    container.querySelector<HTMLInputElement>('[aria-label="标注线宽"]')!;
  async function key(
    value: string,
    target: EventTarget = surface(),
    modifiers: KeyboardEventInit = {},
  ) {
    const event = new KeyboardEvent("keydown", {
      key: value,
      cancelable: true,
      bubbles: true,
      ...modifiers,
    });
    await act(async () => target.dispatchEvent(event));
    return event;
  }
  async function loadNext(id: number) {
    await act(async () => publish({ payload: { clearToken: String(id) } }));
    expect(container.querySelector(".selection-background img")).toBeNull();
    sessionId = id;
    await act(async () => publish({ payload: id }));
  }
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    await act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(lineWidth(), "12");
      lineWidth().dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect((await key(",", lineWidth())).defaultPrevented).toBe(false);
    expect(finishes()).toHaveLength(0);
    const entry = container.querySelector<HTMLButtonElement>(
      '[aria-keyshortcuts=","]',
    )!;
    expect(entry.textContent?.trim()).toBe("回放上次截图");
    expect((await key(",")).defaultPrevented).toBe(true);
    expect(finishes()[0]).toEqual([
      "selection_finish",
      {
        sessionId: 81,
        selection: null,
        failed: false,
        history: {
          action: "show",
          region: area,
          annotationUpdates: [{ lineWidth: 12 }],
        },
      },
    ]);
    await loadNext(82);
    expect(surface().getAttribute("aria-label")).toBe("上次截图回放");
    expect(container.querySelector(".selection-toolbar")).toBeNull();
    expect(whiteboardButtons(container)).toHaveLength(0);
    const images = [
      ...container.querySelectorAll<HTMLImageElement>(
        ".selection-background img",
      ),
    ];
    expect(images).toHaveLength(1);
    expect(images[0].src).toContain("exact-historic-png");
    expect(images[0].style.left).toBe("49.75%");
    expect(
      container.querySelector<HTMLElement>(".selection-replay-controls")?.style
        .top,
    ).toContain("50%");
    expect((await key(".", window)).defaultPrevented).toBe(true);
    expect(finishes()).toHaveLength(1);
    await act(async () => readyReplay());
    for (const value of ["c", "s", "p"]) {
      expect(
        (await key(value, window, { ctrlKey: true })).defaultPrevented,
      ).toBe(true);
    }
    await key("r");
    await key("m");
    expect(native.invoke).not.toHaveBeenCalledWith(
      "selection_copy_color",
      expect.anything(),
    );
    expect(
      container.querySelector(".selection-box, .selection-magnifier"),
    ).toBeNull();
    expect(finishes()).toHaveLength(1);
    await key(".", window);
    expect(finishes()[1]).toEqual([
      "selection_finish",
      {
        sessionId: 82,
        selection: null,
        failed: false,
        history: { action: "return", region: null, annotationUpdates: [] },
      },
    ]);
    await loadNext(83);
    expect(lineWidth().value).toBe("12");
    expect(container.querySelector(".selection-status")?.textContent).toContain(
      "-25, 25；10 × 12",
    );
    expect(finishes()).toHaveLength(2);
    await key("r");
    expect(
      container.querySelector(".selection-background img")?.getAttribute("src"),
    ).toContain("left-live");
    await key("Enter");
    expect(finishes()[2]).toEqual([
      "selection_finish",
      {
        sessionId: 83,
        selection: {
          start: { x: -1, y: -50 },
          end: { x: 24, y: -38 },
          annotationUpdates: [{ lineWidth: 12 }],
        },
        failed: false,
      },
    ]);
  } finally {
    await act(async () => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
  }
});

it("cancels the entire capture from replay on Escape", async () => {
  vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  native.listen.mockResolvedValue(() => {});
  native.invoke.mockReset().mockImplementation((command: string) => {
    const desktop = { x: 0, y: 0, width: 300, height: 200 };
    return Promise.resolve(
      command === "selection_init"
        ? {
            sessionId: 91,
            desktop,
            displays: [{ ...desktop, pngBase64: "archive" }],
            initialCursor: { x: 0, y: 0 },
            historyReplay: true,
            historyScreen: desktop,
          }
        : undefined,
    );
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    await act(async () =>
      window.dispatchEvent(
        new KeyboardEvent("keydown", {
          key: "Escape",
          cancelable: true,
          bubbles: true,
        }),
      ),
    );
    expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
      sessionId: 91,
      selection: null,
      failed: false,
    });
  } finally {
    await act(async () => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
  }
});

it("browses older and newer frozen crops, retries a rejected move, and returns to the live draft", async () => {
  vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  let publish!: (event: { payload: number | { clearToken: string } }) => void;
  native.listen.mockImplementation(
    async (_name: string, listener: typeof publish) => {
      publish = listener;
      return () => {};
    },
  );
  const desktop = { x: -20, y: 5, width: 400, height: 250 };
  const draft = { x: 20, y: 27, width: 77, height: 55 };
  const replayBounds = { x: 102, y: 107, width: 115, height: 44 };
  let sessionId = 101;
  let index: number | undefined;
  let resolveReady!: () => void;
  let rejectMove!: (error: Error) => void;
  let holdFirstMove = true;
  native.invoke
    .mockReset()
    .mockImplementation(
      (command: string, args?: { history?: { action: string } }) => {
        if (command === "selection_init")
          return Promise.resolve({
            sessionId,
            desktop,
            initialCursor: { x: 0, y: 25 },
            ...(index === undefined
              ? {
                  displays: [{ ...desktop, pngBase64: "original-live" }],
                  initialRegion: draft,
                  historyAvailable: true,
                  annotationPreferences: {
                    ...DEFAULT_ANNOTATION_PREFERENCES,
                    defaultMenu: "shape",
                  },
                  ...(sessionId !== 101 && {
                    refreshFrom: 104,
                    refreshAnnotationUpdates: [{ lineWidth: 12 }],
                  }),
                }
              : {
                  displays: [
                    { ...replayBounds, pngBase64: `history-frame-${index}` },
                  ],
                  historyReplay: true,
                  historyScreen: desktop,
                  historyPosition: { index, total: 2 },
                }),
          });
        if (command === "selection_ready" && sessionId === 102)
          return new Promise<void>((resolve) => {
            resolveReady = resolve;
          });
        if (
          command === "selection_finish" &&
          args?.history?.action === "older" &&
          holdFirstMove
        ) {
          holdFirstMove = false;
          return new Promise<void>((_resolve, reject) => {
            rejectMove = reject;
          });
        }
        return Promise.resolve();
      },
    );
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  const surface = () =>
    container.querySelector<HTMLDivElement>(".selection-overlay")!;
  const view = () =>
    container.querySelector<HTMLImageElement>(".selection-background img")!.src;
  const button = (label: string) =>
    [...container.querySelectorAll("button")].find(
      (element) => element.textContent?.trim() === label,
    )!;
  const finishes = () =>
    native.invoke.mock.calls.filter(
      ([command]) => command === "selection_finish",
    );
  const lineWidth = () =>
    container.querySelector<HTMLInputElement>('[aria-label="标注线宽"]')!;
  const key = (
    value: string,
    modifiers: KeyboardEventInit = {},
    target: EventTarget = surface(),
  ) =>
    act(async () => {
      target.dispatchEvent(
        new KeyboardEvent("keydown", {
          key: value,
          cancelable: true,
          bubbles: true,
          ...modifiers,
        }),
      );
    });
  const loadNext = async (id: number, nextIndex?: number) => {
    const clearToken = String(id);
    await act(async () => publish({ payload: { clearToken } }));
    expect(container.querySelector(".selection-background img")).toBeNull();
    expect(native.invoke).toHaveBeenCalledWith("selection_cleared", {
      clearToken,
    });
    index = nextIndex;
    sessionId = id;
    await act(async () => publish({ payload: id }));
  };
  const replayAction = (id: number, action: "older" | "newer" | "return") => [
    "selection_finish",
    {
      sessionId: id,
      selection: null,
      failed: false,
      history: { action, region: null, annotationUpdates: [] },
    },
  ];
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    await act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(lineWidth(), "12");
      lineWidth().dispatchEvent(new Event("input", { bubbles: true }));
    });
    await key(",");
    expect(finishes()[0]).toEqual([
      "selection_finish",
      {
        sessionId: 101,
        selection: null,
        failed: false,
        history: {
          action: "show",
          region: draft,
          annotationUpdates: [{ lineWidth: 12 }],
        },
      },
    ]);

    await loadNext(102, 0);
    expect(surface().getAttribute("aria-label")).toBe("截图回放");
    expect(document.activeElement).toBe(surface());
    expect(surface().textContent).toContain("第 1 张，共 2 张");
    expect(view()).toContain("history-frame-0");
    expect(button("较旧的截图").disabled).toBe(true);
    await key(",");
    expect(finishes()).toHaveLength(1);
    await act(async () => resolveReady());
    expect(button("较旧的截图").disabled).toBe(false);
    expect(button("较新的截图").disabled).toBe(true);
    await key(",", { ctrlKey: true });
    expect(finishes()).toHaveLength(1);

    const older = button("较旧的截图");
    const returnToLive = button("返回当前画面");
    await act(async () => older.focus());
    await key(",", {}, older);
    expect(finishes()[1]).toEqual(replayAction(102, "older"));
    expect(surface().querySelector('[role="status"]')?.textContent).toBe(
      "正在载入较旧的截图…",
    );
    expect(document.activeElement).toBe(older);
    expect(older.disabled).toBe(false);
    expect(older.getAttribute("aria-disabled")).toBe("true");
    expect(returnToLive.disabled).toBe(false);
    expect(returnToLive.getAttribute("aria-disabled")).toBe("true");
    await act(async () => {
      older.click();
      returnToLive.click();
    });
    await key(".");
    await key(",", { repeat: true });
    await key("Escape");
    expect(finishes()).toHaveLength(2);
    await act(async () => rejectMove(new Error("暂时未能读取较旧的截图")));
    expect(surface().querySelector('[role="alert"]')?.textContent).toContain(
      "暂时未能读取较旧的截图",
    );
    expect(view()).toContain("history-frame-0");
    expect(document.activeElement).toBe(older);
    expect(older.getAttribute("aria-disabled")).toBeNull();
    expect(returnToLive.getAttribute("aria-disabled")).toBeNull();
    await act(async () => older.click());
    expect(finishes()[2]).toEqual(replayAction(102, "older"));
    expect(surface().querySelector('[role="alert"]')).toBeNull();

    await loadNext(103, 1);
    expect(surface().textContent).toContain("第 2 张，共 2 张");
    expect(view()).toContain("history-frame-1");
    expect(button("较旧的截图").disabled).toBe(true);
    expect(button("较新的截图").disabled).toBe(false);
    await key(",");
    const repeated = new KeyboardEvent("keydown", {
      key: "Enter",
      repeat: true,
      bubbles: true,
      cancelable: true,
    });
    await act(async () => button("返回当前画面").dispatchEvent(repeated));
    expect(repeated.defaultPrevented).toBe(true);
    expect(finishes()).toHaveLength(3);
    await key(".");
    expect(finishes()[3]).toEqual(replayAction(103, "newer"));
    expect(surface().querySelector('[role="status"]')?.textContent).toBe(
      "正在载入较新的截图…",
    );

    await loadNext(104, 0);
    await key(".");
    expect(finishes()[4]).toEqual(replayAction(104, "return"));
    expect(surface().querySelector('[role="status"]')?.textContent).toBe(
      "正在返回当前画面…",
    );
    await loadNext(105);
    expect(view()).toContain("original-live");
    expect(lineWidth().value).toBe("12");
    expect(container.querySelector(".selection-status")?.textContent).toContain(
      "20, 27；77 × 55",
    );
    expect(finishes()).toHaveLength(5);
  } finally {
    await act(async () => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
  }
});

it.each([false, true])(
  "refreshes the committed area without publishing and resumes the draft (fallback=%s)",
  async (refreshFailed) => {
    vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
    HTMLImageElement.prototype.decode = () => Promise.resolve();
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
    let publish!: (event: { payload: number | { clearToken: string } }) => void;
    native.listen.mockImplementation(
      async (_name: string, listener: typeof publish) => {
        publish = listener;
        return () => {};
      },
    );
    const desktop = { x: -200, y: -50, width: 400, height: 200 };
    const region = { x: -25, y: -30, width: 10, height: 12 };
    const newestRegion = { x: 35, y: 10, width: 20, height: 15 };
    const makeInfo = (sessionId: number, pngBase64: string) => ({
      sessionId,
      desktop,
      displays: [{ ...desktop, pngBase64 }],
      initialCursor: { x: 120, y: 100 },
      initialRegion: region,
      previousRegion: newestRegion,
      previousRegions: [newestRegion, region],
      annotationPreferences: {
        ...DEFAULT_ANNOTATION_PREFERENCES,
        defaultMenu: "shape",
      },
    });
    let sessionId = 61;
    let ready!: () => void;
    let failStale!: (error: Error) => void;
    const firstReady = new Promise<void>((done) => {
      ready = done;
    });
    native.invoke.mockReset().mockImplementation((command: string) => {
      if (command === "selection_init") {
        if (sessionId === 61) return Promise.resolve(makeInfo(61, "old-frame"));
        if (sessionId === 62)
          return new Promise((_, reject) => {
            failStale = reject;
          });
        return Promise.resolve({
          ...makeInfo(63, refreshFailed ? "old-frame" : "fresh-frame"),
          refreshFrom: 61,
          refreshFailed,
          refreshAnnotationUpdates: [{ lineWidth: 12 }],
        });
      }
      if (command === "selection_ready" && sessionId === 61) return firstReady;
      if (command === "selection_toolbar_layout")
        return Promise.resolve({
          window: [-200, -50, 400, 200],
          image: [175, 20, 10, 12],
          toolbar: [12, 38, 380, 36],
          panel: [12, 76, 380, 58],
          unitsPerPoint: 1,
        });
      return Promise.resolve();
    });
    const container = document.createElement("div");
    document.body.append(container);
    const root = createRoot(container);
    const surface = () =>
      container.querySelector<HTMLDivElement>(".selection-overlay")!;
    const lineWidth = () =>
      container.querySelector<HTMLInputElement>(
        'input[aria-label="标注线宽"]',
      )!;
    const status = () =>
      container.querySelector(".selection-status")?.textContent;
    const finishes = () =>
      native.invoke.mock.calls.filter(
        ([command]) => command === "selection_finish",
      );
    async function key(
      value: string,
      target: EventTarget = surface(),
      modifiers: KeyboardEventInit = {},
    ) {
      const event = new KeyboardEvent("keydown", {
        key: value,
        bubbles: true,
        cancelable: true,
        ...modifiers,
      });
      await act(async () => target.dispatchEvent(event));
      return event;
    }
    try {
      await act(async () => root.render(createElement(SelectionWindow)));
      expect((await key("F5", window)).defaultPrevented).toBe(true);
      expect(finishes()).toHaveLength(0);
      await act(async () => ready());
      await key("r");
      expect(status()).toContain("35, 10；20 × 15");
      await key("r");
      expect(status()).toContain("-25, -30；10 × 12");
      await key("d");
      const modal = container.querySelector<HTMLDialogElement>("dialog[open]")!;
      expect(
        (await key("F5", modal.querySelector("input")!)).defaultPrevented,
      ).toBe(true);
      expect(finishes()).toHaveLength(0);
      await act(async () =>
        modal.dispatchEvent(new Event("cancel", { cancelable: true })),
      );
      await act(async () => {
        Object.getOwnPropertyDescriptor(
          HTMLInputElement.prototype,
          "value",
        )!.set!.call(lineWidth(), "12");
        lineWidth().dispatchEvent(new Event("input", { bubbles: true }));
        lineWidth().focus();
      });
      expect(
        (await key("F5", lineWidth(), { repeat: true })).defaultPrevented,
      ).toBe(true);
      expect((await key("R", window, { ctrlKey: true })).defaultPrevented).toBe(
        true,
      );
      expect(finishes()).toHaveLength(0);
      expect((await key("F5", lineWidth())).defaultPrevented).toBe(true);
      expect(finishes()).toEqual([
        [
          "selection_finish",
          {
            sessionId: 61,
            selection: null,
            failed: false,
            refresh: { region, annotationUpdates: [{ lineWidth: 12 }] },
          },
        ],
      ]);
      expect((await key("F5", window)).defaultPrevented).toBe(true);
      expect(finishes()).toHaveLength(1);
      await act(async () => publish({ payload: { clearToken: "31" } }));
      expect(native.invoke).toHaveBeenCalledWith("selection_cleared", {
        clearToken: "31",
      });
      expect((await key("F5", window)).defaultPrevented).toBe(true);
      sessionId = 62;
      await act(async () => publish({ payload: sessionId }));
      sessionId = 63;
      await act(async () => publish({ payload: sessionId }));
      await act(async () => failStale(new Error("old initialization")));
      expect(lineWidth().value).toBe("12");
      expect(
        container
          .querySelector(".selection-background img")
          ?.getAttribute("src"),
      ).toContain(refreshFailed ? "old-frame" : "fresh-frame");
      expect(container.querySelector('[role="alert"]')?.textContent ?? "").toBe(
        refreshFailed ? "未能刷新冻结画面，已保留上次画面。" : "",
      );
      expect(status()).toContain("-25, -30；10 × 12");
      await key("R", surface(), { shiftKey: true });
      expect(status()).toContain("35, 10；20 × 15");
      await key("r");
      expect(status()).toContain("-25, -30；10 × 12");
      expect(finishes()).toHaveLength(1);
      expect(native.invoke).not.toHaveBeenCalledWith(
        "save_annotation_preferences",
        expect.anything(),
      );
      await key("Enter");
      expect(finishes()[1]).toEqual([
        "selection_finish",
        {
          sessionId: 63,
          selection: {
            start: { x: -25, y: -30 },
            end: { x: -15, y: -18 },
            annotationUpdates: [{ lineWidth: 12 }],
          },
          failed: false,
        },
      ]);
    } finally {
      await act(async () => root.unmount());
      container.remove();
      vi.unstubAllGlobals();
      Reflect.deleteProperty(HTMLDialogElement.prototype, "showModal");
      Reflect.deleteProperty(HTMLDialogElement.prototype, "close");
    }
  },
);

it("opens an authorized custom region as an editable draft and recovers when a later layout invalidates the region", async () => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  let publish!: (event: { payload: number }) => void;
  native.listen.mockImplementation(
    async (_name: string, listener: typeof publish) => {
      publish = listener;
      return () => {};
    },
  );
  let ready!: () => void;
  const firstReady = new Promise<void>((done) => {
    ready = done;
  });
  const desktop = { x: -200, y: -50, width: 400, height: 200 };
  const initialRegion = { x: -25, y: -30, width: 10, height: 12 };
  let sessionId = 31;
  native.invoke.mockReset().mockImplementation((command: string) => {
    if (command === "selection_init")
      return Promise.resolve({
        sessionId,
        desktop,
        displays: [{ ...desktop, pngBase64: "capture" }],
        initialCursor: { x: 120, y: 100 },
        windows: [desktop],
        ...(sessionId === 31
          ? { initialRegion }
          : { initialRegionUnavailable: true }),
      });
    if (command === "selection_ready" && sessionId === 31) return firstReady;
    if (command === "selection_toolbar_layout")
      return Promise.resolve({
        window: [-200, -50, 400, 200],
        image: [175, 20, 10, 12],
        toolbar: [12, 38, 380, 36],
        panel: [12, 76, 380, 58],
        unitsPerPoint: 1,
      });
    return Promise.resolve();
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  const surface = () =>
    container.querySelector<HTMLDivElement>(".selection-overlay")!;
  const key = async (value: string) =>
    act(async () =>
      surface().dispatchEvent(
        new KeyboardEvent("keydown", { key: value, bubbles: true }),
      ),
    );
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    expect(surface().dataset.adjusting).toBe("true");
    expect(container.querySelector(".selection-status")?.textContent).toContain(
      "-25, -30；10 × 12",
    );
    expect(native.invoke).not.toHaveBeenCalledWith(
      "selection_toolbar_layout",
      expect.anything(),
    );
    expect(native.invoke).not.toHaveBeenCalledWith(
      "selection_finish",
      expect.anything(),
    );
    await act(async () => ready());
    expect(native.invoke).toHaveBeenCalledWith("selection_toolbar_layout", {
      sessionId: 31,
      area: initialRegion,
    });
    expect(container.querySelector(".selection-toolbar")).not.toBeNull();
    await key("ArrowRight");
    await key("Enter");
    expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
      sessionId: 31,
      selection: { start: { x: -24, y: -30 }, end: { x: -14, y: -18 } },
      failed: false,
    });

    sessionId = 32;
    await act(async () => publish({ payload: sessionId }));
    expect(surface().dataset.adjusting).toBe("false");
    expect(whiteboardButtons(container)).toHaveLength(0);
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "请重新框选",
    );
    await key("Enter");
    expect(surface().dataset.adjusting).toBe("true");
    await key("Escape");
    expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
      sessionId: 32,
      selection: null,
      failed: false,
    });
  } finally {
    await act(async () => root.unmount());
    container.remove();
  }
});

it("keeps named geometry across capture sessions and rejects loading it on a changed layout", async () => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  const width = vi
    .spyOn(HTMLImageElement.prototype, "naturalWidth", "get")
    .mockReturnValue(40);
  const height = vi
    .spyOn(HTMLImageElement.prototype, "naturalHeight", "get")
    .mockReturnValue(20);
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
  let publish!: (event: { payload: number }) => void;
  native.listen.mockImplementation(
    async (_name: string, listener: typeof publish) => {
      publish = listener;
      return () => {};
    },
  );
  let sessionId = 41;
  let x = -20;
  native.invoke.mockReset().mockImplementation((command: string) => {
    const desktop = { x, y: -10, width: 20, height: 10 };
    return Promise.resolve(
      command === "selection_init"
        ? {
            sessionId,
            desktop,
            displays: [{ ...desktop, pngBase64: `image-${sessionId}` }],
            initialCursor: { x, y: -10 },
          }
        : undefined,
    );
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  async function open() {
    const surface = container.querySelector('[aria-label="截图区域选择"]')!;
    await act(async () =>
      surface.dispatchEvent(
        new KeyboardEvent("keydown", { key: "d", bubbles: true }),
      ),
    );
    return container.querySelector<HTMLDialogElement>("dialog[open]")!;
  }
  function button(dialog: HTMLDialogElement, label: string) {
    return [...dialog.querySelectorAll("button")].find(
      (candidate) => candidate.textContent === label,
    )!;
  }
  async function pick(dialog: HTMLDialogElement) {
    const select = dialog.querySelector<HTMLSelectElement>(
      ".selection-geometry-presets select",
    )!;
    await act(async () => {
      select.value = "代码";
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
    return select;
  }
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    const first = await open();
    const nameInput = first.querySelector<HTMLInputElement>(
      'input[name="presetName"]',
    )!;
    await act(async () => {
      const setValue = Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!;
      setValue.call(nameInput, "代码");
      nameInput.dispatchEvent(new Event("input", { bubbles: true }));
      first.querySelector<HTMLInputElement>('input[name="width"]')!.value =
        "12";
    });
    await act(async () => button(first, "保存预设").click());
    await act(async () => button(first, "取消").click());
    expect(native.invoke).not.toHaveBeenCalledWith(
      "selection_finish",
      expect.anything(),
    );

    sessionId++;
    await act(async () => publish({ payload: sessionId }));
    const second = await open();
    await pick(second);
    await act(async () => button(second, "载入").click());
    expect(
      second.querySelector<HTMLInputElement>('input[name="x"]')?.value,
    ).toBe("-20");
    expect(
      second.querySelector<HTMLInputElement>('input[name="width"]')?.value,
    ).toBe("12");
    await act(async () => button(second, "应用选区").click());
    const surface = container.querySelector('[aria-label="截图区域选择"]')!;
    await act(async () =>
      surface.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Enter", bubbles: true }),
      ),
    );
    expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
      sessionId,
      selection: { start: { x: -20, y: -10 }, end: { x: -8, y: 0 } },
      failed: false,
    });

    sessionId++;
    x = -30;
    await act(async () => publish({ payload: sessionId }));
    const changed = await open();
    const list = await pick(changed);
    expect(list.selectedOptions[0]?.textContent).toContain("布局不同");
    expect(button(changed, "载入").disabled).toBe(true);
    expect(button(changed, "删除").disabled).toBe(false);
  } finally {
    await act(async () => root.unmount());
    container.remove();
    width.mockRestore();
    height.mockRestore();
    Reflect.deleteProperty(HTMLDialogElement.prototype, "showModal");
    Reflect.deleteProperty(HTMLDialogElement.prototype, "close");
  }
});

it("uses the saved magnifier snapshot and keeps temporary Alt local to the current capture", async () => {
  vi.stubGlobal("IS_REACT_ACT_ENVIRONMENT", true);
  const decode = Object.getOwnPropertyDescriptor(
    HTMLImageElement.prototype,
    "decode",
  );
  Object.defineProperty(HTMLImageElement.prototype, "decode", {
    configurable: true,
    writable: true,
    value: () => Promise.resolve(),
  });
  const width = vi
    .spyOn(HTMLImageElement.prototype, "naturalWidth", "get")
    .mockReturnValue(400);
  const height = vi
    .spyOn(HTMLImageElement.prototype, "naturalHeight", "get")
    .mockReturnValue(240);
  const drawImage = vi.fn();
  const canvas = vi
    .spyOn(HTMLCanvasElement.prototype, "getContext")
    .mockReturnValue({
      clearRect: vi.fn(),
      drawImage,
      getImageData: () => ({ data: Uint8ClampedArray.of(18, 52, 86, 255) }),
    } as unknown as CanvasRenderingContext2D);
  const desktop = { x: 0, y: 0, width: 400, height: 240 };
  let sessionId = 92;
  let visibility: MagnifierPreferences["visibility"] = "automatic";
  let announce!: (event: { payload: number }) => void;
  let ready!: () => void;
  const initialReady = new Promise<void>((resolve) => {
    ready = resolve;
  });
  native.listen.mockImplementation(async (event, callback) => {
    if (event === "pinora://selection-session") announce = callback;
    return () => {};
  });
  native.invoke.mockReset().mockImplementation(async (command: string) => {
    if (command === "selection_ready" && sessionId === 92) return initialReady;
    if (command === "selection_init")
      return {
        sessionId,
        desktop,
        displays: [{ ...desktop, pngBase64: "snapshot" }],
        initialCursor: { x: 20, y: 30 },
        initialRegion: { x: 10, y: 10, width: 65, height: 60 },
        magnifierPreferences: {
          ...DEFAULT_MAGNIFIER_PREFERENCES,
          visibility,
          gridSize: 15,
          size: "custom",
          pixelScale: 6,
          marker: "crosshair",
          gridLines: true,
          showCoordinates: true,
          usageTips: "hide",
        },
      };
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  const surface = () =>
    container.querySelector<HTMLDivElement>(".selection-overlay")!;
  const lens = () =>
    container.querySelector<HTMLDivElement>(".selection-magnifier");
  const controls = () =>
    container.querySelector(".selection-magnifier-controls");
  const trigger = () =>
    [...container.querySelectorAll("button")].find(
      (button) => button.textContent === "像素放大镜",
    );
  const key = (
    key: string,
    options: KeyboardEventInit = {},
    target: HTMLElement = surface(),
    type = "keydown",
  ) =>
    act(async () =>
      target.dispatchEvent(
        new KeyboardEvent(type, { key, bubbles: true, ...options }),
      ),
    );
  const nextCapture = (mode: MagnifierPreferences["visibility"]) =>
    act(async () => {
      visibility = mode;
      announce({ payload: ++sessionId });
    });
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    expect(lens()).toBeNull();
    expect(trigger()).toBeUndefined();
    await act(async () => ready());
    expect(trigger()?.getAttribute("aria-pressed")).toBe("true");
    expect(lens()?.querySelector("canvas")?.width).toBe(15);
    expect(lens()?.style.getPropertyValue("--magnifier-tile-size")).toBe(
      "90px",
    );
    expect(
      lens()?.querySelector(
        '[data-marker="crosshair"] .selection-magnifier-grid-lines',
      ),
    ).not.toBeNull();
    expect(
      lens()?.querySelector(".selection-magnifier-coordinates")?.textContent,
    ).toContain("X 20 pt");
    expect(lens()?.textContent).not.toContain("Alt+方向键");
    const grid = controls()!.querySelector<HTMLSelectElement>(
      ".selection-magnifier-grid select",
    )!;
    await act(async () => {
      grid.value = "5";
      grid.dispatchEvent(new Event("change", { bubbles: true }));
    });
    expect(lens()?.querySelector("canvas")?.width).toBe(5);
    await key("m");
    expect(lens()).toBeNull();
    await key("m");
    expect(lens()?.querySelector("canvas")?.width).toBe(5);

    await nextCapture("manual");
    expect(lens()).toBeNull();
    const formatControl = container.querySelector<HTMLSelectElement>(
      ".selection-measurement-unit select",
    )!;
    await key("Alt", { altKey: true }, formatControl);
    expect(lens()).toBeNull();
    await key("Alt", { altKey: true, ctrlKey: true, code: "AltRight" });
    await key("Alt", { altKey: true, isComposing: true });
    expect(lens()).toBeNull();

    const selectionBefore =
      container.querySelector(".selection-status")?.textContent;
    await key("Alt", { altKey: true, code: "AltLeft" });
    expect(lens()?.querySelector("canvas")?.width).toBe(15);
    expect(controls()).toBeNull();
    expect(trigger()?.getAttribute("aria-pressed")).toBe("false");
    await key("ArrowRight", { altKey: true });
    expect(drawImage.mock.lastCall?.[1]).toBe(14);
    expect(container.querySelector(".selection-status")?.textContent).toBe(
      selectionBefore,
    );
    await key("ç", { code: "KeyC", altKey: true });
    expect(native.invoke).toHaveBeenCalledWith("selection_copy_color", {
      sessionId,
      rgb: [18, 52, 86],
      format: "hex",
    });
    await key("Alt", {}, trigger()!, "keyup");
    expect(lens()).toBeNull();
    await key("Alt", { altKey: true });
    expect(lens()).not.toBeNull();
    await act(async () => window.dispatchEvent(new Event("blur")));
    expect(lens()).toBeNull();
    await key("m");
    expect(controls()).not.toBeNull();
    await key("Alt", {}, trigger()!, "keyup");
    expect(lens()).not.toBeNull();

    await nextCapture("disabled");
    await key("m");
    await key("Alt", { altKey: true });
    await key("ç", { code: "KeyC", altKey: true });
    expect(trigger()).toBeUndefined();
    expect(lens()).toBeNull();
    expect(controls()).toBeNull();
    expect(
      native.invoke.mock.calls.filter(
        ([command]) => command === "selection_copy_color",
      ),
    ).toHaveLength(1);
    expect(
      native.invoke.mock.calls.some(
        ([command]) =>
          command === "save_settings" ||
          command === "save_annotation_preferences",
      ),
    ).toBe(false);
  } finally {
    await act(async () => root.unmount());
    container.remove();
    canvas.mockRestore();
    width.mockRestore();
    height.mockRestore();
    if (decode)
      Object.defineProperty(HTMLImageElement.prototype, "decode", decode);
    else Reflect.deleteProperty(HTMLImageElement.prototype, "decode");
    vi.unstubAllGlobals();
  }
});

it("uses frozen source pixels for the magnifier and exact geometry inputs", async () => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  const originalWidth = vi
    .spyOn(HTMLImageElement.prototype, "naturalWidth", "get")
    .mockReturnValue(40);
  const originalHeight = vi
    .spyOn(HTMLImageElement.prototype, "naturalHeight", "get")
    .mockReturnValue(20);
  const drawImage = vi.fn();
  const getImageData = vi.fn().mockReturnValue({
    data: Uint8ClampedArray.of(18, 52, 86, 255),
  });
  const context = vi
    .spyOn(HTMLCanvasElement.prototype, "getContext")
    .mockReturnValue({
      clearRect: vi.fn(),
      drawImage,
      getImageData,
    } as unknown as CanvasRenderingContext2D);
  native.listen.mockResolvedValue(() => {});
  native.invoke.mockReset();
  let nextColorCopy: Promise<void> | undefined;
  const delayColorCopy = () => {
    let resolve!: () => void;
    let reject!: (cause: string) => void;
    nextColorCopy = new Promise<void>((complete, fail) => {
      resolve = complete;
      reject = fail;
    });
    return { resolve, reject };
  };
  native.invoke.mockImplementation((command: string) => {
    if (command === "selection_copy_color" && nextColorCopy) {
      const response = nextColorCopy;
      nextColorCopy = undefined;
      return response;
    }
    const desktop = { x: -20, y: 0, width: 20, height: 10 };
    return Promise.resolve(
      command === "selection_init"
        ? {
            sessionId: 23,
            desktop,
            initialCursor: { x: -20, y: 0 },
            pickerLowercaseHex: true,
            displays: [{ ...desktop, pngBase64: "snapshot" }],
          }
        : undefined,
    );
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    const surface = container.querySelector<HTMLDivElement>('[role="dialog"]')!;
    const gridControl = () =>
      container.querySelector<HTMLSelectElement>(
        ".selection-magnifier-grid select",
      );
    const visibleCanvas = () =>
      container.querySelector<HTMLCanvasElement>(".selection-magnifier canvas");
    async function chooseGrid(size: number) {
      const picker = gridControl()!;
      await act(async () => {
        picker.focus();
        picker.value = String(size);
        picker.dispatchEvent(new Event("change", { bubbles: true }));
      });
      expect(document.activeElement).toBe(picker);
      expect(visibleCanvas()).toMatchObject({ width: size, height: size });
      expect(
        visibleCanvas()?.parentElement?.style.getPropertyValue(
          "--magnifier-grid-size",
        ),
      ).toBe(String(size));
      expect(getImageData).toHaveBeenLastCalledWith(
        (size - 1) / 2,
        (size - 1) / 2,
        1,
        1,
      );
    }
    async function key(
      value: string,
      altKey = false,
      target: HTMLElement = surface,
    ) {
      await act(async () =>
        target.dispatchEvent(
          new KeyboardEvent("keydown", { key: value, altKey, bubbles: true }),
        ),
      );
    }
    expect(context).not.toHaveBeenCalled();
    expect(gridControl()).toBeNull();
    await key("m");
    const picker = gridControl()!;
    expect(picker.labels?.[0]?.textContent).toContain("放大镜网格");
    expect([...picker.options].map((option) => option.textContent)).toEqual([
      "5 × 5",
      "9 × 9",
      "15 × 15",
    ]);
    expect(picker.value).toBe("9");
    expect(visibleCanvas()).toMatchObject({ width: 9, height: 9 });
    expect(
      container.querySelector('[aria-label="像素放大镜"]')?.textContent,
    ).toContain("#123456");
    expect(drawImage).toHaveBeenLastCalledWith(
      container.querySelector("img"),
      0,
      0,
      5,
      5,
      4,
      4,
      5,
      5,
    );
    await chooseGrid(5);
    expect(drawImage).toHaveBeenLastCalledWith(
      container.querySelector("img"),
      0,
      0,
      3,
      3,
      2,
      2,
      3,
      3,
    );
    await chooseGrid(15);
    expect(drawImage).toHaveBeenLastCalledWith(
      container.querySelector("img"),
      0,
      0,
      8,
      8,
      7,
      7,
      8,
      8,
    );
    const controls = container.querySelector<HTMLDivElement>(
      ".selection-magnifier-controls",
    )!;
    const [, size, marker] = controls.querySelectorAll("select");
    const lines = controls.querySelector<HTMLInputElement>(
      'input[type="checkbox"]',
    )!;
    const tile = () => visibleCanvas()?.parentElement;
    const pixelReads = getImageData.mock.calls.length;
    expect(size.value).toBe("standard");
    expect(marker.value).toBe("outline");
    expect(lines.checked).toBe(false);
    await act(async () => {
      size.value = "large";
      size.dispatchEvent(new Event("change", { bubbles: true }));
      marker.value = "crosshair";
      marker.dispatchEvent(new Event("change", { bubbles: true }));
      lines.click();
    });
    expect(tile()?.dataset.marker).toBe("crosshair");
    expect(
      tile()?.querySelector(".selection-magnifier-grid-lines"),
    ).not.toBeNull();
    expect(visibleCanvas()).toMatchObject({ width: 15, height: 15 });
    expect(getImageData).toHaveBeenCalledTimes(pixelReads);
    await act(async () => {
      size.value = "custom";
      size.dispatchEvent(new Event("change", { bubbles: true }));
    });
    const scale = [...controls.querySelectorAll("select")].find((select) =>
      select.labels?.[0]?.textContent?.includes("每格显示像素"),
    )!;
    const [, coordinates, usageTips] =
      controls.querySelectorAll<HTMLInputElement>('input[type="checkbox"]');
    expect([...scale.options].map((option) => Number(option.value))).toEqual(
      Array.from({ length: 15 }, (_, index) => index + 4),
    );
    const selectsBefore = native.invoke.mock.calls.filter(
      ([command]) => command === "selection_finish",
    ).length;
    await act(async () => {
      scale.focus();
      scale.value = "15";
      scale.dispatchEvent(new Event("change", { bubbles: true }));
      coordinates.click();
      usageTips.click();
    });
    expect(scale.value).toBe("15");
    expect(controls.querySelector("canvas")).toBeNull();
    expect(visibleCanvas()).toMatchObject({ width: 15, height: 15 });
    expect(getImageData).toHaveBeenCalledTimes(pixelReads);
    expect(
      container.querySelector(".selection-magnifier-coordinates")?.textContent,
    ).toContain("X -20 pt");
    await key("Enter", false, scale);
    await key("ArrowDown", false, scale);
    expect(
      native.invoke.mock.calls.filter(
        ([command]) => command === "selection_finish",
      ),
    ).toHaveLength(selectsBefore);
    await act(async () => marker.focus());
    await key("h", false, marker);
    expect(
      container.querySelector(".selection-magnifier-color")?.textContent,
    ).toBe("rgb(18, 52, 86)");
    await act(async () => lines.focus());
    await key("h", false, lines);
    expect(
      container.querySelector(".selection-magnifier-color")?.textContent,
    ).toBe("#123456");
    surface.focus();
    await key("ArrowRight", true);
    expect(drawImage).toHaveBeenLastCalledWith(
      container.querySelector("img"),
      0,
      0,
      9,
      8,
      6,
      7,
      9,
      8,
    );
    expect(container.querySelector('[role="status"]')?.textContent).toContain(
      "光标 -20, 0",
    );
    picker.focus();
    await key("h", false, picker);
    getImageData.mockClear();
    drawImage.mockClear();
    await act(async () => scale.focus());
    await key("c", false, scale);
    expect(native.invoke).toHaveBeenCalledWith("selection_copy_color", {
      sessionId: 23,
      rgb: [18, 52, 86],
      format: "rgb",
    });
    expect(document.activeElement).toBe(scale);
    expect(getImageData).toHaveBeenNthCalledWith(1, 4, 4, 1, 1);
    expect(drawImage).toHaveBeenNthCalledWith(
      1,
      container.querySelector("img"),
      0,
      0,
      6,
      5,
      3,
      4,
      6,
      5,
    );
    expect(
      container.querySelector(".selection-magnifier-feedback")?.textContent,
    ).toBe("已复制 rgb(18, 52, 86)");
    const format = controls.querySelector<HTMLSelectElement>(
      '[aria-label="放大镜颜色格式"]',
    )!;
    expect([...format.options].map((option) => option.textContent)).toEqual([
      "HEX",
      "RGB",
      "HSV",
      "HSL",
      "HSI",
    ]);
    const readout = () =>
      container.querySelector(".selection-magnifier-color")?.textContent;
    const copies = () =>
      native.invoke.mock.calls.filter(
        ([command]) => command === "selection_copy_color",
      ).length;
    const chooseFormat = (value: string) =>
      act(async () => {
        format.focus();
        format.value = value;
        format.dispatchEvent(new Event("change", { bubbles: true }));
      });
    await chooseFormat("hsv");
    expect(readout()).toBe("hsv(210°, 79.1%, 33.7%)");
    const copiesBefore = copies();
    const samplesBefore = getImageData.mock.calls.length;
    await key("c", false, format);
    await key("h", false, format);
    await key("ArrowRight", true, format);
    await act(async () =>
      format.dispatchEvent(
        new KeyboardEvent("keyup", {
          key: "ArrowRight",
          altKey: true,
          bubbles: true,
        }),
      ),
    );
    expect(format.value).toBe("hsv");
    expect(copies()).toBe(copiesBefore);
    expect(getImageData).toHaveBeenCalledTimes(samplesBefore);
    const copy = controls.querySelector<HTMLButtonElement>(
      'button[aria-keyshortcuts="C"]',
    )!;
    const delayedSuccess = delayColorCopy();
    await act(async () => {
      copy.focus();
      copy.click();
    });
    expect(document.activeElement).toBe(copy);
    expect(copy.disabled).toBe(false);
    expect(copy.getAttribute("aria-disabled")).toBe("true");
    expect(native.invoke).toHaveBeenCalledWith("selection_copy_color", {
      sessionId: 23,
      rgb: [18, 52, 86],
      format: "hsv",
    });
    await act(async () => copy.click());
    await key("c", false, copy);
    expect(copies()).toBe(copiesBefore + 1);
    await act(async () => delayedSuccess.resolve());
    expect(copy.hasAttribute("aria-disabled")).toBe(false);
    expect(document.activeElement).toBe(copy);
    expect(
      container.querySelector(".selection-magnifier-feedback")?.textContent,
    ).toBe("已复制 hsv(210°, 79.1%, 33.7%)");
    await chooseFormat("hsi");
    expect(readout()).toBe("hsi(210°, 65.4%, 20.4%)");
    const delayedFailure = delayColorCopy();
    await act(async () => {
      copy.focus();
      copy.click();
    });
    expect(copy.disabled).toBe(false);
    expect(copy.getAttribute("aria-disabled")).toBe("true");
    await act(async () => delayedFailure.reject("颜色复制失败"));
    expect(document.activeElement).toBe(copy);
    expect(copy.hasAttribute("aria-disabled")).toBe(false);
    expect(
      container.querySelector(".selection-magnifier-feedback")?.textContent,
    ).toBe("颜色复制失败");
    await key("c", false, copy);
    expect(native.invoke).toHaveBeenCalledWith("selection_copy_color", {
      sessionId: 23,
      rgb: [18, 52, 86],
      format: "hsi",
    });
    expect(
      container.querySelector(".selection-magnifier-feedback")?.textContent,
    ).toBe("已复制 hsi(210°, 65.4%, 20.4%)");
    await chooseFormat("hsl");
    expect(readout()).toBe("hsl(210deg, 65.4%, 20.4%)");
    await act(async () => copy.click());
    expect(native.invoke).toHaveBeenLastCalledWith("selection_copy_color", {
      sessionId: 23,
      rgb: [18, 52, 86],
      format: "hsl",
    });
    expect(
      container.querySelector(".selection-magnifier-feedback")?.textContent,
    ).toBe("已复制 hsl(210deg, 65.4%, 20.4%)");
    getImageData.mockReturnValueOnce({
      data: Uint8ClampedArray.of(171, 205, 239, 255),
    });
    await key("h");
    expect(format.value).toBe("hex");
    expect(readout()).toBe("#abcdef");
    getImageData.mockReturnValueOnce({
      data: Uint8ClampedArray.of(171, 205, 239, 255),
    });
    await key("c");
    expect(native.invoke).toHaveBeenLastCalledWith("selection_copy_color", {
      sessionId: 23,
      rgb: [171, 205, 239],
      format: "hexLowercase",
    });
    expect(
      container.querySelector(".selection-magnifier-feedback")?.textContent,
    ).toBe("已复制 #abcdef");
    await key("m");
    expect(container.querySelector('[aria-label="像素放大镜"]')).toBeNull();
    expect(container.querySelector(".selection-magnifier-controls")).toBeNull();
    expect(gridControl()).toBeNull();
    await key(" ");
    await key("ArrowRight");
    await key("ArrowRight");
    await key("ArrowDown");
    await key("Enter");
    expect(container.querySelector(".selection-status")?.textContent).toContain(
      "2 × 1 pt；输出 4 × 2 px",
    );
    const units = container.querySelector<HTMLSelectElement>(
      ".selection-measurement-unit select",
    )!;
    expect(units.value).toBe("logical");
    await act(async () => {
      units.value = "px";
      units.dispatchEvent(new Event("change", { bubbles: true }));
    });
    expect(container.querySelector(".selection-status")?.textContent).toBe(
      "选区 -20, 0 pt；输出 4 × 2 px",
    );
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
    await key("d");
    const dialog = container.querySelector<HTMLDialogElement>("dialog[open]")!;
    const sizeUnit = dialog.querySelector<HTMLSelectElement>(
      'select[name="sizeUnit"]',
    )!;
    expect(sizeUnit.value).toBe("logical");
    await act(async () => {
      sizeUnit.value = "px";
      sizeUnit.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await act(async () => {
      for (const [name, value] of [
        ["width", "6"],
        ["height", "4"],
      ]) {
        const size = dialog.querySelector<HTMLInputElement>(
          `input[name="${name}"]`,
        )!;
        size.value = value;
        size.dispatchEvent(new Event("input", { bubbles: true }));
      }
      dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    });
    expect(container.querySelector("dialog")).toBeNull();
    expect(container.querySelector(".selection-status")?.textContent).toBe(
      "选区 -20, 0 pt；输出 6 × 4 px",
    );
    await key("Enter");
    expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
      sessionId: 23,
      selection: { start: { x: -20, y: 0 }, end: { x: -17, y: 2 } },
      failed: false,
    });
  } finally {
    await act(async () => root.unmount());
    container.remove();
    originalWidth.mockRestore();
    originalHeight.mockRestore();
    context.mockRestore();
    Reflect.deleteProperty(HTMLDialogElement.prototype, "showModal");
    Reflect.deleteProperty(HTMLDialogElement.prototype, "close");
  }
});

it("queries elements only after native readiness and isolates late responses across selection sessions", async () => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  vi.useFakeTimers();
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  native.invoke.mockReset();
  let listener!: (event: { payload: number }) => void;
  native.listen.mockImplementation(
    async (_name: string, handler: typeof listener) => {
      listener = handler;
      return () => {};
    },
  );
  let sessionId = 17;
  let ready!: () => void;
  let oldResult!: (
    value: { x: number; y: number; width: number; height: number }[],
  ) => void;
  const nativeReady = new Promise<void>((done) => {
    ready = done;
  });
  const desktop = { x: 0, y: 0, width: 400, height: 300 };
  native.invoke.mockImplementation(
    (command: string, args?: { sessionId: number }) => {
      if (command === "selection_init")
        return Promise.resolve({
          sessionId,
          desktop,
          elementDetection: true,
          windows: [desktop],
          initialCursor: {
            x: sessionId === 17 ? 100 : 120,
            y: sessionId === 17 ? 100 : 120,
          },
          displays: [{ ...desktop, pngBase64: "snapshot" }],
          border: { width: 2, color: "#ffffff" },
        });
      if (command === "selection_ready" && args?.sessionId === 17)
        return nativeReady;
      if (command === "selection_elements")
        return args?.sessionId === 17
          ? new Promise((done) => {
              oldResult = done;
            })
          : Promise.resolve([
              { x: 110, y: 110, width: 20, height: 20 },
              desktop,
            ]);
      if (command === "selection_toolbar_layout")
        return Promise.resolve({
          window: [10, 110, 380, 120],
          image: [100, 0, 20, 20],
          toolbar: [0, 26, 380, 36],
          panel: [0, 62, 380, 58],
          unitsPerPoint: 1,
        });
      return Promise.resolve();
    },
  );
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    await act(async () => vi.advanceTimersByTimeAsync(200));
    expect(
      native.invoke.mock.calls.some(
        ([command]) => command === "selection_elements",
      ),
    ).toBe(false);
    await act(async () => ready());
    await act(async () => vi.advanceTimersByTimeAsync(80));
    expect(native.invoke).toHaveBeenCalledWith("selection_elements", {
      sessionId: 17,
      point: { x: 100, y: 100 },
    });
    const ratio = () =>
      container.querySelector<HTMLSelectElement>(".selection-aspect select")!;
    await act(async () => {
      const select = ratio();
      select.value = "16:9";
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
    sessionId = 18;
    await act(async () => listener({ payload: sessionId }));
    await act(async () => vi.advanceTimersByTimeAsync(80));
    expect(ratio().value).toBe("16:9");
    expect(native.invoke).toHaveBeenCalledWith("selection_elements", {
      sessionId: 18,
      point: { x: 120, y: 120 },
    });
    await act(async () =>
      oldResult([{ x: 80, y: 80, width: 40, height: 40 }, desktop]),
    );
    expect(container.querySelector('[role="status"]')?.textContent).toContain(
      "110, 110；20 × 20",
    );
    await act(async () =>
      container
        .querySelector('[role="dialog"]')!
        .dispatchEvent(
          new KeyboardEvent("keydown", { key: "Enter", bubbles: true }),
        ),
    );
    expect(native.invoke).not.toHaveBeenCalledWith(
      "selection_finish",
      expect.anything(),
    );
    expect(native.invoke).toHaveBeenCalledWith("selection_toolbar_layout", {
      sessionId: 18,
      area: { x: 110, y: 110, width: 20, height: 20 },
    });
    expect(
      container.querySelector<HTMLElement>(".selection-toolbar .image-controls")
        ?.style.top,
    ).toBe("136px");
    await act(async () =>
      container
        .querySelector<HTMLButtonElement>(".selection-toolbar .primary")!
        .click(),
    );
    expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
      sessionId: 18,
      selection: { start: { x: 110, y: 110 }, end: { x: 130, y: 130 } },
      failed: false,
    });
    await act(async () => vi.advanceTimersByTimeAsync(400));
    expect(
      native.invoke.mock.calls.filter(
        ([command]) => command === "selection_elements",
      ),
    ).toHaveLength(2);
  } finally {
    await act(async () => root.unmount());
    container.remove();
    vi.useRealTimers();
  }
});

it.each([
  ["文字", "text", "none", undefined],
  ["椭圆", "ellipse", "shape", "形状选项"],
  ["局部放大", "magnify", "shape", "形状选项"],
  ["粗体", "text-bold", "text", "文字选项"],
  ["A B C", "step-uppercase", "step", "步骤标记选项"],
  ["完成", undefined, "shape", "形状选项"],
])("submits range once for %s", async (label, action, value, menu) => {
  Object.defineProperty(globalThis, "IS_REACT_ACT_ENVIRONMENT", {
    value: true,
    configurable: true,
  });
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  let publish!: (event: {
    payload: { dim: true } | { clearToken: string; completing?: boolean };
  }) => void;
  native.listen.mockImplementation(
    async (_event: string, listener: typeof publish) => {
      publish = listener;
      return () => {};
    },
  );
  native.invoke.mockImplementation((command: string) => {
    if (command === "selection_init")
      return Promise.resolve({
        sessionId: 7,
        annotationPreferences: {
          ...DEFAULT_ANNOTATION_PREFERENCES,
          defaultMenu: value,
          shapeColor: "#445566",
          lineWidth: 8,
        },
        border: { width: 5, color: "#ff0000" },
        desktop: { x: -2, y: 0, width: 4, height: 1 },
        displays: [{ x: -2, y: 0, width: 2, height: 1, pngBase64: "first" }],
        initialCursor: { x: -2, y: 0 },
      });
    return Promise.resolve();
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  await act(async () => root.render(createElement(SelectionWindow)));
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "first",
  );
  expect(native.invoke).toHaveBeenCalledWith(
    "selection_ready",
    expect.objectContaining({
      sessionId: 7,
      decodeMs: expect.any(Number),
      viewportMs: expect.any(Number),
    }),
  );
  const surface = container.querySelector<HTMLDivElement>('[role="dialog"]')!;
  surface.setPointerCapture = () => {};
  surface.getBoundingClientRect = () => ({
    left: 0,
    top: 0,
    width: 400,
    height: 100,
    right: 400,
    bottom: 100,
    x: 0,
    y: 0,
    toJSON() {},
  });
  await act(async () => {
    for (const [type, x, y] of [
      ["pointerdown", 0, 0],
      ["pointerup", 100, 100],
    ] as const) {
      surface.dispatchEvent(
        new MouseEvent(type, {
          button: 0,
          clientX: x,
          clientY: y,
          bubbles: true,
        }),
      );
    }
  });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "selection_finish",
    expect.anything(),
  );
  expect(container.querySelector(".selection-toolbar")).not.toBeNull();
  expect(
    container
      .querySelector('.selection-toolbar .annotation-tools[role="group"]')
      ?.getAttribute("aria-label"),
  ).toBe(menu);
  const lineWidth = () =>
    container.querySelector<HTMLInputElement>('[aria-label="标注线宽"]')!;
  const setInput = (input: HTMLInputElement, value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(
        HTMLInputElement.prototype,
        "value",
      )!.set!.call(input, value);
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });
  if (action === "ellipse") {
    const openColor = async () => {
      const trigger = container.querySelector<HTMLButtonElement>(
        'button[aria-label="标注颜色"]',
      )!;
      expect(trigger.textContent).toBe("");
      await act(async () => trigger.click());
      expect(
        surface.querySelector('.annotation-color-picker input[type="color"]'),
      ).toBeNull();
      return surface.querySelector<HTMLInputElement>(".annotation-color-hex")!;
    };
    expect(document.querySelector(".annotation-color-hex")).toBeNull();
    const color = await openColor();
    const enterColor = () =>
      act(async () =>
        color.dispatchEvent(
          new KeyboardEvent("keydown", { key: "Enter", bubbles: true }),
        ),
      );
    expect(color.type).toBe("text");
    expect(color.value).toBe("#445566");
    await act(async () => color.focus());
    await setInput(color, "#invalid");
    await enterColor();
    expect(color.value).toBe("#445566");
    expect(native.invoke).not.toHaveBeenCalledWith(
      "save_annotation_preferences",
      expect.anything(),
    );
    await act(async () => color.focus());
    await setInput(color, "FFFFFF");
    expect(color.value).toBe("FFFFFF");
    const adjustSelection = async () => {
      const pointer = (type: string) =>
        act(async () =>
          surface.dispatchEvent(
            new MouseEvent(type, {
              button: 0,
              clientX: 50,
              clientY: 50,
              bubbles: true,
            }),
          ),
        );
      await pointer("pointerdown");
      expect(container.querySelector(".selection-toolbar")).toBeNull();
      await pointer("pointerup");
    };
    await adjustSelection();
    const restoredColor = await openColor();
    expect(restoredColor.value).toBe("#ffffff");
    await act(async () =>
      restoredColor.dispatchEvent(
        new KeyboardEvent("keydown", {
          key: "Escape",
          bubbles: true,
          cancelable: true,
        }),
      ),
    );
    expect(document.querySelector(".annotation-color-picker")).toBeNull();
    expect(lineWidth().value).toBe("8");
    await act(async () => {
      for (const key of ["ArrowUp", "Enter"])
        lineWidth().dispatchEvent(
          new KeyboardEvent("keydown", { key, bubbles: true }),
        );
    });
    await setInput(lineWidth(), "11");
    await act(async () => lineWidth().focus());
    await setInput(lineWidth(), "100");
    expect(lineWidth().value).toBe("100");
    await adjustSelection();
    expect(lineWidth().value).toBe("64");
    const lineStyle = container.querySelector<HTMLSelectElement>(
      '[aria-label="标注线型"]',
    )!;
    expect(lineStyle.value).toBe("solid");
    await act(async () => {
      lineStyle.value = "dashed";
      lineStyle.dispatchEvent(new Event("change", { bubbles: true }));
    });
    expect(native.invoke).not.toHaveBeenCalledWith(
      "selection_finish",
      expect.anything(),
    );
  }
  if (!action) await setInput(lineWidth(), "12");
  await act(async () => {
    const tool = container.querySelector<HTMLButtonElement>(
      `[aria-label="${label}"]`,
    )!;
    tool.click();
    tool.click();
  });
  expect(native.invoke).not.toHaveBeenCalledWith(
    "save_annotation_preferences",
    expect.anything(),
  );
  expect(
    native.invoke.mock.calls.filter(
      ([command]) => command === "selection_finish",
    ),
  ).toEqual([
    [
      "selection_finish",
      {
        sessionId: 7,
        selection: {
          start: { x: -2, y: 0 },
          end: { x: -1, y: 1 },
          ...(action && { action }),
          ...(action === "ellipse" && {
            annotationUpdates: [
              { shapeColors: { arrow: "#ffffff" } },
              { lineWidth: 64 },
              { lineStyle: "dashed" },
            ],
          }),
          ...(!action && { annotationUpdates: [{ lineWidth: 12 }] }),
        },
        failed: false,
      },
    ],
  ]);
  expect(
    container.querySelector(".selection-mask path")?.getAttribute("d"),
  ).toBe("M0 0H4V1H0ZM0 0h1v1h-1Z");
  expect(
    container.querySelector("#selection-cutout rect[fill=black]"),
  ).toBeNull();
  expect(container.querySelector<HTMLElement>(".selection-help")?.hidden).toBe(
    true,
  );
  if (action) {
    expect(container.querySelector(".selection-toolbar[inert]")).not.toBeNull();
    expect(container.querySelector('[aria-label="完成"]')).toHaveProperty(
      "disabled",
      false,
    );
    expect(
      container
        .querySelector(
          ".selection-toolbar .annotation-primary [aria-pressed=true]",
        )
        ?.getAttribute("aria-expanded"),
    ).toBe("true");
    await act(async () => publish({ payload: { dim: true } }));
    expect(container.querySelector(".selection-toolbar")).toBeNull();
    expect(
      container.querySelector(".selection-mask path")?.getAttribute("d"),
    ).toBe("M0 0H4V1H0Z");
    expect(container.querySelector("img")?.getAttribute("src")).toContain(
      "first",
    );
  } else {
    expect(container.querySelector(".selection-toolbar")).toBeNull();
    await act(async () =>
      publish({ payload: { clearToken: "31", completing: true } }),
    );
    expect(container.querySelector(".selection-background img")).toBeNull();
    expect(container.querySelector('[role="status"]')?.textContent).toBe(
      "正在完成截图…",
    );
    expect(native.invoke).toHaveBeenCalledWith("selection_cleared", {
      clearToken: "31",
    });
  }
  await act(async () => root.unmount());
  container.remove();
});

it("reuses the hidden selection page, clears screenshots and resets submission for the next session", async () => {
  native.invoke.mockReset();
  let publish: (event: {
    payload: number | { clearToken: string };
  }) => void = () => {};
  native.listen.mockImplementation(
    (_event: string, listener: typeof publish) => {
      publish = listener;
      return Promise.resolve(() => {});
    },
  );
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  let session: number | null = null;
  native.invoke.mockImplementation((command: string) => {
    if (command === "selection_cleared") {
      expect(document.querySelector(".selection-background img")).toBeNull();
    }
    if (command === "selection_init")
      return Promise.resolve(
        session === null
          ? null
          : {
              sessionId: session,
              border: { width: 1, color: "#ffffff" },
              desktop: { x: 0, y: 0, width: 4, height: 2 },
              displays: [
                {
                  x: 0,
                  y: 0,
                  width: 4,
                  height: 2,
                  pngBase64: `screen-${session}`,
                },
              ],
              initialCursor: { x: 0, y: 0 },
            },
      );
    return Promise.resolve();
  });
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  await act(async () => root.render(createElement(SelectionWindow)));
  expect(container.querySelector("img")).toBeNull();
  session = 10;
  await act(async () => publish({ payload: 10 }));
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "screen-10",
  );
  const initialized = native.invoke.mock.calls.filter(
    ([command]) => command === "selection_init",
  ).length;
  await act(async () => publish({ payload: 10 }));
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "screen-10",
  );
  expect(
    native.invoke.mock.calls.filter(
      ([command]) => command === "selection_init",
    ),
  ).toHaveLength(initialized);
  await act(async () =>
    container
      .querySelector('[role="dialog"]')!
      .dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
      ),
  );
  await act(async () => publish({ payload: { clearToken: "10" } }));
  expect(container.querySelector("img")).toBeNull();
  expect(native.invoke).toHaveBeenCalledWith("selection_cleared", {
    clearToken: "10",
  });
  session = 11;
  await act(async () => publish({ payload: 11 }));
  expect(container.querySelector("img")?.getAttribute("src")).toContain(
    "screen-11",
  );
  await act(async () =>
    container
      .querySelector('[role="dialog"]')!
      .dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true }),
      ),
  );
  expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
    sessionId: 11,
    selection: null,
    failed: false,
  });
  await act(async () => root.unmount());
  container.remove();
});

it("maps dual 1080p screens directly at Windows 125% DPI", async () => {
  native.invoke.mockReset();
  native.listen.mockResolvedValue(() => {});
  const ratio = window.devicePixelRatio;
  const width = window.innerWidth;
  const height = window.innerHeight;
  Object.defineProperties(window, {
    devicePixelRatio: { value: 1.25, configurable: true },
    innerWidth: { value: 3072, configurable: true },
    innerHeight: { value: 864, configurable: true },
  });
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "selection_init"
        ? {
            sessionId: 12,
            border: { width: 1, color: "#ffffff" },
            physicalPixels: true,
            desktop: { x: -1920, y: 0, width: 3840, height: 1080 },
            displays: [
              {
                x: -1920,
                y: 0,
                width: 1920,
                height: 1080,
                pngBase64: "full-resolution",
              },
              {
                x: 0,
                y: 0,
                width: 1920,
                height: 1080,
                pngBase64: "right-screen",
              },
            ],
            initialCursor: { x: -1920, y: 0 },
          }
        : undefined,
    ),
  );
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  await act(async () => root.render(createElement(SelectionWindow)));
  const image = container.querySelector("img")!;
  expect(image.style.width).toBe("1920px");
  expect(image.style.height).toBe("1080px");
  expect(image.style.left).toBe("0px");
  const rightScreen = container.querySelectorAll("img")[1]!;
  expect(rightScreen.style.width).toBe("1920px");
  expect(rightScreen.style.height).toBe("1080px");
  expect(rightScreen.style.transform).toBe("translate(1536px, 0px) scale(0.8)");
  expect(rightScreen.style.imageRendering).toBe("pixelated");
  expect(native.invoke).toHaveBeenCalledWith(
    "selection_ready",
    expect.objectContaining({
      sessionId: 12,
      decodeMs: expect.any(Number),
      viewportMs: expect.any(Number),
    }),
  );
  await act(async () => root.unmount());
  container.remove();
  Object.defineProperties(window, {
    devicePixelRatio: { value: ratio, configurable: true },
    innerWidth: { value: width, configurable: true },
    innerHeight: { value: height, configurable: true },
  });
});

it("rejects a mismatched physical viewport instead of stretching a frozen screen", async () => {
  native.invoke.mockReset();
  native.listen.mockResolvedValue(() => {});
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  const ratio = window.devicePixelRatio;
  Object.defineProperty(window, "devicePixelRatio", {
    value: 1.25,
    configurable: true,
  });
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "selection_init"
        ? {
            sessionId: 20,
            border: { width: 1, color: "#ffffff" },
            physicalPixels: true,
            desktop: { x: 0, y: 0, width: 400, height: 200 },
            displays: [
              { x: 0, y: 0, width: 400, height: 200, pngBase64: "original" },
            ],
            initialCursor: { x: 0, y: 0 },
          }
        : undefined,
    ),
  );
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  vi.useFakeTimers();
  await act(async () => root.render(createElement(SelectionWindow)));
  await act(async () => vi.advanceTimersByTimeAsync(2100));
  expect(native.invoke).not.toHaveBeenCalledWith(
    "selection_ready",
    expect.objectContaining({ sessionId: 20 }),
  );
  expect(native.invoke).toHaveBeenCalledWith("selection_finish", {
    sessionId: 20,
    selection: null,
    failed: true,
  });
  await act(async () => root.unmount());
  vi.useRealTimers();
  container.remove();
  Object.defineProperty(window, "devicePixelRatio", {
    value: ratio,
    configurable: true,
  });
});

it("ignores an initialization response arriving after its clear acknowledgement", async () => {
  native.invoke.mockReset();
  let publish: (event: {
    payload: number | { clearToken: string };
  }) => void = () => {};
  native.listen.mockImplementation(
    (_event: string, listener: typeof publish) => {
      publish = listener;
      return Promise.resolve(() => {});
    },
  );
  let resolveOld: (value: unknown) => void = () => {};
  const old = new Promise((resolve) => {
    resolveOld = resolve;
  });
  native.invoke.mockImplementation((command: string) =>
    command === "selection_init" ? old : Promise.resolve(),
  );
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  await act(async () => root.render(createElement(SelectionWindow)));
  await act(async () => publish({ payload: { clearToken: "30" } }));
  expect(native.invoke).toHaveBeenCalledWith("selection_cleared", {
    clearToken: "30",
  });
  await act(async () =>
    resolveOld({
      sessionId: 30,
      desktop: { x: 0, y: 0, width: 4, height: 2 },
      displays: [{ x: 0, y: 0, width: 4, height: 2, pngBase64: "stale" }],
      initialCursor: { x: 0, y: 0 },
      border: { width: 1, color: "#ffffff" },
    }),
  );
  expect(container.querySelector("img")).toBeNull();
  expect(native.invoke).not.toHaveBeenCalledWith(
    "selection_ready",
    expect.objectContaining({ sessionId: 30 }),
  );
  await act(async () => root.unmount());
  container.remove();
});

it("accepts whole CSS-pixel viewport rounding at Windows 350% DPI", async () => {
  native.invoke.mockReset();
  native.listen.mockResolvedValue(() => {});
  HTMLImageElement.prototype.decode = () => Promise.resolve();
  const ratio = window.devicePixelRatio;
  const width = window.innerWidth;
  const height = window.innerHeight;
  Object.defineProperties(window, {
    devicePixelRatio: { value: 3.5, configurable: true },
    innerWidth: { value: 1829, configurable: true },
    innerHeight: { value: 1000, configurable: true },
  });
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "selection_init"
        ? {
            sessionId: 35,
            border: { width: 1, color: "#ffffff" },
            physicalPixels: true,
            desktop: { x: 0, y: 0, width: 6400, height: 3500 },
            displays: [
              {
                x: 0,
                y: 0,
                width: 6400,
                height: 3500,
                pngBase64: "original-pixels",
              },
            ],
            initialCursor: { x: 0, y: 0 },
          }
        : undefined,
    ),
  );
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  await act(async () => root.render(createElement(SelectionWindow)));
  expect(container.querySelector("img")!.style.width).toBe("6400px");
  expect(container.querySelector("img")!.style.transform).toBe(
    `translate(0px, 0px) scale(${1 / 3.5})`,
  );
  expect(native.invoke).toHaveBeenCalledWith(
    "selection_ready",
    expect.objectContaining({
      sessionId: 35,
      decodeMs: expect.any(Number),
      viewportMs: expect.any(Number),
    }),
  );
  expect(native.invoke).not.toHaveBeenCalledWith("selection_finish", {
    sessionId: 35,
    selection: null,
    failed: true,
  });
  await act(async () => root.unmount());
  container.remove();
  Object.defineProperties(window, {
    devicePixelRatio: { value: ratio, configurable: true },
    innerWidth: { value: width, configurable: true },
    innerHeight: { value: height, configurable: true },
  });
});

it("reports image decode and physical viewport wait separately in whole milliseconds", async () => {
  native.invoke.mockReset();
  native.listen.mockResolvedValue(() => {});
  const ratio = window.devicePixelRatio;
  const width = window.innerWidth;
  const height = window.innerHeight;
  const decode = HTMLImageElement.prototype.decode;
  let decoded: () => void = () => {};
  HTMLImageElement.prototype.decode = () =>
    new Promise<void>((resolve) => {
      decoded = resolve;
    });
  let now = 0;
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
  const clock = vi.spyOn(performance, "now").mockImplementation(() => now);
  Object.defineProperties(window, {
    devicePixelRatio: { value: 1, configurable: true },
    innerWidth: { value: 320, configurable: true },
    innerHeight: { value: 200, configurable: true },
  });
  native.invoke.mockImplementation((command: string) =>
    Promise.resolve(
      command === "selection_init"
        ? {
            sessionId: 37,
            border: { width: 1, color: "#ffffff" },
            physicalPixels: true,
            desktop: { x: 0, y: 0, width: 400, height: 200 },
            displays: [
              { x: 0, y: 0, width: 400, height: 200, pngBase64: "timed" },
            ],
            initialCursor: { x: 0, y: 0 },
          }
        : undefined,
    ),
  );
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  try {
    await act(async () => root.render(createElement(SelectionWindow)));
    now = 12.4;
    await act(async () => decoded());
    expect(
      native.invoke.mock.calls.filter(
        ([command]) => command === "selection_ready",
      ),
    ).toHaveLength(0);
    now = 28.7;
    Object.defineProperty(window, "innerWidth", {
      value: 400,
      configurable: true,
    });
    await act(async () => vi.advanceTimersByTimeAsync(16));
    expect(native.invoke).toHaveBeenCalledWith("selection_ready", {
      sessionId: 37,
      decodeMs: 12,
      viewportMs: 16,
    });
  } finally {
    await act(async () => root.unmount());
    container.remove();
    clock.mockRestore();
    vi.useRealTimers();
    HTMLImageElement.prototype.decode = decode;
    Object.defineProperties(window, {
      devicePixelRatio: { value: ratio, configurable: true },
      innerWidth: { value: width, configurable: true },
      innerHeight: { value: height, configurable: true },
    });
  }
});

it.each([false, true])(
  "starts scrolling capture once with the selected range (scroll only = %s)",
  async (scrollOnly) => {
    const desktop = { x: 0, y: 0, width: 640, height: 480 };
    native.invoke.mockReset();
    native.listen.mockResolvedValue(() => {});
    native.invoke.mockImplementation((command: string) =>
      Promise.resolve(
        command === "selection_init"
          ? {
              sessionId: 42,
              scrollOnly,
              desktop,
              displays: [{ ...desktop, pngBase64: "snapshot" }],
              initialCursor: { x: 80, y: 90 },
              border: { width: 2, color: "#ffffff" },
            }
          : null,
      ),
    );
    HTMLImageElement.prototype.decode = () => Promise.resolve();
    const container = document.createElement("div");
    document.body.append(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(createElement(SelectionWindow)));
      const surface =
        container.querySelector<HTMLDivElement>('[role="dialog"]')!;
      surface.setPointerCapture = () => {};
      surface.getBoundingClientRect = () => new DOMRect(0, 0, 640, 480);
      await act(async () => {
        for (const [type, x, y] of [
          ["pointerdown", 80, 90],
          ["pointerup", 260, 280],
        ] as const)
          surface.dispatchEvent(
            new MouseEvent(type, {
              button: 0,
              clientX: x,
              clientY: y,
              bubbles: true,
            }),
          );
      });
      const scroll = container.querySelector<HTMLButtonElement>(
        scrollOnly
          ? ".selection-scroll-controls .primary"
          : 'button[aria-label="滚动截图"]',
      )!;
      expect(scroll.disabled).toBe(false);
      if (scrollOnly) {
        expect(surface.getAttribute("aria-label")).toBe("滚动截图区域选择");
        expect(scroll.textContent).toBe("开始滚动截图");
        expect(container.querySelector('[role="toolbar"]')).toBeNull();
        expect(whiteboardButtons(container)).toHaveLength(0);
        expect(native.invoke).not.toHaveBeenCalledWith(
          "selection_toolbar_layout",
          expect.anything(),
        );
      }
      await act(async () => {
        scroll.click();
        scroll.click();
      });
      expect(
        native.invoke.mock.calls.filter(
          ([command]) => command === "selection_finish",
        ),
      ).toEqual([
        [
          "selection_finish",
          {
            sessionId: 42,
            selection: {
              start: { x: 80, y: 90 },
              end: { x: 260, y: 280 },
              action: "scroll",
            },
            failed: false,
          },
        ],
      ]);
    } finally {
      await act(async () => root.unmount());
      container.remove();
    }
  },
);
