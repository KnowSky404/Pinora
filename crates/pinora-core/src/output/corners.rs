use crate::composition::pixels;

const SAMPLES_PER_AXIS: u64 = 8;
const SAMPLE_GRID: u64 = SAMPLES_PER_AXIS * 2;
pub(super) const SAMPLES_PER_PIXEL: u32 = (SAMPLES_PER_AXIS * SAMPLES_PER_AXIS) as u32;

pub(super) fn effective_radius(width: u32, height: u32, radius: u16) -> usize {
    usize::from(radius).min((width.min(height) / 2) as usize)
}

/// Apply a symmetric, anti-aliased export mask to the four corner squares in place.
pub fn apply_rounded_corners(
    rgba: &mut [u8],
    width: u32,
    height: u32,
    radius: u16,
) -> Result<(), String> {
    if rgba.len() as u64 != pixels(width, height)? * 4 {
        return Err("Image data does not match its dimensions".into());
    }
    let radius = effective_radius(width, height, radius);
    let (width, height) = (width as usize, height as usize);
    let arc = CornerArc::new(radius);
    for y in 0..radius {
        for x in 0..radius {
            let coverage = arc.coverage(radius - x, radius - y);
            if coverage == SAMPLES_PER_PIXEL {
                continue;
            }
            // The half-side clamp keeps these four mirrored pixels distinct.
            for row in [y, height - 1 - y] {
                for column in [x, width - 1 - x] {
                    let start = (row * width + column) * 4;
                    let pixel = &mut rgba[start..start + 4];
                    let alpha = (u32::from(pixel[3]) * coverage + SAMPLES_PER_PIXEL / 2)
                        / SAMPLES_PER_PIXEL;
                    if alpha == 0 {
                        pixel.fill(0);
                    } else {
                        pixel[3] = alpha as u8;
                    }
                }
            }
        }
    }
    Ok(())
}

fn squared_distance(x: u64, y: u64) -> u64 {
    x * x + y * y
}

pub(super) struct CornerArc {
    radius_squared: u64,
}

impl CornerArc {
    pub(super) fn new(radius: usize) -> Self {
        let scaled_radius = radius as u64 * SAMPLE_GRID;
        Self {
            radius_squared: scaled_radius * scaled_radius,
        }
    }

    // Distances count whole pixels from the far edge of the pixel to the circle center.
    pub(super) fn coverage(&self, x_distance: usize, y_distance: usize) -> u32 {
        let dx = x_distance as u64 * SAMPLE_GRID;
        let dy = y_distance as u64 * SAMPLE_GRID;
        if squared_distance(dx, dy) <= self.radius_squared {
            return SAMPLES_PER_PIXEL;
        }
        if squared_distance(dx - SAMPLE_GRID, dy - SAMPLE_GRID) >= self.radius_squared {
            return 0;
        }
        let mut coverage = 0;
        // Sample at evenly spaced subpixel centers only where the arc crosses the pixel.
        for y in (1..SAMPLE_GRID).step_by(2) {
            for x in (1..SAMPLE_GRID).step_by(2) {
                coverage += u32::from(squared_distance(dx - x, dy - y) <= self.radius_squared);
            }
        }
        coverage
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn pixel(rgba: &[u8], width: usize, x: usize, y: usize) -> &[u8] {
        let offset = (y * width + x) * 4;
        &rgba[offset..offset + 4]
    }

    #[test]
    fn mask_is_mirrored_with_antialiasing_and_drops_hidden_corner_color() {
        let mut rgba = [12, 34, 56, 255].repeat(17 * 12);
        let interior = (17 * 5 + 8) * 4;
        rgba[interior + 3] = 0;
        apply_rounded_corners(&mut rgba, 17, 12, 6).unwrap();
        assert_eq!(pixel(&rgba, 17, 0, 0), [0; 4]);
        assert_eq!(pixel(&rgba, 17, 8, 5), [12, 34, 56, 0]);
        assert_eq!(pixel(&rgba, 17, 8, 0), [12, 34, 56, 255]);
        let edge = pixel(&rgba, 17, 3, 0);
        assert_eq!(edge[..3], [12, 34, 56]);
        assert!((1..255).contains(&edge[3]));
        for y in 0..12 {
            for x in 0..17 {
                // The deliberately transparent interior pixel tests independent preservation.
                if (x, y) == (8, 5) || (x, y) == (8, 6) {
                    continue;
                }
                assert_eq!(pixel(&rgba, 17, x, y), pixel(&rgba, 17, 16 - x, y));
                assert_eq!(pixel(&rgba, 17, x, y), pixel(&rgba, 17, x, 11 - y));
            }
        }
    }

    #[test]
    fn mask_clamps_small_images_and_multiplies_existing_alpha() {
        let mut opaque = [80, 40, 20, 255].repeat(4);
        let mut translucent = [80, 40, 20, 128].repeat(4);
        let mut expected_clamp = translucent.clone();
        apply_rounded_corners(&mut opaque, 2, 2, 1).unwrap();
        apply_rounded_corners(&mut translucent, 2, 2, u16::MAX).unwrap();
        apply_rounded_corners(&mut expected_clamp, 2, 2, 1).unwrap();
        assert_eq!(translucent, expected_clamp);
        let corner = pixel(&translucent, 2, 0, 0);
        assert_eq!(corner[..3], [80, 40, 20]);
        assert!((1..128).contains(&corner[3]));
        assert!((2 * i16::from(corner[3]) - i16::from(opaque[3])).abs() <= 1);

        let original = [80, 40, 20, 0].repeat(3);
        let mut thin = original.clone();
        apply_rounded_corners(&mut thin, 1, 3, u16::MAX).unwrap();
        assert_eq!(thin, original);
    }

    #[test]
    fn zero_radius_leaves_valid_bytes_untouched_and_rejects_invalid_rasters() {
        let mut rgba = [14, 31, 17, 0].repeat(4);
        let original = rgba.clone();
        apply_rounded_corners(&mut rgba, 2, 2, 0).unwrap();
        assert_eq!(rgba, original);
        assert!(apply_rounded_corners(&mut rgba, 1, 5, 3).is_err());
        assert!(apply_rounded_corners(&mut [], 0, 0, 0).is_err());
        assert!(apply_rounded_corners(&mut [], u32::MAX, u32::MAX, 1).is_err());
    }
}
