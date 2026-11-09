use crate::capture::CapturedImage;

pub trait PreviewWindow {
    fn set_on_top(&self, on_top: bool) -> Result<(), String>;
}

pub trait CaptureWindow {
    fn is_visible(&self) -> Result<bool, String>;
    fn is_focused(&self) -> Result<bool, String>;
    fn hide(&self) -> Result<(), String>;
    fn wait_until_hidden(&self) -> Result<(), String>;
    fn verify_hidden(&self) -> Result<(), String>;
    fn show(&self) -> Result<(), String>;
    fn focus(&self) -> Result<(), String>;
}

/// Restore the previous visibility and focus on every capture exit, including unwind.
pub fn with_window_hidden<T>(
    window: &impl CaptureWindow,
    capture: impl FnOnce() -> Result<T, String>,
) -> Result<T, String> {
    struct Restore<'a, W: CaptureWindow> {
        window: &'a W,
        visible: bool,
        focused: bool,
    }
    impl<W: CaptureWindow> Drop for Restore<'_, W> {
        fn drop(&mut self) {
            if self.visible && self.window.show().is_ok() && self.focused {
                let _ = self.window.focus();
            }
        }
    }

    let visible = window.is_visible()?;
    let focused = visible && window.is_focused()?;
    let mut restore = Restore {
        window,
        visible,
        focused,
    };
    if visible {
        window.hide()?;
    }
    let result = window
        .wait_until_hidden()
        .and_then(|()| capture())
        .and_then(|image| window.verify_hidden().map(|()| image));
    if visible {
        let restored = window
            .show()
            .and_then(|()| if focused { window.focus() } else { Ok(()) });
        if let Err(error) = restored {
            return Err(format!(
                "Capture ended but the window could not be restored: {error}"
            ));
        }
        restore.visible = false;
    }
    result
}

/// Separate image windows, drag/zoom/opacity are not implemented yet.
pub trait PinWindowManager {
    type WindowId;
    fn pin(&self, image: &CapturedImage) -> Result<Self::WindowId, String>;
    fn close(&self, id: &Self::WindowId) -> Result<(), String>;
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::Cell;

    struct Window {
        visible: Cell<bool>,
        focused: Cell<bool>,
        fail_wait: Cell<bool>,
    }
    impl CaptureWindow for Window {
        fn is_visible(&self) -> Result<bool, String> {
            Ok(self.visible.get())
        }
        fn is_focused(&self) -> Result<bool, String> {
            Ok(self.focused.get())
        }
        fn hide(&self) -> Result<(), String> {
            self.visible.set(false);
            self.focused.set(false);
            Ok(())
        }
        fn wait_until_hidden(&self) -> Result<(), String> {
            if self.fail_wait.get() {
                Err("window remained visible".into())
            } else {
                Ok(())
            }
        }
        fn verify_hidden(&self) -> Result<(), String> {
            self.wait_until_hidden()
        }
        fn show(&self) -> Result<(), String> {
            self.visible.set(true);
            Ok(())
        }
        fn focus(&self) -> Result<(), String> {
            self.focused.set(true);
            Ok(())
        }
    }

    #[test]
    fn restores_visibility_and_focus_after_success_or_failure() {
        for fail_wait in [false, true] {
            let window = Window {
                visible: Cell::new(true),
                focused: Cell::new(true),
                fail_wait: Cell::new(fail_wait),
            };
            let result = with_window_hidden(&window, || {
                assert!(!window.visible.get());
                Err::<(), _>("capture failed".into())
            });
            assert!(result.is_err());
            assert!(window.visible.get());
            assert!(window.focused.get());
        }
        let window = Window {
            visible: Cell::new(false),
            focused: Cell::new(false),
            fail_wait: Cell::new(false),
        };
        assert_eq!(with_window_hidden(&window, || Ok(42)), Ok(42));
        assert!(!window.visible.get());
    }

    #[test]
    fn restores_window_on_panic() {
        let window = Window {
            visible: Cell::new(true),
            focused: Cell::new(true),
            fail_wait: Cell::new(false),
        };
        let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            let _ = with_window_hidden(&window, || -> Result<(), String> {
                panic!("capture panic")
            });
        }));
        assert!(window.visible.get());
    }

    #[test]
    fn rejects_capture_if_the_window_reappears_before_completion() {
        let window = Window {
            visible: Cell::new(true),
            focused: Cell::new(true),
            fail_wait: Cell::new(false),
        };
        let result = with_window_hidden(&window, || {
            window.fail_wait.set(true);
            Ok(42)
        });
        assert!(result.is_err());
        assert!(window.visible.get());
    }
}
