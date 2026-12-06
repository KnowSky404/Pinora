use std::borrow::Cow;

use pinora_core::capture::{preview_budget, CapturedImage};

#[cfg(target_os = "macos")]
mod macos;
#[cfg(target_os = "windows")]
mod windows;

#[cfg(target_os = "macos")]
use macos::rasterize;
#[cfg(target_os = "windows")]
use windows::rasterize;

pub(super) const MAX_TEXT_UNITS: usize = 4_096;
const MAX_TEXT_LINES: usize = 128;
const FONT_SIZE: f64 = 16.0;
const PADDING: u32 = 12;
const MAX_CONTENT_WIDTH: u32 = 640;
const MAX_CONTENT_HEIGHT: u32 = 1_536;

struct TextBitmap {
    size: [u32; 2],
    rgba: Vec<u8>,
}

pub(super) fn render(text: &str, retained: u64) -> Result<CapturedImage, String> {
    let text = prepare_text(text)?;
    let TextBitmap {
        size: [width, height],
        rgba,
    } = rasterize(&text, retained)?;
    if rgba.chunks_exact(4).all(|pixel| pixel[..3] == [255; 3]) {
        return Err("剪贴板中没有可贴图的文字。".into());
    }
    super::bitmap(&rgba, width, height, retained)
}

fn prepare_text(text: &str) -> Result<Cow<'_, str>, String> {
    if text.encode_utf16().take(MAX_TEXT_UNITS + 1).count() > MAX_TEXT_UNITS {
        return Err("剪贴板文字过长，请复制更短的内容。".into());
    }
    let text = text.trim();
    if text.is_empty() {
        return Err("剪贴板中没有可贴图的文字。".into());
    }
    if text.contains('\0') {
        return Err("剪贴板文字包含无效字符。".into());
    }
    let text = if text.contains('\r') {
        Cow::Owned(text.replace("\r\n", "\n").replace('\r', "\n"))
    } else {
        Cow::Borrowed(text)
    };
    if text.lines().take(MAX_TEXT_LINES + 1).count() > MAX_TEXT_LINES {
        return Err("剪贴板文字行数过多，请复制更短的内容。".into());
    }
    Ok(text)
}

fn bitmap_size(
    content_width: f64,
    content_height: f64,
    retained: u64,
) -> Result<([u32; 2], usize), String> {
    if !(0.0..=f64::from(MAX_CONTENT_WIDTH)).contains(&content_width)
        || !(0.0..=f64::from(MAX_CONTENT_HEIGHT)).contains(&content_height)
        || content_height == 0.0
    {
        return Err("文字贴图尺寸过大或无效，请复制更短的内容。".into());
    }
    let width = content_width.ceil().max(1.0) as u32 + PADDING * 2;
    let height = content_height.ceil() as u32 + PADDING * 2;
    let rgba_len = u64::from(width) * u64::from(height) * 4;
    // Reserve a second surface for platform drawing before allocating either bitmap.
    preview_budget(width, height, retained.saturating_add(rgba_len))?;
    Ok((
        [width, height],
        usize::try_from(rgba_len).map_err(|_| "文字贴图像素超出内存预算。")?,
    ))
}

#[cfg(test)]
mod tests {
    use super::{bitmap_size, prepare_text, MAX_TEXT_LINES, MAX_TEXT_UNITS};

    #[test]
    fn trims_and_normalizes_plain_unicode_without_interpreting_markup() {
        let text = "\r\n 山海 e\u{301} 😀\r\nالعَرَبِيَّة\r<em>https://example.test/</em> \n";
        assert_eq!(
            prepare_text(text).unwrap(),
            "山海 e\u{301} 😀\nالعَرَبِيَّة\n<em>https://example.test/</em>"
        );
        assert!(prepare_text("\r\n\t\u{2003}").is_err());
        assert!(prepare_text("begin\0end").is_err());
    }

    #[test]
    fn checks_utf16_units_and_lines_before_rasterization() {
        let emoji = "😀".repeat(MAX_TEXT_UNITS / 2);
        assert!(prepare_text(&emoji).is_ok());
        assert!(prepare_text(&format!("{emoji}!")).is_err());
        let lines = ["字"; MAX_TEXT_LINES].join("\r\n");
        assert!(prepare_text(&lines).is_ok());
        assert!(prepare_text(&format!("{lines}\r\n字")).is_err());
    }

    #[test]
    fn rounds_layout_with_padding_and_rejects_bad_metrics_or_budget() {
        assert_eq!(bitmap_size(16.1, 19.0, 0).unwrap(), ([41, 43], 7_052));
        for content in [(f64::NAN, 19.0), (1.0, 0.0), (641.0, 1.0), (1.0, 1_537.0)] {
            assert!(bitmap_size(content.0, content.1, 0).is_err());
        }
        assert!(bitmap_size(1.0, 1.0, u64::MAX).is_err());
    }
}
