import { useEffect, useState, type FormEvent } from "react";
import { invoke } from "@tauri-apps/api/core";

type Settings = {
  baseUrl: string;
  username: string;
  hasPassword: boolean;
  enabled: boolean;
  copyLink: boolean;
};

type Change =
  | ({ action: "save"; password?: string } & Omit<Settings, "hasPassword">)
  | { action: "remove" };

export function ImageHostSettings({
  desktop,
  visible,
}: {
  desktop: boolean;
  visible: boolean;
}) {
  const [settings, setSettings] = useState<Settings>();
  const [password, setPassword] = useState("");
  const [clearPassword, setClearPassword] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [status, setStatus] = useState("");
  const [reload, setReload] = useState(0);

  const loaded = settings !== undefined;
  useEffect(() => {
    if (!desktop || !visible || loaded) return;
    let active = true;
    void invoke<Settings>("image_host_settings")
      .then((result) => {
        if (active) setSettings(result);
      })
      .catch((cause: unknown) => {
        if (active) setError(String(cause));
      });
    return () => {
      active = false;
    };
  }, [desktop, loaded, reload, visible]);

  async function changeSettings(change: Change) {
    setBusy(true);
    setError("");
    setStatus("");
    try {
      setSettings(await invoke<Settings>("image_host_settings", { change }));
      setPassword("");
      setClearPassword(false);
      setStatus(
        change.action === "save"
          ? "图床设置已保存。"
          : "已移除 MicroBin 配置。",
      );
    } catch (cause) {
      setError(String(cause));
    } finally {
      setBusy(false);
    }
  }

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!settings || busy) return;
    const { baseUrl, username, enabled, copyLink } = settings;
    void changeSettings({
      action: "save",
      baseUrl,
      username,
      enabled,
      copyLink,
      ...(password || clearPassword ? { password } : {}),
    });
  }

  return (
    <section aria-labelledby="image-host-heading" hidden={!visible}>
      <h2 id="image-host-heading">图床</h2>
      <p className="hint">
        点击「上传到图床」时，Pinora 会将当前图片发送给默认图床。 MicroBin
        上传的图片可通过链接访问，有效期为 7 天。
      </p>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {status && <p role="status">{status}</p>}
      {settings ? (
        <form onSubmit={save}>
          <fieldset
            className="settings-group image-host-fields"
            disabled={busy}
          >
            <div className="setting-row">
              <label htmlFor="image-host-default">默认图床</label>
              <select
                id="image-host-default"
                value={settings.enabled ? "microbin" : ""}
                onChange={(event) =>
                  setSettings({
                    ...settings,
                    enabled: event.target.value === "microbin",
                  })
                }
              >
                <option value="">未启用</option>
                <option value="microbin">MicroBin</option>
              </select>
            </div>
            <div className="setting-row">
              <label htmlFor="microbin-url">服务地址</label>
              <input
                id="microbin-url"
                type="url"
                required
                placeholder="https://microbin.example.com"
                value={settings.baseUrl}
                onChange={(event) =>
                  setSettings({ ...settings, baseUrl: event.target.value })
                }
              />
            </div>
            <div className="setting-row">
              <label htmlFor="microbin-user">管理员账号（可选）</label>
              <input
                id="microbin-user"
                autoComplete="off"
                value={settings.username}
                onChange={(event) =>
                  setSettings({ ...settings, username: event.target.value })
                }
              />
            </div>
            <div className="setting-row">
              <label htmlFor="microbin-password">上传密码或管理员密码</label>
              <input
                id="microbin-password"
                type="password"
                autoComplete="new-password"
                placeholder={
                  settings.hasPassword ? "留空保留已存密码" : "按服务要求填写"
                }
                value={password}
                onChange={(event) => {
                  setPassword(event.target.value);
                  setClearPassword(false);
                }}
              />
            </div>
            {settings.hasPassword && !password && (
              <label className="setting-row">
                <span>清除已存密码</span>
                <input
                  type="checkbox"
                  checked={clearPassword}
                  onChange={(event) => setClearPassword(event.target.checked)}
                />
              </label>
            )}
            <label className="setting-row">
              <span>上传成功后复制图片链接</span>
              <input
                type="checkbox"
                checked={settings.copyLink}
                onChange={(event) =>
                  setSettings({ ...settings, copyLink: event.target.checked })
                }
              />
            </label>
            <div className="toolbar">
              <button type="submit" className="primary">
                保存图床设置
              </button>
              <button
                type="button"
                onClick={() => void changeSettings({ action: "remove" })}
              >
                移除配置
              </button>
            </div>
          </fieldset>
        </form>
      ) : desktop ? (
        error ? (
          <div className="toolbar">
            <button
              disabled={busy}
              onClick={() => {
                setError("");
                setReload((value) => value + 1);
              }}
            >
              重新读取
            </button>
            <button
              disabled={busy}
              onClick={() => void changeSettings({ action: "remove" })}
            >
              移除配置
            </button>
          </div>
        ) : (
          <p role="status">正在读取图床设置…</p>
        )
      ) : (
        <p className="hint">请在桌面应用中配置图床。</p>
      )}
    </section>
  );
}
