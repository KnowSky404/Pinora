use crate::composition::MAX_SESSION_BYTES;

use super::style::BUDGET_EXCEEDED;

pub(super) fn render(
    source: &[u8],
    [source_width, source_height]: [u32; 2],
    [width, height]: [u32; 2],
    padding: u16,
    color: [u8; 3],
    opacity: u8,
    retained: u64,
) -> Result<Vec<u8>, String> {
    let (width, height) = (width as usize, height as usize);
    let (source_width, source_height) = (source_width as usize, source_height as usize);
    let padding = usize::from(padding);
    let count = width * height;
    if retained.saturating_add(count as u64 * 5) > MAX_SESSION_BYTES {
        return Err(BUDGET_EXCEEDED.into());
    }

    let mut mask = blank_buffer(count, retained)?;
    let mask_retained = retained.saturating_add(mask.capacity() as u64);
    let mut scratch = blank_buffer(count, mask_retained)?;
    let source_stride = source_width * 4;
    for (y, row) in source.chunks_exact(source_stride).enumerate() {
        let start = (y + padding) * width + padding;
        for (value, pixel) in mask[start..start + source_width]
            .iter_mut()
            .zip(row.chunks_exact(4))
        {
            *value = pixel[3];
        }
    }
    // Two separable box filters give a tent-like fade and a combined support of `padding`.
    for radius in [padding / 2, padding.div_ceil(2)] {
        if radius > 0 {
            box_blur(&mask, &mut scratch, height, width, width, 1, radius);
            box_blur(&scratch, &mut mask, width, height, 1, width, radius);
        }
    }
    drop(scratch);

    let mut rgba = blank_buffer(count * 4, mask_retained)?;
    for (y, row) in mask.chunks_exact(width).enumerate() {
        let source_row = y
            .checked_sub(padding)
            .filter(|&y| y < source_height)
            .map(|y| &source[y * source_stride..(y + 1) * source_stride]);
        let output_row = &mut rgba[y * width * 4..(y + 1) * width * 4];
        for (x, (&coverage, pixel)) in row.iter().zip(output_row.chunks_exact_mut(4)).enumerate() {
            let shadow_alpha = (u32::from(coverage) * u32::from(opacity) + 50) / 100;
            let original = source_row.and_then(|row| {
                let x = x.checked_sub(padding).filter(|&x| x < source_width)?;
                Some(&row[x * 4..(x + 1) * 4])
            });
            match original {
                Some(original) => source_over(pixel, original, color, shadow_alpha),
                None if shadow_alpha > 0 => {
                    pixel[..3].copy_from_slice(&color);
                    pixel[3] = shadow_alpha as u8;
                }
                None => {}
            }
        }
    }
    Ok(rgba)
}

fn blank_buffer(length: usize, retained: u64) -> Result<Vec<u8>, String> {
    if retained.saturating_add(length as u64) > MAX_SESSION_BYTES {
        return Err(BUDGET_EXCEEDED.into());
    }
    let mut buffer = Vec::new();
    buffer
        .try_reserve_exact(length)
        .map_err(|_| "无法分配导出阴影内存。")?;
    if retained.saturating_add(buffer.capacity() as u64) > MAX_SESSION_BYTES {
        return Err(BUDGET_EXCEEDED.into());
    }
    buffer.resize(length, 0);
    Ok(buffer)
}

fn box_blur(
    source: &[u8],
    destination: &mut [u8],
    lines: usize,
    length: usize,
    line_step: usize,
    pixel_step: usize,
    radius: usize,
) {
    let divisor = (radius * 2 + 1) as u32;
    for line in 0..lines {
        let start = line * line_step;
        let mut sum = (0..length.min(radius + 1))
            .map(|index| u32::from(source[start + index * pixel_step]))
            .sum::<u32>();
        for index in 0..length {
            destination[start + index * pixel_step] = ((sum + divisor / 2) / divisor) as u8;
            if index >= radius {
                sum -= u32::from(source[start + (index - radius) * pixel_step]);
            }
            let next = index + radius + 1;
            if next < length {
                sum += u32::from(source[start + next * pixel_step]);
            }
        }
    }
}

fn source_over(pixel: &mut [u8], original: &[u8], shadow: [u8; 3], shadow_alpha: u32) {
    let alpha = u32::from(original[3]);
    if shadow_alpha == 0 || alpha == 255 {
        pixel.copy_from_slice(original);
        return;
    }
    let original_weight = 255 * alpha;
    let shadow_weight = shadow_alpha * (255 - alpha);
    let sum = original_weight + shadow_weight;
    for (index, color) in shadow.into_iter().enumerate() {
        let premultiplied =
            u32::from(original[index]) * original_weight + u32::from(color) * shadow_weight;
        pixel[index] = ((premultiplied + sum / 2) / sum) as u8;
    }
    pixel[3] = ((sum + 127) / 255) as u8;
}
