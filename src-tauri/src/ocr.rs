use std::sync::{
    atomic::{AtomicU64, Ordering},
    Arc, Mutex, Weak,
};

use crate::{image_window, CaptureState};
use pinora_core::{capture::CapturedImage, composition::MAX_SESSION_BYTES};
use tauri::{AppHandle, Manager, WebviewUrl, WebviewWindow, WebviewWindowBuilder, WindowEvent};
use tauri_plugin_clipboard_manager::ClipboardExt;

const RECOGNITION_BUSY: &str = "上一次文字识别仍在进行，请稍后重试。";

#[derive(Clone)]
struct OcrSession {
    label: String,
    source: String,
    image_id: Option<String>,
    image: Weak<CapturedImage>,
}

impl OcrSession {
    fn check_image(&self, image: &Arc<CapturedImage>) -> Result<(), String> {
        if std::ptr::eq(self.image.as_ptr(), Arc::as_ptr(image)) {
            Ok(())
        } else {
            Err("原图已更新，请从图片重新打开文字识别。".into())
        }
    }
}

#[derive(Default)]
pub(crate) struct OcrState {
    next: AtomicU64,
    session: Mutex<Option<OcrSession>>,
    copied_editor: AtomicU64,
    reserved_bytes: AtomicU64,
}

struct OcrBudget<'a>(&'a AtomicU64);

impl Drop for OcrBudget<'_> {
    fn drop(&mut self) {
        self.0.store(0, Ordering::Release);
    }
}

pub(crate) fn reserved_bytes(app: &AppHandle) -> u64 {
    app.state::<OcrState>()
        .reserved_bytes
        .load(Ordering::Acquire)
}

fn session_for(window: &WebviewWindow) -> Result<OcrSession, String> {
    window
        .state::<OcrState>()
        .session
        .lock()
        .map_err(|_| "识别窗口状态不可用。")?
        .as_ref()
        .filter(|session| session.label == window.label())
        .cloned()
        .ok_or_else(|| "识别窗口已关闭。".into())
}

fn source_for(window: &WebviewWindow, session: &OcrSession) -> Result<WebviewWindow, String> {
    let source = window
        .app_handle()
        .get_webview_window(&session.source)
        .ok_or("原图已关闭，无法重新识别。")?;
    if session.source == "editor" {
        image_window::check_editor_generation(&source, session.image_id.as_deref())
            .map_err(|_| "原图已关闭或更新，无法重新识别。")?;
    }
    Ok(source)
}

#[tauri::command]
pub async fn open_ocr(window: WebviewWindow, image_id: Option<String>) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        if window.label() != "editor" && !window.label().starts_with("pin-") {
            return Err("Invalid image window".into());
        }
        let app = window.app_handle();
        let capture = app.state::<CaptureState>();
        let recent = app.state::<crate::recent::RecentState>();
        let _guard = recent.replacement_gate(&capture.gate)?;
        if crate::lifecycle::is_quitting(app) {
            return Err("Pinora 正在退出。".into());
        }
        if window.label() == "editor" {
            image_window::check_editor_generation(&window, image_id.as_deref())?;
        }
        let image = image_window::image_for(&window)?;

        let state = app.state::<OcrState>();
        if state.reserved_bytes.load(Ordering::Acquire) != 0 {
            return Err(RECOGNITION_BUSY.into());
        }
        let label = format!("ocr-{}", state.next.fetch_add(1, Ordering::Relaxed));
        let previous = state
            .session
            .lock()
            .map_err(|_| "识别窗口状态不可用。")?
            .replace(OcrSession {
                label: label.clone(),
                source: window.label().to_owned(),
                image_id,
                image: Arc::downgrade(&image),
            });

        let open = || -> tauri::Result<()> {
            let popup =
                WebviewWindowBuilder::new(app, &label, WebviewUrl::App("index.html".into()))
                    .title("Pinora · 识别文字")
                    .inner_size(640.0, 440.0)
                    .min_inner_size(320.0, 240.0)
                    .zoom_hotkeys_enabled(false)
                    .center()
                    .always_on_top(true)
                    .focused(false)
                    .visible(false)
                    .build()?;
            let listener = popup.clone();
            popup.on_window_event(move |event| match event {
                WindowEvent::Focused(focused) => {
                    // A result from an old or hidden capture should lose its z-order priority.
                    let above_source = *focused
                        && session_for(&listener)
                            .and_then(|session| source_for(&listener, &session))
                            .is_ok_and(|source| source.is_visible().unwrap_or(false));
                    let _ = listener.set_always_on_top(above_source);
                }
                WindowEvent::Destroyed => {
                    let state = listener.state::<OcrState>();
                    if let Ok(mut session) = state.session.lock() {
                        if session
                            .as_ref()
                            .is_some_and(|s| s.label == listener.label())
                        {
                            *session = None;
                        }
                    };
                }
                _ => {}
            });
            popup.show().and_then(|()| popup.set_focus())
        };

        if let Err(error) = open() {
            if let Some(popup) = app.get_webview_window(&label) {
                let _ = popup.destroy();
            }
            if let Ok(mut session) = state.session.lock() {
                *session = previous;
            }
            return Err(format!("无法打开文字识别窗口：{error}"));
        }
        if let Some(previous) = previous {
            if let Some(popup) = app.get_webview_window(&previous.label) {
                let _ = popup.destroy();
            }
        }
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recognize_text(window: WebviewWindow) -> Result<String, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let capture = app.state::<CaptureState>();
        let recent = app.state::<crate::recent::RecentState>();
        let ocr = app.state::<OcrState>();
        let (_budget, image) = {
            let _gate = recent.replacement_gate(&capture.gate)?;
            let session = session_for(&window)?;
            let source = source_for(&window, &session)?;
            let image = image_window::image_for(&source)?;
            session.check_image(&image)?;
            pinora_core::ocr::validate_dimensions(image.width, image.height)?;
            if ocr.reserved_bytes.load(Ordering::Acquire) != 0 {
                return Err(RECOGNITION_BUSY.into());
            }
            let retained = image_window::retained_bytes(app)?;
            // Charge the source PNG too in case the editor replaces it before OCR finishes.
            let cost = u64::from(image.width) * u64::from(image.height) * 16
                + image.png.len() as u64
                + image.png.capacity() as u64;
            if retained.saturating_add(cost) > MAX_SESSION_BYTES {
                return Err("识别内存不足，请关闭部分贴图或缩小区域。".into());
            }
            ocr.reserved_bytes.store(cost, Ordering::Release);
            (OcrBudget(&ocr.reserved_bytes), image)
        };
        let result = crate::platform::recognize_text(&image)?;
        result.validate(image.width, image.height)?;
        session_for(&window)?;
        Ok(result.text)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn copy_text(window: WebviewWindow, text: String) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        if text.len() > pinora_core::ocr::MAX_OCR_TEXT_BYTES {
            return Err("文字超出复制限制。".into());
        }
        let capture = window.state::<CaptureState>();
        let _guard = capture
            .gate
            .try_lock()
            .map_err(|_| "正在处理图片，请稍后重试。")?;
        let session = session_for(&window)?;
        let clipboard = window.app_handle().clipboard();
        clipboard
            .write_text(&text)
            .map_err(|error| format!("复制文字失败：{error}"))?;
        if clipboard
            .read_text()
            .map_err(|error| format!("无法确认剪贴板文字：{error}"))?
            != text
        {
            return Err("剪贴板已被其他程序修改，请重试复制文字。".into());
        }
        if session.source == "editor" {
            if let Some(generation) = editor_generation(session.image_id.as_deref()) {
                window
                    .state::<OcrState>()
                    .copied_editor
                    .store(generation, Ordering::Release);
            }
        }
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

fn editor_generation(image_id: Option<&str>) -> Option<u64> {
    image_id?.parse().ok().filter(|&generation| generation != 0)
}

pub(crate) fn editor_copied_text(window: &WebviewWindow, image_id: Option<&str>) -> bool {
    editor_generation(image_id).is_some_and(|generation| {
        window
            .state::<OcrState>()
            .copied_editor
            .load(Ordering::Acquire)
            == generation
    })
}

pub(crate) fn editor_copied_image(window: &WebviewWindow) {
    window
        .state::<OcrState>()
        .copied_editor
        .store(0, Ordering::Release);
}

#[cfg(test)]
mod tests {
    use super::*;
    use pinora_core::capture::CaptureSource;

    #[test]
    fn ocr_retry_requires_the_original_image_even_with_the_same_editor_generation() {
        let snapshot = || {
            Arc::new(CapturedImage {
                source: CaptureSource::Region,
                width: 1,
                height: 1,
                png: vec![1],
            })
        };
        let original = snapshot();
        let session = OcrSession {
            label: "ocr-0".into(),
            source: "editor".into(),
            image_id: Some("1".into()),
            image: Arc::downgrade(&original),
        };
        assert!(session.check_image(&original.clone()).is_ok());
        assert!(session.check_image(&snapshot()).is_err());
    }
}
