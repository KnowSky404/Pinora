import { useState } from "react";
import { invoke, isTauri } from "@tauri-apps/api/core";
import { preferredDisplay, type Capture, type Display } from "./contracts";

export function App() {
  const desktop = isTauri();
  const [displays, setDisplays] = useState<Display[]>([]);
  const [selected, setSelected] = useState<number>();
  const [capture, setCapture] = useState<Capture>();
  const [busy, setBusy] = useState(false);
  const [onTop, setOnTop] = useState(false);
  const [error, setError] = useState("");

  async function run(action: () => Promise<void>) {
    setBusy(true);
    setError("");
    try {
      await action();
    } catch (cause) {
      setError(String(cause));
    } finally {
      setBusy(false);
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
        <p>选择一块显示器，验证原生全屏截图。截图只保留在当前窗口内存中。</p>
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
              {displays.length === 0 && <option value="">尚未读取</option>}
              {displays.map((display) => (
                <option key={display.id} value={display.id}>
                  {display.name} · {display.width} × {display.height} ·{" "}
                  {display.scaleFactor}x
                </option>
              ))}
            </select>
          </label>
          <button
            className="primary"
            disabled={!desktop || busy || selected === undefined}
            onClick={() =>
              void run(async () => {
                setCapture(
                  await invoke<Capture>("capture_display", {
                    displayId: selected,
                  }),
                );
              })
            }
          >
            {busy ? "处理中…" : "截取此屏幕"}
          </button>
        </div>
        <p className="hint">
          macOS 需要屏幕录制权限。此验证版本可能拍到 Pinora 自身窗口。
        </p>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
      </section>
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
            <button onClick={() => setCapture(undefined)}>清除预览</button>
          </>
        ) : (
          <div className="empty">你的下一张截图，从这里开始。</div>
        )}
      </section>
      <footer>
        区域框选、快捷键、保存、剪贴板、独立贴图与 OCR 尚未实现。远程 OCR
        未接入，不会上传截图。
      </footer>
    </main>
  );
}
