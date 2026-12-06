#[cfg(any(target_os = "windows", target_os = "macos"))]
use pinora_core::selection::{stable_foreground_window, window_selection_rect};
use pinora_core::selection::{ElementWindow, Rect};

pub type ForegroundWindow = ElementWindow;

#[derive(Clone, Default)]
pub struct WindowBounds {
    pub windows: Vec<Rect>,
    pub element_windows: Vec<ElementWindow>,
    pub active_window: Option<Rect>,
}

#[cfg(target_os = "windows")]
pub fn foreground_window() -> Option<ForegroundWindow> {
    use windows::Win32::{
        Foundation::RECT,
        Graphics::Dwm::{DwmGetWindowAttribute, DWMWA_EXTENDED_FRAME_BOUNDS},
        UI::WindowsAndMessaging::{
            GetClassNameW, GetDesktopWindow, GetForegroundWindow, GetShellWindow,
            GetWindowThreadProcessId, IsIconic,
        },
    };

    // SAFETY: only read-only window queries use the borrowed handle and valid output buffers.
    unsafe {
        let window = GetForegroundWindow();
        if window.is_invalid()
            || window == GetDesktopWindow()
            || window == GetShellWindow()
            || IsIconic(window).as_bool()
        {
            return None;
        }
        let mut pid = 0;
        if GetWindowThreadProcessId(window, Some(&mut pid)) == 0
            || pid == 0
            || pid == std::process::id()
        {
            return None;
        }
        let mut class = [0; 128];
        let class_len = GetClassNameW(window, &mut class);
        let class = class.get(..usize::try_from(class_len).ok()?)?;
        if class.is_empty()
            || matches!(
                String::from_utf16_lossy(class).as_str(),
                "Shell_TrayWnd" | "Shell_SecondaryTrayWnd" | "WorkerW" | "Progman"
            )
        {
            return None;
        }
        let mut rect = RECT::default();
        // XCap uses the same DWM frame bounds for visible window selection.
        DwmGetWindowAttribute(
            window,
            DWMWA_EXTENDED_FRAME_BOUNDS,
            (&mut rect as *mut RECT).cast(),
            std::mem::size_of::<RECT>() as u32,
        )
        .ok()?;
        let bounds = window_selection_rect([
            f64::from(rect.left),
            f64::from(rect.top),
            f64::from(rect.right) - f64::from(rect.left),
            f64::from(rect.bottom) - f64::from(rect.top),
        ])?;
        (GetForegroundWindow() == window).then_some(ForegroundWindow {
            pid,
            id: window.0 as u32,
            bounds,
        })
    }
}

#[cfg(target_os = "windows")]
pub fn visible_windows(active: Option<ForegroundWindow>) -> Result<WindowBounds, String> {
    let windows = xcap::Window::all().map_err(|error| error.to_string())?;
    let mut result = Vec::new();
    for window in windows {
        let bounds = (|| {
            let pid = window.pid().ok()?;
            if pid == std::process::id() || window.is_minimized().ok()? {
                return None;
            }
            let bounds = window_selection_rect([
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
    let active_window = active
        .and_then(|before| stable_foreground_window(before, foreground_window()))
        .filter(|target| result.contains(target))
        .map(|target| target.bounds);
    Ok(WindowBounds {
        windows: result.iter().map(|window| window.bounds).collect(),
        element_windows: result,
        active_window,
    })
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn foreground_window() -> Option<ForegroundWindow> {
    None
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn visible_windows(_: Option<ForegroundWindow>) -> Result<WindowBounds, String> {
    Ok(WindowBounds::default())
}

#[cfg(target_os = "macos")]
fn active_application() -> Option<u32> {
    use objc2::rc::autoreleasepool;
    use objc2_app_kit::NSWorkspace;

    autoreleasepool(|_| {
        let application = NSWorkspace::sharedWorkspace().frontmostApplication()?;
        let pid = u32::try_from(application.processIdentifier()).ok()?;
        if pid == 0 || pid == std::process::id() {
            return None;
        }
        // Finder owns the desktop and its file windows. Without AX focus information,
        // its activation alone does not identify a window when the user clicks the desktop.
        if application
            .bundleIdentifier()
            .is_some_and(|identifier| identifier.to_string() == "com.apple.finder")
        {
            return None;
        }
        Some(pid)
    })
}

#[cfg(target_os = "macos")]
pub fn foreground_window() -> Option<ForegroundWindow> {
    let pid = active_application()?;
    let window = normal_windows().ok()?.next()?;
    (window.id != 0 && window.pid == pid && active_application() == Some(pid)).then_some(window)
}

#[cfg(target_os = "macos")]
fn normal_windows() -> Result<impl Iterator<Item = ElementWindow>, String> {
    use objc2_core_foundation::{
        CFArray, CFDictionary, CFNumber, CFRetained, CFString, CFType, CGRect,
    };
    use objc2_core_graphics::{
        kCGWindowBounds, kCGWindowLayer, kCGWindowNumber, kCGWindowOwnerPID,
        CGRectMakeWithDictionaryRepresentation, CGWindowListCopyWindowInfo, CGWindowListOption,
    };
    let snapshot = CGWindowListCopyWindowInfo(
        CGWindowListOption::OptionOnScreenOnly | CGWindowListOption::ExcludeDesktopElements,
        0,
    )
    .ok_or("Could not enumerate visible windows")?;
    // SAFETY: CoreGraphics returns an immutable CFArray of CFDictionary entries with CFString keys and CF object values.
    let snapshot: CFRetained<CFArray<CFDictionary<CFString, CFType>>> =
        unsafe { CFRetained::cast_unchecked(snapshot) };
    Ok((0..snapshot.len()).filter_map(move |index| {
        let window = snapshot.get(index)?;
        // SAFETY: these keys are immutable system-provided CFString constants.
        let (pid, layer, bounds, id) = unsafe {
            (
                kCGWindowOwnerPID,
                kCGWindowLayer,
                kCGWindowBounds,
                kCGWindowNumber,
            )
        };
        let number = |key: &CFString| window.get(key)?.downcast::<CFNumber>().ok()?.as_i64();
        let pid = u32::try_from(number(pid)?).ok()?;
        if pid == 0 || pid == std::process::id() || number(layer)? != 0 {
            return None;
        }
        let bounds = window.get(bounds)?.downcast::<CFDictionary>().ok()?;
        let mut rect = CGRect::default();
        // SAFETY: the checked CFDictionary is immutable; rect is valid writable storage.
        if !unsafe { CGRectMakeWithDictionaryRepresentation(Some(&bounds), &mut rect) } {
            return None;
        }
        Some(ElementWindow {
            pid,
            id: number(id)
                .and_then(|id| u32::try_from(id).ok())
                .unwrap_or(0),
            bounds: window_selection_rect([
                rect.origin.x,
                rect.origin.y,
                rect.size.width,
                rect.size.height,
            ])?,
        })
    }))
}

#[cfg(target_os = "macos")]
pub fn visible_windows(active: Option<ForegroundWindow>) -> Result<WindowBounds, String> {
    let mut windows = normal_windows()?.peekable();
    let active_window = active
        .and_then(|before| stable_foreground_window(before, windows.peek().copied()))
        .filter(|target| active_application() == Some(target.pid))
        .map(|target| target.bounds);
    Ok(WindowBounds {
        windows: windows.take(256).map(|window| window.bounds).collect(),
        element_windows: Vec::new(),
        active_window,
    })
}
