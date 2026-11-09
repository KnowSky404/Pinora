use std::io::Cursor;

use pinora_core::capture::{
    validate_image_size, CaptureEngine, CapturedImage, CoordinateSpace, Display,
};
use xcap::Monitor;

use super::NativeCapture;

fn display(monitor: &Monitor) -> Result<Display, String> {
    let read = || -> xcap::XCapResult<Display> {
        Ok(Display {
            id: monitor.id()?,
            name: monitor.name()?,
            x: monitor.x()?,
            y: monitor.y()?,
            width: monitor.width()?,
            height: monitor.height()?,
            scale_factor: monitor.scale_factor()?,
            rotation: monitor.rotation()?,
            primary: monitor.is_primary()?,
            coordinate_space: if cfg!(target_os = "macos") {
                CoordinateSpace::LogicalPoints
            } else {
                CoordinateSpace::PhysicalPixels
            },
        })
    };
    read().map_err(|error| error.to_string())
}

impl CaptureEngine for NativeCapture {
    fn displays(&self) -> Result<Vec<Display>, String> {
        Monitor::all()
            .map_err(|error| error.to_string())?
            .iter()
            .map(display)
            .collect()
    }

    fn capture_display(&self, display_id: u32) -> Result<CapturedImage, String> {
        #[cfg(target_os = "macos")]
        if !objc2_core_graphics::CGPreflightScreenCaptureAccess()
            && !objc2_core_graphics::CGRequestScreenCaptureAccess()
        {
            return Err("Screen recording permission required. Enable Pinora in System Settings > Privacy & Security > Screen Recording, then restart Pinora.".into());
        }
        let monitor = Monitor::all()
            .map_err(|error| error.to_string())?
            .into_iter()
            .find(|monitor| monitor.id().ok() == Some(display_id))
            .ok_or("Display disconnected or no longer available; refresh displays")?;
        let metadata = display(&monitor)?;
        let estimated_pixels = f64::from(metadata.width)
            * f64::from(metadata.height)
            * if cfg!(target_os = "macos") {
                f64::from(metadata.scale_factor).powi(2)
            } else {
                1.0
            };
        if !estimated_pixels.is_finite() || estimated_pixels > 32_000_000.0 {
            return Err("Display exceeds this prototype's 32 megapixel capture limit".into());
        }
        let image = monitor
            .capture_image()
            .map_err(|error| format!("Native capture failed: {error}"))?;
        let (width, height) = image.dimensions();
        validate_image_size(width, height)?;
        let mut png = Cursor::new(Vec::new());
        image
            .write_to(&mut png, image::ImageFormat::Png)
            .map_err(|error| error.to_string())?;
        Ok(CapturedImage {
            display_id,
            width,
            height,
            png: png.into_inner(),
        })
    }
}
