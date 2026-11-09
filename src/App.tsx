import { useEffect, useEffectEvent, useRef, useState } from "react";
import { invoke, isTauri } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import {
  preferredDisplay,
  type Capture,
  type Display,
  type EditableSettings,
  type SettingsStatus,
} from "./contracts";

type CaptureRequest = {
  kind: "display" | "desktop" | "region";
  displayId?: number | null;
  restoreHidden?: boolean;
};

export function App() {
  const desktop = isTauri();
  const [displays, setDisplays] = useState<Display[]>([]);
  const [displaysLoaded, setDisplaysLoaded] = useState(false);
  const [selected, setSelected] = useState<number>();
  const [capture, setCapture] = useState<Capture>();
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);
  const busyRef = useRef(false);
  const replaceDialog = useRef<HTMLDialogElement>(null);
  const pendingCapture = useRef<CaptureRequest>({ kind: "display" });
  const [onTop, setOnTop] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [trayError, setTrayError] = useState("");
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [settingsStatus, setSettingsStatus] = useState<SettingsStatus>();
  const [settingsDraft, setSettingsDraft] = useState<EditableSettings>();
  const [settingsError, setSettingsError] = useState("");
  const [settingsMessage, setSettingsMessage] = useState("");
  const settingsSequence = useRef(0);
  const settingsHeading = useRef<HTMLHeadingElement>(null);

  useEffect(() => {
    if (settingsOpen) {
      settingsHeading.current?.scrollIntoView?.({ block: "start" });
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

  function captureScreen(request: CaptureRequest) {
    const displayId = request.displayId ?? selected;
    if (request.kind === "display" && displayId === undefined) return;
    void run(async () => {
      try {
        const result =
          request.kind === "display"
            ? await invoke<Capture>("capture_display", { displayId })
            : await invoke<Capture | null>(
                request.kind === "desktop"
                  ? "capture_desktop"
                  : "capture_region",
              );
        if (result) {
          setCapture(result);
          setSaved(false);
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

  function requestCapture(request: CaptureRequest) {
    if (busyRef.current || replaceDialog.current?.open) {
      if (request.restoreHidden)
        void invoke("hide_main").catch((cause: unknown) =>
          setError(String(cause)),
        );
      return;
    }
    if (capture && !saved) {
      pendingCapture.current = request;
      replaceDialog.current?.showModal();
    } else {
      captureScreen(request);
    }
  }

  function cancelReplacement() {
    replaceDialog.current?.close();
    if (pendingCapture.current.restoreHidden) {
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
      if (result.onTopActive !== null) setOnTop(result.onTopActive);
      setSettingsError("");
    } catch (cause) {
      if (sequence === settingsSequence.current)
        setSettingsError(String(cause));
    }
  }

  function openSettings() {
    if (settingsOpen) {
      settingsHeading.current?.scrollIntoView?.({ block: "start" });
      settingsHeading.current?.focus();
      return;
    }
    setSettingsOpen(true);
    setSettingsMessage("");
    void refreshSettings(true);
  }

  const onExternalCapture = useEffectEvent((request: CaptureRequest) =>
    requestCapture(request),
  );
  const onOpenSettings = useEffectEvent(openSettings);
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
    <main>
      <header>
        <span className="badge">本地优先 · 技术预览 0.1</span>
        <h1>Pinora</h1>
        <p>捕捉此刻，留在眼前。</p>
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
        <button disabled={!desktop} onClick={openSettings}>
          设置
        </button>
      </header>
      <section aria-labelledby="capture-heading">
        <h2 id="capture-heading">屏幕截图</h2>
        <p>截取区域、选中的显示器或整个桌面。截图只保留在当前窗口内存中。</p>
        {!desktop && (
          <p className="notice" role="status">
            当前为浏览器界面预览。请在 Windows 或 macOS 桌面应用中使用截图功能。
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
            disabled={!desktop || busy}
            onClick={() =>
              void run(async () => {
                const result = await invoke<Display[]>("list_displays");
                setDisplays(result);
                setDisplaysLoaded(true);
                setSelected(preferredDisplay(result));
              })
            }
          >
            刷新显示器
          </button>
          <label>
            显示器
            <select
              disabled={busy || displays.length === 0}
              value={selected ?? ""}
              onChange={(event) => setSelected(Number(event.target.value))}
            >
              {displays.length === 0 && (
                <option value="">
                  {displaysLoaded ? "未发现显示器，请刷新重试" : "尚未读取"}
                </option>
              )}
              {displays.map((display) => (
                <option key={display.id} value={display.id}>
                  {display.name}
                  {display.primary ? " · 主屏" : ""} · {display.width} ×{" "}
                  {display.height} · {display.scaleFactor}x
                </option>
              ))}
            </select>
          </label>
          <button
            className="primary"
            disabled={!desktop || busy || selected === undefined}
            onClick={() => requestCapture({ kind: "display" })}
          >
            {busy ? "处理中…" : "截取此屏幕"}
          </button>
          <button
            disabled={!desktop || busy || displays.length === 0}
            onClick={() => requestCapture({ kind: "desktop" })}
          >
            截取整个桌面
          </button>
          <button
            disabled={!desktop || busy || displays.length === 0}
            onClick={() => requestCapture({ kind: "region" })}
          >
            区域截图
          </button>
        </div>
        <p className="hint">
          截图时会尝试隐藏主窗口；macOS
          需要屏幕录制权限。窗口排除效果仍需真机验证。
        </p>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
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
        <h2 id="replace-heading">替换当前截图？</h2>
        <p>当前截图尚未保存。只有新截图成功后才会替换它。</p>
        <div className="dialog-actions">
          <button onClick={cancelReplacement}>取消</button>
          <button
            className="primary"
            onClick={() => {
              replaceDialog.current?.close();
              captureScreen(pendingCapture.current);
            }}
          >
            继续截图
          </button>
        </div>
      </dialog>
      <section aria-labelledby="preview-heading">
        <div className="preview-title">
          <h2 id="preview-heading">截图预览</h2>
          <button
            disabled={!desktop || busy}
            aria-pressed={onTop}
            onClick={() =>
              void run(async () => {
                await invoke("set_preview_on_top", { onTop: !onTop });
                setOnTop(!onTop);
              })
            }
          >
            {onTop ? "取消窗口置顶" : "窗口置顶"}
          </button>
        </div>
        {capture ? (
          <>
            <p>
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
                    format === (settingsStatus?.settings.defaultFormat ?? "png")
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
                  {format === (settingsStatus?.settings.defaultFormat ?? "png")
                    ? "（默认）"
                    : ""}
                </button>
              ))}
              <button
                disabled={busy}
                onClick={() =>
                  void run(async () => {
                    await invoke("clear_preview");
                    setCapture(undefined);
                    setSaved(false);
                  })
                }
              >
                清除预览
              </button>
            </div>
          </>
        ) : (
          <div className="empty">你的下一张截图，从这里开始。</div>
        )}
      </section>
      {settingsOpen && (
        <section aria-labelledby="settings-heading">
          <h2 id="settings-heading" ref={settingsHeading} tabIndex={-1}>
            设置
          </h2>
          {settingsStatus?.configError && (
            <p className="error" role="alert">
              {settingsStatus.configError}
            </p>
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
                    ? "快捷键已生效。"
                    : settingsDraft.shortcutEnabled
                      ? "快捷键未生效；主窗口和托盘仍可使用。"
                      : "快捷键已关闭。"}
              </p>
              <div className="settings-fields">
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
                <label>
                  快捷键
                  <input
                    value={settingsDraft.shortcut}
                    maxLength={100}
                    onChange={(event) =>
                      setSettingsDraft({
                        ...settingsDraft,
                        shortcut: event.target.value,
                      })
                    }
                  />
                </label>
                <p className="hint">
                  默认 Windows 为 Ctrl+Shift+9，macOS 为
                  Command+Shift+9；可输入例如 CommandOrControl+Shift+Digit9。
                </p>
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
                  默认窗口置顶
                </label>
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
                        if (result.onTopActive !== null)
                          setOnTop(result.onTopActive);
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
                <button disabled={busy} onClick={() => setSettingsOpen(false)}>
                  关闭设置
                </button>
              </div>
            </>
          ) : (
            <p>正在读取设置…</p>
          )}
        </section>
      )}
      <footer>
        独立贴图与 OCR 尚未实现。截图、快捷键、托盘和输出仍需真机验收；远程 OCR
        未接入，不会上传截图。
      </footer>
    </main>
  );
}
