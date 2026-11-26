use serde::{Deserialize, Serialize};
use tauri::WebviewWindow;

#[derive(Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct RemoteOcrSettings {
    base_url: String,
    model: String,
}

#[derive(Deserialize)]
#[serde(
    tag = "action",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum RemoteOcrChange {
    Save {
        base_url: String,
        model: String,
        api_key: Option<String>,
    },
    Remove,
}

#[tauri::command]
pub async fn remote_ocr_settings(
    window: WebviewWindow,
    change: Option<RemoteOcrChange>,
) -> Result<Option<RemoteOcrSettings>, String> {
    if window.label() != "main" {
        return Err("请从主窗口配置远程识别。".into());
    }
    tauri::async_runtime::spawn_blocking(move || platform::settings(change))
        .await
        .map_err(|_| "无法访问远程识别配置。".to_owned())?
}

pub(crate) use platform::recognize;

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod client;

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod platform {
    use std::sync::Mutex;

    use pinora_core::capture::CapturedImage;
    use tauri::Manager;
    use tauri_plugin_dialog::{DialogExt, MessageDialogButtons};

    use super::{client, RemoteOcrChange, RemoteOcrSettings, WebviewWindow};
    use serde::{Deserialize, Serialize};

    const STORE_ERROR: &str = "无法访问系统凭据存储，请检查 Windows 凭据管理器或 macOS 钥匙串。";
    const MISSING_CONFIG: &str = "请先在「常规设置」中配置远程 OCR。";
    static SETTINGS_WRITE: Mutex<()> = Mutex::new(());

    #[derive(Deserialize, Serialize)]
    struct Config {
        settings: RemoteOcrSettings,
        api_key: String,
    }

    fn credential() -> Result<keyring::Entry, String> {
        keyring::Entry::new("com.knowsky404.pinora.ocr", "remote")
            .map_err(|_| STORE_ERROR.to_owned())
    }

    fn load(entry: &keyring::Entry) -> Result<Option<Config>, String> {
        match entry.get_secret() {
            Ok(bytes) => serde_json::from_slice(&bytes)
                .map(Some)
                .map_err(|_| "远程 OCR 配置无法读取，请移除后重新配置。".into()),
            Err(keyring::Error::NoEntry) => Ok(None),
            Err(_) => Err(STORE_ERROR.into()),
        }
    }

    pub(super) fn settings(
        change: Option<RemoteOcrChange>,
    ) -> Result<Option<RemoteOcrSettings>, String> {
        let entry = credential()?;
        match change {
            None => Ok(load(&entry)?.map(|config| config.settings)),
            Some(change) => {
                let _guard = SETTINGS_WRITE.lock().map_err(|_| STORE_ERROR)?;
                match change {
                    RemoteOcrChange::Save {
                        base_url,
                        model,
                        api_key,
                    } => {
                        let base = client::base_url(&base_url)?;
                        let base_url = base.as_str().trim_end_matches('/').to_owned();
                        let model = model.trim();
                        if model.is_empty()
                            || model.len() > 128
                            || model
                                .chars()
                                .any(|ch| ch.is_whitespace() || ch.is_control())
                        {
                            return Err("请输入有效的视觉模型名称。".into());
                        }
                        let api_key = match api_key {
                            Some(key) => key.trim().to_owned(),
                            None => {
                                load(&entry)?
                                    .filter(|current| current.settings.base_url == base_url)
                                    .ok_or("首次配置或更改服务地址时，请填写 API 密钥。")?
                                    .api_key
                            }
                        };
                        if api_key.is_empty()
                            || api_key.len() > 512
                            || !api_key.bytes().all(|byte| byte.is_ascii_graphic())
                        {
                            return Err("请输入有效的 API 密钥。".into());
                        }
                        let config = Config {
                            settings: RemoteOcrSettings {
                                base_url,
                                model: model.into(),
                            },
                            api_key,
                        };
                        let bytes = serde_json::to_vec(&config).map_err(|_| STORE_ERROR)?;
                        entry.set_secret(&bytes).map_err(|_| STORE_ERROR)?;
                        Ok(Some(config.settings))
                    }
                    RemoteOcrChange::Remove => match entry.delete_credential() {
                        Ok(()) | Err(keyring::Error::NoEntry) => Ok(None),
                        Err(_) => Err(STORE_ERROR.into()),
                    },
                }
            }
        }
    }

    pub(crate) fn recognize(
        window: &WebviewWindow,
        image: &CapturedImage,
        reserve: impl FnOnce(u64) -> Result<(), String>,
    ) -> Result<Option<String>, String> {
        client::validate_png(&image.png)?;
        let entry = credential()?;
        let config = load(&entry)?.ok_or(MISSING_CONFIG)?;
        let base = client::base_url(&config.settings.base_url)?;
        let allowed = window
            .dialog()
            .message(format!(
                "将当前图片发送到 {}，使用 {} 识别文字。服务提供方会收到图片，且可能产生费用。",
                config.settings.base_url, config.settings.model,
            ))
            .title("远程 OCR")
            .parent(window)
            .buttons(MessageDialogButtons::OkCancelCustom(
                "发送并识别".into(),
                "取消".into(),
            ))
            .blocking_show();
        if !allowed
            || window
                .app_handle()
                .get_webview_window(window.label())
                .is_none()
        {
            return Ok(None);
        }
        reserve(client::upload_working_bytes(&image.png))?;
        {
            let _guard = SETTINGS_WRITE.lock().map_err(|_| STORE_ERROR)?;
            let current = load(&entry)?.ok_or(MISSING_CONFIG)?;
            if current.settings.base_url != config.settings.base_url
                || current.settings.model != config.settings.model
                || current.api_key != config.api_key
            {
                return Err("远程 OCR 配置已更改，请重新确认。".into());
            }
        }
        client::recognize(&base, &config.settings.model, &config.api_key, &image.png).map(Some)
    }
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
mod platform {
    use super::{RemoteOcrChange, RemoteOcrSettings, WebviewWindow};
    use pinora_core::capture::CapturedImage;

    pub(super) fn settings(
        change: Option<RemoteOcrChange>,
    ) -> Result<Option<RemoteOcrSettings>, String> {
        if let Some(RemoteOcrChange::Save {
            base_url,
            model,
            api_key,
        }) = change
        {
            let _ = (base_url, model, api_key);
            return Err("远程 OCR 仅在 Windows 和 macOS 可用。".into());
        }
        Ok(None)
    }

    pub(crate) fn recognize(
        _: &WebviewWindow,
        _: &CapturedImage,
        _: impl FnOnce(u64) -> Result<(), String>,
    ) -> Result<Option<String>, String> {
        Err("远程 OCR 仅在 Windows 和 macOS 可用。".into())
    }
}
