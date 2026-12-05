use serde::{Deserialize, Serialize};
use std::io::{self, Write};

use crate::composition::MAX_SESSION_BYTES;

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

/// The origin of an encoded preview, independent of monitor coordinate units.
#[derive(Clone, Copy)]
pub enum CaptureSource {
    Display(u32),
    Desktop,
    Region,
}

pub struct CapturedImage {
    pub source: CaptureSource,
    pub width: u32,
    pub height: u32,
    pub png: Vec<u8>,
}

#[derive(Debug)]
pub struct Snapshot {
    pub display_id: u32,
    pub width: u32,
    pub height: u32,
    pub rgba: Vec<u8>,
}

pub trait CaptureEngine {
    /// A changed token invalidates snapshots from the earlier desktop session.
    fn session_token(&self) -> Result<u64, String>;
    fn displays(&self) -> Result<Vec<Display>, String>;
    fn capture_display(&self, display_id: u32, retained_bytes: u64) -> Result<Snapshot, String>;
}

pub fn display_at_point(displays: &[Display], point: Option<[i64; 2]>) -> Option<u32> {
    let contains = |display: &&Display| {
        point.is_some_and(|[x, y]| {
            x >= i64::from(display.x)
                && y >= i64::from(display.y)
                && x < i64::from(display.x) + i64::from(display.width)
                && y < i64::from(display.y) + i64::from(display.height)
        })
    };
    displays
        .iter()
        .filter(contains)
        .min_by_key(|display| (!display.primary, display.id))
        .or_else(|| displays.iter().find(|display| display.primary))
        .or_else(|| displays.first())
        .map(|display| display.id)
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
    retained_bytes: u64,
) -> Result<Snapshot, String> {
    let (_, mut snapshots, _) =
        capture_snapshots_checked(engine, Some(display_id), retained_bytes)?;
    Ok(snapshots.remove(0))
}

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

/// Capture all selected displays as one checked layout, retaining earlier snapshots.
pub fn capture_snapshots_checked(
    engine: &impl CaptureEngine,
    selected: Option<u32>,
    retained_bytes: u64,
) -> Result<(Vec<Display>, Vec<Snapshot>, u64), String> {
    let token = engine.session_token()?;
    let before = layout(engine)?;
    if selected.is_some_and(|id| !before.iter().any(|display| display.id == id)) {
        return Err("Display disconnected or no longer available; refresh displays".into());
    }
    let mut snapshots = Vec::new();
    let mut retained = retained_bytes;
    for display in before
        .iter()
        .filter(|display| selected.is_none_or(|id| display.id == id))
    {
        verify_session(engine, token)?;
        let image = engine
            .capture_display(display.id, retained)
            .map_err(|error| format!("Display {}: {error}", display.name))?;
        if image.display_id != display.id {
            return Err("Capture returned an unexpected display; retry".into());
        }
        validate_image_size(image.width, image.height).map_err(str::to_owned)?;
        let expected = u64::from(image.width) * u64::from(image.height) * 4;
        if image.rgba.len() as u64 != expected {
            return Err("Capture returned invalid pixel data; retry".into());
        }
        retained = retained
            .checked_add(image.rgba.capacity() as u64)
            .filter(|bytes| *bytes <= MAX_SESSION_BYTES)
            .ok_or("Capture memory budget exceeded")?;
        snapshots.push(image);
    }
    verify_display_layout(engine, &before, token)?;
    Ok((before, snapshots, token))
}

fn verify_session(engine: &impl CaptureEngine, token: u64) -> Result<(), String> {
    if engine.session_token()? != token {
        return Err("The desktop session changed during capture; retry".into());
    }
    Ok(())
}

/// Reject a session whose checked display layout changed since its snapshots.
pub fn verify_display_layout(
    engine: &impl CaptureEngine,
    before: &[Display],
    token: u64,
) -> Result<(), String> {
    verify_session(engine, token)?;
    let after = layout(engine)?;
    verify_session(engine, token)?;
    if !same_display_layout(before, &after) {
        return Err("Display layout changed during capture; refresh displays and retry".into());
    }
    Ok(())
}

/// Compares the ordered layouts returned by the capture engine.
pub fn same_display_layout(before: &[Display], after: &[Display]) -> bool {
    before.len() == after.len()
        && before.iter().zip(after).all(|(a, b)| {
            a.id == b.id
                && a.x == b.x
                && a.y == b.y
                && a.width == b.width
                && a.height == b.height
                && a.scale_factor == b.scale_factor
                && a.rotation == b.rotation
                && a.primary == b.primary
                && a.coordinate_space == b.coordinate_space
        })
}

pub fn validate_image_size(width: u32, height: u32) -> Result<(), &'static str> {
    if width == 0 || height == 0 || u64::from(width) * u64::from(height) > 64_000_000 {
        return Err("Image is empty or exceeds 64 megapixels");
    }
    Ok(())
}

fn base64_bytes(bytes: u64) -> Option<u64> {
    bytes.checked_add(2)?.checked_div(3)?.checked_mul(4)
}

/// Estimate memory retained by one backend PNG and its current WebView preview.
pub fn preview_memory(
    width: u32,
    height: u32,
    png_len: usize,
    png_capacity: usize,
) -> Result<u64, &'static str> {
    validate_image_size(width, height)?;
    if png_capacity < png_len {
        return Err("Invalid preview buffer");
    }
    let base64 = base64_bytes(png_len as u64).ok_or("Capture memory budget exceeded")?;
    (u64::from(width) * u64::from(height) * 4)
        .checked_add(
            (png_capacity as u64)
                .checked_add(
                    base64
                        .checked_mul(4)
                        .ok_or("Capture memory budget exceeded")?,
                )
                .ok_or("Capture memory budget exceeded")?,
        )
        .ok_or("Capture memory budget exceeded")
}

/// Return a safe upper bound for the encoded PNG before allocating capture buffers.
pub fn capture_budget(width: u32, height: u32, retained_bytes: u64) -> Result<usize, &'static str> {
    validate_image_size(width, height)?;
    let rgba = u64::from(width) * u64::from(height) * 4;
    if retained_bytes
        .checked_add(rgba * 4)
        .is_none_or(|n| n > MAX_SESSION_BYTES)
    {
        return Err("Capture memory budget exceeded");
    }
    preview_budget(width, height, retained_bytes)
}

pub(crate) fn png_encoding_budget(
    width: u32,
    height: u32,
    retained_bytes: u64,
) -> Result<usize, &'static str> {
    validate_image_size(width, height)?;
    let rgba = u64::from(width) * u64::from(height) * 4;
    let scratch = u64::from(width) * 12 + 8 * 1024 * 1024;
    let encoding_available = MAX_SESSION_BYTES
        .checked_sub(retained_bytes)
        .and_then(|n| n.checked_sub(rgba))
        .and_then(|n| n.checked_sub(scratch))
        .ok_or("Capture memory budget exceeded")?
        / 2;
    let limit = encoding_available.min(rgba * 2 + 1024 * 1024);
    if limit < 1024 {
        return Err("Capture memory budget exceeded");
    }
    usize::try_from(limit).map_err(|_| "Capture memory budget exceeded")
}

/// Bound encoding and IPC allocations after the raw image is available.
pub fn preview_budget(width: u32, height: u32, retained_bytes: u64) -> Result<usize, &'static str> {
    let mut high = png_encoding_budget(width, height, retained_bytes)? as u64;
    let rgba = u64::from(width) * u64::from(height) * 4;
    let response_available = MAX_SESSION_BYTES
        .checked_sub(retained_bytes)
        .and_then(|n| n.checked_sub(rgba))
        .and_then(|n| n.checked_sub(16 * 1024 * 1024))
        .ok_or("Capture memory budget exceeded")?;
    let mut low = 0_u64;
    while low < high {
        let candidate = low + (high - low).div_ceil(2);
        let needed = base64_bytes(candidate)
            .and_then(|n| n.checked_mul(6))
            .and_then(|n| n.checked_add(candidate));
        if needed.is_some_and(|n| n <= response_available) {
            low = candidate;
        } else {
            high = candidate - 1;
        }
    }
    if low < 1024 {
        return Err("Capture memory budget exceeded");
    }
    usize::try_from(low).map_err(|_| "Capture memory budget exceeded")
}

pub struct BoundedBuffer {
    bytes: Vec<u8>,
    limit: usize,
}

impl BoundedBuffer {
    pub fn new(limit: usize) -> Result<Self, &'static str> {
        let mut bytes = Vec::new();
        bytes
            .try_reserve_exact(limit)
            .map_err(|_| "Could not allocate capture buffer")?;
        if bytes.capacity() > limit {
            return Err("Capture memory budget exceeded");
        }
        Ok(Self { bytes, limit })
    }

    pub fn finish(mut self) -> Vec<u8> {
        self.bytes.shrink_to_fit();
        self.bytes
    }
}

impl Write for BoundedBuffer {
    fn write(&mut self, buffer: &[u8]) -> io::Result<usize> {
        if buffer.len() > self.limit - self.bytes.len() {
            return Err(io::Error::other("Capture memory budget exceeded"));
        }
        self.bytes.extend_from_slice(buffer);
        Ok(buffer.len())
    }

    fn flush(&mut self) -> io::Result<()> {
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::{Cell, RefCell};

    struct TestCapture {
        before: Vec<Display>,
        after: Vec<Display>,
        calls: Cell<usize>,
    }

    impl CaptureEngine for TestCapture {
        fn session_token(&self) -> Result<u64, String> {
            Ok(0)
        }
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

        fn capture_display(&self, display_id: u32, _: u64) -> Result<Snapshot, String> {
            Ok(Snapshot {
                display_id,
                width: 2,
                height: 2,
                rgba: vec![0; 16],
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
        assert!(capture_display_checked(&engine, 1, 0).is_ok());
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
            assert!(capture_display_checked(&engine, 1, 0).is_err());
        }
        let engine = TestCapture {
            before: vec![a.clone(), b],
            after: vec![a],
            calls: Cell::new(0),
        };
        assert!(capture_display_checked(&engine, 1, 0).is_err());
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
            assert!(capture_display_checked(&engine, 1, 0).is_err());
        }
        let engine = TestCapture {
            before: vec![display(1)],
            after: vec![display(1)],
            calls: Cell::new(0),
        };
        assert!(capture_display_checked(&engine, 2, 0).is_err());
    }

    #[test]
    fn finds_pointer_screen_and_falls_back_to_primary() {
        let primary = display(1);
        let mut left = display(2);
        left.x = -200;
        assert_eq!(
            display_at_point(&[primary.clone(), left.clone()], Some([-150, 10])),
            Some(2)
        );
        assert_eq!(
            display_at_point(&[left.clone(), primary.clone()], Some([200, 10])),
            Some(1)
        );
        left.x = primary.x;
        assert_eq!(display_at_point(&[left, primary], Some([-50, 10])), Some(1));
        assert_eq!(display_at_point(&[], None), None);
    }

    #[test]
    fn desktop_capture_retains_prior_frames_and_fails_as_a_unit() {
        struct Screens {
            calls: RefCell<Vec<(u32, u64)>>,
            fail: bool,
        }
        impl CaptureEngine for Screens {
            fn session_token(&self) -> Result<u64, String> {
                Ok(0)
            }
            fn displays(&self) -> Result<Vec<Display>, String> {
                Ok(vec![display(2), display(1)])
            }
            fn capture_display(&self, id: u32, retained: u64) -> Result<Snapshot, String> {
                self.calls.borrow_mut().push((id, retained));
                if self.fail && id == 2 {
                    return Err("unavailable".into());
                }
                Ok(Snapshot {
                    display_id: id,
                    width: 2,
                    height: 2,
                    rgba: vec![0; 16],
                })
            }
        }
        let screens = Screens {
            calls: RefCell::new(Vec::new()),
            fail: false,
        };
        let (layout, snapshots, _) = capture_snapshots_checked(&screens, None, 10).unwrap();
        assert_eq!(layout.iter().map(|d| d.id).collect::<Vec<_>>(), [1, 2]);
        assert_eq!(snapshots.len(), 2);
        assert_eq!(*screens.calls.borrow(), [(1, 10), (2, 26)]);
        let screens = Screens {
            calls: RefCell::new(Vec::new()),
            fail: true,
        };
        assert!(capture_snapshots_checked(&screens, None, 0)
            .unwrap_err()
            .contains("Display 2: unavailable"));
    }

    #[test]
    fn selection_rechecks_layout_after_the_frozen_snapshot() {
        struct Changing(Cell<usize>);
        impl CaptureEngine for Changing {
            fn session_token(&self) -> Result<u64, String> {
                Ok(0)
            }
            fn displays(&self) -> Result<Vec<Display>, String> {
                let calls = self.0.get();
                self.0.set(calls + 1);
                let mut screen = display(1);
                if calls >= 2 {
                    screen.rotation = 90.0;
                }
                Ok(vec![screen])
            }
            fn capture_display(&self, id: u32, _: u64) -> Result<Snapshot, String> {
                Ok(Snapshot {
                    display_id: id,
                    width: 2,
                    height: 2,
                    rgba: vec![0; 16],
                })
            }
        }
        let engine = Changing(Cell::new(0));
        let (layout, _, token) = capture_snapshots_checked(&engine, None, 0).unwrap();
        assert!(verify_display_layout(&engine, &layout, token).is_err());
    }

    #[test]
    fn session_change_invalidates_capture_and_later_confirmation() {
        struct Session {
            generation: Cell<u64>,
            change_during_capture: bool,
        }
        impl CaptureEngine for Session {
            fn session_token(&self) -> Result<u64, String> {
                Ok(self.generation.get())
            }
            fn displays(&self) -> Result<Vec<Display>, String> {
                Ok(vec![display(1)])
            }
            fn capture_display(&self, id: u32, _: u64) -> Result<Snapshot, String> {
                if self.change_during_capture {
                    self.generation.set(1);
                }
                Ok(Snapshot {
                    display_id: id,
                    width: 2,
                    height: 2,
                    rgba: vec![0; 16],
                })
            }
        }
        let engine = Session {
            generation: Cell::new(0),
            change_during_capture: true,
        };
        assert!(capture_snapshots_checked(&engine, None, 0).is_err());
        let engine = Session {
            generation: Cell::new(0),
            change_during_capture: false,
        };
        let (layout, _, token) = capture_snapshots_checked(&engine, None, 0).unwrap();
        engine.generation.set(1);
        assert!(verify_display_layout(&engine, &layout, token).is_err());
    }

    #[test]
    fn bounds_image_memory_without_integer_overflow() {
        assert!(validate_image_size(8000, 8000).is_ok());
        assert!(validate_image_size(8001, 8000).is_err());
        assert!(validate_image_size(0, 1).is_err());
        assert!(validate_image_size(u32::MAX, u32::MAX).is_err());
        assert!(capture_budget(7680, 4320, 0).is_ok());
        assert!(capture_budget(7680, 4320, 8 * 1024 * 1024).is_err());
        assert!(capture_budget(1, 1, u64::MAX).is_err());
        let mut buffer = BoundedBuffer::new(3).unwrap();
        buffer.write_all(&[1, 2, 3]).unwrap();
        assert!(buffer.write_all(&[4]).is_err());
        assert_eq!(buffer.finish(), [1, 2, 3]);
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
