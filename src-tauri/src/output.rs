use std::{io::ErrorKind, sync::atomic::Ordering};

use pinora_core::{
    capture::CapturedImage,
    output::{decode_preview_reserved, output_path, save, suggested_name, OutputFormat},
};
use tauri::{AppHandle, Emitter, Manager, State, WebviewWindow};
use tauri_plugin_clipboard_manager::ClipboardExt;
use tauri_plugin_dialog::{DialogExt, MessageDialogButtons, MessageDialogKind};

use crate::CaptureState;

pub(crate) fn copy_image(app: &AppHandle, image: &CapturedImage) -> Result<(), String> {
    let (rgba, _) = decode_preview_reserved(
        &image.png,
        image.png.capacity(),
        image.width,
        image.height,
        true,
        crate::image_window::retained_bytes(app)?,
    )?;
    let clipboard_image = tauri::image::Image::new_owned(rgba, image.width, image.height);
    app.clipboard()
        .write_image(&clipboard_image)
        .map_err(|error| error.to_string())
}

#[tauri::command]
pub async fn copy_preview(
    app: AppHandle,
    window: WebviewWindow,
    image_id: Option<String>,
    state: State<'_, CaptureState>,
) -> Result<(), String> {
    let gate = state.gate.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let _guard = gate
            .try_lock()
            .map_err(|_| "A capture is already running")?;
        if window.label() == "editor" {
            crate::image_window::check_editor_generation(&window, image_id.as_deref())?;
        }
        let image = crate::image_window::image_for(&window)?;
        copy_image(&app, &image)?;
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn save_preview(
    app: AppHandle,
    window: WebviewWindow,
    format: Option<OutputFormat>,
    timestamp: String,
    image_id: Option<String>,
    state: State<'_, CaptureState>,
) -> Result<bool, String> {
    let gate = state.gate.clone();
    let saved = state.saved.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let recent = window.state::<crate::recent::RecentState>();
        let _guard = recent.replacement_gate(&gate)?;
        if window.label() == "editor" {
            crate::image_window::check_editor_generation(&window, image_id.as_deref())?;
        }
        let image = crate::image_window::image_for(&window)?;
        let format = match format {
            Some(format) => format,
            None => crate::settings::default_format(&app)?,
        };
        let name = suggested_name(&timestamp, format)?;
        let extensions = match format {
            OutputFormat::Png => &["png"][..],
            OutputFormat::Jpeg => &["jpg", "jpeg"][..],
        };
        let Some(chosen) = app
            .dialog()
            .file()
            .set_parent(&window)
            .set_file_name(name)
            .add_filter("Image", extensions)
            .blocking_save_file()
        else {
            return Ok(false);
        };
        let path = chosen.into_path().map_err(|error| error.to_string())?;
        let path = output_path(&path, format).map_err(str::to_owned)?;
        let exists = match std::fs::symlink_metadata(&path) {
            Ok(_) => true,
            Err(error) if error.kind() == ErrorKind::NotFound => false,
            Err(error) => return Err(error.to_string()),
        };
        if exists
            && !app
                .dialog()
                .message(format!("文件已存在，是否替换？\n{}", path.display()))
                .title("确认替换")
                .parent(&window)
                .kind(MessageDialogKind::Warning)
                .buttons(MessageDialogButtons::OkCancel)
                .blocking_show()
        {
            return Ok(false);
        }
        let (rgba, retained) = decode_preview_reserved(
            &image.png,
            image.png.capacity(),
            image.width,
            image.height,
            false,
            crate::image_window::retained_bytes(&app)?,
        )?;
        save(
            &path,
            format,
            &rgba,
            image.width,
            image.height,
            retained,
            exists,
        )?;
        if window.label() == "main" || window.label() == "editor" {
            saved.store(true, Ordering::Release);
            let _ = app.emit_to("main", "pinora://preview-saved", ());
        }
        Ok(true)
    })
    .await
    .map_err(|error| error.to_string())?
}
