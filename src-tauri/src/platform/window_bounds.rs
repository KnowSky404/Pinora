use pinora_core::selection::{ElementWindow, Rect};

#[cfg(target_os = "windows")]
pub fn visible_windows() -> Result<(Vec<Rect>, Vec<ElementWindow>), String> {
    let windows = xcap::Window::all().map_err(|error| error.to_string())?;
    let mut result = Vec::new();
    for window in windows {
        let bounds = (|| {
            let pid = window.pid().ok()?;
            if pid == std::process::id() || window.is_minimized().ok()? {
                return None;
            }
            let bounds = pinora_core::selection::window_selection_rect([
                f64::from(window.x().ok()?),
                f64::from(window.y().ok()?),
                f64::from(window.width().ok()?),
                f64::from(window.height().ok()?),
            ])?;
            Some(ElementWindow {
                id: window.id().ok()?,
                pid,
                bounds,
            })
        })();
        if let Some(bounds) = bounds {
            result.push(bounds);
            if result.len() == 256 {
                break;
            }
        }
    }
    Ok((result.iter().map(|window| window.bounds).collect(), result))
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn visible_windows() -> Result<(Vec<Rect>, Vec<ElementWindow>), String> {
    Ok((Vec::new(), Vec::new()))
}

#[cfg(target_os = "macos")]
pub fn visible_windows() -> Result<(Vec<Rect>, Vec<ElementWindow>), String> {
    use objc2_core_foundation::{
        CFArray, CFDictionary, CFNumber, CFRetained, CFString, CFType, CGRect,
    };
    use objc2_core_graphics::{
        kCGWindowBounds, kCGWindowLayer, kCGWindowOwnerPID, CGRectMakeWithDictionaryRepresentation,
        CGWindowListCopyWindowInfo, CGWindowListOption,
    };
    let snapshot = CGWindowListCopyWindowInfo(
        CGWindowListOption::OptionOnScreenOnly | CGWindowListOption::ExcludeDesktopElements,
        0,
    )
    .ok_or("Could not enumerate visible windows")?;
    // SAFETY: CoreGraphics returns an immutable CFArray of CFDictionary entries with CFString keys and CF object values.
    let snapshot: CFRetained<CFArray<CFDictionary<CFString, CFType>>> =
        unsafe { CFRetained::cast_unchecked(snapshot) };
    let mut result = Vec::new();
    for index in 0..snapshot.len() {
        let rect = (|| {
            let window = snapshot.get(index)?;
            // SAFETY: these keys are immutable system-provided CFString constants.
            let (pid, layer, bounds) =
                unsafe { (kCGWindowOwnerPID, kCGWindowLayer, kCGWindowBounds) };
            if window.get(pid)?.downcast::<CFNumber>().ok()?.as_i64()?
                == i64::from(std::process::id())
                || window.get(layer)?.downcast::<CFNumber>().ok()?.as_i64()? != 0
            {
                return None;
            }
            let bounds = window.get(bounds)?.downcast::<CFDictionary>().ok()?;
            let mut rect = CGRect::default();
            // SAFETY: the checked CFDictionary is immutable; rect is valid writable storage.
            if !unsafe { CGRectMakeWithDictionaryRepresentation(Some(&bounds), &mut rect) } {
                return None;
            }
            pinora_core::selection::window_selection_rect([
                rect.origin.x,
                rect.origin.y,
                rect.size.width,
                rect.size.height,
            ])
        })();
        if let Some(rect) = rect {
            result.push(rect);
            if result.len() == 256 {
                break;
            }
        }
    }
    Ok((result, Vec::new()))
}
