import { useEffect, useState, type FormEvent } from "react";
import { invoke } from "@tauri-apps/api/core";
import { ServiceDialog } from "./ServiceDialog";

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

export function ImageHostSettings({ desktop }: { desktop: boolean }) {
  const [settings, setSettings] = useState<Settings>();
  const [dialog, setDialog] = useState<"edit" | "remove">();
  const [password, setPassword] = useState("");
  const [clearPassword, setClearPassword] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [dialogError, setDialogError] = useState("");
  const [status, setStatus] = useState("");
  const [reload, setReload] = useState(0);

  const loaded = settings !== undefined;
  const configured = !!settings?.baseUrl;
  useEffect(() => {
    if (!desktop || loaded) return;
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
  }, [desktop, loaded, reload]);

  function openDialog(kind: "edit" | "remove") {
    setPassword("");
    setClearPassword(false);
    setDialogError("");
    setDialog(kind);
  }

  function closeDialog() {
    setPassword("");
    setDialog(undefined);
  }

  async function changeSettings(change: Change) {
    setBusy(true);
    setDialogError("");
    setStatus("");
    try {
      setSettings(await invoke<Settings>("image_host_settings", { change }));
      closeDialog();
      setError("");
      setStatus(
        change.action === "save"
          ? "图床设置已保存。"
          : "已删除 MicroBin 配置。",
      );
    } catch (cause) {
      setDialogError(String(cause));
    } finally {
      setBusy(false);
    }
  }

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!settings || busy) return;
    const fields = new FormData(event.currentTarget);
    void changeSettings({
      action: "save",
      baseUrl: String(fields.get("baseUrl") ?? ""),
      username: String(fields.get("username") ?? ""),
      enabled: fields.has("enabled"),
      copyLink: fields.has("copyLink"),
      ...(password || clearPassword ? { password } : {}),
    });
  }

  return (
    <section aria-labelledby="image-host-heading">
      <h2 id="image-host-heading">图床</h2>
      <p className="hint">
        点击「上传到图床」会发送当前图片。MicroBin
        上传的图片可通过链接访问，有效期为 7 天。
      </p>
      {settings &&
        (configured ? (
          <div className="service-row">
            <div>
              <strong>MicroBin</strong>
              <p className="hint">
                {settings.enabled ? "默认图床" : "未启用"} · {settings.baseUrl}
              </p>
            </div>
            <div className="toolbar">
              <button type="button" onClick={() => openDialog("edit")}>
                编辑 MicroBin
              </button>
              <button
                type="button"
                className="service-remove"
                onClick={() => openDialog("remove")}
              >
                删除 MicroBin
              </button>
            </div>
          </div>
        ) : (
          <button type="button" onClick={() => openDialog("edit")}>
            添加 MicroBin
          </button>
        ))}
      {!desktop && <p className="hint">请在桌面应用中配置图床。</p>}
      {desktop && !loaded && !error && <p role="status">正在读取图床设置…</p>}
      {error && (
        <>
          <p className="error" role="alert">
            {error}
          </p>
          <div className="toolbar">
            <button
              type="button"
              onClick={() => {
                setError("");
                setReload((value) => value + 1);
              }}
            >
              重新读取
            </button>
            <button
              type="button"
              className="service-remove"
              onClick={() => openDialog("remove")}
            >
              删除 MicroBin
            </button>
          </div>
        </>
      )}
      {status && (
        <p className="hint" role="status">
          {status}
        </p>
      )}
      {dialog === "edit" && settings && (
        <ServiceDialog
          title={configured ? "编辑 MicroBin" : "添加 MicroBin"}
          locked={busy}
          onDismiss={closeDialog}
        >
          <form onSubmit={save}>
            <fieldset className="service-fields" disabled={busy}>
              <label>
                服务地址
                <input
                  id="microbin-url"
                  name="baseUrl"
                  type="url"
                  required
                  placeholder="https://microbin.example.com"
                  defaultValue={settings.baseUrl}
                />
              </label>
              <label>
                管理员账号（可选）
                <input
                  name="username"
                  autoComplete="off"
                  defaultValue={settings.username}
                />
              </label>
              <label>
                上传密码或管理员密码
                <input
                  id="microbin-password"
                  type="password"
                  autoComplete="new-password"
                  placeholder={
                    settings.hasPassword ? "留空保留原密码" : "按服务要求填写"
                  }
                  aria-describedby={
                    settings.hasPassword ? "microbin-password-hint" : undefined
                  }
                  value={password}
                  onChange={(event) => {
                    setPassword(event.target.value);
                    setClearPassword(false);
                  }}
                />
              </label>
              {settings.hasPassword && (
                <>
                  <span id="microbin-password-hint" className="hint">
                    更改服务地址或账号后，请重新填写密码。
                  </span>
                  {!password && (
                    <label className="setting-row">
                      <span>清除已存密码</span>
                      <input
                        type="checkbox"
                        checked={clearPassword}
                        onChange={(event) =>
                          setClearPassword(event.target.checked)
                        }
                      />
                    </label>
                  )}
                </>
              )}
              <label className="setting-row">
                <span>设为默认图床</span>
                <input
                  name="enabled"
                  type="checkbox"
                  defaultChecked={settings.enabled}
                />
              </label>
              <label className="setting-row">
                <span>上传后自动复制原始链接</span>
                <input
                  name="copyLink"
                  type="checkbox"
                  defaultChecked={settings.copyLink}
                />
              </label>
            </fieldset>
            {dialogError && (
              <p className="error" role="alert">
                {dialogError}
              </p>
            )}
            <div className="dialog-actions">
              <button type="button" disabled={busy} onClick={closeDialog}>
                取消
              </button>
              <button type="submit" className="primary" disabled={busy}>
                {busy ? "正在保存…" : "保存图床设置"}
              </button>
            </div>
          </form>
        </ServiceDialog>
      )}
      {dialog === "remove" && (
        <ServiceDialog
          title="删除 MicroBin 配置"
          locked={busy}
          onDismiss={closeDialog}
        >
          <p>
            删除后将清除本机保存的服务地址和凭据。已经上传的图片仍由 MicroBin
            管理。
          </p>
          {dialogError && (
            <p className="error" role="alert">
              {dialogError}
            </p>
          )}
          <div className="dialog-actions">
            <button type="button" disabled={busy} onClick={closeDialog}>
              取消
            </button>
            <button
              type="button"
              className="service-remove"
              disabled={busy}
              onClick={() => void changeSettings({ action: "remove" })}
            >
              {busy ? "正在删除…" : "确认删除"}
            </button>
          </div>
        </ServiceDialog>
      )}
    </section>
  );
}
