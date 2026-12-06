use std::{
    io::ErrorKind,
    sync::{atomic::Ordering, Mutex, MutexGuard},
};

use pinora_core::{
    capture::CapturedImage,
    output::{
        apply_rounded_corners, check_capture_clipboard_budget, decode_captured_pixels,
        decode_captured_pixels_reserved, output_path, quick_save_styled, save, save_captured_png,
        suggested_name, OutputFormat, OutputNameTemplate, QuickSaveDirectory,
    },
};
use tauri::{AppHandle, Emitter, Manager, State, WebviewWindow};
use tauri_plugin_clipboard_manager::ClipboardExt;
use tauri_plugin_dialog::{DialogExt, MessageDialogButtons, MessageDialogKind};

use crate::CaptureState;

static CLIPBOARD_IO: Mutex<()> = Mutex::new(());

pub(crate) fn lock_clipboard() -> Result<MutexGuard<'static, ()>, String> {
    CLIPBOARD_IO.lock().map_err(|_| "剪贴板状态不可用。".into())
}

fn editor_generation(image_id: Option<&str>) -> Option<u64> {
    image_id?.parse().ok().filter(|&generation| generation != 0)
}

pub(crate) fn copy_output_text(
    app: &AppHandle,
    editor_image_id: Option<&str>,
    text: &str,
) -> Result<(), String> {
    let _clipboard = lock_clipboard()?;
    let clipboard = app.clipboard();
    clipboard
        .write_text(text)
        .map_err(|error| format!("复制文字失败：{error}"))?;
    if clipboard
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
    let written = write_windows_capture(app, image, &rgba, mode)?;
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
    let owner = app
        .get_webview_window("main")
        .ok_or("Main window unavailable")?;
    let hwnd = owner.hwnd().map_err(|error| error.to_string())?;
    mode.write(app, || {
        let _clipboard =
            Clipboard::new_attempts_for(hwnd.0, 10).map_err(|error| error.to_string())?;
        raw::empty().map_err(|error| error.to_string())?;
        // The clipboard is open and both unlocked buffers were allocated with GHND.
        unsafe { SetClipboardData(png.get(), Some(HANDLE(png_memory.0))) }
            .map_err(|error| error.to_string())?;
        let _ = ScopeGuard::into_inner(png_memory);
        unsafe { SetClipboardData(CF_DIBV5, Some(HANDLE(dib_memory.0))) }
            .map_err(|error| error.to_string())?;
        let _ = ScopeGuard::into_inner(dib_memory);
        Ok(())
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

#[tauri::command]
pub async fn copy_preview(
    app: AppHandle,
    window: WebviewWindow,
    image_id: Option<String>,
    copy_retry_id: Option<String>,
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
        copy_image(&window, &image, mode)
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
        let image = crate::image_window::image_for(&window)?;
        let (encoding, template, corner_radius) =
            crate::settings::save_dialog_options(&app, format)?;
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
        if window.label() == "main" && format == OutputFormat::Png && corner_radius == 0 {
            save_captured_png(&path, &image.png, exists)?;
        } else {
            let retained = crate::image_window::retained_bytes(&app)?;
            let mut rgba =
                decode_captured_pixels_reserved(&image.png, image.width, image.height, retained)?;
            apply_rounded_corners(&mut rgba, image.width, image.height, corner_radius)?;
            let retained = retained
                .checked_add(rgba.capacity().saturating_sub(rgba.len()) as u64)
                .ok_or("Capture memory budget exceeded")?;
            save(
                &path,
                encoding,
                &rgba,
                image.width,
                image.height,
                retained,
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

#[tauri::command]
pub async fn quick_save_preview(
    window: WebviewWindow,
    timestamp: String,
    image_id: Option<String>,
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
        let image = crate::image_window::image_for(&window)?;
        let (encoding, directory, template, corner_radius) =
            crate::settings::quick_save_options(app)?;
        let retained = crate::image_window::retained_bytes(app)?;
        let downloads;
        let destination = match directory.as_deref() {
            Some(directory) => QuickSaveDirectory::Configured(directory),
            None => {
                downloads = app
                    .path()
                    .download_dir()
                    .map_err(|error| format!("无法找到下载文件夹：{error}"))?;
                QuickSaveDirectory::Downloads(&downloads)
            }
        };
        let path = quick_save_styled(
            destination,
            &timestamp,
            encoding,
            &image,
            retained,
            template.as_deref(),
            corner_radius,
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
