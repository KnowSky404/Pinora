// @vitest-environment jsdom
import { act, createElement, StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { expect, it, vi } from "vitest";
import { UploadResultWindow } from "./UploadResultWindow";

const { invoke } = vi.hoisted(() => ({ invoke: vi.fn() }));
vi.mock("@tauri-apps/api/core", () => ({ invoke }));

it("shows a verified link without copying, retries either format and closes with Escape", async () => {
  let fail = true;
  const url = "https://microbin.example.com/file/test";
  invoke.mockImplementation(async (command: string) => {
    if (command === "image_host_receipt")
      return { url, copied: false, copyFailed: false };
    if (command === "copy_image_host_link" && fail)
      throw new Error("clipboard busy");
  });

  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  const button = (label: string) =>
    [...container.querySelectorAll("button")].find(
      (item) => item.textContent === label,
    )!;
  try {
    await act(async () =>
      root.render(
        createElement(StrictMode, null, createElement(UploadResultWindow)),
      ),
    );
    expect(invoke.mock.calls).toEqual([["image_host_receipt"]]);
    expect(container.querySelector("input")?.value).toBe(url);

    await act(async () => button("复制 Markdown").click());
    expect(invoke).toHaveBeenLastCalledWith("copy_image_host_link", {
      format: "markdown",
    });
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(
      "clipboard busy",
    );
    expect(container.querySelector("input")?.value).toBe(url);

    fail = false;
    await act(async () => button("复制 Markdown").click());
    expect(container.querySelector('[role="status"]')?.textContent).toBe(
      "已复制 Markdown 图片。",
    );
    await act(async () => button("复制图片链接").click());
    expect(invoke).toHaveBeenLastCalledWith("copy_image_host_link", {
      format: "url",
    });
    expect(container.querySelector('[role="status"]')?.textContent).toBe(
      "已复制图片链接。",
    );

    await act(async () =>
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape" })),
    );
    expect(invoke).toHaveBeenLastCalledWith("close_image_host_receipt");
  } finally {
    await act(async () => root.unmount());
    container.remove();
  }
});
