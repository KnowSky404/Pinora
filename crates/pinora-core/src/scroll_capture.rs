//! Conservative vertical stitching of a fixed, native-pixel screen region.

use std::hash::{DefaultHasher, Hasher};

const MIN_HEIGHT: u32 = 32;
const MAX_DIMENSION: u32 = 16_384;
const MAX_PIXELS: u64 = 16_000_000;
const MAX_BYTES: usize = MAX_PIXELS as usize * 4;
const MAX_FRAMES: u32 = 128;
const MIN_OVERLAP: usize = 16;
const DISTINCT_ROWS: usize = 4;
const PROBE_COLUMNS: usize = 16;
const PROBE_ROWS: usize = 36;
const COLOR_TOLERANCE: u8 = 6;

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
    last_frame: Option<Vec<u8>>,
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
            last_frame: None,
        })
    }

    pub fn append(&mut self, rgba: Vec<u8>) -> Result<ScrollFrame, &'static str> {
        let row_bytes = self.width as usize * 4;
        let frame_bytes = row_bytes * self.frame_height as usize;
        if rgba.len() != frame_bytes || rgba.capacity() > MAX_BYTES {
            return Err("滚动选区像素数据发生变化。");
        }
        let previous = self
            .last_frame
            .as_deref()
            .unwrap_or(&self.rgba[self.rgba.len() - frame_bytes..]);
        if previous == rgba
            || previous
                .chunks_exact(4)
                .zip(rgba.chunks_exact(4))
                .all(|(left, right)| left[..3] == right[..3])
        {
            return Ok(ScrollFrame::Unchanged);
        }

        let rows = row_hashes(&rgba, row_bytes);
        let minimum = (self.frame_height as usize).div_ceil(4).max(MIN_OVERLAP);
        let mut prefixes = vec![0; rows.len()];
        if overlap(&rows, &self.last_rows, minimum, &mut prefixes) != Overlap::None {
            return Ok(ScrollFrame::Unmatched);
        }
        let overlap_rows = match overlap(&self.last_rows, &rows, minimum, &mut prefixes) {
            Overlap::Unique(count) if count < rows.len() => {
                let bytes = count * row_bytes;
                if previous[frame_bytes - bytes..] != rgba[..bytes] {
                    return Ok(ScrollFrame::Unmatched);
                }
                count
            }
            Overlap::None => {
                let previous = FrameView::new(previous, row_bytes);
                let current = FrameView::new(&rgba, row_bytes);
                let Some(count) = tolerant_overlap(previous, current, minimum) else {
                    return Ok(ScrollFrame::Unmatched);
                };
                if count == rows.len() {
                    return Ok(ScrollFrame::Unchanged);
                }
                count
            }
            _ => return Ok(ScrollFrame::Unmatched),
        };
        let overlap_bytes = overlap_rows * row_bytes;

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
        // Tolerated differences in overlapping rows stay as originally captured.
        // Keep the actual last viewport when it is no longer the result's tail.
        self.last_frame = (self.rgba[self.rgba.len() - frame_bytes..] != rgba).then_some(rgba);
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
        (self.rgba.capacity()
            + self.last_rows.capacity() * size_of::<u64>()
            + self.last_frame.as_ref().map_or(0, Vec::capacity)) as u64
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

#[derive(Clone, Copy)]
struct FrameView<'a> {
    pixels: &'a [u8],
    row_bytes: usize,
    rows: usize,
}

impl<'a> FrameView<'a> {
    fn new(pixels: &'a [u8], row_bytes: usize) -> Self {
        Self {
            pixels,
            row_bytes,
            rows: pixels.len() / row_bytes,
        }
    }

    fn row(self, index: usize) -> &'a [u8] {
        &self.pixels[index * self.row_bytes..(index + 1) * self.row_bytes]
    }
}

fn probes(length: usize, limit: usize) -> impl Iterator<Item = usize> {
    let count = length.min(limit);
    (0..count).map(move |index| (2 * index + 1) * length / (2 * count))
}

fn rgb_difference(left: &[u8], right: &[u8]) -> u8 {
    left[0]
        .abs_diff(right[0])
        .max(left[1].abs_diff(right[1]))
        .max(left[2].abs_diff(right[2]))
}

fn changed_pixels(left: &[u8], right: &[u8]) -> usize {
    left.chunks_exact(4)
        .zip(right.chunks_exact(4))
        .filter(|(a, b)| rgb_difference(a, b) > COLOR_TOLERANCE)
        .count()
}

fn probe_score(
    previous: FrameView<'_>,
    current: FrameView<'_>,
    columns: &[usize],
    shift: isize,
) -> Option<usize> {
    let overlap = previous.rows - shift.unsigned_abs();
    let left_start = shift.max(0) as usize;
    let right_start = (-shift).max(0) as usize;
    let mut bad = 0;
    let mut cost = 0;
    for row in probes(overlap, PROBE_ROWS) {
        let left = previous.row(left_start + row);
        let right = current.row(right_start + row);
        for &column in columns {
            let offset = column * 4;
            let difference = rgb_difference(&left[offset..], &right[offset..]);
            bad += usize::from(difference > COLOR_TOLERANCE);
            cost += usize::from(difference.min(48));
        }
    }
    let count = overlap.min(PROBE_ROWS) * columns.len();
    (bad * 100 <= count * 12).then_some(cost * 1024 / count)
}

fn probe_has_details(
    previous: FrameView<'_>,
    current: FrameView<'_>,
    columns: &[usize],
    shift: isize,
) -> bool {
    let overlap = previous.rows - shift.unsigned_abs();
    let left_start = shift.max(0) as usize;
    let right_start = (-shift).max(0) as usize;
    let mut profiles = probes(overlap, PROBE_ROWS)
        .map(|row| {
            RowProfile::new(
                previous.row(left_start + row),
                current.row(right_start + row),
                columns,
            )
        })
        .filter(|profile| profile.matched.count_ones() >= 2);
    profiles
        .next()
        .is_some_and(|anchor| profiles.any(|profile| anchor.differs(&profile)))
}

fn tolerant_overlap(
    previous: FrameView<'_>,
    current: FrameView<'_>,
    minimum: usize,
) -> Option<usize> {
    let columns: Vec<_> = probes(previous.row_bytes / 4, PROBE_COLUMNS).collect();
    // Probe some shorter overlaps as competitors. A step just beyond the
    // admissible range must not be mistaken for a nearby smaller step.
    let max_shift = (previous.rows - minimum / 2) as isize;
    let mut best = None;
    let mut best_cost = usize::MAX;
    let mut runner_up = usize::MAX;
    // Check no motion and upward movement alongside downward candidates.
    // Only compare a bounded set of pixels per offset, then verify the winner
    // against the full overlap before modifying the stitched image.
    for shift in -max_shift..=max_shift {
        let Some(cost) = probe_score(previous, current, &columns, shift) else {
            continue;
        };
        if cost >= runner_up
            || (shift != 0 && !probe_has_details(previous, current, &columns, shift))
        {
            continue;
        }
        if cost < best_cost {
            runner_up = best_cost;
            best_cost = cost;
            best = Some(shift);
        } else {
            runner_up = runner_up.min(cost);
        }
    }
    let shift = best?.try_into().ok()?;
    // Costs use units of 1/1024 of a color step.
    if previous.rows - shift < minimum || runner_up - best_cost < 512 {
        return None;
    }
    if shift == 0 {
        return verified_stationary(previous, current).then_some(previous.rows);
    }
    (verified_overlap(previous, current, &columns, shift)
        && !has_fixed_footer(previous, current, shift))
    .then_some(previous.rows - shift)
}

fn verified_stationary(previous: FrameView<'_>, current: FrameView<'_>) -> bool {
    let width = previous.row_bytes / 4;
    let mut changed = 0;
    let mut changed_rows = 0;
    for row in 0..previous.rows {
        let count = changed_pixels(previous.row(row), current.row(row));
        changed += count;
        changed_rows += usize::from(count * 100 > width * 15);
        if changed * 100 > previous.rows * width * 4 || changed_rows * 100 > previous.rows * 8 {
            return false;
        }
    }
    true
}

fn verified_overlap(
    previous: FrameView<'_>,
    current: FrameView<'_>,
    columns: &[usize],
    shift: usize,
) -> bool {
    let overlap = previous.rows - shift;
    let width = previous.row_bytes / 4;
    let mut bad = 0;
    let mut bad_rows = 0;
    let mut distinct = Vec::<RowProfile>::with_capacity(DISTINCT_ROWS);
    let mut first_feature = 0;
    let mut last_feature = 0;
    for row in 0..overlap {
        let left = previous.row(row + shift);
        let right = current.row(row);
        let changed = changed_pixels(left, right);
        bad += changed;
        if changed * 100 > width * 15 {
            bad_rows += 1;
            continue;
        }
        let profile = RowProfile::new(left, right, columns);
        if distinct.is_empty() {
            first_feature = row;
        } else if profile.differs(&distinct[0]) {
            last_feature = row;
        }
        if distinct.len() < DISTINCT_ROWS && distinct.iter().all(|other| profile.differs(other)) {
            distinct.push(profile);
        }
    }
    bad * 100 <= overlap * width * 8
        && bad_rows * 100 <= overlap * 12
        && distinct.len() == DISTINCT_ROWS
        && last_feature.saturating_sub(first_feature) >= overlap / 4
}

fn has_fixed_footer(previous: FrameView<'_>, current: FrameView<'_>, shift: usize) -> bool {
    let width = previous.row_bytes / 4;
    let margin = (width / 32).clamp(1, 16).min(width / 4);
    let body = margin * 4..(width - margin) * 4;
    let body_width = width - margin * 2;
    let mut start = previous.rows;
    // Discarding a stationary footer as ordinary overlap would also discard
    // rows revealed behind it, even when the footer is one flat, white row.
    // A blank margin that also agrees with the scroll offset is safe.
    let boundary = (previous.rows.saturating_sub(128)).max(shift);
    for row in (boundary..previous.rows).rev() {
        let old = &previous.row(row)[body.clone()];
        let fixed = &current.row(row)[body.clone()];
        if changed_pixels(old, fixed) * 100 > body_width * 5 {
            break;
        }
        let moved = &current.row(row - shift)[body.clone()];
        let stable_disagreements = old
            .chunks_exact(4)
            .zip(fixed.chunks_exact(4))
            .zip(moved.chunks_exact(4))
            .filter(|((old, fixed), moved)| {
                rgb_difference(old, fixed) <= COLOR_TOLERANCE && rgb_difference(old, moved) > 16
            })
            .count();
        if stable_disagreements * 100 > body_width * 8 {
            return true;
        }
        start = row;
    }
    if previous.rows - start < 3 {
        return false;
    }
    // A narrower feature, such as footer text, can still be corroborated
    // by a stationary vertical edge inside the trailing strip.
    let required = (body_width / 50).max(2);
    let mut edges = 0;
    for row in start + 1..previous.rows {
        let upper = previous.row(row - 1);
        let lower = previous.row(row);
        let stationary_upper = current.row(row - 1);
        let stationary_lower = current.row(row);
        let moved_upper = current.row(row - 1 - shift);
        let moved_lower = current.row(row - shift);
        for column in margin..width - margin {
            let x = column * 4;
            if rgb_difference(&upper[x..], &lower[x..]) > 24
                && rgb_difference(&upper[x..], &stationary_upper[x..]) <= COLOR_TOLERANCE
                && rgb_difference(&lower[x..], &stationary_lower[x..]) <= COLOR_TOLERANCE
                && (rgb_difference(&upper[x..], &moved_upper[x..]) > 16
                    || rgb_difference(&lower[x..], &moved_lower[x..]) > 16)
            {
                edges += 1;
                if edges >= required {
                    return true;
                }
            }
        }
    }
    false
}

struct RowProfile {
    pixels: [[u8; 3]; PROBE_COLUMNS],
    matched: u16,
}

impl RowProfile {
    fn new(left: &[u8], right: &[u8], columns: &[usize]) -> Self {
        let mut profile = Self {
            pixels: [[0; 3]; PROBE_COLUMNS],
            matched: 0,
        };
        for (index, &column) in columns.iter().enumerate() {
            let offset = column * 4;
            let pixel = &left[offset..offset + 3];
            if rgb_difference(pixel, &right[offset..]) <= COLOR_TOLERANCE {
                profile.pixels[index].copy_from_slice(pixel);
                profile.matched |= 1 << index;
            }
        }
        profile
    }

    fn differs(&self, other: &Self) -> bool {
        let common = self.matched & other.matched;
        (0..PROBE_COLUMNS)
            .filter(|&index| {
                common & (1 << index) != 0
                    && rgb_difference(&self.pixels[index], &other.pixels[index]) > 16
            })
            .take(2)
            .count()
            == 2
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

    fn detailed_image(width: usize, height: usize, start: usize) -> Vec<u8> {
        (start..start + height)
            .flat_map(|row| {
                (0..width).flat_map(move |column| {
                    [
                        ((row * 43 + column * 7) % 251) as u8,
                        ((row * 13 + column * 17) % 241) as u8,
                        ((row * 7 + column * 29) % 239) as u8,
                        255,
                    ]
                })
            })
            .collect()
    }

    fn change_scrollbar(frame: &mut [u8], width: usize) {
        for row in frame.chunks_exact_mut(width * 4) {
            row[(width - 2) * 4..].fill(255);
        }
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
        next[0..32 * 4].fill(255);
        assert_eq!(stitcher.append(next), Ok(ScrollFrame::Unmatched));
        assert_eq!(stitcher.into_rgba(), first);
    }

    #[test]
    fn changed_pixels_and_invalid_frames_do_not_replace_confirmed_rows() {
        let mut stitcher = ScrollStitcher::new(8, 64, image(8, 0, 64)).unwrap();
        let mut changed = image(8, 8, 64);
        changed[..8 * 16 * 4].fill(200);
        assert_eq!(stitcher.append(changed), Ok(ScrollFrame::Unmatched));
        assert!(stitcher.append(image(8, 8, 63)).is_err());
        assert_eq!(stitcher.append(image(8, 8, 64)), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.into_rgba(), image(8, 0, 72));
    }

    #[test]
    fn tolerates_a_changing_scrollbar_and_sparse_noise_without_rewriting_existing_pixels() {
        let width = 64;
        let height = 96;
        let row = width * 4;
        let first = detailed_image(width, height, 0);
        let mut second = detailed_image(width, height, 12);
        change_scrollbar(&mut second, width);
        // A single changed pixel in both the overlap and new content.
        second[row * 23 + 20] ^= 127;
        second[row * 90 + 40] ^= 127;
        let third = detailed_image(width, height, 32);
        let mut stitcher = ScrollStitcher::new(width as u32, height as u32, first.clone()).unwrap();
        assert_eq!(stitcher.append(second.clone()), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.append(second.clone()), Ok(ScrollFrame::Unchanged));
        assert!(stitcher.last_frame.is_some());
        assert_eq!(stitcher.append(third.clone()), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.height(), 128);
        assert_eq!(stitcher.frame_count(), 3);
        let expected = [
            first.as_slice(),
            &second[(height - 12) * row..],
            &third[(height - 20) * row..],
        ]
        .concat();
        assert_eq!(stitcher.into_rgba(), expected);
    }

    #[test]
    fn tolerates_a_short_sticky_header_and_ignores_alpha_in_the_overlap() {
        let width = 64;
        let height = 96;
        let row = width * 4;
        let mut first = detailed_image(width, height, 0);
        let mut next = detailed_image(width, height, 16);
        first[..row * 5].fill(255);
        next[..row * 5].fill(255);
        for pixel in next[row * 6..row * 79].chunks_exact_mut(4) {
            pixel[3] = 239;
        }
        let mut stitcher = ScrollStitcher::new(width as u32, height as u32, first.clone()).unwrap();
        assert_eq!(stitcher.append(next.clone()), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.height(), 112);
        assert_eq!(
            stitcher.into_rgba(),
            [first.as_slice(), &next[row * 80..]].concat()
        );
    }

    #[test]
    fn distinguishes_a_noisy_stationary_viewport_from_one_pixel_of_motion() {
        let width = 96;
        let height = 96;
        let row = width * 4;
        let first = detailed_image(width, height, 0);
        let changed = |mut frame: Vec<u8>| {
            change_scrollbar(&mut frame, width);
            for y in 20..36 {
                frame[y * row + 24..y * row + 28].fill(216);
            }
            frame
        };
        let mut alpha_changed = first.clone();
        for alpha in alpha_changed.iter_mut().skip(3).step_by(4) {
            *alpha = 239;
        }
        let mut stitcher = ScrollStitcher::new(width as u32, height as u32, first.clone()).unwrap();
        assert_eq!(stitcher.append(alpha_changed), Ok(ScrollFrame::Unchanged));
        assert_eq!(
            stitcher.append(changed(first.clone())),
            Ok(ScrollFrame::Unchanged)
        );
        assert_eq!(
            stitcher.append(changed(first.clone())),
            Ok(ScrollFrame::Unchanged)
        );
        assert_eq!(stitcher.height(), height as u32);
        assert_eq!(stitcher.frame_count(), 1);
        let moved = changed(detailed_image(width, height, 1));
        assert_eq!(stitcher.append(moved.clone()), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.height(), height as u32 + 1);
        assert_eq!(
            stitcher.into_rgba(),
            [first.as_slice(), &moved[(height - 1) * row..]].concat()
        );
    }

    #[test]
    fn rejects_stationary_trailing_strips_that_disagree_with_the_scroll() {
        let width = 96;
        let height = 96;
        let row = width * 4;
        let first = detailed_image(width, height, 0);
        let moved = detailed_image(width, height, 12);
        for (strip_height, value) in [(5, 255), (1, 32), (2, 196)] {
            let bottom = (height - strip_height) * row;
            let mut with_footer = first.clone();
            with_footer[bottom..].fill(value);
            let mut next = moved.clone();
            next[bottom..].fill(value);
            let mut stitcher =
                ScrollStitcher::new(width as u32, height as u32, with_footer.clone()).unwrap();
            assert_eq!(stitcher.append(next), Ok(ScrollFrame::Unmatched));
            assert_eq!(stitcher.frame_count(), 1);
            assert_eq!(stitcher.into_rgba(), with_footer);
        }
    }

    #[test]
    fn blank_margins_that_agree_with_the_scroll_stitch_without_losing_rows() {
        let width = 96;
        let height = 96;
        let shift = 12;
        let row = width * 4;
        let mut document = detailed_image(width, height + shift, 0);
        // Both viewports end in white, but the earlier white rows are also
        // present at the matching offset in the following viewport.
        document[(height - 5) * row..height * row].fill(255);
        document[(height + shift - 5) * row..].fill(255);
        let first = document[..height * row].to_vec();
        let mut next = document[shift * row..].to_vec();
        change_scrollbar(&mut next, width);
        let mut stitcher = ScrollStitcher::new(width as u32, height as u32, first).unwrap();
        assert_eq!(stitcher.append(next.clone()), Ok(ScrollFrame::Appended));
        assert_eq!(stitcher.height(), (height + shift) as u32);
        document[height * row..].copy_from_slice(&next[(height - shift) * row..]);
        assert_eq!(stitcher.into_rgba(), document);
    }

    #[test]
    fn noisy_reversed_ambiguous_and_unrelated_frames_still_never_append() {
        let width = 48;
        let height = 80;
        let first = detailed_image(width, height, 27);
        let mut stitcher = ScrollStitcher::new(width as u32, height as u32, first.clone()).unwrap();
        for offset in [16, 130] {
            let mut next = detailed_image(width, height, offset);
            change_scrollbar(&mut next, width);
            assert_eq!(stitcher.append(next), Ok(ScrollFrame::Unmatched));
        }
        assert_eq!(stitcher.into_rgba(), first);

        let repeated = |start| {
            (start..start + height)
                .flat_map(|row| detailed_image(width, 1, row % 20))
                .collect::<Vec<_>>()
        };
        let first = repeated(0);
        let mut next = repeated(10);
        change_scrollbar(&mut next, width);
        let mut stitcher = ScrollStitcher::new(width as u32, height as u32, first.clone()).unwrap();
        assert_eq!(stitcher.append(next), Ok(ScrollFrame::Unmatched));
        assert_eq!(stitcher.into_rgba(), first);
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
