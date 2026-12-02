import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";

interface LocalTranslationSettings {
  model: string;
  port: number;
  nativeAvailable: boolean;
}

export function TranslationSettings({ desktop }: { desktop: boolean }) {
  const [settings, setSettings] = useState<LocalTranslationSettings>();
  const [draft, setDraft] = useState<{ model: string; port: string }>();
  const [saving, setSaving] = useState(false);
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState("");
  const model = draft?.model ?? settings?.model ?? "";
  const port = draft?.port ?? String(settings?.port ?? 11434);

  useEffect(() => {
    if (!desktop) return;
    let active = true;
    void invoke<LocalTranslationSettings>("translation_settings").then(
      (result) => {
        if (active) setSettings(result);
      },
      (cause: unknown) => {
        if (active) setError(String(cause));
      },
    );
    return () => {
      active = false;
    };
  }, [desktop]);

  async function save() {
    if (!settings || saving) return;
    setSaving(true);
    setSaved(false);
    setError("");
    try {
      const result = await invoke<LocalTranslationSettings>(
        "translation_settings",
        { change: { model: model.trim(), port: Number(port) } },
      );
      setSettings(result);
      setDraft(undefined);
      setSaved(true);
    } catch (cause) {
      setError(String(cause));
    } finally {
      setSaving(false);
    }
  }

  return (
    <section aria-labelledby="local-translation-heading">
      <h2 id="local-translation-heading">本机翻译</h2>
      {desktop ? (
        <>
          <p className="hint">
            默认翻译选为「本机优先」时，优先使用可用的苹果系统翻译。也可配置本机运行的
            OpenAI 兼容服务。此模式不会自动使用远程服务。
          </p>
          {settings && (
            <>
              <p className="hint">
                {settings.nativeAvailable
                  ? "当前系统支持苹果翻译，部分语言可能需要先下载系统语言包。"
                  : "当前系统没有可用的系统翻译，可使用下方的本机服务。"}
              </p>
              <form
                onSubmit={(event) => {
                  event.preventDefault();
                  void save();
                }}
              >
                <fieldset className="service-fields" disabled={saving}>
                  <label>
                    本机翻译模型
                    <input
                      name="localTranslationModel"
                      value={model}
                      maxLength={192}
                      autoComplete="off"
                      placeholder="留空关闭本机服务"
                      onChange={(event) => {
                        const value = event.currentTarget.value;
                        setDraft((previous) => ({
                          model: value,
                          port: previous?.port ?? port,
                        }));
                        setSaved(false);
                        setError("");
                      }}
                    />
                  </label>
                  <label>
                    本机服务端口
                    <input
                      name="localTranslationPort"
                      type="number"
                      value={port}
                      min={1}
                      max={65535}
                      step={1}
                      required
                      onChange={(event) => {
                        const value = event.currentTarget.value;
                        setDraft((previous) => ({
                          model: previous?.model ?? model,
                          port: value,
                        }));
                        setSaved(false);
                        setError("");
                      }}
                    />
                  </label>
                </fieldset>
                <p className="hint">
                  服务地址固定为 127.0.0.1。留空模型可关闭本机服务。
                </p>
                <button type="submit" disabled={saving || !draft}>
                  保存本机翻译
                </button>
              </form>
            </>
          )}
          {error ? (
            <p role="alert" className="error">
              {error}
            </p>
          ) : (
            <p role="status" className="hint">
              {saving
                ? "正在保存本机翻译…"
                : saved
                  ? "已保存本机翻译。"
                  : settings
                    ? ""
                    : "正在读取本机翻译设置…"}
            </p>
          )}
        </>
      ) : (
        <p className="hint">请在桌面应用中配置本机翻译。</p>
      )}
    </section>
  );
}
