use std::path::{Path, PathBuf};

use pinora_core::{
    capture::{CaptureSource, CapturedImage},
    image_import::{import_image_file, IMAGE_FILE_EXTENSIONS},
    output::encode_preview_png,
};
use tauri::{AppHandle, Emitter, Manager, WebviewWindow};
use tauri_plugin_dialog::DialogExt;

use crate::{image_window, lifecycle, CaptureState};

#[tauri::command]
pub async fn pin_image_file(window: WebviewWindow) -> Result<(), String> {
    if window.label() != "main" {
        return Err("请从 Pinora 主窗口打开图片文件。".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let Some(selected) = app
            .dialog()
            .file()
            .set_parent(&window)
            .add_filter("图片", IMAGE_FILE_EXTENSIONS)
            .blocking_pick_file()
        else {
            return Ok(());
        };
        let path = selected.into_path().map_err(|error| error.to_string())?;
        pin_file(app, &path)
    })
    .await
    .map_err(|error| error.to_string())?
}

fn pin_file(app: &AppHandle, path: &Path) -> Result<(), String> {
    let capture = app.state::<CaptureState>();
    let _guard = capture
        .gate
        .try_lock()
        .map_err(|_| "截图或输出正在进行。")?;
    capture.check_editor_scroll_idle()?;
    if lifecycle::is_quitting(app) {
        return Err("Pinora 正在退出。".into());
    }
    let image = import_image_file(path, image_window::retained_bytes(app)?)?;
    image_window::pin_imported(app, image)
}

pub fn pin_dropped_files(app: &AppHandle, paths: Vec<PathBuf>) {
    let app = app.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let result = match paths.as_slice() {
            [path] => pin_file(&app, path),
            _ => Err("请一次拖入一个图片文件。".into()),
        };
        if let Err(error) = result {
            let _ = app.emit_to("main", "pinora://window-error", error);
        }
    });
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
pub fn clipboard_image(_: &AppHandle, retained: u64) -> Result<CapturedImage, String> {
    use pinora_core::image_import::import_color_text;

    enum Input {
        Bitmap(arboard::ImageData<'static>),
        File(PathBuf),
        Text(String),
    }
    let input = {
        let _guard = crate::output::lock_clipboard()?;
        let mut clipboard = arboard::Clipboard::new().map_err(|_| "无法读取系统剪贴板。")?;
        let unavailable = |error: &arboard::Error| {
            matches!(
                error,
                arboard::Error::ContentNotAvailable | arboard::Error::ConversionFailure
            )
        };
        match clipboard.get_image() {
            Ok(image) => Input::Bitmap(image),
            Err(error) if unavailable(&error) => match clipboard.get().file_list() {
                Ok(paths) if !paths.is_empty() => {
                    let [path] = paths.as_slice() else {
                        return Err("每次可从剪贴板导入一个图片文件。".into());
                    };
                    if !clipboard_image_path(path) {
                        return Err(
                            "请复制一个 PNG、JPEG 或 BMP 图片文件，或使用打开图片贴图。".into()
                        );
                    }
                    Input::File(path.clone())
                }
                Err(error) if !unavailable(&error) => {
                    return Err("无法读取系统剪贴板，请重试。".into())
                }
                _ => match clipboard.get_text() {
                    Ok(text) => Input::Text(text),
                    Err(error) if unavailable(&error) => Input::Text(String::new()),
                    Err(_) => return Err("无法读取系统剪贴板，请重试。".into()),
                },
            },
            Err(_) => return Err("无法读取系统剪贴板，请重试。".into()),
        }
    };
    match input {
        Input::Bitmap(image) => bitmap(
            &image.bytes,
            image
                .width
                .try_into()
                .map_err(|_| "无效的剪贴板图片尺寸。")?,
            image
                .height
                .try_into()
                .map_err(|_| "无效的剪贴板图片尺寸。")?,
            retained,
        ),
        Input::File(path) => import_image_file(&path, retained),
        Input::Text(text) => import_color_text(&text, retained)?
            .ok_or_else(|| "剪贴板中没有可贴图的位图、图片文件或 HEX/RGB 色值。".into()),
    }
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn clipboard_image_path(path: &Path) -> bool {
    if !path.is_absolute() {
        return false;
    }
    #[cfg(target_os = "windows")]
    {
        use std::path::{Component, Prefix};
        if !matches!(
            path.components().next(),
            Some(Component::Prefix(prefix)) if matches!(prefix.kind(), Prefix::Disk(_) | Prefix::VerbatimDisk(_))
        ) {
            return false;
        }
    }
    path.extension()
        .and_then(|extension| extension.to_str())
        .is_some_and(|extension| {
            IMAGE_FILE_EXTENSIONS
                .iter()
                .any(|format| extension.eq_ignore_ascii_case(format))
        })
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn clipboard_image(app: &AppHandle, retained: u64) -> Result<CapturedImage, String> {
    use tauri_plugin_clipboard_manager::ClipboardExt;

    let image = {
        let _guard = crate::output::lock_clipboard()?;
        app.clipboard()
            .read_image()
            .map_err(|error| format!("剪贴板中没有可读取的图片：{error}"))?
    };
    bitmap(image.rgba(), image.width(), image.height(), retained)
}

fn bitmap(bytes: &[u8], width: u32, height: u32, retained: u64) -> Result<CapturedImage, String> {
    let png = encode_preview_png(bytes, width, height, retained)?;
    Ok(CapturedImage {
        source: CaptureSource::Desktop,
        width,
        height,
        png,
    })
}
