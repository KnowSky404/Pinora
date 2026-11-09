mod output;
mod platform;
mod window;

use std::sync::{Arc, Mutex};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    capture::{
        capture_snapshots_checked, preview_memory, CaptureEngine, CaptureSource, CapturedImage,
        Display,
    },
    composition::compose_desktop,
    output::encode_preview,
    window::{with_window_hidden, PreviewWindow},
};
use serde::Serialize;
use tauri::State;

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
    capture(Some(display_id), window, state).await
}

#[tauri::command]
async fn capture_desktop(
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<CaptureResponse, String> {
    capture(None, window, state).await
}

async fn capture(
    selected: Option<u32>,
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<CaptureResponse, String> {
    let lock = state.gate.clone();
    let preview = state.preview.clone();
    tauri::async_runtime::spawn_blocking(move || {
        // Keep the guard inside the worker: capture and encoding can be expensive.
        let _guard = lock
            .try_lock()
            .map_err(|_| "A capture is already running")?;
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
        let (displays, mut snapshots) = with_window_hidden(&window::TauriPreview(window), || {
            capture_snapshots_checked(&platform::NativeCapture, selected, retained)
        })?;
        let (source, width, height, rgba) = if let Some(display_id) = selected {
            let snapshot = snapshots.pop().ok_or("No display snapshot")?;
            (
                CaptureSource::Display(display_id),
                snapshot.width,
                snapshot.height,
                snapshot.rgba,
            )
        } else {
            let (plan, rgba) = compose_desktop(&displays, snapshots, retained)?;
            (CaptureSource::Desktop, plan.width, plan.height, rgba)
        };
        let image = encode_preview(source, width, height, rgba, retained)?;
        let response = CaptureResponse {
            display_id: match image.source {
                CaptureSource::Display(id) => Some(id),
                _ => None,
            },
            width: image.width,
            height: image.height,
            png_base64: STANDARD.encode(&image.png),
        };
        *preview.lock().map_err(|_| "Preview state unavailable")? = Some(image);
        Ok(response)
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
        .invoke_handler(tauri::generate_handler![
            list_displays,
            capture_display,
            capture_desktop,
            set_preview_on_top,
            clear_preview,
            output::copy_preview,
            output::save_preview
        ])
        .run(tauri::generate_context!())
        .expect("Pinora desktop runtime failed");
}
