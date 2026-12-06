use std::{
    borrow::Cow,
    fs::{File, OpenOptions},
    io::{Cursor, Read},
    path::Path,
};

use image::{
    codecs::tiff::TiffDecoder, ColorType, DynamicImage, ImageDecoder, ImageFormat, ImageReader,
};

use crate::{
    capture::{validate_image_size, CaptureSource, CapturedImage},
    composition::MAX_SESSION_BYTES,
    output::encode_preview,
};

mod gif;
mod ico;
mod tga;
mod tiff;

pub use self::gif::{GifAnimation, GifAnimationFrame};

pub const IMAGE_FILE_EXTENSIONS: &[&str] = &[
    "png", "jpg", "jpeg", "bmp", "ico", "tga", "tif", "tiff", "gif",
];
pub const COLOR_CARD_SIZE: [u32; 2] = [160, 100];
const MAX_FILE_BYTES: u64 = 32 * 1024 * 1024;
const DECODER_OVERHEAD: u64 = 8 * 1024 * 1024;
const IMPORT_MEMORY_ERROR: &str = "图片超出当前会话内存预算。";
const PNG_SIGNATURE: &[u8; 8] = b"\x89PNG\r\n\x1a\n";
const SINGLE_ICO_HEADER_BYTES: usize = 22;

pub struct ImportedImage {
    pub image: CapturedImage,
    pub animation: Option<GifAnimation>,
}

pub fn import_image_file(path: &Path, retained: u64) -> Result<CapturedImage, String> {
    let bytes = read_image_file(path, retained)?;
    import_image(
        &bytes,
        retained,
        path.extension().and_then(|extension| extension.to_str()),
    )
}

pub fn import_image_file_with_animation(
    path: &Path,
    retained: u64,
) -> Result<ImportedImage, String> {
    let bytes = read_image_file(path, retained)?;
    if matches!(image::guess_format(&bytes), Ok(ImageFormat::Gif)) {
        return import_gif_with_animation(bytes, retained);
    }
    let image = import_image(
        &bytes,
        retained,
        path.extension().and_then(|extension| extension.to_str()),
    )?;
    Ok(ImportedImage {
        image,
        animation: None,
    })
}

/// Maximum encoded GIF length to read from the clipboard before inspecting the raster.
pub fn gif_clipboard_input_limit(retained: u64) -> usize {
    let available = MAX_SESSION_BYTES
        .saturating_sub(retained)
        .saturating_sub(DECODER_OVERHEAD);
    (available / 4).min(MAX_FILE_BYTES) as usize
}

pub fn import_clipboard_gif(bytes: Vec<u8>, retained: u64) -> Result<ImportedImage, String> {
    if bytes.is_empty() || bytes.len() as u64 > MAX_FILE_BYTES {
        return Err("剪贴板 GIF 为空或超过 32 MiB。".into());
    }
    if bytes.len() > gif_clipboard_input_limit(retained) {
        return Err(IMPORT_MEMORY_ERROR.into());
    }
    if !matches!(image::guess_format(&bytes), Ok(ImageFormat::Gif)) {
        return Err("无法识别剪贴板 GIF 格式。".into());
    }
    import_gif_with_animation(bytes, retained)
}

fn import_gif_with_animation(bytes: Vec<u8>, retained: u64) -> Result<ImportedImage, String> {
    // The first-frame decoder charges the source length. Include the rest of its allocation.
    let first_retained = retained
        .checked_add((bytes.capacity() - bytes.len()) as u64)
        .ok_or(IMPORT_MEMORY_ERROR)?;
    let image = import_gif_first_frame(&bytes, first_retained)?;
    // A valid first frame remains usable if a later frame fails or exceeds its budget.
    let animation = gif::decode_animation(bytes, retained, &image).unwrap_or(None);
    Ok(ImportedImage { image, animation })
}

fn import_gif_first_frame(bytes: &[u8], retained: u64) -> Result<CapturedImage, String> {
    let frame = gif::decode_first(bytes, MAX_SESSION_BYTES.saturating_sub(retained))?;
    encode_preview(
        CaptureSource::Desktop,
        frame.width,
        frame.height,
        frame.rgba,
        retained + bytes.len() as u64,
    )
}

fn read_image_file(path: &Path, retained: u64) -> Result<Vec<u8>, String> {
    let error = |error: std::io::Error| format!("无法读取图片文件（{}）。", error.kind());
    let mut file = open_image_file(path).map_err(error)?;
    let metadata = file.metadata().map_err(error)?;
    let size = metadata.len();
    if !metadata.is_file() || !(1..=MAX_FILE_BYTES).contains(&size) {
        return Err("请选择一个不超过 32 MiB 的非空图片文件。".into());
    }
    if retained.saturating_add(size * 3 + DECODER_OVERHEAD) > MAX_SESSION_BYTES {
        return Err(IMPORT_MEMORY_ERROR.into());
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
    Ok(bytes)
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

fn import_image(
    bytes: &[u8],
    retained: u64,
    extension: Option<&str>,
) -> Result<CapturedImage, String> {
    let format = match image::guess_format(bytes) {
        Ok(format) => format,
        // TGA has no reliable signature, so it needs a filename from the file import path.
        Err(_) if extension.is_some_and(|value| value.eq_ignore_ascii_case("tga")) => {
            ImageFormat::Tga
        }
        Err(_) => return Err("无法识别图片文件格式。".into()),
    };
    let file_bytes = bytes.len() as u64;
    let available = MAX_SESSION_BYTES.saturating_sub(retained);
    let file_budget = file_bytes.saturating_mul(3);
    if available < file_budget.saturating_add(DECODER_OVERHEAD) {
        return Err(IMPORT_MEMORY_ERROR.into());
    }
    let (decode_format, image_bytes, icon_dimensions) = match format {
        ImageFormat::Png | ImageFormat::Jpeg | ImageFormat::Bmp | ImageFormat::Tga => {
            (format, Cow::Borrowed(bytes), None)
        }
        ImageFormat::Gif => return import_gif_first_frame(bytes, retained),
        ImageFormat::Tiff => return import_tiff(bytes, retained, available - file_budget),
        ImageFormat::Ico => {
            let icon = ico::select_icon(bytes)?;
            let (decode_format, image_bytes) = if icon.payload.starts_with(PNG_SIGNATURE) {
                // The standalone PNG decoder receives limits before it reads any image metadata.
                (ImageFormat::Png, Cow::Borrowed(icon.payload))
            } else {
                let bitmap_budget = available - file_budget - DECODER_OVERHEAD;
                (
                    format,
                    Cow::Owned(isolated_ico_bitmap(&icon, bitmap_budget)?),
                )
            };
            (decode_format, image_bytes, Some(icon.dimensions))
        }
        _ => return Err("支持导入 PNG、JPEG、BMP、ICO、TGA、TIFF 和 GIF 图片。".into()),
    };
    let wrapper_bytes = match &image_bytes {
        Cow::Owned(bytes) => bytes.capacity() as u64,
        Cow::Borrowed(_) => 0,
    };
    let input_budget = file_budget.saturating_add(wrapper_bytes);
    let invalid = |_| "图片文件损坏或超出解码限制。".to_string();
    let mut reader = ImageReader::with_format(Cursor::new(image_bytes.as_ref()), decode_format);
    let mut limits = image::Limits::default();
    let [max_width, max_height] = icon_dimensions.unwrap_or([64_000_000; 2]);
    limits.max_image_width = Some(max_width);
    limits.max_image_height = Some(max_height);
    let remaining = available.saturating_sub(input_budget);
    limits.max_alloc = Some(if let Some([width, height]) = icon_dimensions {
        remaining
            .checked_sub(u64::from(width) * u64::from(height) * 16 + DECODER_OVERHEAD)
            .ok_or(IMPORT_MEMORY_ERROR)?
    } else {
        remaining
    });
    reader.limits(limits);
    let mut decoder = reader.into_decoder().map_err(invalid)?;
    let (width, height) = decoder.dimensions();
    if let Some(expected) = icon_dimensions {
        let color = decoder.color_type();
        let supported_color = color == ColorType::Rgba8
            || (decode_format == ImageFormat::Png && color == ColorType::Rgb8);
        if [width, height] != expected || !supported_color {
            return Err("ICO 图像尺寸或颜色格式无效。".into());
        }
    }
    validate_image_size(width, height).map_err(str::to_owned)?;
    // Allow working space for progressive JPEG, 16-bit PNG and RGBA conversion.
    let pixel_budget = u64::from(width) * u64::from(height) * 16;
    if available
        < pixel_budget
            .saturating_add(input_budget)
            .saturating_add(DECODER_OVERHEAD)
    {
        return Err(IMPORT_MEMORY_ERROR.into());
    }
    let tga_alpha = (format == ImageFormat::Tga)
        .then(|| tga::validate(bytes))
        .transpose()?;
    let orientation = icon_dimensions
        .is_none()
        .then(|| decoder.orientation().map_err(invalid))
        .transpose()?;
    let mut decoded = DynamicImage::from_decoder(decoder).map_err(invalid)?;
    drop(image_bytes);
    if let Some(orientation) = orientation {
        decoded.apply_orientation(orientation);
    }
    let rgba = decoded.into_rgba8();
    let (width, height) = rgba.dimensions();
    let mut rgba = rgba.into_raw();
    match tga_alpha {
        Some(tga::AlphaMode::Opaque) => {
            for [_, _, _, alpha] in rgba.as_chunks_mut::<4>().0 {
                *alpha = 255;
            }
        }
        Some(tga::AlphaMode::Premultiplied) => {
            for [red, green, blue, alpha] in rgba.as_chunks_mut::<4>().0 {
                let alpha = u16::from(*alpha);
                for channel in [red, green, blue] {
                    let scaled = u16::from(*channel) * 255 + alpha / 2;
                    *channel = scaled.checked_div(alpha).unwrap_or(0).min(255) as u8;
                }
            }
        }
        Some(tga::AlphaMode::Straight) | None => {}
    }
    encode_preview(
        CaptureSource::Desktop,
        width,
        height,
        rgba,
        retained + file_bytes,
    )
}

fn import_tiff(bytes: &[u8], retained: u64, decoder_budget: u64) -> Result<CapturedImage, String> {
    let info = tiff::validate(bytes)?;
    let [width, height] = info.dimensions;
    validate_image_size(width, height).map_err(str::to_owned)?;
    let output_bytes = u64::from(width) * u64::from(height) * 4;
    // Budget both typed buffers during decode or rotation, and the eventual RGBA8 conversion.
    let raster_budget = (info.raster_bytes * 2).max(info.raster_bytes + output_bytes);
    // First-page IFD limits bound constructor metadata. The fixed allowance also holds codec scratch.
    if decoder_budget < raster_budget + info.max_strip_bytes + DECODER_OVERHEAD {
        return Err(IMPORT_MEMORY_ERROR.into());
    }

    let invalid = |_| "TIFF 文件损坏或超出解码限制。".to_string();
    let mut decoder = TiffDecoder::new(Cursor::new(bytes)).map_err(invalid)?;
    if decoder.dimensions() != (width, height) || decoder.total_bytes() != info.raster_bytes {
        return Err("TIFF 首页尺寸或像素格式无效。".into());
    }
    let mut limits = image::Limits::default();
    limits.max_image_width = Some(width);
    limits.max_image_height = Some(height);
    // The wrapper subtracts its typed raster cost from max_alloc to set the strip byte limit.
    limits.max_alloc = Some(info.raster_bytes + info.max_strip_bytes);
    decoder.set_limits(limits).map_err(invalid)?;
    let orientation = decoder.orientation().map_err(invalid)?;
    let mut decoded = DynamicImage::from_decoder(decoder).map_err(invalid)?;
    if info.associated_alpha {
        unassociate_tiff_alpha(&mut decoded)?;
    }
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

fn unassociate_tiff_alpha(image: &mut DynamicImage) -> Result<(), String> {
    let straight_sample = |value: u32, alpha: u32, maximum: u32| {
        let scaled = value * maximum + alpha / 2;
        scaled.checked_div(alpha).unwrap_or(0).min(maximum)
    };
    match image {
        DynamicImage::ImageRgba8(rgba) => {
            for [red, green, blue, alpha] in rgba.as_mut().as_chunks_mut::<4>().0 {
                for channel in [red, green, blue] {
                    *channel = straight_sample(u32::from(*channel), u32::from(*alpha), 255) as u8;
                }
            }
        }
        DynamicImage::ImageRgba16(rgba) => {
            for [red, green, blue, alpha] in rgba.as_mut().as_chunks_mut::<4>().0 {
                for channel in [red, green, blue] {
                    *channel =
                        straight_sample(u32::from(*channel), u32::from(*alpha), 65_535) as u16;
                }
            }
        }
        _ => return Err("TIFF 首页的透明度格式无效。".into()),
    }
    Ok(())
}

fn isolated_ico_bitmap(icon: &ico::IconEntry<'_>, available: u64) -> Result<Vec<u8>, String> {
    let size = SINGLE_ICO_HEADER_BYTES + icon.payload.len();
    if size as u64 > available {
        return Err(IMPORT_MEMORY_ERROR.into());
    }
    let mut bytes = Vec::new();
    bytes
        .try_reserve_exact(size)
        .map_err(|_| "无法分配图片文件缓冲区。")?;
    // Keep the pinned decoder's DIB alpha mask behavior on just the selected entry.
    bytes.extend_from_slice(&[0, 0, 1, 0, 1, 0]);
    bytes.extend_from_slice(icon.directory);
    bytes[SINGLE_ICO_HEADER_BYTES - 4..]
        .copy_from_slice(&(SINGLE_ICO_HEADER_BYTES as u32).to_le_bytes());
    bytes.extend_from_slice(icon.payload);
    Ok(bytes)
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

    use image::{
        codecs::{
            ico::{IcoEncoder, IcoFrame},
            tga::TgaEncoder,
        },
        ExtendedColorType, ImageEncoder,
    };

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
    fn imports_gif87a_by_signature() {
        let input = b"GIF87a\x02\0\x01\0\x80\0\0\
                      \x11\x22\x33\x0a\x14\x1e\
                      \x2c\0\0\0\0\x02\0\x01\0\0\
                      \x02\x02\x44\x0a\0\x3b";
        let file = tempfile::NamedTempFile::new().unwrap();
        fs::write(file.path(), input).unwrap();

        let image = import_image_file(file.path(), 0).unwrap();
        assert_eq!((image.width, image.height), (2, 1));
        assert_eq!(
            decode_captured_pixels(&image.png, 2, 1).unwrap(),
            [17, 34, 51, 255, 10, 20, 30, 255]
        );
        let clipboard = import_clipboard_gif(input.to_vec(), 0).unwrap();
        assert!(clipboard.animation.is_none());
        assert_eq!(clipboard.image.png, image.png);

        let retained = MAX_SESSION_BYTES - 24 * 1024 * 1024;
        assert!(import_clipboard_gif(input.to_vec(), retained).is_ok());
        let mut buffer_with_spare = Vec::with_capacity(20 * 1024 * 1024);
        buffer_with_spare.extend_from_slice(input);
        assert_eq!(
            import_clipboard_gif(buffer_with_spare, retained)
                .err()
                .as_deref(),
            Some(IMPORT_MEMORY_ERROR)
        );
    }

    #[test]
    fn imports_first_gif89a_frame_on_the_logical_canvas() {
        let mut input = Vec::new();
        let mut encoder = ::gif::Encoder::new(&mut input, 4, 3, &[10, 20, 30, 40, 50, 60]).unwrap();
        encoder
            .write_frame(&::gif::Frame {
                left: 1,
                top: 1,
                width: 2,
                height: 1,
                transparent: Some(0),
                palette: Some(vec![90, 100, 110, 120, 130, 140]),
                buffer: Cow::Borrowed(&[0, 1]),
                ..::gif::Frame::default()
            })
            .unwrap();
        encoder
            .write_frame(&::gif::Frame {
                width: 4,
                height: 3,
                buffer: Cow::Borrowed(&[1; 12]),
                ..::gif::Frame::default()
            })
            .unwrap();
        encoder.into_inner().unwrap();
        assert!(input.starts_with(b"GIF89a"));

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("animated.GIF");
        fs::write(&path, &input).unwrap();
        let image = import_image_file(&path, 0).unwrap();
        let mut expected = [0; 4 * 3 * 4];
        expected[24..28].copy_from_slice(&[120, 130, 140, 255]);
        assert_eq!((image.width, image.height), (4, 3));
        assert_eq!(decode_captured_pixels(&image.png, 4, 3).unwrap(), expected);

        let budget = input.len() as u64 * 4 + DECODER_OVERHEAD + expected.len() as u64 + 2;
        assert_eq!(
            import_image_file(&path, MAX_SESSION_BYTES - budget + 1)
                .err()
                .as_deref(),
            Some(IMPORT_MEMORY_ERROR)
        );
    }

    #[test]
    fn imports_gif_animation_by_signature_and_preserves_the_first_frame_on_late_failure() {
        let mut input = Vec::new();
        let mut encoder = ::gif::Encoder::new(&mut input, 1, 1, &[10, 20, 30, 40, 50, 60]).unwrap();
        encoder
            .write_frame(&::gif::Frame {
                width: 1,
                height: 1,
                delay: 7,
                buffer: Cow::Borrowed(&[0]),
                ..::gif::Frame::default()
            })
            .unwrap();
        let second_start = encoder.get_ref().len();
        encoder
            .write_frame(&::gif::Frame {
                width: 1,
                height: 1,
                delay: 13,
                buffer: Cow::Borrowed(&[1]),
                ..::gif::Frame::default()
            })
            .unwrap();
        encoder.into_inner().unwrap();

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("animated.png");
        fs::write(&path, &input).unwrap();
        let poster = import_image_file(&path, 0).unwrap();
        let imported = import_image_file_with_animation(&path, 0).unwrap();
        assert_eq!(imported.image.png, poster.png);
        let animation = imported.animation.unwrap();
        assert_eq!(animation.first_delay_ms, 70);
        assert_eq!(animation.frames.len(), 1);
        let second = &animation.frames[0];
        assert_eq!(second.delay_ms, 130);
        assert_eq!(
            decode_captured_pixels(&second.image.png, 1, 1).unwrap(),
            [40, 50, 60, 255]
        );
        assert_eq!(animation.original_gif, input);

        let mut padded = input.clone();
        // Carry suffix bytes in the decoder's read buffer and beyond it.
        padded.extend([b';'; 16 * 1024]);
        fs::write(&path, &padded).unwrap();
        let imported = import_image_file_with_animation(&path, 0).unwrap();
        let animation = imported.animation.unwrap();
        assert_eq!(animation.original_gif, input);
        assert!(animation.original_gif.capacity() >= padded.len());
        assert_eq!(imported.image.png, poster.png);

        let allocation = padded.as_ptr();
        let clipboard = import_clipboard_gif(padded, 0).unwrap();
        let animation = clipboard.animation.unwrap();
        assert_eq!(clipboard.image.png, poster.png);
        assert_eq!(animation.original_gif, input);
        assert_eq!(animation.original_gif.as_ptr(), allocation);
        assert_eq!(animation.frames.len(), 1);

        fs::write(&path, &input[..second_start + 1]).unwrap();
        let fallback = import_image_file_with_animation(&path, 0).unwrap();
        assert!(fallback.animation.is_none());
        assert_eq!(fallback.image.png, poster.png);
        let fallback = import_clipboard_gif(input[..second_start + 1].to_vec(), 0).unwrap();
        assert!(fallback.animation.is_none());
        assert_eq!(fallback.image.png, poster.png);

        fs::write(&path, &input[..input.len() - 1]).unwrap();
        let fallback = import_image_file_with_animation(&path, 0).unwrap();
        assert!(fallback.animation.is_none());
        assert_eq!(fallback.image.png, poster.png);

        let path = directory.path().join("still.gif");
        fs::write(&path, &poster.png).unwrap();
        let imported = import_image_file_with_animation(&path, 0).unwrap();
        assert!(imported.animation.is_none());
        assert_eq!(imported.image.png, poster.png);
    }

    #[test]
    fn clipboard_gif_requires_its_own_signature_and_bounded_input() {
        assert_eq!(gif_clipboard_input_limit(0), MAX_FILE_BYTES as usize);
        assert_eq!(gif_clipboard_input_limit(u64::MAX), 0);
        let retained = MAX_SESSION_BYTES - DECODER_OVERHEAD - 4 * 5 - 3;
        assert_eq!(gif_clipboard_input_limit(retained), 5);
        assert_eq!(
            import_clipboard_gif(b"GIF89a".to_vec(), retained)
                .err()
                .as_deref(),
            Some(IMPORT_MEMORY_ERROR)
        );
        assert!(import_clipboard_gif(Vec::new(), 0).is_err());
        assert!(import_clipboard_gif(b"GIF89a".to_vec(), 0).is_err());
        let png = crate::output::encode_preview_png(&[17, 34, 51, 68], 1, 1, 0).unwrap();
        assert_eq!(
            import_clipboard_gif(png, 0).err().as_deref(),
            Some("无法识别剪贴板 GIF 格式。")
        );
    }

    fn append_tiff_directory(
        bytes: &mut Vec<u8>,
        entries: &[(u16, u16, u32, u32)],
    ) -> (u32, usize) {
        let directory_offset = bytes.len() as u32;
        bytes.extend_from_slice(&(entries.len() as u16).to_le_bytes());
        for (tag, kind, count, value) in entries {
            bytes.extend_from_slice(&tag.to_le_bytes());
            bytes.extend_from_slice(&kind.to_le_bytes());
            bytes.extend_from_slice(&count.to_le_bytes());
            bytes.extend_from_slice(&value.to_le_bytes());
        }
        let next_directory = bytes.len();
        bytes.extend_from_slice(&0_u32.to_le_bytes());
        (directory_offset, next_directory)
    }

    #[test]
    fn imports_the_first_tiff_page_by_signature() {
        let mut input = b"II*\0\0\0\0\0".to_vec();
        input.extend_from_slice(&[20, 80]);
        let gray_page = |strip_offset| {
            [
                (256, 4, 1, 2), // width
                (257, 4, 1, 1), // height
                (258, 3, 1, 8), // bits per sample
                (262, 3, 1, 1), // black is zero
                (273, 4, 1, strip_offset),
                (279, 4, 1, 2), // strip bytes
            ]
        };
        let (first, first_next) = append_tiff_directory(&mut input, &gray_page(8));
        let second_pixels = input.len() as u32;
        input.extend_from_slice(&[111, 172]);
        let (second, _) = append_tiff_directory(&mut input, &gray_page(second_pixels));
        input[4..8].copy_from_slice(&first.to_le_bytes());
        input[first_next..first_next + 4].copy_from_slice(&second.to_le_bytes());
        let file = tempfile::NamedTempFile::new().unwrap();
        fs::write(file.path(), &input).unwrap();

        let image = import_image_file(file.path(), 0).unwrap();
        assert_eq!((image.width, image.height), (2, 1));
        assert_eq!(
            decode_captured_pixels(&image.png, 2, 1).unwrap(),
            [20, 20, 20, 255, 80, 80, 80, 255]
        );
    }

    #[test]
    fn imports_tiff_with_portrait_orientation_and_native_precision_alpha() {
        let mut input = b"II*\0\0\0\0\0".to_vec();
        let pixels = [8192_u16, 4096, 0, 32768, 0, 0, 0, 0];
        for sample in pixels {
            input.extend_from_slice(&sample.to_le_bytes());
        }
        let bit_depth_offset = input.len() as u32;
        for _ in 0..4 {
            input.extend_from_slice(&16_u16.to_le_bytes());
        }
        let (first, _) = append_tiff_directory(
            &mut input,
            &[
                (256, 4, 1, 2),
                (257, 4, 1, 1),
                (258, 3, 4, bit_depth_offset),
                (262, 3, 1, 2), // RGB
                (273, 4, 1, 8), // strip offset
                (274, 3, 1, 6), // 90 degrees clockwise
                (277, 3, 1, 4), // RGBA samples
                (279, 4, 1, 16),
                (338, 3, 1, 1), // associated alpha
            ],
        );
        input[4..8].copy_from_slice(&first.to_le_bytes());

        let image = import_image(&input, 0, None).unwrap();
        assert_eq!((image.width, image.height), (1, 2));
        assert_eq!(
            decode_captured_pixels(&image.png, 1, 2).unwrap(),
            [64, 32, 0, 128, 0, 0, 0, 0]
        );
    }

    #[test]
    fn imports_tiff_packbits_gray1_and_accounts_for_the_expanded_raster() {
        let mut input = b"II*\0\0\0\0\0".to_vec();
        input.extend_from_slice(&[0, 0b1010_0101]); // One literal PackBits byte.
        let (first, _) = append_tiff_directory(
            &mut input,
            &[
                (256, 4, 1, 8),
                (257, 4, 1, 1),
                (259, 3, 1, 32773),
                (262, 3, 1, 1),
                (273, 4, 1, 8),
                (279, 4, 1, 2),
            ],
        );
        input[4..8].copy_from_slice(&first.to_le_bytes());

        let image = import_image(&input, 0, None).unwrap();
        assert_eq!((image.width, image.height), (8, 1));
        let expected: Vec<_> = [255, 0, 255, 0, 0, 255, 0, 255]
            .into_iter()
            .flat_map(|gray| [gray, gray, gray, 255])
            .collect();
        assert_eq!(decode_captured_pixels(&image.png, 8, 1).unwrap(), expected);

        let raster_budget = 8 + 8 * 4;
        let available = input.len() as u64 * 3 + DECODER_OVERHEAD + 2 + raster_budget - 1;
        assert_eq!(
            import_image(&input, MAX_SESSION_BYTES - available, None)
                .err()
                .as_deref(),
            Some(IMPORT_MEMORY_ERROR)
        );
    }

    #[test]
    fn imports_footerless_rgb_tga_from_a_case_insensitive_filename_and_corrects_origin() {
        let mut bytes = vec![0; 18];
        bytes[2] = 2; // Uncompressed true color.
        bytes[12..16].copy_from_slice(&[2, 0, 2, 0]);
        bytes[16] = 24;
        bytes[17] = 0x10; // Bottom-right origin.
        bytes.extend_from_slice(&[255, 255, 255, 255, 0, 0, 0, 255, 0, 0, 0, 255]);
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("pixels.TgA");
        fs::write(&path, &bytes).unwrap();

        let image = import_image_file(&path, 0).unwrap();
        assert_eq!((image.width, image.height), (2, 2));
        assert_eq!(
            decode_captured_pixels(&image.png, 2, 2).unwrap(),
            [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255]
        );
        assert!(import_image(&bytes, 0, None).is_err());

        let unknown_path = directory.path().join("pixels.data");
        fs::write(&unknown_path, &bytes).unwrap();
        assert!(import_image_file(&unknown_path, 0).is_err());
    }

    #[test]
    fn tga_extension_does_not_override_a_recognized_signature() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("renamed.tga");
        let rgba = [17, 34, 51, 68];
        let png = crate::output::encode_preview_png(&rgba, 1, 1, 0).unwrap();
        fs::write(&path, png).unwrap();
        let image = import_image_file(&path, 0).unwrap();
        assert_eq!(decode_captured_pixels(&image.png, 1, 1).unwrap(), rgba);

        fs::write(&path, b"RIFF\x04\0\0\0WEBP").unwrap();
        assert_eq!(
            import_image_file(&path, 0).err().as_deref(),
            Some("支持导入 PNG、JPEG、BMP、ICO、TGA、TIFF 和 GIF 图片。")
        );
    }

    #[test]
    fn imports_rle_tga_preserving_alpha_and_checks_the_pixel_budget() {
        let rgba = [255, 127, 0, 48, 255, 127, 0, 48, 0, 15, 255, 200];
        let mut bytes = Vec::new();
        TgaEncoder::new(&mut bytes)
            .write_image(&rgba, 3, 1, ExtendedColorType::Rgba8)
            .unwrap();
        assert_eq!(bytes[2], 10);
        let image = import_image(&bytes, 0, Some("tga")).unwrap();
        assert_eq!((image.width, image.height), (3, 1));
        assert_eq!(decode_captured_pixels(&image.png, 3, 1).unwrap(), rgba);

        let short_budget = 3 * 16 - 1;
        let retained = MAX_SESSION_BYTES - DECODER_OVERHEAD - bytes.len() as u64 * 3 - short_budget;
        assert_eq!(
            import_image(&bytes, retained, Some("tga")).err().as_deref(),
            Some(IMPORT_MEMORY_ERROR)
        );
    }

    #[test]
    fn tga_ignores_undefined_alpha_and_unpremultiplies_associated_alpha() {
        let stored = [64, 32, 0, 128, 1, 2, 3, 0];
        let mut bytes = Vec::new();
        TgaEncoder::new(&mut bytes)
            .disable_rle()
            .write_image(&stored, 2, 1, ExtendedColorType::Rgba8)
            .unwrap();
        let mut legacy = bytes.clone();
        legacy[17] &= 0xf0; // No alpha defined by the legacy image descriptor.
        let image = import_image(&legacy, 0, Some("tga")).unwrap();
        assert_eq!(
            decode_captured_pixels(&image.png, 2, 1).unwrap(),
            [64, 32, 0, 255, 1, 2, 3, 255]
        );

        let extension_offset = bytes.len();
        let extension_size = 495;
        bytes.resize(extension_offset + extension_size, 0);
        bytes[extension_offset..extension_offset + 2]
            .copy_from_slice(&(extension_size as u16).to_le_bytes());
        let attribute_index = extension_offset + extension_size - 1;
        bytes.extend_from_slice(&(extension_offset as u32).to_le_bytes());
        bytes.extend_from_slice(&0_u32.to_le_bytes()); // No developer directory.
        bytes.extend_from_slice(b"TRUEVISION-XFILE.\0");

        for (attribute_type, expected) in [
            (2, [64, 32, 0, 255, 1, 2, 3, 255]),
            (3, stored),
            (4, [128, 64, 0, 128, 0, 0, 0, 0]),
        ] {
            bytes[attribute_index] = attribute_type;
            let image = import_image(&bytes, 0, Some("tga")).unwrap();
            assert_eq!(decode_captured_pixels(&image.png, 2, 1).unwrap(), expected);
        }
    }

    #[test]
    fn imports_indexed_tga_using_its_color_map() {
        let mut bytes = vec![0; 18];
        bytes[1] = 1; // Color map present.
        bytes[2] = 1; // Uncompressed indexed color.
        bytes[5..8].copy_from_slice(&[2, 0, 24]); // Two BGR entries.
        bytes[12..16].copy_from_slice(&[2, 0, 1, 0]);
        bytes[16] = 8;
        bytes[17] = 0x20; // Top-left origin.
        bytes.extend_from_slice(&[0, 0, 255, 255, 0, 0, 1, 0]);

        let image = import_image(&bytes, 0, Some("tga")).unwrap();
        assert_eq!((image.width, image.height), (2, 1));
        assert_eq!(
            decode_captured_pixels(&image.png, 2, 1).unwrap(),
            [0, 0, 255, 255, 255, 0, 0, 255]
        );
    }

    #[test]
    fn imports_one_ico_frame_using_the_best_available_entry_and_preserves_alpha() {
        let rgba = [255, 127, 0, 48, 0, 15, 255, 255];
        let smaller = IcoFrame::as_png(&[9, 8, 7, 255], 1, 1, ExtendedColorType::Rgba8).unwrap();
        let larger = IcoFrame::as_png(&rgba, 2, 1, ExtendedColorType::Rgba8).unwrap();
        let mut input = Vec::new();
        IcoEncoder::new(&mut input)
            .encode_images(&[larger, smaller])
            .unwrap();
        let file = tempfile::NamedTempFile::new().unwrap();
        fs::write(file.path(), &input).unwrap();

        let image = import_image_file(file.path(), 0).unwrap();
        assert_eq!((image.width, image.height), (2, 1));
        assert_eq!(decode_captured_pixels(&image.png, 2, 1).unwrap(), rgba);

        // Even the unselected image needs to point within the container.
        input[34..38].copy_from_slice(&u32::MAX.to_le_bytes());
        assert!(import_image(&input, 0, None).is_err());
    }

    #[test]
    fn imports_an_ico_bitmap_entry_and_applies_its_alpha_mask() {
        let mut dib = vec![0; 52];
        dib[0..4].copy_from_slice(&40_u32.to_le_bytes()); // BITMAPINFOHEADER size
        dib[4..8].copy_from_slice(&2_u32.to_le_bytes()); // Width
        dib[8..12].copy_from_slice(&2_u32.to_le_bytes()); // Height including mask
        dib[12..14].copy_from_slice(&1_u16.to_le_bytes()); // Color planes
        dib[14..16].copy_from_slice(&32_u16.to_le_bytes()); // Bits per pixel
        dib[40..48].copy_from_slice(&[0, 0, 255, 255, 255, 0, 0, 255]); // BGRA pixels
        dib[48] = 0b1000_0000; // First pixel is transparent.
        let frame = IcoFrame::with_encoded(dib, 2, 1, ExtendedColorType::Rgba8).unwrap();
        let mut input = Vec::new();
        IcoEncoder::new(&mut input).encode_images(&[frame]).unwrap();

        let image = import_image(&input, 0, None).unwrap();
        assert_eq!((image.width, image.height), (2, 1));
        assert_eq!(
            decode_captured_pixels(&image.png, 2, 1).unwrap(),
            [255, 0, 0, 0, 0, 0, 255, 255]
        );
    }

    #[test]
    fn imports_opaque_png_bundled_in_ico() {
        let frame = IcoFrame::as_png(&[255, 127, 0], 1, 1, ExtendedColorType::Rgb8).unwrap();
        let mut input = Vec::new();
        IcoEncoder::new(&mut input).encode_images(&[frame]).unwrap();

        let image = import_image(&input, 0, None).unwrap();
        assert_eq!(
            decode_captured_pixels(&image.png, 1, 1).unwrap(),
            [255, 127, 0, 255]
        );
    }

    #[test]
    fn import_rejects_invalid_oversized_and_unaffordable_images() {
        assert!(import_image(b"not an image", 0, None).is_err());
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
