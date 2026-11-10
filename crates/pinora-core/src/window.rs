use crate::capture::CapturedImage;

/// Logical client size; leave room for native title bars, taskbars and screen edges.
pub fn settings_size(work_width: f64, work_height: f64) -> [f64; 2] {
    [
        (work_width - 48.0).clamp(1.0, 880.0),
        (work_height - 80.0).clamp(1.0, 620.0),
    ]
}

pub fn image_size(image: [u32; 2], work: [f64; 2], scale: f64, toolbar: bool) -> [f64; 2] {
    let bar = if toolbar { 104.0 } else { 0.0 };
    let available = [(work[0] - 32.0).max(1.0), (work[1] - 32.0 - bar).max(1.0)];
    let factor = (available[0] / (f64::from(image[0]) / scale))
        .min(available[1] / (f64::from(image[1]) / scale))
        .min(1.0);
    let width = (f64::from(image[0]) / scale * factor).max(if toolbar {
        360.0_f64.min(available[0])
    } else {
        1.0
    });
    [width, f64::from(image[1]) / scale * factor + bar]
}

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
    with_window_hidden_unless(window, capture, |_| false)
}

/// Successful capture may hand focus to an image window instead of restoring settings.
pub fn with_window_hidden_unless<T>(
    window: &impl CaptureWindow,
    capture: impl FnOnce() -> Result<T, String>,
    keep_hidden: impl FnOnce(&T) -> bool,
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
    if result.as_ref().is_ok_and(keep_hidden) {
        restore.visible = false;
        return result;
    }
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

/// Desktop adapters own image window lifetime; zoom/opacity remain future work.
pub trait PinWindowManager {
    type WindowId;
    fn pin(&self, image: &CapturedImage) -> Result<Self::WindowId, String>;
    fn close(&self, id: &Self::WindowId) -> Result<(), String>;
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::Cell;

    #[test]
    fn sizes_fit_small_and_high_dpi_work_areas() {
        assert_eq!(settings_size(1920.0, 1040.0), [880.0, 620.0]);
        assert_eq!(settings_size(960.0, 520.0), [880.0, 440.0]);
        assert_eq!(settings_size(640.0, 400.0), [592.0, 320.0]);
        for toolbar in [false, true] {
            let [width, height] = image_size([7680, 4320], [960.0, 520.0], 2.0, toolbar);
            assert!(width <= 928.0 && height <= 488.0);
        }
        assert_eq!(
            image_size([200, 100], [1920.0, 1040.0], 2.0, false),
            [100.0, 50.0]
        );
    }

    #[test]
    fn successful_capture_can_keep_settings_hidden_but_cancel_restores_it() {
        for completed in [true, false] {
            let window = Window {
                visible: Cell::new(true),
                focused: Cell::new(true),
                fail_wait: Cell::new(false),
            };
            assert_eq!(
                with_window_hidden_unless(&window, || Ok(completed), |done| *done),
                Ok(completed)
            );
            assert_eq!(window.visible.get(), !completed);
        }
    }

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
