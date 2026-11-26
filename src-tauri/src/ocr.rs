use std::sync::{
    atomic::{AtomicU64, Ordering},
    Arc, Mutex, Weak,
};

use crate::{
    image_window,
    remote_ocr::{self, OcrChoice, OcrSettings},
    CaptureState,
};
use pinora_core::{capture::CapturedImage, composition::MAX_SESSION_BYTES};
use tauri::{
    AppHandle, Emitter, Manager, Monitor, PhysicalPosition, PhysicalSize, WebviewUrl,
    WebviewWindow, WebviewWindowBuilder, WindowEvent,
};
use tauri_plugin_clipboard_manager::ClipboardExt;

const RECOGNITION_BUSY: &str = "上一次文字识别仍在进行，请稍后重试。";
const COPY_BUSY: &str = "正在复制识别文字，请稍后重试。";
const MAX_CLIPBOARD_TEXT_BYTES: usize = 1024 * 1024;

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
    recognizing_remote: bool,
    copy: CopyState,
    close_request: Option<Arc<()>>,
}

impl OcrSession {
    fn check_replaceable(&self) -> Result<(), &'static str> {
        if self.starting || self.recognizing_remote {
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
    native_bytes: AtomicU64,
    remote_bytes: AtomicU64,
}

struct OcrBudget<'a> {
    bytes: &'a AtomicU64,
    remote_window: Option<&'a WebviewWindow>,
}

impl OcrBudget<'_> {
    // The caller holds the capture gate with a current retained-byte count.
    fn reserve(&self, retained: u64, extra: u64) -> Result<(), String> {
        if retained.saturating_add(extra) > MAX_SESSION_BYTES {
            return Err("识别内存不足，请关闭部分贴图或缩小区域。".into());
        }
        self.bytes.fetch_add(extra, Ordering::Release);
        Ok(())
    }
}

impl Drop for OcrBudget<'_> {
    fn drop(&mut self) {
        if let Some(window) = self.remote_window {
            let _ = with_session(window, |session| session.recognizing_remote = false);
        }
        self.bytes.store(0, Ordering::Release);
    }
}

pub(crate) fn reserved_bytes(app: &AppHandle) -> u64 {
    let ocr = app.state::<OcrState>();
    ocr.native_bytes.load(Ordering::Acquire) + ocr.remote_bytes.load(Ordering::Acquire)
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

fn place_on_source_monitor(popup: &WebviewWindow, monitor: &Monitor) -> tauri::Result<()> {
    let area = monitor.work_area();
    let origin = [area.position.x, area.position.y];
    let work = [area.size.width, area.size.height];
    let centered = |outer| {
        let [x, y] = pinora_core::window::centered_in_work_area(origin, work, outer);
        let position = PhysicalPosition::new(x, y);
        if cfg!(target_os = "macos") {
            // AppKit's desktop positions use points even across mixed-DPI displays.
            tauri::Position::Logical(position.to_logical(monitor.scale_factor()))
        } else {
            tauri::Position::Physical(position)
        }
    };
    if !cfg!(target_os = "macos") {
        // Move the hidden window first so Win32 applies the destination DPI.
        let outer = popup.outer_size()?;
        popup.set_position(centered([outer.width, outer.height]))?;
        if popup.scale_factor()? != monitor.scale_factor() {
            return Err(tauri::Error::Io(std::io::Error::other(
                "无法应用来源显示器的缩放比例。",
            )));
        }
    }
    let outer = popup.outer_size()?;
    let inner = popup.inner_size()?;
    let scale = monitor.scale_factor();
    let frame = PhysicalSize::new(
        outer.width.saturating_sub(inner.width),
        outer.height.saturating_sub(inner.height),
    );
    let frame = if cfg!(target_os = "macos") {
        frame
            .to_logical::<f64>(popup.scale_factor()?)
            .to_physical::<u32>(scale)
    } else {
        frame
    };
    let desired = tauri::LogicalSize::new(640.0, 440.0).to_physical::<u32>(scale);
    let size = PhysicalSize::new(
        desired
            .width
            .min(work[0].saturating_sub(frame.width).max(1)),
        desired
            .height
            .min(work[1].saturating_sub(frame.height).max(1)),
    );
    let logical = size.to_logical::<f64>(scale);
    let minimum = tauri::LogicalSize::new(logical.width.min(320.0), logical.height.min(240.0));
    if cfg!(target_os = "macos") {
        // Tao queues AppKit geometry changes. Use points and the predicted final frame.
        popup.set_size(logical)?;
        popup.set_position(centered([
            size.width.saturating_add(frame.width),
            size.height.saturating_add(frame.height),
        ]))?;
    } else {
        popup.set_size(size)?;
        let outer = popup.outer_size()?;
        popup.set_position(centered([outer.width, outer.height]))?;
    }
    popup.set_min_size(Some(minimum))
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
        let monitor = window
            .current_monitor()
            .map_err(|error| error.to_string())?;

        let state = app.state::<OcrState>();
        if state.native_bytes.load(Ordering::Acquire) != 0 {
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
                recognizing_remote: false,
                copy: CopyState::Idle,
                close_request: None,
            })
        };

        let open = || -> Result<(), String> {
            let initial_size = if monitor.is_some() {
                (1.0, 1.0)
            } else {
                (640.0, 440.0)
            };
            let popup =
                WebviewWindowBuilder::new(app, &label, WebviewUrl::App("index.html".into()))
                    .title("Pinora · 识别文字")
                    .inner_size(initial_size.0, initial_size.1)
                    .zoom_hotkeys_enabled(false)
                    .always_on_top(true)
                    .focused(false)
                    .visible(false)
                    .build()
                    .map_err(|error| error.to_string())?;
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
            let (send, receive) = std::sync::mpsc::sync_channel(1);
            let native = popup.clone();
            popup
                .run_on_main_thread(move || {
                    let result = if let Some(monitor) = monitor {
                        place_on_source_monitor(&native, &monitor)
                    } else {
                        native.center().and_then(|()| {
                            native.set_min_size(Some(tauri::LogicalSize::new(320.0, 240.0)))
                        })
                    };
                    let show = move || {
                        let _ = send.send(
                            result
                                .and_then(|()| native.show())
                                .and_then(|()| native.set_focus()),
                        );
                    };
                    // Tao enqueues AppKit geometry changes on this same queue.
                    #[cfg(target_os = "macos")]
                    dispatch2::DispatchQueue::main().exec_async(show);
                    #[cfg(not(target_os = "macos"))]
                    show();
                })
                .map_err(|error| error.to_string())?;
            receive
                .recv()
                .map_err(|error| error.to_string())?
                .map_err(|error| error.to_string())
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
pub async fn ocr_choices(window: WebviewWindow) -> Result<OcrSettings, String> {
    session_for(&window)?;
    tauri::async_runtime::spawn_blocking(move || remote_ocr::choices(&window))
        .await
        .map_err(|_| "无法读取 OCR 配置。".to_owned())?
}

#[tauri::command]
pub async fn recognize_text(
    window: WebviewWindow,
    choice: Option<OcrChoice>,
) -> Result<Option<String>, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let capture = app.state::<CaptureState>();
        let recent = app.state::<crate::recent::RecentState>();
        let ocr = app.state::<OcrState>();
        session_for(&window)?;
        let request = remote_ocr::prepare_request(&window, choice);
        let (budget, image, request) = {
            let gate = recent.replacement_gate(&capture.gate);
            let session = with_session(&window, |session| {
                session.starting = false;
                session.clone()
            })?;
            let _gate = gate?;
            let request = request?;
            let remote = request.is_some();
            let source = source_for(&window, &session)?;
            let image = image_window::image_for(&source)?;
            session.check_image(&image)?;
            pinora_core::ocr::validate_dimensions(image.width, image.height)?;
            if session.recognizing_remote
                || ocr.native_bytes.load(Ordering::Acquire) != 0
                || (remote && ocr.remote_bytes.load(Ordering::Acquire) != 0)
            {
                return Err(RECOGNITION_BUSY.into());
            }
            let retained = image_window::retained_bytes(app)?;
            // Charge the PNG in case the editor replaces it while OCR holds a reference.
            let source = (image.png.capacity() as u64).max(1);
            let cost = if remote {
                source
            } else {
                source
                    + image.png.len() as u64
                    + u64::from(image.width) * u64::from(image.height) * 16
            };
            // An abandoned remote request keeps its own charge until it returns.
            let budget = OcrBudget {
                bytes: if remote {
                    &ocr.remote_bytes
                } else {
                    &ocr.native_bytes
                },
                remote_window: remote.then_some(&window),
            };
            budget.reserve(retained, cost)?;
            if remote {
                with_session(&window, |session| session.recognizing_remote = true)?;
            }
            (budget, image, request)
        };
        let text = if let Some(request) = request {
            request.recognize(
                &window,
                &image,
                |extra| {
                    let _gate = recent.replacement_gate(&capture.gate)?;
                    budget.reserve(image_window::retained_bytes(app)?, extra)
                },
                |wait| {
                    // Wait for short capture operations before looking up consent. After the
                    // lookup, the final check must not wait on another capture operation.
                    let gate = if wait {
                        recent.replacement_gate(&capture.gate)?
                    } else {
                        capture
                            .gate
                            .try_lock()
                            .map_err(|_| "截图或输出正在进行，请重新识别。")?
                    };
                    let session = session_for(&window)?;
                    let source = source_for(&window, &session)?;
                    let current = image_window::image_for(&source)?;
                    session.check_image(&current)?;
                    let sessions = ocr.session.lock().map_err(|_| "识别窗口状态不可用。")?;
                    if !sessions.as_ref().is_some_and(|session| {
                        session.label == window.label()
                            && session.close_request.is_none()
                            && session.copy != CopyState::Closing
                            && session.copy != CopyState::CloseRequested
                    }) {
                        return Err("识别窗口已关闭。".into());
                    }
                    Ok((gate, sessions))
                },
            )?
        } else {
            let result = crate::platform::recognize_text(&image)?;
            result.validate(image.width, image.height)?;
            Some(result.text)
        };
        session_for(&window)?;
        Ok(text)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn copy_text(window: WebviewWindow, text: String) -> Result<(), String> {
    if text.len() > MAX_CLIPBOARD_TEXT_BYTES {
        return Err("文字超过 1 MiB 上限，请缩短内容后重试。".into());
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
        if session.source == "editor" {
            if let Some(generation) = editor_generation(session.image_id.as_deref()) {
                window
                    .state::<OcrState>()
                    .copied_editor
                    .store(generation, Ordering::Release);
            }
        }
        pending.copied = true;
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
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
    fn rejected_upload_reservation_keeps_only_the_source_charge() {
        let reserved = AtomicU64::new(12);
        {
            let budget = OcrBudget {
                bytes: &reserved,
                remote_window: None,
            };
            assert!(budget.reserve(MAX_SESSION_BYTES - 100, 101).is_err());
            assert_eq!(reserved.load(Ordering::Acquire), 12);
            assert!(budget.reserve(MAX_SESSION_BYTES - 100, 100).is_ok());
            assert_eq!(reserved.load(Ordering::Acquire), 112);
        }
        assert_eq!(reserved.load(Ordering::Acquire), 0);
    }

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
            recognizing_remote: false,
            copy: CopyState::Idle,
            close_request: None,
        };
        assert_eq!(session.check_replaceable(), Err(RECOGNITION_BUSY));
        session.starting = false;
        session.recognizing_remote = true;
        assert_eq!(session.check_replaceable(), Err(RECOGNITION_BUSY));
        session.recognizing_remote = false;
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
            recognizing_remote: false,
            copy: CopyState::Idle,
            close_request: None,
        };
        assert!(session.check_image(&original.clone()).is_ok());
        assert!(session.check_image(&snapshot()).is_err());
    }
}
