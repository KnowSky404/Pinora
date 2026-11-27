use std::time::{Duration, Instant};

use pinora_core::window::{CaptureWindow, PreviewWindow};
use tauri::{LogicalSize, Monitor, PhysicalPosition, PhysicalSize, WebviewWindow};

pub struct TauriPreview(pub tauri::WebviewWindow);

impl PreviewWindow for TauriPreview {
    fn set_on_top(&self, on_top: bool) -> Result<(), String> {
        crate::lifecycle::set_main_on_top(&self.0, on_top)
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

pub(crate) fn configure_utility_window(
    popup: &WebviewWindow,
    monitor: Option<Monitor>,
    desired: (f64, f64),
    minimum: (f64, f64),
) -> tauri::Result<()> {
    let desired = LogicalSize::new(desired.0, desired.1);
    let minimum = LogicalSize::new(minimum.0, minimum.1);
    run_utility_task(popup, move |native| {
        if let Some(monitor) = monitor {
            place_on_source_monitor(native, &monitor, desired, minimum)
        } else {
            native
                .center()
                .and_then(|()| native.set_min_size(Some(minimum)))
        }
    })
}

pub(crate) fn run_utility_task<T: Send + 'static>(
    window: &WebviewWindow,
    task: impl FnOnce(&WebviewWindow) -> tauri::Result<T> + Send + 'static,
) -> tauri::Result<T> {
    let (send, receive) = std::sync::mpsc::sync_channel(1);
    let native = window.clone();
    window.run_on_main_thread(move || {
        let result = task(&native);
        let finish = move || {
            let _ = send.send(result);
        };
        // Tao enqueues AppKit geometry changes on this same queue.
        #[cfg(target_os = "macos")]
        dispatch2::DispatchQueue::main().exec_async(finish);
        #[cfg(not(target_os = "macos"))]
        finish();
    })?;
    receive.recv().map_err(std::io::Error::other)?
}

fn place_on_source_monitor(
    popup: &WebviewWindow,
    monitor: &Monitor,
    desired: LogicalSize<f64>,
    minimum: LogicalSize<f64>,
) -> tauri::Result<()> {
    let area = monitor.work_area();
    let origin = [area.position.x, area.position.y];
    let work = [area.size.width, area.size.height];
    let centered = |outer| {
        let [x, y] = pinora_core::window::centered_in_work_area(origin, work, outer);
        let position = PhysicalPosition::new(x, y);
        if cfg!(target_os = "macos") {
            // AppKit's desktop positions use points even across mixed-DPI displays.
            tauri::Position::Logical(position.to_logical(monitor.scale_factor()))
        } else {
            tauri::Position::Physical(position)
        }
    };
    if !cfg!(target_os = "macos") {
        // Move the hidden window first so Win32 applies the destination DPI.
        let outer = popup.outer_size()?;
        popup.set_position(centered([outer.width, outer.height]))?;
        if popup.scale_factor()? != monitor.scale_factor() {
            return Err(tauri::Error::Io(std::io::Error::other(
                "无法应用来源显示器的缩放比例。",
            )));
        }
    }
    let outer = popup.outer_size()?;
    let inner = popup.inner_size()?;
    let scale = monitor.scale_factor();
    let frame = PhysicalSize::new(
        outer.width.saturating_sub(inner.width),
        outer.height.saturating_sub(inner.height),
    );
    let frame = if cfg!(target_os = "macos") {
        frame
            .to_logical::<f64>(popup.scale_factor()?)
            .to_physical::<u32>(scale)
    } else {
        frame
    };
    let desired = desired.to_physical::<u32>(scale);
    let size = PhysicalSize::new(
        desired
            .width
            .min(work[0].saturating_sub(frame.width).max(1)),
        desired
            .height
            .min(work[1].saturating_sub(frame.height).max(1)),
    );
    let logical = size.to_logical::<f64>(scale);
    let minimum = LogicalSize::new(
        logical.width.min(minimum.width),
        logical.height.min(minimum.height),
    );
    if cfg!(target_os = "macos") {
        // Tao queues AppKit geometry changes. Use points and the predicted final frame.
        popup.set_size(logical)?;
        popup.set_position(centered([
            size.width.saturating_add(frame.width),
            size.height.saturating_add(frame.height),
        ]))?;
    } else {
        popup.set_size(size)?;
        let outer = popup.outer_size()?;
        popup.set_position(centered([outer.width, outer.height]))?;
    }
    popup.set_min_size(Some(minimum))
}
