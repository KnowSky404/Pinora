use serde::{Deserialize, Serialize};
use tauri::WebviewWindow;

const DEFAULT_PROVIDER_REQUIRED: &str = "请重新选择默认远程服务。";

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OcrSettings {
    default_id: Option<u32>,
    translation_default_id: Option<u32>,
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
    translation_enabled: bool,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ProfileInput {
    id: Option<u32>,
    name: String,
    base_url: String,
    model: String,
    api_key: Option<String>,
    translation_enabled: Option<bool>,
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
    SetTranslationDefault {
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

pub(crate) use platform::{prepare_request, prepare_translation_request};

pub(crate) fn choices(window: &WebviewWindow) -> Result<OcrSettings, String> {
    platform::settings(window, None)
}

pub(crate) fn translation_choices(window: &WebviewWindow) -> Result<OcrSettings, String> {
    let mut settings = choices(window)?;
    settings
        .profiles
        .retain(|profile| profile.translation_enabled && !profile.unreadable);
    let selected = settings
        .translation_default_id
        .filter(|id| settings.profiles.iter().any(|profile| profile.id == *id));
    settings.default_id = selected;
    settings.translation_default_id = selected;
    Ok(settings)
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod client;

#[cfg(any(target_os = "windows", target_os = "macos"))]
pub(crate) use client::translate_local;

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub(crate) fn translate_local<Guard>(
    _: u16,
    _: &str,
    _: &str,
    _: &str,
    _: impl FnOnce() -> Result<Guard, String>,
) -> Result<String, String> {
    Err("本机模型服务仅在 Windows 和 macOS 可用。".into())
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod store;

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod platform {
    use std::{path::PathBuf, sync::Mutex};

    use pinora_core::capture::CapturedImage;
    use tauri::Manager;
    use tauri_plugin_dialog::{DialogExt, MessageDialogButtons};

    use super::{
        client, store, OcrChoice, OcrSettings, RemoteOcrChange, WebviewWindow,
        DEFAULT_PROVIDER_REQUIRED,
    };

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
        if let Some(RemoteOcrChange::SetTranslationDefault {
            id: Some(id),
            base_url: Some(base_url),
            model: Some(model),
            version: Some(version),
        }) = &change
        {
            let choice = OcrChoice::Remote {
                id: *id,
                base_url: base_url.clone(),
                model: model.clone(),
                version: version.clone(),
            };
            let config = store::resolve(&path, &choice, store::Purpose::Translation, false)?;
            let accepted = window
                .dialog()
                .message(format!(
                    "以后打开翻译结果窗时，识别出的原文和目标语言会自动发送到 {}，使用 {} 翻译。服务商会收到文字且可能产生费用。是否设为默认？",
                    config.settings.base_url, config.settings.model,
                ))
                .title("设置默认远程翻译")
                .parent(window)
                .buttons(MessageDialogButtons::OkCancelCustom(
                    "设为默认".into(),
                    "取消".into(),
                ))
                .blocking_show();
            if !accepted {
                return Err("已取消设置远程翻译默认项。".into());
            }
        }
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
        choice: OcrChoice,
        use_default: bool,
        config: store::Config,
    }

    pub(crate) fn prepare_request(
        window: &WebviewWindow,
        choice: Option<OcrChoice>,
        use_default: bool,
    ) -> Result<Option<RemoteRequest>, String> {
        prepare(window, choice, store::Purpose::Ocr, use_default)
    }

    pub(crate) fn prepare_translation_request(
        window: &WebviewWindow,
        choice: Option<OcrChoice>,
        use_default: bool,
    ) -> Result<Option<RemoteRequest>, String> {
        prepare(window, choice, store::Purpose::Translation, use_default)
    }

    fn prepare(
        window: &WebviewWindow,
        choice: Option<OcrChoice>,
        purpose: store::Purpose,
        use_default: bool,
    ) -> Result<Option<RemoteRequest>, String> {
        let Some(choice @ OcrChoice::Remote { .. }) = choice else {
            if use_default {
                return Err(DEFAULT_PROVIDER_REQUIRED.into());
            }
            return Ok(None);
        };
        let path = index_path(window)?;
        let config = store::resolve(&path, &choice, purpose, use_default)?;
        Ok(Some(RemoteRequest {
            path,
            choice,
            use_default,
            config,
        }))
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
            if !self.use_default {
                let allowed = window
                    .dialog()
                    .message(format!(
                        "将打开结果窗口时的图片发送到 {}，使用 {} 识别文字。服务提供方会收到图片，且可能产生费用。",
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
                        &self.choice,
                        &config,
                        store::Purpose::Ocr,
                        self.use_default,
                    )?;
                    let source = check_source(false)?;
                    Ok((guard, source))
                },
            )
            .map(Some)
        }

        pub(crate) fn translate<Guard>(
            self,
            window: &WebviewWindow,
            text: &str,
            target: &str,
            check: impl Fn() -> Result<(), String>,
            authorize: impl Fn() -> Result<Guard, String>,
        ) -> Result<Option<String>, String> {
            check()?;
            let config = self.config;
            let base = client::base_url(&config.settings.base_url)?;
            if !self.use_default {
                let allowed = window
                    .dialog()
                    .message(format!(
                        "将当前文字发送到 {}，使用 {} 翻译。服务提供方会收到文字，且可能产生费用。",
                        config.settings.base_url, config.settings.model,
                    ))
                    .title("远程翻译")
                    .parent(window)
                    .buttons(MessageDialogButtons::OkCancelCustom(
                        "发送并翻译".into(),
                        "取消".into(),
                    ))
                    .blocking_show();
                if !allowed {
                    return Ok(None);
                }
            }
            let translated = client::translate(
                &base,
                &config.settings.model,
                &config.api_key,
                text,
                target,
                || {
                    check()?;
                    let guard = store::authorize_dispatch(
                        &self.path,
                        &self.choice,
                        &config,
                        store::Purpose::Translation,
                        self.use_default,
                    )?;
                    let session = authorize()?;
                    Ok((guard, session))
                },
            )?;
            check()?;
            Ok(Some(translated))
        }
    }
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
mod platform {
    use super::{
        OcrChoice, OcrSettings, RemoteOcrChange, WebviewWindow, DEFAULT_PROVIDER_REQUIRED,
    };
    use pinora_core::capture::CapturedImage;

    const UNSUPPORTED: &str = "远程 OCR 仅在 Windows 和 macOS 可用。";

    pub(super) fn settings(
        _: &WebviewWindow,
        change: Option<RemoteOcrChange>,
    ) -> Result<OcrSettings, String> {
        match change {
            None => Ok(OcrSettings {
                default_id: None,
                translation_default_id: None,
                profiles: Vec::new(),
            }),
            Some(RemoteOcrChange::Save { profile } | RemoteOcrChange::Test { profile }) => {
                let super::ProfileInput {
                    id,
                    name,
                    base_url,
                    model,
                    api_key,
                    translation_enabled,
                } = profile;
                let _ = (id, name, base_url, model, api_key, translation_enabled);
                Err(UNSUPPORTED.into())
            }
            Some(RemoteOcrChange::Remove { id }) => {
                let _ = id;
                Err(UNSUPPORTED.into())
            }
            Some(
                RemoteOcrChange::SetDefault {
                    id,
                    base_url,
                    model,
                    version,
                }
                | RemoteOcrChange::SetTranslationDefault {
                    id,
                    base_url,
                    model,
                    version,
                },
            ) => {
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
        use_default: bool,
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
            _ if use_default => Err(DEFAULT_PROVIDER_REQUIRED.into()),
            _ => Ok(None),
        }
    }

    pub(crate) fn prepare_translation_request(
        window: &WebviewWindow,
        choice: Option<OcrChoice>,
        use_default: bool,
    ) -> Result<Option<RemoteRequest>, String> {
        prepare_request(window, choice, use_default)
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

        pub(crate) fn translate<Guard>(
            self,
            _: &WebviewWindow,
            _: &str,
            _: &str,
            _: impl Fn() -> Result<(), String>,
            _: impl Fn() -> Result<Guard, String>,
        ) -> Result<Option<String>, String> {
            Err("远程翻译仅在 Windows 和 macOS 可用。".into())
        }
    }
}
