import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { ServiceDialog } from "./ServiceDialog";

export interface OcrSettings {
  defaultId: number | null;
  translationDefaultId: number | null;
  profiles: OcrProfile[];
}

interface OcrProfile {
  id: number;
  name: string;
  baseUrl: string;
  model: string;
  version?: string | null;
  unreadable?: boolean;
  translationEnabled: boolean;
}

type ProfileInput = Omit<
  OcrProfile,
  "id" | "unreadable" | "version" | "translationEnabled"
> & {
  id: number | null;
  apiKey: string | null;
  translationEnabled?: boolean;
};

type Change =
  | { action: "save" | "test"; profile: ProfileInput }
  | { action: "remove"; id: number }
  | { action: "recover" }
  | {
      action: "setDefault" | "setTranslationDefault";
      id: number | null;
      baseUrl?: string;
      model?: string;
      version?: string;
    };

type Dialog =
  | { kind: "edit"; id: number | null; visit: number }
  | { kind: "remove"; id: number; visit: number };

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
  const [dialog, setDialog] = useState<Dialog>();
  const [defaultDraft, setDefaultDraft] = useState<number | null>();
  const [translationDraft, setTranslationDraft] = useState<number | null>();
  const [pending, setPending] = useState<Change["action"]>();
  const [error, setError] = useState("");
  const [status, setStatus] = useState("");
  const [recovery, setRecovery] = useState<ReturnType<typeof recoveryReason>>();
  const activeDialog = dialog?.visit === visit ? dialog : undefined;
  const profile = settings?.profiles.find(({ id }) => id === activeDialog?.id);
  const refreshing = desktop && visit !== loadedVisit;
  const disabled = !desktop || !settings || refreshing || !!pending;
  const formDisabled =
    disabled ||
    (activeDialog?.id != null && (!profile || !!profile.unreadable));
  const dialogLocked = !!pending && pending !== "test";
  const savedDefault = settings?.defaultId ?? null;
  const selectedDefault =
    defaultDraft === undefined ? savedDefault : defaultDraft;
  const selectedProfile = settings?.profiles.find(
    ({ id, unreadable }) => id === selectedDefault && !unreadable,
  );
  const savedTranslation = settings?.translationDefaultId ?? null;
  const selectedTranslation =
    translationDraft === undefined ? savedTranslation : translationDraft;
  const translationProfile = settings?.profiles.find(
    ({ id, unreadable, translationEnabled, version }) =>
      id === selectedTranslation &&
      translationEnabled &&
      !unreadable &&
      version,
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
          setTranslationDraft(undefined);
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
    setPending(request.action);
    try {
      const result = await invoke<OcrSettings>("remote_ocr_settings", {
        change: request,
      });
      if (request.action === "test") {
        if (form?.isConnected) setStatus("测试通过。模型正确识别了样图。");
        return;
      }
      setSettings(result);
      if (request.action !== "setTranslationDefault")
        setDefaultDraft(undefined);
      if (request.action !== "setDefault") setTranslationDraft(undefined);
      switch (request.action) {
        case "save":
          setDialog(undefined);
          setStatus(
            [
              "已保存远程 OCR。",
              settings?.defaultId != null &&
                result.defaultId === null &&
                "默认 OCR 已切回本地。",
              settings?.translationDefaultId != null &&
                result.translationDefaultId === null &&
                "默认翻译已切回本机优先。",
            ]
              .filter(Boolean)
              .join(""),
          );
          break;
        case "remove":
          setDialog(undefined);
          setStatus("已删除远程 OCR 配置。");
          break;
        case "setDefault":
          setStatus("已更新默认 OCR。");
          break;
        case "setTranslationDefault":
          setStatus("已更新默认翻译。");
          break;
        case "recover":
          setRecovery(undefined);
          setRefreshRevision((revision) => revision + 1);
          setDialog(undefined);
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
      setPending(undefined);
    }
  }

  if (visit === undefined) return null;

  function openDialog(next: Dialog) {
    setStatus("");
    setError("");
    setDialog(next);
  }

  function closeDialog() {
    setStatus("");
    setError("");
    setDialog(undefined);
  }

  function submitProfile(form: HTMLFormElement, action: "test" | "save") {
    if (formDisabled) return;
    const fields = new FormData(form);
    void change(
      {
        action,
        profile: {
          id: profile?.id ?? null,
          name: String(fields.get("name") ?? ""),
          baseUrl: String(fields.get("baseUrl") ?? ""),
          model: String(fields.get("model") ?? ""),
          apiKey: String(fields.get("apiKey") ?? "").trim() || null,
          ...(action === "save" && {
            translationEnabled: fields.has("translationEnabled"),
          }),
        },
      },
      form,
    );
  }

  const pendingMessage =
    pending === "test" ? "正在测试模型…" : pending ? "正在更新远程服务…" : "";
  const feedback = error ? (
    <p className="error" role="alert">
      {error}
    </p>
  ) : (
    desktop && (
      <p className="hint" role="status">
        {pendingMessage || status || (refreshing ? "正在读取 OCR 设置…" : "")}
      </p>
    )
  );

  return (
    <section aria-labelledby="remote-ocr-settings-heading">
      <h2 id="remote-ocr-settings-heading">远程 OCR</h2>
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
            保留已有凭据并重建列表，识别和翻译默认切回本机。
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
        <label htmlFor="translation-default-profile">默认翻译</label>
        <select
          id="translation-default-profile"
          aria-describedby="remote-translation-settings-hint"
          style={{ minWidth: 0, maxWidth: "100%" }}
          disabled={disabled}
          value={selectedTranslation ?? ""}
          onChange={(event) => {
            const value = event.currentTarget.value;
            setTranslationDraft(value ? Number(value) : null);
            setStatus("");
            setError("");
          }}
        >
          <option value="">本机优先</option>
          {settings?.profiles
            .filter(
              ({ id, translationEnabled }) =>
                translationEnabled || id === savedTranslation,
            )
            .map(
              ({
                id,
                name,
                model,
                unreadable,
                translationEnabled,
                version,
              }) => (
                <option
                  key={id}
                  value={id}
                  disabled={unreadable || !translationEnabled || !version}
                >
                  {unreadable ? name : `${name} · ${model}`}
                </option>
              ),
            )}
        </select>
        <button
          type="button"
          disabled={
            disabled ||
            selectedTranslation === savedTranslation ||
            (selectedTranslation !== null && !translationProfile)
          }
          onClick={() =>
            void change({
              action: "setTranslationDefault",
              id: selectedTranslation,
              ...(translationProfile && {
                baseUrl: translationProfile.baseUrl,
                model: translationProfile.model,
                version: translationProfile.version ?? undefined,
              }),
            })
          }
        >
          应用默认翻译
        </button>
      </div>
      <p className="hint" id="remote-translation-settings-hint">
        启用配置的翻译选项后可将其设为远程默认。设为默认后，翻译会向该服务发送待译文字。
      </p>
      {desktop && (
        <>
          {!!settings?.profiles.length && (
            <ul className="service-list" aria-label="远程 OCR 配置">
              {settings.profiles.map(
                ({ id, name, baseUrl, model, unreadable }) => (
                  <li className="service-row" key={id}>
                    <div>
                      <strong>{name}</strong>
                      {!unreadable && (
                        <p className="hint">
                          {baseUrl} · {model}
                        </p>
                      )}
                    </div>
                    <div className="toolbar">
                      {!unreadable && (
                        <button
                          type="button"
                          disabled={disabled}
                          aria-label={`编辑 ${name}`}
                          onClick={() =>
                            openDialog({ kind: "edit", id, visit })
                          }
                        >
                          编辑
                        </button>
                      )}
                      <button
                        type="button"
                        disabled={disabled}
                        className="service-remove"
                        aria-label={`删除 ${name}`}
                        onClick={() =>
                          openDialog({ kind: "remove", id, visit })
                        }
                      >
                        删除
                      </button>
                    </div>
                  </li>
                ),
              )}
            </ul>
          )}
          <button
            type="button"
            disabled={disabled}
            onClick={() => openDialog({ kind: "edit", id: null, visit })}
          >
            添加远程 OCR
          </button>
        </>
      )}
      {!activeDialog && feedback}
      {activeDialog?.kind === "edit" && (
        <ServiceDialog
          title={profile ? `编辑 ${profile.name}` : "添加远程 OCR"}
          locked={dialogLocked}
          onDismiss={closeDialog}
        >
          <form
            onChange={() => {
              setStatus("");
              setError("");
            }}
            onSubmit={(event) => {
              event.preventDefault();
              submitProfile(event.currentTarget, "save");
            }}
          >
            <fieldset className="service-fields" disabled={formDisabled}>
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
              <label className="setting-row">
                用于远程翻译
                <input
                  name="translationEnabled"
                  type="checkbox"
                  defaultChecked={profile?.translationEnabled}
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
            <p className="hint">测试仅发送内置样图，可能产生费用。</p>
            {feedback}
            <div className="dialog-actions">
              <button
                type="button"
                disabled={dialogLocked}
                onClick={closeDialog}
              >
                {pending === "test" ? "关闭" : "取消"}
              </button>
              <button
                type="button"
                disabled={formDisabled}
                onClick={(event) => {
                  const form = event.currentTarget.form;
                  if (form?.reportValidity()) submitProfile(form, "test");
                }}
              >
                测试模型
              </button>
              <button type="submit" className="primary" disabled={formDisabled}>
                保存远程 OCR
              </button>
            </div>
          </form>
        </ServiceDialog>
      )}
      {activeDialog?.kind === "remove" && profile && (
        <ServiceDialog
          title={`删除 ${profile.name}`}
          locked={!!pending}
          onDismiss={closeDialog}
        >
          <p>
            将从本机删除此配置和 API 密钥。
            {savedDefault === profile.id && "默认识别将切回本地系统 OCR。"}
            {savedTranslation === profile.id && "默认翻译将切回本机优先。"}
          </p>
          {feedback}
          <div className="dialog-actions">
            <button type="button" disabled={!!pending} onClick={closeDialog}>
              取消
            </button>
            <button
              type="button"
              className="service-remove"
              disabled={disabled}
              onClick={() => void change({ action: "remove", id: profile.id })}
            >
              确认删除
            </button>
          </div>
        </ServiceDialog>
      )}
    </section>
  );
}
