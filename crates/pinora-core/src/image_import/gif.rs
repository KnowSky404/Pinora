use std::num::NonZeroU64;

use ::gif::{ColorOutput, DecodeOptions, DecodingError, MemoryLimit};

use crate::capture::validate_image_size;

use super::{DECODER_OVERHEAD, IMPORT_MEMORY_ERROR};

const INVALID_GIF: &str = "GIF 文件头、首帧或调色板无效。";

pub(super) struct FirstFrame {
    pub(super) width: u32,
    pub(super) height: u32,
    pub(super) rgba: Vec<u8>,
}

pub(super) fn decode_first(bytes: &[u8], available: u64) -> Result<FirstFrame, &'static str> {
    let header = bytes.first_chunk::<13>().ok_or(INVALID_GIF)?;
    if !matches!(&header[..6], b"GIF87a" | b"GIF89a") {
        return Err(INVALID_GIF);
    }
    let width = u32::from(u16::from_le_bytes([header[6], header[7]]));
    let height = u32::from(u16::from_le_bytes([header[8], header[9]]));
    validate_image_size(width, height)?;
    let canvas_bytes = u64::from(width) * u64::from(height) * 4;
    let source_bytes = bytes.len() as u64;

    // The decoder can retain ICC and XMP extension data before reaching the frame.
    // Include the original bytes and old/new buffers when an extension grows.
    let input_budget = source_bytes
        .saturating_mul(4)
        .saturating_add(DECODER_OVERHEAD);
    let max_index_bytes = available
        .checked_sub(input_budget)
        .and_then(|remaining| remaining.checked_sub(canvas_bytes))
        .and_then(NonZeroU64::new)
        .ok_or(IMPORT_MEMORY_ERROR)?;

    let mut options = DecodeOptions::new();
    options.set_color_output(ColorOutput::Indexed);
    // This limit also applies to extensions. Input accounting already reserves their memory.
    let decoder_limit =
        NonZeroU64::new(source_bytes.max(max_index_bytes.get())).ok_or(IMPORT_MEMORY_ERROR)?;
    options.set_memory_limit(MemoryLimit::Bytes(decoder_limit));
    options.check_frame_consistency(true);
    let mut decoder = options.read_info(bytes).map_err(decode_error)?;
    let frame = decoder
        .next_frame_info()
        .map_err(decode_error)?
        .ok_or(INVALID_GIF)?;
    let (left, top, frame_width, frame_height) = (frame.left, frame.top, frame.width, frame.height);
    let transparent = frame.transparent;
    let frame_bytes = u64::from(frame_width) * u64::from(frame_height);
    if frame_bytes == 0 {
        return Err(INVALID_GIF);
    }
    if frame_bytes > max_index_bytes.get() {
        return Err(IMPORT_MEMORY_ERROR);
    }

    let mut indices = zeroed_buffer(frame_bytes)?;
    decoder
        .read_into_buffer(&mut indices)
        .map_err(decode_error)?;
    // Keep the decoder's LZW compatibility mode for row-by-row interlaced reads.
    // Require the first image's block terminator and exactly the declared pixels.
    if decoder.fill_buffer(&mut [0]).map_err(decode_error)? {
        return Err(INVALID_GIF);
    }
    let colors = decoder.palette().map_err(decode_error)?.as_chunks::<3>().0;
    if transparent.is_some_and(|index| usize::from(index) >= colors.len()) {
        return Err(INVALID_GIF);
    }

    let mut rgba = zeroed_buffer(canvas_bytes)?;
    if transparent.is_none() && frame_bytes * 4 < canvas_bytes {
        // A frame-local palette never supplies the logical screen's background color.
        let background = decoder
            .bg_color()
            .zip(decoder.global_palette())
            .and_then(|(index, palette)| palette.as_chunks::<3>().0.get(index).copied());
        if let Some([red, green, blue]) = background {
            for pixel in rgba.as_chunks_mut::<4>().0 {
                *pixel = [red, green, blue, 255];
            }
        }
    }

    let canvas_stride = width as usize * 4;
    let frame_width = usize::from(frame_width);
    let start = usize::from(left) * 4;
    let end = start + frame_width * 4;
    let rows = rgba.chunks_exact_mut(canvas_stride).skip(usize::from(top));
    for (source, row) in indices.chunks_exact(frame_width).zip(rows) {
        for (&index, pixel) in source.iter().zip(row[start..end].as_chunks_mut::<4>().0) {
            let &[red, green, blue] = colors.get(usize::from(index)).ok_or(INVALID_GIF)?;
            if Some(index) != transparent {
                *pixel = [red, green, blue, 255];
            }
        }
    }
    Ok(FirstFrame {
        width,
        height,
        rgba,
    })
}

fn zeroed_buffer(bytes: u64) -> Result<Vec<u8>, &'static str> {
    let len = usize::try_from(bytes).map_err(|_| IMPORT_MEMORY_ERROR)?;
    let mut buffer = Vec::new();
    buffer
        .try_reserve_exact(len)
        .map_err(|_| IMPORT_MEMORY_ERROR)?;
    buffer.resize(len, 0);
    Ok(buffer)
}

fn decode_error(error: DecodingError) -> &'static str {
    match error {
        DecodingError::MemoryLimit | DecodingError::OutOfMemory => IMPORT_MEMORY_ERROR,
        _ => INVALID_GIF,
    }
}

#[cfg(test)]
mod tests {
    use std::borrow::Cow;

    use ::gif::{Encoder, Frame};

    use super::*;
    use crate::composition::MAX_SESSION_BYTES;

    fn encode(width: u16, height: u16, palette: &[u8], frame: Frame<'_>) -> Vec<u8> {
        let mut bytes = Vec::new();
        let mut encoder = Encoder::new(&mut bytes, width, height, palette).unwrap();
        encoder.write_frame(&frame).unwrap();
        encoder.into_inner().unwrap();
        bytes
    }

    #[test]
    fn paints_local_colors_over_the_global_background() {
        let mut bytes = encode(
            3,
            1,
            &[10, 20, 30, 70, 80, 90],
            Frame {
                left: 1,
                width: 1,
                height: 1,
                palette: Some(vec![1, 2, 3, 4, 5, 6]),
                buffer: Cow::Borrowed(&[0]),
                ..Frame::default()
            },
        );
        bytes[11] = 1;
        let frame = decode_first(&bytes, MAX_SESSION_BYTES).unwrap();
        assert_eq!([frame.width, frame.height], [3, 1]);
        assert_eq!(frame.rgba, [70, 80, 90, 255, 1, 2, 3, 255, 70, 80, 90, 255]);

        bytes[11] = 2;
        let frame = decode_first(&bytes, MAX_SESSION_BYTES).unwrap();
        assert_eq!(frame.rgba, [0, 0, 0, 0, 1, 2, 3, 255, 0, 0, 0, 0]);
    }

    #[test]
    fn puts_interlaced_rows_in_display_order() {
        let bytes = encode(
            1,
            5,
            &[10, 11, 12, 20, 21, 22, 30, 31, 32, 40, 41, 42],
            Frame {
                width: 1,
                height: 5,
                interlaced: true,
                // Rows are stored in the order 0, 4, 2, 1, 3.
                buffer: Cow::Borrowed(&[0, 0, 2, 1, 3]),
                ..Frame::default()
            },
        );
        let frame = decode_first(&bytes, MAX_SESSION_BYTES).unwrap();
        assert_eq!(
            frame.rgba,
            [10, 11, 12, 255, 20, 21, 22, 255, 30, 31, 32, 255, 40, 41, 42, 255, 10, 11, 12, 255],
        );
    }

    #[test]
    fn accepts_a_giflib_encoded_interlaced_frame() {
        let bytes = b"GIF89a\x0a\0\x0b\0\xf2\x05\0\x02\x09\xc8\x0b\xb6\x26\xdd\x35\x0d\
                      \x1f\x27\x43\x5d\x54\x3e\x1e\xb4\xc3\x66\x5e\xf4\xc8\xdb\x46\
                      \x21\xf9\x04\x08\x03\0\0\0\x2c\x02\0\x01\0\x05\0\x08\0\x40\
                      \x03\x14\x08\x52\x27\x64\x61\x18\x77\xc2\x03\xa3\0\x46\xeb\
                      \x0b\x91\x81\x65\x4a\x91\0\0\x3b";
        let frame = decode_first(bytes, MAX_SESSION_BYTES).unwrap();
        assert_eq!([frame.width, frame.height], [10, 11]);
        let pixel = |x: usize, y: usize| {
            let start = 4 * (10 * y + x);
            &frame.rgba[start..start + 4]
        };
        assert_eq!(pixel(0, 0), &[30, 180, 195, 255]);
        assert_eq!(pixel(3, 1), &[221, 53, 13, 255]);
        assert_eq!(pixel(3, 2), &[200, 219, 70, 255]);
    }

    #[test]
    fn requires_the_first_frame_terminator_but_does_not_read_the_trailer() {
        let bytes = encode(
            1,
            1,
            &[1, 2, 3, 4, 5, 6],
            Frame {
                width: 1,
                height: 1,
                buffer: Cow::Borrowed(&[1]),
                ..Frame::default()
            },
        );
        assert!(bytes.ends_with(&[0, 0x3b]));
        let first_end = bytes.len() - 1;
        let frame = decode_first(&bytes[..first_end], MAX_SESSION_BYTES).unwrap();
        assert_eq!(frame.rgba, [4, 5, 6, 255]);
        assert_eq!(
            decode_first(&bytes[..first_end - 1], MAX_SESSION_BYTES).err(),
            Some(INVALID_GIF),
        );
    }
}
