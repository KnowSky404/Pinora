use pinora_core::selection::Rect;

#[derive(Debug, PartialEq)]
pub(crate) struct ScrollTarget {
    id: u64,
    pid: u32,
    bounds: [f64; 4],
}

pub(crate) fn scroll_target(area: Rect) -> Result<ScrollTarget, String> {
    let area = [
        area.x as f64,
        area.y as f64,
        area.x as f64 + f64::from(area.width),
        area.y as f64 + f64::from(area.height),
    ];
    let (window, eligible) = first_window(area)?.ok_or("所选区域内找不到可见目标窗口。")?;
    let [left, top, right, bottom] = window.bounds;
    if !eligible
        || window.pid == std::process::id()
        || left > area[0]
        || top > area[1]
        || right < area[2]
        || bottom < area[3]
    {
        return Err("滚动截图需要一个完整覆盖选区且未被遮挡的目标窗口。".into());
    }
    Ok(window)
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn intersects(area: [f64; 4], bounds: [f64; 4]) -> bool {
    let [left, top, right, bottom] = bounds;
    left < right
        && top < bottom
        && left < area[2]
        && top < area[3]
        && right > area[0]
        && bottom > area[1]
}

#[cfg(target_os = "windows")]
fn first_window(area: [f64; 4]) -> Result<Option<(ScrollTarget, bool)>, String> {
    use windows::Win32::{
        Foundation::RECT,
        Graphics::Dwm::{DwmGetWindowAttribute, DWMWA_CLOAKED, DWMWA_EXTENDED_FRAME_BOUNDS},
        UI::WindowsAndMessaging::{
            GetTopWindow, GetWindow, GetWindowRect, GetWindowThreadProcessId, IsIconic,
            IsWindowVisible, GW_HWNDNEXT,
        },
    };

    // SAFETY: no parent means the topmost top-level window in this desktop.
    let mut next = unsafe { GetTopWindow(None) }.ok();
    // Bound the traversal in case live changes to the Z order reintroduce a seen window.
    for _ in 0..4096 {
        let Some(hwnd) = next else {
            return Ok(None);
        };
        // SAFETY: hwnd came from the window manager. The queries tolerate stale handles.
        next = unsafe { GetWindow(hwnd, GW_HWNDNEXT) }.ok();
        if unsafe { !IsWindowVisible(hwnd).as_bool() || IsIconic(hwnd).as_bool() } {
            continue;
        }
        let mut cloaked = 0_u32;
        let mut rect = RECT::default();
        // SAFETY: both attributes write into appropriately sized stack storage.
        unsafe {
            if DwmGetWindowAttribute(
                hwnd,
                DWMWA_CLOAKED,
                (&mut cloaked as *mut u32).cast(),
                size_of::<u32>() as u32,
            )
            .is_ok()
                && cloaked != 0
            {
                continue;
            }
            if DwmGetWindowAttribute(
                hwnd,
                DWMWA_EXTENDED_FRAME_BOUNDS,
                (&mut rect as *mut RECT).cast(),
                size_of::<RECT>() as u32,
            )
            .is_err()
                && GetWindowRect(hwnd, &mut rect).is_err()
            {
                return Err("无法核实目标窗口是否被遮挡。".into());
            }
        }
        let bounds = [rect.left, rect.top, rect.right, rect.bottom].map(f64::from);
        if !intersects(area, bounds) {
            continue;
        }
        let mut pid = 0;
        // SAFETY: pid refers to writable stack storage. An invalid window returns zero.
        let thread = unsafe { GetWindowThreadProcessId(hwnd, Some(&mut pid)) };
        if thread == 0 || pid == 0 {
            return Err("目标窗口不可用。".into());
        }
        return Ok(Some((
            ScrollTarget {
                id: hwnd.0 as usize as u64,
                pid,
                bounds,
            },
            true,
        )));
    }
    Err("无法核实目标窗口是否被遮挡。".into())
}

#[cfg(target_os = "macos")]
fn first_window(area: [f64; 4]) -> Result<Option<(ScrollTarget, bool)>, String> {
    use objc2_core_foundation::{
        CFArray, CFDictionary, CFNumber, CFRetained, CFString, CFType, CGRect,
    };
    use objc2_core_graphics::{
        kCGWindowAlpha, kCGWindowBounds, kCGWindowLayer, kCGWindowNumber, kCGWindowOwnerPID,
        CGRectMakeWithDictionaryRepresentation, CGWindowListCopyWindowInfo, CGWindowListOption,
    };

    let windows = CGWindowListCopyWindowInfo(
        CGWindowListOption::OptionOnScreenOnly | CGWindowListOption::ExcludeDesktopElements,
        0,
    )
    .ok_or("无法核实目标窗口是否被遮挡。")?;
    // SAFETY: CoreGraphics documents an immutable CFArray of CFDictionary entries with CFString keys.
    let windows: CFRetained<CFArray<CFDictionary<CFString, CFType>>> =
        unsafe { CFRetained::cast_unchecked(windows) };
    // SAFETY: CoreGraphics provides immutable CFString constants for these metadata keys.
    let (alpha, bounds, layer, id, pid) = unsafe {
        (
            kCGWindowAlpha,
            kCGWindowBounds,
            kCGWindowLayer,
            kCGWindowNumber,
            kCGWindowOwnerPID,
        )
    };
    // The on-screen list is ordered from front to back.
    for index in 0..windows.len() {
        let window = windows.get(index).ok_or("无法读取目标窗口。")?;
        let number = |key: &CFString| window.get(key)?.downcast::<CFNumber>().ok();
        if number(alpha).and_then(|value| value.as_f64()) == Some(0.0) {
            continue;
        }
        let dictionary = window
            .get(bounds)
            .and_then(|value| value.downcast::<CFDictionary>().ok())
            .ok_or("无法核实目标窗口是否被遮挡。")?;
        let mut rect = CGRect::default();
        // SAFETY: dictionary is an immutable CFDictionary and rect is valid writable storage.
        if !unsafe { CGRectMakeWithDictionaryRepresentation(Some(&dictionary), &mut rect) } {
            return Err("无法核实目标窗口是否被遮挡。".into());
        }
        let bounds = [
            rect.origin.x,
            rect.origin.y,
            rect.origin.x + rect.size.width,
            rect.origin.y + rect.size.height,
        ];
        if !bounds.iter().all(|value| value.is_finite()) {
            return Err("无法核实目标窗口是否被遮挡。".into());
        }
        if !intersects(area, bounds) {
            continue;
        }
        let identifier = |key| {
            number(key)
                .and_then(|value| value.as_i64())
                .and_then(|value| u32::try_from(value).ok())
                .filter(|value| *value != 0)
                .ok_or("目标窗口不可用。")
        };
        return Ok(Some((
            ScrollTarget {
                id: u64::from(identifier(id)?),
                pid: identifier(pid)?,
                bounds,
            },
            number(layer).and_then(|value| value.as_i64()) == Some(0),
        )));
    }
    Ok(None)
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
fn first_window(_area: [f64; 4]) -> Result<Option<(ScrollTarget, bool)>, String> {
    Err("滚动截图目前支持 Windows 和 macOS。".into())
}
