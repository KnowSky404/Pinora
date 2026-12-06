import type {
  AnnotationPreferencePatch,
  AnnotationPreferences,
  AnnotationTool,
  ShapeTool,
} from "./annotation";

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
  upload: {
    label: "上传到图床",
    path: "M7 18H6a4 4 0 0 1-.7-7.9 6.5 6.5 0 0 1 12.5-1.7A5 5 0 0 1 19 18h-2 M12 21V12m-4 4 4-4 4 4",
  },
  save: { label: "保存", path: "M5 3h12l3 3v15H4V3z M8 3v6h8V3 M8 21v-7h8v7" },
  scroll: {
    label: "滚动截图",
    path: "M9 4H5v4m10-4h4v4M5 16v4h4m6 0h4v-4M12 7v10m-3-3 3 3 3-3",
  },
  pin: { label: "贴图", path: "m9 3 6 0 -1 6 4 4v2H6v-2l4-4z M12 15v7" },
} as const;

export const shapeOptions = [
  ["line", "直线", "M4 20 20 4"],
  ["arrow", "箭头", captureActions.shape.path],
  ["reverseArrow", "反向箭头", "M4 20 20 4 M4 8v12h12"],
  ["rectangle", "方框", "M4 5h16v14H4z"],
  ["ellipse", "椭圆", "M12 4a10 8 0 1 0 0 16 10 8 0 1 0 0-16"],
  [
    "roundedRectangle",
    "圆角矩形",
    "M8 5h8a4 4 0 0 1 4 4v6a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4V9a4 4 0 0 1 4-4z",
  ],
  ["doubleArrow", "双向箭头", "M4 20 20 4M12 4h8v8M4 12v8h8"],
  ["pencil", "铅笔", "m4 16 10-10 4 4L8 20H4v-4Zm10-10 2-2 4 4-2 2"],
  ["highlighter", "荧光笔", "m4 15 8-8 5 5-8 8H4v-5Zm8-8 4-4 5 5-4 4M4 21h9"],
  ["polyline", "折线", "M3 16 9 5l6 14 6-8"],
  [
    "magnify",
    "局部放大",
    "M21 21l-5-5M10 17a7 7 0 1 0 0-14 7 7 0 1 0 0 14M7 10h6m-3-3v6",
  ],
] as const;

const eraserOption = {
  action: "eraser",
  tool: "eraser",
  label: "橡皮擦",
  path: "m4 14 9-10 7 7-9 10H8z m4-4 7 7M11 21h9",
} as const;

export const fontStyles = [
  ["normal", "常规"],
  ["bold", "粗体"],
  ["italic", "斜体"],
  ["boldItalic", "粗斜体"],
] as const;

const stepStyles = [
  ["arabic", "1 2 3"],
  ["roman", "Ⅰ Ⅱ Ⅲ"],
  ["circled", "① ② ③"],
  ["uppercase", "A B C"],
  ["lowercase", "a b c"],
] as const;

export const captureAnnotationMenus = {
  shape: [
    ...shapeOptions.map(([tool, label, path]) => ({
      action: tool,
      tool,
      label,
      path,
      preference: { shape: tool },
    })),
    eraserOption,
  ],
  text: fontStyles.map(([fontStyle, label]) => ({
    action: `text-${fontStyle}` as const,
    tool: "text",
    label,
    glyph: { normal: "A", bold: "𝐀", italic: "𝐴", boldItalic: "𝑨" }[fontStyle],
    preference: { fontStyle },
  })),
  step: stepStyles.map(([stepStyle, label]) => ({
    action: `step-${stepStyle}` as const,
    tool: "step",
    label,
    glyph: label[0],
    preference: { stepStyle },
  })),
  redact: [
    {
      action: "mosaic",
      tool: "mosaic",
      label: "马赛克",
      path: captureActions.redact.path,
    },
    {
      action: "blur",
      tool: "blur",
      label: "模糊",
      path: "M4 5h16v14H4z M8 9h8 M8 12h8 M8 15h8",
    },
  ] as const,
  none: [],
} satisfies Record<
  AnnotationPreferences["defaultMenu"],
  readonly {
    action: string;
    tool: Exclude<AnnotationTool, "move">;
    label: string;
    path?: string;
    glyph?: string;
    preference?: AnnotationPreferencePatch;
  }[]
>;

export type CaptureAnnotationOption =
  (typeof captureAnnotationMenus)[keyof typeof captureAnnotationMenus][number];
export const selectionWhiteboardOptions = [
  ["whiteboard", "白色白板"],
  ["transparentWhiteboard", "透明白板"],
] as const;
export type CaptureAction =
  | keyof typeof captureActions
  | CaptureAnnotationOption["action"]
  | (typeof selectionWhiteboardOptions)[number][0]
  | "translate";
export type CaptureTextAction = "recognize" | "translate";

export function captureAnnotationOption(action: CaptureAction | null) {
  return Object.values(captureAnnotationMenus)
    .flat()
    .find((option) => option.action === action);
}

export function isShapeTool(tool: AnnotationTool): tool is ShapeTool {
  return captureAnnotationMenus.shape.some((option) => option.tool === tool);
}
export const CAPTURE_TOOLBAR_LENGTH = 380;

export const annotationMenuOrder = [
  "text",
  "shape",
  "step",
  "redact",
] as const satisfies readonly Exclude<
  AnnotationPreferences["defaultMenu"],
  "none"
>[];

export const captureOutputActionOrder = [
  "upload",
  "save",
  "pin",
] as const satisfies readonly (keyof typeof captureActions)[];

export type CaptureOutputAction = (typeof captureOutputActionOrder)[number];

export function captureAnnotationStart(
  action: CaptureAction | null | undefined,
  preferences: AnnotationPreferences,
):
  | {
      tool: Exclude<AnnotationTool, "move">;
      menu: (typeof annotationMenuOrder)[number];
      preference?: AnnotationPreferencePatch;
    }
  | undefined {
  if (!action) return;
  const option = captureAnnotationOption(action);
  if (option) {
    const tool = option.tool;
    const menu =
      tool === "text" || tool === "step"
        ? tool
        : tool === "blur" || tool === "mosaic"
          ? "redact"
          : "shape";
    return {
      tool,
      menu,
      preference: "preference" in option ? option.preference : undefined,
    };
  }
  switch (action) {
    case "shape":
      return { tool: preferences.shape, menu: action };
    case "redact":
      return { tool: "mosaic", menu: action };
    case "text":
    case "step":
      return { tool: action, menu: action };
  }
}
