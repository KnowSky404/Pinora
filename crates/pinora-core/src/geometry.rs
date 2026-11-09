use serde::{Deserialize, Serialize};

/// Image-local physical pixels; never global desktop or CSS coordinates.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct PixelRect {
    pub x: u32,
    pub y: u32,
    pub width: u32,
    pub height: u32,
}

impl PixelRect {
    pub fn fits(self, image_width: u32, image_height: u32) -> bool {
        self.width > 0
            && self.height > 0
            && self
                .x
                .checked_add(self.width)
                .is_some_and(|x| x <= image_width)
            && self
                .y
                .checked_add(self.height)
                .is_some_and(|y| y <= image_height)
    }
}

/// Map a display-local selection to the captured raster, rounding outwards.
/// Use actual raster dimensions: Retina/scaled modes need not equal scale_factor.
pub fn selection_to_pixels(
    selection: [f64; 4],
    display_size: [f64; 2],
    image_size: [u32; 2],
) -> Result<PixelRect, &'static str> {
    let [x, y, width, height] = selection;
    let [dw, dh] = display_size;
    let [iw, ih] = image_size;
    if ![x, y, width, height, dw, dh].iter().all(|n| n.is_finite())
        || x < 0.0
        || y < 0.0
        || width <= 0.0
        || height <= 0.0
        || dw <= 0.0
        || dh <= 0.0
        || iw == 0
        || ih == 0
        || x + width > dw
        || y + height > dh
    {
        return Err("Selection must be finite, nonempty and inside the display");
    }
    let left = (x / dw * f64::from(iw)).floor() as u32;
    let top = (y / dh * f64::from(ih)).floor() as u32;
    let right = ((x + width) / dw * f64::from(iw)).ceil().min(f64::from(iw)) as u32;
    let bottom = ((y + height) / dh * f64::from(ih))
        .ceil()
        .min(f64::from(ih)) as u32;
    let rect = PixelRect {
        x: left,
        y: top,
        width: right - left,
        height: bottom - top,
    };
    if !rect.fits(iw, ih) {
        return Err("Selection has no raster area");
    }
    Ok(rect)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn retina_and_fractional_dpi_round_outwards() {
        assert_eq!(
            selection_to_pixels([10.25, 5.0, 20.0, 10.0], [100.0, 50.0], [200, 100]),
            Ok(PixelRect {
                x: 20,
                y: 10,
                width: 41,
                height: 20
            })
        );
        assert_eq!(
            selection_to_pixels([0.0, 0.0, 100.0, 50.0], [100.0, 50.0], [125, 63]),
            Ok(PixelRect {
                x: 0,
                y: 0,
                width: 125,
                height: 63
            })
        );
    }

    #[test]
    fn rejects_invalid_and_overflowing_rectangles() {
        for rect in [
            [-1.0, 0.0, 1.0, 1.0],
            [0.0, 0.0, 0.0, 1.0],
            [99.0, 0.0, 2.0, 1.0],
            [f64::NAN, 0.0, 1.0, 1.0],
            [0.0, 0.0, f64::INFINITY, 1.0],
        ] {
            assert!(selection_to_pixels(rect, [100.0, 100.0], [200, 200]).is_err());
        }
        assert!(!PixelRect {
            x: u32::MAX,
            y: 0,
            width: 1,
            height: 1
        }
        .fits(u32::MAX, 100));
    }
}
