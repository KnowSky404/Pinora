import {
  useCallback,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
} from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import "./ocr-window.css";

const MAX_MANAGED_COPY_BYTES = 256 * 1024;

function exceedsManagedCopyLimit(value: string): boolean {
  return (
    value.length > MAX_MANAGED_COPY_BYTES ||
    (value.length * 3 > MAX_MANAGED_COPY_BYTES &&
      new TextEncoder().encode(value).byteLength > MAX_MANAGED_COPY_BYTES)
  );
}

export function OcrWindow() {
  const [text, setText] = useState("");
  const [status, setStatus] = useState("正在识别…");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(true);
  const initialRecognition = useRef<Promise<string> | undefined>(undefined);
  const copying = useRef(false);
  const closeAfterCopy = useRef(false);

  const applyRecognition = useCallback(
    async (task: Promise<string>, active: () => boolean = () => true) => {
      try {
        const result = await task;
        if (!active()) return;
        setText(result);
        setStatus(result ? "" : "未识别到文字，可放大原始内容后重新截图。");
      } catch (cause) {
        if (!active()) return;
        setStatus("");
        setError(String(cause));
      } finally {
        if (active()) setBusy(false);
      }
    },
    [],
  );

  useEffect(() => {
    let active = true;
    initialRecognition.current ??= invoke<string>("recognize_text");
    void applyRecognition(initialRecognition.current, () => active);
    return () => {
      active = false;
    };
  }, [applyRecognition]);

  function recognize() {
    setBusy(true);
    setStatus("正在识别…");
    setError("");
    void applyRecognition(invoke<string>("recognize_text"));
  }

  async function copy(value = text) {
    if (busy || copying.current || !value) return;
    if (exceedsManagedCopyLimit(value)) {
      setStatus("");
      setError("文字较长，请在结果框中选中文本，再按 Ctrl+C 或 ⌘C 复制。");
      return;
    }
    copying.current = true;
    setBusy(true);
    setStatus("");
    setError("");
    let copied = false;
    try {
      await invoke("copy_text", { text: value });
      copied = true;
      setStatus("已复制文字。");
    } catch (cause) {
      setError(String(cause));
    } finally {
      copying.current = false;
      const requestedClose = closeAfterCopy.current;
      closeAfterCopy.current = false;
      setBusy(false);
      if (copied && requestedClose) close();
    }
  }

  function close() {
    if (copying.current) {
      closeAfterCopy.current = true;
      return;
    }
    void invoke("close_ocr").catch((cause: unknown) => setError(String(cause)));
  }

  const onNativeClose = useEffectEvent(() => {
    void invoke("close_ocr", { acknowledge: true }).catch(() => {});
    close();
  });

  useEffect(() => {
    let active = true;
    const unlisten = listen("pinora://ocr-close-requested", () => {
      if (active) onNativeClose();
    });
    return () => {
      active = false;
      void unlisten.then((stop) => stop()).catch(() => {});
    };
  }, []);

  const onShortcut = useEffectEvent((event: KeyboardEvent) => {
    if (event.defaultPrevented || event.isComposing) return;
    if (event.key === "Escape") {
      event.preventDefault();
      close();
    } else if (
      (event.ctrlKey || event.metaKey) &&
      event.key.toLowerCase() === "c" &&
      !(event.target instanceof HTMLTextAreaElement)
    ) {
      event.preventDefault();
      void copy();
    }
  });
  useEffect(() => {
    const handleShortcut = (event: KeyboardEvent) => onShortcut(event);
    window.addEventListener("keydown", handleShortcut);
    return () => window.removeEventListener("keydown", handleShortcut);
  }, []);

  return (
    <main className="ocr-window">
      <label htmlFor="ocr-result">识别文字结果</label>
      <textarea
        id="ocr-result"
        autoFocus
        readOnly={busy}
        value={text}
        onChange={(event) => setText(event.target.value)}
        onCopy={(event) => {
          const { selectionStart, selectionEnd } = event.currentTarget;
          if (busy || copying.current || selectionStart === selectionEnd) {
            event.preventDefault();
            return;
          }
          const selected = text.slice(selectionStart, selectionEnd);
          if (exceedsManagedCopyLimit(selected)) {
            setError("");
            void invoke("note_ocr_browser_copy").catch(() => {});
            return;
          }
          event.preventDefault();
          void copy(selected);
        }}
      />
      <div className="ocr-feedback">
        {error ? (
          <span className="error" role="alert">
            {error}
          </span>
        ) : (
          <span role="status">{status}</span>
        )}
      </div>
      <div className="toolbar ocr-actions">
        <button type="button" disabled={busy} onClick={recognize}>
          重新识别
        </button>
        <button
          type="button"
          className="primary"
          disabled={busy || !text}
          onClick={() => void copy()}
        >
          复制文字
        </button>
        <button type="button" onClick={close}>
          关闭
        </button>
      </div>
    </main>
  );
}
