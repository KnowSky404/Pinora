use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub enum CoordinateSpace {
    PhysicalPixels,
    LogicalPoints,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Display {
    pub id: u32,
    pub name: String,
    pub x: i32,
    pub y: i32,
    pub width: u32,
    pub height: u32,
    pub scale_factor: f32,
    pub rotation: f32,
    pub primary: bool,
    pub coordinate_space: CoordinateSpace,
}

/// PNG bytes and actual raster dimensions, independent of monitor coordinate units.
pub struct CapturedImage {
    pub display_id: u32,
    pub width: u32,
    pub height: u32,
    pub png: Vec<u8>,
}

pub trait CaptureEngine {
    fn displays(&self) -> Result<Vec<Display>, String>;
    fn capture_display(&self, display_id: u32) -> Result<CapturedImage, String>;
}

#[derive(Clone, Copy)]
pub enum BgraAlpha {
    Straight,
    Premultiplied,
    Opaque,
}

/// Convert padded, top-down BGRA rows from CoreGraphics to straight RGBA.
pub fn bgra_to_rgba(
    source: &[u8],
    row_bytes: usize,
    width: u32,
    height: u32,
    alpha: BgraAlpha,
) -> Result<Vec<u8>, &'static str> {
    let row = (width as usize)
        .checked_mul(4)
        .ok_or("Invalid image dimensions")?;
    let total = row
        .checked_mul(height as usize)
        .ok_or("Invalid image dimensions")?;
    let required = row_bytes
        .checked_mul(height as usize)
        .ok_or("Invalid image dimensions")?;
    if row == 0 || height == 0 || row_bytes < row || source.len() < required {
        return Err("Invalid BGRA image data");
    }
    let mut rgba = Vec::new();
    rgba.try_reserve_exact(total)
        .map_err(|_| "Could not allocate image data")?;
    for row_index in 0..height as usize {
        let offset = row_index * row_bytes;
        rgba.extend_from_slice(&source[offset..offset + row]);
    }
    for pixel in rgba.chunks_exact_mut(4) {
        pixel.swap(0, 2);
        match alpha {
            BgraAlpha::Opaque => pixel[3] = 255,
            BgraAlpha::Premultiplied => {
                let value = u32::from(pixel[3]);
                if value == 255 {
                    continue;
                }
                for channel in &mut pixel[..3] {
                    *channel = if value == 0 {
                        0
                    } else {
                        ((u32::from(*channel) * 255 + value / 2) / value).min(255) as u8
                    };
                }
            }
            BgraAlpha::Straight => {}
        }
    }
    Ok(rgba)
}

/// Reject a screenshot if the desktop changed while it was being captured.
pub fn capture_display_checked(
    engine: &impl CaptureEngine,
    display_id: u32,
) -> Result<CapturedImage, String> {
    fn layout(engine: &impl CaptureEngine) -> Result<Vec<Display>, String> {
        let mut displays = engine.displays()?;
        displays.sort_unstable_by_key(|display| display.id);
        if displays.is_empty()
            || displays.iter().any(|display| {
                display.width == 0
                    || display.height == 0
                    || !display.scale_factor.is_finite()
                    || display.scale_factor <= 0.0
                    || !display.rotation.is_finite()
            })
            || displays.windows(2).any(|pair| pair[0].id == pair[1].id)
        {
            return Err("Invalid or empty display layout; refresh displays and retry".into());
        }
        Ok(displays)
    }

    let before = layout(engine)?;
    if !before.iter().any(|display| display.id == display_id) {
        return Err("Display disconnected or no longer available; refresh displays".into());
    }
    let image = engine.capture_display(display_id)?;
    let after = layout(engine)?;
    let unchanged = before.len() == after.len()
        && before.iter().zip(&after).all(|(a, b)| {
            a.id == b.id
                && a.x == b.x
                && a.y == b.y
                && a.width == b.width
                && a.height == b.height
                && a.scale_factor == b.scale_factor
                && a.rotation == b.rotation
                && a.primary == b.primary
                && a.coordinate_space == b.coordinate_space
        });
    if !unchanged {
        return Err("Display layout changed during capture; refresh displays and retry".into());
    }
    if image.display_id != display_id {
        return Err("Capture returned an unexpected display; retry".into());
    }
    validate_image_size(image.width, image.height).map_err(str::to_owned)?;
    Ok(image)
}

/// shortcut: bound the base64 prototype to 32 MP; revisit with binary IPC and profiling.
pub fn validate_image_size(width: u32, height: u32) -> Result<(), &'static str> {
    if width == 0 || height == 0 || u64::from(width) * u64::from(height) > 32_000_000 {
        return Err("Image is empty or exceeds the prototype's 32 megapixel limit");
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::Cell;

    struct TestCapture {
        before: Vec<Display>,
        after: Vec<Display>,
        calls: Cell<usize>,
    }

    impl CaptureEngine for TestCapture {
        fn displays(&self) -> Result<Vec<Display>, String> {
            let calls = self.calls.get();
            self.calls.set(calls + 1);
            Ok(if calls == 0 {
                &self.before
            } else {
                &self.after
            }
            .clone())
        }

        fn capture_display(&self, display_id: u32) -> Result<CapturedImage, String> {
            Ok(CapturedImage {
                display_id,
                width: 2,
                height: 2,
                png: vec![],
            })
        }
    }

    fn display(id: u32) -> Display {
        Display {
            id,
            name: format!("Display {id}"),
            x: -100,
            y: 0,
            width: 100,
            height: 100,
            scale_factor: 1.0,
            rotation: 0.0,
            primary: id == 1,
            coordinate_space: CoordinateSpace::PhysicalPixels,
        }
    }

    #[test]
    fn capture_rejects_changed_layout_but_not_enumeration_order() {
        let a = display(1);
        let b = display(2);
        let engine = TestCapture {
            before: vec![a.clone(), b.clone()],
            after: vec![b.clone(), a.clone()],
            calls: Cell::new(0),
        };
        assert!(capture_display_checked(&engine, 1).is_ok());
        for changed in [
            Display { x: 0, ..a.clone() },
            Display {
                rotation: 90.0,
                ..a.clone()
            },
            Display {
                scale_factor: 1.25,
                ..a.clone()
            },
        ] {
            let engine = TestCapture {
                before: vec![a.clone(), b.clone()],
                after: vec![changed, b.clone()],
                calls: Cell::new(0),
            };
            assert!(capture_display_checked(&engine, 1).is_err());
        }
        let engine = TestCapture {
            before: vec![a.clone(), b],
            after: vec![a],
            calls: Cell::new(0),
        };
        assert!(capture_display_checked(&engine, 1).is_err());
    }

    #[test]
    fn capture_rejects_missing_and_invalid_display_layouts() {
        for displays in [
            vec![],
            vec![display(1), display(1)],
            vec![Display {
                scale_factor: f32::NAN,
                ..display(1)
            }],
        ] {
            let engine = TestCapture {
                before: displays.clone(),
                after: displays,
                calls: Cell::new(0),
            };
            assert!(capture_display_checked(&engine, 1).is_err());
        }
        let engine = TestCapture {
            before: vec![display(1)],
            after: vec![display(1)],
            calls: Cell::new(0),
        };
        assert!(capture_display_checked(&engine, 2).is_err());
    }

    #[test]
    fn bounds_image_memory_without_integer_overflow() {
        assert!(validate_image_size(8000, 4000).is_ok());
        assert!(validate_image_size(8000, 4001).is_err());
        assert!(validate_image_size(0, 1).is_err());
        assert!(validate_image_size(u32::MAX, u32::MAX).is_err());
    }

    #[test]
    fn converts_padded_bgra_and_rejects_incomplete_rows() {
        let source = [3, 2, 1, 255, 0, 0, 0, 0, 6, 5, 4, 128, 0, 0, 0, 0];
        assert_eq!(
            bgra_to_rgba(&source, 8, 1, 2, BgraAlpha::Straight).unwrap(),
            [1, 2, 3, 255, 4, 5, 6, 128]
        );
        assert_eq!(
            bgra_to_rgba(&source, 8, 1, 2, BgraAlpha::Premultiplied).unwrap(),
            [1, 2, 3, 255, 8, 10, 12, 128]
        );
        assert_eq!(
            bgra_to_rgba(&[3, 2, 1, 0], 4, 1, 1, BgraAlpha::Opaque).unwrap(),
            [1, 2, 3, 255]
        );
        assert!(bgra_to_rgba(&source[..15], 8, 1, 2, BgraAlpha::Straight).is_err());
        assert!(bgra_to_rgba(&source, 3, 1, 1, BgraAlpha::Straight).is_err());
        assert!(bgra_to_rgba(&source, usize::MAX, 1, 2, BgraAlpha::Straight).is_err());
    }
}
