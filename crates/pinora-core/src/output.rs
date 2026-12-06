//! Image encoding rules; dialogs and destination writes belong to the desktop layer.
mod corners;
mod name;
mod quick_save;
mod shadow;
mod style;

pub use corners::apply_rounded_corners;
pub use name::{OutputNameTemplate, DEFAULT_NAME_TEMPLATE};
pub use quick_save::{
    expand_quick_save_directory_pattern, quick_save, quick_save_export, quick_save_named,
    quick_save_styled, quick_save_to_directory, validate_quick_save_directory_pattern,
    QuickSaveDirectory,
};
pub use style::{
    prepare_export_pixels, ExportBackground, ExportPixels, ExportStyle, OutputBorder, OutputShadow,
};

use std::{
    fs::{self, File},
    io::{Cursor, ErrorKind, Write},
    path::{Path, PathBuf},
};

use image::{
    codecs::{jpeg::JpegEncoder, webp::WebPEncoder},
    ExtendedColorType, GenericImageView, ImageFormat, ImageReader, Rgb,
};
use serde::{Deserialize, Serialize};

use crate::{
    capture::{
        png_encoding_budget, preview_budget, preview_memory, BoundedBuffer, CaptureSource,
        CapturedImage,
    },
    composition::{pixels, MAX_SESSION_BYTES},
};

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub enum OutputFormat {
    Png,
    Jpeg,
    Webp,
}

impl OutputFormat {
    pub fn extensions(self) -> &'static [&'static str] {
        match self {
            Self::Png => &["png"],
            Self::Jpeg => &["jpg", "jpeg"],
            Self::Webp => &["webp"],
        }
    }
}

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(try_from = "u8", into = "u8")]
pub struct JpegQuality(u8);

impl Default for JpegQuality {
    fn default() -> Self {
        Self(90)
    }
}

impl JpegQuality {
    pub fn is_default(&self) -> bool {
        *self == Self::default()
    }
}

impl TryFrom<u8> for JpegQuality {
    type Error = &'static str;

    fn try_from(value: u8) -> Result<Self, Self::Error> {
        if (1..=100).contains(&value) {
            return Ok(Self(value));
        }
        Err("JPEG quality must be between 1 and 100")
    }
}

impl From<JpegQuality> for u8 {
    fn from(quality: JpegQuality) -> Self {
        quality.0
    }
}

#[derive(Clone, Copy)]
pub struct OutputEncoding {
    pub format: OutputFormat,
    pub jpeg_quality: JpegQuality,
}

impl From<OutputFormat> for OutputEncoding {
    fn from(format: OutputFormat) -> Self {
        Self {
            format,
            jpeg_quality: JpegQuality::default(),
        }
    }
}

/// The UI supplies local wall-clock digits, never a path or an extension.
pub fn suggested_name(timestamp: &str, format: OutputFormat) -> Result<String, &'static str> {
    if timestamp.len() != 14 || !timestamp.bytes().all(|byte| byte.is_ascii_digit()) {
        return Err("Invalid save timestamp");
    }
    let extension = format.extensions()[0];
    Ok(format!("Pinora_{timestamp}.{extension}"))
}

/// Encode the new preview while retaining the previous preview until success.
pub fn encode_preview(
    source: CaptureSource,
    width: u32,
    height: u32,
    rgba: Vec<u8>,
    retained_bytes: u64,
) -> Result<CapturedImage, String> {
    let retained_bytes = retained_bytes
        .checked_add(rgba.capacity().saturating_sub(rgba.len()) as u64)
        .ok_or("Capture memory budget exceeded")?;
    let png = encode_preview_png(&rgba, width, height, retained_bytes)?;
    Ok(CapturedImage {
        source,
        width,
        height,
        png,
    })
}

/// Create an editor canvas without capturing a display or reading the clipboard.
pub fn encode_whiteboard(
    width: u32,
    height: u32,
    transparent: bool,
    retained_bytes: u64,
) -> Result<CapturedImage, String> {
    if width > 8192 || height > 8192 {
        return Err("白板的宽度和高度最多为 8192 像素。".into());
    }
    preview_budget(width, height, retained_bytes)?;
    let len =
        usize::try_from(u64::from(width) * u64::from(height) * 4).map_err(|_| "白板尺寸无效。")?;
    let mut rgba = Vec::new();
    rgba.try_reserve_exact(len)
        .map_err(|_| "无法分配白板内存。")?;
    rgba.resize(len, if transparent { 0 } else { 255 });
    encode_preview(CaptureSource::Desktop, width, height, rgba, retained_bytes)
}

/// Encode a preview from borrowed pixels; retained bytes exclude the borrowed slice.
pub fn encode_preview_png(
    rgba: &[u8],
    width: u32,
    height: u32,
    retained_bytes: u64,
) -> Result<Vec<u8>, String> {
    let limit = preview_budget(width, height, retained_bytes)?;
    encode_bounded_png(rgba, width, height, retained_bytes, limit)
}

pub fn encode_capture_png(
    rgba: &[u8],
    width: u32,
    height: u32,
    retained_bytes: u64,
) -> Result<Vec<u8>, String> {
    let limit = png_encoding_budget(width, height, retained_bytes)?;
    encode_bounded_png(rgba, width, height, retained_bytes, limit)
}

fn encode_bounded_png(
    rgba: &[u8],
    width: u32,
    height: u32,
    retained_bytes: u64,
    limit: usize,
) -> Result<Vec<u8>, String> {
    let mut png = BoundedBuffer::new(limit)?;
    let reserved = retained_bytes
        .checked_add((limit as u64) * 2)
        .ok_or("Capture memory budget exceeded")?;
    encode(rgba, width, height, OutputFormat::Png, reserved, &mut png)?;
    Ok(png.finish())
}

pub fn output_path(path: &Path, format: OutputFormat) -> Result<PathBuf, &'static str> {
    if path.file_name().is_none() {
        return Err("Choose an output file");
    }
    let extension = match path.extension() {
        Some(value) => value.to_str().ok_or("Invalid file extension")?,
        None => "",
    };
    if extension.is_empty() {
        let mut result = path.to_path_buf();
        result.set_extension(format.extensions()[0]);
        return Ok(result);
    }
    if format
        .extensions()
        .iter()
        .any(|expected| extension.eq_ignore_ascii_case(expected))
    {
        Ok(path.to_path_buf())
    } else {
        Err("File extension does not match the selected image format")
    }
}

struct OnWhite<'a> {
    rgba: &'a [u8],
    width: u32,
    height: u32,
}

impl GenericImageView for OnWhite<'_> {
    type Pixel = Rgb<u8>;

    fn dimensions(&self) -> (u32, u32) {
        (self.width, self.height)
    }

    fn get_pixel(&self, x: u32, y: u32) -> Self::Pixel {
        let offset = (y as usize * self.width as usize + x as usize) * 4;
        Rgb(opaque_rgb(&self.rgba[offset..offset + 4], [255; 3]))
    }
}

fn opaque_rgb(pixel: &[u8], [red, green, blue]: [u8; 3]) -> [u8; 3] {
    let alpha = u32::from(pixel[3]);
    let blend = |source: u8, background: u8| {
        ((u32::from(source) * alpha + u32::from(background) * (255 - alpha) + 127) / 255) as u8
    };
    [
        blend(pixel[0], red),
        blend(pixel[1], green),
        blend(pixel[2], blue),
    ]
}

/// The caller reserves memory retained by previews, snapshots, and the output writer.
pub fn encode(
    rgba: &[u8],
    width: u32,
    height: u32,
    encoding: impl Into<OutputEncoding>,
    reserved_bytes: u64,
    writer: impl Write,
) -> Result<(), String> {
    let OutputEncoding {
        format,
        jpeg_quality,
    } = encoding.into();
    let expected = pixels(width, height).map_err(str::to_owned)? * 4;
    if rgba.len() as u64 != expected {
        return Err("Image data does not match its dimensions".into());
    }
    // shortcut: reserve compressor workspace for the locked codecs; remeasure on upgrades.
    let scratch = match format {
        OutputFormat::Png => u64::from(width) * 4 * 3 + 8 * 1024 * 1024,
        OutputFormat::Jpeg => 1024 * 1024,
        OutputFormat::Webp => {
            if width > 16_384 || height > 16_384 {
                return Err("WebP 图像的宽高均不能超过 16384 像素。".into());
            }
            // image-webp 0.2.5 clones the RGBA raster and grows a frame Vec by writing
            // eight-byte blocks. A literal uses at most four 15-bit Huffman codes, and
            // a run uses fewer bits per pixel. The fixed headers fit in one KiB.
            let frame_bytes = ((expected / 4) * 60).div_ceil(8) + 1024;
            let frame_capacity = frame_bytes.next_power_of_two();
            // Reallocating the frame may temporarily retain its previous capacity.
            expected + frame_capacity + frame_capacity / 2 + 8 * 1024 * 1024
        }
    };
    let total = expected
        .checked_add(scratch)
        .and_then(|bytes| bytes.checked_add(reserved_bytes))
        .ok_or("Capture memory budget exceeded")?;
    if total > MAX_SESSION_BYTES {
        return Err("Capture memory budget exceeded".into());
    }
    match format {
        OutputFormat::Png => {
            let mut encoder = png::Encoder::new(writer, width, height);
            encoder.set_color(png::ColorType::Rgba);
            encoder.set_depth(png::BitDepth::Eight);
            // Prefer capture responsiveness over PNG size; pixels stay lossless.
            encoder.set_compression(png::Compression::Fast);
            let mut output = encoder.write_header().map_err(|error| error.to_string())?;
            {
                let mut stream = output.stream_writer().map_err(|error| error.to_string())?;
                stream.write_all(rgba).map_err(|error| error.to_string())?;
                stream.finish().map_err(|error| error.to_string())?;
            }
            output.finish().map_err(|error| error.to_string())
        }
        OutputFormat::Jpeg => JpegEncoder::new_with_quality(writer, jpeg_quality.into())
            .encode_image(&OnWhite {
                rgba,
                width,
                height,
            })
            .map_err(|error| error.to_string()),
        OutputFormat::Webp => WebPEncoder::new_lossless(writer)
            .encode(rgba, width, height, ExtendedColorType::Rgba8)
            .map_err(|error| error.to_string()),
    }
}

/// Budget the captured pixels, retained PNG, and clipboard workspace without an editor preview.
pub fn check_capture_clipboard_budget(
    rgba_len: usize,
    rgba_capacity: usize,
    png_capacity: usize,
    clipboard_png_bytes: usize,
    retained_bytes: u64,
) -> Result<(), String> {
    let required = (rgba_len as u64)
        .saturating_mul(2)
        .saturating_add(rgba_capacity as u64)
        .saturating_add(png_capacity as u64)
        .saturating_add(clipboard_png_bytes as u64)
        .saturating_add(retained_bytes)
        .saturating_add(8 * 1024 * 1024);
    if required > MAX_SESSION_BYTES {
        return Err("Capture memory budget exceeded".into());
    }
    Ok(())
}

pub fn clipboard_dib_v5(rgba: &[u8], width: u32, height: u32) -> Result<Vec<u8>, String> {
    const HEADER: usize = 124;
    let pixel_bytes = (pixels(width, height)? * 4) as usize;
    if rgba.len() != pixel_bytes {
        return Err("Image data does not match its dimensions".into());
    }
    let mut dib = Vec::new();
    dib.try_reserve_exact(HEADER + pixel_bytes)
        .map_err(|_| "Could not allocate clipboard bitmap")?;
    dib.resize(HEADER, 0);
    // BITMAPV5HEADER with explicit BGRA masks and sRGB.
    for (offset, value) in [
        (0, HEADER as u32),
        (4, width),
        (8, height),
        (16, 3),
        (20, pixel_bytes as u32),
        (40, 0x00ff_0000),
        (44, 0x0000_ff00),
        (48, 0x0000_00ff),
        (52, 0xff00_0000),
        (56, 0x7352_4742),
        (108, 4),
    ] {
        dib[offset..offset + 4].copy_from_slice(&value.to_le_bytes());
    }
    dib[12..16].copy_from_slice(&[1, 0, 32, 0]);
    // Use bottom-up rows for Windows applications that reject top-down clipboard bitmaps.
    for row in rgba.chunks_exact(width as usize * 4).rev() {
        for pixel in row.chunks_exact(4) {
            dib.extend_from_slice(&[pixel[2], pixel[1], pixel[0], pixel[3]]);
        }
    }
    Ok(dib)
}

/// Decode a retained PNG preview after budgeting the WebView, decoder, and optional clipboard copy.
pub fn decode_preview(
    png: &[u8],
    png_capacity: usize,
    width: u32,
    height: u32,
    clipboard_copy: bool,
) -> Result<(Vec<u8>, u64), String> {
    decode_preview_reserved(png, png_capacity, width, height, clipboard_copy, 0)
}

/// Account for other live windows before allocating decoder or clipboard buffers.
pub fn decode_preview_reserved(
    png: &[u8],
    png_capacity: usize,
    width: u32,
    height: u32,
    clipboard_copy: bool,
    extra_retained: u64,
) -> Result<(Vec<u8>, u64), String> {
    let raster_bytes = pixels(width, height).map_err(str::to_owned)? * 4;
    let retained = preview_memory(width, height, png.len(), png_capacity)
        .map_err(str::to_owned)?
        .checked_add(extra_retained)
        .ok_or("Capture memory budget exceeded")?;
    let required = retained
        .checked_add(raster_bytes * if clipboard_copy { 3 } else { 2 })
        .and_then(|n| n.checked_add(8 * 1024 * 1024))
        .ok_or("Capture memory budget exceeded")?;
    if required > MAX_SESSION_BYTES {
        return Err("Capture memory budget exceeded".into());
    }
    Ok((decode_captured_pixels(png, width, height)?, retained))
}

/// Decode a PNG already included in the retained allocation total.
pub fn decode_captured_pixels_reserved(
    png: &[u8],
    width: u32,
    height: u32,
    retained: u64,
) -> Result<Vec<u8>, String> {
    let raster = pixels(width, height)? * 4;
    if retained.saturating_add(raster * 2 + 8 * 1024 * 1024) > MAX_SESSION_BYTES {
        return Err("Capture memory budget exceeded".into());
    }
    decode_captured_pixels(png, width, height)
}

pub fn decode_captured_pixels(png: &[u8], width: u32, height: u32) -> Result<Vec<u8>, String> {
    let raster_bytes = pixels(width, height)? * 4;
    let mut reader = ImageReader::with_format(Cursor::new(png), ImageFormat::Png);
    let mut limits = image::Limits::default();
    limits.max_image_width = Some(width);
    limits.max_image_height = Some(height);
    limits.max_alloc = Some(raster_bytes * 2 + 8 * 1024 * 1024);
    reader.limits(limits);
    let image = reader
        .decode()
        .map_err(|error| error.to_string())?
        .into_rgba8();
    if image.dimensions() != (width, height) {
        return Err("Preview dimensions do not match the stored image".into());
    }
    Ok(image.into_raw())
}

pub fn save_captured_png(path: &Path, png: &[u8], overwrite: bool) -> Result<(), String> {
    save_using(path, overwrite, |file| {
        file.write_all(png).map_err(|error| error.to_string())
    })
}

pub(crate) fn save_using(
    path: &Path,
    overwrite_confirmed: bool,
    write: impl FnOnce(&mut File) -> Result<(), String>,
) -> Result<(), String> {
    let existing = match fs::symlink_metadata(path) {
        Ok(metadata) => Some(metadata),
        Err(error) if error.kind() == ErrorKind::NotFound => None,
        Err(error) => return Err(error.to_string()),
    };
    if let Some(metadata) = &existing {
        if !overwrite_confirmed {
            return Err("Confirm before replacing an existing file".into());
        }
        if !metadata.is_file() || metadata.permissions().readonly() {
            return Err("The selected target is not a writable regular file".into());
        }
    }
    let parent = path
        .parent()
        .filter(|parent| !parent.as_os_str().is_empty())
        .unwrap_or(Path::new("."));
    let mut temporary = tempfile::Builder::new()
        .prefix(".pinora-")
        .tempfile_in(parent)
        .map_err(|error| error.to_string())?;
    write(temporary.as_file_mut())?;
    temporary
        .as_file()
        .sync_all()
        .map_err(|error| error.to_string())?;
    if let Some(before) = &existing {
        let after = fs::symlink_metadata(path).map_err(|error| error.to_string())?;
        #[cfg(unix)]
        let same_identity = {
            use std::os::unix::fs::MetadataExt;
            before.dev() == after.dev() && before.ino() == after.ino()
        };
        #[cfg(not(unix))]
        let same_identity = before
            .created()
            .ok()
            .zip(after.created().ok())
            .is_none_or(|(a, b)| a == b);
        let unchanged = after.is_file()
            && !after.permissions().readonly()
            && before.len() == after.len()
            && before
                .modified()
                .ok()
                .zip(after.modified().ok())
                .is_some_and(|(a, b)| a == b)
            && same_identity;
        if !unchanged {
            return Err("The target changed while saving; choose it again".into());
        }
    }
    // shortcut: a non-cooperating writer can still race the final replace; revisit if shared-file editing is supported.
    let temporary_path = temporary.path().to_owned();
    if existing.is_some() {
        temporary
            .persist(path)
            .map_err(|error| error.error.to_string())?;
    } else {
        temporary
            .persist_noclobber(path)
            .map_err(|error| error.error.to_string())?;
    }
    // On Unix, no-clobber may use a hard link and leave its temporary name behind.
    #[cfg(unix)]
    {
        use std::os::unix::fs::MetadataExt;
        match fs::symlink_metadata(&temporary_path) {
            Ok(temp) => {
                let saved = fs::symlink_metadata(path).map_err(|error| {
                    format!("Image saved, but temporary cleanup failed: {error}")
                })?;
                if !temp.is_file() || temp.dev() != saved.dev() || temp.ino() != saved.ino() {
                    return Err(
                        "Image saved, but the temporary path changed and was not removed".into(),
                    );
                }
                fs::remove_file(temporary_path).map_err(|error| {
                    format!("Image saved, but temporary cleanup failed: {error}")
                })?;
            }
            Err(error) if error.kind() == ErrorKind::NotFound => {}
            Err(error) => {
                return Err(format!(
                    "Image saved, but temporary cleanup failed: {error}"
                ))
            }
        }
    }
    #[cfg(not(unix))]
    let _ = temporary_path;
    Ok(())
}

/// Overwrite confirmation must refer to the final path returned by `output_path`.
pub fn save(
    path: &Path,
    encoding: impl Into<OutputEncoding>,
    rgba: &[u8],
    width: u32,
    height: u32,
    reserved_bytes: u64,
    overwrite_confirmed: bool,
) -> Result<PathBuf, String> {
    let encoding = encoding.into();
    let resolved = output_path(path, encoding.format).map_err(str::to_owned)?;
    let confirmed_for_resolved_path = overwrite_confirmed && resolved == path;
    save_using(&resolved, confirmed_for_resolved_path, |file| {
        encode(rgba, width, height, encoding, reserved_bytes, file)
    })?;
    Ok(resolved)
}

#[cfg(test)]
mod tests {
    #[test]
    fn timestamp_names_keep_format_and_reject_paths() {
        use super::{suggested_name, OutputFormat};
        assert_eq!(
            suggested_name("20261113090405", OutputFormat::Png).unwrap(),
            "Pinora_20261113090405.png"
        );
        assert_eq!(
            suggested_name("20261113090405", OutputFormat::Jpeg).unwrap(),
            "Pinora_20261113090405.jpg"
        );
        assert_eq!(
            suggested_name("20261113090405", OutputFormat::Webp).unwrap(),
            "Pinora_20261113090405.webp"
        );
        for invalid in [
            "../test",
            "2026111309040",
            "202611130904050",
            "20261113/90405",
            "２０２６１１１３０９０４０５",
        ] {
            assert!(suggested_name(invalid, OutputFormat::Png).is_err());
        }
    }

    use super::*;

    #[test]
    fn other_image_windows_can_exhaust_the_output_budget_before_decoding() {
        let error = decode_preview_reserved(&[], 0, 1, 1, true, MAX_SESSION_BYTES).unwrap_err();
        assert_eq!(error, "Capture memory budget exceeded");
    }

    #[test]
    fn png_only_capture_does_not_require_editor_ipc_headroom() {
        let retained = MAX_SESSION_BYTES - 12 * 1024 * 1024;
        assert!(encode_capture_png(&[1, 2, 3, 255], 1, 1, retained).is_ok());
        assert!(encode_preview_png(&[1, 2, 3, 255], 1, 1, retained).is_err());
    }

    #[test]
    fn direct_clipboard_budget_counts_live_allocations_without_an_editor_raster() {
        let rgba = 12_800 * 2_880 * 4;
        let capacity = rgba + 4_096;
        let png = 4 * 1024 * 1024;
        let room = MAX_SESSION_BYTES - (rgba * 2 + capacity + png * 2) as u64 - 8 * 1024 * 1024;
        assert!(check_capture_clipboard_budget(rgba, capacity, png, png, room).is_ok());
        assert!(check_capture_clipboard_budget(rgba, capacity, png, png, room + 1).is_err());
        assert!(check_capture_clipboard_budget(rgba, capacity, png, 0, room + 1).is_ok());
    }

    #[test]
    fn clipboard_bitmap_preserves_bottom_up_bgra_and_alpha() {
        let rgba = [255, 0, 0, 255, 15, 20, 30, 80];
        let dib = clipboard_dib_v5(&rgba, 1, 2).unwrap();
        assert_eq!(&dib[..12], &[124, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0]);
        assert_eq!(&dib[12..16], &[1, 0, 32, 0]);
        assert_eq!(&dib[52..56], &0xff00_0000_u32.to_le_bytes());
        assert_eq!(&dib[124..], &[30, 20, 15, 80, 0, 0, 255, 255]);
        assert!(clipboard_dib_v5(&rgba, 1, 1).is_err());
    }

    use image::ImageFormat;

    #[test]
    fn whiteboard_preserves_opaque_white_or_full_transparency() {
        for (transparent, channel) in [(false, 255), (true, 0)] {
            let image = encode_whiteboard(3, 2, transparent, 0).unwrap();
            assert_eq!(
                decode_captured_pixels(&image.png, 3, 2).unwrap(),
                [channel; 24]
            );
        }
        assert!(encode_whiteboard(0, 1, false, 0).is_err());
        assert!(encode_whiteboard(8193, 1, false, 0).is_err());
        assert!(encode_whiteboard(3, 2, true, MAX_SESSION_BYTES).is_err());
    }

    #[test]
    fn png_keeps_alpha_and_jpeg_flattens_on_white() {
        let rgba = [255, 0, 0, 255, 15, 20, 30, 0];
        let mut png = Vec::new();
        encode(&rgba, 2, 1, OutputFormat::Png, 0, &mut png).unwrap();
        let decoded = image::load_from_memory_with_format(&png, ImageFormat::Png)
            .unwrap()
            .to_rgba8();
        assert_eq!(decoded.as_raw(), &rgba);
        assert_eq!(
            decode_preview(&png, png.capacity(), 2, 1, false).unwrap().0,
            rgba
        );
        assert!(decode_preview(&png, png.capacity(), 1, 1, false).is_err());
        let retained = MAX_SESSION_BYTES - 8 * 1024 * 1024 - 16;
        assert_eq!(
            decode_captured_pixels_reserved(&png, 2, 1, retained).unwrap(),
            rgba
        );
        assert!(decode_captured_pixels_reserved(&png, 2, 1, retained + 1).is_err());
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("capture.png");
        save_captured_png(&path, &png, false).unwrap();
        assert_eq!(std::fs::read(&path).unwrap(), png);
        assert!(save_captured_png(&path, &png, false).is_err());
        let preview = encode_preview(CaptureSource::Desktop, 2, 1, rgba.to_vec(), 0).unwrap();
        assert_eq!(
            decode_preview(&preview.png, preview.png.capacity(), 2, 1, false)
                .unwrap()
                .0,
            rgba
        );
        assert!(encode_preview(
            CaptureSource::Desktop,
            2,
            1,
            rgba.to_vec(),
            MAX_SESSION_BYTES
        )
        .is_err());

        for (alpha, expected) in [(0, 255), (128, 127)] {
            let mut jpeg = Vec::new();
            encode(
                &[0, 0, 0, alpha].repeat(64),
                8,
                8,
                OutputFormat::Jpeg,
                0,
                &mut jpeg,
            )
            .unwrap();
            let decoded = image::load_from_memory_with_format(&jpeg, ImageFormat::Jpeg)
                .unwrap()
                .to_rgb8();
            assert_eq!(decoded.dimensions(), (8, 8));
            assert!(decoded
                .as_raw()
                .iter()
                .all(|value| (i16::from(*value) - expected).abs() <= 3));
        }
    }

    #[test]
    fn checks_extensions_and_rejects_bad_input_before_writing() {
        assert_eq!(
            output_path(Path::new("picture"), OutputFormat::Png).unwrap(),
            Path::new("picture.png")
        );
        assert_eq!(
            output_path(Path::new("picture.JPEG"), OutputFormat::Jpeg).unwrap(),
            Path::new("picture.JPEG")
        );
        assert!(output_path(Path::new("picture.jpg"), OutputFormat::Png).is_err());
        let mut bytes = vec![7];
        assert!(encode(&[0, 1, 2], 1, 1, OutputFormat::Png, 0, &mut bytes).is_err());
        assert_eq!(bytes, [7]);
        assert!(encode(
            &[0, 0, 0, 0],
            1,
            1,
            OutputFormat::Png,
            MAX_SESSION_BYTES,
            &mut bytes
        )
        .is_err());
        assert_eq!(bytes, [7]);
        assert!(encode(
            &vec![0; 70_000 * 4],
            70_000,
            1,
            OutputFormat::Jpeg,
            0,
            &mut bytes
        )
        .is_err());
        assert_eq!(bytes, [7]);
    }

    #[test]
    fn lossless_webp_keeps_alpha_and_requires_overwrite_for_the_final_path() {
        let directory = tempfile::tempdir().unwrap();
        let stem = directory.path().join("capture");
        let format = OutputFormat::Webp;
        let rgba = [255, 0, 0, 255, 15, 20, 30, 64, 42, 43, 44, 0];
        let path = save(&stem, format, &rgba, 3, 1, 0, false).unwrap();
        assert_eq!(path, stem.with_extension("webp"));
        let bytes = fs::read(&path).unwrap();
        assert_eq!(&bytes[8..16], b"WEBPVP8L");
        let decoded = image::load_from_memory_with_format(&bytes, ImageFormat::WebP)
            .unwrap()
            .to_rgba8();
        assert_eq!(decoded.dimensions(), (3, 1));
        assert_eq!(decoded.as_raw(), &rgba);
        assert!(save(&path, format, &[0, 0, 0, 0], 1, 1, 0, false).is_err());
        assert!(save(&stem, format, &[0, 0, 0, 0], 1, 1, 0, true).is_err());
        assert!(save(&path, format, &rgba, 3, 1, MAX_SESSION_BYTES, true).is_err());
        assert_eq!(fs::read(path).unwrap(), bytes);
        assert_eq!(fs::read_dir(directory.path()).unwrap().count(), 1);
        assert!(output_path(&stem.with_extension("WEBP"), format).is_ok());
        assert!(output_path(&stem.with_extension("png"), format).is_err());
        assert!(
            encode(&vec![0; 16_385 * 4], 16_385, 1, format, 0, Vec::new())
                .unwrap_err()
                .contains("16384")
        );
    }

    #[test]
    fn webp_budget_allows_the_frame_buffer_to_move_when_growing() {
        let width = 2048;
        let height = 2048;
        let rgba = vec![0; (width * height * 4) as usize];
        // 16 MiB input, 16 MiB encoder copy, 32 MiB new frame, 16 MiB old frame,
        // and 8 MiB of workspace headroom.
        let available = MAX_SESSION_BYTES - 88 * 1024 * 1024;
        let encode_with = |retained| {
            encode(
                &rgba,
                width,
                height,
                OutputFormat::Webp,
                retained,
                std::io::sink(),
            )
        };
        assert_eq!(
            encode_with(available + 1).unwrap_err(),
            "Capture memory budget exceeded"
        );
        assert!(encode_with(available).is_ok());
    }

    #[test]
    fn propagates_writer_errors() {
        struct Broken;
        impl Write for Broken {
            fn write(&mut self, _: &[u8]) -> std::io::Result<usize> {
                Err(std::io::Error::other("disk full"))
            }
            fn flush(&mut self) -> std::io::Result<()> {
                Ok(())
            }
        }
        for format in [OutputFormat::Png, OutputFormat::Jpeg, OutputFormat::Webp] {
            assert!(encode(&[0, 0, 0, 255], 1, 1, format, 0, Broken)
                .unwrap_err()
                .contains("disk full"));
        }
    }

    #[test]
    fn failed_or_unconfirmed_saves_preserve_existing_file() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("capture.png");
        fs::write(&path, b"old file").unwrap();
        assert!(save(&path, OutputFormat::Png, &[0, 0, 0, 255], 1, 1, 0, false).is_err());
        assert!(save(
            &dir.path().join("capture"),
            OutputFormat::Png,
            &[0, 0, 0, 255],
            1,
            1,
            0,
            true
        )
        .is_err());
        assert!(save_using(&path, true, |file| {
            file.write_all(b"partial").unwrap();
            Err("disk full".into())
        })
        .is_err());
        assert_eq!(fs::read(&path).unwrap(), b"old file");
        assert_eq!(fs::read_dir(dir.path()).unwrap().count(), 1);
        assert!(save_using(&path, true, |file| {
            file.write_all(b"new image").unwrap();
            fs::write(&path, b"changed elsewhere").unwrap();
            Ok(())
        })
        .is_err());
        assert_eq!(fs::read(&path).unwrap(), b"changed elsewhere");
        fs::write(&path, b"old file").unwrap();

        #[cfg(unix)]
        {
            let link = dir.path().join("link.png");
            std::os::unix::fs::symlink(&path, &link).unwrap();
            assert!(save(&link, OutputFormat::Png, &[0, 0, 0, 255], 1, 1, 0, true).is_err());
            assert_eq!(fs::read(&path).unwrap(), b"old file");
            fs::remove_file(link).unwrap();
        }

        let original_permissions = fs::metadata(&path).unwrap().permissions();
        let mut permissions = original_permissions.clone();
        permissions.set_readonly(true);
        fs::set_permissions(&path, permissions).unwrap();
        assert!(save(&path, OutputFormat::Png, &[0, 0, 0, 255], 1, 1, 0, true).is_err());
        assert_eq!(fs::read(&path).unwrap(), b"old file");
        fs::set_permissions(&path, original_permissions).unwrap();

        save(&path, OutputFormat::Png, &[255, 0, 0, 255], 1, 1, 0, true).unwrap();
        assert_eq!(
            image::open(&path).unwrap().to_rgba8().as_raw(),
            &[255, 0, 0, 255]
        );
        assert_eq!(fs::read_dir(dir.path()).unwrap().count(), 1);
        let created = save(
            &dir.path().join("new"),
            OutputFormat::Jpeg,
            &[0, 0, 0, 0],
            1,
            1,
            0,
            false,
        )
        .unwrap();
        assert_eq!(created, dir.path().join("new.jpg"));
        assert_eq!(image::open(created).unwrap().dimensions(), (1, 1));
        assert_eq!(fs::read_dir(dir.path()).unwrap().count(), 2);
    }

    #[test]
    fn jpeg_save_uses_configured_quality_and_png_output_is_independent() {
        const SIZE: u32 = 64;
        let rgba: Vec<_> = (0..SIZE * SIZE)
            .flat_map(|pixel| {
                let x = pixel % SIZE;
                let y = pixel / SIZE;
                let channel = ((17 * x + 13 * y + x * y) % 256) as u8;
                [channel, channel, channel, 255]
            })
            .collect();
        let dir = tempfile::tempdir().unwrap();
        let export = |path, format, quality| {
            let encoding = OutputEncoding {
                format,
                jpeg_quality: JpegQuality::try_from(quality).unwrap(),
            };
            let path = save(
                &dir.path().join(path),
                encoding,
                &rgba,
                SIZE,
                SIZE,
                0,
                false,
            )
            .unwrap();
            fs::read(path).unwrap()
        };
        let low = export("low.jpg", OutputFormat::Jpeg, 1);
        let high = export("high.jpg", OutputFormat::Jpeg, 100);
        let distortion = |jpeg: &[u8]| {
            let decoded = image::load_from_memory_with_format(jpeg, ImageFormat::Jpeg)
                .unwrap()
                .into_rgba8();
            assert_eq!(decoded.dimensions(), (SIZE, SIZE));
            rgba.iter()
                .zip(decoded.as_raw())
                .map(|(&a, &b)| u64::from(a.abs_diff(b)))
                .sum::<u64>()
        };
        assert!(high.len() > low.len());
        assert!(distortion(&high) < distortion(&low));

        let explicit_default = export("default.jpg", OutputFormat::Jpeg, 90);
        let mut legacy = Vec::new();
        encode(&rgba, SIZE, SIZE, OutputFormat::Jpeg, 0, &mut legacy).unwrap();
        assert_eq!(explicit_default, legacy);
        assert_eq!(
            export("low.png", OutputFormat::Png, 1),
            export("high.png", OutputFormat::Png, 100)
        );
    }
}
