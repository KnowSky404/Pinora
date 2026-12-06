mod annotations;
mod app_profile;
mod diagnostics;
mod image_host;
mod image_import;
mod image_window;
mod lifecycle;
mod login_startup;
mod ocr;
mod output;
mod pin_groups;
mod platform;
mod recent;
mod remote_ocr;
mod scroll_capture;
mod selection;
mod settings;
mod single_instance;
mod support;
mod translation;
mod window;

use std::sync::{
    atomic::{AtomicBool, AtomicU64, Ordering},
    Arc, Mutex, Weak,
};

use pinora_core::{
    capture::{
        capture_snapshots_checked, same_display_layout, verify_display_layout, CaptureSource,
        CapturedImage, Display,
    },
    composition::{compose_snapshots, plan_blank_selection},
    config::DEFAULT_RECENT_LIMIT,
    output::{encode_capture_png, encode_preview_png, encode_whiteboard},
    selection::{CaptureAction, Rect, SelectionBroker},
    window::PreviewWindow,
};
use serde::{Deserialize, Serialize};
use tauri::{Emitter, Manager};

fn profile_config_dir(app: &tauri::AppHandle) -> tauri::Result<std::path::PathBuf> {
    static MIGRATION: Mutex<()> = Mutex::new(());
    let _migration = MIGRATION
        .lock()
        .map_err(|_| std::io::Error::other("应用配置迁移不可用。"))?;
    let directory = app.path().app_config_dir()?;
    let legacy = app
        .path()
        .config_dir()?
        .join(app_profile::LEGACY_PROFILE_DIRECTORY);
    for name in [
        "settings.json",
        "annotation-preferences.json",
        "ocr-profiles.json",
        ".pinora-recent-migration.json",
    ] {
        app_profile::move_entry(&legacy, &directory, name)?;
    }
    Ok(directory)
}

fn profile_data_dir(app: &tauri::AppHandle) -> tauri::Result<std::path::PathBuf> {
    app.path().app_data_dir()
}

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
    editor_scroll_reserved: AtomicBool,
    annotations_editing: AtomicBool,
    copied_editor_text: AtomicU64,
    revision: Arc<AtomicU64>,
    failed_copy: Mutex<Option<(u64, Weak<CapturedImage>)>>,
    selection_bytes: AtomicU64,
    previous_region: Mutex<Option<PreviousRegion>>,
}

struct PreviousRegion {
    session_token: u64,
    displays: Vec<Display>,
    bounds: Rect,
    revision: u64,
    image: Weak<CapturedImage>,
}

impl CaptureState {
    fn check_editor_scroll_idle(&self) -> Result<(), String> {
        if self.editor_scroll_reserved.load(Ordering::Acquire) {
            return Err("截图编辑器正在启动滚动截图，请稍后重试。".into());
        }
        Ok(())
    }
}

struct EditorScrollRequest {
    app: tauri::AppHandle,
    suspension: Option<u64>,
}

impl Drop for EditorScrollRequest {
    fn drop(&mut self) {
        if !lifecycle::is_quitting(&self.app) {
            if let Some(id) = self
                .suspension
                .filter(|&id| image_window::editor_suspension_matches(&self.app, id))
            {
                let app = self.app.clone();
                tauri::async_runtime::spawn_blocking(move || {
                    let state = app.state::<CaptureState>();
                    let gate = state.gate.lock();
                    if gate.is_ok()
                        && !lifecycle::is_quitting(&app)
                        && image_window::editor_suspension_matches(&app, id)
                    {
                        if let Err(error) = image_window::resume_suspended_editor(&app) {
                            diagnostics::record(&format!("editor.restore.failed error={error}"));
                        }
                    }
                    state.editor_scroll_reserved.store(false, Ordering::Release);
                });
                return;
            }
        }
        self.app
            .state::<CaptureState>()
            .editor_scroll_reserved
            .store(false, Ordering::Release);
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "snake_case")]
enum CaptureEntry {
    Button,
    External,
}

fn capture_entry_label(entry: Option<CaptureEntry>) -> &'static str {
    match entry {
        Some(CaptureEntry::Button) => "button",
        Some(CaptureEntry::External) => "external",
        None => "unknown",
    }
}

#[tauri::command]
async fn capture_region(
    preview_revision: String,
    entry: Option<CaptureEntry>,
    preflight_ms: Option<u32>,
    initial_region: Option<Rect>,
    window: tauri::WebviewWindow,
) -> Result<Option<bool>, String> {
    run_capture_region(
        preview_revision,
        entry,
        preflight_ms,
        initial_region,
        window,
        None,
    )
    .await
}

#[tauri::command]
async fn start_scroll_capture(
    window: tauri::WebviewWindow,
    image_id: String,
) -> Result<Option<bool>, String> {
    if window.label() != "editor" {
        return Err("请从截图编辑器启动滚动截图。".into());
    }
    let started = std::time::Instant::now();
    let editor = window.clone();
    let (revision, request) = tauri::async_runtime::spawn_blocking(move || -> Result<_, String> {
        let app = editor.app_handle();
        if lifecycle::is_quitting(app) {
            return Err("Pinora 正在退出。".into());
        }
        let capture = app.state::<CaptureState>();
        let recent = app.state::<recent::RecentState>();
        let gate = recent
            .capture_gate(&capture.gate)?
            .ok_or("截图或输出正在进行。")?;
        capture.check_editor_scroll_idle()?;
        image_window::validate_annotation_window(&editor, &image_id)?;
        capture
            .editor_scroll_reserved
            .store(true, Ordering::Release);
        let mut request = EditorScrollRequest {
            app: app.clone(),
            suspension: None,
        };
        // The editor must commit and archive any pending edits before it is hidden.
        drop(gate);
        let (revision, suspension) =
            annotations::flush_editor_for_replacement(&editor, image_id, 0, true)?;
        request.suspension = Some(suspension);
        Ok((revision, request))
    })
    .await
    .map_err(|error| error.to_string())??;
    let preflight_ms = u32::try_from(started.elapsed().as_millis()).unwrap_or(u32::MAX);
    run_capture_region(
        revision,
        None,
        Some(preflight_ms),
        None,
        window,
        Some(request),
    )
    .await
}

async fn run_capture_region(
    preview_revision: String,
    entry: Option<CaptureEntry>,
    preflight_ms: Option<u32>,
    initial_region: Option<Rect>,
    window: tauri::WebviewWindow,
    editor_scroll: Option<EditorScrollRequest>,
) -> Result<Option<bool>, String> {
    let requested = std::time::Instant::now();
    let state = window.state::<CaptureState>();
    let lock = state.gate.clone();
    let preview = state.preview.clone();
    let selection = state.selection.clone();
    let saved = state.saved.clone();
    tauri::async_runtime::spawn_blocking(move || {
        // Keep the guard inside the worker: capture and encoding can be expensive.
        let worker_started = std::time::Instant::now();
        let queue_us = worker_started.duration_since(requested).as_micros();
        let app = window.app_handle().clone();
        let scroll_only = editor_scroll.is_some();
        let suspension = editor_scroll
            .as_ref()
            .and_then(|request| request.suspension);
        let capture_state = app.state::<CaptureState>();
        let recent_state = app.state::<recent::RecentState>();
        let gate_started = std::time::Instant::now();
        let gate = recent_state.replacement_gate(&lock).inspect_err(|_| {
            if !scroll_only {
                image_window::queue_suspended_editor_restore(&app);
            }
        })?;
        if !scroll_only {
            capture_state.check_editor_scroll_idle()?;
        }
        let _guard = image_window::RestoreSuspendedEditor::new(&app, gate, suspension);
        let gate_us = gate_started.elapsed().as_micros();
        let mut trace = diagnostics::CaptureTrace::begin(requested);
        diagnostics::record(&format!(
            "capture.scheduler queue_us={queue_us} gate_us={gate_us}"
        ));
        let timing = preflight_ms
            .map(|ms| format!(" preflight_ms={ms}"))
            .unwrap_or_default();
        let source = if scroll_only {
            "editor_scroll"
        } else {
            capture_entry_label(entry)
        };
        diagnostics::record(&format!("capture.entry source={source}{timing}"));
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        let _transition = recent_state.lock_capture_transition()?;
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        recent::authorize_locked(&capture_state, &preview_revision, false)?;
        if scroll_only
            && !suspension.is_some_and(|id| image_window::editor_suspension_matches(&app, id))
        {
            return Err("截图编辑器已恢复，请重新开始滚动截图。".into());
        }
        image_window::check_suspended_archive(&app)?;
        diagnostics::record("capture.authorized");
        selection::dismiss(&app)?;
        selection::wait_for_clear(&app)?;
        diagnostics::record("capture.previous_overlay.cleared");
        image_window::release_closed_editor(&app)?;
        #[cfg(target_os = "windows")]
        if scroll_only {
            platform::wait_for_hidden_window(
                std::time::Instant::now() + std::time::Duration::from_secs(2),
            )?;
        }
        let retained = image_window::retained_bytes(&app)?;
        diagnostics::record("capture.snapshot.begin");
        // Snapshot the visible desktop before creating or changing any Pinora window.
        let active = (!scroll_only).then(platform::foreground_window).flatten();
        let (displays, snapshots, session_token) =
            capture_snapshots_checked(&platform::NativeCapture, None, retained)?;
        diagnostics::record("capture.snapshot.end");
        let (mut info, background_bytes) =
            selection::prepare(&displays, &snapshots, retained, scroll_only, active)?;
        info.set_initial_region(initial_region);
        let mut history = Vec::new();
        if !scroll_only {
            let mut previous_bounds = None;
            let current = capture_state
                .previous_region
                .lock()
                .ok()
                .and_then(|region| {
                    let previous = region.as_ref().filter(|region| {
                        region.session_token == session_token
                            && same_display_layout(&region.displays, &displays)
                    })?;
                    previous_bounds = Some(previous.bounds);
                    if previous.revision != capture_state.revision.load(Ordering::Acquire) {
                        return None;
                    }
                    let image = previous.image.upgrade()?;
                    let preview = preview.lock().ok()?;
                    preview
                        .as_ref()
                        .filter(|current| Arc::ptr_eq(current, &image))?;
                    Some((previous.bounds, previous.revision, image))
                });
            let current_revision = current.as_ref().map(|(_, revision, _)| *revision);
            if let Some((bounds, revision, image)) = current {
                history.push(selection::CaptureHistory::Current {
                    bounds,
                    revision,
                    image,
                });
            }
            let archived = recent::replay_regions(&app, &displays, session_token);
            let recall_limit =
                settings::recent_settings(&app).map_or(DEFAULT_RECENT_LIMIT, |(limit, _)| limit);
            info.set_previous_regions(
                previous_bounds
                    .into_iter()
                    .chain(archived.iter().map(|entry| entry.bounds)),
                usize::from(recall_limit),
            );
            history.extend(
                archived
                    .into_iter()
                    .filter(|entry| Some(entry.revision) != current_revision)
                    .map(selection::CaptureHistory::Archived),
            );
        }
        info.history_available = !history.is_empty();
        diagnostics::record("capture.background.end");
        let frozen = selection::FrozenCapture {
            displays: &displays,
            snapshots,
            session_token,
            retained,
            history,
        };
        let Some(selection::CaptureChoice {
            region: mut chosen,
            snapshots,
            retained,
            background_bytes,
        }) = selection::choose_capture(&app, &selection, frozen, info, background_bytes)?
        else {
            trace.finish("capture.cancelled");
            return Ok(None);
        };
        diagnostics::record("capture.selection.finished");
        let area = &mut chosen.selection;
        let scrolling = area.action == Some(CaptureAction::Scroll);
        let whiteboard = match area.action {
            Some(CaptureAction::Whiteboard) => Some(false),
            Some(CaptureAction::TransparentWhiteboard) => Some(true),
            _ => None,
        };
        let action = if whiteboard.is_some() {
            Some(CaptureAction::Pencil)
        } else {
            area.action.filter(|_| !scrolling)
        };
        let open_editor = scrolling || action.is_some();
        enum SelectionPixels {
            Captured(Vec<u8>),
            Whiteboard { transparent: bool },
        }
        let (bounds, width, height, pixels, reserved) = if scrolling {
            let bounds = Rect {
                x: area.start.x.min(area.end.x),
                y: area.start.y.min(area.end.y),
                width: u32::try_from(area.start.x.abs_diff(area.end.x))
                    .map_err(|_| "选区宽度无效。")?,
                height: u32::try_from(area.start.y.abs_diff(area.end.y))
                    .map_err(|_| "选区高度无效。")?,
            };
            drop(snapshots);
            let Some(image) = scroll_capture::run(&app, bounds, &displays, session_token)? else {
                trace.finish("capture.scroll.cancelled");
                return Ok(None);
            };
            let reserved = image_window::retained_bytes(&app)?;
            (
                None,
                image.width(),
                image.height(),
                SelectionPixels::Captured(image.into_rgba()),
                reserved,
            )
        } else {
            verify_display_layout(&platform::NativeCapture, &displays, session_token)?;
            let reserved = retained
                .checked_add(background_bytes)
                .ok_or("Capture memory budget exceeded")?;
            let start = [area.start.x, area.start.y];
            let end = [area.end.x, area.end.y];
            let (plan, pixels) = if let Some(transparent) = whiteboard {
                let plan = plan_blank_selection(&displays, &snapshots, start, end)?;
                drop(snapshots);
                (plan, SelectionPixels::Whiteboard { transparent })
            } else {
                let (plan, rgba) = compose_snapshots(&displays, snapshots, start, end, reserved)?;
                (plan, SelectionPixels::Captured(rgba))
            };
            let bounds = Rect {
                x: plan.left,
                y: plan.top,
                width: u32::try_from(plan.right - plan.left)
                    .map_err(|_| "Invalid capture width")?,
                height: u32::try_from(plan.bottom - plan.top)
                    .map_err(|_| "Invalid capture height")?,
            };
            verify_display_layout(&platform::NativeCapture, &displays, session_token)?;
            (Some(bounds), plan.width, plan.height, pixels, reserved)
        };
        diagnostics::record("capture.result.composed");
        let updates = std::mem::take(&mut area.annotation_updates);
        let annotation_handoff = if updates.is_empty() {
            None
        } else {
            let (preferences, warning) = match settings::save_annotation_updates(&app, updates) {
                Ok(saved) => match saved.stored {
                    Ok(warning) => (
                        None,
                        warning.map(|warning| format!("标注偏好已保存：{warning}")),
                    ),
                    Err(error) if open_editor => (
                        Some(saved.preferences),
                        Some(format!("本次编辑仍使用所选样式。无法保存标注偏好：{error}")),
                    ),
                    Err(error) => (None, Some(format!("无法保存标注偏好：{error}"))),
                },
                Err(error) => (None, Some(format!("无法保存标注偏好：{error}"))),
            };
            warning.map(|warning| image_window::EditorAnnotationHandoff {
                preferences,
                warning,
            })
        };
        let (image, clipboard_pixels) = match pixels {
            SelectionPixels::Whiteboard { transparent } => (
                encode_whiteboard(width, height, transparent, reserved)?,
                None,
            ),
            SelectionPixels::Captured(rgba) => {
                let copy_on_complete = !open_editor && settings::copy_on_complete(&app)?;
                let encoding_reserved = reserved
                    .checked_add(rgba.capacity().saturating_sub(rgba.len()) as u64)
                    .ok_or("Capture memory budget exceeded")?;
                let png = if open_editor {
                    encode_preview_png(&rgba, width, height, encoding_reserved)?
                } else {
                    encode_capture_png(&rgba, width, height, encoding_reserved)?
                };
                (
                    CapturedImage {
                        source: CaptureSource::Region,
                        width,
                        height,
                        png,
                    },
                    copy_on_complete.then_some(rgba),
                )
            }
        };
        if reserved.saturating_add(image.png.capacity() as u64)
            > pinora_core::composition::MAX_SESSION_BYTES
        {
            return Err("Capture memory budget exceeded".into());
        }
        diagnostics::record("capture.result.encoded");
        image_window::verify_suspended_archive(&app)?;
        if !scrolling {
            verify_display_layout(&platform::NativeCapture, &displays, session_token)?;
        }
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
        let mut preference_warning = None;
        let prepared = if open_editor {
            image_window::prepare_editor(
                &app,
                &image,
                previous.as_ref(),
                bounds,
                action,
                annotation_handoff,
            )
            .map(|()| None)
        } else if let Some(bounds) = bounds {
            preference_warning = annotation_handoff.map(|handoff| handoff.warning);
            image_window::finish_region_capture(&app, bounds).map(Some)
        } else {
            Err("截图区域不可用。".into())
        };
        let idle_generation = match prepared {
            Ok(generation) => generation,
            Err(error) => {
                *preview.lock().map_err(|_| "Preview state unavailable")? = previous;
                return Err(error);
            }
        };
        let replay_region = bounds.filter(|_| whiteboard.is_none()).map(|bounds| {
            if let Ok(mut previous) = capture_state.previous_region.lock() {
                *previous = Some(PreviousRegion {
                    session_token,
                    displays: displays.clone(),
                    bounds,
                    revision,
                    image: Arc::downgrade(&image),
                });
            }
            recent::RegionReplayMetadata {
                bounds,
                revision,
                session_token,
                displays,
            }
        });
        drop(previous);
        capture_state
            .annotations_editing
            .store(false, Ordering::Release);
        capture_state.revision.store(revision, Ordering::Release);
        saved.store(false, Ordering::Release);
        let _ = app.emit_to(
            "editor",
            "pinora://preview-changed",
            idle_generation.map(|generation| generation.to_string()),
        );
        let copy_failed = clipboard_pixels.is_some_and(|pixels| {
            selection::prepare_completion(&app)
                .and_then(|()| {
                    image_window::wait_for_editor_release(&app)?;
                    let live = image_window::retained_for_captured_pixels(&app)?;
                    output::copy_captured_pixels(
                        &app,
                        &image,
                        pixels,
                        live,
                        output::ImageCopy::Standard,
                    )
                })
                .is_err()
        });
        if action.is_some() {
            chosen.keep();
        } else if !scrolling {
            drop(chosen);
            let _ = lifecycle::restore_without_tray(&app);
        }
        if copy_failed {
            if let Ok(mut failed) = capture_state.failed_copy.lock() {
                *failed = Some((revision, Arc::downgrade(&image)));
            }
            diagnostics::record("clipboard.auto_copy.failed");
        }
        if copy_failed || preference_warning.is_some() {
            let _ = window
                .unminimize()
                .and_then(|()| window.show())
                .and_then(|()| window.set_focus());
        }
        if copy_failed {
            let _ = app.emit_to("main", "pinora://capture-copy-failed", revision.to_string());
        }
        if !open_editor && image_window::editor_load_peak(&image).is_err() {
            let message = "截图过大，无法在编辑器中打开。可在主窗口选择「保存截图为 PNG」。";
            preference_warning = Some(match preference_warning {
                Some(warning) => format!("{warning}\n{message}"),
                None => message.to_owned(),
            });
        }
        if let Some(warning) = preference_warning {
            let _ = app.emit_to("main", "pinora://window-error", warning);
        }
        if whiteboard.is_some() {
            recent::cleared(&app);
        } else if let Some(region) = replay_region {
            recent::captured_region(&app, image, region);
        } else {
            recent::captured(&app, image);
        }
        if scroll_only {
            let _ = app.emit_to("main", "pinora://preview-edited", ());
        }
        trace.finish("capture.completed");
        Ok(Some(true))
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
        state.check_editor_scroll_idle()?;
        let _transition = recent.lock_transition();
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        recent::authorize_locked(&state, &preview_revision, confirmed.unwrap_or(false))?;
        let revision = state
            .revision
            .load(Ordering::Acquire)
            .checked_add(1)
            .ok_or("截图序号已耗尽。")?;
        *state
            .preview
            .lock()
            .map_err(|_| "Preview state unavailable")? = None;
        state.annotations_editing.store(false, Ordering::Release);
        state.saved.store(false, Ordering::Release);
        state.revision.store(revision, Ordering::Release);
        recent::cleared(&app);
        selection::dismiss(&app)?;
        if let Some(window) = app.get_webview_window("editor") {
            let _ = window.destroy();
        }
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
async fn set_preview_on_top(window: tauri::WebviewWindow, on_top: bool) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || window::TauriPreview(window).set_on_top(on_top))
        .await
        .map_err(|error| error.to_string())?
}

pub fn run() {
    let context = tauri::generate_context!();
    let background = login_startup::is_login_launch();
    let instance = single_instance::acquire(background);
    diagnostics::init(
        &context.config().identifier,
        matches!(&instance, Ok(Some(_))),
    );
    let instance = match instance {
        Ok(Some(instance)) => {
            diagnostics::record("instance.primary");
            instance
        }
        Ok(None) => {
            if !background {
                diagnostics::record("instance.activation.requested");
            }
            return;
        }
        Err(error) => {
            diagnostics::record(&format!("instance.acquire.failed error={error}"));
            eprintln!("Cannot start Pinora: {error}");
            return;
        }
    };
    #[cfg(target_os = "windows")]
    if !tauri::webview_version().is_ok_and(|version| !version.is_empty()) {
        use windows::{
            core::w,
            Win32::UI::WindowsAndMessaging::{MessageBoxW, MB_ICONERROR, MB_OK},
        };

        diagnostics::record("webview.runtime.unavailable");
        // SAFETY: the strings are static UTF-16 and the dialog has no parent window.
        unsafe {
            MessageBoxW(
                None,
                w!("缺少或无法加载 Microsoft Edge WebView2 Runtime。请安装或修复 Evergreen Runtime 后重新打开 Pinora。\n\nMicrosoft Edge WebView2 Runtime is required. Install or repair the Evergreen Runtime and reopen Pinora.\n\nhttps://developer.microsoft.com/microsoft-edge/webview2/"),
                w!("Pinora — WebView2"),
                MB_OK | MB_ICONERROR,
            );
        }
        std::process::exit(1);
    }
    let builder = tauri::Builder::default();
    #[cfg(target_os = "macos")]
    let builder = builder.activate_ignoring_other_apps(!background);
    builder
        .plugin(tauri_plugin_dialog::init())
        .plugin(tauri_plugin_clipboard_manager::init())
        .manage(CaptureState::default())
        .manage(scroll_capture::ScrollControl::default())
        .manage(ocr::OcrState::default())
        .manage(image_window::ImageWindows::default())
        .manage(lifecycle::Lifecycle::default())
        .manage(settings::SettingsState::default())
        .manage(recent::RecentState::default())
        .setup(move |app| {
            instance.listen(app.handle())?;
            app.manage(instance);
            diagnostics::record("setup.window.begin");
            image_window::configure_main(app, background)?;
            #[cfg(target_os = "macos")]
            login_startup::migrate_macos_registration(app.handle());
            diagnostics::record("setup.window.end");
            diagnostics::record("setup.tray.begin");
            lifecycle::setup(app);
            if background {
                if let Err(error) = lifecycle::restore_without_tray(app.handle()) {
                    diagnostics::record(&format!("setup.window.fallback.failed error={error}"));
                }
            }
            diagnostics::record("setup.tray.end");
            diagnostics::record("setup.settings.begin");
            settings::setup(app);
            diagnostics::record("setup.settings.end");
            diagnostics::record("setup.recent.begin");
            recent::setup(app);
            diagnostics::record("setup.recent.end");
            selection::warm_up(app.handle());
            image_window::warm_up(app.handle());
            Ok(())
        })
        .on_page_load(|webview, payload| {
            if payload.event() == tauri::webview::PageLoadEvent::Finished {
                match webview.label() {
                    "main" => diagnostics::record("webview.main.finished"),
                    "editor" => diagnostics::record("webview.editor.finished"),
                    _ => {}
                }
            }
        })
        .on_window_event(|window, event| {
            if window.label() == "main" {
                if let tauri::WindowEvent::DragDrop(tauri::DragDropEvent::Drop { paths, .. }) =
                    event
                {
                    image_import::pin_dropped_files(window.app_handle(), paths.clone());
                }
                if let tauri::WindowEvent::Focused(focused) = event {
                    if let Err(error) = lifecycle::main_focus_changed(window, *focused) {
                        let _ = window.emit("pinora://window-error", error);
                    }
                }
                if matches!(event, tauri::WindowEvent::Focused(false)) {
                    settings::stop_recording(window.app_handle());
                }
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
            image_window::set_pin_snap,
            ocr::open_ocr,
            ocr::close_ocr,
            ocr::recognize_text,
            ocr::scan_codes,
            ocr::ocr_choices,
            translation::translation_choices,
            translation::translate_text,
            translation::translation_settings,
            remote_ocr::remote_ocr_settings,
            image_host::image_host_settings,
            image_host::upload_image,
            image_host::copy_image_host_link,
            image_host::image_host_receipt,
            image_host::close_image_host_receipt,
            ocr::copy_text,
            image_window::image_zoom,
            image_window::image_prepare,
            image_window::set_image_toolbar,
            image_window::pin_preview,
            image_window::pin_clipboard,
            image_import::pin_image_file,
            image_window::transform_pin,
            image_window::set_pin_behavior,
            image_window::restore_pins,
            pin_groups::pin_groups,
            pin_groups::pin_group_membership,
            image_window::open_preview,
            capture_region,
            start_scroll_capture,
            set_preview_on_top,
            clear_preview,
            support::open_logs_directory,
            annotations::begin_annotations,
            annotations::commit_annotations,
            output::copy_preview,
            output::save_preview,
            output::quick_save_preview,
            selection::selection_init,
            selection::selection_copy_color,
            selection::selection_elements,
            selection::selection_toolbar_layout,
            selection::selection_ready,
            selection::selection_finish,
            selection::selection_cleared,
            scroll_capture::scroll_capture_status,
            scroll_capture::scroll_capture_finish,
            scroll_capture::scroll_capture_resume,
            lifecycle::runtime_status,
            login_startup::login_startup,
            lifecycle::hide_main,
            lifecycle::external_capture_failed,
            lifecycle::exit_app,
            settings::set_shortcut_recording,
            settings::get_settings,
            settings::reload_settings,
            settings::save_settings,
            settings::save_annotation_preferences,
            recent::prepare_preview_replacement,
            annotations::replacement_ready,
            recent::recent_status,
            recent::recent_feedback,
            recent::recent_retry,
            recent::recent_thumbnail,
            recent::recent_open,
            recent::open_whiteboard,
            recent::recent_set_limit,
            recent::recent_remove,
            recent::recent_choose_directory,
            recent::open_recent_directory
        ])
        .build(context)
        .expect("Pinora desktop runtime failed")
        .run(|app, event| {
            if matches!(event, tauri::RunEvent::Ready) {
                diagnostics::record("event_loop.ready");
            }
            #[cfg(target_os = "macos")]
            if matches!(event, tauri::RunEvent::Reopen { .. }) {
                lifecycle::show_main(app, false);
            }
            if let tauri::RunEvent::ExitRequested { api, .. } = event {
                lifecycle::exit_requested(app, &api);
            }
        });
}

#[cfg(test)]
mod entry_tests {
    use super::{capture_entry_label, CaptureEntry};

    #[test]
    fn capture_entry_labels_are_fixed_and_legacy_calls_are_unknown() {
        assert_eq!(capture_entry_label(Some(CaptureEntry::Button)), "button");
        assert_eq!(
            capture_entry_label(Some(CaptureEntry::External)),
            "external"
        );
        assert_eq!(capture_entry_label(None), "unknown");
    }
}
