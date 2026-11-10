use std::{
    collections::HashMap,
    sync::{
        atomic::{AtomicBool, AtomicU64, Ordering},
        Arc, Mutex,
    },
};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    capture::{preview_memory, CaptureSource, CapturedImage},
    output::encode_preview_png,
    window::{image_size, settings_size},
};
use tauri::{
    App, AppHandle, Emitter, Manager, State, WebviewUrl, WebviewWindow, WebviewWindowBuilder,
};
use tauri_plugin_clipboard_manager::ClipboardExt;
use tauri_plugin_dialog::{DialogExt, MessageDialogKind};

use crate::{CaptureResponse, CaptureState};

#[derive(Default)]
pub struct ImageWindows {
    pins: Mutex<HashMap<String, Arc<CapturedImage>>>,
    next: AtomicU64,
    fitting: AtomicBool,
}

pub fn configure_main(app: &App) -> Result<(), Box<dyn std::error::Error>> {
    if let Some(window) = app.get_webview_window("main") {
        fit_main(&window)?;
        window.show()?;
    }
    Ok(())
}

fn fit_main(window: &WebviewWindow) -> tauri::Result<()> {
    let current_monitor = window.current_monitor()?;
    let offscreen = current_monitor.is_none();
    if let Some(monitor) = current_monitor.or(window.primary_monitor()?) {
        let scale = monitor.scale_factor();
        let work = monitor.work_area();
        let [width, height] = settings_size(
            f64::from(work.size.width) / scale,
            f64::from(work.size.height) / scale,
        );
        let current = window.inner_size()?.to_logical::<f64>(scale);
        let resized = (current.width - width).abs() > 1.0 || (current.height - height).abs() > 1.0;
        if resized {
            window.set_size(tauri::LogicalSize::new(width, height))?;
        }
        // Clamping every move would prevent dragging the window onto another monitor.
        if !resized && !offscreen {
            return Ok(());
        }
        let outer = window.outer_size()?;
        let pos = window.outer_position()?;
        let x = pos.x.clamp(
            work.position.x,
            work.position.x + work.size.width.saturating_sub(outer.width) as i32,
        );
        let y = pos.y.clamp(
            work.position.y,
            work.position.y + work.size.height.saturating_sub(outer.height) as i32,
        );
        if [x, y] != [pos.x, pos.y] {
            window.set_position(tauri::PhysicalPosition::new(x, y))?;
        }
    }
    Ok(())
}

pub fn refit_main(app: &AppHandle) {
    if app
        .state::<ImageWindows>()
        .fitting
        .swap(true, Ordering::AcqRel)
    {
        return;
    }
    let app = app.clone();
    std::thread::spawn(move || {
        if let Some(window) = app.get_webview_window("main") {
            if let Err(error) = fit_main(&window) {
                let _ = app.emit_to("main", "pinora://window-error", error.to_string());
            }
        }
        app.state::<ImageWindows>()
            .fitting
            .store(false, Ordering::Release);
    });
}

pub fn retained_bytes(app: &AppHandle) -> Result<u64, String> {
    let capture = app.state::<CaptureState>();
    let preview = capture
        .preview
        .lock()
        .map_err(|_| "Preview state unavailable")?;
    let state = app.state::<ImageWindows>();
    let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
    // Both main and result WebViews retain a rendered copy of the preview.
    preview
        .iter()
        .chain(preview.iter())
        .chain(pins.values())
        .try_fold(0_u64, |sum, image| {
            sum.checked_add(preview_memory(
                image.width,
                image.height,
                image.png.len(),
                image.png.capacity(),
            )?)
            .ok_or_else(|| "Capture memory budget exceeded".into())
        })
}

pub fn image_for(window: &WebviewWindow) -> Result<Arc<CapturedImage>, String> {
    if window.label().starts_with("pin-") {
        return window
            .state::<ImageWindows>()
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .get(window.label())
            .cloned()
            .ok_or_else(|| "贴图已经关闭。".into());
    }
    if !matches!(window.label(), "main" | "editor") {
        return Err("Invalid image window".into());
    }
    window
        .state::<CaptureState>()
        .preview
        .lock()
        .map_err(|_| "Preview state unavailable")?
        .clone()
        .ok_or_else(|| "当前没有截图。".into())
}

fn create(
    app: &AppHandle,
    label: &str,
    image: &CapturedImage,
    editor: bool,
) -> Result<WebviewWindow, String> {
    let builder = WebviewWindowBuilder::new(app, label, WebviewUrl::App("index.html".into()))
        .title(if editor {
            "Pinora · 截图"
        } else {
            "Pinora · 贴图"
        })
        .decorations(false)
        .shadow(false)
        .resizable(false)
        .maximizable(false)
        .zoom_hotkeys_enabled(false)
        .always_on_top(true)
        .skip_taskbar(true)
        .visible(false);
    #[cfg(target_os = "windows")]
    let builder = builder
        .transparent(true)
        .background_color(tauri::webview::Color(0, 0, 0, 0));
    let window = builder.build().map_err(|error| error.to_string())?;
    if let Err(error) = place(app, &window, image, editor) {
        let _ = window.destroy();
        return Err(error);
    }
    let handle = app.clone();
    let label = label.to_owned();
    window.on_window_event(move |event| {
        if matches!(event, tauri::WindowEvent::Destroyed) {
            if let Ok(mut pins) = handle.state::<ImageWindows>().pins.lock() {
                pins.remove(&label);
            }
            if label == "editor" {
                let _ = crate::lifecycle::restore_without_tray(&handle);
            }
        }
    });
    Ok(window)
}

fn place(
    app: &AppHandle,
    window: &WebviewWindow,
    image: &CapturedImage,
    editor: bool,
) -> Result<(), String> {
    let anchor = app
        .get_webview_window("main")
        .ok_or("Main window unavailable")?;
    let monitor = anchor
        .current_monitor()
        .map_err(|error| error.to_string())?
        .or(anchor
            .primary_monitor()
            .map_err(|error| error.to_string())?)
        .ok_or("Monitor unavailable")?;
    let scale = monitor.scale_factor();
    let work = monitor.work_area();
    let logical = [
        f64::from(work.size.width) / scale,
        f64::from(work.size.height) / scale,
    ];
    let size = image_size([image.width, image.height], logical, scale, editor);
    let x = work.position.x + ((f64::from(work.size.width) - size[0] * scale) / 2.0).round() as i32;
    let y =
        work.position.y + ((f64::from(work.size.height) - size[1] * scale) / 2.0).round() as i32;
    window
        .set_position(tauri::PhysicalPosition::new(x, y))
        .map_err(|error| error.to_string())?;
    window
        .set_size(tauri::LogicalSize::new(size[0], size[1]))
        .map_err(|error| error.to_string())
}

pub fn prepare_editor(app: &AppHandle, image: &CapturedImage) -> Result<(), String> {
    if let Some(window) = app.get_webview_window("editor") {
        window.hide().map_err(|error| error.to_string())?;
        place(app, &window, image, true)?;
    } else {
        create(app, "editor", image, true)?;
    }
    Ok(())
}

#[tauri::command]
pub async fn image_init(window: WebviewWindow) -> Result<CaptureResponse, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let image = image_for(&window)?;
        Ok(CaptureResponse {
            display_id: match image.source {
                CaptureSource::Display(id) => Some(id),
                _ => None,
            },
            width: image.width,
            height: image.height,
            png_base64: STANDARD.encode(&image.png),
        })
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn image_ready(window: WebviewWindow) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = window.state::<CaptureState>();
        let _guard = state.gate.lock().map_err(|_| "Capture state unavailable")?;
        if window.label() != "editor" && !window.label().starts_with("pin-") {
            return Err("Invalid image window".into());
        }
        window
            .show()
            .and_then(|()| window.set_focus())
            .map_err(|error| error.to_string())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub fn close_image(window: WebviewWindow) -> Result<(), String> {
    if window.label() == "editor" {
        crate::lifecycle::restore_without_tray(window.app_handle())?;
        window.hide()
    } else if window.label().starts_with("pin-") {
        window.destroy()
    } else {
        return Err("Invalid image window".into());
    }
    .map_err(|error| error.to_string())
}

#[tauri::command]
pub fn drag_image(window: WebviewWindow) -> Result<(), String> {
    image_for(&window)?;
    window.start_dragging().map_err(|error| error.to_string())
}

fn pin(app: &AppHandle, image: Arc<CapturedImage>) -> Result<(), String> {
    let state = app.state::<ImageWindows>();
    let label = format!("pin-{}", state.next.fetch_add(1, Ordering::Relaxed));
    {
        let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        if pins.len() >= 8 {
            return Err("最多同时显示 8 张贴图，请先关闭一张。".into());
        }
        pins.insert(label.clone(), image.clone());
    }
    if let Err(error) = create(app, &label, &image, false) {
        if let Ok(mut pins) = state.pins.lock() {
            pins.remove(&label);
        }
        return Err(error);
    }
    Ok(())
}

#[tauri::command]
pub async fn pin_preview(
    app: AppHandle,
    window: WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<(), String> {
    let gate = state.gate.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let _guard = gate
            .try_lock()
            .map_err(|_| "A capture or output is already running")?;
        if crate::lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        let image = image_for(&window)?;
        let retained = retained_bytes(&app)?;
        let cost = preview_memory(
            image.width,
            image.height,
            image.png.len(),
            image.png.capacity(),
        )?;
        if retained.saturating_add(cost) > pinora_core::composition::MAX_SESSION_BYTES {
            return Err("Capture memory budget exceeded".into());
        }
        pin(&app, image)
    })
    .await
    .map_err(|error| error.to_string())?
}

fn clipboard_pin(app: &AppHandle) -> Result<(), String> {
    let state = app.state::<CaptureState>();
    let _guard = state
        .gate
        .try_lock()
        .map_err(|_| "A capture or output is already running")?;
    if crate::lifecycle::is_quitting(app) {
        return Err("The application is exiting".into());
    }
    let retained = retained_bytes(app)?;
    let image = app
        .clipboard()
        .read_image()
        .map_err(|error| format!("剪贴板中没有可读取的图片：{error}"))?;
    let png = encode_preview_png(image.rgba(), image.width(), image.height(), retained)?;
    pin(
        app,
        Arc::new(CapturedImage {
            source: CaptureSource::Desktop,
            width: image.width(),
            height: image.height(),
            png,
        }),
    )
}

#[tauri::command]
pub async fn pin_clipboard(app: AppHandle) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || clipboard_pin(&app))
        .await
        .map_err(|error| error.to_string())?
}

pub fn request_clipboard_pin(app: &AppHandle) {
    let app = app.clone();
    std::thread::spawn(move || {
        if let Err(error) = clipboard_pin(&app) {
            app.dialog()
                .message(error)
                .title("无法贴图")
                .kind(MessageDialogKind::Error)
                .blocking_show();
        }
    });
}

#[tauri::command]
pub async fn open_preview(app: AppHandle) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<CaptureState>();
        let _guard = state
            .gate
            .try_lock()
            .map_err(|_| "A capture or output is already running")?;
        let main = app
            .get_webview_window("main")
            .ok_or("Main window unavailable")?;
        let image = image_for(&main)?;
        prepare_editor(&app, &image)?;
        app.emit_to("editor", "pinora://preview-changed", ())
            .map_err(|error| error.to_string())
    })
    .await
    .map_err(|error| error.to_string())?
}

/// Restore previously visible image windows even when capture fails or unwinds.
pub struct HiddenImages(Vec<WebviewWindow>);
impl HiddenImages {
    pub fn hide(app: &AppHandle) -> Result<Self, String> {
        let mut hidden = Self(Vec::new());
        for (label, window) in app.webview_windows() {
            if (label == "editor" || label.starts_with("pin-"))
                && window.is_visible().map_err(|error| error.to_string())?
            {
                hidden.0.push(window.clone());
                window.hide().map_err(|error| error.to_string())?;
            }
        }
        Ok(hidden)
    }
    pub fn keep_editor_hidden(&mut self) {
        self.0.retain(|window| window.label() != "editor");
    }
    pub fn verify(&self) -> Result<(), String> {
        for window in &self.0 {
            if window.is_visible().map_err(|error| error.to_string())? {
                return Err("An image window became visible during capture; retry".into());
            }
        }
        Ok(())
    }
}
impl Drop for HiddenImages {
    fn drop(&mut self) {
        for window in &self.0 {
            let _ = window.show();
        }
    }
}
