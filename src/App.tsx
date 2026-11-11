import { useEffect, useEffectEvent, useRef, useState } from "react";
import { invoke, isTauri } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { ShortcutInput } from "./ShortcutInput";
import { RecentImages } from "./RecentImages";
import {
  type Capture,
  type EditableSettings,
  type SettingsStatus,
} from "./contracts";

type CaptureRequest = {
  kind: "region";
  restoreHidden?: boolean;
  requiresConfirmation?: boolean;
  previewRevision?: string;
};
type RecentRequest = { kind: "recent"; id: string; previewRevision?: string };
type ClearRequest = { kind: "clear"; previewRevision?: string };
type PreviewRequest = CaptureRequest | RecentRequest | ClearRequest;
type PreviewCheck = { required: boolean; revision: string };

export function App() {
  const desktop = isTauri();
  const [capture, setCapture] = useState<Capture>();
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);
  const busyRef = useRef(false);
  const replaceDialog = useRef<HTMLDialogElement>(null);
  const pendingCapture = useRef<PreviewRequest>({ kind: "region" });
  const [clearing, setClearing] = useState(false);
  const checkingCapture = useRef(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [trayError, setTrayError] = useState("");
  const [page, setPage] = useState<
    "capture" | "recent" | "shortcuts" | "output" | "about"
  >("capture");
  const settingsOpen = page === "shortcuts" || page === "output";
  const [settingsStatus, setSettingsStatus] = useState<SettingsStatus>();
  const [settingsDraft, setSettingsDraft] = useState<EditableSettings>();
  const [settingsError, setSettingsError] = useState("");
  const [settingsMessage, setSettingsMessage] = useState("");
  const settingsSequence = useRef(0);
  const settingsHeading = useRef<HTMLHeadingElement>(null);

  useEffect(() => {
    if (settingsOpen) {
      settingsHeading.current?.focus();
    }
  }, [settingsOpen]);

  async function run(action: () => Promise<void>) {
    if (busyRef.current) return;
    busyRef.current = true;
    setBusy(true);
    setError("");
    setMessage("");
    try {
      await action();
    } catch (cause) {
      setError(String(cause));
    } finally {
      busyRef.current = false;
      setBusy(false);
    }
  }

  function captureScreen(request: PreviewRequest, confirmed = false) {
    const authorization = {
      ...(request.previewRevision && {
        previewRevision: request.previewRevision,
      }),
      ...(confirmed && { confirmed: true }),
    };
    void run(async () => {
      try {
        if (request.kind === "clear") {
          await invoke("clear_preview", authorization);
          setCapture(undefined);
          setSaved(false);
          return;
        }
        const result =
          request.kind === "recent"
            ? await invoke<Capture>("recent_open", {
                id: request.id,
                ...authorization,
              })
            : await invoke<Capture | null>("capture_region", authorization);
        if (result) {
          setCapture(result);
          setSaved(false);
        } else if (request.kind !== "recent" && request.restoreHidden) {
          await invoke("hide_main");
        }
      } catch (cause) {
        if (
          request.kind !== "recent" &&
          request.kind !== "clear" &&
          request.restoreHidden
        ) {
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

  async function requestCapture(request: PreviewRequest) {
    if (replaceDialog.current?.open) return;
    if (checkingCapture.current) return;
    if (busyRef.current) {
      if (
        request.kind !== "recent" &&
        request.kind !== "clear" &&
        request.restoreHidden &&
        request.requiresConfirmation !== false
      )
        void invoke("hide_main").catch((cause: unknown) =>
          setError(String(cause)),
        );
      return;
    }
    let requiresConfirmation =
      request.kind === "recent" || request.kind === "clear"
        ? undefined
        : request.requiresConfirmation;
    let revision = request.previewRevision;
    if ((requiresConfirmation === undefined || !revision) && desktop) {
      checkingCapture.current = true;
      try {
        const result = await invoke<PreviewCheck>(
          "preview_requires_confirmation",
        );
        if (result && typeof result.required === "boolean") {
          requiresConfirmation = result.required;
          revision = result.revision;
        } else {
          requiresConfirmation ??= !!(capture && !saved);
        }
      } catch (cause) {
        setError(String(cause));
        return;
      } finally {
        checkingCapture.current = false;
      }
    }
    const checkedRequest = { ...request, previewRevision: revision };
    if (requiresConfirmation ?? (capture && !saved)) {
      pendingCapture.current = checkedRequest;
      setClearing(request.kind === "clear");
      replaceDialog.current?.showModal();
    } else {
      captureScreen(checkedRequest);
    }
  }

  function cancelReplacement() {
    replaceDialog.current?.close();
    if (
      pendingCapture.current.kind !== "recent" &&
      pendingCapture.current.kind !== "clear" &&
      pendingCapture.current.restoreHidden
    ) {
      void invoke("hide_main").catch((cause: unknown) =>
        setError(String(cause)),
      );
    }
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
    for (const field of fields) next = { ...next, [field]: defaults[field] };
    setSettingsDraft(next);
    setSettingsError("");
    setSettingsMessage("已恢复默认值，保存设置后生效。");
  }

  function openSettings(next: "shortcuts" | "output" = "shortcuts") {
    setPage(next);
    setSettingsMessage("");
    if (desktop && !settingsDraft) void refreshSettings(true);
  }

  const onExternalCapture = useEffectEvent((request: CaptureRequest) => {
    void requestCapture(request);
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
      listen("pinora://preview-saved", () => setSaved(true)),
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
        <p className="sidebar-caption">捕捉此刻，留在眼前</p>
        <nav aria-label="页面">
          {(
            [
              ["capture", "截图"],
              ["recent", "近期图片"],
              ["shortcuts", "快捷键设置"],
              ["output", "输出设置"],
              ["about", "关于"],
            ] as const
          ).map(([key, title]) => (
            <button
              key={key}
              aria-current={page === key ? "page" : undefined}
              onClick={() =>
                key === "shortcuts" || key === "output"
                  ? openSettings(key)
                  : setPage(key)
              }
            >
              {title}
            </button>
          ))}
        </nav>
        <div className="sidebar-bottom">
          <span className="badge">本地优先 · 0.1</span>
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
                : page === "shortcuts"
                  ? "快捷键设置"
                  : page === "output"
                    ? "输出设置"
                    : "关于 Pinora"}
          </h1>
          <span className="badge">所有图片仅在本机处理</span>
        </header>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <section aria-labelledby="capture-heading" hidden={page !== "capture"}>
          <h2 id="capture-heading">屏幕截图</h2>
          <p>
            拖动选择截图区域，完成后图片留在原位，在浮动操作栏复制、保存或贴图。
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
              onClick={() => void requestCapture({ kind: "region" })}
            >
              {busy ? "处理中…" : "开始截图"}
            </button>
          </div>
          <p className="hint">
            截图显示冻结画面，选区外变暗、选区内保持原亮度；拖动并松开完成。键盘方向键移动、Shift
            加速、空格设起点、Enter 确认、Esc 取消。macOS
            首次使用需要屏幕录制权限。
          </p>
          {message && <p role="status">{message}</p>}
        </section>
        <dialog
          ref={replaceDialog}
          aria-labelledby="replace-heading"
          onCancel={(event) => {
            event.preventDefault();
            cancelReplacement();
          }}
        >
          <h2 id="replace-heading">
            {clearing ? "清除当前截图？" : "替换当前截图？"}
          </h2>
          <p>当前截图尚未正式保存，且不能确认可从近期图片恢复。</p>
          <div className="dialog-actions">
            <button onClick={cancelReplacement}>取消</button>
            <button
              className="primary"
              onClick={() => {
                replaceDialog.current?.close();
                captureScreen(pendingCapture.current, true);
              }}
            >
              {clearing ? "继续清除" : "继续截图"}
            </button>
          </div>
        </dialog>
        <section aria-labelledby="preview-heading" hidden={page !== "capture"}>
          <div className="preview-title">
            <h2 id="preview-heading">截图预览</h2>
            <button
              disabled={!desktop || busy}
              onClick={() =>
                void run(async () => {
                  await invoke("pin_clipboard");
                })
              }
            >
              从剪贴板贴图
            </button>
          </div>
          {capture ? (
            <>
              <p className="hint">
                {capture.width} × {capture.height} 实际图片像素
              </p>
              <img
                className="capture"
                src={`data:image/png;base64,${capture.pngBase64}`}
                alt="刚刚截取的屏幕内容"
              />
              <div className="toolbar">
                <button
                  disabled={busy}
                  onClick={() =>
                    void run(async () => {
                      await invoke("open_preview");
                    })
                  }
                >
                  打开截图操作栏
                </button>
                <button
                  disabled={busy}
                  onClick={() =>
                    void run(async () => {
                      await invoke("pin_preview");
                    })
                  }
                >
                  贴图
                </button>
                <button
                  disabled={busy}
                  onClick={() =>
                    void run(async () => {
                      await invoke("copy_preview");
                      setMessage("已复制图片到系统剪贴板。");
                    })
                  }
                >
                  复制图片
                </button>
                {(["png", "jpeg"] as const).map((format) => (
                  <button
                    key={format}
                    className={
                      format ===
                      (settingsStatus?.settings.defaultFormat ?? "png")
                        ? "primary"
                        : undefined
                    }
                    disabled={busy}
                    onClick={() =>
                      void run(async () => {
                        if (await invoke<boolean>("save_preview", { format })) {
                          setSaved(true);
                          setMessage("图片已保存。");
                        }
                      })
                    }
                  >
                    {format === "png" ? "保存 PNG" : "保存 JPG"}
                    {format ===
                    (settingsStatus?.settings.defaultFormat ?? "png")
                      ? "（默认）"
                      : ""}
                  </button>
                ))}
                <button
                  disabled={busy}
                  onClick={() => void requestCapture({ kind: "clear" })}
                >
                  清除预览
                </button>
              </div>
            </>
          ) : (
            <div className="empty">你的下一张截图，从这里开始。</div>
          )}
        </section>
        {page === "recent" && (
          <RecentImages
            desktop={desktop}
            onOpen={(id) => void requestCapture({ kind: "recent", id })}
            configError={settingsStatus?.configError}
            canReloadConfig={settingsStatus?.canReloadConfig}
            onReloadSettings={reloadSettings}
          />
        )}
        {settingsOpen && (
          <section aria-labelledby="settings-heading">
            <h2 id="settings-heading" ref={settingsHeading} tabIndex={-1}>
              {page === "shortcuts" ? "全局快捷键" : "保存与窗口"}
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
                <p>
                  {settingsStatus.initializing
                    ? "正在初始化快捷键…"
                    : settingsStatus.shortcutActive
                      ? "截图快捷键已生效。"
                      : settingsDraft.shortcutEnabled
                        ? "截图快捷键未生效；主窗口和托盘仍可使用。"
                        : "截图快捷键已关闭。"}
                </p>
                <div className="settings-fields">
                  <div className="settings-group" hidden={page !== "shortcuts"}>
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
                    <ShortcutInput
                      label="截图快捷键"
                      value={settingsDraft.shortcut}
                      onChange={(shortcut) =>
                        setSettingsDraft({ ...settingsDraft, shortcut })
                      }
                    />
                    <button
                      disabled={busy}
                      onClick={() =>
                        resetSettings(["shortcutEnabled", "shortcut"])
                      }
                    >
                      恢复截图快捷键默认设置
                    </button>
                    <p className="hint">
                      默认 Windows 为 Ctrl+Shift+9，macOS 为
                      Command+Shift+9；点击录制后按下组合键，也可勾选修饰键并选择按键。
                      Windows 的 F12 为系统保留键，系统占用的快捷键无法绑定。
                    </p>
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
                    <ShortcutInput
                      label="贴图快捷键"
                      value={settingsDraft.pinShortcut}
                      onChange={(pinShortcut) =>
                        setSettingsDraft({ ...settingsDraft, pinShortcut })
                      }
                    />
                    <button
                      disabled={busy}
                      onClick={() =>
                        resetSettings(["pinShortcutEnabled", "pinShortcut"])
                      }
                    >
                      恢复贴图快捷键默认设置
                    </button>
                    <p className="hint">
                      贴图默认
                      Ctrl/Command+Shift+0，读取剪贴板图片；快捷键格式同上。
                      {settingsStatus.pinShortcutActive
                        ? "贴图快捷键已生效。"
                        : "贴图快捷键未启用或未生效。"}
                    </p>
                  </div>
                  <div className="settings-group" hidden={page !== "output"}>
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
                      </select>
                    </label>
                    <button
                      disabled={busy}
                      onClick={() => resetSettings(["defaultFormat"])}
                    >
                      恢复默认保存格式
                    </button>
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
                      disabled={busy}
                      onClick={() => resetSettings(["alwaysOnTop"])}
                    >
                      恢复窗口置顶默认设置
                    </button>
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
                      disabled={busy}
                      onClick={() => resetSettings(["selectionBorderWidth"])}
                    >
                      恢复边框粗细默认设置
                    </button>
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
                      disabled={busy}
                      onClick={() => resetSettings(["selectionBorderColor"])}
                    >
                      恢复边框颜色默认设置
                    </button>
                    <p className="hint">
                      边框保存后用于下一次截图的框选与操作栏，不会出现在复制、保存或贴图的图片中。
                    </p>
                  </div>
                </div>
                <div className="toolbar">
                  <button
                    className="primary"
                    disabled={
                      busy ||
                      !!settingsStatus.configError ||
                      settingsStatus.initializing
                    }
                    onClick={() =>
                      void run(async () => {
                        const sequence = ++settingsSequence.current;
                        setSettingsError("");
                        setSettingsMessage("");
                        try {
                          const result = await invoke<SettingsStatus>(
                            "save_settings",
                            { requested: settingsDraft },
                          );
                          if (sequence !== settingsSequence.current) return;
                          setSettingsStatus(result);
                          setSettingsDraft(result.settings);
                          if (!result.shortcutError)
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
                              "defaultFormat",
                              "alwaysOnTop",
                              "selectionBorderWidth",
                              "selectionBorderColor",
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
            <h2>Pinora · 技术预览 0.1</h2>
            <p>本地优先的截图与贴图工具。</p>
            <p>
              截图后直接使用图片下方的操作栏。贴图只显示图片，拖动移动，Esc
              或右键关闭。
            </p>
            <p>
              关闭设置窗口后可从系统托盘继续使用；截图会自动暂存，不能恢复的未保存截图在退出前会确认。
            </p>
            <p className="hint">
              标注与 OCR 尚未接入。截图、全局快捷键及原生窗口仍需 Windows/macOS
              真机验收。
            </p>
          </section>
        )}
      </div>
    </main>
  );
}
