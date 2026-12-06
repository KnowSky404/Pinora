use std::{
    fs::{File, OpenOptions},
    io::{Cursor, Read},
    path::Path,
};

use image::{DynamicImage, ImageDecoder, ImageFormat, ImageReader};

use crate::{
    capture::{validate_image_size, CaptureSource, CapturedImage},
    composition::MAX_SESSION_BYTES,
    output::encode_preview,
};

pub const IMAGE_FILE_EXTENSIONS: &[&str] = &["png", "jpg", "jpeg", "bmp"];
pub const COLOR_CARD_SIZE: [u32; 2] = [160, 100];
const MAX_FILE_BYTES: u64 = 32 * 1024 * 1024;
const DECODER_OVERHEAD: u64 = 8 * 1024 * 1024;

pub fn import_image_file(path: &Path, retained: u64) -> Result<CapturedImage, String> {
    let error = |error: std::io::Error| format!("无法读取图片文件（{}）。", error.kind());
    let mut file = open_image_file(path).map_err(error)?;
    let metadata = file.metadata().map_err(error)?;
    let size = metadata.len();
    if !metadata.is_file() || !(1..=MAX_FILE_BYTES).contains(&size) {
        return Err("请选择一个不超过 32 MiB 的非空图片文件。".into());
    }
    if retained.saturating_add(size * 3 + DECODER_OVERHEAD) > MAX_SESSION_BYTES {
        return Err("图片超出当前会话内存预算。".into());
    }
    let mut bytes = Vec::new();
    bytes
        .try_reserve_exact(size as usize)
        .map_err(|_| "无法分配图片文件缓冲区。")?;
    bytes.resize(size as usize, 0);
    file.read_exact(&mut bytes).map_err(error)?;
    if file.read(&mut [0]).map_err(error)? != 0 {
        return Err("图片文件在读取过程中发生变化，请重试。".into());
    }
    import_image(&bytes, retained)
}

fn open_image_file(path: &Path) -> std::io::Result<File> {
    let mut options = OpenOptions::new();
    options.read(true);
    #[cfg(unix)]
    {
        use std::os::unix::fs::OpenOptionsExt;
        options.custom_flags(libc::O_NONBLOCK | libc::O_NOFOLLOW);
    }
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        use windows_sys::Win32::Storage::FileSystem::FILE_FLAG_OPEN_REPARSE_POINT;
        options.custom_flags(FILE_FLAG_OPEN_REPARSE_POINT);
    }
    let file = options.open(path)?;
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        use windows_sys::Win32::Storage::FileSystem::FILE_ATTRIBUTE_REPARSE_POINT;
        if file.metadata()?.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT != 0 {
            return Err(std::io::ErrorKind::InvalidInput.into());
        }
    }
    Ok(file)
}

fn import_image(bytes: &[u8], retained: u64) -> Result<CapturedImage, String> {
    let format = image::guess_format(bytes).map_err(|_| "无法识别图片文件格式。")?;
    if !matches!(
        format,
        ImageFormat::Png | ImageFormat::Jpeg | ImageFormat::Bmp
    ) {
        return Err("支持导入 PNG、JPEG 和 BMP 图片。".into());
    }
    let invalid = |_| "图片文件损坏或超出解码限制。".to_string();
    let mut reader = ImageReader::with_format(Cursor::new(bytes), format);
    let mut limits = image::Limits::default();
    limits.max_image_width = Some(64_000_000);
    limits.max_image_height = Some(64_000_000);
    let input_budget = (bytes.len() as u64).saturating_mul(3);
    limits.max_alloc =
        Some(MAX_SESSION_BYTES.saturating_sub(retained.saturating_add(input_budget)));
    reader.limits(limits);
    let mut decoder = reader.into_decoder().map_err(invalid)?;
    let (width, height) = decoder.dimensions();
    validate_image_size(width, height).map_err(str::to_owned)?;
    // Allow working space for progressive JPEG, 16-bit PNG and RGBA conversion.
    let pixel_budget = u64::from(width) * u64::from(height) * 16;
    if retained.saturating_add(pixel_budget + input_budget + DECODER_OVERHEAD) > MAX_SESSION_BYTES {
        return Err("图片超出当前会话内存预算。".into());
    }
    let orientation = decoder.orientation().map_err(invalid)?;
    let mut decoded = DynamicImage::from_decoder(decoder).map_err(invalid)?;
    decoded.apply_orientation(orientation);
    let rgba = decoded.into_rgba8();
    encode_preview(
        CaptureSource::Desktop,
        rgba.width(),
        rgba.height(),
        rgba.into_raw(),
        retained + bytes.len() as u64,
    )
}

/// Map a clipboard color to an opaque swatch while leaving the clipboard untouched.
pub fn import_color_text(text: &str, retained: u64) -> Result<Option<CapturedImage>, String> {
    Ok(import_color_card(text, retained)?.map(|(_, image)| image))
}

/// Keep the parsed color alongside the swatch so callers can identify true color cards.
pub fn import_color_card(
    text: &str,
    retained: u64,
) -> Result<Option<([u8; 3], CapturedImage)>, String> {
    let text = text.trim();
    if text.len() > 32 {
        return Ok(None);
    }
    let Some(rgb) = parse_rgb(text) else {
        return Ok(None);
    };
    Ok(Some((rgb, encode_color_card(rgb, retained)?)))
}

pub fn encode_color_card(
    [red, green, blue]: [u8; 3],
    retained: u64,
) -> Result<CapturedImage, String> {
    let [width, height] = COLOR_CARD_SIZE;
    let rgba = [red, green, blue, 255].repeat((width * height) as usize);
    encode_preview(CaptureSource::Desktop, width, height, rgba, retained)
}

fn parse_rgb(text: &str) -> Option<[u8; 3]> {
    if let Some(hex) = text.strip_prefix('#') {
        let bytes = hex.as_bytes();
        if !matches!(bytes.len(), 3 | 6) || !bytes.iter().all(u8::is_ascii_hexdigit) {
            return None;
        }
        return if bytes.len() == 3 {
            let component = |index| u8::from_str_radix(&hex[index..index + 1], 16).ok();
            Some([component(0)? * 17, component(1)? * 17, component(2)? * 17])
        } else {
            let component = |index| u8::from_str_radix(&hex[index..index + 2], 16).ok();
            Some([component(0)?, component(2)?, component(4)?])
        };
    }
    let mut channels = text
        .strip_prefix("rgb(")?
        .strip_suffix(')')?
        .split(',')
        .map(|value| value.trim().parse::<u8>().ok());
    let rgb = [channels.next()??, channels.next()??, channels.next()??];
    channels.next().is_none().then_some(rgb)
}

#[cfg(test)]
mod tests {
    use std::fs;

    use super::*;
    use crate::output::decode_captured_pixels;

    #[test]
    fn imports_lossless_pixels_using_file_signature() {
        let rgba = [255, 127, 0, 48, 0, 15, 255, 255];
        let input = crate::output::encode_preview_png(&rgba, 2, 1, 0).unwrap();
        let file = tempfile::NamedTempFile::new().unwrap();
        fs::write(file.path(), &input).unwrap();
        let image = import_image_file(file.path(), 0).unwrap();
        assert_eq!((image.width, image.height), (2, 1));
        assert_eq!(decode_captured_pixels(&image.png, 2, 1).unwrap(), rgba);
    }

    #[test]
    fn import_rejects_invalid_oversized_and_unaffordable_images() {
        assert!(import_image(b"not an image", 0).is_err());
        let file = tempfile::NamedTempFile::new().unwrap();
        file.as_file().set_len(MAX_FILE_BYTES + 1).unwrap();
        assert!(import_image_file(file.path(), 0).is_err());
        let png = crate::output::encode_preview_png(&[0; 4], 1, 1, 0).unwrap();
        fs::write(file.path(), png).unwrap();
        assert!(import_image_file(file.path(), MAX_SESSION_BYTES).is_err());
    }

    #[test]
    fn only_recognized_clipboard_colors_render_as_swatches() {
        assert_eq!(parse_rgb("#f80"), Some([255, 136, 0]));
        assert_eq!(parse_rgb("#Ff8000"), Some([255, 128, 0]));
        assert_eq!(parse_rgb("rgb(255, 128, 0)"), Some([255, 128, 0]));
        for invalid in [
            "#🌈aa",
            "#ffff",
            "rgb(256, 0, 0)",
            "rgb(1,2,3,4)",
            "capture.png",
        ] {
            assert_eq!(parse_rgb(invalid), None);
        }
        let image = import_color_text(" #123 ", 0).unwrap().unwrap();
        let pixels = decode_captured_pixels(&image.png, image.width, image.height).unwrap();
        assert_eq!(&pixels[..4], &[17, 34, 51, 255]);
        assert_eq!(&pixels[pixels.len() - 4..], &[17, 34, 51, 255]);
    }

    #[test]
    fn editable_card_keeps_parsed_rgb_and_encodes_a_new_opaque_swatch() {
        let (rgb, original) = import_color_card(" rgb(10, 36, 254) ", 0).unwrap().unwrap();
        assert_eq!(rgb, [10, 36, 254]);
        let edited = encode_color_card([255, 0, 127], 0).unwrap();
        assert_eq!([original.width, original.height], COLOR_CARD_SIZE);
        assert_eq!([edited.width, edited.height], COLOR_CARD_SIZE);
        let pixels = decode_captured_pixels(&edited.png, edited.width, edited.height).unwrap();
        assert_eq!(
            pixels,
            [255, 0, 127, 255].repeat((edited.width * edited.height) as usize)
        );
        assert!(import_color_card("not a color", 0).unwrap().is_none());
        assert!(encode_color_card([1, 2, 3], MAX_SESSION_BYTES).is_err());
    }

    #[cfg(unix)]
    #[test]
    fn import_rejects_symlink_and_fifo_without_blocking() {
        use std::{ffi::CString, os::unix::ffi::OsStrExt};

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("alias.png");
        std::os::unix::fs::symlink("/dev/null", &path).unwrap();
        assert!(import_image_file(&path, 0).is_err());

        let fifo = directory.path().join("pipe.png");
        let fifo_path = CString::new(fifo.as_os_str().as_bytes()).unwrap();
        assert_eq!(unsafe { libc::mkfifo(fifo_path.as_ptr(), 0o600) }, 0);
        assert!(import_image_file(&fifo, 0).is_err());
    }
}
