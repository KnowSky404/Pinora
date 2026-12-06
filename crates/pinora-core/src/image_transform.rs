use serde::{Deserialize, Serialize};

use crate::{
    capture::{preview_budget, CapturedImage},
    composition::{pixels, MAX_SESSION_BYTES},
    geometry::PixelRect,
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

#[derive(Clone, Copy, Debug, Deserialize, Eq, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum ColorTextFormat {
    Hex,
    HexLowercase,
    Rgb,
    Hsv,
    Hsi,
    Hsl,
}

impl ColorTextFormat {
    pub fn format(self, [red, green, blue]: [u8; 3]) -> String {
        match self {
            Self::Hex => format!("#{red:02X}{green:02X}{blue:02X}"),
            Self::HexLowercase => format!("#{red:02x}{green:02x}{blue:02x}"),
            Self::Rgb => format!("rgb({red}, {green}, {blue})"),
            Self::Hsv => format_hsv([red, green, blue].map(f64::from)),
            Self::Hsi => format_hsi([red, green, blue].map(f64::from)),
            Self::Hsl => format_hsl([red, green, blue].map(f64::from)),
        }
    }
}

fn hsv_hue([red, green, blue]: [f64; 3], maximum: f64, chroma: f64) -> f64 {
    if chroma == 0.0 {
        0.0
    } else if maximum == red {
        60.0 * (green - blue) / chroma
    } else if maximum == green {
        60.0 * (2.0 + (blue - red) / chroma)
    } else {
        60.0 * (4.0 + (red - green) / chroma)
    }
}

fn format_hsv(rgb @ [red, green, blue]: [f64; 3]) -> String {
    let maximum = red.max(green).max(blue);
    let chroma = maximum - red.min(green).min(blue);
    let saturation = if maximum == 0.0 {
        0.0
    } else {
        chroma / maximum
    };
    format_color_model(
        "hsv",
        "°",
        hsv_hue(rgb, maximum, chroma),
        saturation,
        maximum / 255.0,
    )
}

fn format_hsi([red, green, blue]: [f64; 3]) -> String {
    let sum = red + green + blue;
    let minimum = red.min(green).min(blue);
    let hue = if red == green && green == blue {
        0.0
    } else {
        (3.0_f64.sqrt() * (green - blue)).atan2(2.0 * red - green - blue) * 180.0
            / std::f64::consts::PI
    };
    let saturation = if sum == 0.0 {
        0.0
    } else {
        (sum - 3.0 * minimum) / sum
    };
    format_color_model("hsi", "°", hue, saturation, sum / (3.0 * 255.0))
}

fn format_hsl(rgb @ [red, green, blue]: [f64; 3]) -> String {
    let maximum = red.max(green).max(blue);
    let minimum = red.min(green).min(blue);
    let chroma = maximum - minimum;
    let sum = maximum + minimum;
    let saturation = if chroma == 0.0 {
        0.0
    } else {
        chroma / sum.min(510.0 - sum)
    };
    format_color_model(
        "hsl",
        "deg",
        hsv_hue(rgb, maximum, chroma),
        saturation,
        sum / 510.0,
    )
}

fn round_color_tenth(value: f64) -> f64 {
    let scaled = value * 10.0;
    // Match the midpoint correction in the WebView swatch readout.
    (scaled + 4.0 * f64::EPSILON * scaled.abs()).round() / 10.0
}

fn format_color_model(
    model: &str,
    hue_unit: &str,
    hue: f64,
    saturation: f64,
    level: f64,
) -> String {
    let degrees = round_color_tenth(if hue < 0.0 { hue + 360.0 } else { hue }) % 360.0;
    let saturation = round_color_tenth(saturation * 100.0);
    let level = round_color_tenth(level * 100.0);
    format!("{model}({degrees}{hue_unit}, {saturation}%, {level}%)")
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

/// Copy a rectangle of an already-oriented image at its original pixel scale.
/// `retained` includes the source PNG and other allocations held by the caller.
pub fn crop_captured_image(
    image: &CapturedImage,
    region: PixelRect,
    retained: u64,
) -> Result<CapturedImage, String> {
    if !region.fits(image.width, image.height) {
        return Err("裁剪区域必须非空且完整位于贴图内。".into());
    }
    let crop_bytes = pixels(region.width, region.height)? * 4;
    preview_budget(region.width, region.height, retained)?;
    let original = decode_captured_pixels_reserved(
        &image.png,
        image.width,
        image.height,
        retained.saturating_add(crop_bytes),
    )?;
    let available = MAX_SESSION_BYTES
        .checked_sub(retained)
        .and_then(|bytes| bytes.checked_sub(original.capacity() as u64))
        .filter(|&bytes| bytes >= crop_bytes)
        .ok_or("Capture memory budget exceeded")?;
    let mut cropped = Vec::new();
    cropped
        .try_reserve_exact(crop_bytes as usize)
        .map_err(|_| "无法分配裁剪图像内存。")?;
    if cropped.capacity() as u64 > available {
        return Err("Capture memory budget exceeded".into());
    }

    let source_stride = image.width as usize * 4;
    let crop_stride = region.width as usize * 4;
    let first_pixel = region.y as usize * source_stride + region.x as usize * 4;
    for row in 0..region.height as usize {
        let start = first_pixel + row * source_stride;
        cropped.extend_from_slice(&original[start..start + crop_stride]);
    }
    drop(original);
    encode_preview(image.source, region.width, region.height, cropped, retained)
}

/// Read image-local stored RGB, including the color of transparent pixels.
/// `retained` includes the source PNG and other allocations held by the caller.
pub fn sample_captured_rgb(
    image: &CapturedImage,
    x: u32,
    y: u32,
    retained: u64,
) -> Result<[u8; 3], String> {
    if x >= image.width || y >= image.height {
        return Err("取色坐标必须位于贴图内。".into());
    }
    let rgba = decode_captured_pixels_reserved(&image.png, image.width, image.height, retained)?;
    let index = (y as usize * image.width as usize + x as usize) * 4;
    Ok([rgba[index], rgba[index + 1], rgba[index + 2]])
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::capture::CaptureSource;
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

    #[test]
    fn crop_preserves_exact_rgba_dimensions_and_source() {
        let source: Vec<_> = (0..12)
            .flat_map(|n| [n, 40 + n, 80 + n, n * 23 % 251])
            .collect();
        let mut source = source;
        source[5 * 4 + 3] = 0;
        let image = encode_preview(CaptureSource::Display(7), 4, 3, source.clone(), 0).unwrap();
        let retained = image.png.capacity() as u64;
        let region = PixelRect {
            x: 1,
            y: 1,
            width: 3,
            height: 2,
        };
        let cropped = crop_captured_image(&image, region, retained).unwrap();
        assert!(matches!(cropped.source, CaptureSource::Display(7)));
        assert_eq!([cropped.width, cropped.height], [3, 2]);
        assert_eq!(
            decode_captured_pixels_reserved(&cropped.png, 3, 2, 0).unwrap(),
            [&source[5 * 4..8 * 4], &source[9 * 4..12 * 4]].concat()
        );
        let last = PixelRect {
            x: 3,
            y: 2,
            width: 1,
            height: 1,
        };
        let single = crop_captured_image(&image, last, retained).unwrap();
        assert_eq!(
            decode_captured_pixels_reserved(&single.png, 1, 1, 0).unwrap(),
            &source[11 * 4..12 * 4]
        );
        assert_eq!(
            decode_captured_pixels_reserved(&image.png, 4, 3, 0).unwrap(),
            source
        );
    }

    #[test]
    fn crop_uses_already_rotated_flipped_and_filtered_pixels() {
        let source: Vec<_> = [1, 2, 3, 4, 5, 6]
            .into_iter()
            .flat_map(|n| [n, 20 + n, 40 + n, if n == 5 { 0 } else { 128 }])
            .collect();
        let image = encode_preview(CaptureSource::Region, 3, 2, source, 0).unwrap();
        let appearance = ImageAppearance::default()
            .transformed(RotateClockwise)
            .transformed(FlipHorizontal)
            .transformed(ToggleInvert);
        let oriented = appearance
            .apply(&image, image.png.capacity() as u64)
            .unwrap();
        let region = PixelRect {
            x: 1,
            y: 1,
            width: 1,
            height: 2,
        };
        let cropped =
            crop_captured_image(&oriented, region, oriented.png.capacity() as u64).unwrap();
        assert_eq!([cropped.width, cropped.height], [1, 2]);
        assert_eq!(
            decode_captured_pixels_reserved(&cropped.png, 1, 2, 0).unwrap(),
            [250, 230, 210, 0, 249, 229, 209, 128]
        );
    }

    #[test]
    fn crop_rejects_invalid_bounds_malformed_pixels_and_budget_overflow() {
        let mut image = encode_preview(CaptureSource::Region, 2, 2, vec![9; 16], 0).unwrap();
        let pixel = PixelRect {
            x: 0,
            y: 0,
            width: 1,
            height: 1,
        };
        for region in [
            PixelRect { width: 0, ..pixel },
            PixelRect { height: 0, ..pixel },
            PixelRect { x: 2, ..pixel },
            PixelRect {
                y: 1,
                height: 2,
                ..pixel
            },
            PixelRect {
                x: u32::MAX,
                ..pixel
            },
            PixelRect {
                height: u32::MAX,
                y: 1,
                ..pixel
            },
        ] {
            assert_eq!(
                crop_captured_image(&image, region, 0).err().unwrap(),
                "裁剪区域必须非空且完整位于贴图内。"
            );
        }
        image.width = 3;
        assert!(crop_captured_image(&image, pixel, 0).is_err());
        image.png.clear();
        assert!(crop_captured_image(&image, pixel, 0).is_err());
        image.width = 2048;
        image.height = 2048;
        let remaining = u64::from(image.width) * u64::from(image.height) * 8 + 8 * 1024 * 1024;
        assert_eq!(
            crop_captured_image(&image, pixel, MAX_SESSION_BYTES - remaining)
                .err()
                .unwrap(),
            "Capture memory budget exceeded"
        );
        image.width = u32::MAX;
        image.height = u32::MAX;
        assert_eq!(
            crop_captured_image(&image, pixel, 0).err().unwrap(),
            "Image is empty or exceeds 64 megapixels"
        );
    }

    #[test]
    fn samples_exact_stored_rgb_from_current_rotated_and_filtered_raster() {
        let source = vec![
            3, 4, 5, 255, 6, 7, 8, 128, 9, 10, 11, 255, 12, 13, 14, 1, 15, 16, 17, 0, 18, 19, 20,
            255,
        ];
        let image = encode_preview(CaptureSource::Region, 2, 3, source.clone(), 0).unwrap();
        let image_retained = image.png.capacity() as u64;
        assert_eq!(
            sample_captured_rgb(&image, 0, 2, image_retained).unwrap(),
            [15, 16, 17]
        );
        let current = ImageAppearance::default()
            .transformed(RotateClockwise)
            .transformed(ToggleInvert)
            .apply(&image, image_retained)
            .unwrap();
        let retained = image_retained + current.png.capacity() as u64;
        assert_eq!([current.width, current.height], [3, 2]);
        assert_eq!(
            sample_captured_rgb(&current, 0, 0, retained).unwrap(),
            [240, 239, 238]
        );
        assert_eq!(
            sample_captured_rgb(&current, 1, 1, retained).unwrap(),
            [243, 242, 241]
        );
        assert_eq!(
            sample_captured_rgb(&current, 2, 1, retained).unwrap(),
            [249, 248, 247]
        );
        assert_eq!(
            decode_captured_pixels_reserved(&image.png, 2, 3, retained).unwrap(),
            source
        );
    }

    #[test]
    fn sampling_rejects_outside_coordinates_before_decode_and_checks_decode_budget() {
        let mut image = CapturedImage {
            source: CaptureSource::Region,
            width: 2,
            height: 3,
            png: vec![1, 2, 3],
        };
        for [x, y] in [[2, 0], [0, 3], [u32::MAX, u32::MAX]] {
            assert_eq!(
                sample_captured_rgb(&image, x, y, 0).unwrap_err(),
                "取色坐标必须位于贴图内。"
            );
        }
        assert!(sample_captured_rgb(&image, 0, 0, 0).is_err());
        assert_eq!(
            sample_captured_rgb(&image, 0, 0, MAX_SESSION_BYTES).unwrap_err(),
            "Capture memory budget exceeded"
        );
        image.width = 0;
        assert_eq!(
            sample_captured_rgb(&image, 0, 0, 0).unwrap_err(),
            "取色坐标必须位于贴图内。"
        );
    }

    #[test]
    fn color_text_formats_keep_existing_clipboard_strings_and_wire_values() {
        for (format, wire, expected) in [
            (ColorTextFormat::Hex, "hex", "#00ABFF"),
            (ColorTextFormat::HexLowercase, "hexLowercase", "#00abff"),
            (ColorTextFormat::Rgb, "rgb", "rgb(0, 171, 255)"),
        ] {
            let encoded = serde_json::json!(wire);
            assert_eq!(serde_json::to_value(format).unwrap(), encoded);
            assert_eq!(
                serde_json::from_value::<ColorTextFormat>(encoded).unwrap(),
                format
            );
            assert_eq!(format.format([0, 171, 255]), expected);
        }
        assert!(
            serde_json::from_value::<ColorTextFormat>(serde_json::json!("hex_lowercase")).is_err()
        );
    }

    #[test]
    fn hsv_and_hsi_clipboard_strings_match_the_swatch_readout() {
        for (format, wire) in [(ColorTextFormat::Hsv, "hsv"), (ColorTextFormat::Hsi, "hsi")] {
            let encoded = serde_json::json!(wire);
            assert_eq!(serde_json::to_value(format).unwrap(), encoded);
            assert_eq!(
                serde_json::from_value::<ColorTextFormat>(encoded).unwrap(),
                format
            );
        }
        for (rgb, hsv, hsi) in [
            ([0, 0, 0], "0°, 0%, 0%", "0°, 0%, 0%"),
            ([128, 128, 128], "0°, 0%, 50.2%", "0°, 0%, 50.2%"),
            ([255, 255, 255], "0°, 0%, 100%", "0°, 0%, 100%"),
            ([255, 0, 0], "0°, 100%, 100%", "0°, 100%, 33.3%"),
            ([255, 255, 0], "60°, 100%, 100%", "60°, 100%, 66.7%"),
            ([0, 255, 0], "120°, 100%, 100%", "120°, 100%, 33.3%"),
            ([0, 255, 255], "180°, 100%, 100%", "180°, 100%, 66.7%"),
            ([0, 0, 255], "240°, 100%, 100%", "240°, 100%, 33.3%"),
            ([255, 0, 255], "300°, 100%, 100%", "300°, 100%, 66.7%"),
            ([255, 0, 1], "359.8°, 100%, 100%", "359.8°, 100%, 33.5%"),
            ([200, 51, 19], "10.6°, 90.5%, 78.4%", "9.5°, 78.9%, 35.3%"),
            ([12, 150, 82], "150.4°, 92%, 58.8%", "150.5°, 85.2%, 31.9%"),
            ([12, 51, 255], "230.4°, 95.3%, 100%", "231.4°, 88.7%, 41.6%"),
        ] {
            assert_eq!(
                ColorTextFormat::Hsv.format(rgb),
                format!("hsv({hsv})"),
                "{rgb:?}"
            );
            assert_eq!(
                ColorTextFormat::Hsi.format(rgb),
                format!("hsi({hsi})"),
                "{rgb:?}"
            );
        }
    }

    #[test]
    fn color_text_rounds_decimal_midpoints_upward_and_wraps_hue() {
        for (rgb, hsv, hsi) in [
            (
                [17, 12, 252],
                "hsv(241.3°, 95.2%, 98.8%)",
                "hsi(241°, 87.2%, 36.7%)",
            ),
            (
                [191, 240, 171],
                "hsv(102.6°, 28.8%, 94.1%)",
                "hsi(103.6°, 14.8%, 78.7%)",
            ),
            (
                [84, 107, 49],
                "hsv(83.8°, 54.2%, 42%)",
                "hsi(83.2°, 38.8%, 31.4%)",
            ),
        ] {
            assert_eq!(ColorTextFormat::Hsv.format(rgb), hsv);
            assert_eq!(ColorTextFormat::Hsi.format(rgb), hsi);
        }
        assert_eq!(
            format_color_model("hsv", "°", -0.05, 0.0, 1.0),
            "hsv(0°, 0%, 100%)"
        );
        assert_eq!(
            format_color_model("hsi", "°", 359.95, 0.0, 1.0),
            "hsi(0°, 0%, 100%)"
        );
    }

    #[test]
    fn hsl_formats_css_hues_saturation_and_lightness() {
        let wire = serde_json::json!("hsl");
        assert_eq!(serde_json::to_value(ColorTextFormat::Hsl).unwrap(), wire);
        assert_eq!(
            serde_json::from_value::<ColorTextFormat>(wire).unwrap(),
            ColorTextFormat::Hsl
        );
        for (rgb, css) in [
            ([0, 0, 0], "hsl(0deg, 0%, 0%)"),
            ([128, 128, 128], "hsl(0deg, 0%, 50.2%)"),
            ([255, 255, 255], "hsl(0deg, 0%, 100%)"),
            ([1, 0, 0], "hsl(0deg, 100%, 0.2%)"),
            ([254, 255, 255], "hsl(180deg, 100%, 99.8%)"),
            ([255, 0, 1], "hsl(359.8deg, 100%, 50%)"),
            ([17, 12, 252], "hsl(241.3deg, 97.6%, 51.8%)"),
            ([191, 240, 171], "hsl(102.6deg, 69.7%, 80.6%)"),
            ([84, 107, 49], "hsl(83.8deg, 37.2%, 30.6%)"),
            ([81, 80, 79], "hsl(30deg, 1.3%, 31.4%)"),
            ([176, 175, 174], "hsl(30deg, 1.3%, 68.6%)"),
        ] {
            assert_eq!(ColorTextFormat::Hsl.format(rgb), css, "{rgb:?}");
        }
        assert_eq!(
            format_color_model("hsl", "deg", -0.05, 0.0, 1.0),
            "hsl(0deg, 0%, 100%)"
        );
    }
}
