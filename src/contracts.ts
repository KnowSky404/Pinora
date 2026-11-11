// Keep IPC fields aligned with pinora-core's serde camelCase types.
export interface Capture {
  displayId: number | null;
  width: number;
  height: number;
  pngBase64: string;
}

export interface EditableSettings {
  shortcutEnabled: boolean;
  shortcut: string;
  pinShortcutEnabled: boolean;
  pinShortcut: string;
  defaultFormat: "png" | "jpeg";
  alwaysOnTop: boolean;
}

export interface SettingsStatus {
  settings: EditableSettings;
  configError: string | null;
  canReloadConfig?: boolean;
  shortcutError: string | null;
  warning: string | null;
  shortcutActive: boolean;
  pinShortcutActive: boolean;
  initializing: boolean;
  onTopActive: boolean | null;
}
