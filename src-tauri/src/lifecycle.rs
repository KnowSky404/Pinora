use std::{
    sync::{
        atomic::{AtomicBool, Ordering},
        Mutex, TryLockError,
    },
    time::Duration,
};

use serde::Serialize;
use tauri::{
    menu::{CheckMenuItem, Menu, MenuItem, MenuItemKind, Submenu},
    tray::TrayIconBuilder,
    App, AppHandle, Emitter, Manager, State, WebviewWindow,
};
use tauri_plugin_dialog::{DialogExt, MessageDialogKind};

use crate::{
    pin_groups::{PinGroupSnapshot, PinGroups},
    recent, settings, CaptureState,
};

const TRAY_PIN_GROUP_PREFIX: &str = "pinora-pin-group:";

#[derive(Default)]
pub struct Lifecycle {
    tray_available: AtomicBool,
    tray_error: Mutex<Option<String>>,
    tray_pin_groups: Mutex<Option<Submenu<tauri::Wry>>>,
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

fn tray_pin_group_id(id: u32) -> String {
    format!("{TRAY_PIN_GROUP_PREFIX}{id}")
}

fn parse_tray_pin_group_id(id: &str) -> Option<u32> {
    let suffix = id.strip_prefix(TRAY_PIN_GROUP_PREFIX)?;
    let group: u32 = suffix.parse().ok()?;
    (suffix == group.to_string()).then_some(group)
}

fn sync_tray_pin_group_items(
    menu: &Submenu<tauri::Wry>,
    snapshot: &PinGroupSnapshot,
) -> Result<(), String> {
    let mut items = menu.items().map_err(|error| error.to_string())?;
    for position in (0..items.len()).rev() {
        let item = &items[position];
        let id = parse_tray_pin_group_id(item.id().as_ref());
        if item.as_check_menuitem().is_some()
            && snapshot.groups.iter().any(|group| Some(group.id) == id)
        {
            continue;
        }
        menu.remove(item).map_err(|error| error.to_string())?;
        items.remove(position);
    }

    for (position, group) in snapshot.groups.iter().enumerate() {
        let id = tray_pin_group_id(group.id);
        let title = group.title.replace('&', "&&");
        let checked = group.id == snapshot.current_id;
        if let Some(existing) = items.iter().position(|item| item.id().as_ref() == id) {
            let item = items[existing]
                .as_check_menuitem()
                .ok_or("贴图分组菜单项无效。")?;
            item.set_text(&title).map_err(|error| error.to_string())?;
            item.set_checked(checked)
                .map_err(|error| error.to_string())?;
            if existing != position {
                let item = items.remove(existing);
                menu.remove(&item).map_err(|error| error.to_string())?;
                if let Err(error) = menu.insert(&item, position) {
                    return match menu.insert(&item, existing) {
                        Ok(()) => Err(error.to_string()),
                        Err(rollback) => Err(format!("{error}。无法恢复菜单项（{rollback}）。")),
                    };
                }
                items.insert(position, item);
            }
        } else {
            let item =
                CheckMenuItem::with_id(menu.app_handle(), id, &title, true, checked, None::<&str>)
                    .map_err(|error| error.to_string())?;
            menu.insert(&item, position)
                .map_err(|error| error.to_string())?;
            items.insert(position, MenuItemKind::Check(item));
        }
    }
    Ok(())
}

// Call on a worker because menu operations dispatch to the native event loop.
pub(crate) fn refresh_tray_pin_groups(app: &AppHandle) {
    let result = (|| {
        let lifecycle = app.state::<Lifecycle>();
        let menu = lifecycle
            .tray_pin_groups
            .lock()
            .map_err(|_| "贴图分组菜单不可用。")?;
        if let Some(menu) = menu.as_ref().filter(|_| !is_quitting(app)) {
            // Read after waiting for any older refresh, then release group state
            // before dispatching any menu operations to the native event loop.
            let snapshot = crate::image_window::read_pin_groups(app)?;
            sync_tray_pin_group_items(menu, &snapshot)?;
        }
        Ok::<(), String>(())
    })();
    if let Err(error) = result {
        crate::diagnostics::record(&format!("tray.pin_groups.refresh.failed error={error}"));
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
    let restore_temporarily_hidden_pins = MenuItem::with_id(
        app,
        "pinora-restore-temporarily-hidden-pins",
        "显示临时隐藏贴图",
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
    let pin_groups = Submenu::with_id(app, "pinora-pin-groups", "贴图分组", true)
        .map_err(|error| error.to_string())?;
    // Setup runs on the native event loop; read the live group state on the worker below.
    if let Err(error) = sync_tray_pin_group_items(&pin_groups, &PinGroups::default().snapshot()) {
        crate::diagnostics::record(&format!("tray.pin_groups.setup.failed error={error}"));
    }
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
            &restore_temporarily_hidden_pins,
            &restore_offscreen_pins,
            &restore_closed_pin,
            &pin_groups,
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
            | "pinora-restore-temporarily-hidden-pins"
            | "pinora-restore-offscreen-pins"
            | "pinora-restore-closed-pin") => {
                let operation: fn(&AppHandle) -> Result<usize, String> = match id {
                    "pinora-hide-pins" => |app| crate::image_window::set_all_pins_hidden(app, true),
                    "pinora-restore-temporarily-hidden-pins" => {
                        crate::image_window::restore_temporarily_hidden_pins
                    }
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
            id => {
                if let Some(id) = parse_tray_pin_group_id(id) {
                    let app = app.clone();
                    std::thread::spawn(move || {
                        match crate::image_window::switch_pin_group(&app, id) {
                            Ok(_) => {
                                let _ = app.emit_to("main", "pinora://pin-groups-changed", ());
                            }
                            Err(error) => {
                                let _ = app.emit_to("main", "pinora://window-error", error);
                                show_main(&app, false);
                            }
                        }
                        // Check items auto-toggle on click, even when switching fails.
                        refresh_tray_pin_groups(&app);
                    });
                }
            }
        })
        .build(app)
        .map_err(|error| error.to_string())?;
    let lifecycle = app.state::<Lifecycle>();
    if let Ok(mut menu) = lifecycle.tray_pin_groups.lock() {
        *menu = Some(pin_groups);
    } else {
        crate::diagnostics::record("tray.pin_groups.setup.menu_unavailable");
    }
    lifecycle.tray_available.store(true, Ordering::Release);
    let handle = app.handle().clone();
    std::thread::spawn(move || refresh_tray_pin_groups(&handle));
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

#[cfg(test)]
mod tests {
    use super::{parse_tray_pin_group_id, tray_pin_group_id};

    #[test]
    fn only_canonical_tray_pin_group_ids_match() {
        for id in [0, 7, u32::MAX] {
            assert_eq!(parse_tray_pin_group_id(&tray_pin_group_id(id)), Some(id));
        }
        for id in [
            "pinora-pin-groups",
            "pinora-restore-pins",
            "pinora-pin-group:",
            "pinora-pin-group:+1",
            "pinora-pin-group:01",
            "pinora-pin-group:1 ",
            "pinora-pin-group:1:2",
            "pinora-pin-group:4294967296",
        ] {
            assert_eq!(parse_tray_pin_group_id(id), None);
        }
    }
}
