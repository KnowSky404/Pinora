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
}
