use std::{
    sync::{
        atomic::{AtomicBool, Ordering},
        Mutex, TryLockError,
    },
    time::Duration,
};

use pinora_core::capture::{display_at_point, CaptureEngine};
use serde::Serialize;
use tauri::{
    menu::{Menu, MenuItem},
    tray::TrayIconBuilder,
    App, AppHandle, Emitter, Manager, State, WebviewWindow,
};
use tauri_plugin_dialog::{DialogExt, MessageDialogButtons, MessageDialogKind};

use crate::{platform, recent, settings, CaptureState};

#[derive(Default)]
pub struct Lifecycle {
    tray_available: AtomicBool,
    tray_error: Mutex<Option<String>>,
    quitting: AtomicBool,
    allow_exit: AtomicBool,
}

#[derive(Clone, Serialize)]
#[serde(rename_all = "camelCase")]
struct ExternalCapture {
    kind: &'static str,
    display_id: Option<u32>,
    restore_hidden: bool,
    requires_confirmation: bool,
    preview_revision: String,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct RuntimeStatus {
    tray_available: bool,
    tray_error: Option<String>,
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
    let region = MenuItem::with_id(app, "pinora-region", "区域截图", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let current = MenuItem::with_id(app, "pinora-current", "截取当前屏幕", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let open = MenuItem::with_id(app, "pinora-open", "打开主窗口", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let settings = MenuItem::with_id(app, "pinora-settings", "设置", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let quit = MenuItem::with_id(app, "pinora-quit", "退出", true, None::<&str>)
        .map_err(|error| error.to_string())?;
    let menu = Menu::with_items(app, &[&region, &current, &open, &settings, &quit])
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
            "pinora-region" => request_capture(app, false),
            "pinora-current" => request_capture(app, true),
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

fn show_main(app: &AppHandle, settings: bool) {
    let app = app.clone();
    std::thread::spawn(move || {
        if let Some(window) = app.get_webview_window("main") {
            if window.show().and_then(|()| window.set_focus()).is_ok() && settings {
                let _ = app.emit_to("main", "pinora://open-settings", ());
            }
        }
    });
}

pub fn request_capture(app: &AppHandle, current_screen: bool) {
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
        if is_quitting(&app) {
            return;
        }
        let Some(window) = app.get_webview_window("main") else {
            return;
        };
        let was_hidden = !window.is_visible().unwrap_or(true);
        let check = match recent::check_locked(&app, &capture) {
            Ok(check) => check,
            Err(_) => return,
        };
        drop(guard);
        let requires_confirmation = check.required;
        if requires_confirmation && window.show().and_then(|()| window.set_focus()).is_err() {
            return;
        }
        let target = if current_screen {
            match platform::NativeCapture.displays() {
                Ok(displays) => display_at_point(&displays, platform::cursor_position().ok()),
                Err(error) => {
                    let _ = window.show().and_then(|()| window.set_focus());
                    let _ = app
                        .dialog()
                        .message(error)
                        .title("无法读取显示器")
                        .parent(&window)
                        .kind(MessageDialogKind::Error)
                        .blocking_show();
                    if was_hidden {
                        let _ = window.hide();
                    }
                    return;
                }
            }
        } else {
            None
        };
        if current_screen && target.is_none() {
            let _ = window.show().and_then(|()| window.set_focus());
            let _ = app
                .dialog()
                .message("没有可用的显示器，请刷新后重试。")
                .title("无法截图")
                .parent(&window)
                .kind(MessageDialogKind::Error)
                .blocking_show();
            if was_hidden {
                let _ = window.hide();
            }
            return;
        }
        let event = ExternalCapture {
            kind: if current_screen { "display" } else { "region" },
            display_id: target,
            restore_hidden: was_hidden,
            requires_confirmation,
            preview_revision: check.revision,
        };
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
        let recent = app.state::<recent::RecentState>();
        let _transition = recent.lock_transition();
        let unsaved = match recent::required_locked(&app, &capture) {
            Ok(unsaved) => unsaved,
            Err(_) => {
                lifecycle.quitting.store(false, Ordering::Release);
                return;
            }
        };
        if unsaved {
            let Some(window) = app.get_webview_window("main") else {
                lifecycle.quitting.store(false, Ordering::Release);
                return;
            };
            let was_visible = window.is_visible().unwrap_or(true);
            if window.show().and_then(|()| window.set_focus()).is_err() {
                lifecycle.quitting.store(false, Ordering::Release);
                return;
            }
            let confirmed = app
                .dialog()
                .message("退出会丢弃尚未保存的截图。确定退出？")
                .title("退出 Pinora")
                .parent(&window)
                .kind(MessageDialogKind::Warning)
                .buttons(MessageDialogButtons::OkCancel)
                .blocking_show();
            if !confirmed {
                if !was_visible {
                    let _ = window.hide();
                }
                lifecycle.quitting.store(false, Ordering::Release);
                return;
            }
        }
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
