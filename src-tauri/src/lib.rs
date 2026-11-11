mod diagnostics;
mod image_window;
mod lifecycle;
mod output;
mod platform;
mod recent;
mod selection;
mod settings;
mod window;

use std::sync::{
    atomic::{AtomicBool, AtomicU64, Ordering},
    Arc, Mutex,
};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    capture::{
        capture_snapshots_checked, verify_display_layout, CaptureEngine, CaptureSource,
        CapturedImage, Display,
    },
    composition::{compose_desktop, compose_snapshots},
    output::encode_preview,
    selection::SelectionBroker,
    window::{with_window_hidden_unless, CaptureWindow, PreviewWindow},
};
use serde::Serialize;
use tauri::{Emitter, Manager, State};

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
    preview: Arc<Mutex<Option<Arc<CapturedImage>>>>,
    selection: Arc<SelectionBroker>,
    saved: Arc<AtomicBool>,
    revision: Arc<AtomicU64>,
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
    preview_revision: String,
    confirmed: Option<bool>,
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<CaptureResponse, String> {
    capture(
        CaptureMode::Display(display_id),
        window,
        state,
        preview_revision,
        confirmed.unwrap_or(false),
    )
    .await?
    .ok_or_else(|| "Capture was cancelled".into())
}

#[tauri::command]
async fn capture_desktop(
    preview_revision: String,
    confirmed: Option<bool>,
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<CaptureResponse, String> {
    capture(
        CaptureMode::Desktop,
        window,
        state,
        preview_revision,
        confirmed.unwrap_or(false),
    )
    .await?
    .ok_or_else(|| "Capture was cancelled".into())
}

#[tauri::command]
async fn capture_region(
    preview_revision: String,
    confirmed: Option<bool>,
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<Option<CaptureResponse>, String> {
    capture(
        CaptureMode::Region,
        window,
        state,
        preview_revision,
        confirmed.unwrap_or(false),
    )
    .await
}

async fn capture(
    mode: CaptureMode,
    window: tauri::WebviewWindow,
    state: State<'_, CaptureState>,
    preview_revision: String,
    confirmed: bool,
) -> Result<Option<CaptureResponse>, String> {
    let lock = state.gate.clone();
    let preview = state.preview.clone();
    let selection = state.selection.clone();
    let saved = state.saved.clone();
    tauri::async_runtime::spawn_blocking(move || {
        // Keep the guard inside the worker: capture and encoding can be expensive.
        let app = window.app_handle().clone();
        let recent_state = app.state::<recent::RecentState>();
        let _guard = recent_state
            .capture_gate(&lock)?
            .ok_or("A capture is already running")?;
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        let capture_state = app.state::<CaptureState>();
        let _transition = recent_state.lock_transition();
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        recent::authorize_locked(&app, &capture_state, &preview_revision, confirmed)?;
        let retained = image_window::retained_bytes(&app)?;
        // macOS checks all app windows: hide the group before synchronizing the compositor.
        let mut image_windows = image_window::HiddenImages::hide(&app)?;
        let was_visible = window.is_visible().map_err(|error| error.to_string())?;
        let was_focused = window.is_focused().map_err(|error| error.to_string())?;
        let captured = with_window_hidden_unless(
            &window::TauriPreview(window.clone()),
            || {
                image_windows.verify()?;
                let selected = match mode {
                    CaptureMode::Display(id) => Some(id),
                    _ => None,
                };
                let (displays, mut snapshots, session_token) =
                    capture_snapshots_checked(&platform::NativeCapture, selected, retained)?;
                let (source, width, height, rgba, reserved) = match mode {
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
                let image = encode_preview(source, width, height, rgba, reserved)?;
                let image_bytes = pinora_core::capture::preview_memory(
                    image.width,
                    image.height,
                    image.png.len(),
                    image.png.capacity(),
                )?;
                if retained.saturating_add(image_bytes.saturating_mul(2))
                    > pinora_core::composition::MAX_SESSION_BYTES
                {
                    return Err("Capture memory budget exceeded".into());
                }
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
                image_windows.verify()?;
                Ok(Some((image, response)))
            },
            |result| result.is_some(),
        )?;
        let Some((image, response)) = captured else {
            return Ok(None);
        };
        let image = Arc::new(image);
        let revision = capture_state
            .revision
            .load(Ordering::Acquire)
            .checked_add(1)
            .ok_or("截图序号已耗尽。")?;
        let previous = preview
            .lock()
            .map_err(|_| "Preview state unavailable")?
            .replace(image.clone());
        if let Err(error) = image_window::prepare_editor(&app, &image) {
            *preview.lock().map_err(|_| "Preview state unavailable")? = previous;
            if was_visible {
                let _ = window.show();
                if was_focused {
                    let _ = window.set_focus();
                }
            }
            return Err(error);
        }
        image_windows.keep_editor_hidden();
        capture_state.revision.store(revision, Ordering::Release);
        saved.store(false, Ordering::Release);
        let _ = app.emit_to("editor", "pinora://preview-changed", ());
        recent::captured(&app, image);
        Ok(Some(response))
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
async fn clear_preview(
    app: tauri::AppHandle,
    window: tauri::WebviewWindow,
    preview_revision: String,
    confirmed: Option<bool>,
) -> Result<(), String> {
    if window.label() != "main" {
        return Err("Main window required".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<CaptureState>();
        let recent = app.state::<recent::RecentState>();
        let _guard = recent
            .capture_gate(&state.gate)?
            .ok_or("A capture is already running")?;
        let _transition = recent.lock_transition();
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        recent::authorize_locked(&app, &state, &preview_revision, confirmed.unwrap_or(false))?;
        let revision = state
            .revision
            .load(Ordering::Acquire)
            .checked_add(1)
            .ok_or("截图序号已耗尽。")?;
        *state
            .preview
            .lock()
            .map_err(|_| "Preview state unavailable")? = None;
        state.saved.store(false, Ordering::Release);
        state.revision.store(revision, Ordering::Release);
        recent::cleared(&app);
        if let Some(window) = app.get_webview_window("editor") {
            let _ = window.destroy();
        }
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
fn set_preview_on_top(window: tauri::WebviewWindow, on_top: bool) -> Result<(), String> {
    window::TauriPreview(window).set_on_top(on_top)
}

pub fn run() {
    diagnostics::init();
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .plugin(tauri_plugin_clipboard_manager::init())
        .manage(CaptureState::default())
        .manage(image_window::ImageWindows::default())
        .manage(lifecycle::Lifecycle::default())
        .manage(settings::SettingsState::default())
        .manage(recent::RecentState::default())
        .setup(|app| {
            diagnostics::record("setup.window.begin");
            image_window::configure_main(app)?;
            diagnostics::record("setup.window.end");
            diagnostics::record("setup.tray.begin");
            lifecycle::setup(app);
            diagnostics::record("setup.tray.end");
            diagnostics::record("setup.settings.begin");
            settings::setup(app);
            diagnostics::record("setup.settings.end");
            diagnostics::record("setup.recent.begin");
            recent::setup(app);
            diagnostics::record("setup.recent.end");
            Ok(())
        })
        .on_page_load(|webview, payload| {
            if webview.label() == "main"
                && payload.event() == tauri::webview::PageLoadEvent::Finished
            {
                diagnostics::record("webview.main.finished");
            }
        })
        .on_window_event(|window, event| {
            if window.label() == "main" {
                if matches!(
                    event,
                    tauri::WindowEvent::ScaleFactorChanged { .. } | tauri::WindowEvent::Moved(_)
                ) {
                    image_window::refit_main(window.app_handle());
                }
                if let tauri::WindowEvent::CloseRequested { api, .. } = event {
                    api.prevent_close();
                    lifecycle::close_requested(window);
                }
            }
        })
        .invoke_handler(tauri::generate_handler![
            image_window::image_init,
            image_window::image_ready,
            image_window::close_image,
            image_window::drag_image,
            image_window::pin_preview,
            image_window::pin_clipboard,
            image_window::open_preview,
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
            settings::reload_settings,
            settings::save_settings,
            recent::preview_requires_confirmation,
            recent::recent_status,
            recent::recent_feedback,
            recent::recent_retry,
            recent::recent_thumbnail,
            recent::recent_open,
            recent::recent_set_limit,
            recent::recent_choose_directory
        ])
        .build(tauri::generate_context!())
        .expect("Pinora desktop runtime failed")
        .run(|app, event| {
            if matches!(event, tauri::RunEvent::Ready) {
                diagnostics::record("event_loop.ready");
            }
            if let tauri::RunEvent::ExitRequested { api, .. } = event {
                lifecycle::exit_requested(app, &api);
            }
        });
}
