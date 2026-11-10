use tauri::WebviewWindow;

#[cfg(any(target_os = "windows", target_os = "macos"))]
pub fn disable_window_animations(window: &WebviewWindow) -> Result<(), String> {
    let (sender, receiver) = std::sync::mpsc::sync_channel(1);
    let target = window.clone();
    window
        .run_on_main_thread(move || {
            let _ = sender.send(disable_on_main_thread(&target));
        })
        .map_err(|error| format!("无法配置窗口动画：{error}"))?;
    receiver
        .recv_timeout(std::time::Duration::from_secs(5))
        .map_err(|_| "配置窗口动画超时。".to_string())?
}

#[cfg(target_os = "windows")]
fn disable_on_main_thread(window: &WebviewWindow) -> Result<(), String> {
    use windows::Win32::{
        Foundation::HWND,
        Graphics::Dwm::{DwmSetWindowAttribute, DWMWA_TRANSITIONS_FORCEDISABLED},
    };

    let hwnd = window.hwnd().map_err(|error| error.to_string())?;
    let disabled = 1_i32;
    // The HWND is kept alive by the cloned window and used on its event-loop thread.
    unsafe {
        DwmSetWindowAttribute(
            HWND(hwnd.0),
            DWMWA_TRANSITIONS_FORCEDISABLED,
            (&disabled as *const i32).cast(),
            std::mem::size_of::<i32>() as u32,
        )
    }
    .map_err(|error| format!("无法关闭窗口动画：{error}"))
}

#[cfg(target_os = "macos")]
fn disable_on_main_thread(window: &WebviewWindow) -> Result<(), String> {
    use objc2_app_kit::{NSWindow, NSWindowAnimationBehavior};

    let pointer = window.ns_window().map_err(|error| error.to_string())?;
    if pointer.is_null() {
        return Err("无法获取原生窗口。".into());
    }
    // Tauri supplied the NSWindow and this callback runs on its main thread.
    let native = unsafe { &*pointer.cast::<NSWindow>() };
    native.setAnimationBehavior(NSWindowAnimationBehavior::None);
    if native.animationBehavior() != NSWindowAnimationBehavior::None {
        return Err("无法关闭窗口动画。".into());
    }
    Ok(())
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn disable_window_animations(_window: &WebviewWindow) -> Result<(), String> {
    Ok(())
}
