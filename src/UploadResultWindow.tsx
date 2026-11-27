import { useCallback, useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import "./upload-result.css";

export type UploadResult = {
  url: string;
  copied: boolean;
  copyFailed: boolean;
};

type LinkFormat = "url" | "markdown";

export function UploadResultDetails({
  result,
  copy,
  compact = false,
  disabled = false,
}: {
  result: UploadResult;
  copy: (format: LinkFormat) => Promise<void>;
  compact?: boolean;
  disabled?: boolean;
}) {
  const [status, setStatus] = useState(
    result.copied
      ? "已自动复制图片链接。"
      : result.copyFailed
        ? "自动复制失败，可手动重试。"
        : "",
  );
  const [error, setError] = useState("");
  const [copying, setCopying] = useState(false);

  async function copyLink(format: LinkFormat) {
    setCopying(true);
    setError("");
    setStatus("");
    try {
      await copy(format);
      setStatus(
        format === "url" ? "已复制图片链接。" : "已复制 Markdown 图片。",
      );
    } catch (cause) {
      setError(String(cause));
    } finally {
      setCopying(false);
    }
  }

  return (
    <div className="upload-result-details">
      {!compact && <label htmlFor="uploaded-link">图片链接</label>}
      <input
        id="uploaded-link"
        aria-label="已上传的图片链接"
        readOnly
        value={result.url}
        onFocus={(event) => event.currentTarget.select()}
      />
      <div className="upload-result-actions">
        <button
          type="button"
          className="primary"
          disabled={disabled || copying}
          onClick={() => void copyLink("url")}
        >
          复制图片链接
        </button>
        <button
          type="button"
          disabled={disabled || copying}
          onClick={() => void copyLink("markdown")}
        >
          复制 Markdown
        </button>
      </div>
      {error ? (
        <span className="error" role="alert">
          {error}
        </span>
      ) : (
        <span role="status">{status}</span>
      )}
    </div>
  );
}

export function UploadResultWindow() {
  const [result, setResult] = useState<UploadResult>();
  const [error, setError] = useState("");
  const initial = useRef<Promise<UploadResult> | undefined>(undefined);

  useEffect(() => {
    let active = true;
    initial.current ??= invoke<UploadResult>("image_host_receipt");
    void initial.current.then(
      (receipt) => {
        if (active) setResult(receipt);
      },
      (cause: unknown) => {
        if (active) setError(String(cause));
      },
    );
    return () => {
      active = false;
    };
  }, []);

  const close = useCallback(() => {
    void invoke("close_image_host_receipt").catch((cause: unknown) =>
      setError(String(cause)),
    );
  }, []);

  useEffect(() => {
    function escape(event: KeyboardEvent) {
      if (event.key === "Escape") {
        event.preventDefault();
        close();
      }
    }
    window.addEventListener("keydown", escape);
    return () => window.removeEventListener("keydown", escape);
  }, [close]);

  return (
    <main className="upload-result-window">
      <header>
        <h1>{error && !result ? "上传结果" : "图片已上传"}</h1>
        <button type="button" autoFocus onClick={close}>
          关闭
        </button>
      </header>
      {result ? (
        <UploadResultDetails
          result={result}
          copy={(format) => invoke("copy_image_host_link", { format })}
        />
      ) : !error ? (
        <span role="status">正在读取链接…</span>
      ) : null}
      {error && (
        <span className="error" role="alert">
          {error}
        </span>
      )}
    </main>
  );
}
