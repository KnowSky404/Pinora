use std::time::Instant;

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
    use std::{ffi::c_void, time::Duration};

    #[link(name = "CoreGraphics", kind = "framework")]
    extern "C" {
        #[link_name = "CGWindowListCopyWindowInfo"]
        fn cg_window_list_copy_window_info(option: u32, relative_to: u32) -> *const c_void;
        #[link_name = "kCGWindowOwnerPID"]
        static CG_WINDOW_OWNER_PID: *const c_void;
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
        // The on-screen window list and its owner IDs are supplied by CoreGraphics.
        let visible = unsafe {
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
                let owner = cf_dictionary_get_value(info, CG_WINDOW_OWNER_PID);
                let mut pid = 0_i32;
                if owner.is_null()
                    || cf_number_get_value(owner, 3, (&mut pid as *mut i32).cast()) == 0
                {
                    visible = Err("Could not verify hidden windows; retry capture".to_string());
                    break;
                }
                if pid == std::process::id() as i32 {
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
