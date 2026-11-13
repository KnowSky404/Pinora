use pinora_core::selection::Rect;

#[cfg(any(target_os = "windows", target_os = "macos"))]
pub fn visible_windows() -> Result<Vec<Rect>, String> {
    let windows = xcap::Window::all().map_err(|error| error.to_string())?;
    let mut result = Vec::new();
    for window in windows {
        let bounds = (|| {
            if window.pid().ok()? == std::process::id() || window.is_minimized().ok()? {
                return None;
            }
            Some(Rect {
                x: i64::from(window.x().ok()?),
                y: i64::from(window.y().ok()?),
                width: window.width().ok()?,
                height: window.height().ok()?,
            })
        })();
        if let Some(bounds) = bounds.filter(|rect| rect.width > 1 && rect.height > 1) {
            result.push(bounds);
            if result.len() == 256 {
                break;
            }
        }
    }
    Ok(result)
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn visible_windows() -> Result<Vec<Rect>, String> {
    Ok(Vec::new())
}
