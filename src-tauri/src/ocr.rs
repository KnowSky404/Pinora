use std::sync::{
    atomic::{AtomicU64, Ordering},
    Arc, Mutex, Weak,
};

use crate::{image_window, CaptureState};
use pinora_core::{capture::CapturedImage, composition::MAX_SESSION_BYTES};
use tauri::{
    AppHandle, Emitter, Manager, WebviewUrl, WebviewWindow, WebviewWindowBuilder, WindowEvent,
};
use tauri_plugin_clipboard_manager::ClipboardExt;

const RECOGNITION_BUSY: &str = "上一次文字识别仍在进行，请稍后重试。";
const COPY_BUSY: &str = "正在复制识别文字，请稍后重试。";

#[derive(Clone, Copy, Default, PartialEq, Eq)]
enum CopyState {
    #[default]
    Idle,
    Running,
    CloseRequested,
    Closing,
}

impl CopyState {
    fn begin(&mut self) -> Result<(), &'static str> {
        if *self != Self::Idle {
            return Err(COPY_BUSY);
        }
        *self = Self::Running;
        Ok(())
    }

    fn request_close(&mut self) -> bool {
        if *self == Self::Running {
            *self = Self::CloseRequested;
        }
        *self != Self::Idle
    }

    fn claim_close(&mut self) -> bool {
        if self.request_close() {
            return false;
        }
        *self = Self::Closing;
        true
    }

    fn finish(&mut self, copied: bool) -> bool {
        let close = *self == Self::CloseRequested && copied;
        *self = if close { Self::Closing } else { Self::Idle };
        close
    }
}

#[derive(Clone)]
struct OcrSession {
    label: String,
    source: String,
    image_id: Option<String>,
    image: Weak<CapturedImage>,
    starting: bool,
    copy: CopyState,
    close_request: Option<Arc<()>>,
}

impl OcrSession {
    fn check_replaceable(&self) -> Result<(), &'static str> {
        if self.starting {
            return Err(RECOGNITION_BUSY);
        }
        if self.copy != CopyState::Idle {
            return Err(COPY_BUSY);
        }
        Ok(())
    }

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

fn with_session<T>(
    window: &WebviewWindow,
    action: impl FnOnce(&mut OcrSession) -> T,
) -> Result<T, String> {
    window
        .state::<OcrState>()
        .session
        .lock()
        .map_err(|_| "识别窗口状态不可用。")?
        .as_mut()
        .filter(|session| session.label == window.label())
        .map(action)
        .ok_or_else(|| "识别窗口已关闭。".into())
}

fn session_for(window: &WebviewWindow) -> Result<OcrSession, String> {
    with_session(window, |session| session.clone())
}

struct PendingCopy {
    window: WebviewWindow,
    copied: bool,
}

impl Drop for PendingCopy {
    fn drop(&mut self) {
        let close = with_session(&self.window, |session| session.copy.finish(self.copied));
        if close == Ok(true) {
            if let Err(error) = destroy_ocr(&self.window) {
                crate::diagnostics::record(&format!("ocr.close.failed error={error}"));
            }
        }
    }
}

fn destroy_ocr(window: &WebviewWindow) -> Result<(), String> {
    window.destroy().map_err(|error| {
        let _ = with_session(window, |session| session.copy = CopyState::Idle);
        error.to_string()
    })
}

fn defer_ocr_close(window: &WebviewWindow) -> bool {
    let request = with_session(window, |session| {
        if session.copy.request_close() || session.close_request.is_some() {
            return None;
        }
        let request = Arc::new(());
        session.close_request = Some(request.clone());
        Some(request)
    });
    let Ok(request) = request else {
        return false;
    };
    if let Some(request) = request {
        let _ = window.emit_to(window.label(), "pinora://ocr-close-requested", ());
        let window = window.clone();
        std::thread::spawn(move || {
            std::thread::sleep(std::time::Duration::from_secs(2));
            let close = with_session(&window, |session| {
                if !session
                    .close_request
                    .as_ref()
                    .is_some_and(|active| Arc::ptr_eq(active, &request))
                {
                    return false;
                }
                session.close_request = None;
                session.copy.claim_close()
            });
            if close == Ok(true) {
                let _ = destroy_ocr(&window);
            }
        });
    }
    true
}

#[tauri::command]
pub fn close_ocr(window: WebviewWindow, acknowledge: Option<bool>) -> Result<(), String> {
    let close = with_session(&window, |session| {
        session.close_request = None;
        !acknowledge.unwrap_or(false) && session.copy.claim_close()
    })?;
    if close {
        destroy_ocr(&window)?;
    }
    Ok(())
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
        let previous = {
            let mut session = state.session.lock().map_err(|_| "识别窗口状态不可用。")?;
            if let Some(previous) = session.as_ref() {
                previous.check_replaceable()?;
            }
            session.replace(OcrSession {
                label: label.clone(),
                source: window.label().to_owned(),
                image_id,
                image: Arc::downgrade(&image),
                starting: true,
                copy: CopyState::Idle,
                close_request: None,
            })
        };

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
                WindowEvent::CloseRequested { api, .. } => {
                    if defer_ocr_close(&listener) {
                        api.prevent_close();
                    }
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
            let gate = recent.replacement_gate(&capture.gate);
            let session = with_session(&window, |session| {
                session.starting = false;
                session.clone()
            })?;
            let _gate = gate?;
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
    if text.len() > pinora_core::ocr::MAX_OCR_TEXT_BYTES {
        return Err("文字较长，请在结果框中选中文本并使用系统复制。".into());
    }
    let session = with_session(&window, |session| {
        session.copy.begin()?;
        Ok::<_, &str>(session.clone())
    })??;
    let pending = PendingCopy {
        window,
        copied: false,
    };
    tauri::async_runtime::spawn_blocking(move || {
        let mut pending = pending;
        let window = &pending.window;
        let _clipboard = crate::output::lock_clipboard()?;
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
        mark_editor_copy(window, &session);
        pending.copied = true;
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn note_ocr_browser_copy(window: WebviewWindow) -> Result<(), String> {
    let session = session_for(&window)?;
    tauri::async_runtime::spawn_blocking(move || {
        let _clipboard = crate::output::lock_clipboard()?;
        // The webview handles the copy event. This only records the editor generation.
        mark_editor_copy(&window, &session);
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

fn mark_editor_copy(window: &WebviewWindow, session: &OcrSession) {
    if session.source == "editor" {
        if let Some(generation) = editor_generation(session.image_id.as_deref()) {
            window
                .state::<OcrState>()
                .copied_editor
                .store(generation, Ordering::Release);
        }
    }
}

fn editor_generation(image_id: Option<&str>) -> Option<u64> {
    image_id?.parse().ok().filter(|&generation| generation != 0)
}

pub(crate) fn editor_copied_text(app: &AppHandle, image_id: Option<&str>) -> bool {
    editor_generation(image_id).is_some_and(|generation| {
        app.state::<OcrState>()
            .copied_editor
            .load(Ordering::Acquire)
            == generation
    })
}

pub(crate) fn editor_copied_image(app: &AppHandle) {
    app.state::<OcrState>()
        .copied_editor
        .store(0, Ordering::Release);
}

#[cfg(test)]
mod tests {
    use super::*;
    use pinora_core::capture::CaptureSource;

    #[test]
    fn close_waits_for_an_accepted_copy_and_only_follows_success() {
        let mut copy = CopyState::default();
        assert!(!copy.request_close());
        assert!(copy.begin().is_ok());
        assert!(copy.request_close());
        assert!(copy.request_close());
        assert!(copy.begin().is_err());
        assert!(copy.finish(true));
        assert!(copy.begin().is_err());

        let mut copy = CopyState::default();
        assert!(copy.begin().is_ok());
        assert!(copy.request_close());
        assert!(!copy.finish(false));
        assert!(copy.begin().is_ok());
        assert!(!copy.finish(true));
        assert!(copy.claim_close());
        assert!(copy.begin().is_err());
    }

    #[test]
    fn replacement_waits_for_the_first_recognition_request_and_pending_copy() {
        let mut session = OcrSession {
            label: "ocr-0".into(),
            source: "editor".into(),
            image_id: Some("1".into()),
            image: Weak::new(),
            starting: true,
            copy: CopyState::Idle,
            close_request: None,
        };
        assert_eq!(session.check_replaceable(), Err(RECOGNITION_BUSY));
        session.starting = false;
        assert_eq!(session.check_replaceable(), Ok(()));
        assert_eq!(session.copy.begin(), Ok(()));
        assert_eq!(session.check_replaceable(), Err(COPY_BUSY));
    }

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
            starting: false,
            copy: CopyState::Idle,
            close_request: None,
        };
        assert!(session.check_image(&original.clone()).is_ok());
        assert!(session.check_image(&snapshot()).is_err());
    }
}
