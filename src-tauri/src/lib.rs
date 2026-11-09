mod platform;
mod window;

use std::sync::{Arc, Mutex};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    capture::{capture_display_checked, CaptureEngine, Display},
    window::{with_window_hidden, PreviewWindow},
};
use serde::Serialize;
use tauri::State;

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct CaptureResponse {
    display_id: u32,
    width: u32,
    height: u32,
    png_base64: String,
}

#[derive(Default)]
struct CaptureState(Arc<Mutex<()>>);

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
    let lock = state.inner().0.clone();
    tauri::async_runtime::spawn_blocking(move || {
        // Keep the guard inside the worker: capture and encoding can be expensive.
        let _guard = lock
            .try_lock()
            .map_err(|_| "A capture is already running")?;
        let image = with_window_hidden(&window::TauriPreview(window), || {
            capture_display_checked(&platform::NativeCapture, display_id)
        })?;
        Ok(CaptureResponse {
            display_id: image.display_id,
            width: image.width,
            height: image.height,
            png_base64: STANDARD.encode(image.png),
        })
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
fn set_preview_on_top(window: tauri::WebviewWindow, on_top: bool) -> Result<(), String> {
    window::TauriPreview(window).set_on_top(on_top)
}

pub fn run() {
    tauri::Builder::default()
        .manage(CaptureState::default())
        .invoke_handler(tauri::generate_handler![
            list_displays,
            capture_display,
            set_preview_on_top
        ])
        .run(tauri::generate_context!())
        .expect("Pinora desktop runtime failed");
}
