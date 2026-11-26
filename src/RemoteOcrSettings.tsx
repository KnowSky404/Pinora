import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";

export interface OcrSettings {
  defaultId: number | null;
  profiles: OcrProfile[];
}

interface OcrProfile {
  id: number;
  name: string;
  baseUrl: string;
  model: string;
  version?: string | null;
  unreadable?: boolean;
}

type ProfileInput = Omit<OcrProfile, "id" | "unreadable" | "version"> & {
  id: number | null;
  apiKey: string | null;
};

type Change =
  | { action: "save" | "test"; profile: ProfileInput }
  | { action: "remove"; id: number }
  | { action: "recover" }
  | {
      action: "setDefault";
      id: number | null;
      baseUrl?: string;
      model?: string;
      version?: string;
    };

const RECOVERY_MESSAGE = "远程 OCR 配置列表需要恢复";

function recoveryReason(message: string) {
  if (message.startsWith(`${RECOVERY_MESSAGE}：发现未登记的系统凭据`))
    return "unindexed";
  return message.startsWith(RECOVERY_MESSAGE) ? "index" : undefined;
}

export function RemoteOcrSettings({
  desktop,
  visit,
}: {
  desktop: boolean;
  visit: number | undefined;
}) {
  const [settings, setSettings] = useState<OcrSettings>();
  const [loadedVisit, setLoadedVisit] = useState<number>();
  const [refreshRevision, setRefreshRevision] = useState(0);
  const [editing, setEditing] = useState<number | null>(null);
  const [defaultDraft, setDefaultDraft] = useState<number | null>();
  const [pending, setPending] = useState("");
  const [error, setError] = useState("");
  const [status, setStatus] = useState("");
  const [recovery, setRecovery] = useState<ReturnType<typeof recoveryReason>>();
  const profile = settings?.profiles.find(({ id }) => id === editing);
  const refreshing = desktop && visit !== loadedVisit;
  const disabled = !desktop || !settings || refreshing || !!pending;
  const formDisabled = disabled || !!profile?.unreadable;
  const savedDefault = settings?.defaultId ?? null;
  const selectedDefault =
    defaultDraft === undefined ? savedDefault : defaultDraft;
  const selectedProfile = settings?.profiles.find(
    ({ id, unreadable }) => id === selectedDefault && !unreadable,
  );

  useEffect(() => {
    if (!desktop || visit === undefined) return;
    let active = true;
    void invoke<OcrSettings>("remote_ocr_settings").then(
      (settings) => {
        if (active) {
          setSettings(settings);
          setLoadedVisit(visit);
          setDefaultDraft(undefined);
          setRecovery(undefined);
          setStatus("");
          setError("");
        }
      },
      (cause: unknown) => {
        if (!active) return;
        const message = String(cause);
        setRecovery(recoveryReason(message));
        setError(message);
      },
    );
    return () => {
      active = false;
    };
  }, [desktop, visit, refreshRevision]);

  async function change(request: Change, form?: HTMLFormElement) {
    setError("");
    setStatus("");
    setPending(
      request.action === "test" ? "正在测试模型…" : "正在更新 OCR 设置…",
    );
    try {
      const result = await invoke<OcrSettings>("remote_ocr_settings", {
        change: request,
      });
      setSettings(result);
      if (request.action !== "test") setDefaultDraft(undefined);
      switch (request.action) {
        case "test":
          if (form?.isConnected) setStatus("测试通过。模型正确识别了样图。");
          break;
        case "save":
          form?.reset();
          setEditing(
            request.profile.id ??
              result.profiles.find(
                ({ id }) =>
                  !settings?.profiles.some((profile) => profile.id === id),
              )?.id ??
              null,
          );
          setStatus(
            settings?.defaultId != null && result.defaultId === null
              ? "已保存。连接信息已变更，默认 OCR 已切回本地。"
              : "已保存远程 OCR。",
          );
          break;
        case "remove":
          setEditing(null);
          setStatus("已移除远程 OCR 配置。");
          break;
        case "setDefault":
          setStatus("已更新默认 OCR。");
          break;
        case "recover":
          setRecovery(undefined);
          setRefreshRevision((revision) => revision + 1);
          setEditing(null);
          setStatus("已读取 OCR 配置。");
          break;
      }
    } catch (cause) {
      if (request.action !== "test" || form?.isConnected) {
        const message = String(cause);
        const reason = recoveryReason(message);
        if (reason) setRecovery(reason);
        setError(message);
      }
    } finally {
      setPending("");
    }
  }

  if (visit === undefined) return null;
  return (
    <section aria-labelledby="remote-ocr-settings-heading">
      <h2 id="remote-ocr-settings-heading">OCR</h2>
      {desktop && recovery && (
        <div className="toolbar">
          {recovery === "unindexed" && (
            <button
              type="button"
              disabled={!!pending}
              onClick={() => void change({ action: "setDefault", id: null })}
            >
              切回本地 OCR
            </button>
          )}
          <button
            type="button"
            disabled={!!pending}
            onClick={() => void change({ action: "recover" })}
          >
            从系统凭据恢复配置
          </button>
          <span className="hint">
            保留已有凭据并重建列表，默认切回本地 OCR。
          </span>
        </div>
      )}
      <div className="setting-row">
        <label htmlFor="ocr-default-profile">默认 OCR</label>
        <select
          id="ocr-default-profile"
          aria-describedby="remote-ocr-settings-hint"
          disabled={disabled}
          value={selectedDefault ?? ""}
          onChange={(event) => {
            const value = event.currentTarget.value;
            setDefaultDraft(value ? Number(value) : null);
            setStatus("");
            setError("");
          }}
        >
          <option value="">本地系统 OCR</option>
          {settings?.profiles
            .filter(
              ({ unreadable, id }) => !unreadable || id === settings.defaultId,
            )
            .map(({ id, name, baseUrl, model, unreadable }) => (
              <option key={id} value={id} disabled={unreadable}>
                {unreadable ? name : `${name} · ${baseUrl} · ${model}`}
              </option>
            ))}
        </select>
        <button
          type="button"
          disabled={
            disabled ||
            selectedDefault === savedDefault ||
            (selectedDefault !== null && !selectedProfile)
          }
          onClick={() =>
            void change({
              action: "setDefault",
              id: selectedDefault,
              ...(selectedProfile && {
                baseUrl: selectedProfile.baseUrl,
                model: selectedProfile.model,
                version: selectedProfile.version ?? undefined,
              }),
            })
          }
        >
          应用默认 OCR
        </button>
      </div>
      <p className="hint" id="remote-ocr-settings-hint">
        {desktop
          ? "默认使用本地系统 OCR。设为远程默认后，识别时会直接发送当前图片到该服务，可能产生费用。"
          : "请在桌面应用中配置远程 OCR。"}
      </p>
      <div className="setting-row">
        <label htmlFor="ocr-edit-profile">远程配置</label>
        <select
          id="ocr-edit-profile"
          disabled={disabled}
          value={profile?.id ?? ""}
          onChange={(event) => {
            const value = event.currentTarget.value;
            setEditing(value ? Number(value) : null);
            setError("");
            setStatus("");
          }}
        >
          <option value="">添加远程配置</option>
          {settings?.profiles.map(({ id, name }) => (
            <option key={id} value={id}>
              {name}
            </option>
          ))}
        </select>
      </div>
      <form
        key={JSON.stringify(profile)}
        onChange={() => {
          setStatus("");
          setError("");
        }}
        onSubmit={(event) => {
          event.preventDefault();
          if (formDisabled) return;
          const form = event.currentTarget;
          const fields = new FormData(form);
          const submitter = (event.nativeEvent as SubmitEvent).submitter;
          void change(
            {
              action:
                submitter?.getAttribute("value") === "test" ? "test" : "save",
              profile: {
                id: profile?.id ?? null,
                name: String(fields.get("name") ?? ""),
                baseUrl: String(fields.get("baseUrl") ?? ""),
                model: String(fields.get("model") ?? ""),
                apiKey: String(fields.get("apiKey") ?? "").trim() || null,
              },
            },
            form,
          );
        }}
      >
        <fieldset className="remote-ocr-fields" disabled={formDisabled}>
          <label>
            配置名称
            <input
              name="name"
              defaultValue={profile?.name}
              maxLength={80}
              required
            />
          </label>
          <label>
            服务地址
            <input
              name="baseUrl"
              type="url"
              defaultValue={profile?.baseUrl}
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
              defaultValue={profile?.model}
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
                profile ? "留空保留密钥，更改地址需重新填写" : undefined
              }
              maxLength={512}
              autoComplete="new-password"
              required={!profile}
            />
          </label>
        </fieldset>
        <div className="toolbar">
          <button type="submit" className="primary" disabled={formDisabled}>
            保存远程 OCR
          </button>
          <button type="submit" value="test" disabled={formDisabled}>
            测试模型
          </button>
          {profile && (
            <button
              type="button"
              disabled={disabled}
              onClick={() => void change({ action: "remove", id: profile.id })}
            >
              移除远程 OCR 配置
            </button>
          )}
        </div>
      </form>
      {desktop && <p className="hint">测试仅发送内置样图，可能产生费用。</p>}
      {error ? (
        <p className="error" role="alert">
          {error}
        </p>
      ) : (
        desktop && (
          <p className="hint" role="status">
            {pending || status || (refreshing ? "正在读取 OCR 设置…" : "")}
          </p>
        )
      )}
    </section>
  );
}
