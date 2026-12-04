import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";

type Registration =
  | "disabled"
  | "registered"
  | "stale"
  | "legacy_path_too_long"
  | "other_installation"
  | "blocked"
  | "approval_unknown";

const registrationHints: Partial<Record<Registration, string>> = {
  stale: "现有启动项与当前安装不一致。取消勾选可移除。",
  other_installation:
    "另一安装或路径已占用启动项。请从原安装中关闭开机启动，再在这里开启。",
  legacy_path_too_long:
    "安装路径太长，原有启动项仍会打开主窗口。可取消勾选，安装到较短的路径后再开启后台启动。",
  blocked:
    "Windows 已在「启动应用」中禁用 Pinora。可在系统设置中恢复，或在此移除登记。",
  approval_unknown:
    "启动项已登记。请在 Windows「启动应用」中核对系统是否允许。",
};

export function LoginStartupSettings({
  desktop,
  visit,
  onError,
}: {
  desktop: boolean;
  visit: number | undefined;
  onError: (message: string) => void;
}) {
  const [result, setResult] = useState<{
    visit: number;
    registration?: Registration | null;
    error?: string;
  }>();
  const [pending, setPending] = useState(false);

  useEffect(() => {
    if (!desktop || visit === undefined || pending) return;
    let active = true;
    void invoke<Registration | null>("login_startup").then(
      (registered) => {
        if (active) setResult({ visit, registration: registered });
      },
      (cause: unknown) => {
        if (active) {
          setResult({ visit, error: `无法读取开机启动设置：${String(cause)}` });
        }
      },
    );
    return () => {
      active = false;
    };
  }, [desktop, pending, visit]);

  async function change(next: boolean, visit: number) {
    setPending(true);
    onError("");
    try {
      const registration = await invoke<Registration>("login_startup", {
        enabled: next,
      });
      setResult({ visit, registration });
    } catch (cause) {
      onError(`无法更新开机启动设置：${String(cause)}`);
    } finally {
      setPending(false);
    }
  }

  if (visit === undefined) return null;
  const current = result?.visit === visit ? result : undefined;
  const registration = current?.registration;
  const supported = desktop && registration !== null;
  const editable = supported && registration !== "other_installation";
  return (
    <section>
      <div className="setting-row">
        <label>
          <input
            type="checkbox"
            checked={editable && !!registration && registration !== "disabled"}
            disabled={!editable || registration === undefined || pending}
            aria-describedby="login-startup-hint"
            onChange={(event) => void change(event.target.checked, visit)}
          />
          开机启动
        </label>
      </div>
      <p id="login-startup-hint" className="hint">
        {supported
          ? ((registration && registrationHints[registration]) ??
            "登录后在后台运行。可从系统托盘打开主窗口。")
          : "可用于 Windows NSIS、使用 current 链接的 Scoop 安装版及 macOS 安装版。"}
      </p>
      {current?.error && (
        <p className="error" role="alert">
          {current.error}
        </p>
      )}
    </section>
  );
}
