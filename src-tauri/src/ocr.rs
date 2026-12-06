use std::sync::{
    atomic::{AtomicBool, AtomicU64, Ordering},
    Arc, Mutex, MutexGuard,
};

use crate::{
    image_window,
    remote_ocr::{self, OcrChoice, OcrSettings},
    CaptureState,
};
use pinora_core::{capture::CapturedImage, composition::MAX_SESSION_BYTES};
use serde::Deserialize;
use tauri::{
    AppHandle, Emitter, Manager, WebviewUrl, WebviewWindow, WebviewWindowBuilder, WindowEvent,
};

const RECOGNITION_BUSY: &str = "上一次文字识别仍在进行，请稍后重试。";
const COPY_BUSY: &str = "正在复制识别文字，请稍后重试。";
const MAX_CLIPBOARD_TEXT_BYTES: usize = 1024 * 1024;

#[derive(Clone, Copy, Default, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub(crate) enum TextMode {
    #[default]
    Ocr,
    Translation,
    Barcode,
}

impl TextMode {
    fn label(self, id: u64) -> String {
        match self {
            Self::Ocr => format!("ocr-{id}"),
            Self::Translation => format!("ocr-translation-{id}"),
            Self::Barcode => format!("barcode-{id}"),
        }
    }

    fn title(self) -> &'static str {
        match self {
            Self::Ocr => "Pinora · 识别文字",
            Self::Translation => "Pinora · 翻译",
            Self::Barcode => "Pinora · 扫描二维码或条码",
        }
    }

    fn recognition_choice(self, choice: Option<OcrChoice>) -> Result<Option<OcrChoice>, String> {
        match (self, choice) {
            (Self::Translation, Some(OcrChoice::Remote { .. })) => {
                Err("翻译窗口仅使用系统 OCR 读取截图。".into())
            }
            (Self::Translation, _) => Ok(Some(OcrChoice::Local)),
            (Self::Ocr, choice) => Ok(choice),
            (Self::Barcode, _) => Err("请使用本地扫码。".into()),
        }
    }
}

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
    crop_revision: Option<u64>,
    mode: TextMode,
    snapshot: Arc<OcrSnapshot>,
    closed: Arc<AtomicBool>,
    starting: bool,
    recognizing_remote: bool,
    copy: CopyState,
    close_request: Option<Arc<()>>,
}

impl OcrSession {
    fn check_crop_revision(&self, current: Option<u64>) -> Result<(), &'static str> {
        if self.crop_revision != current {
            return Err("原贴图已裁剪，请重新打开识别窗口。");
        }
        Ok(())
    }

    fn check_replaceable(&self) -> Result<(), &'static str> {
        if self.starting || self.recognizing_remote {
            return Err(RECOGNITION_BUSY);
        }
        if self.copy != CopyState::Idle {
            return Err(COPY_BUSY);
        }
        Ok(())
    }

    fn is_closing(&self) -> bool {
        self.closed.load(Ordering::Acquire)
            || self.close_request.is_some()
            || matches!(self.copy, CopyState::Closing | CopyState::CloseRequested)
    }
}

#[derive(Default)]
pub(crate) struct OcrState {
    next: AtomicU64,
    opening: Mutex<()>,
    session: Mutex<Option<OcrSession>>,
    snapshot_bytes: Arc<AtomicU64>,
    native_bytes: AtomicU64,
    remote_bytes: AtomicU64,
}

struct OcrSnapshot {
    image: Arc<CapturedImage>,
    bytes: Arc<AtomicU64>,
}

impl OcrSnapshot {
    // Reserve while the caller holds the capture gate. The source's current
    // image may be replaced while the result window or its worker still owns it.
    fn reserve(
        image: Arc<CapturedImage>,
        bytes: &Arc<AtomicU64>,
        retained: u64,
    ) -> Result<Arc<Self>, String> {
        let extra = image.png.capacity() as u64;
        if retained.saturating_add(extra) > MAX_SESSION_BYTES {
            return Err("识别内存不足，请关闭部分贴图或缩小区域。".into());
        }
        bytes.fetch_add(extra, Ordering::Release);
        Ok(Arc::new(Self {
            image,
            bytes: bytes.clone(),
        }))
    }
}

impl Drop for OcrSnapshot {
    fn drop(&mut self) {
        self.bytes
            .fetch_sub(self.image.png.capacity() as u64, Ordering::Release);
    }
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
    ocr.snapshot_bytes.load(Ordering::Acquire)
        + ocr.native_bytes.load(Ordering::Acquire)
        + ocr.remote_bytes.load(Ordering::Acquire)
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

pub(crate) fn verify_translation_session(window: &WebviewWindow) -> Result<(), String> {
    drop(authorize_translation_dispatch(window)?);
    Ok(())
}

pub(crate) fn authorize_translation_dispatch(
    window: &WebviewWindow,
) -> Result<impl Drop + '_, String> {
    let state = window.state::<OcrState>().inner();
    lock_translation_session(&state.session, window.label())
}

fn lock_translation_session<'a>(
    state: &'a Mutex<Option<OcrSession>>,
    label: &str,
) -> Result<MutexGuard<'a, Option<OcrSession>>, String> {
    let sessions = state.lock().map_err(|_| "识别窗口状态不可用。")?;
    if !sessions.as_ref().is_some_and(|session| {
        session.label == label && session.mode == TextMode::Translation && !session.is_closing()
    }) {
        return Err("翻译窗口不可用。".into());
    }
    // The caller keeps this guard until it hands the request to the HTTP worker.
    Ok(sessions)
}

fn restore_session_after_failed_open(
    active: &mut Option<OcrSession>,
    label: &str,
    previous: Option<OcrSession>,
) {
    if active.as_ref().is_none_or(|session| session.label == label) {
        *active = previous.filter(|session| !session.closed.load(Ordering::Acquire));
    }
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

fn check_source(window: &WebviewWindow, session: &OcrSession) -> Result<(), String> {
    let source = window
        .app_handle()
        .get_webview_window(&session.source)
        .ok_or("原图已关闭，无法重新识别。")?;
    if session.source == "editor" {
        image_window::check_editor_generation(&source, session.image_id.as_deref())
            .map_err(|_| "原图已关闭或更新，无法重新识别。")?;
    }
    let crop_revision =
        image_window::pin_crop_revision(&source).map_err(|_| "原图已关闭，无法重新识别。")?;
    session.check_crop_revision(crop_revision)?;
    image_window::require_still_pin(&source)?;
    image_window::image_for(&source).map_err(|_| "原图已关闭，无法重新识别。")?;
    Ok(())
}

#[tauri::command]
pub(crate) async fn open_ocr(
    window: WebviewWindow,
    image_id: Option<String>,
    mode: Option<TextMode>,
) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        if window.label() != "editor" && !window.label().starts_with("pin-") {
            return Err("Invalid image window".into());
        }
        let app = window.app_handle();
        let capture = app.state::<CaptureState>();
        let recent = app.state::<crate::recent::RecentState>();
        let state = app.state::<OcrState>();
        // Serialize OCR starts separately from all editing and capture operations.
        let _opening = state.opening.try_lock().map_err(|_| RECOGNITION_BUSY)?;
        let mode = mode.unwrap_or_default();
        let id = state
            .next
            .fetch_update(Ordering::Relaxed, Ordering::Relaxed, |id| id.checked_add(1))
            .map_err(|_| "识别窗口序号已耗尽，请重新启动 Pinora。")?;
        let label = mode.label(id);
        let closed = Arc::new(AtomicBool::new(false));
        let previous = {
            let _gate = recent.replacement_gate(&capture.gate)?;
            if crate::lifecycle::is_quitting(app) {
                return Err("Pinora 正在退出。".into());
            }
            if window.label() == "editor" {
                image_window::check_editor_generation(&window, image_id.as_deref())?;
            }
            image_window::require_still_pin(&window)?;
            if state.native_bytes.load(Ordering::Acquire) != 0 {
                return Err(RECOGNITION_BUSY.into());
            }
            let retained = image_window::retained_bytes(app)?;
            let crop_revision = image_window::pin_crop_revision(&window)?;
            let image = image_window::image_for(&window)?;
            let mut session = state.session.lock().map_err(|_| "识别窗口状态不可用。")?;
            if let Some(previous) = session.as_ref() {
                previous.check_replaceable()?;
            }
            let snapshot = match session.as_ref().map(|previous| &previous.snapshot) {
                Some(snapshot) if Arc::ptr_eq(&snapshot.image, &image) => snapshot.clone(),
                _ => OcrSnapshot::reserve(image, &state.snapshot_bytes, retained)?,
            };
            session.replace(OcrSession {
                label: label.clone(),
                source: window.label().to_owned(),
                image_id,
                crop_revision,
                mode,
                snapshot,
                closed: closed.clone(),
                starting: true,
                recognizing_remote: false,
                copy: CopyState::Idle,
                close_request: None,
            })
        };

        let open = || -> Result<(), String> {
            let monitor = window
                .current_monitor()
                .map_err(|error| error.to_string())?;
            let initial_size = if monitor.is_some() {
                (1.0, 1.0)
            } else {
                (640.0, 440.0)
            };
            let popup =
                WebviewWindowBuilder::new(app, &label, WebviewUrl::App("index.html".into()))
                    .title(mode.title())
                    .inner_size(initial_size.0, initial_size.1)
                    .zoom_hotkeys_enabled(false)
                    .always_on_top(true)
                    .focused(false)
                    .visible(false)
                    .build()
                    .map_err(|error| error.to_string())?;
            let listener = popup.clone();
            let closed = closed.clone();
            popup.on_window_event(move |event| match event {
                WindowEvent::CloseRequested { api, .. } => {
                    if defer_ocr_close(&listener) {
                        api.prevent_close();
                    }
                }
                WindowEvent::Destroyed => {
                    closed.store(true, Ordering::Release);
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
            crate::window::configure_utility_window(&popup, monitor, (640.0, 440.0), (320.0, 240.0))
                .and_then(|()| {
                    crate::window::run_utility_task(&popup, |window| {
                        window.show().and_then(|()| window.set_focus())
                    })
                })
                .map_err(|error| error.to_string())
        };

        if let Err(error) = open() {
            if let Some(popup) = app.get_webview_window(&label) {
                let _ = popup.destroy();
            }
            if let Ok(mut session) = state.session.lock() {
                restore_session_after_failed_open(&mut session, &label, previous);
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
    use_default: Option<bool>,
) -> Result<Option<String>, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let capture = app.state::<CaptureState>();
        let recent = app.state::<crate::recent::RecentState>();
        let ocr = app.state::<OcrState>();
        let mode = with_session(&window, |session| session.mode)?;
        let use_default = mode == TextMode::Ocr && use_default.unwrap_or(false);
        let request = mode
            .recognition_choice(choice)
            .and_then(|choice| remote_ocr::prepare_request(&window, choice, use_default));
        let (budget, snapshot, request) = {
            let gate = recent.replacement_gate(&capture.gate);
            let session = with_session(&window, |session| {
                session.starting = false;
                session.clone()
            })?;
            let _gate = gate?;
            let request = request?;
            let remote = request.is_some();
            check_source(&window, &session)?;
            let image = &session.snapshot.image;
            pinora_core::ocr::validate_dimensions(image.width, image.height)?;
            if session.recognizing_remote
                || ocr.native_bytes.load(Ordering::Acquire) != 0
                || (remote && ocr.remote_bytes.load(Ordering::Acquire) != 0)
            {
                return Err(RECOGNITION_BUSY.into());
            }
            let retained = image_window::retained_bytes(app)?;
            // The snapshot already accounts for the original PNG. Reserve the
            // OCR worker separately, including a remote in-flight marker before consent.
            let cost = if remote {
                1
            } else {
                image.png.len() as u64 + u64::from(image.width) * u64::from(image.height) * 16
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
            (budget, session.snapshot, request)
        };
        let image = &snapshot.image;
        let text = if let Some(request) = request {
            request.recognize(
                &window,
                image,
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
                    check_source(&window, &session)?;
                    let sessions = ocr.session.lock().map_err(|_| "识别窗口状态不可用。")?;
                    if !sessions.as_ref().is_some_and(|session| {
                        session.label == window.label() && !session.is_closing()
                    }) {
                        return Err("识别窗口已关闭。".into());
                    }
                    Ok((gate, sessions))
                },
            )?
        } else {
            let result = crate::platform::recognize_text(image)?;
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
        crate::output::copy_output_text(
            window.app_handle(),
            if session.source == "editor" {
                session.image_id.as_deref()
            } else {
                None
            },
            &text,
        )?;
        pending.copied = true;
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn scan_codes(window: WebviewWindow) -> Result<String, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let capture = app.state::<CaptureState>();
        let recent = app.state::<crate::recent::RecentState>();
        let ocr = app.state::<OcrState>();
        let (_budget, snapshot) = {
            let gate = recent.replacement_gate(&capture.gate);
            let session = with_session(&window, |session| {
                if session.mode != TextMode::Barcode || session.is_closing() {
                    return Err("扫码窗口不可用。".to_owned());
                }
                session.starting = false;
                Ok(session.clone())
            })??;
            let _gate = gate?;
            check_source(&window, &session)?;
            if ocr.native_bytes.load(Ordering::Acquire) != 0 {
                return Err(RECOGNITION_BUSY.into());
            }
            let budget = OcrBudget {
                bytes: &ocr.native_bytes,
                remote_window: None,
            };
            budget.reserve(
                image_window::retained_bytes(app)?,
                pinora_core::barcode::working_bytes(&session.snapshot.image)?,
            )?;
            (budget, session.snapshot)
        };
        let text = pinora_core::barcode::scan(&snapshot.image)?;
        if session_for(&window)?.is_closing() {
            return Err("扫码窗口已关闭。".into());
        }
        Ok(text)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[cfg(test)]
mod tests {
    use super::*;
    use pinora_core::capture::CaptureSource;

    fn image() -> Arc<CapturedImage> {
        Arc::new(CapturedImage {
            source: CaptureSource::Region,
            width: 1,
            height: 1,
            png: vec![1],
        })
    }

    fn session(label: &str, starting: bool) -> OcrSession {
        OcrSession {
            label: label.into(),
            source: "editor".into(),
            image_id: Some("1".into()),
            crop_revision: None,
            mode: TextMode::Ocr,
            snapshot: OcrSnapshot::reserve(image(), &Arc::default(), 0).unwrap(),
            closed: Arc::default(),
            starting,
            recognizing_remote: false,
            copy: CopyState::Idle,
            close_request: None,
        }
    }

    #[test]
    fn recognition_requires_the_snapshotted_pin_crop_revision() {
        let mut source = session("ocr-0", false);
        assert!(source.check_crop_revision(None).is_ok());
        source.crop_revision = Some(0);
        assert!(source.check_crop_revision(Some(0)).is_ok());
        assert!(source.check_crop_revision(Some(1)).is_err());
        assert!(source.check_crop_revision(None).is_err());
        source.crop_revision = Some(1);
        assert!(source.check_crop_revision(Some(1)).is_ok());
    }

    #[test]
    fn rejected_upload_reservation_keeps_the_existing_charge() {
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
        let mut session = session("ocr-0", true);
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
    fn snapshot_accounts_for_the_original_image_until_the_last_worker_releases_it() {
        let retained = Arc::new(AtomicU64::new(0));
        assert!(OcrSnapshot::reserve(image(), &retained, MAX_SESSION_BYTES).is_err());
        assert_eq!(retained.load(Ordering::Acquire), 0);

        let original = image();
        let original_ref = Arc::downgrade(&original);
        let snapshot = OcrSnapshot::reserve(original, &retained, MAX_SESSION_BYTES - 1).unwrap();
        let job = snapshot.clone();
        assert_eq!(retained.load(Ordering::Acquire), 1);
        drop(snapshot);
        assert_eq!(job.image.png, [1]);
        assert!(original_ref.upgrade().is_some());
        assert_eq!(retained.load(Ordering::Acquire), 1);
        drop(job);
        assert_eq!(retained.load(Ordering::Acquire), 0);
        assert!(original_ref.upgrade().is_none());
    }

    #[test]
    fn failed_open_does_not_revive_a_closed_window_or_replace_a_newer_session() {
        let previous = session("ocr-0", false);
        let mut active = Some(session("ocr-translation-1", true));
        restore_session_after_failed_open(&mut active, "ocr-translation-1", Some(previous));
        assert_eq!(active.as_ref().unwrap().label, "ocr-0");

        let closed = active.take().unwrap();
        closed.closed.store(true, Ordering::Release);
        restore_session_after_failed_open(&mut active, "ocr-translation-1", Some(closed));
        assert!(active.is_none());

        let mut active = Some(session("ocr-2", false));
        restore_session_after_failed_open(
            &mut active,
            "ocr-translation-1",
            Some(session("ocr-0", false)),
        );
        assert_eq!(active.as_ref().unwrap().label, "ocr-2");
    }

    #[test]
    fn translation_recognizes_locally_and_rejects_remote_ocr_choices() {
        let remote = || OcrChoice::Remote {
            id: 1,
            base_url: "https://example.com".into(),
            model: "example".into(),
            version: "1".into(),
        };
        assert!(matches!(
            TextMode::Translation.recognition_choice(None),
            Ok(Some(OcrChoice::Local))
        ));
        assert!(TextMode::Translation
            .recognition_choice(Some(remote()))
            .is_err());
        assert!(matches!(TextMode::Ocr.recognition_choice(None), Ok(None)));
        assert!(matches!(
            TextMode::Ocr.recognition_choice(Some(remote())),
            Ok(Some(OcrChoice::Remote { .. }))
        ));
    }

    #[test]
    fn translation_dispatch_keeps_the_matching_session_locked_until_handoff() {
        let mut active = session("ocr-translation-0", false);
        active.mode = TextMode::Translation;
        let state = Mutex::new(Some(active));
        assert!(lock_translation_session(&state, "ocr-translation-1").is_err());
        let dispatch = lock_translation_session(&state, "ocr-translation-0").unwrap();
        assert!(matches!(
            state.try_lock(),
            Err(std::sync::TryLockError::WouldBlock)
        ));
        drop(dispatch);

        let mut guard = state.try_lock().unwrap();
        assert!(guard.as_mut().unwrap().copy.claim_close());
        drop(guard);
        assert!(lock_translation_session(&state, "ocr-translation-0").is_err());
        *state.lock().unwrap() = Some(session("ocr-translation-0", false));
        assert!(lock_translation_session(&state, "ocr-translation-0").is_err());
    }
}
