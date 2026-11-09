#[cfg(target_os = "macos")]
pub fn token() -> Result<u64, String> {
    // shortcut: focus loss is only a partial lock safeguard, replace when a supported lock-state API is available.
    Ok(0)
}

#[cfg(target_os = "windows")]
mod windows_session {
    use std::{
        sync::{
            atomic::{AtomicBool, AtomicU64, Ordering},
            mpsc::sync_channel,
            OnceLock,
        },
        time::Duration,
    };
    use windows::{
        core::{w, PCWSTR, PWSTR},
        Win32::{
            Foundation::{HINSTANCE, HWND, LPARAM, LRESULT, WPARAM},
            System::{
                LibraryLoader::GetModuleHandleW,
                RemoteDesktop::{
                    WTSActive, WTSFreeMemory, WTSQuerySessionInformationW,
                    WTSRegisterSessionNotification, WTSSessionInfoEx,
                    WTSUnRegisterSessionNotification, NOTIFY_FOR_THIS_SESSION, WTSINFOEXW,
                    WTS_CURRENT_SESSION, WTS_SESSIONSTATE_UNLOCK,
                },
            },
            UI::WindowsAndMessaging::{
                CreateWindowExW, DefWindowProcW, DestroyWindow, DispatchMessageW, GetMessageW,
                PostQuitMessage, RegisterClassW, TranslateMessage, MSG, WINDOW_EX_STYLE,
                WINDOW_STYLE, WM_DESTROY, WM_WTSSESSION_CHANGE, WNDCLASSW,
            },
        },
    };

    static WATCHER: OnceLock<Result<(), String>> = OnceLock::new();
    static ALIVE: AtomicBool = AtomicBool::new(false);
    static GENERATION: AtomicU64 = AtomicU64::new(0);

    unsafe extern "system" fn window_proc(
        hwnd: HWND,
        message: u32,
        wparam: WPARAM,
        lparam: LPARAM,
    ) -> LRESULT {
        if message == WM_WTSSESSION_CHANGE {
            GENERATION.fetch_add(1, Ordering::AcqRel);
        }
        if message == WM_DESTROY {
            // SAFETY: hwnd is the registered watcher window, and this is its destroy callback.
            let _ = unsafe { WTSUnRegisterSessionNotification(hwnd) };
            // SAFETY: PostQuitMessage affects only this watcher's message loop.
            unsafe { PostQuitMessage(0) };
            return LRESULT(0);
        }
        // SAFETY: unhandled messages are forwarded with the parameters supplied by Windows.
        unsafe { DefWindowProcW(hwnd, message, wparam, lparam) }
    }

    fn start() -> Result<(), String> {
        let (sender, receiver) = sync_channel(1);
        std::thread::spawn(move || {
            let create = || -> Result<HWND, String> {
                // SAFETY: a null name requests the current executable module.
                let module = unsafe { GetModuleHandleW(PCWSTR::null()) }
                    .map_err(|error| error.to_string())?;
                let instance = HINSTANCE(module.0);
                let class = w!("PinoraSessionWatcher");
                let definition = WNDCLASSW {
                    lpfnWndProc: Some(window_proc),
                    hInstance: instance,
                    lpszClassName: class,
                    ..Default::default()
                };
                // SAFETY: definition contains a static class name and a valid callback.
                if unsafe { RegisterClassW(&definition) } == 0 {
                    return Err(std::io::Error::last_os_error().to_string());
                }
                // SAFETY: the registered class and instance remain valid for this process.
                let window = unsafe {
                    CreateWindowExW(
                        WINDOW_EX_STYLE(0),
                        class,
                        w!(""),
                        WINDOW_STYLE(0),
                        0,
                        0,
                        0,
                        0,
                        None,
                        None,
                        Some(instance),
                        None,
                    )
                }
                .map_err(|error| error.to_string())?;
                // SAFETY: window is a live hidden window on this message-loop thread.
                if let Err(error) =
                    unsafe { WTSRegisterSessionNotification(window, NOTIFY_FOR_THIS_SESSION) }
                {
                    let _ = unsafe { DestroyWindow(window) };
                    return Err(error.to_string());
                }
                Ok(window)
            };
            let window = match create() {
                Ok(window) => window,
                Err(error) => {
                    let _ = sender.send(Err(error));
                    return;
                }
            };
            ALIVE.store(true, Ordering::Release);
            if sender.send(Ok(())).is_err() {
                // SAFETY: this thread created and owns the window.
                let _ = unsafe { DestroyWindow(window) };
                ALIVE.store(false, Ordering::Release);
                return;
            }
            let mut message = MSG::default();
            // SAFETY: message is writable and this thread owns the watcher's message queue.
            while unsafe { GetMessageW(&mut message, None, 0, 0) }.0 > 0 {
                // SAFETY: message was returned by GetMessageW for this thread.
                unsafe {
                    let _ = TranslateMessage(&message);
                    let _ = DispatchMessageW(&message);
                }
            }
            ALIVE.store(false, Ordering::Release);
            GENERATION.fetch_add(1, Ordering::AcqRel);
            // SAFETY: destroy the window on its owning thread if the loop ended unexpectedly.
            let _ = unsafe { DestroyWindow(window) };
        });
        receiver
            .recv_timeout(Duration::from_secs(10))
            .map_err(|_| "Could not start the desktop session monitor".to_string())?
            .map_err(|error| format!("Could not monitor the desktop session: {error}"))
    }

    fn ensure_unlocked() -> Result<(), String> {
        let mut buffer = PWSTR::null();
        let mut bytes = 0_u32;
        // SAFETY: output pointers refer to writable storage, and WTS allocates the returned buffer.
        let result = unsafe {
            WTSQuerySessionInformationW(
                None,
                WTS_CURRENT_SESSION,
                WTSSessionInfoEx,
                &mut buffer,
                &mut bytes,
            )
        };
        if let Err(error) = result {
            if !buffer.is_null() {
                // SAFETY: any non-null buffer returned by WTS is released by WTSFreeMemory.
                unsafe { WTSFreeMemory(buffer.0.cast()) };
            }
            return Err(format!("Could not verify the desktop session: {error}"));
        }
        let buffer = scopeguard::guard(buffer, |buffer| {
            if !buffer.is_null() {
                // SAFETY: this buffer is owned by WTS and is released exactly once here.
                unsafe { WTSFreeMemory(buffer.0.cast()) };
            }
        });
        if buffer.is_null() || (bytes as usize) < std::mem::size_of::<WTSINFOEXW>() {
            return Err("Could not verify the desktop session".into());
        }
        // SAFETY: WTS returned an aligned buffer large enough for WTSINFOEXW.
        let info = unsafe { &*buffer.0.cast::<WTSINFOEXW>() };
        if info.Level != 1 {
            return Err("Unsupported desktop session information".into());
        }
        // SAFETY: Level 1 identifies the active union field returned by Windows.
        let level = unsafe { info.Data.WTSInfoExLevel1 };
        if level.SessionState != WTSActive || level.SessionFlags != WTS_SESSIONSTATE_UNLOCK as i32 {
            return Err("The desktop session is locked or inactive; unlock it and retry".into());
        }
        Ok(())
    }

    pub fn token() -> Result<u64, String> {
        WATCHER.get_or_init(start).as_ref().map_err(Clone::clone)?;
        if !ALIVE.load(Ordering::Acquire) {
            return Err("Desktop session monitor stopped; restart Pinora".into());
        }
        let before = GENERATION.load(Ordering::Acquire);
        ensure_unlocked()?;
        let after = GENERATION.load(Ordering::Acquire);
        if !ALIVE.load(Ordering::Acquire) || before != after {
            return Err("The desktop session changed; retry capture".into());
        }
        Ok(after)
    }
}

#[cfg(target_os = "windows")]
pub use windows_session::token;
