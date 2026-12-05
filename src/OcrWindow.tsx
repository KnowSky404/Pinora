import {
  useCallback,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
} from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import type { OcrSettings } from "./RemoteOcrSettings";
import "./ocr-window.css";

const MAX_CLIPBOARD_TEXT_BYTES = 1024 * 1024;
const TEXT_LIMIT_MESSAGE = "文字超过 1 MiB 上限，请缩短内容后重试。";
const NO_DEFAULT_TRANSLATION_MESSAGE =
  "请选择翻译服务，或在文字服务设置中配置本机模型。";
const TARGET_LANGUAGES = [
  ["zh-Hans", "简体中文"],
  ["zh-Hant", "繁體中文"],
  ["en", "English"],
  ["ja", "日本語"],
  ["ko", "한국어"],
  ["fr", "Français"],
  ["de", "Deutsch"],
  ["es", "Español"],
  ["ru", "Русский"],
] as const;

type TargetLanguage = (typeof TARGET_LANGUAGES)[number][0];
const DEFAULT_TARGET_LANGUAGE: TargetLanguage = "zh-Hans";
type ProviderSettings = OcrSettings & {
  nativeAvailable?: boolean;
  local?: { model: string; port: number };
};
type Profile = OcrSettings["profiles"][number];

function exceedsTextLimit(value: string): boolean {
  return (
    value.length > MAX_CLIPBOARD_TEXT_BYTES ||
    (value.length * 3 > MAX_CLIPBOARD_TEXT_BYTES &&
      new TextEncoder().encode(value).byteLength > MAX_CLIPBOARD_TEXT_BYTES)
  );
}

function profileChoice({ id, baseUrl, model, version }: Profile) {
  return JSON.stringify([id, baseUrl, model, version]);
}

function savedDefault(settings: ProviderSettings | undefined) {
  return settings?.profiles.find(
    (profile) =>
      profile.id === settings.defaultId &&
      !profile.unreadable &&
      !!profile.version,
  );
}

function requestChoice(
  profile: Profile | undefined,
  local: "local" | "native" = "local",
) {
  if (!profile) return { kind: local };
  const { id, baseUrl, model, version } = profile;
  return { kind: "remote", id, baseUrl, model, version };
}

function translationRequestChoice(
  profile: Profile | undefined,
  native: boolean | undefined,
  local: ProviderSettings["local"],
) {
  if (profile || native)
    return requestChoice(profile, native ? "native" : "local");
  if (!local?.model.trim()) return;
  return { kind: "local", model: local.model, port: local.port };
}

export function OcrWindow({
  translation = false,
  barcode = false,
}: {
  translation?: boolean;
  barcode?: boolean;
}) {
  const [text, setText] = useState("");
  const [translated, setTranslated] = useState("");
  const [targetLanguage, setTargetLanguage] = useState<TargetLanguage>(
    DEFAULT_TARGET_LANGUAGE,
  );
  const [translating, setTranslating] = useState(false);
  const [status, setStatus] = useState("正在识别…");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(true);
  const [settings, setSettings] = useState<ProviderSettings>();
  const [refreshing, setRefreshing] = useState(true);
  const [settingsError, setSettingsError] = useState("");
  const [choice, setChoice] = useState<string>();
  const profiles = settings?.profiles;
  const defaultProfile = savedDefault(settings);
  const localModel = settings?.local?.model.trim();
  const localChoice = !translation
    ? "local"
    : localModel && settings?.local
      ? JSON.stringify(["local", settings.local.port, localModel])
      : "";
  const nativeChoice = translation && settings?.nativeAvailable ? "native" : "";
  const defaultChoice = defaultProfile
    ? profileChoice(defaultProfile)
    : nativeChoice || localChoice;
  const effectiveChoice = choice ?? defaultChoice;
  const selectedProfile = profiles?.find(
    (profile) => profileChoice(profile) === effectiveChoice,
  );
  const selectedTranslation = translationRequestChoice(
    selectedProfile,
    effectiveChoice === "native",
    effectiveChoice === localChoice ? settings?.local : undefined,
  );
  const needsNewChoice =
    !!effectiveChoice &&
    effectiveChoice !== localChoice &&
    effectiveChoice !== nativeChoice &&
    !selectedProfile;
  const initialRecognition = useRef<Promise<string | null> | undefined>(
    undefined,
  );
  const initialSettings = useRef<Promise<ProviderSettings> | undefined>(
    undefined,
  );
  const mounted = useRef(false);
  const closing = useRef(false);
  const copying = useRef(false);
  const closeAfterCopy = useRef(false);
  const autoTranslate = useRef(true);
  const translationRevision = useRef(0);
  const activeTranslation = useRef(false);

  const startTranslation = useCallback(
    async (
      source: string,
      target: TargetLanguage,
      provider: NonNullable<ReturnType<typeof translationRequestChoice>>,
      useDefault = false,
    ) => {
      if (activeTranslation.current || closing.current) return;
      activeTranslation.current = true;
      const revision = ++translationRevision.current;
      const current = () =>
        mounted.current &&
        !closing.current &&
        revision === translationRevision.current;
      setTranslating(true);
      setError("");
      setStatus("正在翻译…");
      try {
        const result = await invoke<string | null>("translate_text", {
          text: source,
          targetLanguage: target,
          choice: provider,
          ...(useDefault ? { useDefault: true } : {}),
        });
        if (!current()) return;
        if (result !== null) setTranslated(result);
        setStatus(
          result === null
            ? "已取消远程翻译。"
            : result
              ? ""
              : "服务未返回译文，请重试。",
        );
      } catch (cause) {
        if (!current()) return;
        setStatus("");
        setError(String(cause));
      } finally {
        activeTranslation.current = false;
        if (mounted.current) setTranslating(false);
      }
    },
    [],
  );

  const applyRecognition = useCallback(
    async (task: Promise<string | null>, active: () => boolean) => {
      try {
        const result = await task;
        if (!active()) return;
        if (result === null) {
          setStatus("已取消远程识别。");
          return;
        }
        translationRevision.current += 1;
        setTranslated("");
        setText(result);
        setStatus(
          result
            ? ""
            : barcode
              ? "未扫描到可识别的二维码或条码。"
              : "未识别到文字，可放大原始内容后重新截图。",
        );
      } catch (cause) {
        if (!active()) return;
        setStatus("");
        setError(String(cause));
      } finally {
        if (active()) setBusy(false);
      }
    },
    [barcode],
  );

  useEffect(() => {
    const command = translation ? "translation_choices" : "ocr_choices";
    let active = true;
    let sequence = 0;
    let recognizing = false;
    mounted.current = true;
    if (barcode) {
      initialRecognition.current ??= invoke<string>("scan_codes");
      void applyRecognition(initialRecognition.current, () => active);
      return () => {
        active = false;
        mounted.current = false;
      };
    }
    const beginRecognition = (profile?: Profile) => {
      if (recognizing || closing.current) return;
      recognizing = true;
      initialRecognition.current ??= invoke<string | null>("recognize_text", {
        choice: requestChoice(profile),
        ...(profile ? { useDefault: true } : {}),
      });
      void applyRecognition(initialRecognition.current, () => active);
    };
    if (translation) beginRecognition();
    const refreshChoices = (task: Promise<ProviderSettings>) => {
      const request = ++sequence;
      void task
        .then((settings) => {
          if (request !== sequence) return;
          const readable = {
            ...settings,
            profiles: settings.profiles.filter(
              ({ unreadable, version }) => !unreadable && !!version,
            ),
          };
          setSettings(readable);
          setSettingsError("");
          if (!translation) {
            beginRecognition(savedDefault(readable));
          } else {
            void initialRecognition.current?.then(
              (source) => {
                if (
                  request !== sequence ||
                  !autoTranslate.current ||
                  closing.current
                )
                  return;
                autoTranslate.current = false;
                const profile = savedDefault(readable);
                const provider = translationRequestChoice(
                  profile,
                  readable.nativeAvailable,
                  readable.local,
                );
                if (source?.trim() && provider)
                  void startTranslation(
                    source,
                    DEFAULT_TARGET_LANGUAGE,
                    provider,
                    !!profile,
                  );
              },
              () => {},
            );
          }
        })
        .catch((cause: unknown) => {
          if (request !== sequence) return;
          setSettingsError(String(cause));
          if (!translation) beginRecognition();
        })
        .finally(() => {
          if (request === sequence) setRefreshing(false);
        });
    };
    initialSettings.current ??= invoke<ProviderSettings>(command);
    refreshChoices(initialSettings.current);
    const onFocus = () => {
      setRefreshing(true);
      refreshChoices(invoke<ProviderSettings>(command));
    };
    window.addEventListener("focus", onFocus);
    return () => {
      active = false;
      mounted.current = false;
      sequence += 1;
      window.removeEventListener("focus", onFocus);
    };
  }, [applyRecognition, barcode, translation, startTranslation]);

  function invalidateTranslation() {
    autoTranslate.current = false;
    translationRevision.current += 1;
    setTranslated("");
    setStatus("");
  }

  function recognize() {
    if (busy || closing.current) return;
    if (translation) invalidateTranslation();
    setBusy(true);
    setStatus("正在识别…");
    setError("");
    const task = barcode
      ? invoke<string>("scan_codes")
      : invoke<string | null>("recognize_text", {
          choice: requestChoice(translation ? undefined : selectedProfile),
        });
    void applyRecognition(task, () => mounted.current);
  }

  function edit(value: string, update: (text: string) => void) {
    if (exceedsTextLimit(value)) {
      setError(TEXT_LIMIT_MESSAGE);
      return;
    }
    if (translation) {
      if (update === setText) invalidateTranslation();
      else {
        autoTranslate.current = false;
        translationRevision.current += 1;
        setStatus("");
      }
    }
    setError("");
    update(value);
  }

  async function copy(value = text, onCopied?: () => void) {
    if (busy || copying.current || closing.current || !value) return;
    if (exceedsTextLimit(value)) {
      setError(TEXT_LIMIT_MESSAGE);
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
      onCopied?.();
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
    if (closing.current) return;
    closing.current = true;
    autoTranslate.current = false;
    translationRevision.current += 1;
    void invoke("close_ocr").catch((cause: unknown) => {
      closing.current = false;
      setError(String(cause));
    });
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
      void copy(translation && translated ? translated : text);
    }
  });
  useEffect(() => {
    const handleShortcut = (event: KeyboardEvent) => onShortcut(event);
    window.addEventListener("keydown", handleShortcut);
    return () => window.removeEventListener("keydown", handleShortcut);
  }, []);

  function textField(
    id: string,
    label: string,
    value: string,
    update: (value: string) => void,
    autoFocus = false,
  ) {
    return (
      <div className="ocr-field">
        <label htmlFor={id}>{label}</label>
        <textarea
          id={id}
          autoFocus={autoFocus}
          readOnly={busy}
          value={value}
          onChange={(event) => edit(event.target.value, update)}
          onCopy={(event) => {
            event.preventDefault();
            const { selectionStart, selectionEnd } = event.currentTarget;
            void copy(value.slice(selectionStart, selectionEnd));
          }}
          onCut={(event) => {
            event.preventDefault();
            const { selectionStart, selectionEnd } = event.currentTarget;
            void copy(value.slice(selectionStart, selectionEnd), () =>
              edit(
                value.slice(0, selectionStart) + value.slice(selectionEnd),
                update,
              ),
            );
          }}
        />
      </div>
    );
  }

  const providerUnavailable =
    !barcode && (refreshing || !!settingsError || needsNewChoice);
  const feedback = error || settingsError;
  return (
    <main className="ocr-window">
      <div
        className={translation ? "ocr-fields translation-fields" : "ocr-fields"}
      >
        {textField(
          "ocr-result",
          translation ? "原文" : barcode ? "扫码结果" : "识别文字结果",
          text,
          setText,
          true,
        )}
        {translation &&
          textField("translation-result", "译文", translated, setTranslated)}
      </div>
      <div className="ocr-feedback">
        {feedback ? (
          <span className="error" role="alert">
            {feedback}
          </span>
        ) : (
          <span role="status">
            {status ||
              (translation &&
                settings &&
                !effectiveChoice &&
                NO_DEFAULT_TRANSLATION_MESSAGE)}
          </span>
        )}
      </div>
      <div className="toolbar ocr-actions">
        {translation && (
          <select
            aria-label="目标语言"
            title="自动检测原文语言"
            value={targetLanguage}
            disabled={busy}
            onChange={(event) => {
              invalidateTranslation();
              setError("");
              setTargetLanguage(event.currentTarget.value as TargetLanguage);
            }}
          >
            {TARGET_LANGUAGES.map(([code, name]) => (
              <option key={code} value={code}>
                {name}
              </option>
            ))}
          </select>
        )}
        {!barcode && (
          <select
            aria-label={translation ? "本次翻译配置" : "本次识别配置"}
            value={effectiveChoice}
            disabled={busy || refreshing || !!settingsError}
            onChange={(event) => {
              if (translation) invalidateTranslation();
              setChoice(event.currentTarget.value);
              setError("");
            }}
          >
            {translation && !effectiveChoice && (
              <option value="" disabled>
                选择翻译服务
              </option>
            )}
            {nativeChoice && (
              <option value={nativeChoice}>
                Apple 翻译（本机）
                {defaultChoice === nativeChoice && "（默认）"}
              </option>
            )}
            {localChoice && (
              <option value={localChoice}>
                {translation ? `本机模型服务 · ${localModel}` : "本地系统 OCR"}
                {settings && defaultChoice === localChoice ? "（默认）" : ""}
              </option>
            )}
            {needsNewChoice && (
              <option value={effectiveChoice} disabled>
                原配置已变更或不可用，请重新选择
              </option>
            )}
            {profiles?.map((profile) => (
              <option key={profile.id} value={profileChoice(profile)}>
                {profile.name}
                {profile.id === defaultProfile?.id ? "（默认）" : ""}
              </option>
            ))}
          </select>
        )}
        {translation && (
          <button
            type="button"
            disabled={
              busy ||
              translating ||
              providerUnavailable ||
              !selectedTranslation ||
              !text.trim()
            }
            onClick={() => {
              autoTranslate.current = false;
              if (selectedTranslation)
                void startTranslation(
                  text,
                  targetLanguage,
                  selectedTranslation,
                );
            }}
          >
            {translating ? "正在翻译…" : "翻译"}
          </button>
        )}
        <button
          type="button"
          disabled={busy || (!translation && providerUnavailable)}
          onClick={recognize}
        >
          {barcode ? "重新扫描" : "重新识别"}
        </button>
        <button
          type="button"
          className={translation ? undefined : "primary"}
          disabled={busy || !text}
          onClick={() => void copy()}
        >
          {translation ? "复制原文" : "复制文字"}
        </button>
        {translation && (
          <button
            type="button"
            className="primary"
            disabled={busy || !translated}
            onClick={() => void copy(translated)}
          >
            复制译文
          </button>
        )}
        <button type="button" onClick={close}>
          关闭
        </button>
      </div>
    </main>
  );
}
