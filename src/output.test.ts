import { expect, it } from "vitest";
import { saveTimestamp } from "./output";

it("uses padded local calendar time including minutes and seconds", () => {
  expect(saveTimestamp(new Date(2026, 0, 2, 3, 4, 5))).toBe("20260102030405");
  expect(saveTimestamp(new Date(2026, 10, 13, 14, 25, 36))).toBe(
    "20261113142536",
  );
});
