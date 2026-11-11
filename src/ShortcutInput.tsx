import {
  useCallback,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
  type KeyboardEvent,
} from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";

const keys = [
  ...Array.from({ length: 24 }, (_, i) => `F${i + 1}`),
  ...Array.from({ length: 26 }, (_, i) => `Key${String.fromCharCode(65 + i)}`),
  ...Array.from({ length: 10 }, (_, i) => `Digit${i}`),
  "Space",
  "Tab",
  "Enter",
  "Backspace",
  "Delete",
  "Insert",
  "Home",
  "End",
  "PageUp",
  "PageDown",
  "PrintScreen",
  "ArrowUp",
  "ArrowDown",
  "ArrowLeft",
  "ArrowRight",
  "Minus",
  "Equal",
  "BracketLeft",
  "BracketRight",
  "Backslash",
  "Semicolon",
  "Quote",
  "Comma",
  "Period",
  "Slash",
  "Backquote",
];
const modifiers = ["CommandOrControl", "Alt", "Shift", "Super"];
const aliases: Record<string, string> = {
  ctrl: "CommandOrControl",
  control: "CommandOrControl",
  commandorcontrol: "CommandOrControl",
  cmdorctrl: "CommandOrControl",
  command: "Super",
  cmd: "Super",
  meta: "Super",
  super: "Super",
  alt: "Alt",
  option: "Alt",
  shift: "Shift",
};

export function recordedShortcut(
  event: Pick<
    KeyboardEvent,
    "code" | "ctrlKey" | "metaKey" | "altKey" | "shiftKey" | "repeat"
  >,
): string | undefined {
  if (event.repeat || !keys.includes(event.code)) return;
  return [
    event.ctrlKey && "Control",
    event.metaKey && "Super",
    event.altKey && "Alt",
    event.shiftKey && "Shift",
    event.code,
  ]
    .filter(Boolean)
    .join("+");
}

export function ShortcutInput({
  label,
  value,
  onChange,
}: {
  label: string;
  value: string;
  onChange: (value: string) => void;
}) {
  const [recording, setRecording] = useState(false);
  const [error, setError] = useState("");
  const input = useRef<HTMLInputElement>(null);
  const starting = useRef(false);
  const recordingRef = useRef(false);
  const active = useRef(true);
  const parts = value.split("+");
  const selected = parts
    .slice(0, -1)
    .map((part) => aliases[part.toLowerCase()] ?? part);
  const key = parts.at(-1) ?? "";

  const stop = useCallback(() => {
    recordingRef.current = false;
    setRecording(false);
    void invoke("set_shortcut_recording", { recording: false }).catch(
      (cause: unknown) => {
        if (active.current) setError(String(cause));
      },
    );
  }, []);

  const onRecorded = useEffectEvent((shortcut: string) => {
    if (!recordingRef.current) return;
    onChange(shortcut);
    stop();
  });

  useEffect(() => {
    active.current = true;
    const unlisten = listen<string>("pinora://shortcut-recorded", (event) => {
      if (active.current) onRecorded(event.payload);
    });
    void unlisten.catch((cause: unknown) => {
      if (active.current) setError(String(cause));
    });
    return () => {
      active.current = false;
      recordingRef.current = false;
      void unlisten.then((off) => off()).catch(() => {});
      void invoke("set_shortcut_recording", { recording: false }).catch(
        () => {},
      );
    };
  }, []);

  useEffect(() => {
    if (!recording) return;
    window.addEventListener("blur", stop);
    return () => window.removeEventListener("blur", stop);
  }, [recording, stop]);

  return (
    <div className="shortcut-input">
      <label>
        {label}
        <input
          ref={input}
          value={value}
          maxLength={100}
          readOnly={recording}
          placeholder={
            recording ? "请按下快捷键，Esc 取消" : "选择或录制快捷键"
          }
          onChange={(event) => onChange(event.target.value)}
          onBlur={() => {
            if (recording) stop();
          }}
          onKeyDown={(event) => {
            if (!recordingRef.current) return;
            event.preventDefault();
            event.stopPropagation();
            if (event.key === "Escape") {
              stop();
              return;
            }
            const shortcut = event.nativeEvent.isComposing
              ? undefined
              : recordedShortcut(event);
            if (shortcut) {
              onChange(shortcut);
              stop();
            }
          }}
        />
      </label>
      <button
        type="button"
        aria-pressed={recording}
        onClick={async () => {
          if (starting.current) return;
          starting.current = true;
          setError("");
          try {
            await invoke("set_shortcut_recording", { recording: true });
            if (!active.current) {
              await invoke("set_shortcut_recording", { recording: false });
              return;
            }
            recordingRef.current = true;
            setRecording(true);
            input.current?.focus();
            if (document.activeElement !== input.current) stop();
          } catch (cause) {
            if (active.current) setError(String(cause));
          } finally {
            starting.current = false;
          }
        }}
      >
        {recording ? "请按键…" : "录制"}
      </button>
      <fieldset>
        <legend>手动选择{label}</legend>
        {modifiers.map((modifier, i) => (
          <label key={modifier}>
            <input
              type="checkbox"
              checked={selected.includes(modifier)}
              onChange={(event) =>
                onChange(
                  [
                    ...modifiers.filter((item) =>
                      item === modifier
                        ? event.target.checked
                        : selected.includes(item),
                    ),
                    key,
                  ]
                    .filter(Boolean)
                    .join("+"),
                )
              }
            />
            {["Ctrl / ⌘", "Alt / ⌥", "Shift", "Win / ⌘"][i]}
          </label>
        ))}
        <select
          aria-label={`${label}按键`}
          value={keys.includes(key) ? key : ""}
          onChange={(event) =>
            onChange([...selected, event.target.value].join("+"))
          }
        >
          <option value="" disabled>
            选择按键
          </option>
          {keys.map((item) => (
            <option key={item} value={item}>
              {item.replace(/^(Key|Digit)/, "")}
            </option>
          ))}
        </select>
      </fieldset>
      {recording && (
        <p role="status">请按下{label}，Esc 取消；失去焦点结束录制。</p>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}
