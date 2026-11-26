#[cfg(target_os = "windows")]
mod native {
    use std::{
        os::windows::io::{AsRawHandle, FromRawHandle, OwnedHandle},
        sync::Arc,
    };

    use tauri::{AppHandle, Manager};
    use windows::{
        core::HSTRING,
        Win32::{
            Foundation::{GetLastError, ERROR_ALREADY_EXISTS, HANDLE, WAIT_OBJECT_0},
            System::Threading::{
                CreateEventW, CreateMutexW, SetEvent, WaitForSingleObject, INFINITE,
            },
        },
    };

    pub struct InstanceGuard {
        _mutex: OwnedHandle,
        activation: Arc<OwnedHandle>,
    }

    pub fn acquire(background: bool) -> Result<Option<InstanceGuard>, String> {
        // An old and a new Pinora must not open the shared profile simultaneously.
        acquire_named(&format!("Local\\{}", crate::PROFILE_DIRECTORY), background)
    }

    fn acquire_named(prefix: &str, background: bool) -> Result<Option<InstanceGuard>, String> {
        let event_name = HSTRING::from(format!("{prefix}.activate"));
        let mutex_name = HSTRING::from(format!("{prefix}.instance"));
        // Create the event first so a second launch during setup cannot lose its activation.
        let event = unsafe { CreateEventW(None, false, false, &event_name) }
            .map_err(|error| format!("无法创建应用唤醒事件：{error}"))?;
        // SAFETY: each successful creation returns a uniquely owned, closable kernel handle.
        let event = unsafe { OwnedHandle::from_raw_handle(event.0) };
        let mutex = unsafe { CreateMutexW(None, false, &mutex_name) }
            .map_err(|error| format!("无法检查应用实例：{error}"))?;
        // SAFETY: read immediately after CreateMutexW, before another system call changes it.
        let existing = unsafe { GetLastError() } == ERROR_ALREADY_EXISTS;
        let mutex = unsafe { OwnedHandle::from_raw_handle(mutex.0) };
        if existing {
            if background {
                return Ok(None);
            }
            // SAFETY: the event handle remains live for this notification.
            unsafe { SetEvent(HANDLE(event.as_raw_handle())) }
                .map_err(|error| format!("无法唤醒已运行的 Pinora：{error}"))?;
            crate::diagnostics::record("instance.secondary.notified");
            return Ok(None);
        }
        crate::diagnostics::record("instance.primary");
        Ok(Some(InstanceGuard {
            _mutex: mutex,
            activation: Arc::new(event),
        }))
    }

    impl InstanceGuard {
        pub fn listen(&self, app: &AppHandle) -> Result<(), String> {
            let event = self.activation.clone();
            let app = app.clone();
            std::thread::Builder::new()
                .name("pinora-instance-activation".into())
                .spawn(move || loop {
                    // SAFETY: the Arc keeps this event live while the listener waits.
                    if unsafe { WaitForSingleObject(HANDLE(event.as_raw_handle()), INFINITE) }
                        != WAIT_OBJECT_0
                    {
                        crate::diagnostics::record("instance.activation.failed");
                        break;
                    }
                    if crate::lifecycle::is_quitting(&app) {
                        break;
                    }
                    if let Some(window) = app.get_webview_window("main") {
                        if let Err(error) = window
                            .unminimize()
                            .and_then(|()| window.show())
                            .and_then(|()| window.set_focus())
                        {
                            eprintln!("Cannot activate Pinora: {error}");
                        }
                    }
                })
                .map_err(|error| format!("无法监听应用唤醒事件：{error}"))?;
            Ok(())
        }
    }

    #[cfg(test)]
    mod tests {
        use super::*;
        use std::time::{SystemTime, UNIX_EPOCH};

        #[test]
        fn duplicate_notifies_owner_and_guard_release_allows_restart() {
            let name = format!(
                "Local\\pinora-instance-test-{}-{}",
                std::process::id(),
                SystemTime::now()
                    .duration_since(UNIX_EPOCH)
                    .unwrap()
                    .as_nanos()
            );
            let first = acquire_named(&name, false).unwrap().unwrap();
            assert!(acquire_named(&name, false).unwrap().is_none());
            // SAFETY: the first guard owns the event throughout this nonblocking check.
            assert_eq!(
                unsafe { WaitForSingleObject(HANDLE(first.activation.as_raw_handle()), 0) },
                WAIT_OBJECT_0
            );
            assert!(acquire_named(&name, true).unwrap().is_none());
            // SAFETY: the same live handle must stay unsignaled for a background launch.
            assert_ne!(
                unsafe { WaitForSingleObject(HANDLE(first.activation.as_raw_handle()), 0) },
                WAIT_OBJECT_0
            );
            drop(first);
            assert!(acquire_named(&name, false).unwrap().is_some());
        }
    }
}

#[cfg(target_os = "windows")]
pub use native::acquire;

#[cfg(target_os = "macos")]
pub struct InstanceGuard {
    _lock: Option<std::fs::File>,
}

#[cfg(target_os = "macos")]
pub fn acquire(background: bool) -> Result<Option<InstanceGuard>, String> {
    let result = std::env::home_dir()
        .filter(|home| home.is_absolute())
        .ok_or_else(|| "无法找到 Pinora 的用户目录。".to_owned())
        .and_then(|home| {
            let directory = home
                .join("Library/Application Support")
                .join(crate::PROFILE_DIRECTORY);
            lock_macos_profile(&directory)
        });
    match result {
        // A manual Launch Services start can still show storage recovery controls.
        Err(error) if !background => {
            crate::diagnostics::record(&format!("instance.lock.failed error={error}"));
            Ok(Some(InstanceGuard { _lock: None }))
        }
        result => result,
    }
}

#[cfg(target_os = "macos")]
fn lock_macos_profile(directory: &std::path::Path) -> Result<Option<InstanceGuard>, String> {
    use std::{
        fs::{self, OpenOptions, TryLockError},
        os::unix::fs::OpenOptionsExt,
    };

    fs::create_dir_all(directory)
        .map_err(|error| format!("无法访问 Pinora 的用户目录：{error}"))?;
    // Leave the file in place so concurrent launches always lock the same inode.
    let file = OpenOptions::new()
        .read(true)
        .write(true)
        .create(true)
        .truncate(false)
        .mode(0o600)
        .open(directory.join(".instance.lock"))
        .map_err(|error| format!("无法打开 Pinora 单实例锁：{error}"))?;
    match file.try_lock() {
        Ok(()) => Ok(Some(InstanceGuard { _lock: Some(file) })),
        Err(TryLockError::WouldBlock) => Ok(None),
        Err(TryLockError::Error(error)) => Err(format!("无法检查 Pinora 实例：{error}")),
    }
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub struct InstanceGuard;

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn acquire(_background: bool) -> Result<Option<InstanceGuard>, String> {
    Ok(Some(InstanceGuard))
}

#[cfg(not(target_os = "windows"))]
impl InstanceGuard {
    pub fn listen(&self, _app: &tauri::AppHandle) -> Result<(), String> {
        Ok(())
    }
}
