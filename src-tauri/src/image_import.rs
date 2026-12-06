use std::{
    num::NonZeroU64,
    path::{Path, PathBuf},
    sync::Arc,
};

use pinora_core::{
    capture::{CaptureSource, CapturedImage},
    image_import::{
        import_image_file_with_animation, GifAnimation, ImportedImage, IMAGE_FILE_EXTENSIONS,
    },
    output::encode_preview_png,
};
use tauri::{AppHandle, Emitter, Manager, WebviewWindow};
use tauri_plugin_dialog::DialogExt;

use crate::{image_window, lifecycle, CaptureState};

pub(crate) const NO_CLIPBOARD_PIN: &str = "剪贴板中没有可贴图的位图、GIF、图片文件、色值或纯文本。";

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod clipboard_fallback;
#[cfg(any(target_os = "windows", target_os = "macos"))]
mod text_pin;

pub(crate) enum ClipboardSource {
    Image,
    ColorCard([u8; 3]),
    PlainText(Arc<str>),
    AnimatedGif(Arc<GifAnimation>),
}

impl ClipboardSource {
    pub(crate) fn color_card(&self) -> Option<[u8; 3]> {
        match self {
            Self::ColorCard(rgb) => Some(*rgb),
            _ => None,
        }
    }

    pub(crate) fn retained_source_bytes(&self) -> u64 {
        match self {
            Self::PlainText(text) => source_text_memory(text),
            Self::AnimatedGif(animation) => animation.retained_bytes(),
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
    pub(crate) file_generation: Option<NonZeroU64>,
}

pub(crate) enum ClipboardImageRead {
    Image(ClipboardImage),
    Restored,
    Unsupported,
}

impl From<CapturedImage> for ClipboardImage {
    fn from(image: CapturedImage) -> Self {
        Self {
            image,
            source: ClipboardSource::Image,
            file_generation: None,
        }
    }
}

impl ClipboardImage {
    fn from_import(imported: ImportedImage, file_generation: Option<NonZeroU64>) -> Self {
        let source = imported
            .animation
            .map(|animation| ClipboardSource::AnimatedGif(Arc::new(animation)))
            .unwrap_or(ClipboardSource::Image);
        Self {
            image: imported.image,
            source,
            file_generation,
        }
    }
}

fn import_pin_file(
    path: &Path,
    retained: u64,
    file_generation: Option<NonZeroU64>,
) -> Result<ClipboardImage, String> {
    import_image_file_with_animation(path, retained)
        .map(|imported| ClipboardImage::from_import(imported, file_generation))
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
    let imported = import_pin_file(path, image_window::retained_bytes(app)?, None)?;
    image_window::pin_imported(app, imported.image, imported.source)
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

pub(crate) fn clipboard_input_generation() -> Option<NonZeroU64> {
    #[cfg(any(target_os = "windows", target_os = "macos"))]
    {
        clipboard_fallback::input_generation()
    }
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        None
    }
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
pub(crate) fn clipboard_image(
    app: &AppHandle,
    retained: u64,
    last_file_generation: Option<NonZeroU64>,
    mut restore_acquired: impl FnMut() -> Result<bool, String>,
) -> Result<ClipboardImageRead, String> {
    use clipboard_fallback::{ClipboardFallback, GifClipboardInput};
    use pinora_core::image_import::{gif_clipboard_input_limit, import_clipboard_gif};

    let encoded_gif = {
        let _guard = crate::output::lock_clipboard()?;
        clipboard_fallback::read_gif(gif_clipboard_input_limit(retained))
    };
    let failed_gif = match encoded_gif {
        Ok(GifClipboardInput::Missing) => false,
        Ok(GifClipboardInput::Encoded(bytes)) => {
            if restore_acquired()? {
                return Ok(ClipboardImageRead::Restored);
            }
            if let Ok(imported) = import_clipboard_gif(bytes, retained) {
                return Ok(ClipboardImageRead::Image(ClipboardImage::from_import(
                    imported, None,
                )));
            }
            true
        }
        Ok(GifClipboardInput::OverBudget) => {
            if restore_acquired()? {
                return Ok(ClipboardImageRead::Restored);
            }
            true
        }
        Err(_) => true,
    };

    enum Input {
        Bitmap(arboard::ImageData<'static>),
        Fallback(ClipboardFallback),
    }
    let input = {
        use arboard::Error::{ContentNotAvailable, ConversionFailure};

        let _guard = crate::output::lock_clipboard()?;
        let mut clipboard = arboard::Clipboard::new().map_err(|_| "无法读取系统剪贴板。")?;
        match clipboard.get_image() {
            Ok(image) => Input::Bitmap(image),
            Err(error @ (ContentNotAvailable | ConversionFailure)) => {
                match clipboard_fallback::read()? {
                    Some(fallback) => Input::Fallback(fallback),
                    None if !failed_gif && matches!(error, ContentNotAvailable) => {
                        return Ok(ClipboardImageRead::Unsupported);
                    }
                    None => return Err(NO_CLIPBOARD_PIN.into()),
                }
            }
            Err(_) => return Err("无法读取系统剪贴板，请重试。".into()),
        }
    };
    match input {
        Input::Bitmap(image) => {
            let width = u32::try_from(image.width).map_err(|_| "无效的剪贴板图片尺寸。")?;
            let height = u32::try_from(image.height).map_err(|_| "无效的剪贴板图片尺寸。")?;
            pinora_core::capture::validate_image_size(width, height)?;
            if image.bytes.len() as u64 != u64::from(width) * u64::from(height) * 4 {
                return Err("Image data does not match its dimensions".into());
            }
            if restore_acquired()? {
                return Ok(ClipboardImageRead::Restored);
            }
            bitmap(&image.bytes, width, height, retained).map(ClipboardImage::from)
        }
        Input::Fallback(ClipboardFallback::File { path, generation }) => {
            if clipboard_local_path(&path) && restore_acquired()? {
                return Ok(ClipboardImageRead::Restored);
            }
            clipboard_file_path(&path, retained, generation, last_file_generation, || {
                crate::settings::paste_file_paths_as_text(app)
            })
        }
        Input::Fallback(ClipboardFallback::Text(text)) => {
            if !text.trim().is_empty() && restore_acquired()? {
                return Ok(ClipboardImageRead::Restored);
            }
            clipboard_text(text, retained)
        }
    }
    .map(ClipboardImageRead::Image)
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
            file_generation: None,
        });
    }
    drop(normalized_rgb);
    render_plain_text_pin(text.into(), retained)
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn render_plain_text_pin(text: Arc<str>, retained: u64) -> Result<ClipboardImage, String> {
    let image = text_pin::render(&text, retained.saturating_add(source_text_memory(&text)))?;
    Ok(ClipboardImage {
        image,
        source: ClipboardSource::PlainText(text),
        file_generation: None,
    })
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn clipboard_file_path(
    path: &Path,
    retained: u64,
    generation: Option<NonZeroU64>,
    last_file_generation: Option<NonZeroU64>,
    paste_paths_as_text: impl FnOnce() -> Result<bool, String>,
) -> Result<ClipboardImage, String> {
    if !clipboard_local_path(path) {
        return Err("请复制一个本机文件。".into());
    }
    if clipboard_image_extension(path) {
        if generation.is_some()
            && generation == last_file_generation
            && matches!(paste_paths_as_text(), Ok(true))
        {
            return render_plain_text_pin(Arc::from(clipboard_path_text(path)?), retained);
        }
        return import_pin_file(path, retained, generation);
    }
    if !paste_paths_as_text()? {
        return Err(
            "请复制一个 PNG、JPEG、BMP、ICO、TGA、TIFF 或 GIF 图片文件，或使用打开图片贴图。"
                .into(),
        );
    }
    render_plain_text_pin(Arc::from(clipboard_path_text(path)?), retained)
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn clipboard_local_path(path: &Path) -> bool {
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
    true
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn clipboard_image_extension(path: &Path) -> bool {
    path.extension()
        .and_then(|extension| extension.to_str())
        .is_some_and(|extension| {
            IMAGE_FILE_EXTENSIONS
                .iter()
                .any(|format| extension.eq_ignore_ascii_case(format))
        })
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn clipboard_path_text(path: &Path) -> Result<&str, &'static str> {
    let text = path
        .to_str()
        .ok_or("剪贴板文件路径不是有效的 Unicode 文本。")?;
    if text
        .encode_utf16()
        .take(text_pin::MAX_TEXT_UNITS + 1)
        .count()
        > text_pin::MAX_TEXT_UNITS
    {
        return Err("剪贴板文件路径过长，无法作为文字贴图。");
    }
    Ok(text)
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub(crate) fn clipboard_image(
    app: &AppHandle,
    retained: u64,
    _: Option<NonZeroU64>,
    mut restore_acquired: impl FnMut() -> Result<bool, String>,
) -> Result<ClipboardImageRead, String> {
    use tauri_plugin_clipboard_manager::ClipboardExt;

    let image = {
        let _guard = crate::output::lock_clipboard()?;
        app.clipboard()
            .read_image()
            .map_err(|error| format!("剪贴板中没有可读取的图片：{error}"))?
    };
    if restore_acquired()? {
        return Ok(ClipboardImageRead::Restored);
    }
    bitmap(image.rgba(), image.width(), image.height(), retained)
        .map(ClipboardImage::from)
        .map(ClipboardImageRead::Image)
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
    use pinora_core::image_import::import_image_file;

    #[test]
    fn only_rendered_plain_text_keeps_the_exact_original_clipboard_text() {
        let original = " \r\n Original text 中文 😀\r\n  ";
        let clipboard = clipboard_text(original.to_owned(), 0).unwrap();
        assert!(matches!(clipboard.source, ClipboardSource::PlainText(text) if &*text == original));
        assert_eq!(clipboard.file_generation, None);

        let clipboard = clipboard_text(" \t RGB(18, 52, 86) \r\n".to_owned(), 0).unwrap();
        assert_eq!(clipboard.source.color_card(), Some([18, 52, 86]));
        assert_eq!(clipboard.source.retained_source_bytes(), 0);
        assert_eq!(clipboard.file_generation, None);

        let clipboard = ClipboardImage::from(bitmap(&[1, 2, 3, 255], 1, 1, 0).unwrap());
        assert!(matches!(clipboard.source, ClipboardSource::Image));
        assert_eq!(clipboard.source.retained_source_bytes(), 0);
        assert_eq!(clipboard.file_generation, None);
    }

    #[test]
    fn advertised_blank_text_keeps_its_own_error() {
        for text in ["", " \t\r\n\u{2003}"] {
            assert_eq!(
                clipboard_text(text.to_owned(), 0).err().as_deref(),
                Some("剪贴板中没有可贴图的文字。"),
            );
        }
    }

    #[test]
    fn typed_images_keep_loader_precedence_and_nonlocal_paths_are_rejected() {
        let skip_setting = || panic!("image or rejected path must not consult the setting");
        assert!(
            clipboard_file_path(Path::new("relative.txt"), 0, None, None, skip_setting).is_err()
        );
        assert!(clipboard_file_path(
            Path::new("file://server/share/note.txt"),
            0,
            None,
            None,
            skip_setting
        )
        .is_err());
        let missing_dir = if cfg!(target_os = "windows") {
            Path::new(r"C:\Pinora-clipboard-test-absent")
        } else {
            Path::new("/Pinora-clipboard-test-absent")
        };
        for name in [
            "missing.PnG",
            "missing.IcO",
            "missing.TgA",
            "missing.TiF",
            "missing.TiFF",
            "missing.GiF",
        ] {
            let path = missing_dir.join(name);
            assert!(clipboard_local_path(&path));
            assert!(clipboard_image_extension(&path));
            let expected = import_image_file(&path, 0).err().unwrap();
            assert_eq!(
                clipboard_file_path(&path, 0, None, None, skip_setting)
                    .err()
                    .unwrap(),
                expected
            );
        }

        #[cfg(target_os = "windows")]
        for rejected in [
            r"\\server\share\image.PNG",
            r"\\?\UNC\server\share\note.txt",
            r"\\.\PhysicalDrive0",
            r"C:drive-relative.png",
        ] {
            assert!(clipboard_file_path(Path::new(rejected), 0, None, None, skip_setting).is_err());
        }
    }

    #[test]
    fn only_the_same_opted_in_file_generation_becomes_path_text() {
        let literal = if cfg!(target_os = "windows") {
            r"C:\Pinora-clipboard-test-absent\repeated.PNG"
        } else {
            "/Pinora-clipboard-test-absent/repeated.PNG"
        };
        let path = Path::new(literal);
        let generation = NonZeroU64::new(7);
        let expected = import_image_file(path, 0).err().unwrap();
        for (current, last) in [
            (None, generation),
            (generation, None),
            (NonZeroU64::new(8), generation),
        ] {
            let error = clipboard_file_path(path, 0, current, last, || {
                panic!("a new or unknown generation must use the image loader")
            });
            assert_eq!(error.err().unwrap(), expected);
        }
        for setting in [Ok(false), Err("settings unavailable".into())] {
            let error = clipboard_file_path(path, 0, generation, generation, || setting);
            assert_eq!(error.err().unwrap(), expected);
        }
        let clipboard = clipboard_file_path(path, 0, generation, generation, || Ok(true)).unwrap();
        assert!(matches!(clipboard.source, ClipboardSource::PlainText(text) if &*text == literal));
        assert_eq!(clipboard.file_generation, None);
    }

    #[test]
    fn opted_in_typed_nonimages_and_ordinary_clipboard_text_keep_literal_originals() {
        let literal = if cfg!(target_os = "windows") {
            r"C:\Pinora-clipboard-test-absent\..\文档 #1.log"
        } else {
            "/Pinora-clipboard-test-absent/../文档 #1.log"
        };
        let path = Path::new(literal);
        let generation = NonZeroU64::new(7);
        assert!(clipboard_file_path(path, 0, generation, generation, || Ok(false)).is_err());
        let clipboard = clipboard_file_path(path, 0, generation, None, || Ok(true)).unwrap();
        assert!(matches!(clipboard.source, ClipboardSource::PlainText(text) if &*text == literal));
        assert_eq!(clipboard.file_generation, None);

        let literal = "file:///Pinora-clipboard-test-absent/image.png";
        let clipboard = clipboard_text(literal.to_owned(), 0).unwrap();
        assert!(matches!(clipboard.source, ClipboardSource::PlainText(text) if &*text == literal));
    }

    #[test]
    fn typed_path_text_rejects_invalid_unicode_and_caps_utf16_units() {
        let length = text_pin::MAX_TEXT_UNITS;
        let longest = "😀".repeat(length / 2);
        assert_eq!(clipboard_path_text(Path::new(&longest)).unwrap(), longest);
        assert!(clipboard_path_text(Path::new(&format!("{longest}!"))).is_err());

        #[cfg(target_os = "macos")]
        let malformed = {
            use std::{ffi::OsStr, os::unix::ffi::OsStrExt};
            PathBuf::from(OsStr::from_bytes(b"/missing/\xff.txt"))
        };
        #[cfg(target_os = "windows")]
        let malformed = {
            use std::{ffi::OsString, os::windows::ffi::OsStringExt};
            let units: Vec<_> = r"C:\missing\"
                .encode_utf16()
                .chain([0xd800])
                .chain(".txt".encode_utf16())
                .collect();
            PathBuf::from(OsString::from_wide(&units))
        };
        assert!(clipboard_path_text(&malformed).is_err());
    }
}
