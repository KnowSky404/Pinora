use crate::{image_window, CaptureState};
use tauri::{Manager, WebviewWindow};
use tauri_plugin_clipboard_manager::ClipboardExt;

#[tauri::command]
pub async fn recognize_text(
    window: WebviewWindow,
    image_id: Option<String>,
) -> Result<pinora_core::ocr::OcrResult, String> {
    tauri::async_runtime::spawn_blocking(move || {
        if window.label() != "editor" && !window.label().starts_with("pin-") {
            return Err("Invalid image window".into());
        }
        let state = window.state::<CaptureState>();
        let recent = window.state::<crate::recent::RecentState>();
        let _guard = recent.replacement_gate(&state.gate)?;
        if window.label() == "editor" {
            image_window::check_editor_generation(&window, image_id.as_deref())?;
        }
        let image = image_window::image_for(&window)?;
        pinora_core::ocr::validate_dimensions(image.width, image.height)?;
        let retained = image_window::retained_bytes(window.app_handle())?;
        let cost = u64::from(image.width) * u64::from(image.height) * 16 + image.png.len() as u64;
        if retained.saturating_add(cost) > pinora_core::composition::MAX_SESSION_BYTES {
            return Err("识别内存不足，请关闭部分贴图或缩小区域。".into());
        }
        let result = crate::platform::recognize_text(&image)?;
        result.validate(image.width, image.height)?;
        Ok(result)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn copy_text(
    window: WebviewWindow,
    text: String,
    image_id: Option<String>,
) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        if window.label() != "editor" && !window.label().starts_with("pin-") {
            return Err("Invalid image window".into());
        }
        if text.len() > pinora_core::ocr::MAX_OCR_TEXT_BYTES {
            return Err("文字超出复制限制。".into());
        }
        let capture = window.state::<CaptureState>();
        let _guard = capture
            .gate
            .try_lock()
            .map_err(|_| "正在处理图片，请稍后重试。")?;
        if window.label() == "editor" {
            image_window::check_editor_generation(&window, image_id.as_deref())?;
        }
        image_window::image_for(&window)?;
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
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}
