//! Conservative vertical stitching of a fixed, native-pixel screen region.

use std::hash::{DefaultHasher, Hasher};

const MIN_HEIGHT: u32 = 32;
const MAX_DIMENSION: u32 = 16_384;
const MAX_PIXELS: u64 = 16_000_000;
const MAX_BYTES: usize = MAX_PIXELS as usize * 4;
const MAX_FRAMES: u32 = 128;
const MIN_OVERLAP: usize = 16;
const DISTINCT_ROWS: usize = 4;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ScrollFrame {
    Appended,
    Unchanged,
    Unmatched,
    Limit,
}

pub struct ScrollStitcher {
    width: u32,
    frame_height: u32,
    frame_count: u32,
    rgba: Vec<u8>,
    last_rows: Vec<u64>,
}

impl ScrollStitcher {
    pub fn new(width: u32, height: u32, rgba: Vec<u8>) -> Result<Self, &'static str> {
        if width == 0
            || width > MAX_DIMENSION
            || !(MIN_HEIGHT..=MAX_DIMENSION).contains(&height)
            || u64::from(width) * u64::from(height) > MAX_PIXELS
        {
            return Err("滚动选区尺寸超出范围。");
        }
        let row_bytes = width as usize * 4;
        if rgba.len() != row_bytes * height as usize || rgba.capacity() > MAX_BYTES {
            return Err("滚动选区像素数据无效。");
        }
        let last_rows = row_hashes(&rgba, row_bytes);
        Ok(Self {
            width,
            frame_height: height,
            frame_count: 1,
            rgba,
            last_rows,
        })
    }

    pub fn append(&mut self, rgba: Vec<u8>) -> Result<ScrollFrame, &'static str> {
        let row_bytes = self.width as usize * 4;
        let frame_bytes = row_bytes * self.frame_height as usize;
        if rgba.len() != frame_bytes || rgba.capacity() > MAX_BYTES {
            return Err("滚动选区像素数据发生变化。");
        }
        // The last confirmed viewport is always the tail of the result.
        if self.rgba[self.rgba.len() - frame_bytes..] == rgba {
            return Ok(ScrollFrame::Unchanged);
        }

        let rows = row_hashes(&rgba, row_bytes);
        let minimum = (self.frame_height as usize).div_ceil(4).max(MIN_OVERLAP);
        let mut prefixes = vec![0; rows.len()];
        let forward = overlap(&self.last_rows, &rows, minimum, &mut prefixes);
        let Overlap::Unique(overlap_rows) = forward else {
            return Ok(ScrollFrame::Unmatched);
        };
        if overlap_rows == rows.len()
            || overlap(&rows, &self.last_rows, minimum, &mut prefixes) != Overlap::None
        {
            return Ok(ScrollFrame::Unmatched);
        }
        let overlap_bytes = overlap_rows * row_bytes;
        if self.rgba[self.rgba.len() - overlap_bytes..] != rgba[..overlap_bytes] {
            return Ok(ScrollFrame::Unmatched);
        }

        let added = &rgba[overlap_bytes..];
        let max_bytes = (row_bytes * MAX_DIMENSION as usize).min(MAX_BYTES);
        let next_len = self.rgba.len() + added.len();
        if self.frame_count == MAX_FRAMES || next_len > max_bytes {
            return Ok(ScrollFrame::Limit);
        }
        if next_len > self.rgba.capacity() {
            let capacity = (self.rgba.capacity() * 2).clamp(next_len, max_bytes);
            self.rgba
                .try_reserve_exact(capacity - self.rgba.len())
                .map_err(|_| "无法分配滚动截图所需的内存。")?;
        }
        self.rgba.extend_from_slice(added);
        self.last_rows = rows;
        self.frame_count += 1;
        Ok(ScrollFrame::Appended)
    }

    pub fn width(&self) -> u32 {
        self.width
    }

    pub fn height(&self) -> u32 {
        (self.rgba.len() / (self.width as usize * 4)) as u32
    }

    pub fn frame_count(&self) -> u32 {
        self.frame_count
    }

    pub fn retained_bytes(&self) -> u64 {
        (self.rgba.capacity() + self.last_rows.capacity() * size_of::<u64>()) as u64
    }

    pub fn into_rgba(self) -> Vec<u8> {
        self.rgba
    }
}

fn row_hashes(rgba: &[u8], row_bytes: usize) -> Vec<u64> {
    rgba.chunks_exact(row_bytes)
        .map(|row| {
            let mut hasher = DefaultHasher::new();
            hasher.write(row);
            hasher.finish()
        })
        .collect()
}

fn detailed_prefix(rows: &[u64]) -> usize {
    let mut distinct = [0; DISTINCT_ROWS];
    let mut count = 0;
    for (index, &row) in rows.iter().enumerate() {
        if !distinct[..count].contains(&row) {
            distinct[count] = row;
            count += 1;
            if count == DISTINCT_ROWS {
                return index + 1;
            }
        }
    }
    rows.len() + 1
}

#[derive(PartialEq, Eq)]
enum Overlap {
    None,
    Unique(usize),
    Ambiguous,
}

fn overlap(left: &[u64], right: &[u64], minimum: usize, prefixes: &mut [usize]) -> Overlap {
    let minimum = minimum.max(detailed_prefix(right));
    if minimum > right.len() {
        return Overlap::None;
    }
    // The prefix table finds every suffix/prefix alignment in linear time even
    // for uniform rows or repeated content. Full pixels confirm the only match.
    let advance = |mut matched: usize, row: u64, prefixes: &[usize]| {
        while matched > 0 && (matched == right.len() || right[matched] != row) {
            matched = prefixes[matched - 1];
        }
        if right[matched] == row {
            matched += 1;
        }
        matched
    };
    prefixes[0] = 0;
    for index in 1..right.len() {
        prefixes[index] = advance(prefixes[index - 1], right[index], prefixes);
    }
    let longest = left
        .iter()
        .fold(0, |matched, &row| advance(matched, row, prefixes));
    if longest < minimum {
        Overlap::None
    } else if prefixes[longest - 1] >= minimum {
        Overlap::Ambiguous
    } else {
        Overlap::Unique(longest)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn image(width: u32, start: u32, height: u32) -> Vec<u8> {
        (start..start + height)
            .flat_map(|row| {
                (0..width).flat_map(move |column| (row * MAX_DIMENSION + column).to_le_bytes())
            })
            .collect()
    }

    #[test]
    fn appends_only_new_rows_at_native_width_across_multiple_scrolls() {
        let mut stitcher = ScrollStitcher::new(8, 64, image(8, 0, 64)).unwrap();
        assert_eq!(stitcher.append(image(8, 10, 64)), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.append(image(8, 58, 64)), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.width(), 8);
        assert_eq!(stitcher.height(), 122);
        assert_eq!(stitcher.frame_count(), 3);
        assert!(stitcher.retained_bytes() >= 8 * 122 * 4);
        assert_eq!(stitcher.into_rgba(), image(8, 0, 122));
    }

    #[test]
    fn unchanged_reverse_and_missing_overlap_keep_the_latest_valid_viewport() {
        let mut stitcher = ScrollStitcher::new(8, 64, image(8, 40, 64)).unwrap();
        assert_eq!(
            stitcher.append(image(8, 40, 64)),
            Ok(ScrollFrame::Unchanged)
        );
        assert_eq!(
            stitcher.append(image(8, 33, 64)),
            Ok(ScrollFrame::Unmatched)
        );
        assert_eq!(
            stitcher.append(image(8, 89, 64)),
            Ok(ScrollFrame::Unmatched)
        );
        assert_eq!(
            stitcher.append(image(8, 104, 64)),
            Ok(ScrollFrame::Unmatched)
        );
        assert_eq!(stitcher.height(), 64);
        assert_eq!(stitcher.frame_count(), 1);
        assert_eq!(stitcher.append(image(8, 58, 64)), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.into_rgba(), image(8, 40, 82));
    }

    #[test]
    fn rejects_ambiguous_repeated_rows_and_featureless_overlap() {
        let repeated = |start: u32| -> Vec<u8> {
            (start..start + 64)
                .flat_map(|row| (row % 20).to_le_bytes())
                .collect()
        };
        let first = repeated(0);
        let mut stitcher = ScrollStitcher::new(1, 64, first.clone()).unwrap();
        assert_eq!(stitcher.append(repeated(10)), Ok(ScrollFrame::Unmatched));
        assert_eq!(stitcher.into_rgba(), first);

        let first = vec![0; 64 * 4];
        let mut stitcher = ScrollStitcher::new(1, 64, first.clone()).unwrap();
        let mut next = first.clone();
        *next.last_mut().unwrap() = 1;
        assert_eq!(stitcher.append(next), Ok(ScrollFrame::Unmatched));
        assert_eq!(stitcher.into_rgba(), first);
    }

    #[test]
    fn changed_pixels_and_invalid_frames_do_not_replace_confirmed_rows() {
        let mut stitcher = ScrollStitcher::new(8, 64, image(8, 0, 64)).unwrap();
        let mut changed = image(8, 8, 64);
        changed[0] ^= 1;
        assert_eq!(stitcher.append(changed), Ok(ScrollFrame::Unmatched));
        assert!(stitcher.append(image(8, 8, 63)).is_err());
        assert_eq!(stitcher.append(image(8, 8, 64)), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.into_rgba(), image(8, 0, 72));
    }

    #[test]
    fn invalid_sizes_and_output_limits_leave_the_accepted_image_intact() {
        assert!(ScrollStitcher::new(0, 64, Vec::new()).is_err());
        assert!(ScrollStitcher::new(8, MIN_HEIGHT - 1, Vec::new()).is_err());
        assert!(ScrollStitcher::new(MAX_DIMENSION, MAX_DIMENSION, Vec::new()).is_err());
        let first = image(1, 0, MAX_DIMENSION);
        let mut stitcher = ScrollStitcher::new(1, MAX_DIMENSION, first.clone()).unwrap();
        assert_eq!(
            stitcher.append(image(1, 1, MAX_DIMENSION)),
            Ok(ScrollFrame::Limit)
        );
        assert_eq!(stitcher.into_rgba(), first);

        let mut stitcher = ScrollStitcher::new(1, 64, image(1, 0, 64)).unwrap();
        for start in 1..MAX_FRAMES {
            assert_eq!(
                stitcher.append(image(1, start, 64)),
                Ok(ScrollFrame::Appended)
            );
        }
        assert_eq!(
            stitcher.append(image(1, MAX_FRAMES, 64)),
            Ok(ScrollFrame::Limit)
        );
        assert_eq!(stitcher.frame_count(), MAX_FRAMES);
        assert_eq!(stitcher.into_rgba(), image(1, 0, 64 + MAX_FRAMES - 1));
    }
}
