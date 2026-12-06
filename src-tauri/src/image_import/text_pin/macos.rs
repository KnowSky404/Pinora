use std::{ptr, ptr::NonNull};

use objc2_core_foundation::{
    CFArray, CFAttributedString, CFDictionary, CFRange, CFRetained, CFString, CFType,
    CGAffineTransform, CGPoint, CGRect, CGSize,
};
use objc2_core_graphics::{
    kCGColorSpaceSRGB, CGBitmapContextCreate, CGColor, CGColorSpace, CGContext, CGImageAlphaInfo,
    CGImageByteOrderInfo, CGPath,
};
use objc2_core_text::{
    kCTFontAttributeName, kCTForegroundColorAttributeName, CTFont, CTFontUIFontType, CTFrame,
    CTFramesetter, CTLine,
};

use super::{bitmap_size, TextBitmap, FONT_SIZE, MAX_CONTENT_HEIGHT, MAX_CONTENT_WIDTH, PADDING};

const TEXT_OVERFLOW: &str = "剪贴板文字无法完整放入贴图，请复制更短的内容。";

fn fitted_frame(
    framesetter: &CTFramesetter,
    range: CFRange,
    size: [u32; 2],
) -> Option<CFRetained<CTFrame>> {
    let padding = f64::from(PADDING);
    let bounds = CGRect::new(
        CGPoint::new(padding, padding),
        CGSize::new(
            f64::from(size[0] - 2 * PADDING),
            f64::from(size[1] - 2 * PADDING),
        ),
    );
    // There is no path transform or extra frame dictionary. The range is in UTF-16.
    let frame = unsafe {
        let path = CGPath::with_rect(bounds, ptr::null());
        framesetter.frame(range, &path, None)
    };
    let drawn = unsafe { frame.visible_string_range() };
    (drawn == range).then_some(frame)
}

fn validate_ink_bounds(frame: &CTFrame, size: [u32; 2]) -> Result<(), String> {
    // CTFrameGetLines guarantees that every element of the retained array is a CTLine.
    let lines: CFRetained<CFArray<CTLine>> = unsafe { CFRetained::cast_unchecked(frame.lines()) };
    if lines.is_empty() {
        return Err(TEXT_OVERFLOW.into());
    }
    let mut origins = vec![CGPoint::ZERO; lines.len()];
    // The zero-length range copies exactly as many origins as there are lines.
    unsafe {
        frame.line_origins(
            CFRange::new(0, 0),
            NonNull::new(origins.as_mut_ptr()).expect("nonempty line origins"),
        );
    }
    let padding = f64::from(PADDING);
    for (line, origin) in lines.iter().zip(origins) {
        let ink = unsafe { line.image_bounds(None) };
        if ink.size.width <= 0.0 || ink.size.height <= 0.0 {
            continue;
        }
        let x = padding + origin.x + ink.origin.x;
        let y = padding + origin.y + ink.origin.y;
        if !(0.0..=f64::from(size[0])).contains(&x)
            || !(0.0..=f64::from(size[1])).contains(&y)
            || !(0.0..=f64::from(size[0])).contains(&(x + ink.size.width))
            || !(0.0..=f64::from(size[1])).contains(&(y + ink.size.height))
        {
            return Err(TEXT_OVERFLOW.into());
        }
    }
    Ok(())
}

pub(super) fn rasterize(text: &str, retained: u64) -> Result<TextBitmap, String> {
    let string = CFString::from_str(text);
    let range = CFRange::new(0, string.length());
    // The UI font supplies Font Manager fallbacks without loading app assets.
    let font =
        unsafe { CTFont::new_ui_font_for_language(CTFontUIFontType::System, FONT_SIZE, None) }
            .ok_or("无法加载系统文字字体。")?;
    let foreground = CGColor::new_generic_gray(32.0 / 255.0, 1.0);
    let attributes = unsafe {
        CFDictionary::<CFString, CFType>::from_slices(
            &[kCTFontAttributeName, kCTForegroundColorAttributeName],
            &[font.as_ref(), foreground.as_ref()],
        )
    };
    // The dictionary contains the CTFont and CGColor required by the two keys.
    let attributed =
        unsafe { CFAttributedString::new(None, Some(&string), Some(attributes.as_opaque())) }
            .ok_or("无法准备剪贴板文字。")?;
    let framesetter = unsafe { CTFramesetter::with_attributed_string(&attributed) };
    let mut fitted = CFRange::new(0, 0);
    let measured = unsafe {
        framesetter.suggest_frame_size_with_constraints(
            range,
            None,
            CGSize::new(f64::from(MAX_CONTENT_WIDTH), f64::from(MAX_CONTENT_HEIGHT)),
            &mut fitted,
        )
    };
    if fitted != range {
        return Err(TEXT_OVERFLOW.into());
    }
    let (mut size, mut len) = bitmap_size(measured.width, measured.height, retained)?;
    let frame = if let Some(frame) = fitted_frame(&framesetter, range, size) {
        frame
    } else {
        // Compacting to the measured line widths can change a line break, so retry
        // once with exactly the width used to measure the paragraph.
        (size, len) = bitmap_size(f64::from(MAX_CONTENT_WIDTH), measured.height, retained)?;
        fitted_frame(&framesetter, range, size).ok_or(TEXT_OVERFLOW)?
    };
    validate_ink_bounds(&frame, size)?;

    let [width, height] = size.map(|length| length as usize);
    let color_space = CGColorSpace::with_name(Some(unsafe { kCGColorSpaceSRGB }))
        .ok_or("无法创建文字贴图的颜色空间。")?;
    let mut rgba = Vec::new();
    rgba.try_reserve_exact(len)
        .map_err(|_| "无法分配文字贴图像素。")?;
    rgba.resize(len, 0);
    {
        // The Vec stays allocated and untouched for the lifetime of the context.
        let context = unsafe {
            CGBitmapContextCreate(
                rgba.as_mut_ptr().cast(),
                width,
                height,
                8,
                width * 4,
                Some(&color_space),
                CGImageAlphaInfo::PremultipliedLast.0 | CGImageByteOrderInfo::Order32Big.0,
            )
        }
        .ok_or("无法创建文字贴图的绘制表面。")?;
        CGContext::set_rgb_fill_color(Some(&context), 1.0, 1.0, 1.0, 1.0);
        CGContext::fill_rect(
            Some(&context),
            CGRect::new(
                CGPoint::ZERO,
                CGSize::new(f64::from(size[0]), f64::from(size[1])),
            ),
        );
        CGContext::set_text_matrix(
            Some(&context),
            CGAffineTransform {
                a: 1.0,
                b: 0.0,
                c: 0.0,
                d: 1.0,
                tx: 0.0,
                ty: 0.0,
            },
        );
        // Drawing over opaque white leaves every pixel opaque, so premultiplied
        // RGBA bytes can be used directly as straight RGBA by the PNG encoder.
        unsafe { frame.draw(&context) };
    }
    Ok(TextBitmap { size, rgba })
}

#[cfg(test)]
mod tests {
    use super::{rasterize, PADDING};

    #[test]
    fn renders_opaque_color_emoji_alongside_unicode_text() {
        let output = rasterize("山海 e\u{301} 😀\nالعَرَبِيَّة 123", 0).unwrap();
        assert_eq!(
            output.rgba.len(),
            (output.size[0] * output.size[1] * 4) as usize
        );
        assert_eq!(&output.rgba[..4], &[255; 4]);
        assert!(output.rgba.chunks_exact(4).all(|pixel| pixel[3] == 255));
        assert!(output
            .rgba
            .chunks_exact(4)
            .any(|pixel| pixel[0].abs_diff(pixel[2]) > 16));
    }

    #[test]
    fn retains_line_order_and_rejects_layout_truncation() {
        let output = rasterize("X\nXXXXXXXXXXXXXXXX", 0).unwrap();
        let [width, height] = output.size.map(|length| length as usize);
        let bands = [
            &output.rgba[..width * (height / 2) * 4],
            &output.rgba[width * (height / 2) * 4..],
        ];
        let ink = bands.map(|band| band.chunks_exact(4).filter(|pixel| pixel[0] < 128).count());
        assert!(ink[0] > 0 && ink[1] > ink[0] * 4);

        let wrapped = rasterize(&"normal wrapping words ".repeat(10), 0).unwrap();
        let one_line = rasterize("normal wrapping words", 0).unwrap();
        assert!(wrapped.size[1] > one_line.size[1] + PADDING);
        assert!(rasterize(&["overlong"; 128].join("\n"), 0).is_err());
    }
}
