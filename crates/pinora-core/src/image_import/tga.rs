const HEADER_BYTES: usize = 18;
const FOOTER_BYTES: usize = 26;
const FOOTER_SIGNATURE: &[u8; 18] = b"TRUEVISION-XFILE.\0";
const EXTENSION_BYTES: usize = 495;
const INVALID_TGA: &str = "TGA 文件头、像素数据或扩展区域无效。";
const UNSUPPORTED_TGA: &str = "不支持此 TGA 的像素格式、隔行布局或透明度类型。";

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(super) enum AlphaMode {
    Opaque,
    Straight,
    Premultiplied,
}

pub(super) fn validate(bytes: &[u8]) -> Result<AlphaMode, &'static str> {
    let header = bytes.first_chunk::<HEADER_BYTES>().ok_or(INVALID_TGA)?;
    let map_type = header[1];
    let image_type = header[2];
    let width = usize::from(u16::from_le_bytes([header[12], header[13]]));
    let height = usize::from(u16::from_le_bytes([header[14], header[15]]));
    if map_type > 1 || width == 0 || height == 0 {
        return Err(INVALID_TGA);
    }
    if !matches!(image_type, 1 | 2 | 3 | 9 | 10 | 11) || header[17] & 0xc0 != 0 {
        return Err(UNSUPPORTED_TGA);
    }

    let map_depth = header[7];
    let pixel_depth = header[16];
    let attributes = header[17] & 0x0f;
    let mapped = matches!(image_type, 1 | 9);
    let gray = matches!(image_type, 3 | 11);
    let map_entries = usize::from(u16::from_le_bytes([header[5], header[6]]));
    if mapped && (map_type != 1 || map_entries == 0) {
        return Err(INVALID_TGA);
    }
    if (map_type == 1 && !matches!(map_depth, 15 | 16 | 24 | 32))
        || (mapped && (!matches!(pixel_depth, 8 | 16) || pixel_depth > map_depth))
    {
        return Err(UNSUPPORTED_TGA);
    }

    // Check the combinations supported by the pinned decoder. The single
    // attribute bit in 16-bit color is advisory and the decoder discards it.
    let color_depth = if mapped { map_depth } else { pixel_depth };
    let supported = if gray {
        matches!((color_depth, attributes), (8, 0 | 8) | (16, 8))
    } else {
        matches!(
            (color_depth, attributes),
            (15, 0) | (16, 0 | 1) | (24, 0) | (32, 0 | 8)
        )
    };
    if !supported {
        return Err(UNSUPPORTED_TGA);
    }

    // Some original true-color files carry an unused palette. Skip it using
    // its declared length, the same way as the decoder.
    let palette_bytes = if map_type == 1 {
        map_entries * usize::from(map_depth).div_ceil(8)
    } else {
        0
    };
    let start = HEADER_BYTES + usize::from(header[0]) + palette_bytes;
    let (end, alpha_type) = image_extent(bytes, start)?;
    let pixels = bytes.get(start..end).ok_or(INVALID_TGA)?;
    let pixel_count = width * height;
    let pixel_bytes = usize::from(pixel_depth).div_ceil(8);
    if image_type >= 9 {
        validate_rle(pixels, pixel_count, pixel_bytes)?;
    } else if pixel_count
        .checked_mul(pixel_bytes)
        .is_none_or(|length| length > pixels.len())
    {
        return Err(INVALID_TGA);
    }

    // TGA 2.0 may declare whether its byte alpha is meaningful. Older files
    // use the descriptor's attribute count and treat undefined bytes as opaque.
    let decoder_has_alpha = color_depth == 32 || (gray && color_depth == 16);
    match (decoder_has_alpha, alpha_type) {
        (_, Some(5..)) => Err(UNSUPPORTED_TGA),
        (false, _) | (true, Some(0..=2)) => Ok(AlphaMode::Opaque),
        (true, Some(3)) => Ok(AlphaMode::Straight),
        (true, Some(4)) => Ok(AlphaMode::Premultiplied),
        (true, None) if attributes == 8 => Ok(AlphaMode::Straight),
        (true, None) => Ok(AlphaMode::Opaque),
    }
}

fn image_extent(bytes: &[u8], start: usize) -> Result<(usize, Option<u8>), &'static str> {
    if !bytes.ends_with(FOOTER_SIGNATURE) {
        return Ok((bytes.len(), None));
    }

    let footer_start = bytes.len().checked_sub(FOOTER_BYTES).ok_or(INVALID_TGA)?;
    let footer = &bytes[footer_start..];
    let section = |offset: [u8; 4], length: usize| {
        let offset = u32::from_le_bytes(offset);
        if offset == 0 {
            return Ok(None);
        }
        let offset = usize::try_from(offset).map_err(|_| INVALID_TGA)?;
        let limit = offset.checked_add(length).ok_or(INVALID_TGA)?;
        if offset < start || limit > footer_start {
            return Err(INVALID_TGA);
        }
        Ok(Some(offset))
    };
    let extension = section(
        [footer[0], footer[1], footer[2], footer[3]],
        EXTENSION_BYTES,
    )?;
    let mut end = footer_start;
    if let Some(directory) = section([footer[4], footer[5], footer[6], footer[7]], 2)? {
        end = directory;
        let count = usize::from(u16::from_le_bytes([bytes[directory], bytes[directory + 1]]));
        let table = bytes[directory + 2..footer_start]
            .get(..count * 10)
            .ok_or(INVALID_TGA)?;
        for entry in table.as_chunks::<10>().0 {
            let length = u32::from_le_bytes([entry[6], entry[7], entry[8], entry[9]]);
            if length != 0 {
                let length = usize::try_from(length).map_err(|_| INVALID_TGA)?;
                let payload = section([entry[2], entry[3], entry[4], entry[5]], length)?
                    .ok_or(INVALID_TGA)?;
                end = end.min(payload);
            }
        }
    }
    let Some(extension) = extension else {
        return Ok((end, None));
    };

    let area = &bytes[extension..extension + EXTENSION_BYTES];
    if usize::from(u16::from_le_bytes([area[0], area[1]])) != EXTENSION_BYTES {
        return Err(INVALID_TGA);
    }
    end = end.min(extension);
    // Color correction, postage stamp and scan line tables can precede the extension.
    let (table_offsets, _) = area[482..494].as_chunks::<4>();
    for &field in table_offsets {
        if let Some(offset) = section(field, 1)? {
            end = end.min(offset);
        }
    }
    Ok((end, Some(area[EXTENSION_BYTES - 1])))
}

fn validate_rle(
    mut bytes: &[u8],
    mut pixels_remaining: usize,
    pixel_bytes: usize,
) -> Result<(), &'static str> {
    while pixels_remaining != 0 {
        let (&packet, rest) = bytes.split_first().ok_or(INVALID_TGA)?;
        let pixels = usize::from(packet & 0x7f) + 1;
        if pixels > pixels_remaining {
            return Err(INVALID_TGA);
        }
        let stored_pixels = if packet & 0x80 == 0 { pixels } else { 1 };
        bytes = rest.get(stored_pixels * pixel_bytes..).ok_or(INVALID_TGA)?;
        pixels_remaining -= pixels;
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn header(image_type: u8, width: u16, height: u16, depth: u8, descriptor: u8) -> Vec<u8> {
        let mut bytes = vec![0; HEADER_BYTES];
        bytes[2] = image_type;
        bytes[12..14].copy_from_slice(&width.to_le_bytes());
        bytes[14..16].copy_from_slice(&height.to_le_bytes());
        bytes[16..18].copy_from_slice(&[depth, descriptor]);
        bytes
    }

    fn footer(bytes: &mut Vec<u8>, extension: u32, developer_directory: u32) {
        bytes.extend_from_slice(&extension.to_le_bytes());
        bytes.extend_from_slice(&developer_directory.to_le_bytes());
        bytes.extend_from_slice(FOOTER_SIGNATURE);
    }

    #[test]
    fn admits_each_origin_and_legacy_color_and_grayscale_depths() {
        for origin in [0, 0x10, 0x20, 0x30] {
            for (image_type, depth, attributes, alpha) in [
                (2, 15, 0, AlphaMode::Opaque),
                (2, 16, 1, AlphaMode::Opaque),
                (2, 24, 0, AlphaMode::Opaque),
                (2, 32, 0, AlphaMode::Opaque),
                (2, 32, 8, AlphaMode::Straight),
                (3, 8, 0, AlphaMode::Opaque),
                (3, 16, 8, AlphaMode::Straight),
            ] {
                let mut bytes = header(image_type, 1, 1, depth, origin | attributes);
                bytes.resize(HEADER_BYTES + usize::from(depth).div_ceil(8), 0);
                assert_eq!(validate(&bytes), Ok(alpha));
            }
        }
    }

    #[test]
    fn checks_id_and_palette_before_index_data() {
        let mut bytes = header(1, 1, 1, 8, 0);
        bytes[0] = 3;
        bytes[1] = 1;
        bytes[3] = 2; // Palette begins at index 2.
        bytes[5] = 1;
        bytes[7] = 24;
        bytes.extend_from_slice(&[b'I', b'D', b'!', 1, 2, 3, 2]);

        assert_eq!(validate(&bytes), Ok(AlphaMode::Opaque));
        for length in 0..bytes.len() {
            assert_eq!(validate(&bytes[..length]), Err(INVALID_TGA));
        }
        bytes[1] = 0;
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
    }

    #[test]
    fn rejects_unknown_types_and_interleave_bits() {
        for (image_type, descriptor) in [(0, 0), (32, 0), (2, 0x40), (2, 0xc0)] {
            let bytes = header(image_type, 1, 1, 24, descriptor);
            assert_eq!(validate(&bytes), Err(UNSUPPORTED_TGA));
        }
    }

    #[test]
    fn checks_raw_and_repeat_packet_sizes_against_pixel_count() {
        let mut bytes = header(11, 2, 2, 8, 0);
        bytes.extend_from_slice(&[0x82, 23, 0x00, 45]); // First packet crosses one row.
        assert_eq!(validate(&bytes), Ok(AlphaMode::Opaque));
        assert_eq!(validate(&bytes[..bytes.len() - 1]), Err(INVALID_TGA));
        bytes[HEADER_BYTES] = 0x84;
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
        bytes[HEADER_BYTES] = 0x04;
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
    }

    #[test]
    fn reads_supported_alpha_types_only_from_a_complete_extension() {
        for (alpha_type, result) in [
            (0, Ok(AlphaMode::Opaque)),
            (1, Ok(AlphaMode::Opaque)),
            (2, Ok(AlphaMode::Opaque)),
            (3, Ok(AlphaMode::Straight)),
            (4, Ok(AlphaMode::Premultiplied)),
            (5, Err(UNSUPPORTED_TGA)),
        ] {
            let mut bytes = header(2, 1, 1, 32, 8);
            bytes.extend_from_slice(&[64, 32, 16, 128]);
            let extension = bytes.len();
            bytes.resize(extension + EXTENSION_BYTES, 0);
            bytes[extension..extension + 2]
                .copy_from_slice(&(EXTENSION_BYTES as u16).to_le_bytes());
            bytes[extension + EXTENSION_BYTES - 1] = alpha_type;
            footer(&mut bytes, extension as u32, 0);

            assert_eq!(validate(&bytes), result);
            bytes[extension] = 0;
            assert_eq!(validate(&bytes), Err(INVALID_TGA));
        }
    }

    #[test]
    fn does_not_count_a_footer_or_extension_as_pixel_data() {
        let mut bytes = header(2, 1, 1, 24, 0);
        footer(&mut bytes, 0, 0);
        assert_eq!(validate(&bytes), Err(INVALID_TGA));

        let mut bytes = header(2, 1, 1, 24, 0);
        bytes.extend_from_slice(&[1, 2, 3]);
        footer(&mut bytes, 0, 0);
        assert_eq!(validate(&bytes), Ok(AlphaMode::Opaque));
        bytes[21..25].copy_from_slice(&21_u32.to_le_bytes());
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
    }

    #[test]
    fn uses_ancillary_table_offsets_to_bound_pixel_data() {
        let mut bytes = header(2, 1, 1, 24, 0);
        bytes.extend_from_slice(&[1, 2, 3]);
        let scan_line_table = bytes.len() as u32;
        bytes.extend_from_slice(&(HEADER_BYTES as u32).to_le_bytes());
        let extension = bytes.len();
        bytes.resize(extension + EXTENSION_BYTES, 0);
        bytes[extension..extension + 2].copy_from_slice(&(EXTENSION_BYTES as u16).to_le_bytes());
        let scan_line_field = extension + 490..extension + 494;
        bytes[scan_line_field.clone()].copy_from_slice(&scan_line_table.to_le_bytes());
        footer(&mut bytes, extension as u32, 0);
        assert_eq!(validate(&bytes), Ok(AlphaMode::Opaque));

        // A table beginning one byte earlier leaves only two bytes for the pixel.
        bytes[scan_line_field.clone()].copy_from_slice(&(scan_line_table - 1).to_le_bytes());
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
        bytes[scan_line_field].copy_from_slice(&u32::MAX.to_le_bytes());
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
    }

    #[test]
    fn checks_developer_directory_and_excludes_its_payloads_from_pixels() {
        let mut bytes = header(2, 1, 1, 24, 0);
        bytes.extend_from_slice(&[1, 2, 3]);
        let payload = bytes.len() as u32;
        bytes.extend_from_slice(b"private");
        let directory = bytes.len();
        bytes.extend_from_slice(&1_u16.to_le_bytes());
        bytes.extend_from_slice(&42_u16.to_le_bytes());
        bytes.extend_from_slice(&payload.to_le_bytes());
        bytes.extend_from_slice(&7_u32.to_le_bytes());
        footer(&mut bytes, 0, directory as u32);
        assert_eq!(validate(&bytes), Ok(AlphaMode::Opaque));

        bytes[directory + 4..directory + 8].copy_from_slice(&(payload - 1).to_le_bytes());
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
        bytes[directory + 4..directory + 8].copy_from_slice(&payload.to_le_bytes());
        bytes[directory + 8..directory + 12].copy_from_slice(&u32::MAX.to_le_bytes());
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
        bytes[directory + 8..directory + 12].copy_from_slice(&7_u32.to_le_bytes());
        bytes[directory..directory + 2].copy_from_slice(&2_u16.to_le_bytes());
        assert_eq!(validate(&bytes), Err(INVALID_TGA));
    }
}
