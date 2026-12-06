use std::{
    sync::{
        atomic::{AtomicU64, Ordering},
        mpsc::{sync_channel, SyncSender},
        Arc, Mutex,
    },
    time::{Duration, Instant},
};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    annotation::validated_png, capture::preview_budget, composition::MAX_SESSION_BYTES,
};
use tauri::{Emitter, Manager, WebviewWindow};

use crate::{image_window, lifecycle, recent, CaptureState};

#[tauri::command]
pub async fn begin_annotations(window: WebviewWindow, image_id: String) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = window.state::<CaptureState>();
        let recent = window.state::<recent::RecentState>();
        let _gate = recent.replacement_gate(&state.gate)?;
        image_window::validate_annotation_window(&window, &image_id)?;
        image_window::require_still_pin(&window)?;
        if lifecycle::is_quitting(window.app_handle())
            || !window.is_visible().map_err(|error| error.to_string())?
        {
            return Err("截图窗口不可用。".into());
        }
        if window.label() == "editor" && !state.annotations_editing.load(Ordering::Acquire) {
            let revision = state
                .revision
                .load(Ordering::Acquire)
                .checked_add(1)
                .ok_or("截图序号已耗尽。")?;
            // shortcut: protect the whole editing session, refine to per-operation dirty tracking if prompts become intrusive.
            state.annotations_editing.store(true, Ordering::Release);
            state.revision.store(revision, Ordering::Release);
        }
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn commit_annotations(
    window: WebviewWindow,
    image_id: String,
    png_base64: String,
    document: pinora_core::annotation::AnnotationDocument,
) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let state = window.state::<CaptureState>();
        let history = app.state::<recent::RecentState>();
        let _gate = history.replacement_gate(&state.gate)?;
        let _transition = history.lock_capture_transition()?;
        if lifecycle::is_quitting(app) {
            return Err("Pinora 正在退出。".into());
        }
        image_window::validate_annotation_window(&window, &image_id)?;
        image_window::require_still_pin(&window)?;
        if !window.is_visible().map_err(|error| error.to_string())? {
            return Err("截图窗口已关闭。".into());
        }
        let original = image_window::annotation_image_for(&window)?;
        document.validate(original.width, original.height)?;
        // Keep the original, the full-resolution editing canvas and IPC copies within the budget.
        let retained = image_window::retained_bytes(app)?
            .checked_add((png_base64.capacity() as u64).saturating_mul(4))
            .and_then(|bytes| bytes.checked_add(document.memory_bytes()))
            .and_then(|bytes| {
                bytes.checked_add(u64::from(original.width) * u64::from(original.height) * 8)
            })
            .filter(|bytes| *bytes <= MAX_SESSION_BYTES)
            .ok_or("标注内存预算不足，请关闭其它贴图后重试。")?;
        let upper = png_base64
            .len()
            .checked_div(4)
            .and_then(|length| length.checked_mul(3))
            .and_then(|length| length.checked_add(3))
            .ok_or("标注内容过大。")?;
        if upper > preview_budget(original.width, original.height, retained)? {
            return Err("标注内容超出内存预算，请关闭其它贴图后重试。".into());
        }
        let mut png = Vec::new();
        png.try_reserve_exact(upper)
            .map_err(|_| "无法分配标注图像内存。")?;
        png.resize(upper, 0);
        let decoded = STANDARD
            .decode_slice(&png_base64, &mut png)
            .map_err(|_| "标注 PNG 编码无效。")?;
        drop(png_base64);
        png.truncate(decoded);
        let edited = Arc::new(validated_png(&original, png, retained)?);
        image_window::replace_annotated_image(&window, edited, document)?;
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

struct Replacement {
    id: u64,
    deadline: Instant,
    image_id: String,
    preview_overhead: u64,
    editor_scroll: bool,
    reply: SyncSender<Result<String, String>>,
}

static REPLACEMENT: Mutex<Option<Replacement>> = Mutex::new(None);
static NEXT_REPLACEMENT: AtomicU64 = AtomicU64::new(1);

pub fn flush_editor_for_replacement(
    editor: &WebviewWindow,
    image_id: String,
    preview_overhead: u64,
    editor_scroll: bool,
) -> Result<(String, u64), String> {
    let id = NEXT_REPLACEMENT.fetch_add(1, Ordering::Relaxed);
    let timeout = Duration::from_secs(30);
    let (reply, result) = sync_channel(1);
    {
        let mut pending = REPLACEMENT.lock().map_err(|_| "截图状态不可用。")?;
        if pending.is_some() {
            return Err("上一张截图仍在处理。".into());
        }
        *pending = Some(Replacement {
            id,
            deadline: Instant::now() + timeout,
            image_id: image_id.clone(),
            preview_overhead,
            editor_scroll,
            reply,
        });
    }
    let response = editor
        .app_handle()
        .emit_to(
            "editor",
            "pinora://replacement-requested",
            (id.to_string(), image_id),
        )
        .map_err(|error| error.to_string())
        .map(|()| result.recv_timeout(timeout));
    let mut pending = REPLACEMENT.lock().map_err(|_| "截图状态不可用。")?;
    if pending.as_ref().is_some_and(|pending| pending.id == id) {
        pending.take();
    }
    let revision = match response {
        Err(error) => Err(error),
        Ok(Ok(reply)) => reply,
        // The worker can win the final hide-and-reply decision while this caller is waking up.
        Ok(Err(_)) => result
            .try_recv()
            .map_err(|_| "等待上一张截图提交标注超时。".to_owned())?,
    }?;
    Ok((revision, id))
}

#[tauri::command]
pub async fn replacement_ready(
    window: WebviewWindow,
    request_id: String,
    image_id: String,
    error: Option<String>,
) -> Result<(), String> {
    if window.label() != "editor" {
        return Err("Screenshot editor required".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let request_id = request_id
            .parse::<u64>()
            .map_err(|_| "Invalid replacement request")?;
        let editor_scroll = {
            let pending = REPLACEMENT.lock().map_err(|_| "截图状态不可用。")?;
            let Some(request) = pending
                .as_ref()
                .filter(|request| request.id == request_id && request.image_id == image_id)
            else {
                return Ok(());
            };
            request.editor_scroll
        };
        let state = window.state::<CaptureState>();
        let history = window.state::<recent::RecentState>();
        let prepared = (|| {
            if let Some(error) = error {
                return Err(error);
            }
            let gate = history.replacement_gate(&state.gate)?;
            if !editor_scroll {
                state.check_editor_scroll_idle()?;
            }
            image_window::validate_annotation_window(&window, &image_id)?;
            if state.saved.load(Ordering::Acquire)
                || !image_window::has_editor_annotations(&window)?
            {
                return Ok((gate, None));
            }
            let revision = state.revision.load(Ordering::Acquire);
            let image = Arc::downgrade(&image_window::image_for(&window)?);
            drop(gate);
            let receipt = recent::wait_for_archive(window.app_handle(), &image)?;
            recent::verify_archived_image(window.app_handle(), &image, &receipt)?;
            let gate = history.replacement_gate(&state.gate)?;
            if !editor_scroll {
                state.check_editor_scroll_idle()?;
            }
            image_window::validate_annotation_window(&window, &image_id)?;
            if state.revision.load(Ordering::Acquire) != revision {
                return Err("当前截图已变化，请重试。".into());
            }
            recent::check_archive(window.app_handle(), &image, &receipt)?;
            Ok((gate, Some(receipt)))
        })();
        // The caller must be able to clear its request while archive I/O is blocked.
        let pending = REPLACEMENT.lock().map_err(|_| "截图状态不可用。")?;
        let Some(request) = pending.as_ref().filter(|request| request.id == request_id) else {
            return Err("上一张截图的替换请求已结束。".into());
        };
        let result = prepared.and_then(|(_gate, receipt)| {
            if Instant::now() >= request.deadline || lifecycle::is_quitting(window.app_handle()) {
                return Err("上一张截图的替换请求已结束。".into());
            }
            if request.preview_overhead > 0
                && image_window::retained_bytes(window.app_handle())?
                    .saturating_add(request.preview_overhead)
                    > MAX_SESSION_BYTES
            {
                return Err("Capture memory budget exceeded".into());
            }
            image_window::suspend_editor(&window, request_id, receipt)?;
            Ok(state.revision.load(Ordering::Acquire).to_string())
        });
        let editor_result = result.as_ref().map(|_| ()).map_err(Clone::clone);
        let _ = request.reply.try_send(result);
        editor_result
    })
    .await
    .map_err(|error| error.to_string())?
}
