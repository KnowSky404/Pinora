use std::{
    sync::{
        atomic::{AtomicBool, Ordering},
        Mutex, TryLockError,
    },
    time::Duration,
};

use serde::Serialize;
use tauri::{
    menu::{Menu, MenuItem},
    tray::TrayIconBuilder,
    App, AppHandle, Emitter, Manager, State, WebviewWindow,
};
use tauri_plugin_dialog::{DialogExt, MessageDialogKind};

use crate::{recent, settings, CaptureState};

#[derive(Default)]
pub struct Lifecycle {
    tray_available: AtomicBool,
    tray_error: Mutex<Option<String>>,
    quitting: AtomicBool,
    allow_exit: AtomicBool,
    main_priority: pinora_core::window::FocusPriority,
}

#[derive(Clone, Serialize)]
#[serde(rename_all = "camelCase")]
struct ExternalCapture {
    kind: &'static str,
    restore_hidden: bool,
    preview_revision: Option<String>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct RuntimeStatus {
    tray_available: bool,
    tray_error: Option<String>,
}

/// Called on the native event loop; never lock settings while handling focus.
pub fn main_focus_changed(window: &tauri::Window, focused: bool) -> Result<(), String> {
    let state = window.state::<Lifecycle>();
    if !focused {
        if state.main_priority.saved().is_none() {
            return Ok(());
        }
        if let Some(previous) = state
            .main_priority
            .restorable(crate::platform::has_owned_dialog(window)?)
        {
            window
                .set_always_on_top(previous)
                .map_err(|error| error.to_string())?;
            state.main_priority.finish();
        }
    } else if state.main_priority.saved().is_none() {
        let app = window.app_handle();
        let backdrop = app
            .get_webview_window("selection")
            .is_some_and(|window| window.is_visible().unwrap_or(false));
        let editor = app
            .get_webview_window("editor")
            .is_some_and(|window| window.is_visible().unwrap_or(false));
        if backdrop && editor {
            let previous = window
                .is_always_on_top()
                .map_err(|error| error.to_string())?;
            window
                .set_always_on_top(true)
                .map_err(|error| error.to_string())?;
            state.main_priority.begin(previous);
        }
    }
    Ok(())
}

/// Settings callers run on workers; applying them on the event loop preserves the focus override.
pub fn set_main_on_top(window: &WebviewWindow, requested: bool) -> Result<(), String> {
    let target = window.clone();
    let (sender, receiver) = std::sync::mpsc::sync_channel(1);
    window
        .run_on_main_thread(move || {
            let actual = target
                .state::<Lifecycle>()
                .main_priority
                .configure(requested);
            let _ = sender.send(
                target
                    .set_always_on_top(actual)
                    .map_err(|error| error.to_string()),
            );
        })
        .map_err(|error| error.to_string())?;
    receiver
        .recv_timeout(Duration::from_secs(2))
        .map_err(|_| "窗口置顶应用超时，稍后可能生效。".to_string())?
}

pub fn setup(app: &mut App) {
    if let Err(error) = create_tray(app) {
        let lifecycle = app.state::<Lifecycle>();
        if let Ok(mut message) = lifecycle.tray_error.lock() {
            *message = Some(error);
        };
    }
}

fn create_tray(app: &App) -> Result<(), String> {
    let region = MenuItem::with_id(app, "pinora-region", "截图", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let open = MenuItem::with_id(app, "pinora-open", "打开主窗口", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let hide_pins = MenuItem::with_id(app, "pinora-hide-pins", "隐藏全部贴图", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let restore_pins = MenuItem::with_id(
        app,
        "pinora-restore-pins",
        "恢复贴图显示与交互",
        true,
        None::<&str>,
    )
    .map_err(|error| error.to_string())?;
    let restore_offscreen_pins = MenuItem::with_id(
        app,
        "pinora-restore-offscreen-pins",
        "恢复离屏贴图",
        true,
        None::<&str>,
    )
    .map_err(|error| error.to_string())?;
    let restore_closed_pin = MenuItem::with_id(
        app,
        "pinora-restore-closed-pin",
        "恢复最近关闭的贴图",
        true,
        None::<&str>,
    )
    .map_err(|error| error.to_string())?;
    let settings = MenuItem::with_id(app, "pinora-settings", "设置", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let quit = MenuItem::with_id(app, "pinora-quit", "退出", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let menu = Menu::with_items(
        app,
        &[
            &region,
            &hide_pins,
            &restore_pins,
            &restore_offscreen_pins,
            &restore_closed_pin,
            &open,
            &settings,
            &quit,
        ],
    )
    .map_err(|error| error.to_string())?;
    let icon = app
        .default_window_icon()
        .cloned()
        .ok_or("Application icon unavailable")?;
    TrayIconBuilder::with_id("pinora-tray")
        .icon(icon)
        .tooltip("Pinora")
        .menu(&menu)
        .on_menu_event(|app, event| match event.id().as_ref() {
            "pinora-region" => request_capture(app),
            id @ ("pinora-hide-pins"
            | "pinora-restore-pins"
            | "pinora-restore-offscreen-pins"
            | "pinora-restore-closed-pin") => {
                let operation: fn(&AppHandle) -> Result<usize, String> = match id {
                    "pinora-hide-pins" => |app| crate::image_window::set_all_pins_hidden(app, true),
                    "pinora-restore-closed-pin" => crate::image_window::restore_recently_closed_pin,
                    "pinora-restore-offscreen-pins" => crate::image_window::restore_offscreen_pins,
                    _ => |app| crate::image_window::set_all_pins_hidden(app, false),
                };
                let app = app.clone();
                std::thread::spawn(move || {
                    if let Err(error) = operation(&app) {
                        let _ = app.emit_to("main", "pinora://window-error", error);
                        show_main(&app, false);
                    }
                });
            }
            "pinora-open" => show_main(app, false),
            "pinora-settings" => show_main(app, true),
            "pinora-quit" => request_exit(app),
            _ => {}
        })
        .build(app)
        .map_err(|error| error.to_string())?;
    app.state::<Lifecycle>()
        .tray_available
        .store(true, Ordering::Release);
    Ok(())
}

pub(crate) fn show_main(app: &AppHandle, settings: bool) {
    let app = app.clone();
    std::thread::spawn(move || {
        if let Some(window) = app.get_webview_window("main") {
            if window
                .unminimize()
                .and_then(|()| window.show())
                .and_then(|()| window.set_focus())
                .is_ok()
                && settings
            {
                let _ = app.emit_to("main", "pinora://open-settings", ());
            }
        }
    });
}

pub fn request_capture(app: &AppHandle) {
    crate::diagnostics::record("external_capture.requested");
    let app = app.clone();
    std::thread::spawn(move || {
        if is_quitting(&app) {
            return;
        }
        let capture = app.state::<CaptureState>();
        let recent = app.state::<recent::RecentState>();
        let guard = match recent.capture_gate(&capture.gate) {
            Ok(Some(guard)) => guard,
            Ok(None) => return,
            Err(error) => {
                if let Some(window) = app.get_webview_window("main") {
                    let _ = window.show().and_then(|()| window.set_focus());
                    let _ = app.emit_to("main", "pinora://window-error", error);
                }
                return;
            }
        };
        if is_quitting(&app) || capture.check_editor_scroll_idle().is_err() {
            return;
        }
        let Some(window) = app.get_webview_window("main") else {
            return;
        };
        let was_hidden = !window.is_visible().unwrap_or(true);
        let check = recent::check_locked(&capture);
        drop(guard);
        crate::diagnostics::record("external_capture.checked");
        let event = ExternalCapture {
            kind: "region",
            restore_hidden: was_hidden,
            preview_revision: (!check.required).then_some(check.revision),
        };
        crate::diagnostics::record("external_capture.dispatched");
        if app.emit_to("main", "pinora://capture", event).is_err() && was_hidden {
            let _ = window.hide();
        }
    });
}

pub fn close_requested(window: &tauri::Window) {
    let lifecycle = window.state::<Lifecycle>();
    if lifecycle.tray_available.load(Ordering::Acquire) {
        let _ = window.hide();
    } else {
        request_exit(window.app_handle());
    }
}

pub fn exit_requested(app: &AppHandle, api: &tauri::ExitRequestApi) {
    if !app.state::<Lifecycle>().allow_exit.load(Ordering::Acquire) {
        api.prevent_exit();
        request_exit(app);
    }
}

pub fn is_quitting(app: &AppHandle) -> bool {
    app.state::<Lifecycle>().quitting.load(Ordering::Acquire)
}

pub fn restore_without_tray(app: &AppHandle) -> Result<(), String> {
    if !is_quitting(app)
        && !app
            .state::<Lifecycle>()
            .tray_available
            .load(Ordering::Acquire)
    {
        let main = app
            .get_webview_window("main")
            .ok_or("Main window unavailable")?;
        main.show()
            .and_then(|()| main.set_focus())
            .map_err(|error| error.to_string())?;
    }
    Ok(())
}

pub fn request_exit(app: &AppHandle) {
    if app
        .state::<Lifecycle>()
        .quitting
        .swap(true, Ordering::AcqRel)
    {
        return;
    }
    let app = app.clone();
    std::thread::spawn(move || {
        let lifecycle = app.state::<Lifecycle>();
        let capture = app.state::<CaptureState>();
        let guard = loop {
            capture.selection.cancel_active();
            match capture.gate.try_lock() {
                Ok(guard) => break guard,
                Err(TryLockError::WouldBlock) => std::thread::sleep(Duration::from_millis(50)),
                Err(TryLockError::Poisoned(_)) => {
                    lifecycle.quitting.store(false, Ordering::Release);
                    return;
                }
            }
        };
        let _ = crate::selection::dismiss(&app);
        let recent = app.state::<recent::RecentState>();
        let _transition = recent.lock_transition();
        drop(guard);
        settings::shutdown(&app);
        lifecycle.allow_exit.store(true, Ordering::Release);
        app.exit(0);
    });
}

#[tauri::command]
pub fn runtime_status(state: State<'_, Lifecycle>) -> Result<RuntimeStatus, String> {
    Ok(RuntimeStatus {
        tray_available: state.tray_available.load(Ordering::Acquire),
        tray_error: state
            .tray_error
            .lock()
            .map_err(|_| "Tray status unavailable")?
            .clone(),
    })
}

#[tauri::command]
pub fn hide_main(window: WebviewWindow, state: State<'_, Lifecycle>) -> Result<(), String> {
    if window.label() != "main" || !state.tray_available.load(Ordering::Acquire) {
        return Err("The main window cannot be hidden without a working tray".into());
    }
    window.hide().map_err(|error| error.to_string())
}

#[tauri::command]
pub async fn external_capture_failed(
    app: AppHandle,
    window: WebviewWindow,
    message: String,
    restore_hidden: bool,
    state: State<'_, Lifecycle>,
) -> Result<(), String> {
    if window.label() != "main" || message.len() > 1000 {
        return Err("Invalid capture error".into());
    }
    let can_hide = state.tray_available.load(Ordering::Acquire);
    tauri::async_runtime::spawn_blocking(move || {
        if app
            .state::<CaptureState>()
            .check_editor_scroll_idle()
            .is_err()
        {
            return Ok(());
        }
        let _ = window.show().and_then(|()| window.set_focus());
        let _ = app
            .dialog()
            .message(message)
            .title("截图失败")
            .parent(&window)
            .kind(MessageDialogKind::Error)
            .blocking_show();
        if restore_hidden && can_hide {
            window.hide().map_err(|error| error.to_string())?;
        }
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub fn exit_app(app: AppHandle) {
    request_exit(&app);
}
