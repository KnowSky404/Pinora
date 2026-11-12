use std::sync::{atomic::Ordering, Arc};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    annotation::validated_png, capture::preview_budget, composition::MAX_SESSION_BYTES,
};
use tauri::{Emitter, Manager, WebviewWindow};

use crate::{image_window, lifecycle, recent, CaptureState};

#[tauri::command]
pub async fn begin_annotations(window: WebviewWindow, image_id: String) -> Result<(), String> {
    if window.label() != "editor" {
        return Err("只有截图操作栏可以编辑标注。".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let state = window.state::<CaptureState>();
        let _gate = state
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        image_window::check_editor_generation(&window, Some(&image_id))?;
        if lifecycle::is_quitting(window.app_handle())
            || !window.is_visible().map_err(|error| error.to_string())?
        {
            return Err("截图窗口不可用。".into());
        }
        if !state.annotations_editing.load(Ordering::Acquire) {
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
) -> Result<(), String> {
    if window.label() != "editor" {
        return Err("只有截图操作栏可以提交标注。".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let state = window.state::<CaptureState>();
        let _gate = state
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        let history = app.state::<recent::RecentState>();
        let _transition = history.lock_transition();
        if lifecycle::is_quitting(app) {
            return Err("Pinora 正在退出。".into());
        }
        image_window::check_editor_generation(&window, Some(&image_id))?;
        if !window.is_visible().map_err(|error| error.to_string())? {
            return Err("截图窗口已关闭。".into());
        }
        let original = image_window::image_for(&window)?;
        if recent::original_needs_confirmation(app, &state)? {
            return Err(
                "原截图尚未安全暂存，请先在近期图片重试暂存或保存原图，再提交标注。".into(),
            );
        }
        // Keep the original, the full-resolution editing canvas and IPC copies within the budget.
        let retained = image_window::retained_bytes(app)?
            .checked_add((png_base64.capacity() as u64).saturating_mul(4))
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
        png.truncate(decoded);
        let edited = Arc::new(validated_png(&original, png, retained)?);
        let revision = state
            .revision
            .load(Ordering::Acquire)
            .checked_add(1)
            .ok_or("截图序号已耗尽。")?;
        *state
            .preview
            .lock()
            .map_err(|_| "Preview state unavailable")? = Some(edited.clone());
        state.revision.store(revision, Ordering::Release);
        state.saved.store(false, Ordering::Release);
        recent::captured(app, edited);
        let _ = app.emit_to("main", "pinora://preview-edited", ());
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}
