use std::{mem::size_of, num::NonZeroU64, sync::Arc};

use ::gif::{
    ColorOutput, DecodeOptions, Decoder, DecodingError, DisposalMethod, MemoryLimit, Repeat,
};

use crate::{
    capture::{preview_budget, validate_image_size, BoundedBuffer, CapturedImage},
    composition::MAX_SESSION_BYTES,
    output::{encode, OutputFormat},
};

use super::{DECODER_OVERHEAD, IMPORT_MEMORY_ERROR};

const INVALID_GIF: &str = "GIF 文件头、首帧或调色板无效。";
const ANIMATION_FRAME_LIMIT: usize = 256;
const ANIMATION_PIXEL_LIMIT: u64 = 128_000_000;
const ANIMATION_BYTES_LIMIT: u64 = 32 * 1024 * 1024;
const FRAME_ALLOCATION: u64 = (size_of::<CapturedImage>() + 2 * size_of::<usize>()) as u64;

pub struct GifAnimation {
    pub first_delay_ms: u32,
    /// Repetitions after the first pass. `None` means repeat indefinitely.
    pub repeat: Option<u16>,
    /// Subsequent frames. The imported pin holds the first frame separately.
    pub frames: Vec<GifAnimationFrame>,
    /// Original bytes through the decoded GIF trailer.
    pub original_gif: Vec<u8>,
}

pub struct GifAnimationFrame {
    pub image: Arc<CapturedImage>,
    pub delay_ms: u32,
}

impl GifAnimation {
    pub fn retained_bytes(&self) -> u64 {
        let table_and_original = frame_table_bytes(self.frames.capacity())
            .saturating_add(self.original_gif.capacity() as u64);
        self.frames.iter().fold(table_and_original, |bytes, frame| {
            bytes.saturating_add(FRAME_ALLOCATION + frame.image.png.capacity() as u64)
        })
    }
}

fn frame_table_bytes(capacity: usize) -> u64 {
    (capacity as u64).saturating_mul(size_of::<GifAnimationFrame>() as u64)
}

pub(super) struct FirstFrame {
    pub(super) width: u32,
    pub(super) height: u32,
    pub(super) rgba: Vec<u8>,
}

pub(super) fn decode_first(bytes: &[u8], available: u64) -> Result<FirstFrame, &'static str> {
    let mut gif = open(bytes, available)?;
    let frame = next_frame(&mut gif.decoder)?.ok_or(INVALID_GIF)?;
    let canvas_bytes = u64::from(gif.width) * u64::from(gif.height) * 4;
    ensure_budget(available, gif.input_budget + canvas_bytes + frame.pixels())?;
    let mut rgba = zeroed_buffer(canvas_bytes)?;
    // A full opaque first frame overwrites every pixel of the initial canvas.
    if frame.pixels() * 4 < canvas_bytes {
        fill_canvas(&mut rgba, background_for(&gif.decoder, frame));
    }
    paint(&mut gif.decoder, frame, gif.width, &mut rgba)?;
    Ok(FirstFrame {
        width: gif.width,
        height: gif.height,
        rgba,
    })
}

struct GifInput<'a> {
    width: u32,
    height: u32,
    input_budget: u64,
    decoder: Decoder<&'a [u8]>,
}

fn open(bytes: &[u8], available: u64) -> Result<GifInput<'_>, &'static str> {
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
    let decoder = options.read_info(bytes).map_err(decode_error)?;
    Ok(GifInput {
        width,
        height,
        input_budget,
        decoder,
    })
}

#[derive(Clone, Copy)]
struct FrameInfo {
    left: u16,
    top: u16,
    width: u16,
    height: u16,
    transparent: Option<u8>,
    disposal: DisposalMethod,
    delay_ms: u32,
}

impl FrameInfo {
    fn pixels(self) -> u64 {
        u64::from(self.width) * u64::from(self.height)
    }

    fn rows(self, canvas: &mut [u8], canvas_width: u32) -> impl Iterator<Item = &mut [u8]> {
        let start = usize::from(self.left) * 4;
        let end = start + usize::from(self.width) * 4;
        canvas
            .chunks_exact_mut(canvas_width as usize * 4)
            .skip(usize::from(self.top))
            .take(usize::from(self.height))
            .map(move |row| &mut row[start..end])
    }
}

fn next_frame(decoder: &mut Decoder<&[u8]>) -> Result<Option<FrameInfo>, &'static str> {
    let Some(frame) = decoder.next_frame_info().map_err(decode_error)? else {
        return Ok(None);
    };
    if frame.width == 0 || frame.height == 0 {
        return Err(INVALID_GIF);
    }
    Ok(Some(FrameInfo {
        left: frame.left,
        top: frame.top,
        width: frame.width,
        height: frame.height,
        transparent: frame.transparent,
        disposal: frame.dispose,
        delay_ms: u32::from(frame.delay) * 10,
    }))
}

fn paint(
    decoder: &mut Decoder<&[u8]>,
    frame: FrameInfo,
    canvas_width: u32,
    rgba: &mut [u8],
) -> Result<(), &'static str> {
    let mut indices = zeroed_buffer(frame.pixels())?;
    decoder
        .read_into_buffer(&mut indices)
        .map_err(decode_error)?;
    // Keep the decoder's LZW compatibility mode for row-by-row interlaced reads.
    // Require the image's block terminator and exactly the declared pixels.
    if decoder.fill_buffer(&mut [0]).map_err(decode_error)? {
        return Err(INVALID_GIF);
    }
    let colors = decoder.palette().map_err(decode_error)?.as_chunks::<3>().0;
    if frame
        .transparent
        .is_some_and(|index| usize::from(index) >= colors.len())
    {
        return Err(INVALID_GIF);
    }
    let rows = frame.rows(rgba, canvas_width);
    for (source, row) in indices.chunks_exact(usize::from(frame.width)).zip(rows) {
        for (&index, pixel) in source.iter().zip(row.as_chunks_mut::<4>().0) {
            let &[red, green, blue] = colors.get(usize::from(index)).ok_or(INVALID_GIF)?;
            if Some(index) != frame.transparent {
                *pixel = [red, green, blue, 255];
            }
        }
    }
    Ok(())
}

fn background_for(decoder: &Decoder<&[u8]>, frame: FrameInfo) -> [u8; 4] {
    // The logical screen background always comes from the global palette.
    if frame.transparent.is_none() {
        if let Some([red, green, blue]) = decoder
            .bg_color()
            .zip(decoder.global_palette())
            .and_then(|(index, palette)| palette.as_chunks::<3>().0.get(index).copied())
        {
            return [red, green, blue, 255];
        }
    }
    [0; 4]
}

fn fill_canvas(pixels: &mut [u8], color: [u8; 4]) {
    for pixel in pixels.as_chunks_mut::<4>().0 {
        *pixel = color;
    }
}

pub(super) fn decode_animation(
    mut bytes: Vec<u8>,
    retained: u64,
    first: &CapturedImage,
) -> Result<Option<GifAnimation>, &'static str> {
    // The input budget accounts for the file length. Also charge unused allocation capacity.
    let retained = retained
        .checked_add((bytes.capacity() - bytes.len()) as u64)
        .ok_or(IMPORT_MEMORY_ERROR)?;
    let available = MAX_SESSION_BYTES
        .saturating_sub(retained)
        .saturating_sub(first.png.capacity() as u64);
    let mut gif = open(&bytes, available)?;
    let (width, height) = (gif.width, gif.height);
    if (width, height) != (first.width, first.height) {
        return Err(INVALID_GIF);
    }
    let mut frame = next_frame(&mut gif.decoder)?.ok_or(INVALID_GIF)?;
    let mut animation = GifAnimation {
        first_delay_ms: frame.delay_ms,
        repeat: match gif.decoder.repeat() {
            Repeat::Finite(count) => Some(count),
            Repeat::Infinite => None,
        },
        frames: Vec::new(),
        original_gif: Vec::new(),
    };
    let canvas_pixels = u64::from(width) * u64::from(height);
    let canvas_bytes = canvas_pixels * 4;
    ensure_budget(available, gif.input_budget + canvas_bytes)?;
    let mut rgba = zeroed_buffer(canvas_bytes)?;
    fill_canvas(&mut rgba, background_for(&gif.decoder, frame));
    let mut cache_bytes = 0;
    let mut frame_count = 1;

    loop {
        if frame_count > ANIMATION_FRAME_LIMIT
            || frame_count as u64 * canvas_pixels > ANIMATION_PIXEL_LIMIT
        {
            return Err(IMPORT_MEMORY_ERROR);
        }
        let region_bytes = usize::from(frame.width) * 4;
        let restore_bytes = if frame.disposal == DisposalMethod::Previous {
            frame.pixels() * 4
        } else {
            0
        };
        let scratch = gif.input_budget + restore_bytes;
        ensure_budget(
            available,
            scratch + cache_bytes + canvas_bytes + frame.pixels(),
        )?;
        let mut restore = zeroed_buffer(restore_bytes)?;
        for (row, saved) in frame
            .rows(&mut rgba, width)
            .zip(restore.chunks_exact_mut(region_bytes))
        {
            saved.copy_from_slice(row);
        }
        paint(&mut gif.decoder, frame, width, &mut rgba)?;

        if frame_count > 1 {
            let reserved =
                retained + first.png.capacity() as u64 + scratch + cache_bytes + FRAME_ALLOCATION;
            let cache_room = ANIMATION_BYTES_LIMIT - cache_bytes;
            let png = encode_animation_png(&rgba, width, height, reserved, cache_room)?;
            cache_bytes += FRAME_ALLOCATION + png.capacity() as u64;
            animation.frames.push(GifAnimationFrame {
                image: Arc::new(CapturedImage {
                    source: first.source,
                    width,
                    height,
                    png,
                }),
                delay_ms: frame.delay_ms,
            });
        }

        let Some(next) = next_frame(&mut gif.decoder)? else {
            break;
        };
        if frame_count == 1 {
            let table_capacity = ANIMATION_FRAME_LIMIT - 1;
            ensure_budget(
                available,
                scratch + canvas_bytes + frame_table_bytes(table_capacity),
            )?;
            animation
                .frames
                .try_reserve_exact(table_capacity)
                .map_err(|_| IMPORT_MEMORY_ERROR)?;
            cache_bytes = frame_table_bytes(animation.frames.capacity());
        }
        match frame.disposal {
            DisposalMethod::Background => {
                let color = background_for(&gif.decoder, frame);
                for row in frame.rows(&mut rgba, width) {
                    fill_canvas(row, color);
                }
            }
            DisposalMethod::Previous => {
                for (row, saved) in frame
                    .rows(&mut rgba, width)
                    .zip(restore.chunks_exact(region_bytes))
                {
                    row.copy_from_slice(saved);
                }
            }
            DisposalMethod::Any | DisposalMethod::Keep => {}
        }
        frame = next;
        frame_count += 1;
    }
    if animation.frames.is_empty() {
        return Ok(None);
    }

    // A clean frame iteration ends at the trailer. Buffered reads can already contain suffix bytes.
    let unread = {
        let reader = gif.decoder.into_inner();
        reader.buffer().len() + reader.get_ref().len()
    };
    let end = bytes.len().checked_sub(unread).ok_or(INVALID_GIF)?;
    if bytes.get(..end).and_then(|prefix| prefix.last()) != Some(&0x3b) {
        return Err(INVALID_GIF);
    }
    bytes.truncate(end);
    animation.original_gif = bytes;
    Ok(Some(animation))
}

fn encode_animation_png(
    rgba: &[u8],
    width: u32,
    height: u32,
    reserved: u64,
    cache_room: u64,
) -> Result<Vec<u8>, &'static str> {
    let room = cache_room
        .checked_sub(FRAME_ALLOCATION)
        .ok_or(IMPORT_MEMORY_ERROR)?;
    let limit = preview_budget(width, height, reserved)?.min(room as usize);
    let mut output = BoundedBuffer::new(limit)?;
    encode(
        rgba,
        width,
        height,
        OutputFormat::Png,
        reserved + limit as u64 * 2,
        &mut output,
    )
    .map_err(|_| IMPORT_MEMORY_ERROR)?;
    Ok(output.finish())
}

fn ensure_budget(available: u64, requested: u64) -> Result<(), &'static str> {
    if requested > available {
        return Err(IMPORT_MEMORY_ERROR);
    }
    Ok(())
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
    use crate::{
        capture::CaptureSource,
        output::{decode_captured_pixels, encode_preview},
    };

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

    fn poster(bytes: &[u8]) -> CapturedImage {
        let frame = decode_first(bytes, MAX_SESSION_BYTES).unwrap();
        encode_preview(
            CaptureSource::Desktop,
            frame.width,
            frame.height,
            frame.rgba,
            0,
        )
        .unwrap()
    }

    #[test]
    fn composites_transparent_local_colors_and_each_disposal_method() {
        let red = [255, 0, 0, 255];
        let green = [0, 255, 0, 255];
        let blue = [0, 0, 255, 255];
        let violet = [100, 0, 140, 255];
        let clear = [0; 4];
        let mut bytes = Vec::new();
        let mut encoder =
            Encoder::new(&mut bytes, 3, 1, &[255, 0, 0, 0, 255, 0, 0, 0, 255]).unwrap();
        encoder.set_repeat(Repeat::Finite(2)).unwrap();
        let frames = [
            Frame {
                width: 3,
                buffer: Cow::Borrowed(&[0, 0, 0]),
                dispose: DisposalMethod::Previous,
                delay: 4,
                ..Frame::default()
            },
            Frame {
                left: 1,
                width: 1,
                buffer: Cow::Borrowed(&[2]),
                dispose: DisposalMethod::Background,
                ..Frame::default()
            },
            Frame {
                width: 2,
                buffer: Cow::Borrowed(&[1, 0]),
                palette: Some(vec![10, 20, 30, 100, 0, 140]),
                transparent: Some(0),
                dispose: DisposalMethod::Background,
                delay: 13,
                ..Frame::default()
            },
            Frame {
                left: 2,
                width: 1,
                buffer: Cow::Borrowed(&[0]),
                dispose: DisposalMethod::Any,
                ..Frame::default()
            },
            Frame {
                width: 2,
                buffer: Cow::Borrowed(&[0, 1]),
                transparent: Some(0),
                dispose: DisposalMethod::Keep,
                ..Frame::default()
            },
            Frame {
                left: 1,
                width: 2,
                buffer: Cow::Borrowed(&[2, 2]),
                dispose: DisposalMethod::Previous,
                ..Frame::default()
            },
            Frame {
                width: 1,
                buffer: Cow::Borrowed(&[0]),
                ..Frame::default()
            },
        ];
        for mut frame in frames {
            frame.height = 1;
            encoder.write_frame(&frame).unwrap();
        }
        encoder.into_inner().unwrap();
        bytes[11] = 1;

        let first = poster(&bytes);
        assert_eq!(
            decode_captured_pixels(&first.png, 3, 1).unwrap(),
            [red; 3].concat()
        );
        let original_allocation = bytes.as_ptr();
        let original_capacity = bytes.capacity();
        let animation = decode_animation(bytes, 0, &first).unwrap().unwrap();
        assert_eq!(animation.original_gif.as_ptr(), original_allocation);
        assert_eq!((animation.first_delay_ms, animation.repeat), (40, Some(2)));
        assert_eq!(animation.frames.len(), 6);
        assert_eq!(animation.frames[1].delay_ms, 130);
        let expected = [
            [green, blue, green],
            [violet, green, green],
            [clear, clear, red],
            [clear, green, red],
            [clear, blue, blue],
            [red, green, red],
        ];
        for (frame, expected) in animation.frames.iter().zip(expected) {
            assert_eq!(
                decode_captured_pixels(&frame.image.png, 3, 1).unwrap(),
                expected.concat()
            );
        }
        let stored = animation
            .frames
            .iter()
            .map(|frame| frame.image.png.capacity() as u64 + FRAME_ALLOCATION)
            .sum::<u64>();
        assert_eq!(
            animation.retained_bytes(),
            stored + frame_table_bytes(animation.frames.capacity()) + original_capacity as u64
        );
    }

    #[test]
    fn bounds_animation_and_keeps_a_single_frame_static() {
        let mut bytes = Vec::new();
        let mut encoder = Encoder::new(&mut bytes, 1, 1, &[255, 0, 0, 0, 255, 0]).unwrap();
        let frame = Frame {
            width: 1,
            height: 1,
            buffer: Cow::Borrowed(&[1]),
            ..Frame::default()
        };
        encoder.write_frame(&frame).unwrap();
        encoder.into_inner().unwrap();
        let first = poster(&bytes);
        assert!(decode_animation(bytes, 0, &first).unwrap().is_none());

        let mut bytes = Vec::new();
        let mut encoder = Encoder::new(&mut bytes, 1, 1, &[255, 0, 0, 0, 255, 0]).unwrap();
        encoder.set_repeat(Repeat::Infinite).unwrap();
        for _ in 0..=ANIMATION_FRAME_LIMIT {
            encoder.write_frame(&frame).unwrap();
        }
        encoder.into_inner().unwrap();
        assert_eq!(
            decode_animation(bytes, 0, &first).err(),
            Some(IMPORT_MEMORY_ERROR)
        );
        assert_eq!(
            encode_animation_png(&[0, 255, 0, 255], 1, 1, 0, FRAME_ALLOCATION + 1).err(),
            Some(IMPORT_MEMORY_ERROR),
        );
    }
}
