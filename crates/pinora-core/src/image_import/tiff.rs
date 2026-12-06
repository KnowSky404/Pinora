use std::ops::Range;

const HEADER_BYTES: usize = 8;
const MAX_IFD_ENTRIES: usize = 1024;
const MAX_STRIPS: u32 = 16_384;
const INVALID_TIFF: &str = "TIFF 首页目录或条带数据无效。";
const UNSUPPORTED_TIFF: &str = "不支持此 TIFF 的像素格式、压缩方式或存储布局。";
const TIFF_LIMIT: &str = "TIFF 首页的目录或条带数量超出限制。";

#[derive(Debug, Eq, PartialEq)]
pub(super) struct TiffInfo {
    pub(super) dimensions: [u32; 2],
    pub(super) raster_bytes: u64,
    pub(super) max_strip_bytes: u64,
    pub(super) associated_alpha: bool,
}

#[derive(Clone, Copy)]
enum ByteOrder {
    Little,
    Big,
}

impl ByteOrder {
    fn short(self, bytes: [u8; 2]) -> u16 {
        match self {
            Self::Little => u16::from_le_bytes(bytes),
            Self::Big => u16::from_be_bytes(bytes),
        }
    }

    fn long(self, bytes: [u8; 4]) -> u32 {
        match self {
            Self::Little => u32::from_le_bytes(bytes),
            Self::Big => u32::from_be_bytes(bytes),
        }
    }
}

#[derive(Clone, Copy)]
struct Values<'a> {
    data: &'a [u8],
    item_bytes: usize,
    order: ByteOrder,
    offset: Option<usize>,
}

impl<'a> Values<'a> {
    fn len(self) -> usize {
        self.data.len() / self.item_bytes
    }

    fn iter(self) -> impl Iterator<Item = u32> + 'a {
        self.data.chunks_exact(self.item_bytes).map(move |item| {
            if self.item_bytes == 2 {
                u32::from(self.order.short([item[0], item[1]]))
            } else {
                self.order.long([item[0], item[1], item[2], item[3]])
            }
        })
    }

    fn scalar(self) -> Result<u32, &'static str> {
        self.iter()
            .next()
            .filter(|_| self.len() == 1)
            .ok_or(INVALID_TIFF)
    }

    fn external_range(self) -> Option<Range<usize>> {
        self.offset.map(|offset| offset..offset + self.data.len())
    }
}

#[derive(Default)]
struct Tags<'a> {
    width: Option<Values<'a>>,
    height: Option<Values<'a>>,
    bits: Option<Values<'a>>,
    compression: Option<Values<'a>>,
    photometric: Option<Values<'a>>,
    fill_order: Option<Values<'a>>,
    offsets: Option<Values<'a>>,
    orientation: Option<Values<'a>>,
    samples: Option<Values<'a>>,
    rows: Option<Values<'a>>,
    byte_counts: Option<Values<'a>>,
    planar: Option<Values<'a>>,
    predictor: Option<Values<'a>>,
    extra_samples: Option<Values<'a>>,
    sample_format: Option<Values<'a>>,
    chroma_subsampling: Option<Values<'a>>,
}

pub(super) fn validate(bytes: &[u8]) -> Result<TiffInfo, &'static str> {
    let header = bytes.first_chunk::<HEADER_BYTES>().ok_or(INVALID_TIFF)?;
    let order = match &header[..4] {
        b"II*\0" => ByteOrder::Little,
        b"MM\0*" => ByteOrder::Big,
        _ => return Err(UNSUPPORTED_TIFF),
    };
    let offset = usize::try_from(order.long([header[4], header[5], header[6], header[7]]))
        .map_err(|_| INVALID_TIFF)?;
    if offset < HEADER_BYTES || offset % 2 != 0 {
        return Err(INVALID_TIFF);
    }
    let ifd = bytes.get(offset..).ok_or(INVALID_TIFF)?;
    let &count = ifd.first_chunk::<2>().ok_or(INVALID_TIFF)?;
    let count = usize::from(order.short(count));
    if count == 0 || count > MAX_IFD_ENTRIES {
        return Err(TIFF_LIMIT);
    }
    let entry_end = 2 + 12 * count;
    let directory_bytes = ifd.get(..entry_end + 4).ok_or(INVALID_TIFF)?;
    let directory = offset..offset + directory_bytes.len();
    // The four-byte next IFD pointer is part of this directory, but the import only reads page one.
    let entries = directory_bytes[2..entry_end].as_chunks::<12>().0;
    let tags = read_tags(bytes, order, &directory, entries)?;

    let width = tags.width.ok_or(INVALID_TIFF)?.scalar()?;
    let height = tags.height.ok_or(INVALID_TIFF)?.scalar()?;
    crate::capture::validate_image_size(width, height)?;
    let samples = scalar_or(tags.samples, 1)?;
    let bits = uniform_value(tags.bits, samples, 1)?;
    let extra = tags.extra_samples.map(Values::scalar).transpose()?;
    let associated_alpha = match (
        tags.photometric.ok_or(INVALID_TIFF)?.scalar()?,
        samples,
        bits,
        extra,
    ) {
        (0 | 1, 1, 1 | 8 | 16, None) | (2, 3, 8 | 16, None) | (2, 4, 8 | 16, None | Some(2)) => {
            false
        }
        (2, 4, 8 | 16, Some(1)) => true,
        _ => return Err(UNSUPPORTED_TIFF),
    };
    let compression = scalar_or(tags.compression, 1)?;
    let predictor = scalar_or(tags.predictor, 1)?;
    if !matches!(compression, 1 | 5 | 32_773)
        || !(predictor == 1 || (predictor == 2 && compression == 5 && bits >= 8))
        || scalar_or(tags.planar, 1)? != 1
        || scalar_or(tags.fill_order, 1)? != 1
        || uniform_value(tags.sample_format, samples, 1)? != 1
        || !(1..=8).contains(&scalar_or(tags.orientation, 1)?)
    {
        return Err(UNSUPPORTED_TIFF);
    }
    // The decoder reads this optional tag even when the image does not use YCbCr.
    if tags
        .chroma_subsampling
        .is_some_and(|value| value.len() != 2)
    {
        return Err(INVALID_TIFF);
    }

    let rows = scalar_or(tags.rows, height)?;
    if rows == 0 {
        return Err(INVALID_TIFF);
    }
    let strip_count = height.div_ceil(rows);
    if strip_count > MAX_STRIPS {
        return Err(TIFF_LIMIT);
    }
    let packed_row_bytes = (u64::from(width) * u64::from(samples) * u64::from(bits)).div_ceil(8);
    let max_strip_bytes = validate_strips(
        bytes.len(),
        &directory,
        &tags,
        height,
        rows,
        strip_count,
        (compression == 1).then_some(packed_row_bytes),
    )?;

    // The image wrapper expands each 1-bit sample to a full Gray8 byte.
    let raster_bytes = u64::from(width) * u64::from(height) * u64::from(samples * bits.div_ceil(8));
    Ok(TiffInfo {
        dimensions: [width, height],
        raster_bytes,
        max_strip_bytes,
        associated_alpha,
    })
}

fn read_tags<'a>(
    bytes: &'a [u8],
    order: ByteOrder,
    directory: &Range<usize>,
    entries: &'a [[u8; 12]],
) -> Result<Tags<'a>, &'static str> {
    let mut tags = Tags::default();
    for entry in entries {
        let (slot, max_count, allow_long) = match order.short([entry[0], entry[1]]) {
            256 => (&mut tags.width, 1, true),
            257 => (&mut tags.height, 1, true),
            258 => (&mut tags.bits, 4, false),
            259 => (&mut tags.compression, 1, false),
            262 => (&mut tags.photometric, 1, false),
            266 => (&mut tags.fill_order, 1, false),
            273 => (&mut tags.offsets, MAX_STRIPS, true),
            274 => (&mut tags.orientation, 1, false),
            277 => (&mut tags.samples, 1, false),
            278 => (&mut tags.rows, 1, true),
            279 => (&mut tags.byte_counts, MAX_STRIPS, true),
            284 => (&mut tags.planar, 1, false),
            317 => (&mut tags.predictor, 1, false),
            322..=325 => return Err(UNSUPPORTED_TIFF),
            338 => (&mut tags.extra_samples, 1, false),
            339 => (&mut tags.sample_format, 4, false),
            530 => (&mut tags.chroma_subsampling, 2, false),
            _ => continue,
        };
        if slot.is_some() {
            return Err(INVALID_TIFF);
        }
        let item_bytes = match order.short([entry[2], entry[3]]) {
            3 => 2,
            4 if allow_long => 4,
            _ => return Err(INVALID_TIFF),
        };
        let count = order.long([entry[4], entry[5], entry[6], entry[7]]);
        if count == 0 || count > max_count {
            return Err(INVALID_TIFF);
        }
        let length = count as usize * item_bytes;
        let (data, offset) = if length <= 4 {
            (&entry[8..8 + length], None)
        } else {
            let offset = usize::try_from(order.long([entry[8], entry[9], entry[10], entry[11]]))
                .map_err(|_| INVALID_TIFF)?;
            let range = checked_range(offset, length, bytes.len())?;
            if overlaps(&range, directory) {
                return Err(INVALID_TIFF);
            }
            (&bytes[range], Some(offset))
        };
        *slot = Some(Values {
            data,
            item_bytes,
            order,
            offset,
        });
    }
    Ok(tags)
}

fn scalar_or(values: Option<Values<'_>>, default: u32) -> Result<u32, &'static str> {
    Ok(values.map(Values::scalar).transpose()?.unwrap_or(default))
}

fn uniform_value(
    values: Option<Values<'_>>,
    count: u32,
    default: u32,
) -> Result<u32, &'static str> {
    let Some(values) = values else {
        return Ok(default);
    };
    if values.len() != 1 && values.len() as u32 != count {
        return Err(INVALID_TIFF);
    }
    let mut values = values.iter();
    let first = values.next().ok_or(INVALID_TIFF)?;
    if values.any(|value| value != first) {
        return Err(UNSUPPORTED_TIFF);
    }
    Ok(first)
}

fn validate_strips(
    file_len: usize,
    directory: &Range<usize>,
    tags: &Tags<'_>,
    height: u32,
    rows: u32,
    strip_count: u32,
    uncompressed_row_bytes: Option<u64>,
) -> Result<u64, &'static str> {
    let offsets = tags.offsets.ok_or(INVALID_TIFF)?;
    let counts = tags.byte_counts.ok_or(INVALID_TIFF)?;
    if offsets.len() as u32 != strip_count || counts.len() as u32 != strip_count {
        return Err(INVALID_TIFF);
    }
    let tag_ranges = [tags.bits, tags.sample_format, Some(offsets), Some(counts)]
        .map(|field| field.and_then(Values::external_range));
    let mut total = 0;
    let mut largest = 0;
    let mut rows_left = height;
    for (offset, count) in offsets.iter().zip(counts.iter()) {
        let offset = usize::try_from(offset).map_err(|_| INVALID_TIFF)?;
        let count = usize::try_from(count).map_err(|_| INVALID_TIFF)?;
        let strip = checked_range(offset, count, file_len)?;
        if overlaps(&strip, directory)
            || tag_ranges
                .iter()
                .flatten()
                .any(|range| overlaps(&strip, range))
        {
            return Err(INVALID_TIFF);
        }
        let strip_rows = rows_left.min(rows);
        rows_left -= strip_rows;
        if uncompressed_row_bytes.is_some_and(|row| row * u64::from(strip_rows) != count as u64) {
            return Err(INVALID_TIFF);
        }
        // A repeated offset must not turn a bounded input file into unbounded read work.
        total = usize::checked_add(total, count).ok_or(INVALID_TIFF)?;
        if total > file_len {
            return Err(INVALID_TIFF);
        }
        largest = largest.max(count);
    }
    Ok(largest as u64)
}

fn checked_range(
    offset: usize,
    length: usize,
    file_len: usize,
) -> Result<Range<usize>, &'static str> {
    let end = offset.checked_add(length).ok_or(INVALID_TIFF)?;
    if offset < HEADER_BYTES || length == 0 || end > file_len {
        return Err(INVALID_TIFF);
    }
    Ok(offset..end)
}

fn overlaps(left: &Range<usize>, right: &Range<usize>) -> bool {
    left.start < right.end && right.start < left.end
}

#[cfg(test)]
mod tests {
    use super::*;

    fn short(order: ByteOrder, value: u16) -> [u8; 2] {
        match order {
            ByteOrder::Little => value.to_le_bytes(),
            ByteOrder::Big => value.to_be_bytes(),
        }
    }

    fn long(order: ByteOrder, value: u32) -> [u8; 4] {
        match order {
            ByteOrder::Little => value.to_le_bytes(),
            ByteOrder::Big => value.to_be_bytes(),
        }
    }

    fn short_pair(order: ByteOrder, a: u16, b: u16) -> [u8; 4] {
        let [a0, a1] = short(order, a);
        let [b0, b1] = short(order, b);
        [a0, a1, b0, b1]
    }

    fn entry(order: ByteOrder, tag: u16, value: u16) -> (u16, u16, u32, [u8; 4]) {
        (tag, 3, 1, short_pair(order, value, 0))
    }

    fn file(
        order: ByteOrder,
        before_ifd: &[u8],
        entries: &[(u16, u16, u32, [u8; 4])],
        after_ifd: &[u8],
    ) -> Vec<u8> {
        let mut result = match order {
            ByteOrder::Little => b"II*\0".to_vec(),
            ByteOrder::Big => b"MM\0*".to_vec(),
        };
        result.extend_from_slice(&long(order, (HEADER_BYTES + before_ifd.len()) as u32));
        result.extend_from_slice(before_ifd);
        result.extend_from_slice(&short(order, entries.len() as u16));
        for &(tag, kind, count, value) in entries {
            result.extend_from_slice(&short(order, tag));
            result.extend_from_slice(&short(order, kind));
            result.extend_from_slice(&long(order, count));
            result.extend_from_slice(&value);
        }
        result.extend_from_slice(&long(order, 0));
        result.extend_from_slice(after_ifd);
        result
    }

    #[test]
    fn accepts_out_of_order_strips_in_both_byte_orders() {
        for order in [ByteOrder::Little, ByteOrder::Big] {
            let entries = [
                entry(order, 256, 2),
                entry(order, 257, 3),
                entry(order, 258, 8),
                entry(order, 262, 1),
                (273, 3, 2, short_pair(order, 10, 8)),
                entry(order, 274, 6),
                entry(order, 278, 2),
                (279, 3, 2, short_pair(order, 4, 2)),
            ];
            let bytes = file(order, &[5, 6, 1, 2, 3, 4], &entries, &[]);
            assert_eq!(
                validate(&bytes),
                Ok(TiffInfo {
                    dimensions: [2, 3],
                    raster_bytes: 6,
                    max_strip_bytes: 4,
                    associated_alpha: false,
                })
            );
        }
    }

    #[test]
    fn handles_bilevel_rows_and_does_not_load_the_next_directory() {
        let order = ByteOrder::Big;
        let entries = [
            entry(order, 256, 9),
            entry(order, 257, 1),
            entry(order, 262, 1),
            entry(order, 273, 8),
            (278, 4, 1, long(order, u32::MAX)),
            entry(order, 279, 2),
        ];
        let mut bytes = file(order, &[0xf0, 0x80], &entries, &short(order, 0));
        let next = bytes.len() - 2;
        bytes[next - 4..next].copy_from_slice(&long(order, next as u32));
        assert_eq!(
            validate(&bytes),
            Ok(TiffInfo {
                dimensions: [9, 1],
                raster_bytes: 9,
                max_strip_bytes: 2,
                associated_alpha: false,
            })
        );
    }

    #[test]
    fn recognizes_associated_rgba_with_external_bits_per_sample() {
        let order = ByteOrder::Little;
        let entries = [
            entry(order, 256, 1),
            entry(order, 257, 1),
            (258, 3, 4, long(order, 16)),
            entry(order, 262, 2),
            entry(order, 273, 8),
            entry(order, 277, 4),
            entry(order, 279, 8),
            entry(order, 338, 1),
        ];
        let mut data = [0; 16];
        for bits in data[8..].chunks_exact_mut(2) {
            bits.copy_from_slice(&short(order, 16));
        }
        let bytes = file(order, &data, &entries, &[]);
        assert_eq!(
            validate(&bytes),
            Ok(TiffInfo {
                dimensions: [1, 1],
                raster_bytes: 8,
                max_strip_bytes: 8,
                associated_alpha: true,
            })
        );
    }

    #[test]
    fn rejects_a_short_or_incomplete_strip_and_duplicate_controls() {
        let order = ByteOrder::Little;
        let base = [
            entry(order, 256, 1),
            entry(order, 257, 1),
            entry(order, 258, 16),
            entry(order, 262, 1),
            entry(order, 273, 8),
            entry(order, 279, 2),
        ];
        let bytes = file(order, &[1, 2], &base, &[]);
        assert!(validate(&bytes).is_ok());
        assert_eq!(validate(&bytes[..bytes.len() - 1]), Err(INVALID_TIFF));

        let mut entries = base;
        entries[5] = entry(order, 279, 1);
        assert_eq!(
            validate(&file(order, &[1, 2], &entries, &[])),
            Err(INVALID_TIFF)
        );
        let mut entries = base;
        entries[4] = entry(order, 273, 10);
        assert_eq!(
            validate(&file(order, &[1, 2], &entries, &[])),
            Err(INVALID_TIFF)
        );
        let mut entries = base.to_vec();
        entries.push(entry(order, 256, 1));
        assert_eq!(
            validate(&file(order, &[1, 2], &entries, &[])),
            Err(INVALID_TIFF)
        );
    }
}
