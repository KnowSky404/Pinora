import { describe, expect, it } from "vitest";
import { preferredDisplay, type Display } from "./contracts";

describe("preferredDisplay", () => {
  const display: Display = {
    id: 0,
    name: "Retina",
    x: -1440,
    y: 0,
    width: 1440,
    height: 900,
    scaleFactor: 2,
    rotation: 0,
    primary: false,
    coordinateSpace: "logicalPoints",
  };
  it("accepts display zero, negative origins, and empty inventories", () => {
    expect(preferredDisplay([])).toBeUndefined();
    expect(preferredDisplay([display])).toBe(0);
    expect(
      preferredDisplay([display, { ...display, id: 7, primary: true }]),
    ).toBe(7);
  });
});
