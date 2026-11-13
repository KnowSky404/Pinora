pub struct NativeCapture;

mod visibility;
pub use visibility::wait_for_hidden_window;
mod window_focus;
pub use window_focus::has_owned_dialog;
mod window_motion;
pub use window_motion::disable_window_animations;
mod cursor;
mod session;
pub use cursor::cursor_position;

#[cfg(any(target_os = "windows", target_os = "macos"))]
mod desktop;

#[cfg(target_os = "windows")]
mod device_cache;
#[cfg(target_os = "windows")]
mod windows_capture;

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
impl pinora_core::capture::CaptureEngine for NativeCapture {
    fn session_token(&self) -> Result<u64, String> {
        Err("Native capture is only supported on Windows and macOS".into())
    }
    fn displays(&self) -> Result<Vec<pinora_core::capture::Display>, String> {
        Err("Native capture is only supported on Windows and macOS in this iteration".into())
    }

    fn capture_display(&self, _: u32, _: u64) -> Result<pinora_core::capture::Snapshot, String> {
        Err("Native capture is only supported on Windows and macOS in this iteration".into())
    }
}
