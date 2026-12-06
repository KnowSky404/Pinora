use std::ptr::null;

use windows::{
    core::{w, Result as WindowsResult},
    Win32::{
        Foundation::{E_FAIL, RPC_E_CHANGED_MODE},
        Globalization::{GetStringTypeW, C2_LEFTTORIGHT, C2_RIGHTTOLEFT, CT_CTYPE2},
        Graphics::{
            Direct2D::{
                Common::{D2D1_ALPHA_MODE_PREMULTIPLIED, D2D1_COLOR_F, D2D1_PIXEL_FORMAT},
                D2D1CreateFactory, ID2D1Factory, D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT,
                D2D1_FACTORY_TYPE_SINGLE_THREADED, D2D1_FEATURE_LEVEL_DEFAULT,
                D2D1_RENDER_TARGET_PROPERTIES, D2D1_RENDER_TARGET_TYPE_SOFTWARE,
                D2D1_RENDER_TARGET_USAGE_NONE, D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE,
            },
            DirectWrite::{
                DWriteCreateFactory, IDWriteFactory3, IDWriteTextFormat, IDWriteTextLayout,
                DWRITE_FACTORY_TYPE_ISOLATED, DWRITE_FONT_STRETCH_NORMAL, DWRITE_FONT_STYLE_NORMAL,
                DWRITE_FONT_WEIGHT_NORMAL, DWRITE_OVERHANG_METRICS, DWRITE_READING_DIRECTION,
                DWRITE_READING_DIRECTION_LEFT_TO_RIGHT, DWRITE_READING_DIRECTION_RIGHT_TO_LEFT,
                DWRITE_TEXT_METRICS, DWRITE_WORD_WRAPPING_EMERGENCY_BREAK,
            },
            Dxgi::Common::DXGI_FORMAT_B8G8R8A8_UNORM,
            Imaging::{
                CLSID_WICImagingFactory, GUID_WICPixelFormat32bppPBGRA, IWICImagingFactory,
                WICBitmapCacheOnLoad,
            },
        },
        System::Com::{
            CoCreateInstance, CoInitializeEx, CoUninitialize, CLSCTX_INPROC_SERVER,
            COINIT_MULTITHREADED,
        },
    },
};
use windows_numerics::Vector2;

use super::{bitmap_size, TextBitmap, FONT_SIZE, MAX_CONTENT_HEIGHT, MAX_CONTENT_WIDTH, PADDING};

pub(super) fn rasterize(text: &str, retained: u64) -> Result<TextBitmap, String> {
    // This worker may already use COM. Only balance initialization performed by this call.
    let apartment = unsafe { CoInitializeEx(None, COINIT_MULTITHREADED) };
    if apartment != RPC_E_CHANGED_MODE {
        apartment
            .ok()
            .map_err(|_| "无法初始化 Windows 文字贴图。")?;
    }
    scopeguard::defer! {
        if apartment.is_ok() {
            unsafe { CoUninitialize() };
        }
    }

    let (factory, format) = text_format().map_err(|_| "无法加载 Windows 本机字体。")?;
    let padding = f64::from(PADDING);
    let mut content_width = 0.0_f64;
    let mut content_height = 0.0;
    let mut paragraphs = Vec::new();
    for paragraph in text.split('\n') {
        let (layout, extent) =
            measure_paragraph(&factory, &format, paragraph).map_err(|_| "无法排版剪贴板文字。")?;
        paragraphs.push((
            layout,
            Vector2 {
                X: (padding - extent.left) as f32,
                Y: (padding + content_height - extent.top) as f32,
            },
        ));
        content_width = content_width.max(extent.width);
        content_height += extent.height;
    }

    let (size, len) = bitmap_size(content_width, content_height, retained)?;
    let mut rgba = Vec::new();
    rgba.try_reserve_exact(len)
        .map_err(|_| "无法分配文字贴图像素。")?;
    rgba.resize(len, 0);
    draw_pixels(&paragraphs, size, &mut rgba).map_err(|_| "无法绘制剪贴板文字。")?;
    // The opaque white backing makes premultiplied color identical to straight color.
    for pixel in rgba.chunks_exact_mut(4) {
        pixel.swap(0, 2);
    }
    Ok(TextBitmap { size, rgba })
}

fn text_format() -> WindowsResult<(IDWriteFactory3, IDWriteTextFormat)> {
    // The isolated factory and local-only collection avoid sharing any font download queue.
    // No font download or user-supplied font loader is started here.
    unsafe {
        let factory: IDWriteFactory3 = DWriteCreateFactory(DWRITE_FACTORY_TYPE_ISOLATED)?;
        let mut fonts = None;
        factory.GetSystemFontCollection(false, &mut fonts, false)?;
        let fonts = fonts.ok_or_else(|| windows::core::Error::from_hresult(E_FAIL))?;
        let format = factory.CreateTextFormat(
            w!("Segoe UI"),
            &fonts,
            DWRITE_FONT_WEIGHT_NORMAL,
            DWRITE_FONT_STYLE_NORMAL,
            DWRITE_FONT_STRETCH_NORMAL,
            FONT_SIZE as f32,
            w!(""),
        )?;
        format.SetWordWrapping(DWRITE_WORD_WRAPPING_EMERGENCY_BREAK)?;
        Ok((factory, format))
    }
}

struct Extent {
    left: f64,
    top: f64,
    width: f64,
    height: f64,
}

fn measure_paragraph(
    factory: &IDWriteFactory3,
    format: &IDWriteTextFormat,
    paragraph: &str,
) -> WindowsResult<(IDWriteTextLayout, Extent)> {
    // A space guarantees a native line height even on a blank line.
    let blank = paragraph.trim().is_empty();
    let utf16: Vec<u16> = if paragraph.is_empty() { " " } else { paragraph }
        .encode_utf16()
        .collect();
    let direction = reading_direction(&utf16)?;
    // DirectWrite owns the bounded text/layout after creation. Metric buffers are local values.
    unsafe {
        let layout = factory.CreateTextLayout(
            &utf16,
            format,
            MAX_CONTENT_WIDTH as f32,
            MAX_CONTENT_HEIGHT as f32,
        )?;
        layout.SetReadingDirection(direction)?;
        let mut metrics = DWRITE_TEXT_METRICS::default();
        layout.GetMetrics(&mut metrics)?;
        let mut left = f64::from(metrics.left);
        let mut top = f64::from(metrics.top);
        let mut right = left + f64::from(metrics.width);
        let mut bottom = top + f64::from(metrics.height);
        if !blank {
            // Overhangs are relative to layout edges and include ink beyond the text box.
            let ink = layout.GetOverhangMetrics()?;
            // A format-only line can report zero on every edge because it has no visible ink.
            if ink != DWRITE_OVERHANG_METRICS::default() {
                left = left.min(f64::from(-ink.left));
                top = top.min(f64::from(-ink.top));
                right = right.max(f64::from(metrics.layoutWidth) + f64::from(ink.right));
                bottom = bottom.max(f64::from(metrics.layoutHeight) + f64::from(ink.bottom));
            }
        }
        let extent = Extent {
            left,
            top,
            width: right - left,
            height: bottom - top,
        };
        Ok((layout, extent))
    }
}

fn reading_direction(text: &[u16]) -> WindowsResult<DWRITE_READING_DIRECTION> {
    let mut classes = vec![0_u16; text.len()];
    // CTYPE2 emits one classification for every input UTF-16 unit.
    unsafe { GetStringTypeW(CT_CTYPE2, text, classes.as_mut_ptr())? };
    for class in classes {
        match u32::from(class) {
            C2_LEFTTORIGHT => return Ok(DWRITE_READING_DIRECTION_LEFT_TO_RIGHT),
            C2_RIGHTTOLEFT => return Ok(DWRITE_READING_DIRECTION_RIGHT_TO_LEFT),
            _ => {}
        }
    }
    Ok(DWRITE_READING_DIRECTION_LEFT_TO_RIGHT)
}

fn draw_pixels(
    paragraphs: &[(IDWriteTextLayout, Vector2)],
    [width, height]: [u32; 2],
    pixels: &mut [u8],
) -> WindowsResult<()> {
    // The caller validated both surface sizes and owns the complete BGRA readback slice.
    // The software target is an in-memory WIC bitmap, independent of any window or display.
    unsafe {
        let wic: IWICImagingFactory =
            CoCreateInstance(&CLSID_WICImagingFactory, None, CLSCTX_INPROC_SERVER)?;
        let bitmap = wic.CreateBitmap(
            width,
            height,
            &GUID_WICPixelFormat32bppPBGRA,
            WICBitmapCacheOnLoad,
        )?;
        let factory: ID2D1Factory = D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, None)?;
        let properties = D2D1_RENDER_TARGET_PROPERTIES {
            r#type: D2D1_RENDER_TARGET_TYPE_SOFTWARE,
            pixelFormat: D2D1_PIXEL_FORMAT {
                format: DXGI_FORMAT_B8G8R8A8_UNORM,
                alphaMode: D2D1_ALPHA_MODE_PREMULTIPLIED,
            },
            dpiX: 96.0,
            dpiY: 96.0,
            usage: D2D1_RENDER_TARGET_USAGE_NONE,
            minLevel: D2D1_FEATURE_LEVEL_DEFAULT,
        };
        let target = factory.CreateWicBitmapRenderTarget(&bitmap, &properties)?;
        let ink = D2D1_COLOR_F {
            r: 0.12,
            g: 0.12,
            b: 0.12,
            a: 1.0,
        };
        let paper = D2D1_COLOR_F {
            r: 1.0,
            g: 1.0,
            b: 1.0,
            a: 1.0,
        };
        let brush = target.CreateSolidColorBrush(&ink, None)?;
        target.BeginDraw();
        target.SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        target.Clear(Some(&paper));
        for (layout, origin) in paragraphs {
            target.DrawTextLayout(
                *origin,
                layout,
                &brush,
                D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT,
            );
        }
        target.EndDraw(None, None)?;
        bitmap.CopyPixels(null(), width * 4, pixels)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn renders_bounded_opaque_unicode_text_and_preserves_blank_lines() {
        let content = "Pinora e\u{301} 😀 中文";
        let line = rasterize(content, 0).unwrap();
        let paragraphs = rasterize(&format!("{content}\n\n⁕ العربية"), 0).unwrap();
        assert!(paragraphs.size[1] > line.size[1] + FONT_SIZE as u32 * 2);
        assert_eq!(
            paragraphs.rgba.len(),
            (paragraphs.size[0] * paragraphs.size[1] * 4) as usize
        );
        assert!(paragraphs.rgba.chunks_exact(4).all(|pixel| pixel[3] == 255));
        assert!(paragraphs.rgba.chunks_exact(4).any(|pixel| pixel[0] < 96));
        assert_eq!(&paragraphs.rgba[..4], &[255; 4]);
        assert!(rasterize(&"x\n".repeat(100), 0).is_err());
        assert!(rasterize(content, u64::MAX).is_err());
    }

    #[test]
    fn zero_width_space_line_keeps_the_surrounding_text_card_compact() {
        let card = rasterize("First\n\u{200b}\nLast", 0).unwrap();
        assert!(card.size.into_iter().all(|dimension| dimension < 128));
    }

    #[test]
    fn uses_each_paragraphs_first_strong_direction() {
        let direction =
            |text: &str| reading_direction(&text.encode_utf16().collect::<Vec<_>>()).unwrap();
        assert_eq!(
            direction("(42) العربية"),
            DWRITE_READING_DIRECTION_RIGHT_TO_LEFT
        );
        assert_eq!(
            direction("(42) English العربية"),
            DWRITE_READING_DIRECTION_LEFT_TO_RIGHT
        );
    }
}
