use serde::{Deserialize, Serialize};
use tauri::WebviewWindow;

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OcrSettings {
    default_id: Option<u32>,
    profiles: Vec<RemoteProfile>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct RemoteProfile {
    id: u32,
    name: String,
    base_url: String,
    model: String,
    version: Option<String>,
    unreadable: bool,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ProfileInput {
    id: Option<u32>,
    name: String,
    base_url: String,
    model: String,
    api_key: Option<String>,
}

#[derive(Deserialize)]
#[serde(
    tag = "action",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum RemoteOcrChange {
    Save {
        profile: ProfileInput,
    },
    Remove {
        id: u32,
    },
    SetDefault {
        id: Option<u32>,
        base_url: Option<String>,
        model: Option<String>,
        version: Option<String>,
    },
    Test {
        profile: ProfileInput,
    },
    Recover,
}

#[derive(Deserialize)]
#[serde(
    tag = "kind",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum OcrChoice {
    Local,
    Remote {
        id: u32,
        base_url: String,
        model: String,
        version: String,
    },
}

#[tauri::command]
pub async fn remote_ocr_settings(
    window: WebviewWindow,
    change: Option<RemoteOcrChange>,
) -> Result<OcrSettings, String> {
    if window.label() != "main" {
        return Err("请从主窗口配置远程识别。".into());
    }
    tauri::async_runtime::spawn_blocking(move || platform::settings(&window, change))
        .await
        .map_err(|_| "无法访问远程识别配置。".to_owned())?
}

pub(crate) use platform::prepare_request;

pub(crate) fn choices(window: &WebviewWindow) -> Result<OcrSettings, String> {
    platform::settings(window, None)
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod client;

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod store;

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod platform {
    use std::{path::PathBuf, sync::Mutex};

    use pinora_core::capture::CapturedImage;
    use tauri::Manager;
    use tauri_plugin_dialog::{DialogExt, MessageDialogButtons};

    use super::{client, store, OcrChoice, OcrSettings, RemoteOcrChange, WebviewWindow};

    static MODEL_TEST: Mutex<()> = Mutex::new(());

    fn index_path(window: &WebviewWindow) -> Result<PathBuf, String> {
        crate::profile_config_dir(window.app_handle())
            .map(|dir| dir.join("ocr-profiles.json"))
            .map_err(|error| error.to_string())
    }

    pub(super) fn settings(
        window: &WebviewWindow,
        change: Option<RemoteOcrChange>,
    ) -> Result<OcrSettings, String> {
        let path = index_path(window)?;
        match change {
            Some(RemoteOcrChange::Test { profile }) => {
                let _test = MODEL_TEST.try_lock().map_err(|_| "已在测试视觉模型。")?;
                let config = store::test_config(&path, profile)?;
                let base = client::base_url(&config.settings.base_url)?;
                client::test_model(&base, &config.settings.model, &config.api_key)?;
                store::settings(&path, None)
            }
            change => store::settings(&path, change),
        }
    }

    pub(crate) struct RemoteRequest {
        path: PathBuf,
        choice: Option<OcrChoice>,
        id: u32,
        config: store::Config,
    }

    pub(crate) fn prepare_request(
        window: &WebviewWindow,
        choice: Option<OcrChoice>,
    ) -> Result<Option<RemoteRequest>, String> {
        if matches!(choice, Some(OcrChoice::Local)) {
            return Ok(None);
        }
        let path = match index_path(window) {
            Ok(path) => path,
            Err(_) if choice.is_none() => return Ok(None),
            Err(error) => return Err(error),
        };
        Ok(
            store::resolve(&path, choice.as_ref())?.map(|(id, config)| RemoteRequest {
                path,
                choice,
                id,
                config,
            }),
        )
    }

    impl RemoteRequest {
        pub(crate) fn recognize<SourceGuard>(
            self,
            window: &WebviewWindow,
            image: &CapturedImage,
            reserve: impl FnOnce(u64) -> Result<(), String>,
            check_source: impl Fn(bool) -> Result<SourceGuard, String>,
        ) -> Result<Option<String>, String> {
            client::validate_png(&image.png)?;
            let config = self.config;
            let base = client::base_url(&config.settings.base_url)?;
            if self.choice.is_some() {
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
                if !allowed {
                    return Ok(None);
                }
            }
            if window
                .app_handle()
                .get_webview_window(window.label())
                .is_none()
            {
                return Ok(None);
            }
            reserve(client::upload_working_bytes(&image.png))?;
            client::recognize(
                &base,
                &config.settings.model,
                &config.api_key,
                &image.png,
                || {
                    drop(check_source(true)?);
                    let guard = store::authorize_dispatch(
                        &self.path,
                        self.choice.as_ref(),
                        self.id,
                        &config,
                    )?;
                    let source = check_source(false)?;
                    Ok((guard, source))
                },
            )
            .map(Some)
        }
    }
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
mod platform {
    use super::{OcrChoice, OcrSettings, RemoteOcrChange, WebviewWindow};
    use pinora_core::capture::CapturedImage;

    const UNSUPPORTED: &str = "远程 OCR 仅在 Windows 和 macOS 可用。";

    pub(super) fn settings(
        _: &WebviewWindow,
        change: Option<RemoteOcrChange>,
    ) -> Result<OcrSettings, String> {
        match change {
            None => Ok(OcrSettings {
                default_id: None,
                profiles: Vec::new(),
            }),
            Some(RemoteOcrChange::Save { profile } | RemoteOcrChange::Test { profile }) => {
                let super::ProfileInput {
                    id,
                    name,
                    base_url,
                    model,
                    api_key,
                } = profile;
                let _ = (id, name, base_url, model, api_key);
                Err(UNSUPPORTED.into())
            }
            Some(RemoteOcrChange::Remove { id }) => {
                let _ = id;
                Err(UNSUPPORTED.into())
            }
            Some(RemoteOcrChange::SetDefault {
                id,
                base_url,
                model,
                version,
            }) => {
                let _ = (id, base_url, model, version);
                Err(UNSUPPORTED.into())
            }
            Some(RemoteOcrChange::Recover) => Err(UNSUPPORTED.into()),
        }
    }

    pub(crate) struct RemoteRequest;

    pub(crate) fn prepare_request(
        _: &WebviewWindow,
        choice: Option<OcrChoice>,
    ) -> Result<Option<RemoteRequest>, String> {
        match choice {
            Some(OcrChoice::Remote {
                id,
                base_url,
                model,
                version,
            }) => {
                let _ = (id, base_url, model, version);
                Err(UNSUPPORTED.into())
            }
            _ => Ok(None),
        }
    }

    impl RemoteRequest {
        pub(crate) fn recognize<SourceGuard>(
            self,
            _: &WebviewWindow,
            _: &CapturedImage,
            _: impl FnOnce(u64) -> Result<(), String>,
            _: impl Fn(bool) -> Result<SourceGuard, String>,
        ) -> Result<Option<String>, String> {
            Err(UNSUPPORTED.into())
        }
    }
}
