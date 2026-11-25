export const captureActions = {
  text: { label: "文字", path: "M4 5V3h16v2 M12 3v18 M8 21h8" },
  shape: { label: "形状", path: "M4 20 20 4 M8 4h12v12" },
  step: {
    label: "步骤标记",
    path: "M12 2a10 10 0 1 0 0 20 10 10 0 1 0 0-20 M10 9l2-2v10m-2 0h4",
  },
  redact: {
    label: "打码",
    path: "M3 3h6v6H3z M15 3h6v6h-6z M9 9h6v6H9z M3 15h6v6H3z M15 15h6v6h-6z",
  },
  recognize: {
    label: "识别文字",
    path: "M3 8V3h5 M16 3h5v5 M21 16v5h-5 M8 21H3v-5 M7 8h10 M12 8v9 M9 17h6",
  },
  save: { label: "保存", path: "M5 3h12l3 3v15H4V3z M8 3v6h8V3 M8 21v-7h8v7" },
  pin: { label: "贴图", path: "m9 3 6 0 -1 6 4 4v2H6v-2l4-4z M12 15v7" },
} as const;

export type CaptureAction = keyof typeof captureActions;
export const captureActionOrder = [
  "text",
  "shape",
  "step",
  "redact",
  "recognize",
  "save",
  "pin",
] as const satisfies readonly CaptureAction[];
