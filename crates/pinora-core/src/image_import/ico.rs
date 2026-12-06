const INVALID_DIRECTORY: &str = "ICO 文件目录或图像数据范围无效。";

pub(super) struct IconEntry<'a> {
    pub(super) directory: &'a [u8; 16],
    pub(super) payload: &'a [u8],
    pub(super) dimensions: [u32; 2],
}

pub(super) fn select_icon(bytes: &[u8]) -> Result<IconEntry<'_>, &'static str> {
    let header = bytes.get(..6).ok_or(INVALID_DIRECTORY)?;
    if header[..4] != [0, 0, 1, 0] {
        return Err(INVALID_DIRECTORY);
    }
    let count = usize::from(u16::from_le_bytes([header[4], header[5]]));
    let directory_end = count
        .checked_mul(16)
        .and_then(|table_size| table_size.checked_add(6))
        .ok_or(INVALID_DIRECTORY)?;
    let directory = bytes.get(6..directory_end).ok_or(INVALID_DIRECTORY)?;
    let (entries, _) = directory.as_chunks::<16>();
    let (last, earlier) = entries.split_last().ok_or(INVALID_DIRECTORY)?;
    // Match the decoder's depth/area score and its tie-breaking order.
    let (mut best, mut best_score) = read_entry(bytes, directory_end, last)?;
    for directory in earlier {
        let (candidate, score) = read_entry(bytes, directory_end, directory)?;
        if score > best_score {
            best = candidate;
            best_score = score;
        }
    }
    Ok(best)
}

fn read_entry<'a>(
    bytes: &'a [u8],
    directory_end: usize,
    directory: &'a [u8; 16],
) -> Result<(IconEntry<'a>, (u16, u32)), &'static str> {
    let planes = u16::from_le_bytes([directory[4], directory[5]]);
    let depth = u16::from_le_bytes([directory[6], directory[7]]);
    let length = u32::from_le_bytes(directory[8..12].try_into().map_err(|_| INVALID_DIRECTORY)?);
    let offset = u32::from_le_bytes(
        directory[12..16]
            .try_into()
            .map_err(|_| INVALID_DIRECTORY)?,
    );
    let length = usize::try_from(length).map_err(|_| INVALID_DIRECTORY)?;
    let offset = usize::try_from(offset).map_err(|_| INVALID_DIRECTORY)?;
    if planes > 256 || depth > 256 || length == 0 || offset < directory_end {
        return Err(INVALID_DIRECTORY);
    }
    let end = offset.checked_add(length).ok_or(INVALID_DIRECTORY)?;
    let payload = bytes.get(offset..end).ok_or(INVALID_DIRECTORY)?;
    let dimensions =
        [directory[0], directory[1]].map(|size| if size == 0 { 256 } else { u32::from(size) });
    let score = (depth, dimensions[0] * dimensions[1]);
    Ok((
        IconEntry {
            directory,
            payload,
            dimensions,
        },
        score,
    ))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn icon(entries: &[(u32, u32)], data_bytes: usize) -> Vec<u8> {
        let mut bytes = vec![0, 0, 1, 0];
        bytes.extend_from_slice(&(entries.len() as u16).to_le_bytes());
        for &(offset, length) in entries {
            bytes.extend_from_slice(&[0; 8]);
            bytes.extend_from_slice(&length.to_le_bytes());
            bytes.extend_from_slice(&offset.to_le_bytes());
        }
        bytes.resize(bytes.len() + data_bytes, 0);
        bytes
    }

    #[test]
    fn admits_shared_image_payloads_after_complete_directory() {
        let bytes = icon(&[(38, 4), (38, 4)], 4);
        let selected = select_icon(&bytes).unwrap();
        assert_eq!(selected.dimensions, [256, 256]);
        assert_eq!(selected.payload, &[0; 4]);
    }

    #[test]
    fn selects_by_depth_then_area_and_keeps_decoder_tie_order() {
        let mut bytes = icon(&[(54, 1), (55, 1), (56, 1)], 3);
        bytes[54..].copy_from_slice(&[1, 2, 3]);
        assert_eq!(select_icon(&bytes).unwrap().payload, &[3]);

        bytes[6] = 16;
        bytes[6 + 6] = 32;
        bytes[22 + 6] = 32;
        assert_eq!(select_icon(&bytes).unwrap().payload, &[2]);

        bytes[6] = 0;
        assert_eq!(select_icon(&bytes).unwrap().payload, &[1]);
    }

    #[test]
    fn rejects_empty_truncated_and_out_of_bounds_entries() {
        assert!(select_icon(&icon(&[], 0)).is_err());
        let valid = icon(&[(38, 4), (40, 2)], 4);
        for length in 0..valid.len() {
            assert!(select_icon(&valid[..length]).is_err());
        }
        for entries in [
            [(38, 4), (38, 0)],
            [(38, 4), (37, 2)],
            [(38, 4), (42, 1)],
            [(38, 4), (u32::MAX, u32::MAX)],
        ] {
            assert!(select_icon(&icon(&entries, 4)).is_err());
        }
    }
}
