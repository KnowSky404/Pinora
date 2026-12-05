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
    ToggleGrayscale,
    ToggleInvert,
}

/// An optional horizontal mirror followed by clockwise quarter-turns.
#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ImageOrientation {
    quarter_turns: u8,
    mirrored: bool,
}

impl ImageOrientation {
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
}

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
struct ImageColorFilters {
    grayscale: bool,
    inverted: bool,
}

impl ImageColorFilters {
    fn apply(self, mut rgb: [u8; 3]) -> [u8; 3] {
        if self.grayscale {
            // Match the sRGB weights of the grayscale filter used by the WebView.
            let [red, green, blue] = rgb.map(u32::from);
            let gray = ((2126 * red + 7152 * green + 722 * blue + 5000) / 10_000) as u8;
            rgb = [gray; 3];
        }
        if self.inverted {
            rgb = rgb.map(|value| 255 - value);
        }
        rgb
    }
}

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ImageAppearance {
    pub orientation: ImageOrientation,
    color_filters: ImageColorFilters,
}

impl ImageAppearance {
    pub fn transformed(mut self, action: ImageTransform) -> Self {
        let orientation = &mut self.orientation;
        let turns = orientation.quarter_turns;
        match action {
            ImageTransform::RotateClockwise => orientation.quarter_turns = (turns + 1) % 4,
            ImageTransform::RotateCounterclockwise => orientation.quarter_turns = (turns + 3) % 4,
            ImageTransform::FlipHorizontal => {
                orientation.quarter_turns = (4 - turns) % 4;
                orientation.mirrored = !orientation.mirrored;
            }
            ImageTransform::FlipVertical => {
                orientation.quarter_turns = (6 - turns) % 4;
                orientation.mirrored = !orientation.mirrored;
            }
            ImageTransform::Reset => *orientation = ImageOrientation::default(),
            ImageTransform::ToggleGrayscale => {
                self.color_filters.grayscale = !self.color_filters.grayscale;
            }
            ImageTransform::ToggleInvert => {
                self.color_filters.inverted = !self.color_filters.inverted;
            }
        }
        self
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
        let [width, height] = self.orientation.dimensions([image.width, image.height]);
        let mut result = Vec::new();
        result
            .try_reserve_exact(raster as usize)
            .map_err(|_| "Could not allocate transformed image")?;
        let source_width = image.width as usize;
        let source_height = image.height as usize;
        for y in 0..height as usize {
            for x in 0..width as usize {
                let (source_x, source_y) = match self.orientation.quarter_turns {
                    0 => (x, y),
                    1 => (y, source_height - 1 - x),
                    2 => (source_width - 1 - x, source_height - 1 - y),
                    _ => (source_width - 1 - y, x),
                };
                let source_x = if self.orientation.mirrored {
                    source_width - 1 - source_x
                } else {
                    source_x
                };
                let offset = 4 * (source_y * source_width + source_x);
                let rgba = &original[offset..offset + 4];
                result.extend_from_slice(&self.color_filters.apply([rgba[0], rgba[1], rgba[2]]));
                result.push(rgba[3]);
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
        let rotated = ImageAppearance::default().transformed(RotateClockwise);
        for (appearance, expected) in [
            (rotated, [4, 1, 5, 2, 6, 3]),
            (rotated.transformed(FlipHorizontal), [1, 4, 2, 5, 3, 6]),
            (rotated.transformed(FlipVertical), [6, 3, 5, 2, 4, 1]),
            (rotated.transformed(Reset), [1, 2, 3, 4, 5, 6]),
            (
                ImageAppearance::default().transformed(RotateCounterclockwise),
                [3, 6, 2, 5, 1, 4],
            ),
        ] {
            let output = appearance.apply(&image, 0).unwrap();
            assert_eq!(
                [output.width, output.height],
                appearance.orientation.dimensions([3, 2])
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

    #[test]
    fn applies_color_filters_to_rgb_only_and_keeps_the_source_reversible() {
        let source = vec![255, 0, 0, 0, 0, 255, 0, 128, 0, 0, 255, 255];
        let image = encode_preview(CaptureSource::Region, 3, 1, source.clone(), 0).unwrap();
        let original = ImageAppearance::default();
        let grayscale = original.transformed(ToggleGrayscale);
        let inverted = original.transformed(ToggleInvert);
        let both = grayscale.transformed(ToggleInvert);
        for (appearance, expected) in [
            (
                grayscale,
                [54, 54, 54, 0, 182, 182, 182, 128, 18, 18, 18, 255],
            ),
            (
                inverted,
                [0, 255, 255, 0, 255, 0, 255, 128, 255, 255, 0, 255],
            ),
            (
                both,
                [201, 201, 201, 0, 73, 73, 73, 128, 237, 237, 237, 255],
            ),
            (
                both.transformed(RotateClockwise),
                [201, 201, 201, 0, 73, 73, 73, 128, 237, 237, 237, 255],
            ),
        ] {
            let output = appearance.apply(&image, 0).unwrap();
            assert_eq!(
                [output.width, output.height],
                appearance.orientation.dimensions([3, 1])
            );
            assert_eq!(
                decode_captured_pixels_reserved(&output.png, output.width, output.height, 0)
                    .unwrap(),
                expected
            );
        }
        assert_eq!(grayscale.transformed(ToggleGrayscale), original);
        assert_eq!(both.transformed(ToggleGrayscale), inverted);
        assert_eq!(both.transformed(RotateClockwise).transformed(Reset), both);
        assert_eq!(
            decode_captured_pixels_reserved(&image.png, 3, 1, 0).unwrap(),
            source
        );
        assert_eq!(
            serde_json::to_value(both).unwrap(),
            serde_json::json!({
                "orientation": { "quarterTurns": 0, "mirrored": false },
                "colorFilters": { "grayscale": true, "inverted": true }
            })
        );
    }
}
