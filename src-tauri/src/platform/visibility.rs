use std::time::Instant;

use tauri::WebviewWindow;

pub struct SelectionVisibility {
    #[cfg(target_os = "windows")]
    hwnd: windows::Win32::Foundation::HWND,
    #[cfg(target_os = "macos")]
    window_number: u32,
}

impl SelectionVisibility {
    #[cfg(target_os = "windows")]
    pub fn observe(window: &WebviewWindow) -> Result<Self, String> {
        use windows::Win32::Foundation::HWND;

        let hwnd = HWND(window.hwnd().map_err(|error| error.to_string())?.0);
        if hwnd.is_invalid() {
            return Err("Could not identify the selection window".into());
        }
        Ok(Self { hwnd })
    }

    #[cfg(target_os = "macos")]
    pub fn observe(window: &WebviewWindow) -> Result<Self, String> {
        use std::{sync::mpsc::sync_channel, time::Duration};

        let (sender, receiver) = sync_channel(1);
        let target = window.clone();
        window
            .run_on_main_thread(move || {
                let number = (|| -> Result<u32, String> {
                    let pointer = target.ns_window().map_err(|error| error.to_string())?;
                    // Tauri owns the NSWindow and the query runs on its native main thread.
                    let native = unsafe { pointer.cast::<objc2_app_kit::NSWindow>().as_ref() }
                        .ok_or("Could not identify the selection window")?;
                    u32::try_from(native.windowNumber())
                        .ok()
                        .filter(|&number| number != 0)
                        .ok_or_else(|| "Could not identify the selection window".into())
                })();
                let _ = sender.send(number);
            })
            .map_err(|error| error.to_string())?;
        receiver
            .recv_timeout(Duration::from_secs(2))
            .map_err(|_| "Selection window lookup timed out".to_owned())?
            .map(|window_number| Self { window_number })
    }

    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    pub fn observe(_window: &WebviewWindow) -> Result<Self, String> {
        Err("Native capture is only supported on Windows and macOS".into())
    }

    #[cfg(target_os = "windows")]
    pub fn wait_until_hidden(&self, deadline: Instant) -> Result<(), String> {
        use windows::Win32::UI::WindowsAndMessaging::IsWindowVisible;

        // A destroyed HWND also reports hidden. The worker has already waited for clear/destruction.
        while unsafe { IsWindowVisible(self.hwnd) }.as_bool() {
            if Instant::now() >= deadline {
                return Err("Selection window is still on screen".into());
            }
            std::thread::sleep(std::time::Duration::from_millis(16));
        }
        wait_for_hidden_window(deadline)?;
        if unsafe { IsWindowVisible(self.hwnd) }.as_bool() {
            return Err("Selection window became visible during capture".into());
        }
        Ok(())
    }

    #[cfg(target_os = "macos")]
    pub fn wait_until_hidden(&self, deadline: Instant) -> Result<(), String> {
        wait_for_macos_hidden(deadline, Some(self.window_number))
    }

    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    pub fn wait_until_hidden(&self, deadline: Instant) -> Result<(), String> {
        wait_for_hidden_window(deadline)
    }
}

#[cfg(target_os = "windows")]
pub fn wait_for_hidden_window(_deadline: Instant) -> Result<(), String> {
    #[link(name = "dwmapi")]
    extern "system" {
        #[link_name = "DwmFlush"]
        fn dwm_flush() -> i32;
    }
    // Wait for pending application compositor updates after the window is hidden.
    let status = unsafe { dwm_flush() };
    if status < 0 {
        return Err(format!(
            "Desktop compositor synchronization failed: {status:#x}"
        ));
    }
    Ok(())
}

#[cfg(target_os = "macos")]
pub fn wait_for_hidden_window(deadline: Instant) -> Result<(), String> {
    wait_for_macos_hidden(deadline, None)
}

#[cfg(target_os = "macos")]
fn wait_for_macos_hidden(deadline: Instant, window_number: Option<u32>) -> Result<(), String> {
    use std::{ffi::c_void, time::Duration};

    #[link(name = "CoreGraphics", kind = "framework")]
    extern "C" {
        #[link_name = "CGWindowListCopyWindowInfo"]
        fn cg_window_list_copy_window_info(option: u32, relative_to: u32) -> *const c_void;
        #[link_name = "kCGWindowOwnerPID"]
        static CG_WINDOW_OWNER_PID: *const c_void;
        #[link_name = "kCGWindowNumber"]
        static CG_WINDOW_NUMBER: *const c_void;
    }
    #[link(name = "CoreFoundation", kind = "framework")]
    extern "C" {
        #[link_name = "CFArrayGetCount"]
        fn cf_array_get_count(array: *const c_void) -> isize;
        #[link_name = "CFArrayGetValueAtIndex"]
        fn cf_array_get_value_at_index(array: *const c_void, index: isize) -> *const c_void;
        #[link_name = "CFDictionaryGetValue"]
        fn cf_dictionary_get_value(dictionary: *const c_void, key: *const c_void) -> *const c_void;
        #[link_name = "CFNumberGetValue"]
        fn cf_number_get_value(number: *const c_void, number_type: i32, value: *mut c_void) -> u8;
        #[link_name = "CFRelease"]
        fn cf_release(value: *const c_void);
    }

    loop {
        // The on-screen window list, window numbers, and owner IDs come from CoreGraphics.
        let visible = unsafe {
            let (key, expected) = match window_number {
                Some(number) => (CG_WINDOW_NUMBER, i64::from(number)),
                None => (CG_WINDOW_OWNER_PID, i64::from(std::process::id())),
            };
            let windows = cg_window_list_copy_window_info(1, 0);
            if windows.is_null() {
                return Err("Could not verify hidden windows; retry capture".into());
            }
            let mut visible = Ok(false);
            for index in 0..cf_array_get_count(windows) {
                let info = cf_array_get_value_at_index(windows, index);
                if info.is_null() {
                    visible = Err("Could not verify hidden windows; retry capture".to_string());
                    break;
                }
                let number = cf_dictionary_get_value(info, key);
                let mut value = 0_i64;
                if number.is_null()
                    || cf_number_get_value(number, 4, (&mut value as *mut i64).cast()) == 0
                {
                    visible = Err("Could not verify hidden windows; retry capture".to_string());
                    break;
                }
                if value == expected {
                    visible = Ok(true);
                    break;
                }
            }
            cf_release(windows);
            visible?
        };
        if !visible {
            return Ok(());
        }
        if Instant::now() >= deadline {
            return Err("Pinora's window is still on screen; retry capture".into());
        }
        std::thread::sleep(Duration::from_millis(16));
    }
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn wait_for_hidden_window(_deadline: Instant) -> Result<(), String> {
    Err("Native capture is only supported on Windows and macOS".into())
}
