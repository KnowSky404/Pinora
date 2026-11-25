import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";

type Registration =
  "disabled" | "registered" | "stale" | "blocked" | "approval_unknown";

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
  return (
    <section>
      <div className="setting-row">
        <label>
          <input
            type="checkbox"
            checked={!!registration && registration !== "disabled"}
            disabled={!supported || registration === undefined || pending}
            aria-describedby="login-startup-hint"
            onChange={(event) => void change(event.target.checked, visit)}
          />
          开机启动
        </label>
      </div>
      <p id="login-startup-hint" className="hint">
        {supported
          ? registration === "stale"
            ? "现有启动项与当前安装不一致。取消勾选可移除。"
            : registration === "blocked"
              ? "Windows 已在「启动应用」中禁用 Pinora。可在系统设置中恢复，或在此移除登记。"
              : registration === "approval_unknown"
                ? "启动项已登记。请在 Windows「启动应用」中核对系统是否允许。"
                : "此开关管理 Pinora 的启动登记。实际启动还受系统设置控制。"
          : "仅在 Windows 和 macOS 安装版可用。"}
      </p>
      {current?.error && (
        <p className="error" role="alert">
          {current.error}
        </p>
      )}
    </section>
  );
}
