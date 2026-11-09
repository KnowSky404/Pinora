import { useRef, useState } from "react";
import { invoke, isTauri } from "@tauri-apps/api/core";
import { preferredDisplay, type Capture, type Display } from "./contracts";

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
  const pendingCapture = useRef<"display" | "desktop" | "region">("display");
  const [onTop, setOnTop] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");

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

  function captureScreen(kind: "display" | "desktop" | "region") {
    if (kind === "display" && selected === undefined) return;
    void run(async () => {
      const result =
        kind === "display"
          ? await invoke<Capture>("capture_display", { displayId: selected })
          : await invoke<Capture | null>(
              kind === "desktop" ? "capture_desktop" : "capture_region",
            );
      if (result) {
        setCapture(result);
        setSaved(false);
      }
    });
  }

  function requestCapture(kind: "display" | "desktop" | "region") {
    if (capture && !saved) {
      pendingCapture.current = kind;
      if (!replaceDialog.current?.open) replaceDialog.current?.showModal();
    } else {
      captureScreen(kind);
    }
  }

  return (
    <main>
      <header>
        <span className="badge">本地优先 · 技术预览 0.1</span>
        <h1>Pinora</h1>
        <p>捕捉此刻，留在眼前。</p>
      </header>
      <section aria-labelledby="capture-heading">
        <h2 id="capture-heading">屏幕截图</h2>
        <p>截取区域、选中的显示器或整个桌面。截图只保留在当前窗口内存中。</p>
        {!desktop && (
          <p className="notice" role="status">
            当前为浏览器界面预览。请在 Windows 或 macOS 桌面应用中使用截图功能。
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
            onClick={() => requestCapture("display")}
          >
            {busy ? "处理中…" : "截取此屏幕"}
          </button>
          <button
            disabled={!desktop || busy || displays.length === 0}
            onClick={() => requestCapture("desktop")}
          >
            截取整个桌面
          </button>
          <button
            disabled={!desktop || busy || displays.length === 0}
            onClick={() => requestCapture("region")}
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
      <dialog ref={replaceDialog} aria-labelledby="replace-heading">
        <h2 id="replace-heading">替换当前截图？</h2>
        <p>当前截图尚未保存。只有新截图成功后才会替换它。</p>
        <div className="dialog-actions">
          <button onClick={() => replaceDialog.current?.close()}>取消</button>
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
                  className={format === "png" ? "primary" : undefined}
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
      <footer>
        快捷键、托盘、独立贴图与 OCR
        尚未实现。截图、复制和保存仍需真机验收；远程 OCR 未接入，不会上传截图。
      </footer>
    </main>
  );
}
