use pinora_core::capture::{
    capture_budget, validate_image_size, BoundedBuffer, CaptureEngine, CapturedImage,
    CoordinateSpace, Display,
};
use pinora_core::output::{encode, OutputFormat};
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

#[cfg(target_os = "macos")]
#[allow(deprecated)] // CoreGraphics remains the compatibility path for macOS 12.3.
fn capture_visible_display(
    display_id: u32,
    retained_bytes: u64,
) -> Result<image::RgbaImage, String> {
    use objc2_core_graphics::{
        CGBitmapInfo, CGDataProvider, CGDisplayBounds, CGImage, CGImageAlphaInfo,
        CGImageByteOrderInfo, CGWindowImageOption, CGWindowListCreateImage, CGWindowListOption,
    };

    let image = CGWindowListCreateImage(
        CGDisplayBounds(display_id),
        CGWindowListOption::OptionOnScreenOnly,
        0,
        CGWindowImageOption::Default,
    )
    .ok_or("CoreGraphics could not capture the display")?;
    let width = u32::try_from(CGImage::width(Some(&image))).map_err(|_| "Invalid capture width")?;
    let height =
        u32::try_from(CGImage::height(Some(&image))).map_err(|_| "Invalid capture height")?;
    validate_image_size(width, height)?;
    capture_budget(width, height, retained_bytes)?;
    if CGImage::bits_per_pixel(Some(&image)) != 32 || CGImage::bits_per_component(Some(&image)) != 8
    {
        return Err("Unsupported CoreGraphics pixel format".into());
    }
    let byte_order = CGImage::bitmap_info(Some(&image)).0 & CGBitmapInfo::ByteOrderInfoMask.0;
    if byte_order != CGImageByteOrderInfo::Order32Little.0 {
        return Err("Unsupported CoreGraphics byte order".into());
    }
    use pinora_core::capture::BgraAlpha;
    let alpha = match CGImage::alpha_info(Some(&image)) {
        CGImageAlphaInfo::PremultipliedFirst => BgraAlpha::Premultiplied,
        CGImageAlphaInfo::First => BgraAlpha::Straight,
        CGImageAlphaInfo::NoneSkipFirst => BgraAlpha::Opaque,
        _ => return Err("Unsupported CoreGraphics alpha format".into()),
    };
    let row_bytes = CGImage::bytes_per_row(Some(&image));
    let source_bytes = row_bytes
        .checked_mul(height as usize)
        .ok_or("Capture memory budget exceeded")?;
    let rgba_bytes = (width as usize)
        .checked_mul(height as usize)
        .and_then(|n| n.checked_mul(4))
        .ok_or("Capture memory budget exceeded")?;
    let known_bytes = source_bytes
        .checked_mul(2)
        .and_then(|n| n.checked_add(rgba_bytes))
        .ok_or("Capture memory budget exceeded")?;
    if (known_bytes as u64)
        .checked_add(retained_bytes)
        .is_none_or(|n| n > 512 * 1024 * 1024)
    {
        return Err("Capture memory budget exceeded".into());
    }
    let provider = CGImage::data_provider(Some(&image));
    let data = CGDataProvider::data(provider.as_deref()).ok_or("Could not read captured pixels")?;
    if data.len() != source_bytes {
        return Err("Unexpected CoreGraphics pixel buffer size".into());
    }
    // SAFETY: CGDataProviderCopyData returns immutable data retained for this conversion.
    let source = unsafe { data.as_bytes_unchecked() };
    let rgba = pinora_core::capture::bgra_to_rgba(source, row_bytes, width, height, alpha)?;
    image::RgbaImage::from_raw(width, height, rgba).ok_or_else(|| "Invalid captured pixels".into())
}

impl CaptureEngine for NativeCapture {
    fn displays(&self) -> Result<Vec<Display>, String> {
        Monitor::all()
            .map_err(|error| error.to_string())?
            .iter()
            .map(display)
            .collect()
    }

    fn capture_display(
        &self,
        display_id: u32,
        retained_bytes: u64,
    ) -> Result<CapturedImage, String> {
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
        if metadata.width == 0 || metadata.height == 0 {
            return Err("Invalid display dimensions; refresh displays".into());
        }
        #[cfg(target_os = "windows")]
        let estimated = (metadata.width, metadata.height);
        #[cfg(target_os = "macos")]
        let estimated = (
            u32::try_from(objc2_core_graphics::CGDisplayPixelsWide(display_id))
                .map_err(|_| "Invalid capture width")?,
            u32::try_from(objc2_core_graphics::CGDisplayPixelsHigh(display_id))
                .map_err(|_| "Invalid capture height")?,
        );
        capture_budget(estimated.0, estimated.1, retained_bytes)?;
        #[cfg(target_os = "windows")]
        let image = super::windows_capture::capture(display_id, metadata.width, metadata.height)?;
        #[cfg(target_os = "macos")]
        let image = capture_visible_display(display_id, retained_bytes)?;
        let (width, height) = image.dimensions();
        validate_image_size(width, height)?;
        let limit = capture_budget(width, height, retained_bytes)?;
        let mut png = BoundedBuffer::new(limit)?;
        let reserved = retained_bytes
            .checked_add((limit as u64) * 2)
            .ok_or("Capture memory budget exceeded")?;
        encode(
            image.as_raw(),
            width,
            height,
            OutputFormat::Png,
            reserved,
            &mut png,
        )?;
        drop(image);
        Ok(CapturedImage {
            display_id,
            width,
            height,
            png: png.finish(),
        })
    }
}
