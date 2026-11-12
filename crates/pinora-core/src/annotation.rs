//! Validate full-resolution annotation output before replacing the current preview.
use crate::{capture::CapturedImage, output::decode_preview_reserved};

pub trait AnnotationEngine {
    fn render(&self, original: &CapturedImage) -> Result<CapturedImage, String>;
    fn undo(&mut self) -> bool;
    fn redo(&mut self) -> bool;
}

pub fn validated_png(
    original: &CapturedImage,
    png: Vec<u8>,
    retained_bytes: u64,
) -> Result<CapturedImage, String> {
    if !png.starts_with(b"\x89PNG\r\n\x1a\n") {
        return Err("标注结果必须为无损 PNG。".into());
    }
    decode_preview_reserved(
        &png,
        png.capacity(),
        original.width,
        original.height,
        false,
        retained_bytes,
    )?;
    Ok(CapturedImage {
        source: original.source,
        width: original.width,
        height: original.height,
        png,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{
        capture::CaptureSource, composition::MAX_SESSION_BYTES, output::encode_preview_png,
    };

    fn image(width: u32, height: u32, rgba: &[u8]) -> CapturedImage {
        CapturedImage {
            source: CaptureSource::Region,
            width,
            height,
            png: encode_preview_png(rgba, width, height, 0).unwrap(),
        }
    }

    #[test]
    fn keeps_full_resolution_pixels_and_source() {
        let original = image(2, 1, &[1, 2, 3, 255, 4, 5, 6, 255]);
        let edited = image(2, 1, &[1, 2, 3, 255, 200, 20, 30, 255]);
        let expected = edited.png.clone();
        let result = validated_png(&original, edited.png, 0).unwrap();
        assert_eq!((result.width, result.height), (2, 1));
        assert!(matches!(result.source, CaptureSource::Region));
        assert_eq!(result.png, expected);
        let (rgba, _) =
            decode_preview_reserved(&result.png, result.png.capacity(), 2, 1, false, 0).unwrap();
        assert_eq!(rgba, [1, 2, 3, 255, 200, 20, 30, 255]);
    }

    #[test]
    fn rejects_resized_corrupt_and_over_budget_edits_without_changing_original() {
        let original = image(2, 1, &[1, 2, 3, 255, 4, 5, 6, 255]);
        let bytes = original.png.clone();
        assert!(validated_png(&original, image(1, 1, &[1, 2, 3, 255]).png, 0).is_err());
        assert!(validated_png(&original, b"\x89PNG\r\n\x1a\ninvalid".to_vec(), 0).is_err());
        assert!(validated_png(&original, b"not a PNG".to_vec(), 0).is_err());
        assert!(validated_png(&original, bytes.clone(), MAX_SESSION_BYTES).is_err());
        assert_eq!(original.png, bytes);
    }
}
