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

function exceedsTextLimit(value: string): boolean {
  return (
    value.length > MAX_CLIPBOARD_TEXT_BYTES ||
    (value.length * 3 > MAX_CLIPBOARD_TEXT_BYTES &&
      new TextEncoder().encode(value).byteLength > MAX_CLIPBOARD_TEXT_BYTES)
  );
}

function profileChoice({
  id,
  baseUrl,
  model,
  version,
}: OcrSettings["profiles"][number]) {
  return JSON.stringify([id, baseUrl, model, version]);
}

export function OcrWindow() {
  const [text, setText] = useState("");
  const [status, setStatus] = useState("正在识别…");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(true);
  const [profiles, setProfiles] = useState<OcrSettings["profiles"]>();
  const [choice, setChoice] = useState("");
  const [choosingProfile, setChoosingProfile] = useState(false);
  const selectedProfile = profiles?.find(
    (profile) => profileChoice(profile) === choice,
  );
  const needsNewChoice =
    choice !== "" && choice !== "local" && !selectedProfile;
  const initialRecognition = useRef<Promise<string | null> | undefined>(
    undefined,
  );
  const mounted = useRef(false);
  const copying = useRef(false);
  const closeAfterCopy = useRef(false);

  const applyRecognition = useCallback(
    async (task: Promise<string | null>, active: () => boolean) => {
      try {
        const result = await task;
        if (!active()) return;
        if (result === null) {
          setStatus("已取消远程识别。");
          return;
        }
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
    mounted.current = true;
    initialRecognition.current ??= invoke<string | null>("recognize_text");
    void applyRecognition(initialRecognition.current, () => active);
    return () => {
      active = false;
      mounted.current = false;
    };
  }, [applyRecognition]);

  useEffect(() => {
    if (!choosingProfile) return;
    let sequence = 0;
    const refreshChoices = () => {
      const request = ++sequence;
      void invoke<OcrSettings>("ocr_choices")
        .then((settings) => {
          if (request !== sequence) return;
          const profiles = settings.profiles.filter(
            ({ unreadable }) => !unreadable,
          );
          setProfiles(profiles);
        })
        .catch((cause: unknown) => {
          if (request !== sequence) return;
          setError(String(cause));
          setProfiles(undefined);
          setChoosingProfile(false);
        });
    };
    refreshChoices();
    window.addEventListener("focus", refreshChoices);
    return () => {
      sequence += 1;
      window.removeEventListener("focus", refreshChoices);
    };
  }, [choosingProfile]);

  function recognize() {
    setBusy(true);
    setStatus("正在识别…");
    setError("");
    const request = selectedProfile
      ? {
          kind: "remote",
          id: selectedProfile.id,
          baseUrl: selectedProfile.baseUrl,
          model: selectedProfile.model,
          version: selectedProfile.version,
        }
      : choice === ""
        ? undefined
        : { kind: "local" };
    const task = request
      ? invoke<string | null>("recognize_text", { choice: request })
      : invoke<string | null>("recognize_text");
    void applyRecognition(task, () => mounted.current);
  }

  function edit(value: string) {
    if (exceedsTextLimit(value)) {
      setError(TEXT_LIMIT_MESSAGE);
      return;
    }
    setError("");
    setText(value);
  }

  async function copy(value = text, onCopied?: () => void) {
    if (busy || copying.current || !value) return;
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
        onChange={(event) => edit(event.target.value)}
        onCopy={(event) => {
          event.preventDefault();
          const { selectionStart, selectionEnd } = event.currentTarget;
          void copy(text.slice(selectionStart, selectionEnd));
        }}
        onCut={(event) => {
          event.preventDefault();
          const { selectionStart, selectionEnd } = event.currentTarget;
          void copy(text.slice(selectionStart, selectionEnd), () =>
            setText(text.slice(0, selectionStart) + text.slice(selectionEnd)),
          );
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
        <select
          aria-label="本次识别配置"
          value={choice}
          disabled={busy}
          onChange={(event) => {
            setChoice(event.currentTarget.value);
            setError("");
          }}
        >
          <option value="">默认 OCR</option>
          <option value="local">本地系统 OCR</option>
          {needsNewChoice && (
            <option value={choice} disabled>
              原配置已变更或不可用，请重新选择
            </option>
          )}
          {profiles?.map((profile) => (
            <option key={profile.id} value={profileChoice(profile)}>
              {profile.name}
            </option>
          ))}
        </select>
        {!profiles && (
          <button
            type="button"
            disabled={busy || choosingProfile}
            onClick={() => {
              setError("");
              setChoosingProfile(true);
            }}
          >
            {choosingProfile ? "正在加载远程配置…" : "加载远程配置"}
          </button>
        )}
        <button
          type="button"
          disabled={busy || needsNewChoice}
          onClick={recognize}
        >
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
