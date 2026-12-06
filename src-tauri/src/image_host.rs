use std::sync::atomic::{AtomicU64, Ordering};

use serde::{Deserialize, Serialize};
use tauri::WebviewWindow;

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod client;

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod receipt;

static UPLOAD_BYTES: AtomicU64 = AtomicU64::new(0);

pub(crate) fn reserved_bytes() -> u64 {
    UPLOAD_BYTES.load(Ordering::Acquire)
}

#[derive(Deserialize)]
#[serde(
    tag = "action",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum ImageHostChange {
    Save {
        base_url: String,
        username: String,
        password: Option<String>,
        enabled: bool,
        copy_link: bool,
    },
    Remove,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ImageHostSettings {
    base_url: String,
    username: String,
    has_password: bool,
    enabled: bool,
    copy_link: bool,
}

#[derive(Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct UploadResult {
    url: String,
    copied: bool,
    copy_failed: bool,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum LinkFormat {
    Url,
    Markdown,
}

#[cfg(any(target_os = "windows", target_os = "macos", test))]
impl LinkFormat {
    fn clipboard_text(&self, url: String) -> String {
        match self {
            Self::Url => url,
            Self::Markdown => format!("![截图](<{}>)", url.replace('&', "&amp;")),
        }
    }
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod native {
    use std::sync::{Mutex, TryLockError};

    use tauri::Manager;

    use super::*;
    use crate::{image_window, recent::RecentState, CaptureState};

    static SETTINGS_LOCK: Mutex<()> = Mutex::new(());
    static UPLOAD_LOCK: Mutex<()> = Mutex::new(());
    const CREDENTIAL_ERROR: &str = "无法访问系统凭据，请检查凭据管理器后重试。";

    struct UploadBytes;

    impl Drop for UploadBytes {
        fn drop(&mut self) {
            UPLOAD_BYTES.store(0, Ordering::Release);
        }
    }

    #[derive(Deserialize, Serialize)]
    struct Config {
        base_url: String,
        username: String,
        password: String,
        enabled: bool,
        copy_link: bool,
    }

    impl Default for Config {
        fn default() -> Self {
            Self {
                base_url: String::new(),
                username: String::new(),
                password: String::new(),
                enabled: false,
                copy_link: false,
            }
        }
    }

    impl Config {
        fn settings(self) -> ImageHostSettings {
            ImageHostSettings {
                base_url: self.base_url,
                username: self.username,
                has_password: !self.password.is_empty(),
                enabled: self.enabled,
                copy_link: self.copy_link,
            }
        }
    }

    fn credential() -> Result<keyring::Entry, String> {
        keyring::Entry::new("com.knowsky404.pinora.image-host", "microbin")
            .map_err(|_| CREDENTIAL_ERROR.into())
    }

    fn read(entry: &keyring::Entry) -> Result<Config, String> {
        match entry.get_secret() {
            Ok(bytes) => serde_json::from_slice(&bytes)
                .map_err(|_| "无法读取 MicroBin 配置，请移除后重新添加。".into()),
            Err(keyring::Error::NoEntry) => Ok(Config::default()),
            Err(_) => Err(CREDENTIAL_ERROR.into()),
        }
    }

    pub(super) fn settings(change: Option<ImageHostChange>) -> Result<ImageHostSettings, String> {
        let _lock = SETTINGS_LOCK.lock().map_err(|_| CREDENTIAL_ERROR)?;
        let entry = credential()?;
        match change {
            None => Ok(read(&entry)?.settings()),
            Some(ImageHostChange::Remove) => match entry.delete_credential() {
                Ok(()) | Err(keyring::Error::NoEntry) => Ok(Config::default().settings()),
                Err(_) => Err(CREDENTIAL_ERROR.into()),
            },
            Some(ImageHostChange::Save {
                base_url,
                username,
                password,
                enabled,
                copy_link,
            }) => {
                let base_url = client::base_url(&base_url)?.to_string();
                let username = username.trim().to_owned();
                let password = match password {
                    Some(password) => password,
                    None => {
                        let current = read(&entry)?;
                        if current.base_url == base_url && current.username == username {
                            current.password
                        } else {
                            String::new()
                        }
                    }
                };
                client::validate_auth(&username, &password)?;
                let next = Config {
                    base_url,
                    username,
                    password,
                    enabled,
                    copy_link,
                };
                let bytes = serde_json::to_vec(&next).map_err(|_| CREDENTIAL_ERROR)?;
                if bytes.len() > 2560 {
                    return Err("MicroBin 配置超出系统凭据长度上限。".into());
                }
                entry.set_secret(&bytes).map_err(|_| CREDENTIAL_ERROR)?;
                Ok(next.settings())
            }
        }
    }

    fn check_image(window: &WebviewWindow, image_id: Option<&str>) -> Result<(), String> {
        if crate::lifecycle::is_quitting(window.app_handle()) {
            return Err("Pinora 正在退出。".into());
        }
        if window.label() == "editor" {
            image_window::check_editor_generation(window, image_id)?;
        } else if !window.label().starts_with("pin-") {
            return Err("无效的截图窗口。".into());
        }
        image_window::require_open_pin(window)
    }

    pub(super) fn upload(
        window: &WebviewWindow,
        image_id: Option<&str>,
        timestamp: &str,
    ) -> Result<Option<UploadResult>, String> {
        let upload = UPLOAD_LOCK.try_lock().map_err(|error| match error {
            TryLockError::WouldBlock => "正在上传另一张图片，请稍后重试。",
            TryLockError::Poisoned(_) => "上传状态不可用，请重启 Pinora。",
        })?;
        let config = {
            let _settings = SETTINGS_LOCK.lock().map_err(|_| CREDENTIAL_ERROR)?;
            let config = read(&credential()?)?;
            if !config.enabled {
                return Err("请先在「远程服务 → 图床」设置默认图床。".into());
            }
            config
        };
        let base = client::base_url(&config.base_url)?;
        client::validate_auth(&config.username, &config.password)?;
        let capture = window.state::<CaptureState>();
        let recent = window.state::<RecentState>();
        let (png, reservation) = {
            let _gate = recent.replacement_gate(&capture.gate)?;
            check_image(window, image_id)?;
            image_window::require_still_pin(window)?;
            if window.label().starts_with("pin-") {
                image_window::require_full_pin_view(window)?;
            }
            let image = image_window::image_for(window)?;
            if image.png.len() > client::MAX_PNG_BYTES {
                return Err("图片超过图床上传的 16 MiB 上限。".into());
            }
            let size = image.png.len() as u64;
            if image_window::retained_bytes(window.app_handle())?.saturating_add(size)
                > pinora_core::composition::MAX_SESSION_BYTES
            {
                return Err("上传内存不足，请关闭部分贴图或缩小截图范围。".into());
            }
            UPLOAD_BYTES.store(size, Ordering::Release);
            let reservation = UploadBytes;
            (image.png.to_vec(), reservation)
        };
        let url = client::upload(&base, &config.username, &config.password, png, timestamp)?;
        drop(reservation);
        drop(upload);
        let copied =
            config.copy_link && copy(window, image_id, url.clone(), LinkFormat::Url).is_ok();
        let result = UploadResult {
            url,
            copied,
            copy_failed: config.copy_link && !copied,
        };
        let editor_image_id = image_id.filter(|_| window.label() == "editor");
        if let Err(error) = receipt::open(window, editor_image_id, result.clone()) {
            crate::diagnostics::record(&format!("image_host.receipt.failed error={error}"));
            return Ok(Some(result));
        }
        Ok(None)
    }

    pub(super) fn copy(
        window: &WebviewWindow,
        image_id: Option<&str>,
        url: String,
        format: LinkFormat,
    ) -> Result<(), String> {
        let capture = window.state::<CaptureState>();
        let recent = window.state::<RecentState>();
        let _gate = recent.replacement_gate(&capture.gate)?;
        check_image(window, image_id)?;
        let url = client::copyable_link(&url).ok_or("图片链接无效。")?;
        let editor_image_id = if window.label() == "editor" {
            image_id
        } else {
            None
        };
        crate::output::copy_output_text(
            window.app_handle(),
            editor_image_id,
            &format.clipboard_text(url.into()),
        )
    }
}

#[tauri::command]
pub async fn image_host_settings(
    window: WebviewWindow,
    change: Option<ImageHostChange>,
) -> Result<ImageHostSettings, String> {
    if window.label() != "main" {
        return Err("只能在主窗口更改图床设置。".into());
    }
    #[cfg(any(target_os = "windows", target_os = "macos"))]
    return tauri::async_runtime::spawn_blocking(move || native::settings(change))
        .await
        .map_err(|error| error.to_string())?;
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        let _ = change;
        Err("当前平台不支持图床上传。".into())
    }
}

#[tauri::command]
pub async fn upload_image(
    window: WebviewWindow,
    image_id: Option<String>,
    timestamp: String,
) -> Result<Option<UploadResult>, String> {
    #[cfg(any(target_os = "windows", target_os = "macos"))]
    return tauri::async_runtime::spawn_blocking(move || {
        native::upload(&window, image_id.as_deref(), &timestamp)
    })
    .await
    .map_err(|error| error.to_string())?;
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        let _ = (window, image_id, timestamp);
        Err("当前平台不支持图床上传。".into())
    }
}

#[tauri::command]
pub async fn copy_image_host_link(
    window: WebviewWindow,
    image_id: Option<String>,
    url: Option<String>,
    format: LinkFormat,
) -> Result<(), String> {
    #[cfg(any(target_os = "windows", target_os = "macos"))]
    {
        use tauri::Manager;

        let result = window
            .label()
            .starts_with("upload-result-")
            .then(|| receipt::get(&window))
            .transpose()?;
        return tauri::async_runtime::spawn_blocking(move || {
            if let Some(result) = result {
                return receipt::copy(window.app_handle(), result, format);
            }
            let url = url.ok_or("图片链接无效。")?;
            native::copy(&window, image_id.as_deref(), url, format)
        })
        .await
        .map_err(|error| error.to_string())?;
    }
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        let _ = (window, image_id, url, format);
        Err("当前平台不支持图床上传。".into())
    }
}

#[tauri::command]
pub fn image_host_receipt(window: WebviewWindow) -> Result<UploadResult, String> {
    #[cfg(any(target_os = "windows", target_os = "macos"))]
    return receipt::get(&window).map(|receipt| receipt.result);
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        let _ = window;
        Err("当前平台不支持图床上传。".into())
    }
}

#[tauri::command]
pub async fn close_image_host_receipt(window: WebviewWindow) -> Result<(), String> {
    #[cfg(any(target_os = "windows", target_os = "macos"))]
    {
        receipt::get(&window)?;
        window.destroy().map_err(|error| error.to_string())
    }
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        let _ = window;
        Err("当前平台不支持图床上传。".into())
    }
}

#[cfg(test)]
mod tests {
    use super::LinkFormat;

    #[test]
    fn markdown_handles_parentheses_and_literal_html_entities_in_the_image_url() {
        let url = "https://images.example.test/(demo)&copy;/file/example";
        assert_eq!(LinkFormat::Url.clipboard_text(url.into()), url);
        assert_eq!(
            LinkFormat::Markdown.clipboard_text(url.into()),
            "![截图](<https://images.example.test/(demo)&amp;copy;/file/example>)"
        );
    }
}
