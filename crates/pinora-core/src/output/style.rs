use serde::{Deserialize, Serialize};

use crate::composition::{pixels, MAX_SESSION_BYTES};

use super::{
    apply_rounded_corners,
    corners::{effective_radius, CornerArc, SAMPLES_PER_PIXEL},
    decode_captured_pixels_reserved, opaque_rgb, shadow, CapturedImage,
};

const MAX_BORDER_WIDTH: u16 = 1024;
const DEFAULT_BORDER_COLOR: &str = "#ffffff";
const MAX_SHADOW_WIDTH: u16 = 1024;
const DEFAULT_SHADOW_COLOR: &str = "#000000";
const DEFAULT_SHADOW_OPACITY: u8 = 50;
pub(super) const BUDGET_EXCEEDED: &str = "Capture memory budget exceeded";

#[derive(Clone, Debug, PartialEq, Eq, Deserialize, Serialize)]
#[serde(default, rename_all = "camelCase", deny_unknown_fields)]
pub struct OutputBorder {
    pub width: u16,
    pub color: String,
}

impl Default for OutputBorder {
    fn default() -> Self {
        Self {
            width: 0,
            color: DEFAULT_BORDER_COLOR.into(),
        }
    }
}

impl OutputBorder {
    pub fn validate(&self) -> Result<(), &'static str> {
        self.validated_color().map(|_| ())
    }

    pub fn is_default(&self) -> bool {
        self.width == 0 && self.color == DEFAULT_BORDER_COLOR
    }

    fn validated_color(&self) -> Result<[u8; 3], &'static str> {
        if self.width > MAX_BORDER_WIDTH {
            return Err("导出边框宽度须在 0 到 1024 像素之间。");
        }
        parse_rgb(&self.color).ok_or("导出边框颜色必须使用 #RRGGBB 格式。")
    }
}

#[derive(Clone, Debug, PartialEq, Eq, Deserialize, Serialize)]
#[serde(default, rename_all = "camelCase", deny_unknown_fields)]
pub struct OutputShadow {
    pub width: u16,
    pub color: String,
    pub opacity: u8,
}

impl Default for OutputShadow {
    fn default() -> Self {
        Self {
            width: 0,
            color: DEFAULT_SHADOW_COLOR.into(),
            opacity: DEFAULT_SHADOW_OPACITY,
        }
    }
}

impl OutputShadow {
    pub fn validate(&self) -> Result<(), &'static str> {
        self.validated_color().map(|_| ())
    }

    pub fn is_default(&self) -> bool {
        self.width == 0
            && self.color == DEFAULT_SHADOW_COLOR
            && self.opacity == DEFAULT_SHADOW_OPACITY
    }

    fn effective_width(&self) -> u16 {
        if self.opacity == 0 {
            0
        } else {
            self.width
        }
    }

    fn validated_color(&self) -> Result<[u8; 3], &'static str> {
        if self.width > MAX_SHADOW_WIDTH {
            return Err("导出阴影宽度须在 0 到 1024 像素之间。");
        }
        if self.opacity > 100 {
            return Err("导出阴影不透明度须在 0 到 100 之间。");
        }
        parse_rgb(&self.color).ok_or("导出阴影颜色必须使用 #RRGGBB 格式。")
    }
}

fn parse_rgb(color: &str) -> Option<[u8; 3]> {
    let digits = color.strip_prefix('#').filter(|digits| {
        digits.len() == 6 && digits.bytes().all(|digit| digit.is_ascii_hexdigit())
    })?;
    let [_, red, green, blue] = u32::from_str_radix(digits, 16).ok()?.to_be_bytes();
    Some([red, green, blue])
}

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct ExportStyle {
    pub corner_radius: u16,
    pub border: OutputBorder,
    pub shadow: OutputShadow,
    pub background: Option<ExportBackground>,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ExportBackground {
    pub color: [u8; 3],
}

impl ExportStyle {
    pub fn is_identity(&self) -> bool {
        self.corner_radius == 0
            && self.border.width == 0
            && self.shadow.effective_width() == 0
            && self.background.is_none()
    }
}

pub struct ExportPixels {
    pub rgba: Vec<u8>,
    pub width: u32,
    pub height: u32,
    pub encoding_reserved: u64,
}

/// Decode an output-only raster under the capture budget and apply export styling.
pub fn prepare_export_pixels(
    image: &CapturedImage,
    retained: u64,
    style: &ExportStyle,
) -> Result<ExportPixels, String> {
    let border_color = style.border.validated_color()?;
    let shadow_color = style.shadow.validated_color()?;
    let padding = style.border.width;
    let shadow_width = style.shadow.effective_width();
    let [width, height] = expanded_dimensions([image.width, image.height], padding)?;
    let output_dimensions = expanded_dimensions([width, height], shadow_width)?;
    let source_bytes = pixels(image.width, image.height)? * 4;
    let bordered_bytes = pixels(width, height)? * 4;
    let output_pixels = pixels(output_dimensions[0], output_dimensions[1])?;
    if padding != 0 && retained.saturating_add(source_bytes + bordered_bytes) > MAX_SESSION_BYTES {
        return Err(BUDGET_EXCEEDED.into());
    }
    // Shadow generation keeps the styled source and one mask with the final RGBA buffer.
    if shadow_width != 0
        && retained.saturating_add(bordered_bytes + output_pixels * 5) > MAX_SESSION_BYTES
    {
        return Err(BUDGET_EXCEEDED.into());
    }
    let mut rgba =
        decode_captured_pixels_reserved(&image.png, image.width, image.height, retained)?;
    if padding == 0 {
        apply_rounded_corners(&mut rgba, width, height, style.corner_radius)?;
    } else {
        let source_retained = retained.saturating_add(rgba.capacity() as u64);
        if source_retained.saturating_add(bordered_bytes) > MAX_SESSION_BYTES {
            return Err(BUDGET_EXCEEDED.into());
        }
        let mut expanded = Vec::new();
        expanded
            .try_reserve_exact(bordered_bytes as usize)
            .map_err(|_| "无法分配导出图像内存。")?;
        if source_retained.saturating_add(expanded.capacity() as u64) > MAX_SESSION_BYTES {
            return Err(BUDGET_EXCEEDED.into());
        }
        let padding = padding as usize;
        fill_bordered_raster(&mut expanded, &rgba, width as usize, padding, border_color);
        rgba = expanded;
        let radius = effective_radius(image.width, image.height, style.corner_radius);
        if radius > 0 {
            round_bordered_corners(
                &mut rgba,
                width as usize,
                height as usize,
                padding,
                radius,
                border_color,
            );
        }
    }
    if shadow_width != 0 {
        rgba = shadow::render(
            &rgba,
            [width, height],
            output_dimensions,
            shadow_width,
            shadow_color,
            style.shadow.opacity,
            retained.saturating_add(rgba.capacity() as u64),
        )?;
    }
    if let Some(background) = style.background {
        for pixel in rgba.chunks_exact_mut(4) {
            if pixel[3] != 255 {
                let rgb = opaque_rgb(pixel, background.color);
                pixel[..3].copy_from_slice(&rgb);
                pixel[3] = 255;
            }
        }
    }
    let encoding_reserved = retained
        .checked_add(rgba.capacity().saturating_sub(rgba.len()) as u64)
        .ok_or(BUDGET_EXCEEDED)?;
    Ok(ExportPixels {
        rgba,
        width: output_dimensions[0],
        height: output_dimensions[1],
        encoding_reserved,
    })
}

fn expanded_dimensions([width, height]: [u32; 2], padding: u16) -> Result<[u32; 2], &'static str> {
    let extra = u32::from(padding) * 2;
    Ok([
        width
            .checked_add(extra)
            .ok_or("Invalid output dimensions")?,
        height
            .checked_add(extra)
            .ok_or("Invalid output dimensions")?,
    ])
}

fn fill_bordered_raster(
    rgba: &mut Vec<u8>,
    source: &[u8],
    width: usize,
    padding: usize,
    [red, green, blue]: [u8; 3],
) {
    let stride = width * 4;
    let padding_bytes = padding * 4;
    let source_stride = stride - padding_bytes * 2;
    for _ in 0..width {
        rgba.extend_from_slice(&[red, green, blue, 255]);
    }
    for _ in 1..padding {
        rgba.extend_from_within(..stride);
    }
    for row in source.chunks_exact(source_stride) {
        rgba.extend_from_within(..padding_bytes);
        rgba.extend_from_slice(row);
        rgba.extend_from_within(..padding_bytes);
    }
    for _ in 0..padding {
        rgba.extend_from_within(..stride);
    }
}

fn round_bordered_corners(
    rgba: &mut [u8],
    width: usize,
    height: usize,
    padding: usize,
    radius: usize,
    color: [u8; 3],
) {
    // The original and expanded arcs have the same center.
    let outer_radius = radius + padding;
    let inner_arc = CornerArc::new(radius);
    let outer_arc = CornerArc::new(outer_radius);
    for y in 0..outer_radius {
        for x in 0..outer_radius {
            let dx = outer_radius - x;
            let dy = outer_radius - y;
            let original = inner_arc.coverage(dx, dy);
            if original == SAMPLES_PER_PIXEL {
                continue;
            }
            let outer = outer_arc.coverage(dx, dy);
            let border_alpha = 255 * (outer - original);
            for row in [y, height - 1 - y] {
                for column in [x, width - 1 - x] {
                    let offset = (row * width + column) * 4;
                    blend_corner(&mut rgba[offset..offset + 4], original, border_alpha, color);
                }
            }
        }
    }
}

fn blend_corner(pixel: &mut [u8], original: u32, border_alpha: u32, border: [u8; 3]) {
    // Mix the disjoint inner and border areas in premultiplied space.
    let original_alpha = u32::from(pixel[3]) * original;
    let sum = original_alpha + border_alpha;
    let alpha = (sum + SAMPLES_PER_PIXEL / 2) / SAMPLES_PER_PIXEL;
    if alpha == 0 {
        pixel.fill(0);
        return;
    }
    for (channel, border) in pixel[..3].iter_mut().zip(border) {
        let premultiplied = u32::from(*channel) * original_alpha + u32::from(border) * border_alpha;
        *channel = ((premultiplied + sum / 2) / sum) as u8;
    }
    pixel[3] = alpha as u8;
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{capture::CaptureSource, output::encode_preview};

    fn pixel(rgba: &[u8], width: usize, x: usize, y: usize) -> &[u8] {
        let offset = (y * width + x) * 4;
        &rgba[offset..offset + 4]
    }

    #[test]
    fn validates_strict_border_settings() {
        let default = OutputBorder::default();
        assert!(default.is_default());
        assert_eq!(serde_json::from_str::<OutputBorder>("{}").unwrap(), default);
        assert!(
            serde_json::from_str::<OutputBorder>(r##"{"color":"#ffffff","extra":1}"##).is_err()
        );
        for color in ["#fff", "#ff112200", " #abcdef", "#aab+ff", "#ffffé"] {
            assert!(OutputBorder {
                width: 1,
                color: color.into()
            }
            .validate()
            .is_err());
        }
        let border = OutputBorder {
            width: 1024,
            color: "#Ab10Ef".into(),
        };
        assert_eq!(border.validated_color().unwrap(), [171, 16, 239]);
        assert!(OutputBorder {
            width: 1025,
            ..border
        }
        .validate()
        .is_err());
    }

    #[test]
    fn border_grows_outward_without_changing_source_pixels() {
        let source = [8, 10, 12, 0, 14, 16, 18, 128, 20, 22, 24, 255];
        let image = encode_preview(CaptureSource::Desktop, 3, 1, source.to_vec(), 0).unwrap();
        let style = ExportStyle {
            corner_radius: 88,
            border: OutputBorder {
                width: 2,
                color: "#ABCDeF".into(),
            },
            ..ExportStyle::default()
        };
        let output = prepare_export_pixels(&image, image.png.capacity() as u64, &style).unwrap();
        assert_eq!((output.width, output.height), (7, 5));
        let border = [171, 205, 239, 255];
        for y in 0..5 {
            for x in 0..7 {
                let observed = pixel(&output.rgba, 7, x, y);
                if y == 2 && (2..5).contains(&x) {
                    assert_eq!(observed, &source[(x - 2) * 4..(x - 1) * 4]);
                } else {
                    assert_eq!(observed, border);
                }
            }
        }
    }

    #[test]
    fn rounded_border_partitions_inner_alpha_and_leaves_transparent_interior_intact() {
        let mut source = [250, 40, 20, 128].repeat(12 * 12);
        source[(3 * 12) * 4..(3 * 12) * 4 + 4].copy_from_slice(&[255, 0, 1, 0]);
        source[(6 * 12 + 6) * 4..(6 * 12 + 6) * 4 + 4].copy_from_slice(&[1, 2, 3, 0]);
        let image = encode_preview(CaptureSource::Desktop, 12, 12, source, 0).unwrap();
        let style = ExportStyle {
            corner_radius: 6,
            border: OutputBorder {
                width: 2,
                color: "#0a5ad2".into(),
            },
            ..ExportStyle::default()
        };
        let output = prepare_export_pixels(&image, image.png.capacity() as u64, &style).unwrap();
        let at = |x, y| pixel(&output.rgba, 16, x, y);
        assert_eq!(at(0, 0), [0; 4]);
        assert_eq!(at(8, 8), [1, 2, 3, 0]);
        assert_eq!(at(8, 0), [10, 90, 210, 255]);
        let mixed = at(5, 2);
        assert!((11..250).contains(&mixed[0]));
        assert!((129..255).contains(&mixed[3]));
        assert_eq!(mixed, at(10, 2));
        assert_eq!(mixed, at(5, 13));
        let transparent_edge = at(2, 5);
        assert_eq!(transparent_edge[..3], [10, 90, 210]);
        assert!((1..255).contains(&transparent_edge[3]));
    }

    #[test]
    fn preflights_expanded_dimensions_and_two_raster_memory() {
        let huge = CapturedImage {
            source: CaptureSource::Desktop,
            width: 8000,
            height: 8000,
            png: Vec::new(),
        };
        let mut style = ExportStyle::default();
        style.border.width = 1;
        assert_eq!(
            prepare_export_pixels(&huge, 0, &style).err().unwrap(),
            "Image is empty or exceeds 64 megapixels"
        );
        let tiny = encode_preview(CaptureSource::Desktop, 1, 1, vec![1; 4], 0).unwrap();
        let retained = MAX_SESSION_BYTES - 9 * 1024 * 1024;
        assert!(prepare_export_pixels(&tiny, retained, &ExportStyle::default()).is_ok());
        style.border.width = 1024;
        assert_eq!(
            prepare_export_pixels(&tiny, retained, &style)
                .err()
                .unwrap(),
            BUDGET_EXCEEDED
        );
    }

    #[test]
    fn validates_strict_shadow_settings_and_disabled_styles() {
        assert_eq!(
            serde_json::from_str::<OutputShadow>("{}").unwrap(),
            OutputShadow::default()
        );
        assert!(OutputShadow::default().is_default());
        assert!(serde_json::from_str::<OutputShadow>(r#"{"opacity":30,"extra":12}"#).is_err());
        for (width, opacity, color) in [
            (1025, 50, "#000000"),
            (0, 101, "#000000"),
            (0, 50, "#none00"),
        ] {
            assert!(OutputShadow {
                width,
                opacity,
                color: color.into()
            }
            .validate()
            .is_err());
        }
        let original = [7, 11, 13, 0];
        let image = encode_preview(CaptureSource::Desktop, 1, 1, original.to_vec(), 0).unwrap();
        for (width, opacity) in [(1024, 0), (0, 100)] {
            let style = ExportStyle {
                shadow: OutputShadow {
                    width,
                    opacity,
                    color: "#aAbBcc".into(),
                },
                ..ExportStyle::default()
            };
            assert!(style.is_identity());
            assert!(!style.shadow.is_default());
            let output =
                prepare_export_pixels(&image, image.png.capacity() as u64, &style).unwrap();
            assert_eq!((output.width, output.height), (1, 1));
            assert_eq!(output.rgba, original);
        }
    }

    #[test]
    fn shadow_is_symmetric_and_keeps_opaque_source_pixels_exact() {
        let color = [70, 12, 90, 255];
        let image = encode_preview(CaptureSource::Desktop, 3, 3, color.repeat(9), 0).unwrap();
        let style = ExportStyle {
            shadow: OutputShadow {
                width: 2,
                opacity: 50,
                color: "#0355ab".into(),
            },
            ..ExportStyle::default()
        };
        let output = prepare_export_pixels(&image, image.png.capacity() as u64, &style).unwrap();
        assert_eq!((output.width, output.height), (7, 7));
        let at = |x, y| pixel(&output.rgba, 7, x, y);
        let near = at(1, 3);
        let far = at(0, 3);
        assert_eq!(near[..3], [3, 85, 171]);
        assert!((1..near[3]).contains(&far[3]));
        assert!(near[3] <= 128);
        for y in 0..7 {
            for x in 0..7 {
                assert_eq!(at(x, y), at(6 - x, y));
                assert_eq!(at(x, y), at(x, 6 - y));
                if (2..5).contains(&x) && (2..5).contains(&y) {
                    assert_eq!(at(x, y), color);
                }
            }
        }
    }

    #[test]
    fn shadow_uses_styled_alpha_and_composites_behind_translucent_source() {
        let mut style = ExportStyle {
            shadow: OutputShadow {
                width: 1,
                opacity: 100,
                color: "#0000ff".into(),
            },
            ..ExportStyle::default()
        };
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![255, 0, 0, 128], 0).unwrap();
        let output = prepare_export_pixels(&image, 0, &style).unwrap();
        assert_eq!(pixel(&output.rgba, 3, 0, 0), [0, 0, 255, 14]);
        assert_eq!(pixel(&output.rgba, 3, 1, 1), [242, 0, 13, 135]);

        let hidden = [4, 9, 12, 0];
        let transparent =
            encode_preview(CaptureSource::Desktop, 8, 8, hidden.repeat(64), 0).unwrap();
        let no_border = prepare_export_pixels(&transparent, 0, &style).unwrap();
        assert_eq!(pixel(&no_border.rgba, 10, 0, 3), [0; 4]);
        assert_eq!(pixel(&no_border.rgba, 10, 2, 2), hidden);
        style.corner_radius = 2;
        style.border.width = 2;
        let bordered = prepare_export_pixels(&transparent, 0, &style).unwrap();
        assert_eq!((bordered.width, bordered.height), (14, 14));
        assert_eq!(pixel(&bordered.rgba, 14, 0, 0), [0; 4]);
        let halo = pixel(&bordered.rgba, 14, 0, 7);
        assert_eq!(halo[..3], [0, 0, 255]);
        assert!(halo[3] > 0);
        assert_eq!(pixel(&bordered.rgba, 14, 7, 7), hidden);
    }

    #[test]
    fn preflights_shadow_expansion_and_unreleased_mask_memory() {
        let huge = CapturedImage {
            source: CaptureSource::Desktop,
            width: 8000,
            height: 8000,
            png: Vec::new(),
        };
        let mut style = ExportStyle::default();
        style.shadow.width = 1;
        assert_eq!(
            prepare_export_pixels(&huge, 0, &style).err().unwrap(),
            "Image is empty or exceeds 64 megapixels"
        );
        let tiny = encode_preview(CaptureSource::Desktop, 1, 1, vec![1; 4], 0).unwrap();
        let retained = MAX_SESSION_BYTES - 18 * 1024 * 1024;
        assert!(prepare_export_pixels(&tiny, retained, &ExportStyle::default()).is_ok());
        style.shadow.width = 1024;
        assert_eq!(
            prepare_export_pixels(&tiny, retained, &style)
                .err()
                .unwrap(),
            BUDGET_EXCEEDED
        );
    }

    #[test]
    fn background_composites_straight_alpha_with_nearest_byte_rounding() {
        let source = [0, 1, 127, 128, 254, 255]
            .into_iter()
            .flat_map(|alpha| [255, 0, 183, alpha])
            .collect();
        let image = encode_preview(CaptureSource::Desktop, 6, 1, source, 0).unwrap();
        let style = ExportStyle {
            background: Some(ExportBackground {
                color: [0, 255, 73],
            }),
            ..ExportStyle::default()
        };
        assert!(!style.is_identity());
        let output = prepare_export_pixels(&image, image.png.capacity() as u64, &style).unwrap();
        assert_eq!((output.width, output.height), (6, 1));
        let expected = [
            [0, 255, 73, 255],
            [1, 254, 73, 255],
            [127, 128, 128, 255],
            [128, 127, 128, 255],
            [254, 1, 183, 255],
            [255, 0, 183, 255],
        ];
        assert_eq!(output.rgba, expected.concat());
    }

    #[test]
    fn background_fills_final_rounded_border_and_shadow_without_expanding_it() {
        let content = [200, 20, 50, 255];
        let image = encode_preview(CaptureSource::Desktop, 8, 8, content.repeat(64), 0).unwrap();
        let mut style = ExportStyle {
            corner_radius: 3,
            border: OutputBorder {
                width: 2,
                color: "#286450".into(),
            },
            shadow: OutputShadow {
                width: 2,
                opacity: 50,
                color: "#323c46".into(),
            },
            background: None,
        };
        let retained = image.png.capacity() as u64;
        let masked = prepare_export_pixels(&image, retained, &style).unwrap();
        let background = [110, 170, 230];
        style.background = Some(ExportBackground { color: background });
        let output = prepare_export_pixels(&image, retained, &style).unwrap();
        assert_eq!((output.width, output.height), (16, 16));
        assert_eq!((output.width, output.height), (masked.width, masked.height));
        assert_eq!(output.encoding_reserved, masked.encoding_reserved);
        assert_eq!(pixel(&masked.rgba, 16, 0, 0), [0; 4]);
        assert_eq!(pixel(&output.rgba, 16, 0, 0), [110, 170, 230, 255]);
        assert_eq!(pixel(&output.rgba, 16, 8, 8), content);
        assert_eq!(pixel(&output.rgba, 16, 8, 2), [40, 100, 80, 255]);
        for (before, after) in masked.rgba.chunks_exact(4).zip(output.rgba.chunks_exact(4)) {
            assert_eq!(after[3], 255);
            let alpha = f64::from(before[3]) / 255.0;
            for channel in 0..3 {
                let expected = f64::from(before[channel]) * alpha
                    + f64::from(background[channel]) * (1.0 - alpha);
                assert_eq!(after[channel], expected.round() as u8);
            }
        }
    }
}
