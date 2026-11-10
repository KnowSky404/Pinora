// @vitest-environment jsdom
import { expect, it } from "vitest";
import { preventZoom } from "./zoom";

it("blocks page zoom but leaves ordinary keyboard navigation and scrolling available", () => {
  preventZoom();
  const zoom = new KeyboardEvent("keydown", {
    key: "+",
    ctrlKey: true,
    cancelable: true,
  });
  window.dispatchEvent(zoom);
  expect(zoom.defaultPrevented).toBe(true);
  const wheel = new WheelEvent("wheel", { ctrlKey: true, cancelable: true });
  window.dispatchEvent(wheel);
  expect(wheel.defaultPrevented).toBe(true);
  const pinch = new Event("gesturestart", { cancelable: true });
  window.dispatchEvent(pinch);
  expect(pinch.defaultPrevented).toBe(true);
  const arrow = new KeyboardEvent("keydown", {
    key: "ArrowDown",
    cancelable: true,
  });
  window.dispatchEvent(arrow);
  expect(arrow.defaultPrevented).toBe(false);
  const scroll = new WheelEvent("wheel", { cancelable: true });
  window.dispatchEvent(scroll);
  expect(scroll.defaultPrevented).toBe(false);
});
