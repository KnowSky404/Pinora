import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";

interface Provider {
  baseUrl: string;
  model: string;
}

type Change =
  ({ action: "save"; apiKey: string | null } & Provider) | { action: "remove" };

export function RemoteOcrSettings({
  desktop,
  visible,
}: {
  desktop: boolean;
  visible: boolean;
}) {
  const [provider, setProvider] = useState<Provider | null>();
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");
  const saveDisabled = !desktop || provider === undefined || pending;

  useEffect(() => {
    if (!desktop || !visible || provider !== undefined || pending) return;
    let active = true;
    void invoke<Provider | null>("remote_ocr_settings").then(
      (result) => {
        if (!active) return;
        setProvider(result);
        setError("");
      },
      (cause: unknown) => {
        if (active) setError(String(cause));
      },
    );
    return () => {
      active = false;
    };
  }, [desktop, pending, provider, visible]);

  async function change(request: Change, form?: HTMLFormElement) {
    setPending(true);
    setError("");
    try {
      const result = await invoke<Provider | null>("remote_ocr_settings", {
        change: request,
      });
      form?.reset();
      setProvider(result);
    } catch (cause) {
      setError(String(cause));
    } finally {
      setPending(false);
    }
  }

  if (!visible) return null;
  return (
    <section aria-labelledby="remote-ocr-settings-heading">
      <h2 id="remote-ocr-settings-heading">远程 OCR</h2>
      <p className="hint" id="remote-ocr-settings-hint">
        {desktop
          ? "系统 OCR 默认在本机运行。每次选择并确认远程识别后，当前图片才会发送到配置的服务。"
          : "请在桌面应用中配置远程 OCR。"}
      </p>
      <form
        key={JSON.stringify(provider)}
        onSubmit={(event) => {
          event.preventDefault();
          if (saveDisabled) return;
          const form = event.currentTarget;
          const fields = new FormData(form);
          void change(
            {
              action: "save",
              baseUrl: String(fields.get("baseUrl") ?? ""),
              model: String(fields.get("model") ?? ""),
              apiKey: String(fields.get("apiKey") ?? "").trim() || null,
            },
            form,
          );
        }}
      >
        <fieldset
          className="remote-ocr-fields"
          aria-describedby="remote-ocr-settings-hint"
          disabled={saveDisabled}
        >
          <label>
            服务地址
            <input
              name="baseUrl"
              type="url"
              defaultValue={provider?.baseUrl}
              placeholder="https://api.openai.com/v1"
              maxLength={768}
              autoComplete="off"
              required
            />
          </label>
          <label>
            视觉模型
            <input
              name="model"
              defaultValue={provider?.model}
              placeholder="gpt-5.4-mini 或 deepseek-flash"
              maxLength={128}
              autoComplete="off"
              required
            />
          </label>
          <label>
            API Key
            <input
              name="apiKey"
              type="password"
              placeholder={
                provider ? "留空保留密钥，更改地址需重新填写" : undefined
              }
              maxLength={512}
              autoComplete="new-password"
              required={!provider}
            />
          </label>
        </fieldset>
        <div className="toolbar">
          <button type="submit" className="primary" disabled={saveDisabled}>
            保存远程 OCR
          </button>
          {desktop &&
            (provider || (provider === undefined && (error || pending))) && (
              <button
                type="button"
                disabled={pending}
                onClick={() => void change({ action: "remove" })}
              >
                移除远程 OCR 配置
              </button>
            )}
        </div>
      </form>
      {error ? (
        <p className="error" role="alert">
          {error}
        </p>
      ) : (
        desktop && (
          <p className="hint" role="status">
            {pending
              ? "正在保存远程 OCR 设置…"
              : provider === undefined
                ? "正在读取远程 OCR 设置…"
                : provider
                  ? "已配置远程 OCR。"
                  : "远程 OCR 未配置。"}
          </p>
        )
      )}
    </section>
  );
}
