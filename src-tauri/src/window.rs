use std::time::{Duration, Instant};

use pinora_core::window::{CaptureWindow, PreviewWindow};

pub struct TauriPreview(pub tauri::WebviewWindow);

impl PreviewWindow for TauriPreview {
    fn set_on_top(&self, on_top: bool) -> Result<(), String> {
        self.0
            .set_always_on_top(on_top)
            .map_err(|error| error.to_string())
    }
}

impl CaptureWindow for TauriPreview {
    fn is_visible(&self) -> Result<bool, String> {
        self.0.is_visible().map_err(|error| error.to_string())
    }

    fn is_focused(&self) -> Result<bool, String> {
        self.0.is_focused().map_err(|error| error.to_string())
    }

    fn hide(&self) -> Result<(), String> {
        self.0.hide().map_err(|error| error.to_string())
    }

    fn wait_until_hidden(&self) -> Result<(), String> {
        let deadline = Instant::now() + Duration::from_secs(2);
        while self.is_visible()? {
            if Instant::now() >= deadline {
                return Err("Pinora's window did not hide; retry capture".into());
            }
            std::thread::sleep(Duration::from_millis(16));
        }
        crate::platform::wait_for_hidden_window(deadline)
    }

    fn verify_hidden(&self) -> Result<(), String> {
        if self.is_visible()? {
            return Err("Pinora's window became visible during capture; retry".into());
        }
        crate::platform::wait_for_hidden_window(Instant::now())?;
        if self.is_visible()? {
            return Err("Pinora's window became visible during capture; retry".into());
        }
        Ok(())
    }

    fn show(&self) -> Result<(), String> {
        self.0.show().map_err(|error| error.to_string())
    }

    fn focus(&self) -> Result<(), String> {
        self.0.set_focus().map_err(|error| error.to_string())
    }
}
