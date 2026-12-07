import { useEffect, useEffectEvent, useRef, useState } from "react";
import { invoke, isTauri } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { ShortcutInput } from "./ShortcutInput";
import { ImageHostSettings } from "./ImageHostSettings";
import { LoginStartupSettings } from "./LoginStartupSettings";
import { RemoteOcrSettings } from "./RemoteOcrSettings";
import { TranslationSettings } from "./TranslationSettings";
import { RecentImages } from "./RecentImages";
import { ServiceDialog } from "./ServiceDialog";
import { CustomCaptureDialog } from "./CustomCaptureDialog";
import {
  magnifierDisplaySizes,
  magnifierGridSizes,
  magnifierMarkers,
  magnifierPixelScales,
} from "./SelectionMagnifier";
import type { DesktopRect } from "./SelectionOverlay";
import { APP_VERSION } from "./version";
import { saveTimestamp } from "./output";
import {
  DEFAULT_MAGNIFIER_PREFERENCES,
  pinBackgroundOptions,
  type EditableSettings,
  type MagnifierPreferences,
  type PinBorder,
  type PinGroupRequest,
  type PinGroups,
  type SettingsStatus,
} from "./contracts";
import "./remote-services.css";

const CAPTURE_DELAYS = [0, 3, 5, 10];

type CaptureRequest = {
  kind: "region";
  entry?: "button" | "external";
  restoreHidden?: boolean;
  previewRevision?: string | null;
  initialRegion?: DesktopRect;
};
type RecentRequest = { kind: "recent"; id: string };
type PreviewRequest = CaptureRequest | RecentRequest;
const DEFAULT_JPEG_QUALITY = 90;
const MAX_OUTPUT_CORNER_RADIUS = 8192;
const MAX_OUTPUT_BORDER_WIDTH = 1024;
const MAX_OUTPUT_SHADOW_WIDTH = 1024;
const DEFAULT_OUTPUT_BORDER = { width: 0, color: "#ffffff" };
const DEFAULT_OUTPUT_SHADOW = { width: 0, color: "#000000", opacity: 50 };
const DEFAULT_EXPORT_BACKGROUND_COLOR = "#ffffff";
const DEFAULT_PIN_THUMBNAIL_SIZE = 160;
const MIN_PIN_THUMBNAIL_SIZE = 32;
const MAX_PIN_THUMBNAIL_SIZE = 1024;
const DEFAULT_RECOVERABLE_CLOSED_PINS = 1;
const MAX_RECOVERABLE_CLOSED_PINS = 10;
const MAX_PIN_GROUP_TITLE_LENGTH = 40;
const magnifierVisibilityOptions = [
  ["manual", "手动打开"],
  ["automatic", "自动显示"],
  ["disabled", "禁用"],
] as const;
const magnifierSizeOptions = [
  ...magnifierDisplaySizes.map(({ value, label }) => [value, label] as const),
  ["custom", "自定义"],
] as const;
const magnifierUsageTipsOptions = [
  ["automatic", "自动"],
  ["show", "显示"],
  ["hide", "隐藏"],
] as const;
type SettingsDraft = Omit<
  EditableSettings,
  | "outputCornerRadius"
  | "outputBorder"
  | "outputShadow"
  | "pinThumbnailSize"
  | "recoverableClosedPins"
> & {
  outputCornerRadius?: number | "";
  outputBorder?: { width: number | ""; color: string };
  outputShadow?: { width: number | ""; color: string; opacity: number | "" };
  pinThumbnailSize?: number | "";
  recoverableClosedPins?: number | "";
};

function validWholeNumber(
  value: number | "",
  maximum: number,
): value is number {
  return (
    typeof value === "number" &&
    Number.isInteger(value) &&
    value >= 0 &&
    value <= maximum
  );
}

function MagnifierPreferenceSelect<T extends string | number>({
  label,
  value,
  options,
  disabled,
  onChange,
}: {
  label: string;
  value: T;
  options: readonly (readonly [T, string])[];
  disabled: boolean;
  onChange: (value: T) => void;
}) {
  return (
    <div className="setting-row">
      <label>
        {label}
        <select
          value={value}
          disabled={disabled}
          onChange={(event) => {
            const selected = options.find(
              ([choice]) => String(choice) === event.currentTarget.value,
            );
            if (selected) onChange(selected[0]);
          }}
        >
          {options.map(([choice, name]) => (
            <option key={choice} value={choice}>
              {name}
            </option>
          ))}
        </select>
      </label>
    </div>
  );
}

function MagnifierSettings({
  preferences,
  disabled,
  onChange,
  onReset,
}: {
  preferences: Readonly<MagnifierPreferences>;
  disabled: boolean;
  onChange: (change: Partial<MagnifierPreferences>) => void;
  onReset: () => void;
}) {
  return (
    <div
      className="settings-group"
      role="group"
      aria-labelledby="magnifier-preferences-heading"
    >
      <div className="setting-row">
        <strong id="magnifier-preferences-heading">截图放大镜</strong>
        <button
          className="reset-setting"
          aria-label="恢复截图放大镜默认设置"
          title="恢复截图放大镜默认设置"
          disabled={disabled}
          onClick={onReset}
        >
          恢复默认
        </button>
      </div>
      <MagnifierPreferenceSelect
        label="默认显示放大镜"
        value={preferences.visibility}
        options={magnifierVisibilityOptions}
        disabled={disabled}
        onChange={(visibility) => onChange({ visibility })}
      />
      <MagnifierPreferenceSelect
        label="放大镜网格"
        value={preferences.gridSize}
        options={magnifierGridSizes.map((size) => [size, `${size} × ${size}`])}
        disabled={disabled}
        onChange={(gridSize) => onChange({ gridSize })}
      />
      <MagnifierPreferenceSelect
        label="放大镜大小"
        value={preferences.size}
        options={magnifierSizeOptions}
        disabled={disabled}
        onChange={(size) => onChange({ size })}
      />
      {preferences.size === "custom" && (
        <MagnifierPreferenceSelect
          label="每格显示像素"
          value={preferences.pixelScale}
          options={magnifierPixelScales.map((scale) => [scale, String(scale)])}
          disabled={disabled}
          onChange={(pixelScale) => onChange({ pixelScale })}
        />
      )}
      <MagnifierPreferenceSelect
        label="中心标记"
        value={preferences.marker}
        options={magnifierMarkers}
        disabled={disabled}
        onChange={(marker) => onChange({ marker })}
      />
      <div className="setting-row">
        <label>
          <input
            type="checkbox"
            checked={preferences.gridLines}
            disabled={disabled}
            onChange={(event) => onChange({ gridLines: event.target.checked })}
          />
          显示网格线
        </label>
        <label>
          <input
            type="checkbox"
            checked={preferences.showCoordinates}
            disabled={disabled}
            onChange={(event) =>
              onChange({ showCoordinates: event.target.checked })
            }
          />
          显示屏幕坐标
        </label>
      </div>
      <MagnifierPreferenceSelect
        label="放大镜用法提示"
        value={preferences.usageTips}
        options={magnifierUsageTipsOptions}
        disabled={disabled}
        onChange={(usageTips) => onChange({ usageTips })}
      />
    </div>
  );
}

function pinGroupTitle(value: string) {
  const title = value.trim();
  return title.length > 0 && title.length <= MAX_PIN_GROUP_TITLE_LENGTH
    ? title
    : undefined;
}

type PinGroupSync = {
  revision: number;
  reading: boolean;
  mutating: boolean;
  refreshQueued: boolean;
  refresh: () => void;
};

function PinGroupControls({
  busy,
  hidden,
  run,
}: {
  busy: boolean;
  hidden: boolean;
  run: (action: () => Promise<void>) => Promise<void>;
}) {
  const [groups, setGroups] = useState<PinGroups>();
  const [loading, setLoading] = useState(true);
  const [title, setTitle] = useState("");
  const [error, setError] = useState("");
  const [listError, setListError] = useState("");
  const sync = useRef<PinGroupSync>(undefined);
  const [managedGroupId, setManagedGroupId] = useState<number>();
  const [renameDraft, setRenameDraft] = useState<string>();
  const groupTitle = pinGroupTitle(title);
  const managedIndex =
    groups?.groups.findIndex(({ id }) => id === managedGroupId) ?? -1;
  const managedGroup = groups?.groups[managedIndex];
  const renameValue = renameDraft ?? managedGroup?.title ?? "";
  const renamedTitle = pinGroupTitle(renameValue);
  const canRename = renamedTitle && renamedTitle !== managedGroup?.title;
  const canDelete =
    managedGroup &&
    managedGroup.id !== 0 &&
    managedGroup.id !== groups?.currentId;

  useEffect(() => {
    let active = true;
    const request: PinGroupRequest = { action: "list" };
    const state: PinGroupSync = {
      revision: 0,
      reading: false,
      mutating: false,
      refreshQueued: false,
      refresh() {
        if (!active) return;
        if (state.mutating) {
          state.refreshQueued = true;
          return;
        }
        const revision = ++state.revision;
        const current = () => active && state.revision === revision;
        state.reading = true;
        setLoading(true);
        void invoke<PinGroups>("pin_groups", { request })
          .then((result) => {
            if (current() && Array.isArray(result?.groups)) {
              setGroups(result);
              setListError("");
            }
          })
          .catch((cause: unknown) => {
            if (current()) setListError(String(cause));
          })
          .finally(() => {
            if (current()) {
              state.reading = false;
              setLoading(false);
            }
          });
      },
    };
    sync.current = state;
    const listening = listen("pinora://pin-groups-changed", state.refresh, {
      target: "main",
    });
    void listening.then(state.refresh, state.refresh);
    return () => {
      active = false;
      sync.current = undefined;
      void listening.then((stop) => stop()).catch(() => {});
    };
  }, []);

  function selectManagedGroup(id?: number) {
    setManagedGroupId(id);
    setRenameDraft(undefined);
    setError("");
  }

  function requestGroups(request: PinGroupRequest) {
    const state = sync.current;
    if (busy || !state) return;
    if (request.action === "list") {
      if (!state.reading) state.refresh();
      return;
    }
    void run(async () => {
      ++state.revision;
      state.mutating = true;
      if (state.reading) state.refreshQueued = true;
      state.reading = false;
      setLoading(false);
      setError("");
      try {
        const result = await invoke<PinGroups>("pin_groups", { request });
        if (sync.current !== state) return;
        if (!Array.isArray(result?.groups)) {
          setError("无法读取贴图分组，请重试。");
          return;
        }
        setGroups(result);
        setListError("");
        if (request.action === "create") setTitle("");
        if (request.action === "rename") setRenameDraft(undefined);
        if (request.action === "delete") selectManagedGroup(result.currentId);
      } catch (cause) {
        if (sync.current === state) setError(String(cause));
      } finally {
        state.mutating = false;
        if (state.refreshQueued) {
          state.refreshQueued = false;
          state.refresh();
        }
      }
    });
  }

  function moveManagedGroup(direction: -1 | 1) {
    if (!groups || managedIndex < 0) return;
    const destination = managedIndex + direction;
    if (destination < 0 || destination >= groups.groups.length) return;
    const ids = groups.groups.map(({ id }) => id);
    [ids[managedIndex], ids[destination]] = [
      ids[destination],
      ids[managedIndex],
    ];
    requestGroups({ action: "reorder", ids });
  }

  const failure = (error || listError) && (
    <p className="error" role="alert">
      {error || listError}
    </p>
  );
  return (
    <section
      aria-labelledby="pin-groups-heading"
      hidden={hidden}
      aria-busy={busy || loading}
    >
      <h2 id="pin-groups-heading">贴图分组</h2>
      {!managedGroup && failure}
      {groups ? (
        <>
          <div className="toolbar" role="group" aria-label="切换贴图分组">
            {groups.groups.map(({ id, title }) => (
              <button
                key={id}
                type="button"
                aria-pressed={id === groups.currentId}
                aria-disabled={busy || undefined}
                style={{ overflowWrap: "anywhere", maxWidth: "100%" }}
                onClick={() => {
                  if (id !== groups.currentId)
                    requestGroups({ action: "switch", id });
                }}
              >
                {title}
              </button>
            ))}
          </div>
          <form
            className="toolbar"
            style={{ marginTop: 12 }}
            onSubmit={(event) => {
              event.preventDefault();
              if (groupTitle)
                requestGroups({ action: "create", title: groupTitle });
            }}
          >
            <label>
              新分组名称
              <input
                value={title}
                maxLength={MAX_PIN_GROUP_TITLE_LENGTH}
                readOnly={busy}
                onChange={(event) => setTitle(event.currentTarget.value)}
              />
            </label>
            <button type="submit" disabled={busy || !groupTitle}>
              创建分组
            </button>
            <button
              type="button"
              aria-haspopup="dialog"
              disabled={busy}
              onClick={() => selectManagedGroup(groups.currentId)}
            >
              管理分组
            </button>
          </form>
        </>
      ) : loading ? (
        <p role="status">正在读取贴图分组…</p>
      ) : (
        <button
          type="button"
          disabled={busy}
          onClick={() => requestGroups({ action: "list" })}
        >
          重新读取分组
        </button>
      )}
      {groups && managedGroup && !hidden && (
        <ServiceDialog
          title="管理分组"
          locked={busy}
          onDismiss={() => selectManagedGroup()}
        >
          {failure}
          <div className="service-fields">
            <label>
              要管理的分组
              <select
                value={managedGroup.id}
                disabled={busy}
                onChange={(event) =>
                  selectManagedGroup(Number(event.currentTarget.value))
                }
              >
                {groups.groups.map(({ id, title }) => (
                  <option key={id} value={id}>
                    {title}
                  </option>
                ))}
              </select>
            </label>
            <form
              className="toolbar"
              onSubmit={(event) => {
                event.preventDefault();
                if (canRename)
                  requestGroups({
                    action: "rename",
                    id: managedGroup.id,
                    title: renamedTitle,
                  });
              }}
            >
              <label>
                分组名称
                <input
                  value={renameValue}
                  maxLength={MAX_PIN_GROUP_TITLE_LENGTH}
                  readOnly={busy}
                  onChange={(event) =>
                    setRenameDraft(event.currentTarget.value)
                  }
                />
              </label>
              <button type="submit" disabled={busy || !canRename}>
                保存分组名称
              </button>
            </form>
            <div className="toolbar">
              <button
                type="button"
                disabled={busy || managedIndex === 0}
                onClick={() => moveManagedGroup(-1)}
              >
                上移分组
              </button>
              <button
                type="button"
                disabled={busy || managedIndex === groups.groups.length - 1}
                onClick={() => moveManagedGroup(1)}
              >
                下移分组
              </button>
              <button
                type="button"
                disabled={busy || !canDelete}
                onClick={() => {
                  if (canDelete)
                    requestGroups({ action: "delete", id: managedGroup.id });
                }}
              >
                删除分组
              </button>
            </div>
            <p className="hint">可删除其他空分组。默认分组和当前分组保留。</p>
          </div>
          <div className="dialog-actions">
            <button
              type="button"
              disabled={busy}
              onClick={() => selectManagedGroup()}
            >
              关闭分组管理
            </button>
          </div>
        </ServiceDialog>
      )}
    </section>
  );
}

export function App() {
  const desktop = isTauri();
  const [hasCapture, setHasCapture] = useState(false);
  const [working, setWorking] = useState(false);
  const [captureDelay, setCaptureDelay] = useState(0);
  const [countdown, setCountdown] = useState<number>();
  const [whiteboardOpen, setWhiteboardOpen] = useState(false);
  const [customCaptureOpen, setCustomCaptureOpen] = useState(false);
  const countdownTimer = useRef<number>(undefined);
  const busy = working || countdown !== undefined;
  const busyRef = useRef(false);
  const [error, setError] = useState("");
  const [loginStartupError, setLoginStartupError] = useState("");
  const [generalVisit, setGeneralVisit] = useState(0);
  const [remoteVisit, setRemoteVisit] = useState(0);
  const [message, setMessage] = useState("");
  const [copyRetry, setCopyRetry] = useState<string>();
  const copyFailureSequence = useRef(0);
  const [trayError, setTrayError] = useState("");
  const [page, setPage] = useState<
    | "capture"
    | "recent"
    | "general"
    | "shortcuts"
    | "output"
    | "remote"
    | "about"
  >("capture");
  const settingsOpen = page === "shortcuts" || page === "output";
  const [settingsStatus, setSettingsStatus] = useState<SettingsStatus>();
  const [settingsDraft, setSettingsDraft] = useState<SettingsDraft>();
  const pinThumbnailSize =
    settingsDraft?.pinThumbnailSize ?? DEFAULT_PIN_THUMBNAIL_SIZE;
  const validPinThumbnailSize =
    validWholeNumber(pinThumbnailSize, MAX_PIN_THUMBNAIL_SIZE) &&
    pinThumbnailSize >= MIN_PIN_THUMBNAIL_SIZE;
  const recoverableClosedPins =
    settingsDraft?.recoverableClosedPins ?? DEFAULT_RECOVERABLE_CLOSED_PINS;
  const validRecoverableClosedPins = validWholeNumber(
    recoverableClosedPins,
    MAX_RECOVERABLE_CLOSED_PINS,
  );
  const jpegQuality = settingsDraft?.jpegQuality ?? DEFAULT_JPEG_QUALITY;
  const cornerRadius = settingsDraft?.outputCornerRadius ?? 0;
  const validCornerRadius = validWholeNumber(
    cornerRadius,
    MAX_OUTPUT_CORNER_RADIUS,
  );
  const outputBorder = settingsDraft?.outputBorder ?? DEFAULT_OUTPUT_BORDER;
  const { width: outputBorderWidth, color: outputBorderColor } = outputBorder;
  const validOutputBorderWidth = validWholeNumber(
    outputBorderWidth,
    MAX_OUTPUT_BORDER_WIDTH,
  );
  const validOutputBorderColor = /^#[0-9a-f]{6}$/i.test(outputBorderColor);
  const outputShadow = settingsDraft?.outputShadow ?? DEFAULT_OUTPUT_SHADOW;
  const {
    width: outputShadowWidth,
    color: outputShadowColor,
    opacity: outputShadowOpacity,
  } = outputShadow;
  const validOutputShadowWidth = validWholeNumber(
    outputShadowWidth,
    MAX_OUTPUT_SHADOW_WIDTH,
  );
  const validOutputShadowColor = /^#[0-9a-f]{6}$/i.test(outputShadowColor);
  const validOutputShadowOpacity = validWholeNumber(outputShadowOpacity, 100);
  const exportBackgroundColor = settingsDraft?.exportBackgroundColor ?? "";
  const exportBackgroundEnabled = exportBackgroundColor !== "";
  const validExportBackgroundColor =
    !exportBackgroundEnabled || /^#[0-9a-f]{6}$/i.test(exportBackgroundColor);
  const sampleRadius = validCornerRadius ? Math.min(14, cornerRadius) : 0;
  const sampleBorder =
    validOutputBorderWidth && validOutputBorderColor
      ? Math.min(6, outputBorderWidth)
      : 0;
  let sampleShadowWidth = 0;
  let sampleShadowStyle: string | undefined;
  if (
    validOutputShadowWidth &&
    outputShadowWidth > 0 &&
    validOutputShadowColor &&
    validOutputShadowOpacity &&
    outputShadowOpacity > 0
  ) {
    sampleShadowWidth = Math.min(10, outputShadowWidth);
    const alpha = Math.round((outputShadowOpacity * 255) / 100)
      .toString(16)
      .padStart(2, "0");
    sampleShadowStyle = `0 0 ${sampleShadowWidth}px ${outputShadowColor}${alpha}`;
  }
  const [settingsError, setSettingsError] = useState("");
  const [settingsMessage, setSettingsMessage] = useState("");
  const settingsSequence = useRef(0);
  const settingsHeading = useRef<HTMLHeadingElement>(null);

  useEffect(() => {
    if (settingsOpen) {
      settingsHeading.current?.focus();
    }
  }, [settingsOpen]);

  useEffect(() => () => window.clearTimeout(countdownTimer.current), []);

  function cancelCountdown() {
    if (countdownTimer.current === undefined) return;
    window.clearTimeout(countdownTimer.current);
    countdownTimer.current = undefined;
    setCountdown(undefined);
  }

  async function run(action: () => Promise<void>) {
    if (busyRef.current) return;
    cancelCountdown();
    busyRef.current = true;
    setWorking(true);
    setError("");
    setMessage("");
    try {
      await action();
    } catch (cause) {
      setError(String(cause));
    } finally {
      busyRef.current = false;
      setWorking(false);
    }
  }

  function requestCapture(request: PreviewRequest) {
    void run(async () => {
      const previousCopyFailure = copyFailureSequence.current;
      if (request.kind === "recent") {
        await invoke("recent_open", { id: request.id });
        setCopyRetry(undefined);
        setHasCapture(true);
        return;
      }
      const started = performance.now();
      const entry = request.entry;
      try {
        const previewRevision =
          request.previewRevision ??
          (await invoke<string>(
            "prepare_preview_replacement",
            entry ? { entry } : {},
          ));
        const result = await invoke<boolean | null>("capture_region", {
          previewRevision,
          ...(entry && {
            entry,
            preflightMs: Math.round(performance.now() - started),
          }),
          ...(entry === "button" &&
            request.initialRegion && {
              initialRegion: request.initialRegion,
            }),
        });
        if (result) {
          if (copyFailureSequence.current === previousCopyFailure)
            setCopyRetry(undefined);
          setHasCapture(true);
        } else if (request.restoreHidden) {
          await invoke("hide_main");
        }
      } catch (cause) {
        if (request.restoreHidden) {
          await invoke("external_capture_failed", {
            message: String(cause).slice(0, 1000),
            restoreHidden: true,
          });
        } else {
          throw cause;
        }
      }
    });
  }

  function startCapture(delay: number, initialRegion?: DesktopRect) {
    if (busyRef.current || countdownTimer.current !== undefined) return;
    const request: CaptureRequest = {
      kind: "region",
      entry: "button",
      initialRegion,
    };
    if (delay === 0) {
      requestCapture(request);
      return;
    }
    setError("");
    setMessage("");
    const deadline = performance.now() + delay * 1000;
    function tick() {
      const remaining = deadline - performance.now();
      if (remaining <= 0) {
        requestCapture(request);
        return;
      }
      const seconds = Math.ceil(remaining / 1000);
      setCountdown(seconds);
      countdownTimer.current = window.setTimeout(
        tick,
        Math.ceil(remaining - (seconds - 1) * 1000),
      );
    }
    tick();
  }

  async function refreshSettings(resetDraft: boolean) {
    const sequence = ++settingsSequence.current;
    try {
      const result = await invoke<SettingsStatus>("get_settings");
      if (!result || sequence !== settingsSequence.current) return;
      setSettingsStatus(result);
      setSettingsDraft((previous) =>
        resetDraft || !previous ? result.settings : previous,
      );
      setSettingsError("");
    } catch (cause) {
      if (sequence === settingsSequence.current)
        setSettingsError(String(cause));
    }
  }

  async function reloadSettings() {
    const result = await invoke<SettingsStatus>("reload_settings");
    settingsSequence.current++;
    setSettingsStatus(result);
    setSettingsDraft(result.settings);
    setSettingsError("");
  }

  function resetSettings(fields: (keyof EditableSettings)[]) {
    if (!settingsStatus || !settingsDraft) return;
    const defaults = settingsStatus.defaults;
    let next = { ...settingsDraft };
    for (const field of fields) {
      // Omitting an optional override leaves the saved value in place.
      let value = defaults[field];
      if (value === undefined && next[field] !== undefined) {
        if (field === "outputCornerRadius") value = 0;
        else if (field === "outputBorder") value = DEFAULT_OUTPUT_BORDER;
        else if (field === "outputShadow") value = DEFAULT_OUTPUT_SHADOW;
        else if (field === "pinThumbnailSize")
          value = DEFAULT_PIN_THUMBNAIL_SIZE;
        else if (field === "recoverableClosedPins")
          value = DEFAULT_RECOVERABLE_CLOSED_PINS;
        else if (field === "pasteFilePathsAsText") value = true;
        else if (field === "pickerLowercaseHex") value = false;
        else if (field === "toolbarAlignment") value = "right";
        else if (field === "magnifierPreferences")
          value = DEFAULT_MAGNIFIER_PREFERENCES;
        else if (
          field === "quickSaveDirectory" ||
          field === "quickSaveDirectoryPattern" ||
          field === "outputNameTemplate" ||
          field === "exportBackgroundColor"
        )
          value = "";
      }
      next = { ...next, [field]: value };
    }
    setSettingsDraft(next);
    setSettingsError("");
    setSettingsMessage("已恢复默认值，保存设置后生效。");
  }

  function updatePinBorder(change: Partial<PinBorder>) {
    setSettingsDraft(
      (current) =>
        current && {
          ...current,
          pinBorder: { ...current.pinBorder, ...change },
        },
    );
  }

  function updateMagnifierPreferences(change: Partial<MagnifierPreferences>) {
    setSettingsDraft(
      (current) =>
        current && {
          ...current,
          magnifierPreferences: {
            ...(current.magnifierPreferences ?? DEFAULT_MAGNIFIER_PREFERENCES),
            ...change,
          },
        },
    );
  }

  function openSettings(next: "shortcuts" | "output" = "shortcuts") {
    setPage(next);
    setSettingsMessage("");
    if (desktop && !settingsDraft) void refreshSettings(true);
  }

  const onExternalCapture = useEffectEvent((request: CaptureRequest) => {
    setCustomCaptureOpen(false);
    void requestCapture({ ...request, entry: "external" });
  });
  const onOpenSettings = useEffectEvent(() => openSettings());
  const onSettingsChanged = useEffectEvent(() => void refreshSettings(false));
  const onInitialSettings = useEffectEvent(() => void refreshSettings(true));
  useEffect(() => {
    if (!desktop) return;
    let active = true;
    const unlisteners: (() => void)[] = [];
    for (const pending of [
      listen<CaptureRequest>("pinora://capture", (event) =>
        onExternalCapture(event.payload),
      ),
      listen("pinora://open-settings", () => onOpenSettings()),
      listen("pinora://settings-changed", () => onSettingsChanged()),
      listen("pinora://preview-edited", () => {
        setHasCapture(true);
        setCopyRetry(undefined);
      }),
      listen<string>("pinora://capture-copy-failed", ({ payload }) => {
        ++copyFailureSequence.current;
        setCopyRetry(payload);
      }),
      listen<string>("pinora://capture-copy-recovered", ({ payload }) => {
        setCopyRetry((retry) => (retry === payload ? undefined : retry));
      }),
      listen<string>("pinora://window-error", (event) =>
        setError(event.payload),
      ),
    ]) {
      void pending
        .then((unlisten) => {
          if (active) unlisteners.push(unlisten);
          else unlisten();
        })
        .catch((cause: unknown) => {
          if (active) setTrayError(String(cause));
        });
    }
    void invoke<{ trayAvailable: boolean; trayError: string | null }>(
      "runtime_status",
    )
      .then((status) => {
        if (active && status?.trayError) setTrayError(status.trayError);
      })
      .catch((cause: unknown) => {
        if (active) setTrayError(String(cause));
      });
    void Promise.resolve().then(() => {
      if (active) onInitialSettings();
    });
    return () => {
      active = false;
      unlisteners.forEach((unlisten) => unlisten());
    };
  }, [desktop]);

  return (
    <main className="app-shell">
      <aside className="sidebar" aria-label="主菜单">
        <div className="brand">
          <span className="brand-mark" aria-hidden="true">
            P
          </span>
          <strong>Pinora</strong>
        </div>
        <nav aria-label="页面">
          {(
            [
              ["capture", "截图"],
              ["recent", "近期图片"],
              ["general", "常规设置"],
              ["shortcuts", "快捷键设置"],
              ["output", "截图与输出"],
              ["remote", "远程服务"],
              ["about", "关于"],
            ] as const
          ).map(([key, title]) => (
            <button
              key={key}
              aria-current={page === key ? "page" : undefined}
              onClick={() => {
                if (key === "shortcuts" || key === "output") {
                  openSettings(key);
                } else {
                  if (key === "general" && page !== key) {
                    setGeneralVisit((visit) => visit + 1);
                  }
                  if (key === "remote" && page !== key) {
                    setRemoteVisit((visit) => visit + 1);
                  }
                  setPage(key);
                }
              }}
            >
              {title}
            </button>
          ))}
        </nav>
        <div className="sidebar-bottom">
          <span className="badge">本地优先 · {APP_VERSION}</span>
          <button
            disabled={!desktop}
            onClick={() =>
              void invoke("exit_app").catch((cause: unknown) =>
                setError(String(cause)),
              )
            }
          >
            退出
          </button>
        </div>
      </aside>
      <div className="page-content">
        <header className="page-header">
          <h1>
            {page === "capture"
              ? "截图"
              : page === "recent"
                ? "近期图片"
                : page === "general"
                  ? "常规设置"
                  : page === "shortcuts"
                    ? "快捷键设置"
                    : page === "output"
                      ? "截图与输出"
                      : page === "remote"
                        ? "远程服务"
                        : "关于 Pinora"}
          </h1>
        </header>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        {loginStartupError && (
          <div className="error">
            <p role="alert">{loginStartupError}</p>
            <button type="button" onClick={() => setLoginStartupError("")}>
              关闭提示
            </button>
          </div>
        )}
        {copyRetry && (
          <>
            {!error && (
              <p className="error" role="alert">
                截图已保留。复制到剪贴板失败，可重试复制截图。
              </p>
            )}
            <button
              disabled={busy}
              onClick={() =>
                void run(async () => {
                  await invoke("copy_preview", { copyRetryId: copyRetry });
                  setCopyRetry(undefined);
                  setMessage("已复制图片。");
                })
              }
            >
              重试复制截图
            </button>
          </>
        )}
        {message && <p role="status">{message}</p>}
        <div className={countdown !== undefined ? "toolbar notice" : undefined}>
          <span role="status">
            {countdown !== undefined && `${countdown} 秒后开始截图`}
          </span>
          {countdown !== undefined && (
            <button type="button" onClick={cancelCountdown}>
              取消延时截图
            </button>
          )}
        </div>
        <section aria-labelledby="capture-heading" hidden={page !== "capture"}>
          <h2 id="capture-heading">屏幕截图</h2>
          <p>
            拖动选择截图区域，可在选区工具栏直接标注、上传、保存、贴图或完成截图。
          </p>
          {!desktop && (
            <p className="notice" role="status">
              当前为浏览器界面预览。请在 Windows 或 macOS
              桌面应用中使用截图功能。
            </p>
          )}
          {trayError && (
            <p className="error" role="alert">
              常驻入口异常，请使用主窗口退出：{trayError}
            </p>
          )}
          {!settingsOpen && settingsStatus?.configError && (
            <p className="error" role="alert">
              {settingsStatus.configError}
            </p>
          )}
          {!settingsOpen && settingsStatus?.shortcutError && (
            <p className="error" role="alert">
              {settingsStatus.shortcutError}；可打开设置查看。
            </p>
          )}
          {!settingsOpen && settingsStatus?.warning && (
            <p className="notice" role="status">
              {settingsStatus.warning}
            </p>
          )}
          <div className="toolbar" aria-busy={busy}>
            <button
              className="primary"
              disabled={!desktop || busy}
              onClick={() => startCapture(captureDelay)}
            >
              {countdown !== undefined
                ? "等待截图…"
                : working
                  ? "处理中…"
                  : "开始截图"}
            </button>
            <label>
              截图延时
              <select
                value={captureDelay}
                disabled={!desktop || busy}
                onChange={(event) =>
                  setCaptureDelay(Number(event.target.value))
                }
              >
                {CAPTURE_DELAYS.map((seconds) => (
                  <option key={seconds} value={seconds}>
                    {seconds === 0 ? "立即" : `${seconds} 秒`}
                  </option>
                ))}
              </select>
            </label>
            <button
              disabled={!desktop || busy}
              onClick={() => setCustomCaptureOpen(true)}
            >
              自定义截图
            </button>
            <button
              disabled={!desktop || busy}
              onClick={() => void run(() => invoke("pin_clipboard"))}
            >
              从剪贴板贴图
            </button>
            <button
              disabled={!desktop || busy}
              title="也可将单张图片文件拖入 Pinora 主窗口"
              onClick={() => void run(() => invoke("pin_image_file"))}
            >
              从图片文件贴图
            </button>
            <button
              disabled={!desktop || busy}
              onClick={() =>
                void run(async () => {
                  const count = await invoke<number>("restore_pins");
                  setMessage(
                    count ? `已恢复 ${count} 张贴图。` : "没有需要恢复的贴图。",
                  );
                })
              }
            >
              恢复贴图
            </button>
            <button
              disabled={!desktop || busy}
              onClick={() =>
                void run(async () => {
                  const count = await invoke<number>("restore_pins", {
                    temporarilyHidden: true,
                  });
                  setMessage(
                    count
                      ? `已恢复 ${count} 张临时隐藏的贴图。`
                      : "当前分组没有临时隐藏的贴图。",
                  );
                })
              }
            >
              显示临时隐藏贴图
            </button>
            <button
              disabled={!desktop || busy}
              onClick={() =>
                void run(async () => {
                  const count = await invoke<number>("restore_pins", {
                    recentlyClosed: true,
                  });
                  setMessage(
                    count
                      ? "已恢复最近关闭的贴图。"
                      : "没有最近关闭的贴图可恢复。",
                  );
                })
              }
            >
              恢复最近关闭的贴图
            </button>
            <button
              disabled={!desktop || busy}
              onClick={() =>
                void run(async () => {
                  const count = await invoke<number>("restore_pins", {
                    offScreen: true,
                  });
                  setMessage(
                    count
                      ? `已恢复 ${count} 张离屏贴图。`
                      : "没有离屏贴图可恢复。",
                  );
                })
              }
            >
              恢复离屏贴图
            </button>
            <button
              disabled={!desktop || busy}
              onClick={() => setWhiteboardOpen(true)}
            >
              新建白板
            </button>
            {hasCapture && (
              <>
                <button
                  disabled={!desktop || busy}
                  onClick={() => void run(() => invoke("open_preview"))}
                >
                  打开截图操作栏
                </button>
                <button
                  disabled={!desktop || busy}
                  onClick={() =>
                    void run(async () => {
                      if (
                        await invoke<boolean>("save_preview", {
                          format: "png",
                          timestamp: saveTimestamp(),
                        })
                      )
                        setMessage("已保存截图。");
                    })
                  }
                >
                  保存截图为 PNG
                </button>
              </>
            )}
          </div>
          <p className="hint">
            松开鼠标后可以拖动选区或重新框选，按 Enter 完成截图，Esc 取消。macOS
            首次使用需要屏幕录制权限。
          </p>
        </section>
        {desktop && (
          <PinGroupControls busy={busy} hidden={page !== "capture"} run={run} />
        )}
        {customCaptureOpen && (
          <CustomCaptureDialog
            locked={busy}
            onDismiss={() => setCustomCaptureOpen(false)}
            onStart={(initialRegion, delay) => {
              setCustomCaptureOpen(false);
              startCapture(delay, initialRegion);
            }}
          />
        )}
        {whiteboardOpen && (
          <ServiceDialog
            title="新建白板"
            onDismiss={() => setWhiteboardOpen(false)}
          >
            <form
              onSubmit={(event) => {
                event.preventDefault();
                if (busyRef.current) return;
                const values = new FormData(event.currentTarget);
                setWhiteboardOpen(false);
                void run(async () => {
                  await invoke("open_whiteboard", {
                    width: Number(values.get("width")),
                    height: Number(values.get("height")),
                    transparent: values.get("background") === "transparent",
                  });
                  setCopyRetry(undefined);
                  setHasCapture(true);
                });
              }}
            >
              <div className="service-fields">
                <label>
                  宽度（px）
                  <input
                    name="width"
                    type="number"
                    min={1}
                    max={8192}
                    defaultValue={800}
                    required
                  />
                </label>
                <label>
                  高度（px）
                  <input
                    name="height"
                    type="number"
                    min={1}
                    max={8192}
                    defaultValue={600}
                    required
                  />
                </label>
                <label>
                  背景
                  <select name="background" defaultValue="white">
                    <option value="white">白色</option>
                    <option value="transparent">透明</option>
                  </select>
                </label>
              </div>
              <div className="dialog-actions">
                <button type="button" onClick={() => setWhiteboardOpen(false)}>
                  取消
                </button>
                <button type="submit" className="primary" disabled={busy}>
                  创建并编辑
                </button>
              </div>
            </form>
          </ServiceDialog>
        )}
        {page === "recent" && (
          <RecentImages
            desktop={desktop}
            onOpen={(id) => void requestCapture({ kind: "recent", id })}
            configError={settingsStatus?.configError}
            canReloadConfig={settingsStatus?.canReloadConfig}
            onReloadSettings={reloadSettings}
          />
        )}
        <LoginStartupSettings
          desktop={desktop}
          visit={page === "general" ? generalVisit : undefined}
          onError={setLoginStartupError}
        />
        {page === "remote" && <ImageHostSettings desktop={desktop} />}
        <RemoteOcrSettings
          desktop={desktop}
          visit={page === "remote" ? remoteVisit : undefined}
        />
        {page === "remote" && <TranslationSettings desktop={desktop} />}
        {settingsOpen && (
          <section aria-labelledby="settings-heading">
            <h2 id="settings-heading" ref={settingsHeading} tabIndex={-1}>
              {page === "shortcuts" ? "全局快捷键" : "标注、保存与窗口"}
            </h2>
            {settingsStatus?.configError && (
              <p className="error" role="alert">
                {settingsStatus.configError}
              </p>
            )}
            {settingsStatus?.canReloadConfig && (
              <button
                disabled={busy || settingsStatus.initializing}
                onClick={() =>
                  void run(async () => {
                    setSettingsError("");
                    setSettingsMessage("");
                    try {
                      await reloadSettings();
                      setSettingsMessage("设置已重新读取。");
                    } catch (cause) {
                      setSettingsError(String(cause));
                    }
                  })
                }
              >
                修复文件后重新读取设置
              </button>
            )}
            {settingsStatus?.shortcutError && (
              <p className="error" role="alert">
                {settingsStatus.shortcutError}
              </p>
            )}
            {settingsStatus?.warning && (
              <p className="notice" role="status">
                {settingsStatus.warning}
              </p>
            )}
            {settingsError && (
              <p className="error" role="alert">
                {settingsError}
              </p>
            )}
            {settingsMessage && <p role="status">{settingsMessage}</p>}
            {settingsDraft && settingsStatus ? (
              <>
                {page === "shortcuts" && (
                  <p>
                    {settingsStatus.initializing
                      ? "正在初始化快捷键…"
                      : settingsStatus.shortcutActive
                        ? `截图快捷键已注册：${settingsStatus.settings.shortcut}。`
                        : settingsStatus.settings.shortcutEnabled
                          ? "截图快捷键未注册；主窗口和托盘仍可使用。"
                          : "截图快捷键已关闭。"}
                  </p>
                )}
                <div className="settings-fields">
                  <div className="settings-group" hidden={page !== "shortcuts"}>
                    <div className="shortcut-setting">
                      <div className="setting-row">
                        <label>
                          <input
                            type="checkbox"
                            checked={settingsDraft.shortcutEnabled}
                            onChange={(event) =>
                              setSettingsDraft({
                                ...settingsDraft,
                                shortcutEnabled: event.target.checked,
                              })
                            }
                          />
                          启用区域截图快捷键
                        </label>
                        <button
                          className="reset-setting"
                          aria-label="恢复截图快捷键默认设置"
                          title="恢复截图快捷键默认设置"
                          disabled={busy}
                          onClick={() =>
                            resetSettings(["shortcutEnabled", "shortcut"])
                          }
                        >
                          恢复默认
                        </button>
                      </div>
                      <ShortcutInput
                        label="截图快捷键"
                        value={settingsDraft.shortcut}
                        onChange={(shortcut) =>
                          setSettingsDraft({ ...settingsDraft, shortcut })
                        }
                      />
                      <p className="hint">
                        默认 Windows 为 Ctrl+Shift+9，macOS 为
                        Command+Shift+9；点击录制后按下组合键，也可勾选修饰键并选择按键。
                        Windows 的 F12 为系统保留键，系统占用的快捷键无法绑定。
                      </p>
                      <p className="hint">
                        保存设置时会尝试注册并检测系统热键占用；解除占用后再次保存即可重试。
                        全局快捷键没有“最后设置者优先”，无法强制抢占或显示占用程序名称。
                        F1、F3 等单功能键容易与软件操作重叠，建议加
                        Ctrl/Alt/Shift。
                        注册成功也不保证能收到被其他软件拦截的按键；软件内部快捷键和游戏输入拦截无法完整检测。
                      </p>
                    </div>
                    <div className="shortcut-setting">
                      <div className="setting-row">
                        <label>
                          <input
                            type="checkbox"
                            checked={settingsDraft.pinShortcutEnabled}
                            onChange={(event) =>
                              setSettingsDraft({
                                ...settingsDraft,
                                pinShortcutEnabled: event.target.checked,
                              })
                            }
                          />
                          启用贴图快捷键
                        </label>
                        <button
                          className="reset-setting"
                          aria-label="恢复贴图快捷键默认设置"
                          title="恢复贴图快捷键默认设置"
                          disabled={busy}
                          onClick={() =>
                            resetSettings(["pinShortcutEnabled", "pinShortcut"])
                          }
                        >
                          恢复默认
                        </button>
                      </div>
                      <ShortcutInput
                        label="贴图快捷键"
                        value={settingsDraft.pinShortcut}
                        onChange={(pinShortcut) =>
                          setSettingsDraft({ ...settingsDraft, pinShortcut })
                        }
                      />
                      <p className="hint">
                        贴图快捷键默认 Ctrl/Command+Shift+0，可设为 F3。
                        截图操作栏打开时贴出当前截图，其余情况下优先贴出新复制的内容。
                        剪贴板为空或同一次复制已贴出时，可恢复最近关闭的贴图。
                        {settingsStatus.pinShortcutActive
                          ? `贴图快捷键已注册：${settingsStatus.settings.pinShortcut}。`
                          : settingsStatus.settings.pinShortcutEnabled
                            ? "贴图快捷键未注册。"
                            : "贴图快捷键已关闭。"}
                      </p>
                    </div>
                  </div>
                  <div className="settings-group" hidden={page !== "output"}>
                    <div className="setting-row">
                      <label>
                        操作栏对齐
                        <select
                          value={settingsDraft.toolbarAlignment ?? "right"}
                          disabled={busy}
                          onChange={(event) => {
                            const toolbarAlignment =
                              event.currentTarget.value === "left"
                                ? "left"
                                : "right";
                            setSettingsDraft({
                              ...settingsDraft,
                              toolbarAlignment,
                            });
                          }}
                        >
                          <option value="right">右对齐</option>
                          <option value="left">左对齐</option>
                        </select>
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复操作栏对齐默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["toolbarAlignment"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label>
                        默认展开的标注菜单
                        <select
                          value={settingsDraft.annotationDefaultMenu}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              annotationDefaultMenu: event.target
                                .value as EditableSettings["annotationDefaultMenu"],
                            })
                          }
                        >
                          <option value="shape">形状</option>
                          <option value="text">文字</option>
                          <option value="step">步骤标记</option>
                          <option value="redact">马赛克与模糊</option>
                          <option value="none">收起</option>
                        </select>
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复标注菜单默认设置"
                        title="恢复标注菜单默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["annotationDefaultMenu"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label className="toggle">
                        <input
                          type="checkbox"
                          checked={settingsDraft.stepAutoText !== false}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              stepAutoText: event.target.checked,
                            })
                          }
                        />
                        添加步骤后输入说明
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复步骤说明默认设置"
                        title="恢复步骤说明默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["stepAutoText"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label>
                        默认保存格式
                        <select
                          value={settingsDraft.defaultFormat}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              defaultFormat: event.target
                                .value as EditableSettings["defaultFormat"],
                            })
                          }
                        >
                          <option value="png">PNG</option>
                          <option value="jpeg">JPG</option>
                          <option value="webp">WebP（无损）</option>
                        </select>
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复默认保存格式"
                        title="恢复默认保存格式"
                        disabled={busy}
                        onClick={() => resetSettings(["defaultFormat"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label>
                        JPG 画质（默认 {DEFAULT_JPEG_QUALITY}）
                        <input
                          type="range"
                          min={1}
                          max={100}
                          step={1}
                          value={jpegQuality}
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              jpegQuality: event.currentTarget.valueAsNumber,
                            })
                          }
                        />
                        <span aria-hidden="true">{jpegQuality}</span>
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复 JPG 画质默认设置"
                        title="恢复 JPG 画质默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["jpegQuality"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label>
                        导出圆角半径
                        <input
                          id="output-corner-radius"
                          type="number"
                          min={0}
                          max={MAX_OUTPUT_CORNER_RADIUS}
                          step={1}
                          aria-describedby="output-corner-radius-hint"
                          aria-invalid={!validCornerRadius}
                          value={cornerRadius}
                          disabled={busy}
                          onChange={(event) => {
                            const value = event.currentTarget.valueAsNumber;
                            setSettingsDraft({
                              ...settingsDraft,
                              outputCornerRadius: Number.isFinite(value)
                                ? value
                                : "",
                            });
                          }}
                        />
                        px
                        <span
                          className="output-corner-sample"
                          data-format={settingsDraft.defaultFormat}
                          style={{
                            padding: sampleShadowWidth,
                            background:
                              exportBackgroundEnabled &&
                              validExportBackgroundColor
                                ? exportBackgroundColor
                                : undefined,
                          }}
                          aria-hidden="true"
                        >
                          <span
                            style={{
                              borderRadius: sampleRadius
                                ? sampleRadius + sampleBorder
                                : 0,
                              border: sampleBorder
                                ? `${sampleBorder}px solid ${outputBorderColor}`
                                : undefined,
                              boxShadow: sampleShadowStyle,
                            }}
                          >
                            <span style={{ borderRadius: sampleRadius }} />
                          </span>
                        </span>
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复导出圆角默认设置"
                        title="恢复导出圆角默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["outputCornerRadius"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="output-corner-radius-hint">
                      以原图像素计，0 保留直角。棋盘格代表透明，JPEG 默认填白。
                    </p>
                    <div className="setting-row">
                      <label>
                        导出边框宽度
                        <input
                          id="output-border-width"
                          type="number"
                          min={0}
                          max={MAX_OUTPUT_BORDER_WIDTH}
                          step={1}
                          aria-describedby="output-border-hint"
                          aria-invalid={!validOutputBorderWidth}
                          value={outputBorderWidth}
                          disabled={busy}
                          onChange={(event) => {
                            const width = event.currentTarget.valueAsNumber;
                            setSettingsDraft({
                              ...settingsDraft,
                              outputBorder: {
                                ...outputBorder,
                                width: Number.isFinite(width) ? width : "",
                              },
                            });
                          }}
                        />
                        px
                      </label>
                    </div>
                    <div className="setting-row">
                      <label>
                        导出边框颜色
                        <input
                          id="output-border-color"
                          type="color"
                          aria-invalid={!validOutputBorderColor}
                          value={outputBorderColor}
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              outputBorder: {
                                ...outputBorder,
                                color: event.currentTarget.value,
                              },
                            })
                          }
                        />
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复导出边框默认设置"
                        title="恢复导出边框默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["outputBorder"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="output-border-hint">
                      0
                      关闭边框。文件导出的宽和高各增加两倍边框宽度，以原图像素计。
                    </p>
                    <div className="setting-row">
                      <label>
                        导出阴影宽度
                        <input
                          id="output-shadow-width"
                          type="number"
                          min={0}
                          max={MAX_OUTPUT_SHADOW_WIDTH}
                          step={1}
                          aria-describedby="output-shadow-hint"
                          aria-invalid={!validOutputShadowWidth}
                          value={outputShadowWidth}
                          disabled={busy}
                          onChange={(event) => {
                            const width = event.currentTarget.valueAsNumber;
                            setSettingsDraft({
                              ...settingsDraft,
                              outputShadow: {
                                ...outputShadow,
                                width: Number.isFinite(width) ? width : "",
                              },
                            });
                          }}
                        />
                        px
                      </label>
                    </div>
                    <div className="setting-row">
                      <label>
                        导出阴影颜色
                        <input
                          id="output-shadow-color"
                          type="color"
                          aria-invalid={!validOutputShadowColor}
                          value={outputShadowColor}
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              outputShadow: {
                                ...outputShadow,
                                color: event.currentTarget.value,
                              },
                            })
                          }
                        />
                      </label>
                    </div>
                    <div className="setting-row">
                      <label>
                        导出阴影不透明度
                        <input
                          id="output-shadow-opacity"
                          type="number"
                          min={0}
                          max={100}
                          step={1}
                          aria-describedby="output-shadow-hint"
                          aria-invalid={!validOutputShadowOpacity}
                          value={outputShadowOpacity}
                          disabled={busy}
                          onChange={(event) => {
                            const opacity = event.currentTarget.valueAsNumber;
                            setSettingsDraft({
                              ...settingsDraft,
                              outputShadow: {
                                ...outputShadow,
                                opacity: Number.isFinite(opacity)
                                  ? opacity
                                  : "",
                              },
                            });
                          }}
                        />
                        %
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复导出阴影默认设置"
                        title="恢复导出阴影默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["outputShadow"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="output-shadow-hint">
                      宽度或不透明度为 0
                      时关闭阴影。启用阴影后，导出的宽和高各增加两倍阴影宽度，以原图像素计。
                    </p>
                    <div
                      className="setting-row"
                      role="group"
                      aria-label="导出背景"
                    >
                      <label className="toggle">
                        <input
                          id="export-background-enabled"
                          type="checkbox"
                          aria-describedby="export-background-hint"
                          checked={exportBackgroundEnabled}
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              exportBackgroundColor: event.currentTarget.checked
                                ? DEFAULT_EXPORT_BACKGROUND_COLOR
                                : "",
                            })
                          }
                        />
                        填充导出背景
                      </label>
                      <label>
                        背景颜色
                        <input
                          id="export-background-color"
                          type="color"
                          aria-label="导出背景颜色"
                          aria-invalid={!validExportBackgroundColor}
                          value={
                            exportBackgroundEnabled &&
                            validExportBackgroundColor
                              ? exportBackgroundColor
                              : DEFAULT_EXPORT_BACKGROUND_COLOR
                          }
                          disabled={busy || !exportBackgroundEnabled}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              exportBackgroundColor: event.currentTarget.value,
                            })
                          }
                        />
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复导出背景默认设置"
                        title="恢复导出背景默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["exportBackgroundColor"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="export-background-hint">
                      纯色填充导出文件的透明区域。上方示意图展示所选导出样式。
                    </p>
                    <div className="setting-row">
                      <label>
                        快速保存目录
                        <input
                          id="quick-save-directory"
                          type="text"
                          aria-describedby="quick-save-directory-hint"
                          autoComplete="off"
                          spellCheck={false}
                          value={settingsDraft.quickSaveDirectory ?? ""}
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              quickSaveDirectory: event.currentTarget.value,
                            })
                          }
                        />
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复快速保存目录默认设置"
                        title="恢复快速保存目录默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["quickSaveDirectory"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="quick-save-directory-hint">
                      请输入绝对路径。目录和路径模板都留空时，使用「下载/Pinora」。
                    </p>
                    <div className="setting-row">
                      <label>
                        快速保存路径模板
                        <input
                          id="quick-save-directory-pattern"
                          type="text"
                          aria-describedby="quick-save-directory-pattern-hint"
                          autoComplete="off"
                          autoCapitalize="none"
                          spellCheck={false}
                          placeholder="截图归档"
                          value={settingsDraft.quickSaveDirectoryPattern ?? ""}
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              quickSaveDirectoryPattern:
                                event.currentTarget.value,
                            })
                          }
                        />
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复快速保存路径默认模板"
                        title="恢复快速保存路径默认模板"
                        disabled={busy}
                        onClick={() =>
                          resetSettings(["quickSaveDirectoryPattern"])
                        }
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="quick-save-directory-pattern-hint">
                      模板优先于固定目录。相对路径从系统下载目录开始，目标文件夹须已存在。
                      可用 <code>%VAR%</code>、<code>$VAR</code> 或{" "}
                      <code>{"${VAR}"}</code> 引用环境变量，<code>%%</code> 和{" "}
                      <code>$$</code> 分别表示原样的百分号和美元符号。
                      留空使用固定目录。
                    </p>
                    <div className="setting-row">
                      <label>
                        图片文件名模板
                        <input
                          id="output-name-template"
                          type="text"
                          aria-describedby="output-name-template-hint"
                          autoComplete="off"
                          autoCapitalize="none"
                          spellCheck={false}
                          placeholder="Pinora_$yyyyMMddhhmmss$"
                          value={settingsDraft.outputNameTemplate ?? ""}
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              outputNameTemplate: event.currentTarget.value,
                            })
                          }
                        />
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复图片文件名默认模板"
                        title="恢复图片文件名默认模板"
                        disabled={busy}
                        onClick={() => resetSettings(["outputNameTemplate"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="output-name-template-hint">
                      留空使用默认模板。示例{" "}
                      <code>截图_$yyyy-MM-dd$_$seq$</code>，<code>$seq$</code>{" "}
                      从 001 开始。日期和时间写在 <code>$...$</code> 内，可用{" "}
                      <code>yyyy、yy、MM、dd、HH、hh、mm、ss</code>（24
                      小时制）。<code>$$</code>{" "}
                      表示一个美元符号，扩展名随保存格式添加。
                    </p>
                    <div className="setting-row">
                      <label>
                        <input
                          type="checkbox"
                          checked={settingsDraft.copyOnComplete}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              copyOnComplete: event.target.checked,
                            })
                          }
                        />
                        完成截图时复制到剪贴板
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复完成截图复制默认设置"
                        title="恢复完成截图复制默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["copyOnComplete"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label>
                        <input
                          type="checkbox"
                          checked={settingsDraft.alwaysOnTop}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              alwaysOnTop: event.target.checked,
                            })
                          }
                        />
                        设置窗口默认置顶
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复窗口置顶默认设置"
                        title="恢复窗口置顶默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["alwaysOnTop"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label>
                        截图边框粗细
                        <input
                          type="number"
                          min="1"
                          max="12"
                          step="1"
                          value={settingsDraft.selectionBorderWidth}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              selectionBorderWidth: Number(event.target.value),
                            })
                          }
                        />
                        像素
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复边框粗细默认设置"
                        title="恢复边框粗细默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["selectionBorderWidth"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label>
                        截图边框颜色
                        <input
                          type="color"
                          value={settingsDraft.selectionBorderColor}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              selectionBorderColor: event.target.value,
                            })
                          }
                        />
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复边框颜色默认设置"
                        title="恢复边框颜色默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["selectionBorderColor"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint">截图边框用于选区和截图编辑器。</p>
                    <div className="setting-row">
                      <label>
                        取色 HEX 字母大小写
                        <select
                          id="picker-hex-case"
                          value={
                            settingsDraft.pickerLowercaseHex
                              ? "lowercase"
                              : "uppercase"
                          }
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              pickerLowercaseHex:
                                event.currentTarget.value === "lowercase",
                            })
                          }
                        >
                          <option value="uppercase">大写</option>
                          <option value="lowercase">小写</option>
                        </select>
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复取色 HEX 大小写默认设置"
                        title="恢复取色 HEX 大小写默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["pickerLowercaseHex"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <MagnifierSettings
                      preferences={
                        settingsDraft.magnifierPreferences ??
                        DEFAULT_MAGNIFIER_PREFERENCES
                      }
                      disabled={busy}
                      onChange={updateMagnifierPreferences}
                      onReset={() => resetSettings(["magnifierPreferences"])}
                    />
                    <div className="setting-row">
                      <label>
                        贴图边框宽度
                        <input
                          type="number"
                          min="1"
                          max="12"
                          step="1"
                          value={settingsDraft.pinBorder.width}
                          onChange={(event) =>
                            updatePinBorder({
                              width: Number(event.target.value),
                            })
                          }
                        />
                        像素
                      </label>
                    </div>
                    <div className="setting-row">
                      <label>
                        贴图边框颜色
                        <input
                          type="color"
                          value={settingsDraft.pinBorder.color}
                          onChange={(event) =>
                            updatePinBorder({ color: event.target.value })
                          }
                        />
                      </label>
                    </div>
                    <div className="setting-row">
                      <label>
                        贴图边框线型
                        <select
                          value={settingsDraft.pinBorder.lineStyle}
                          onChange={(event) =>
                            updatePinBorder({
                              lineStyle: event.target
                                .value as PinBorder["lineStyle"],
                            })
                          }
                        >
                          <option value="solid">实线</option>
                          <option value="dashed">虚线</option>
                        </select>
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复贴图边框默认设置"
                        title="恢复贴图边框默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["pinBorder"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint">贴图边框保存后用于新打开的贴图。</p>
                    <div className="setting-row">
                      <label>
                        新贴图默认背景
                        <select
                          aria-label="新贴图默认背景"
                          value={settingsDraft.pinBackground ?? "transparent"}
                          onChange={(event) => {
                            const option = pinBackgroundOptions.find(
                              ({ value }) => value === event.target.value,
                            );
                            if (option)
                              setSettingsDraft({
                                ...settingsDraft,
                                pinBackground: option.value,
                              });
                          }}
                        >
                          {pinBackgroundOptions.map(({ value, label }) => (
                            <option key={value} value={value}>
                              {label}
                            </option>
                          ))}
                        </select>
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复新贴图背景默认设置"
                        title="恢复新贴图背景默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["pinBackground"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <div className="setting-row">
                      <label>
                        贴图缩略尺寸
                        <input
                          id="pin-thumbnail-size"
                          type="number"
                          min={MIN_PIN_THUMBNAIL_SIZE}
                          max={MAX_PIN_THUMBNAIL_SIZE}
                          step={1}
                          aria-describedby="pin-thumbnail-size-hint"
                          aria-invalid={!validPinThumbnailSize}
                          value={pinThumbnailSize}
                          disabled={busy}
                          onChange={(event) => {
                            const size = event.currentTarget.valueAsNumber;
                            setSettingsDraft({
                              ...settingsDraft,
                              pinThumbnailSize: Number.isFinite(size)
                                ? size
                                : "",
                            });
                          }}
                        />
                        逻辑像素
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复贴图缩略尺寸默认设置"
                        title="恢复贴图缩略尺寸默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["pinThumbnailSize"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="pin-thumbnail-size-hint">
                      缩略贴图的最长边上限，默认 {DEFAULT_PIN_THUMBNAIL_SIZE}{" "}
                      逻辑像素。保存后在下次缩略时生效。
                    </p>
                    <div className="setting-row">
                      <label>
                        可恢复的关闭贴图数量
                        <input
                          id="recoverable-closed-pins"
                          type="number"
                          min={0}
                          max={MAX_RECOVERABLE_CLOSED_PINS}
                          step={1}
                          aria-describedby="recoverable-closed-pins-hint"
                          aria-invalid={!validRecoverableClosedPins}
                          value={recoverableClosedPins}
                          disabled={busy}
                          onChange={(event) => {
                            const count = event.currentTarget.valueAsNumber;
                            setSettingsDraft({
                              ...settingsDraft,
                              recoverableClosedPins: Number.isFinite(count)
                                ? count
                                : "",
                            });
                          }}
                        />
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复可恢复的关闭贴图数量默认设置"
                        title="恢复可恢复的关闭贴图数量默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["recoverableClosedPins"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="recoverable-closed-pins-hint">
                      默认保留 {DEFAULT_RECOVERABLE_CLOSED_PINS} 张。设为 0
                      会关闭恢复功能。降低上限并保存时，会从最早关闭的贴图开始移除超出上限的记录。
                    </p>
                    <div className="setting-row">
                      <label className="toggle">
                        <input
                          id="paste-file-paths-as-text"
                          type="checkbox"
                          aria-describedby="paste-file-paths-as-text-hint"
                          checked={settingsDraft.pasteFilePathsAsText ?? true}
                          disabled={busy}
                          onChange={(event) =>
                            setSettingsDraft({
                              ...settingsDraft,
                              pasteFilePathsAsText: event.currentTarget.checked,
                            })
                          }
                        />
                        文件路径贴为文字
                      </label>
                      <button
                        className="reset-setting"
                        aria-label="恢复文件路径贴为文字默认设置"
                        title="恢复文件路径贴为文字默认设置"
                        disabled={busy}
                        onClick={() => resetSettings(["pasteFilePathsAsText"])}
                      >
                        恢复默认
                      </button>
                    </div>
                    <p className="hint" id="paste-file-paths-as-text-hint">
                      PNG、JPEG、BMP、ICO、TGA、TIFF 和 GIF
                      文件首次贴出图片。多帧 GIF
                      可播放。开启后，同一次复制的图片文件再次贴出时会显示完整路径，非图片文件直接贴出完整路径。
                    </p>
                  </div>
                </div>
                <div className="toolbar settings-actions">
                  <button
                    className="primary"
                    disabled={
                      busy ||
                      !!settingsStatus.configError ||
                      settingsStatus.initializing
                    }
                    onClick={() =>
                      void run(async () => {
                        setSettingsError("");
                        setSettingsMessage("");
                        const invalidOutput = [
                          !validCornerRadius &&
                            `请输入 0 到 ${MAX_OUTPUT_CORNER_RADIUS} 的整数像素半径。`,
                          !validOutputBorderWidth &&
                            `请输入 0 到 ${MAX_OUTPUT_BORDER_WIDTH} 的整数像素边框宽度。`,
                          !validOutputBorderColor &&
                            "请选择有效的导出边框颜色。",
                          !validOutputShadowWidth &&
                            `请输入 0 到 ${MAX_OUTPUT_SHADOW_WIDTH} 的整数像素阴影宽度。`,
                          !validOutputShadowColor &&
                            "请选择有效的导出阴影颜色。",
                          !validOutputShadowOpacity &&
                            "请输入 0 到 100 的整数阴影不透明度。",
                          !validExportBackgroundColor &&
                            "请选择有效的导出背景颜色。",
                          !validPinThumbnailSize &&
                            `贴图缩略尺寸须为 ${MIN_PIN_THUMBNAIL_SIZE} 到 ${MAX_PIN_THUMBNAIL_SIZE} 的整数逻辑像素。`,
                          !validRecoverableClosedPins &&
                            `可恢复的关闭贴图数量须为 0 到 ${MAX_RECOVERABLE_CLOSED_PINS} 的整数。`,
                        ].find(Boolean);
                        if (invalidOutput) {
                          setPage("output");
                          setSettingsError(invalidOutput);
                          return;
                        }
                        const {
                          outputCornerRadius,
                          outputBorder: borderDraft,
                          outputShadow: shadowDraft,
                          pinThumbnailSize: thumbnailSizeDraft,
                          recoverableClosedPins: recoverableClosedPinsDraft,
                          ...otherSettings
                        } = settingsDraft;
                        const requested: EditableSettings = {
                          ...otherSettings,
                          ...(outputCornerRadius !== undefined && {
                            outputCornerRadius: Number(cornerRadius),
                          }),
                          ...(borderDraft !== undefined && {
                            outputBorder: {
                              width: Number(outputBorderWidth),
                              color: outputBorderColor,
                            },
                          }),
                          ...(shadowDraft !== undefined && {
                            outputShadow: {
                              width: Number(outputShadowWidth),
                              color: outputShadowColor,
                              opacity: Number(outputShadowOpacity),
                            },
                          }),
                          ...(thumbnailSizeDraft !== undefined && {
                            pinThumbnailSize: Number(pinThumbnailSize),
                          }),
                          ...(recoverableClosedPinsDraft !== undefined && {
                            recoverableClosedPins: Number(
                              recoverableClosedPins,
                            ),
                          }),
                        };
                        const sequence = ++settingsSequence.current;
                        try {
                          const result = await invoke<SettingsStatus>(
                            "save_settings",
                            { requested },
                          );
                          if (sequence !== settingsSequence.current) return;
                          setSettingsStatus(result);
                          setSettingsDraft(result.settings);
                          if (
                            !result.shortcutError &&
                            result.settings.annotationDefaultMenu ===
                              settingsDraft.annotationDefaultMenu
                          )
                            setSettingsMessage("设置已保存。");
                        } catch (cause) {
                          if (sequence === settingsSequence.current)
                            setSettingsError(String(cause));
                        }
                      })
                    }
                  >
                    保存设置
                  </button>
                  <button
                    disabled={busy}
                    onClick={() =>
                      resetSettings(
                        page === "shortcuts"
                          ? [
                              "shortcutEnabled",
                              "shortcut",
                              "pinShortcutEnabled",
                              "pinShortcut",
                            ]
                          : [
                              "annotationDefaultMenu",
                              "toolbarAlignment",
                              "stepAutoText",
                              "defaultFormat",
                              "jpegQuality",
                              "outputCornerRadius",
                              "outputBorder",
                              "outputShadow",
                              "exportBackgroundColor",
                              "quickSaveDirectory",
                              "quickSaveDirectoryPattern",
                              "outputNameTemplate",
                              "alwaysOnTop",
                              "copyOnComplete",
                              "selectionBorderWidth",
                              "selectionBorderColor",
                              "pickerLowercaseHex",
                              "magnifierPreferences",
                              "pinBorder",
                              "pinBackground",
                              "pinThumbnailSize",
                              "recoverableClosedPins",
                              "pasteFilePathsAsText",
                            ],
                      )
                    }
                  >
                    恢复本页默认设置
                  </button>
                  <button disabled={busy} onClick={() => setPage("capture")}>
                    关闭设置
                  </button>
                </div>
              </>
            ) : (
              <p>
                {desktop
                  ? "正在读取设置…"
                  : "浏览器仅支持界面预览，请在桌面应用中修改设置。"}
              </p>
            )}
          </section>
        )}
        {page === "about" && (
          <section>
            <h2>
              Pinora · {APP_VERSION.includes("-") && "技术预览 "}
              {APP_VERSION}
            </h2>
            <p>本地优先的截图与贴图工具。</p>
            <p>
              截图后直接使用图片下方的操作栏。贴图可拖动移动、滚轮缩放，Esc
              关闭，右键打开操作栏，双击标注继续编辑。
            </p>
            <p>
              关闭设置窗口后可从系统托盘继续使用；截图默认在完成时复制到剪贴板，并自动暂存到近期图片；退出无需确认，自动保存失败不会阻止操作。
            </p>
            <button
              disabled={!desktop || busy}
              onClick={() => void run(() => invoke("open_logs_directory"))}
            >
              打开日志目录
            </button>
            <p className="hint">
              升级前请从托盘完全退出旧版，再运行安装包。覆盖安装会保留配置和近期图片；若曾安装多份，请核对快捷方式目标。
            </p>
            <p className="hint">
              截图和贴图使用「远程服务」中的默认
              OCR，可在独立窗口编辑、复制，或切换配置重新识别。
            </p>
          </section>
        )}
      </div>
    </main>
  );
}
