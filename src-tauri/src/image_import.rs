use std::{
    path::{Path, PathBuf},
    sync::Arc,
};

use pinora_core::{
    capture::{CaptureSource, CapturedImage},
    image_import::{import_image_file, IMAGE_FILE_EXTENSIONS},
    output::encode_preview_png,
};
use tauri::{AppHandle, Emitter, Manager, WebviewWindow};
use tauri_plugin_dialog::DialogExt;

use crate::{image_window, lifecycle, CaptureState};

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod clipboard_fallback;
#[cfg(any(target_os = "windows", target_os = "macos"))]
mod text_pin;

pub(crate) enum ClipboardSource {
    Image,
    ColorCard([u8; 3]),
    PlainText(Arc<str>),
}

impl ClipboardSource {
    pub(crate) fn color_card(&self) -> Option<[u8; 3]> {
        match self {
            Self::ColorCard(rgb) => Some(*rgb),
            _ => None,
        }
    }

    pub(crate) fn retained_text_bytes(&self) -> u64 {
        match self {
            Self::PlainText(text) => source_text_memory(text),
            _ => 0,
        }
    }
}

fn source_text_memory(text: &str) -> u64 {
    // The string bytes and reference counts share an Arc allocation.
    text.len() as u64 + std::mem::size_of::<[usize; 2]>() as u64
}

pub(crate) struct ClipboardImage {
    pub(crate) image: CapturedImage,
    pub(crate) source: ClipboardSource,
}

impl From<CapturedImage> for ClipboardImage {
    fn from(image: CapturedImage) -> Self {
        Self {
            image,
            source: ClipboardSource::Image,
        }
    }
}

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
pub(crate) fn clipboard_image(_: &AppHandle, retained: u64) -> Result<ClipboardImage, String> {
    use clipboard_fallback::ClipboardFallback;

    const UNSUPPORTED: &str = "剪贴板中没有可贴图的位图、图片文件、色值或纯文本。";

    enum Input {
        Bitmap(arboard::ImageData<'static>),
        Fallback(Option<ClipboardFallback>),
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
            Err(error) if unavailable(&error) => Input::Fallback(clipboard_fallback::read()?),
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
        )
        .map(ClipboardImage::from),
        Input::Fallback(Some(ClipboardFallback::File(path))) => {
            if !clipboard_image_path(&path) {
                return Err("请复制一个 PNG、JPEG 或 BMP 图片文件，或使用打开图片贴图。".into());
            }
            import_image_file(&path, retained).map(ClipboardImage::from)
        }
        Input::Fallback(Some(ClipboardFallback::Text(text))) => clipboard_text(text, retained),
        Input::Fallback(None) => Err(UNSUPPORTED.into()),
    }
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn clipboard_text(text: String, retained: u64) -> Result<ClipboardImage, String> {
    use pinora_core::image_import::import_color_card;

    let normalized_rgb = text
        .trim()
        .split_at_checked(4)
        .filter(|(prefix, _)| *prefix != "rgb(" && prefix.eq_ignore_ascii_case("rgb("))
        .map(|(_, rest)| format!("rgb({rest}"));
    if let Some((rgb, image)) =
        import_color_card(normalized_rgb.as_deref().unwrap_or(&text), retained)?
    {
        return Ok(ClipboardImage {
            image,
            source: ClipboardSource::ColorCard(rgb),
        });
    }
    drop(normalized_rgb);
    let text = Arc::<str>::from(text);
    let image = text_pin::render(&text, retained.saturating_add(source_text_memory(&text)))?;
    Ok(ClipboardImage {
        image,
        source: ClipboardSource::PlainText(text),
    })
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
pub(crate) fn clipboard_image(app: &AppHandle, retained: u64) -> Result<ClipboardImage, String> {
    use tauri_plugin_clipboard_manager::ClipboardExt;

    let image = {
        let _guard = crate::output::lock_clipboard()?;
        app.clipboard()
            .read_image()
            .map_err(|error| format!("剪贴板中没有可读取的图片：{error}"))?
    };
    bitmap(image.rgba(), image.width(), image.height(), retained).map(ClipboardImage::from)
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

#[cfg(all(test, any(target_os = "windows", target_os = "macos")))]
mod tests {
    use super::*;

    #[test]
    fn only_rendered_plain_text_keeps_the_exact_original_clipboard_text() {
        let original = " \r\n Original text 中文 😀\r\n  ";
        let clipboard = clipboard_text(original.to_owned(), 0).unwrap();
        assert!(matches!(clipboard.source, ClipboardSource::PlainText(text) if &*text == original));

        let clipboard = clipboard_text(" \t RGB(18, 52, 86) \r\n".to_owned(), 0).unwrap();
        assert_eq!(clipboard.source.color_card(), Some([18, 52, 86]));
        assert_eq!(clipboard.source.retained_text_bytes(), 0);

        let clipboard = ClipboardImage::from(bitmap(&[1, 2, 3, 255], 1, 1, 0).unwrap());
        assert!(matches!(clipboard.source, ClipboardSource::Image));
        assert_eq!(clipboard.source.retained_text_bytes(), 0);
    }
}
