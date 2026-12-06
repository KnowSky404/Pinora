use std::io::Cursor;

use objc2::{rc::autoreleasepool, runtime::ProtocolObject};
use objc2_app_kit::{NSPasteboard, NSPasteboardItem, NSPasteboardTypeTIFF, NSPasteboardWriting};
use objc2_foundation::{ns_string, NSArray, NSData};
use pinora_core::{capture::validate_image_size, composition::MAX_SESSION_BYTES};
use tiff::{
    encoder::{colortype::RGB8, TiffEncoder},
    tags::ExtraSamples,
};

// The uncompressed writer uses strips of about 1 MB. This also leaves room for
// the header, directory and strip offsets at the existing 64 MP limit.
const TIFF_METADATA_BYTES: usize = 4096;
const CLIPBOARD_WORKSPACE: u64 = 8 * 1024 * 1024;
const BUDGET_ERROR: &str = "复制 GIF 超出当前会话内存预算。";
const TIFF_ERROR: &str = "无法生成 GIF 的静态剪贴板预览。";

fn preview_capacity(
    gif_bytes: usize,
    rgba_bytes: usize,
    width: u32,
    height: u32,
    retained: u64,
) -> Result<usize, String> {
    validate_image_size(width, height)?;
    if gif_bytes == 0 || rgba_bytes as u64 != u64::from(width) * u64::from(height) * 4 {
        return Err("GIF 剪贴板数据无效。".into());
    }
    let capacity = rgba_bytes + TIFF_METADATA_BYTES;
    // Charge the local RGBA and TIFF plus possible copies in NSData, the
    // pasteboard item, and pasteboard publication. The source GIF is retained.
    let representations = (gif_bytes as u64).saturating_add(capacity as u64);
    let required = retained
        .saturating_add(rgba_bytes as u64)
        .saturating_add(capacity as u64)
        .saturating_add(representations.saturating_mul(3))
        .saturating_add(CLIPBOARD_WORKSPACE);
    if required > MAX_SESSION_BYTES {
        return Err(BUDGET_ERROR.into());
    }
    Ok(capacity)
}

fn encode_preview(
    rgba: &[u8],
    width: u32,
    height: u32,
    capacity: usize,
) -> Result<Vec<u8>, String> {
    let mut bytes = Vec::new();
    bytes
        .try_reserve_exact(capacity)
        .map_err(|_| BUDGET_ERROR)?;
    bytes.resize(capacity, 0);
    let mut stream = Cursor::new(bytes.as_mut_slice());
    let mut encoder = TiffEncoder::new(&mut stream).map_err(|_| TIFF_ERROR)?;
    let mut image = encoder
        .new_image::<RGB8>(width, height)
        .map_err(|_| TIFF_ERROR)?;
    image
        .extra_samples(&[ExtraSamples::UnassociatedAlpha])
        .map_err(|_| TIFF_ERROR)?;
    image.write_data(rgba).map_err(|_| TIFF_ERROR)?;
    let written = stream.position() as usize;
    bytes.truncate(written);
    Ok(bytes)
}

pub(super) fn write_animation(
    gif: &[u8],
    rgba: &[u8],
    width: u32,
    height: u32,
    retained: u64,
) -> Result<(), String> {
    let capacity = preview_capacity(gif.len(), rgba.len(), width, height, retained)?;
    let tiff = encode_preview(rgba, width, height, capacity)?;
    autoreleasepool(|_| {
        let item = NSPasteboardItem::new();
        let gif_data = NSData::with_bytes(gif);
        let preview_data = NSData::with_bytes(&tiff);
        drop(tiff);
        // SAFETY: AppKit supplies this process-lifetime pasteboard type string.
        let tiff_type = unsafe { NSPasteboardTypeTIFF };
        if !item.setData_forType(&gif_data, ns_string!("com.compuserve.gif"))
            || !item.setData_forType(&preview_data, tiff_type)
        {
            return Err("无法准备 GIF 剪贴板数据。".into());
        }
        let item = ProtocolObject::<dyn NSPasteboardWriting>::from_ref(&*item);
        let items = NSArray::from_slice(&[item]);
        let board = NSPasteboard::generalPasteboard();
        board.clearContents();
        if !board.writeObjects(&items) {
            return Err("无法写入 GIF 剪贴板数据。".into());
        }
        Ok(())
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use tiff::{
        decoder::{Decoder, DecodingResult},
        tags::Tag,
    };

    #[test]
    fn tiff_preview_preserves_rgba_and_declares_unassociated_alpha() {
        let pixels = [42, 6, 12, 255, 3, 80, 9, 0, 32, 16, 8, 128, 8, 1, 16, 255];
        let capacity = preview_capacity(32, pixels.len(), 2, 2, 0).unwrap();
        let bytes = encode_preview(&pixels, 2, 2, capacity).unwrap();
        assert!(bytes.len() < capacity);
        let mut decoder = Decoder::new(Cursor::new(bytes)).unwrap();
        assert_eq!(decoder.dimensions().unwrap(), (2, 2));
        assert_eq!(
            decoder.get_tag_u16_vec(Tag::ExtraSamples).unwrap(),
            [ExtraSamples::UnassociatedAlpha.to_u16()]
        );
        let DecodingResult::U8(data) = decoder.read_image().unwrap() else {
            panic!("expected 8-bit RGBA preview");
        };
        assert_eq!(data, pixels);
    }

    #[test]
    fn clipboard_budget_includes_tiff_raster_and_native_copies() {
        let gif_size = 48;
        let rgba_size = 24;
        let tiff_capacity = rgba_size + TIFF_METADATA_BYTES;
        let needed = CLIPBOARD_WORKSPACE + (rgba_size + tiff_capacity * 4 + gif_size * 3) as u64;
        let remaining = MAX_SESSION_BYTES - needed;
        assert_eq!(
            preview_capacity(gif_size, rgba_size, 3, 2, remaining).unwrap(),
            tiff_capacity
        );
        assert!(preview_capacity(gif_size, rgba_size, 3, 2, remaining + 1).is_err());
        assert!(preview_capacity(gif_size, rgba_size - 1, 3, 2, 0).is_err());
        assert!(preview_capacity(0, rgba_size, 3, 2, 0).is_err());
        assert!(preview_capacity(gif_size, 0, 0, 2, 0).is_err());
    }
}
