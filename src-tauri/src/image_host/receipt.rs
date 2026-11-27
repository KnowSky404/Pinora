use std::sync::{Mutex, TryLockError};

use tauri::{AppHandle, Manager, WebviewUrl, WebviewWindow, WebviewWindowBuilder, WindowEvent};

use super::{AtomicU64, LinkFormat, Ordering, UploadResult};
use crate::{image_window, recent::RecentState, CaptureState};

static NEXT: AtomicU64 = AtomicU64::new(0);
static RECEIPTS: Mutex<Vec<Receipt>> = Mutex::new(Vec::new());
const CLOSED: &str = "上传结果窗口已关闭。";
const UNAVAILABLE: &str = "上传结果不可用。";

#[derive(Clone)]
pub(super) struct Receipt {
    label: String,
    pub(super) result: UploadResult,
    editor_image_id: Option<String>,
}

pub(super) fn get(window: &WebviewWindow) -> Result<Receipt, String> {
    RECEIPTS
        .lock()
        .map_err(|_| UNAVAILABLE)?
        .iter()
        .find(|receipt| receipt.label == window.label())
        .cloned()
        .ok_or_else(|| CLOSED.into())
}

fn forget(label: &str) {
    if let Ok(mut receipts) = RECEIPTS.lock() {
        receipts.retain(|receipt| receipt.label != label);
    }
}

pub(super) fn open(
    source: &WebviewWindow,
    editor_image_id: Option<&str>,
    result: UploadResult,
) -> Result<(), String> {
    let app = source.app_handle();
    if crate::lifecycle::is_quitting(app) {
        return Err("Pinora 正在退出。".into());
    }
    let monitor = source.current_monitor().ok().flatten();
    let label = format!("upload-result-{}", NEXT.fetch_add(1, Ordering::Relaxed));
    let size = (510.0, 230.0);
    let initial = if monitor.is_some() { (1.0, 1.0) } else { size };
    RECEIPTS.lock().map_err(|_| UNAVAILABLE)?.push(Receipt {
        label: label.clone(),
        result,
        editor_image_id: editor_image_id.map(str::to_owned),
    });
    let opened = (|| -> tauri::Result<()> {
        let popup = WebviewWindowBuilder::new(app, &label, WebviewUrl::App("index.html".into()))
            .title("Pinora · 上传结果")
            .inner_size(initial.0, initial.1)
            .zoom_hotkeys_enabled(false)
            .always_on_top(true)
            .focused(false)
            .visible(false)
            .build()?;
        let destroyed = label.clone();
        popup.on_window_event(move |event| {
            if matches!(event, WindowEvent::Destroyed) {
                forget(&destroyed);
            }
        });
        crate::window::configure_utility_window(&popup, monitor, size, (310.0, 190.0))?;
        let capture = app.state::<CaptureState>();
        let generation = editor_image_id.map(str::to_owned);
        let try_show = || {
            let gate = capture.gate.clone();
            let source = source.clone();
            let generation = generation.clone();
            crate::window::run_utility_task(&popup, move |window| {
                if crate::lifecycle::is_quitting(window.app_handle()) {
                    return Err(std::io::Error::other("Pinora 正在退出。").into());
                }
                let _guard = match gate.try_lock() {
                    Ok(guard) => guard,
                    Err(TryLockError::WouldBlock) => return Ok(false),
                    Err(TryLockError::Poisoned(_)) => {
                        return Err(std::io::Error::other("截图状态不可用。").into());
                    }
                };
                if !source.is_focused().unwrap_or(false)
                    || generation.as_deref().is_some_and(|id| {
                        image_window::check_editor_generation(&source, Some(id)).is_err()
                    })
                {
                    return Err(std::io::Error::other("上传来源已离开前台。").into());
                }
                window.show().and_then(|()| window.set_focus())?;
                Ok(true)
            })
        };
        if !try_show()? {
            // Wait off the native thread. The standard timeout leaves the link in the source UI.
            let recent = app.state::<RecentState>();
            drop(
                recent
                    .replacement_gate(&capture.gate)
                    .map_err(std::io::Error::other)?,
            );
            if !try_show()? {
                return Err(std::io::Error::other("截图或输出正在进行。").into());
            }
        }
        Ok(())
    })();

    if let Err(error) = opened {
        forget(&label);
        if let Some(popup) = app.get_webview_window(&label) {
            let _ = popup.destroy();
        }
        return Err(error.to_string());
    }
    Ok(())
}

pub(super) fn copy(app: &AppHandle, receipt: Receipt, format: LinkFormat) -> Result<(), String> {
    let capture = app.state::<CaptureState>();
    let recent = app.state::<RecentState>();
    let _gate = recent.replacement_gate(&capture.gate)?;
    let editor_image_id = receipt.editor_image_id.as_deref().filter(|image_id| {
        app.get_webview_window("editor").is_some_and(|editor| {
            image_window::check_editor_generation(&editor, Some(image_id)).is_ok()
        })
    });
    crate::output::copy_output_text(
        app,
        editor_image_id,
        &format.clipboard_text(receipt.result.url),
    )
}
