#[cfg(target_os = "windows")]
pub fn has_owned_dialog(window: &tauri::Window) -> Result<bool, String> {
    use windows::Win32::{
        Foundation::HWND,
        UI::{
            Input::KeyboardAndMouse::IsWindowEnabled,
            WindowsAndMessaging::{GetLastActivePopup, IsWindowVisible},
        },
    };
    let hwnd = HWND(window.hwnd().map_err(|error| error.to_string())?.0);
    // Modal owners are disabled before focus moves; the popup also covers activation transitions.
    Ok(unsafe {
        let popup = GetLastActivePopup(hwnd);
        !IsWindowEnabled(hwnd).as_bool() || (popup != hwnd && IsWindowVisible(popup).as_bool())
    })
}

#[cfg(target_os = "macos")]
pub fn has_owned_dialog(window: &tauri::Window) -> Result<bool, String> {
    let pointer = window.ns_window().map_err(|error| error.to_string())?;
    if pointer.is_null() {
        return Err("无法获取原生窗口。".into());
    }
    // Tauri owns this NSWindow, and focus handling runs on the native main thread.
    let native = unsafe { &*pointer.cast::<objc2_app_kit::NSWindow>() };
    Ok(native.attachedSheet().is_some())
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn has_owned_dialog(_window: &tauri::Window) -> Result<bool, String> {
    Ok(false)
}
