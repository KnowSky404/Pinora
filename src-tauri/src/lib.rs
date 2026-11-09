mod lifecycle;
mod output;
mod platform;
mod selection;
mod settings;
mod window;

use std::sync::{
    atomic::{AtomicBool, Ordering},
    Arc, Mutex,
};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    capture::{
        capture_snapshots_checked, preview_memory, verify_display_layout, CaptureEngine,
        CaptureSource, CapturedImage, Display,
    },
    composition::{compose_desktop, compose_snapshots},
    output::encode_preview,
    selection::SelectionBroker,
    window::{with_window_hidden, CaptureWindow, PreviewWindow},
};
use serde::Serialize;
use tauri::{Manager, State};

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct CaptureResponse {
    display_id: Option<u32>,
    width: u32,
    height: u32,
    png_base64: String,
}

#[derive(Default)]
struct CaptureState {
    gate: Arc<Mutex<()>>,
    preview: Arc<Mutex<Option<CapturedImage>>>,
    selection: Arc<SelectionBroker>,
    saved: Arc<AtomicBool>,
}

#[derive(Clone, Copy)]
enum CaptureMode {
    Display(u32),
    Desktop,
    Region,
}

#[tauri::command]
async fn list_displays() -> Result<Vec<Display>, String> {
    tauri::async_runtime::spawn_blocking(|| platform::NativeCapture.displays())
        .await
        .map_err(|error| error.to_string())?
}

#[tauri::command]
async fn capture_display(
    display_id: u32,
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<CaptureResponse, String> {
    capture(CaptureMode::Display(display_id), window, state)
        .await?
        .ok_or_else(|| "Capture was cancelled".into())
}

#[tauri::command]
async fn capture_desktop(
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<CaptureResponse, String> {
    capture(CaptureMode::Desktop, window, state)
        .await?
        .ok_or_else(|| "Capture was cancelled".into())
}

#[tauri::command]
async fn capture_region(
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<Option<CaptureResponse>, String> {
    capture(CaptureMode::Region, window, state).await
}

async fn capture(
    mode: CaptureMode,
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<Option<CaptureResponse>, String> {
    let lock = state.gate.clone();
    let preview = state.preview.clone();
    let selection = state.selection.clone();
    let saved = state.saved.clone();
    tauri::async_runtime::spawn_blocking(move || {
        // Keep the guard inside the worker: capture and encoding can be expensive.
        let _guard = lock
            .try_lock()
            .map_err(|_| "A capture is already running")?;
        let app = window.app_handle().clone();
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        let retained = {
            let current = preview.lock().map_err(|_| "Preview state unavailable")?;
            match current.as_ref() {
                Some(image) => preview_memory(
                    image.width,
                    image.height,
                    image.png.len(),
                    image.png.capacity(),
                )?,
                None => 0,
            }
        };
        let captured = with_window_hidden(&window::TauriPreview(window.clone()), || {
            let selected = match mode {
                CaptureMode::Display(id) => Some(id),
                _ => None,
            };
            let (displays, mut snapshots, session_token) =
                capture_snapshots_checked(&platform::NativeCapture, selected, retained)?;
            let captured = match mode {
                CaptureMode::Display(id) => {
                    let snapshot = snapshots.pop().ok_or("No display snapshot")?;
                    (
                        CaptureSource::Display(id),
                        snapshot.width,
                        snapshot.height,
                        snapshot.rgba,
                        retained,
                    )
                }
                CaptureMode::Desktop => {
                    let (plan, rgba) = compose_desktop(&displays, snapshots, retained)?;
                    (
                        CaptureSource::Desktop,
                        plan.width,
                        plan.height,
                        rgba,
                        retained,
                    )
                }
                CaptureMode::Region => {
                    let (info, background_bytes) =
                        selection::prepare(&displays, &snapshots, retained)?;
                    let area = selection::choose(&app, &selection, info)?;
                    window::TauriPreview(window.clone()).wait_until_hidden()?;
                    let Some(area) = area else {
                        return Ok(None);
                    };
                    verify_display_layout(&platform::NativeCapture, &displays, session_token)?;
                    let reserved = retained
                        .checked_add(background_bytes)
                        .ok_or("Capture memory budget exceeded")?;
                    let (plan, rgba) = compose_snapshots(
                        &displays,
                        snapshots,
                        [area.start.x, area.start.y],
                        [area.end.x, area.end.y],
                        reserved,
                    )?;
                    (
                        CaptureSource::Region,
                        plan.width,
                        plan.height,
                        rgba,
                        reserved,
                    )
                }
            };
            verify_display_layout(&platform::NativeCapture, &displays, session_token)?;
            Ok(Some((captured, displays, session_token)))
        })?;
        let Some(((source, width, height, rgba, reserved), displays, session_token)) = captured
        else {
            return Ok(None);
        };
        let image = encode_preview(source, width, height, rgba, reserved)?;
        let response = CaptureResponse {
            display_id: match image.source {
                CaptureSource::Display(id) => Some(id),
                _ => None,
            },
            width: image.width,
            height: image.height,
            png_base64: STANDARD.encode(&image.png),
        };
        verify_display_layout(&platform::NativeCapture, &displays, session_token)?;
        *preview.lock().map_err(|_| "Preview state unavailable")? = Some(image);
        saved.store(false, Ordering::Release);
        Ok(Some(response))
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
fn clear_preview(state: State<'_, CaptureState>) -> Result<(), String> {
    let _guard = state
        .gate
        .try_lock()
        .map_err(|_| "A capture is already running")?;
    *state
        .preview
        .lock()
        .map_err(|_| "Preview state unavailable")? = None;
    state.saved.store(false, Ordering::Release);
    Ok(())
}

#[tauri::command]
fn set_preview_on_top(window: tauri::WebviewWindow, on_top: bool) -> Result<(), String> {
    window::TauriPreview(window).set_on_top(on_top)
}

pub fn run() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .plugin(tauri_plugin_clipboard_manager::init())
        .manage(CaptureState::default())
        .manage(lifecycle::Lifecycle::default())
        .manage(settings::SettingsState::default())
        .setup(|app| {
            lifecycle::setup(app);
            settings::setup(app);
            Ok(())
        })
        .on_window_event(|window, event| {
            if window.label() == "main" {
                if let tauri::WindowEvent::CloseRequested { api, .. } = event {
                    api.prevent_close();
                    lifecycle::close_requested(window);
                }
            }
        })
        .invoke_handler(tauri::generate_handler![
            list_displays,
            capture_display,
            capture_desktop,
            capture_region,
            set_preview_on_top,
            clear_preview,
            output::copy_preview,
            output::save_preview,
            selection::selection_init,
            selection::selection_ready,
            selection::selection_finish,
            lifecycle::runtime_status,
            lifecycle::hide_main,
            lifecycle::external_capture_failed,
            lifecycle::exit_app,
            settings::get_settings,
            settings::save_settings
        ])
        .build(tauri::generate_context!())
        .expect("Pinora desktop runtime failed")
        .run(|app, event| {
            if let tauri::RunEvent::ExitRequested { api, .. } = event {
                lifecycle::exit_requested(app, &api);
            }
        });
}
