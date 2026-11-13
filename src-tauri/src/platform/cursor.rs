#[cfg(target_os = "windows")]
pub fn cursor_position() -> Result<[i64; 2], String> {
    use windows::Win32::{Foundation::POINT, UI::WindowsAndMessaging::GetPhysicalCursorPos};
    let mut point = POINT::default();
    // SAFETY: point is valid writable storage for the synchronous system call.
    unsafe { GetPhysicalCursorPos(&mut point) }.map_err(|error| error.to_string())?;
    Ok([i64::from(point.x), i64::from(point.y)])
}

#[cfg(target_os = "macos")]
pub fn cursor_position() -> Result<[i64; 2], String> {
    use objc2_core_graphics::CGEvent;
    let event = CGEvent::new(None).ok_or("Could not read the current cursor position")?;
    let point = CGEvent::location(Some(&event));
    if !point.x.is_finite() || !point.y.is_finite() {
        return Err("Invalid cursor position".into());
    }
    Ok([point.x.round() as i64, point.y.round() as i64])
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn cursor_position() -> Result<[i64; 2], String> {
    Err("Native capture is only supported on Windows and macOS".into())
}

#[cfg(target_os = "windows")]
pub fn pointer_is_down() -> bool {
    use windows::Win32::UI::{
        Input::KeyboardAndMouse::{GetAsyncKeyState, VK_LBUTTON, VK_RBUTTON},
        WindowsAndMessaging::{GetSystemMetrics, SM_SWAPBUTTON},
    };
    // SAFETY: these read-only queries take system constants and no pointers.
    unsafe {
        let primary = if GetSystemMetrics(SM_SWAPBUTTON) != 0 {
            VK_RBUTTON
        } else {
            VK_LBUTTON
        };
        GetAsyncKeyState(i32::from(primary.0)) < 0
    }
}
#[cfg(target_os = "macos")]
pub fn pointer_is_down() -> bool {
    use objc2_core_graphics::{CGEventSource, CGEventSourceStateID, CGMouseButton};
    CGEventSource::button_state(
        CGEventSourceStateID::CombinedSessionState,
        CGMouseButton::Left,
    )
}
#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn pointer_is_down() -> bool {
    false
}
