import type { AnnotationPreferences } from "./annotation";

// Keep IPC fields aligned with pinora-core's serde camelCase types.
export interface Capture {
  displayId: number | null;
  width: number;
  height: number;
  pngBase64: string;
}

export type ToolbarAlignment = "left" | "right";

export interface ImageLayout {
  window: number[];
  image: number[];
  toolbar: number[];
  panel?: number[];
  vertical?: boolean;
  alignment?: ToolbarAlignment;
  unitsPerPoint?: number;
}

export interface MagnifierPreferences {
  visibility: "manual" | "automatic" | "disabled";
  gridSize: 5 | 9 | 15;
  size: "compact" | "standard" | "large" | "custom";
  pixelScale: number;
  marker: "outline" | "crosshair" | "hidden";
  gridLines: boolean;
  showCoordinates: boolean;
  usageTips: "automatic" | "show" | "hide";
}

export const DEFAULT_MAGNIFIER_PREFERENCES: Readonly<MagnifierPreferences> = {
  visibility: "manual",
  gridSize: 9,
  size: "standard",
  pixelScale: 9,
  marker: "outline",
  gridLines: false,
  showCoordinates: false,
  usageTips: "automatic",
};

export interface EditableSettings {
  shortcutEnabled: boolean;
  shortcut: string;
  pinShortcutEnabled: boolean;
  pinShortcut: string;
  defaultFormat: "png" | "jpeg" | "webp";
  quickSaveDirectory?: string;
  quickSaveDirectoryPattern?: string;
  outputNameTemplate?: string;
  outputCornerRadius?: number;
  outputBorder?: { width: number; color: string };
  outputShadow?: { width: number; color: string; opacity: number };
  exportBackgroundColor?: string;
  jpegQuality?: number;
  alwaysOnTop: boolean;
  copyOnComplete: boolean;
  stepAutoText: boolean;
  selectionBorderWidth: number;
  selectionBorderColor: string;
  toolbarAlignment?: ToolbarAlignment;
  pickerLowercaseHex?: boolean;
  magnifierPreferences?: MagnifierPreferences;
  pinBorder: PinBorder;
  pinBackground?: PinBackground;
  pinThumbnailSize?: number;
  recoverableClosedPins?: number;
  pasteFilePathsAsText?: boolean;
  annotationDefaultMenu: AnnotationPreferences["defaultMenu"];
}

export interface SelectionBorder {
  width: number;
  color: string;
}

export interface PinBorder extends SelectionBorder {
  lineStyle: "solid" | "dashed";
}

export type PinGroupRequest =
  | { action: "list" }
  | { action: "create"; title: string }
  | { action: "switch"; id: number }
  | { action: "rename"; id: number; title: string }
  | { action: "reorder"; ids: number[] }
  | { action: "delete"; id: number };

export interface PinGroups {
  currentId: number;
  groups: { id: number; title: string }[];
}

export const pinBackgroundOptions = [
  { value: "transparent", label: "透明背景" },
  { value: "checkerboard-dark", label: "深色棋盘格" },
  { value: "checkerboard-light", label: "浅色棋盘格" },
] as const;

export type PinBackground = (typeof pinBackgroundOptions)[number]["value"];

export interface SettingsStatus {
  settings: EditableSettings;
  defaults: EditableSettings;
  configError: string | null;
  canReloadConfig?: boolean;
  shortcutError: string | null;
  warning: string | null;
  shortcutActive: boolean;
  pinShortcutActive: boolean;
  initializing: boolean;
  onTopActive: boolean | null;
}
