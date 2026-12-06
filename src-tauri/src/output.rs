use std::{
    ffi::OsString,
    io::ErrorKind,
    path::PathBuf,
    sync::{atomic::Ordering, Mutex, MutexGuard},
};

use pinora_core::{
    capture::CapturedImage,
    image_transform::{sample_captured_rgb, ColorTextFormat},
    output::{
        check_capture_clipboard_budget, decode_captured_pixels,
        expand_quick_save_directory_pattern, output_path, prepare_export_pixels, quick_save_export,
        save, save_captured_png, suggested_name, OutputFormat, OutputNameTemplate,
        QuickSaveDirectory,
    },
};
use tauri::{AppHandle, Emitter, Manager, State, WebviewWindow};
use tauri_plugin_clipboard_manager::ClipboardExt;
use tauri_plugin_dialog::{DialogExt, MessageDialogButtons, MessageDialogKind};

use crate::CaptureState;

static CLIPBOARD_IO: Mutex<()> = Mutex::new(());

#[cfg(target_os = "macos")]
mod macos_gif;

pub(crate) fn lock_clipboard() -> Result<MutexGuard<'static, ()>, String> {
    CLIPBOARD_IO.lock().map_err(|_| "剪贴板状态不可用。".into())
}

fn editor_generation(image_id: Option<&str>) -> Option<u64> {
    image_id?.parse().ok().filter(|&generation| generation != 0)
}

fn write_output_text(app: &AppHandle, text: &str) -> Result<(), String> {
    app.clipboard()
        .write_text(text)
        .map_err(|error| format!("复制文字失败：{error}"))
}

pub(crate) fn copy_output_text(
    app: &AppHandle,
    editor_image_id: Option<&str>,
    text: &str,
) -> Result<(), String> {
    let _clipboard = lock_clipboard()?;
    write_output_text(app, text)?;
    if app
        .clipboard()
        .read_text()
        .map_err(|error| format!("无法确认剪贴板文字：{error}"))?
        != text
    {
        return Err("剪贴板已被其他程序修改，请重试复制。".into());
    }
    if let Some(generation) = editor_generation(editor_image_id) {
        app.state::<CaptureState>()
            .copied_editor_text
            .store(generation, Ordering::Release);
    }
    Ok(())
}

#[derive(Clone, Copy)]
pub(crate) enum ImageCopy<'a> {
    Standard,
    EditorExplicit,
    EditorComplete(Option<&'a str>),
}

impl ImageCopy<'_> {
    fn preserves_ocr_text(self, app: &AppHandle) -> bool {
        match self {
            Self::EditorComplete(image_id) => {
                editor_generation(image_id).is_some_and(|generation| {
                    app.state::<CaptureState>()
                        .copied_editor_text
                        .load(Ordering::Acquire)
                        == generation
                })
            }
            _ => false,
        }
    }

    fn write(
        self,
        app: &AppHandle,
        write: impl FnOnce() -> Result<(), String>,
    ) -> Result<bool, String> {
        let _clipboard = lock_clipboard()?;
        if self.preserves_ocr_text(app) {
            return Ok(false);
        }
        write()?;
        if matches!(self, Self::EditorExplicit) {
            app.state::<CaptureState>()
                .copied_editor_text
                .store(0, Ordering::Release);
        }
        Ok(true)
    }
}

pub(crate) fn copy_image(
    window: &WebviewWindow,
    image: &CapturedImage,
    mode: ImageCopy<'_>,
) -> Result<(), String> {
    let app = window.app_handle();
    if matches!(mode, ImageCopy::EditorComplete(_)) {
        let _clipboard = lock_clipboard()?;
        if mode.preserves_ocr_text(app) {
            return Ok(());
        }
    }
    let retained = if window.label().starts_with("pin-") {
        crate::image_window::retained_bytes(app)?
    } else {
        crate::image_window::retained_for_captured_pixels(app)?
    };
    let bytes = image.width as usize * image.height as usize * 4;
    check_copy_budget(image, bytes, bytes, retained)?;
    let rgba = decode_captured_pixels(&image.png, image.width, image.height)?;
    copy_captured_pixels(app, image, rgba, retained, mode)
}

fn check_copy_budget(
    image: &CapturedImage,
    rgba_len: usize,
    rgba_capacity: usize,
    retained: u64,
) -> Result<(), String> {
    check_capture_clipboard_budget(
        rgba_len,
        rgba_capacity,
        image.png.capacity(),
        if cfg!(target_os = "windows") {
            image.png.len()
        } else {
            0
        },
        retained,
    )
}

pub(crate) fn copy_captured_pixels(
    app: &AppHandle,
    image: &CapturedImage,
    rgba: Vec<u8>,
    retained: u64,
    mode: ImageCopy<'_>,
) -> Result<(), String> {
    check_copy_budget(image, rgba.len(), rgba.capacity(), retained)?;
    #[cfg(target_os = "windows")]
    let written = write_windows_capture(app, image, &rgba, mode, None)?;
    #[cfg(not(target_os = "windows"))]
    let written = write_clipboard(app, image, rgba, mode)?;
    if !written {
        return Ok(());
    }

    let capture = app.state::<CaptureState>();
    let recovered = capture.failed_copy.lock().ok().and_then(|mut failed| {
        let (revision, target) = failed.as_ref()?;
        if !std::ptr::eq(target.as_ptr(), image) {
            return None;
        }
        let revision = *revision;
        *failed = None;
        Some(revision)
    });
    if let Some(revision) = recovered {
        let _ = app.emit_to(
            "main",
            "pinora://capture-copy-recovered",
            revision.to_string(),
        );
    }
    Ok(())
}

#[cfg(target_os = "windows")]
fn write_windows_capture(
    app: &AppHandle,
    image: &CapturedImage,
    rgba: &[u8],
    mode: ImageCopy<'_>,
    animation: Option<&[u8]>,
) -> Result<bool, String> {
    use clipboard_win::{formats::CF_DIBV5, raw, Clipboard};
    use scopeguard::{guard, ScopeGuard};
    use windows::{
        core::Error,
        Win32::{
            Foundation::{GlobalFree, HANDLE, HGLOBAL},
            System::{
                DataExchange::SetClipboardData,
                Memory::{GlobalAlloc, GlobalLock, GlobalUnlock, GHND},
            },
        },
    };

    fn clipboard_memory(bytes: &[u8]) -> Result<ScopeGuard<HGLOBAL, impl FnOnce(HGLOBAL)>, String> {
        // Clipboard clients can read beyond the payload if Windows rounds up the block.
        let memory =
            unsafe { GlobalAlloc(GHND, bytes.len()) }.map_err(|error| error.to_string())?;
        let memory = guard(memory, |memory| {
            let _ = unsafe { GlobalFree(Some(memory)) };
        });
        let pointer = unsafe { GlobalLock(*memory) }.cast::<u8>();
        if pointer.is_null() {
            return Err(Error::from_thread().to_string());
        }
        // GlobalLock returned a writable region of the requested size.
        unsafe {
            std::ptr::copy_nonoverlapping(bytes.as_ptr(), pointer, bytes.len());
            let _ = GlobalUnlock(*memory);
        }
        Ok(memory)
    }

    let dib = pinora_core::output::clipboard_dib_v5(rgba, image.width, image.height)?;
    let png = raw::register_format("PNG").ok_or("Could not register clipboard PNG")?;
    let png_memory = clipboard_memory(&image.png)?;
    let dib_memory = clipboard_memory(&dib)?;
    let animation_memory = if let Some(bytes) = animation {
        let format = raw::register_format("image/gif").ok_or("Could not register clipboard GIF")?;
        Some((format, clipboard_memory(bytes)?))
    } else {
        None
    };
    let owner = app
        .get_webview_window("main")
        .ok_or("Main window unavailable")?;
    let hwnd = owner.hwnd().map_err(|error| error.to_string())?;
    mode.write(app, || {
        let _clipboard =
            Clipboard::new_attempts_for(hwnd.0, 10).map_err(|error| error.to_string())?;
        raw::empty().map_err(|error| error.to_string())?;
        // Offer animation first. Still publish the static formats if GIF publication fails.
        let animation_error = animation_memory.and_then(|(format, memory)| {
            match unsafe { SetClipboardData(format.get(), Some(HANDLE(memory.0))) } {
                Ok(_) => {
                    let _ = ScopeGuard::into_inner(memory);
                    None
                }
                Err(error) => Some(error),
            }
        });
        // The clipboard is open and the unlocked buffers were allocated with GHND.
        unsafe { SetClipboardData(png.get(), Some(HANDLE(png_memory.0))) }
            .map_err(|error| error.to_string())?;
        let _ = ScopeGuard::into_inner(png_memory);
        unsafe { SetClipboardData(CF_DIBV5, Some(HANDLE(dib_memory.0))) }
            .map_err(|error| error.to_string())?;
        let _ = ScopeGuard::into_inner(dib_memory);
        animation_error.map_or(Ok(()), |error| Err(error.to_string()))
    })
}

#[cfg(not(target_os = "windows"))]
fn write_clipboard(
    app: &AppHandle,
    image: &CapturedImage,
    rgba: Vec<u8>,
    mode: ImageCopy<'_>,
) -> Result<bool, String> {
    let clipboard_image = tauri::image::Image::new_owned(rgba, image.width, image.height);
    mode.write(app, || {
        app.clipboard()
            .write_image(&clipboard_image)
            .map_err(|error| error.to_string())
    })
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn copy_gif_animation(window: &WebviewWindow, image_id: Option<&str>) -> Result<(), String> {
    let app = window.app_handle();
    let (animation, poster) = crate::image_window::gif_clipboard_source(window, image_id)?;
    let retained = crate::image_window::retained_bytes(app)?;
    crate::image_window::check_interactive_pin(window)?;
    let original = animation.original_gif.as_slice();
    let rgba_len = poster.width as usize * poster.height as usize * 4;
    #[cfg(target_os = "windows")]
    let copy_retained = retained.saturating_add(original.len() as u64);
    #[cfg(target_os = "macos")]
    let copy_retained = retained;
    check_copy_budget(&poster, rgba_len, rgba_len, copy_retained)?;
    let rgba = decode_captured_pixels(&poster.png, poster.width, poster.height)?;
    check_copy_budget(&poster, rgba.len(), rgba.capacity(), copy_retained)?;
    crate::image_window::check_interactive_pin(window)?;
    #[cfg(target_os = "windows")]
    write_windows_capture(app, &poster, &rgba, ImageCopy::Standard, Some(original))?;
    #[cfg(target_os = "macos")]
    ImageCopy::Standard.write(app, || {
        macos_gif::write_animation(
            original,
            &rgba,
            poster.width,
            poster.height,
            retained.saturating_add((rgba.capacity() - rgba.len()) as u64),
        )
    })?;
    Ok(())
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
fn copy_gif_animation(_window: &WebviewWindow, _image_id: Option<&str>) -> Result<(), String> {
    Err("此平台暂不支持复制 GIF 动画。".into())
}

#[derive(serde::Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PinColorSample {
    x: u32,
    y: u32,
    format: ColorTextFormat,
}

fn check_pin_color_identity(
    label: &str,
    image_id: Option<&str>,
    copy_retry_id: Option<&str>,
) -> Result<(), &'static str> {
    if copy_retry_id.is_some() {
        return Err("贴图取色不能用于复制重试。");
    }
    if !label.starts_with("pin-") || image_id != Some(label) {
        return Err("取色贴图的图像身份无效。");
    }
    Ok(())
}

// The caller holds the capture gate, so the current image cannot be replaced.
fn copy_pin_color(
    window: &WebviewWindow,
    image_id: Option<&str>,
    copy_retry_id: Option<&str>,
    sample: PinColorSample,
) -> Result<String, String> {
    check_pin_color_identity(window.label(), image_id, copy_retry_id)?;
    window.state::<CaptureState>().check_editor_scroll_idle()?;
    crate::image_window::check_interactive_pin(window)?;
    let app = window.app_handle();
    let retained = crate::image_window::retained_bytes(app)?;
    let source = crate::image_window::image_for(window)?;
    let rgb = sample_captured_rgb(&source, sample.x, sample.y, retained)?;
    drop(source);
    let format = match sample.format {
        ColorTextFormat::Hex | ColorTextFormat::HexLowercase => {
            if crate::settings::picker_lowercase_hex(app)? {
                ColorTextFormat::HexLowercase
            } else {
                ColorTextFormat::Hex
            }
        }
        format => format,
    };
    let text = format.format(rgb);
    // The window can close even while the capture gate is held.
    crate::image_window::check_interactive_pin(window)?;
    copy_output_text(app, None, &text)?;
    Ok(text)
}

fn copy_source_text_requested(
    source_text: Option<bool>,
    copy_retry_id: Option<&str>,
    color_sample: Option<&PinColorSample>,
    gif_frame_index: Option<u16>,
) -> Result<bool, &'static str> {
    let requested = source_text == Some(true);
    if gif_frame_index.is_some() && (requested || copy_retry_id.is_some() || color_sample.is_some())
    {
        return Err("GIF 帧复制不能与复制原文、贴图取色或复制重试同时使用。");
    }
    if requested && (copy_retry_id.is_some() || color_sample.is_some()) {
        return Err("复制原文不能与贴图取色或复制重试同时使用。");
    }
    Ok(requested)
}

fn copy_gif_requested(
    requested: Option<bool>,
    source_text: Option<bool>,
    copy_retry_id: Option<&str>,
    color_sample: Option<&PinColorSample>,
    gif_frame_index: Option<u16>,
) -> Result<bool, &'static str> {
    let requested = requested.unwrap_or(false);
    if requested
        && (source_text == Some(true)
            || copy_retry_id.is_some()
            || color_sample.is_some()
            || gif_frame_index.is_some())
    {
        return Err("复制 GIF 动画时不能同时请求其他复制操作。");
    }
    Ok(requested)
}

#[tauri::command]
pub async fn copy_preview(
    app: AppHandle,
    window: WebviewWindow,
    image_id: Option<String>,
    copy_retry_id: Option<String>,
    color_sample: Option<PinColorSample>,
    source_text: Option<bool>,
    gif_frame_index: Option<u16>,
    copy_gif: Option<bool>,
    state: State<'_, CaptureState>,
) -> Result<Option<String>, String> {
    let gate = state.gate.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let _guard = gate
            .try_lock()
            .map_err(|_| "A capture is already running")?;
        if copy_gif_requested(
            copy_gif,
            source_text,
            copy_retry_id.as_deref(),
            color_sample.as_ref(),
            gif_frame_index,
        )? {
            window.state::<CaptureState>().check_editor_scroll_idle()?;
            copy_gif_animation(&window, image_id.as_deref())?;
            return Ok(None);
        }
        if copy_source_text_requested(
            source_text,
            copy_retry_id.as_deref(),
            color_sample.as_ref(),
            gif_frame_index,
        )? {
            window.state::<CaptureState>().check_editor_scroll_idle()?;
            let _clipboard = lock_clipboard()?;
            let text = crate::image_window::pin_source_text(&window, image_id.as_deref())?;
            write_output_text(&app, &text)?;
            return Ok(None);
        }
        if let Some(sample) = color_sample {
            crate::image_window::require_still_pin(&window)?;
            return copy_pin_color(
                &window,
                image_id.as_deref(),
                copy_retry_id.as_deref(),
                sample,
            )
            .map(Some);
        }
        if window.label() == "editor" {
            crate::image_window::check_editor_generation(&window, image_id.as_deref())?;
        }
        if gif_frame_index.is_some() {
            window.state::<CaptureState>().check_editor_scroll_idle()?;
        }
        let image =
            crate::image_window::pin_output_image(&window, image_id.as_deref(), gif_frame_index)?;
        if window.label() == "main" {
            if let Some(retry_id) = copy_retry_id {
                let state = window.state::<CaptureState>();
                let id = retry_id
                    .parse::<u64>()
                    .map_err(|_| "无效的复制重试请求。")?;
                let failed = state.failed_copy.lock().map_err(|_| "截图状态不可用。")?;
                if !failed.as_ref().is_some_and(|(expected, captured)| {
                    *expected == id && captured.ptr_eq(&std::sync::Arc::downgrade(&image))
                }) {
                    return Err("当前截图已更新。".into());
                }
            }
            crate::selection::wait_for_clear(&app)?;
            crate::image_window::release_closed_editor(&app)?;
        }
        let mode = if window.label() == "editor" {
            ImageCopy::EditorExplicit
        } else {
            ImageCopy::Standard
        };
        copy_image(&window, &image, mode)?;
        Ok(None)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[cfg(test)]
mod pin_copy_tests {
    use super::{
        check_pin_color_identity, copy_gif_requested, copy_source_text_requested, PinColorSample,
    };
    use serde_json::{from_value, json};

    #[test]
    fn source_text_is_opt_in_and_excludes_copy_retry_and_color_sample() {
        let sample = from_value(json!({"x": 0, "y": 0, "format": "hex"})).unwrap();
        assert_eq!(
            copy_source_text_requested(Some(true), None, None, None),
            Ok(true)
        );
        assert!(copy_source_text_requested(Some(true), Some("1"), None, None).is_err());
        assert!(copy_source_text_requested(Some(true), None, Some(&sample), None).is_err());
        for disabled in [None, Some(false)] {
            assert_eq!(
                copy_source_text_requested(disabled, None, None, None),
                Ok(false)
            );
            assert_eq!(
                copy_source_text_requested(disabled, Some("1"), None, None),
                Ok(false)
            );
            assert_eq!(
                copy_source_text_requested(disabled, None, Some(&sample), None),
                Ok(false)
            );
        }
    }

    #[test]
    fn gif_frame_copy_excludes_other_modes_even_at_frame_zero() {
        let sample = from_value(json!({"x": 0, "y": 0, "format": "hex"})).unwrap();
        for index in [0, 3, u16::MAX] {
            let frame = Some(index);
            assert_eq!(
                copy_source_text_requested(None, None, None, frame),
                Ok(false)
            );
            assert_eq!(
                copy_source_text_requested(Some(false), None, None, frame),
                Ok(false)
            );
            assert!(copy_source_text_requested(Some(true), None, None, frame).is_err());
            assert!(copy_source_text_requested(None, Some("1"), None, frame).is_err());
            assert!(copy_source_text_requested(None, None, Some(&sample), frame).is_err());
        }
    }

    #[test]
    fn gif_animation_copy_is_explicit_and_excludes_other_modes() {
        let sample = from_value(json!({"x": 0, "y": 0, "format": "hex"})).unwrap();
        assert_eq!(
            copy_gif_requested(Some(true), None, None, None, None),
            Ok(true)
        );
        assert_eq!(
            copy_gif_requested(Some(false), None, None, None, Some(0)),
            Ok(false)
        );
        assert_eq!(
            copy_gif_requested(None, Some(true), None, None, None),
            Ok(false)
        );
        assert!(copy_gif_requested(Some(true), Some(true), None, None, None).is_err());
        assert!(copy_gif_requested(Some(true), None, Some("1"), None, None).is_err());
        assert!(copy_gif_requested(Some(true), None, None, Some(&sample), None).is_err());
        assert!(copy_gif_requested(Some(true), None, None, None, Some(0)).is_err());
    }

    #[test]
    fn color_copy_requires_the_current_pin_id_and_excludes_copy_retry() {
        assert!(check_pin_color_identity("pin-7", Some("pin-7"), None).is_ok());
        for label in ["main", "editor", "selection"] {
            assert!(check_pin_color_identity(label, Some(label), None).is_err());
        }
        for image_id in [None, Some("pin-8"), Some("editor")] {
            assert!(check_pin_color_identity("pin-7", image_id, None).is_err());
        }
        assert!(check_pin_color_identity("pin-7", Some("pin-7"), Some("1")).is_err());
    }

    #[test]
    fn color_sample_decodes_integer_pixels_and_supported_color_formats() {
        for (format, expected) in [
            ("hex", "#A2100F"),
            ("hexLowercase", "#a2100f"),
            ("rgb", "rgb(162, 16, 15)"),
            ("hsl", "hsl(0.4deg, 83.1%, 34.7%)"),
        ] {
            let sample: PinColorSample =
                from_value(json!({"x": 0, "y": 43, "format": format})).unwrap();
            assert_eq!([sample.x, sample.y], [0, 43]);
            assert_eq!(sample.format.format([162, 16, 15]), expected);
        }
        for invalid in [
            json!({"x": -1, "y": 0, "format": "hex"}),
            json!({"x": 0, "y": 1.5, "format": "hex"}),
            json!({"x": 0, "y": 0, "format": "hsla"}),
            json!({"x": 0, "y": 0, "format": "hex", "imageId": "pin-8"}),
        ] {
            assert!(from_value::<PinColorSample>(invalid).is_err());
        }
    }
}

#[tauri::command]
pub async fn save_preview(
    app: AppHandle,
    window: WebviewWindow,
    format: Option<OutputFormat>,
    timestamp: String,
    image_id: Option<String>,
    gif_frame_index: Option<u16>,
    state: State<'_, CaptureState>,
) -> Result<bool, String> {
    let gate = state.gate.clone();
    let saved = state.saved.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let recent = window.state::<crate::recent::RecentState>();
        let _guard = recent.replacement_gate(&gate)?;
        window.state::<CaptureState>().check_editor_scroll_idle()?;
        if window.label() == "editor" {
            crate::image_window::check_editor_generation(&window, image_id.as_deref())?;
        }
        if window.label() == "main"
            && window
                .state::<CaptureState>()
                .annotations_editing
                .load(Ordering::Acquire)
        {
            return Err("当前截图仍在标注，请从截图操作栏保存。".into());
        }
        let image =
            crate::image_window::pin_output_image(&window, image_id.as_deref(), gif_frame_index)?;
        let (encoding, template, style) = crate::settings::save_dialog_options(&app, format)?;
        let format = encoding.format;
        let name = match template.as_deref() {
            Some(template) => {
                let stem = OutputNameTemplate::parse(template)?.render_stem(&timestamp, 1)?;
                format!("{stem}.{}", format.extensions()[0])
            }
            None => suggested_name(&timestamp, format)?,
        };
        let Some(chosen) = app
            .dialog()
            .file()
            .set_parent(&window)
            .set_file_name(name)
            .add_filter("Image", format.extensions())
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
        if window.label() == "main" && format == OutputFormat::Png && style.is_identity() {
            save_captured_png(&path, &image.png, exists)?;
        } else {
            let retained = crate::image_window::retained_bytes(&app)?;
            if gif_frame_index.is_some() {
                crate::image_window::check_interactive_pin(&window)?;
            }
            let rendered = prepare_export_pixels(&image, retained, &style)?;
            save(
                &path,
                encoding,
                &rendered.rgba,
                rendered.width,
                rendered.height,
                rendered.encoding_reserved,
                exists,
            )?;
        }
        if window.label() == "main" || window.label() == "editor" {
            saved.store(true, Ordering::Release);
            let _ = app.emit_to("main", "pinora://preview-saved", ());
        }
        if window.label() == "editor" {
            crate::image_window::finish_editor(&window)
                .map_err(|error| format!("图片已保存，截图窗口关闭失败（{error}）。"))?;
        }
        Ok(true)
    })
    .await
    .map_err(|error| error.to_string())?
}

fn pattern_save_directory(
    pattern: &str,
    lookup: impl FnMut(&str) -> Option<OsString>,
    download_dir: impl FnOnce() -> Result<PathBuf, String>,
) -> Result<PathBuf, String> {
    let directory = expand_quick_save_directory_pattern(pattern, lookup)?;
    if directory.is_absolute() {
        return Ok(directory);
    }
    let downloads = download_dir()?;
    if !downloads.is_absolute() {
        return Err("下载文件夹必须是绝对路径。".into());
    }
    Ok(downloads.join(directory))
}

#[tauri::command]
pub async fn quick_save_preview(
    window: WebviewWindow,
    timestamp: String,
    image_id: Option<String>,
    gif_frame_index: Option<u16>,
) -> Result<String, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let state = app.state::<CaptureState>();
        let recent = app.state::<crate::recent::RecentState>();
        let _guard = recent.replacement_gate(&state.gate)?;
        state.check_editor_scroll_idle()?;
        if window.label() == "editor" {
            crate::image_window::check_editor_generation(&window, image_id.as_deref())?;
        } else if !window.label().starts_with("pin-") {
            return Err("只有截图编辑器和贴图支持快速保存。".into());
        }
        let image =
            crate::image_window::pin_output_image(&window, image_id.as_deref(), gif_frame_index)?;
        let options = crate::settings::quick_save_options(app)?;
        let retained = crate::image_window::retained_bytes(app)?;
        if gif_frame_index.is_some() {
            crate::image_window::check_interactive_pin(&window)?;
        }
        let download_dir = || {
            app.path()
                .download_dir()
                .map_err(|error| format!("无法找到下载文件夹：{error}"))
        };
        let resolved_pattern;
        let downloads;
        let destination = match (
            options.directory_pattern.as_deref(),
            options.directory.as_deref(),
        ) {
            (Some(pattern), _) => {
                resolved_pattern =
                    pattern_save_directory(pattern, |name| std::env::var_os(name), download_dir)
                        .map_err(|error| format!("快速保存失败：{error}"))?;
                QuickSaveDirectory::ResolvedPattern(&resolved_pattern)
            }
            (None, Some(directory)) => QuickSaveDirectory::Configured(directory),
            (None, None) => {
                downloads = download_dir()?;
                QuickSaveDirectory::Downloads(&downloads)
            }
        };
        let path = quick_save_export(
            destination,
            &timestamp,
            options.encoding,
            &image,
            retained,
            options.name_template.as_deref(),
            &options.style,
        )
        .map_err(|error| format!("快速保存失败：{error}"))?;
        if window.label() == "editor" {
            state.saved.store(true, Ordering::Release);
            let _ = app.emit_to("main", "pinora://preview-saved", ());
        }
        Ok(path.to_string_lossy().into_owned())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[cfg(test)]
mod quick_save_directory_tests {
    use super::*;

    #[test]
    fn pattern_resolves_relative_but_does_not_look_up_downloads_for_absolute() {
        let absolute = PathBuf::from(if cfg!(windows) {
            r"C:\Exports"
        } else {
            "/Exports"
        });
        assert_eq!(
            pattern_save_directory(
                "${CAPTURE_DIRECTORY}",
                |_| Some(absolute.clone().into_os_string()),
                || panic!("An absolute pattern needs no downloads directory"),
            )
            .unwrap(),
            absolute,
        );
        assert_eq!(
            pattern_save_directory("Screenshots", |_| None, || Ok(absolute.clone())).unwrap(),
            absolute.join("Screenshots"),
        );
    }

    #[test]
    fn unresolved_pattern_or_relative_downloads_cannot_select_a_destination() {
        assert!(pattern_save_directory(
            "${MISSING}",
            |_| None,
            || { panic!("An invalid pattern must fail before looking up downloads") }
        )
        .is_err());
        assert!(pattern_save_directory(
            "Screenshots",
            |_| None,
            || { Ok(PathBuf::from("relative-downloads")) }
        )
        .is_err());
    }
}
