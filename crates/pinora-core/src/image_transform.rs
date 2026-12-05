use serde::{Deserialize, Serialize};

use crate::{
    capture::CapturedImage,
    composition::pixels,
    output::{decode_captured_pixels_reserved, encode_preview},
};

#[derive(Clone, Copy, Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum ImageTransform {
    RotateClockwise,
    RotateCounterclockwise,
    FlipHorizontal,
    FlipVertical,
    Reset,
}

/// An optional horizontal mirror followed by clockwise quarter-turns.
#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ImageOrientation {
    quarter_turns: u8,
    mirrored: bool,
}

impl ImageOrientation {
    pub fn transformed(self, action: ImageTransform) -> Self {
        let turns = self.quarter_turns;
        let (quarter_turns, mirrored) = match action {
            ImageTransform::RotateClockwise => ((turns + 1) % 4, self.mirrored),
            ImageTransform::RotateCounterclockwise => ((turns + 3) % 4, self.mirrored),
            ImageTransform::FlipHorizontal => ((4 - turns) % 4, !self.mirrored),
            ImageTransform::FlipVertical => ((6 - turns) % 4, !self.mirrored),
            ImageTransform::Reset => (0, false),
        };
        Self {
            quarter_turns,
            mirrored,
        }
    }

    pub fn dimensions(self, size: [u32; 2]) -> [u32; 2] {
        if self.swaps_axes() {
            [size[1], size[0]]
        } else {
            size
        }
    }

    pub fn swaps_axes(self) -> bool {
        matches!(self.quarter_turns, 1 | 3)
    }

    pub fn apply(self, image: &CapturedImage, retained: u64) -> Result<CapturedImage, String> {
        let raster = pixels(image.width, image.height)? * 4;
        // Reserve both full-resolution rasters before decoding or allocating.
        let original = decode_captured_pixels_reserved(
            &image.png,
            image.width,
            image.height,
            retained.saturating_add(raster),
        )?;
        let [width, height] = self.dimensions([image.width, image.height]);
        let mut result = Vec::new();
        result
            .try_reserve_exact(raster as usize)
            .map_err(|_| "Could not allocate transformed image")?;
        let source_width = image.width as usize;
        let source_height = image.height as usize;
        for y in 0..height as usize {
            for x in 0..width as usize {
                let (source_x, source_y) = match self.quarter_turns {
                    0 => (x, y),
                    1 => (y, source_height - 1 - x),
                    2 => (source_width - 1 - x, source_height - 1 - y),
                    _ => (source_width - 1 - y, x),
                };
                let source_x = if self.mirrored {
                    source_width - 1 - source_x
                } else {
                    source_x
                };
                let offset = 4 * (source_y * source_width + source_x);
                result.extend_from_slice(&original[offset..offset + 4]);
            }
        }
        drop(original);
        encode_preview(image.source, width, height, result, retained)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{capture::CaptureSource, composition::MAX_SESSION_BYTES};
    use ImageTransform::*;

    #[test]
    fn transforms_non_square_pixels_with_alpha_in_screen_coordinates() {
        let source: Vec<u8> = (1..=6).flat_map(|n| [n, 0, 0, 249 + n]).collect();
        let image = encode_preview(CaptureSource::Region, 3, 2, source.clone(), 0).unwrap();
        let rotated = ImageOrientation::default().transformed(RotateClockwise);
        for (orientation, expected) in [
            (rotated, [4, 1, 5, 2, 6, 3]),
            (rotated.transformed(FlipHorizontal), [1, 4, 2, 5, 3, 6]),
            (rotated.transformed(FlipVertical), [6, 3, 5, 2, 4, 1]),
            (rotated.transformed(Reset), [1, 2, 3, 4, 5, 6]),
            (
                ImageOrientation::default().transformed(RotateCounterclockwise),
                [3, 6, 2, 5, 1, 4],
            ),
        ] {
            let output = orientation.apply(&image, 0).unwrap();
            assert_eq!(
                [output.width, output.height],
                orientation.dimensions([3, 2])
            );
            let pixels =
                decode_captured_pixels_reserved(&output.png, output.width, output.height, 0)
                    .unwrap();
            let expected: Vec<u8> = expected
                .into_iter()
                .flat_map(|n| source[(n - 1) * 4..n * 4].iter().copied())
                .collect();
            assert_eq!(pixels, expected);
        }
        assert!(rotated.apply(&image, MAX_SESSION_BYTES).is_err());
    }
}
