//! Cross-display geometry and RGBA composition in a single desktop coordinate space.
use crate::capture::{CoordinateSpace, Display, Snapshot};

const MAX_PIXELS: u64 = 64_000_000;
pub const MAX_SESSION_BYTES: u64 = 512 * 1024 * 1024;

#[derive(Clone)]
pub struct SnapshotSize {
    pub display: Display,
    pub width: u32,
    pub height: u32,
}

#[derive(Debug, PartialEq)]
pub struct CompositionPlan {
    pub left: i64,
    pub top: i64,
    pub right: i64,
    pub bottom: i64,
    pub width: u32,
    pub height: u32,
    pub scale: f64,
}

pub(crate) fn pixels(width: u32, height: u32) -> Result<u64, &'static str> {
    let count = u64::from(width) * u64::from(height);
    if count == 0 || count > MAX_PIXELS {
        return Err("Image is empty or exceeds 64 megapixels");
    }
    Ok(count)
}

fn bounds(display: &Display) -> [i64; 4] {
    let left = i64::from(display.x);
    let top = i64::from(display.y);
    [
        left,
        top,
        left + i64::from(display.width),
        top + i64::from(display.height),
    ]
}

pub fn desktop_bounds(displays: &[Display]) -> Result<[i64; 4], &'static str> {
    let mut desktop = bounds(displays.first().ok_or("No displays")?);
    for display in &displays[1..] {
        let rect = bounds(display);
        desktop = [
            desktop[0].min(rect[0]),
            desktop[1].min(rect[1]),
            desktop[2].max(rect[2]),
            desktop[3].max(rect[3]),
        ];
    }
    Ok(desktop)
}

fn intersection(a: [i64; 4], b: [i64; 4]) -> Option<[i64; 4]> {
    let rect = [
        a[0].max(b[0]),
        a[1].max(b[1]),
        a[2].min(b[2]),
        a[3].min(b[3]),
    ];
    (rect[0] < rect[2] && rect[1] < rect[3]).then_some(rect)
}

/// `reserved_bytes` covers retained previews and caller-owned encoding/IPC buffers.
pub fn plan(
    screens: &[SnapshotSize],
    start: [i64; 2],
    end: [i64; 2],
    reserved_bytes: u64,
) -> Result<CompositionPlan, &'static str> {
    let (plan, input_bytes) = plan_geometry(screens, start, end)?;
    let total = input_bytes
        .checked_add(pixels(plan.width, plan.height)? * 4)
        .and_then(|bytes| bytes.checked_add(reserved_bytes))
        .and_then(|bytes| {
            bytes.checked_add(
                (screens.len() as u64).checked_mul(std::mem::size_of::<usize>() as u64)?,
            )
        })
        .ok_or("Capture memory budget exceeded")?;
    if total > MAX_SESSION_BYTES {
        return Err("Capture memory budget exceeded");
    }
    Ok(plan)
}

fn plan_geometry(
    screens: &[SnapshotSize],
    start: [i64; 2],
    end: [i64; 2],
) -> Result<(CompositionPlan, u64), &'static str> {
    let first = screens.first().ok_or("No display snapshots")?;
    let mut desktop = bounds(&first.display);
    let mut input_bytes = 0_u64;
    for (index, screen) in screens.iter().enumerate() {
        let display = &screen.display;
        if display.width == 0
            || display.height == 0
            || !display.scale_factor.is_finite()
            || display.scale_factor <= 0.0
            || !display.rotation.is_finite()
            || display.coordinate_space != first.display.coordinate_space
            || screens[..index]
                .iter()
                .any(|other| other.display.id == display.id)
        {
            return Err("Invalid display layout");
        }
        if display.coordinate_space == CoordinateSpace::PhysicalPixels
            && (screen.width != display.width || screen.height != display.height)
        {
            return Err("Display pixels do not match the desktop layout");
        }
        input_bytes = input_bytes
            .checked_add(pixels(screen.width, screen.height)? * 4)
            .ok_or("Capture memory budget exceeded")?;
        let b = bounds(display);
        desktop = [
            desktop[0].min(b[0]),
            desktop[1].min(b[1]),
            desktop[2].max(b[2]),
            desktop[3].max(b[3]),
        ];
    }
    let selection = [
        start[0].min(end[0]),
        start[1].min(end[1]),
        start[0].max(end[0]),
        start[1].max(end[1]),
    ];
    if selection[0] == selection[2]
        || selection[1] == selection[3]
        || selection[0] < desktop[0]
        || selection[1] < desktop[1]
        || selection[2] > desktop[2]
        || selection[3] > desktop[3]
    {
        return Err("Selection must be nonempty and inside the desktop bounds");
    }
    let mut scale = 0.0_f64;
    for screen in screens {
        if intersection(selection, bounds(&screen.display)).is_some() {
            scale = scale
                .max(f64::from(screen.width) / f64::from(screen.display.width))
                .max(f64::from(screen.height) / f64::from(screen.display.height));
        }
    }
    if scale == 0.0 {
        return Err("Selection contains no display pixels");
    }
    let width = ((selection[2] - selection[0]) as f64 * scale).round();
    let height = ((selection[3] - selection[1]) as f64 * scale).round();
    if !width.is_finite()
        || !height.is_finite()
        || width < 1.0
        || height < 1.0
        || width > f64::from(u32::MAX)
        || height > f64::from(u32::MAX)
    {
        return Err("Invalid output dimensions");
    }
    let width = width as u32;
    let height = height as u32;
    let edge = |value: i64, origin: i64| ((value - origin) as f64 * scale).round() as u32;
    if !screens.iter().any(|screen| {
        intersection(selection, bounds(&screen.display)).is_some_and(|rect| {
            edge(rect[0], selection[0]) < edge(rect[2], selection[0])
                && edge(rect[1], selection[1]) < edge(rect[3], selection[1])
        })
    }) {
        return Err("Selection contains no display pixels");
    }
    Ok((
        CompositionPlan {
            left: selection[0],
            top: selection[1],
            right: selection[2],
            bottom: selection[3],
            width,
            height,
            scale,
        },
        input_bytes,
    ))
}

pub fn compose(
    screens: &[SnapshotSize],
    rgba: &[Vec<u8>],
    start: [i64; 2],
    end: [i64; 2],
    reserved_bytes: u64,
) -> Result<(CompositionPlan, Vec<u8>), &'static str> {
    if screens.len() != rgba.len() {
        return Err("Snapshot count does not match its layout");
    }
    let extra = rgba
        .iter()
        .try_fold(0_u64, |total, frame| {
            total.checked_add(frame.capacity().saturating_sub(frame.len()) as u64)
        })
        .ok_or("Capture memory budget exceeded")?;
    let reserved = reserved_bytes
        .checked_add(extra)
        .ok_or("Capture memory budget exceeded")?;
    let plan = plan(screens, start, end, reserved)?;
    for (screen, data) in screens.iter().zip(rgba) {
        let expected = usize::try_from(pixels(screen.width, screen.height)? * 4)
            .map_err(|_| "Invalid snapshot size")?;
        if data.len() != expected {
            return Err("Snapshot data does not match its dimensions");
        }
    }
    let mut ordered = Vec::new();
    ordered
        .try_reserve_exact(screens.len())
        .map_err(|_| "Could not allocate display ordering")?;
    ordered.extend(0..screens.len());
    ordered.sort_unstable_by_key(|&index| {
        (!screens[index].display.primary, screens[index].display.id)
    });
    let bytes =
        usize::try_from(pixels(plan.width, plan.height)? * 4).map_err(|_| "Invalid output size")?;
    let mut output = Vec::new();
    output
        .try_reserve_exact(bytes)
        .map_err(|_| "Could not allocate output image")?;
    output.resize(bytes, 0);
    let selection = [plan.left, plan.top, plan.right, plan.bottom];
    let edge = |value: i64, origin: i64, max: u32| -> u32 {
        (((value - origin) as f64 * plan.scale).round() as u32).min(max)
    };
    // Paint the lowest-priority display first, so primary/lowest ID wins overlaps.
    for index in ordered.into_iter().rev() {
        let screen = &screens[index];
        let display = &screen.display;
        let Some(rect) = intersection(selection, bounds(display)) else {
            continue;
        };
        let left = edge(rect[0], plan.left, plan.width);
        let top = edge(rect[1], plan.top, plan.height);
        let right = edge(rect[2], plan.left, plan.width);
        let bottom = edge(rect[3], plan.top, plan.height);
        for y in top..bottom {
            let global_y = plan.top as f64 + (f64::from(y) + 0.5) / plan.scale;
            let sy = (((global_y - f64::from(display.y)) * f64::from(screen.height)
                / f64::from(display.height))
            .floor() as u32)
                .min(screen.height - 1);
            for x in left..right {
                let global_x = plan.left as f64 + (f64::from(x) + 0.5) / plan.scale;
                let sx = (((global_x - f64::from(display.x)) * f64::from(screen.width)
                    / f64::from(display.width))
                .floor() as u32)
                    .min(screen.width - 1);
                let src = ((sy as usize * screen.width as usize) + sx as usize) * 4;
                let dst = ((y as usize * plan.width as usize) + x as usize) * 4;
                output[dst..dst + 4].copy_from_slice(&rgba[index][src..src + 4]);
            }
        }
    }
    Ok((plan, output))
}

/// Compose one checked snapshot per display, including gaps in the desktop bounds.
pub fn compose_desktop(
    displays: &[Display],
    snapshots: Vec<Snapshot>,
    reserved_bytes: u64,
) -> Result<(CompositionPlan, Vec<u8>), &'static str> {
    let desktop = desktop_bounds(displays)?;
    compose_snapshots(
        displays,
        snapshots,
        [desktop[0], desktop[1]],
        [desktop[2], desktop[3]],
        reserved_bytes,
    )
}

fn snapshot_size(display: &Display, snapshot: &Snapshot) -> Result<SnapshotSize, &'static str> {
    if display.id != snapshot.display_id {
        return Err("Snapshot does not match its display");
    }
    Ok(SnapshotSize {
        display: display.clone(),
        width: snapshot.width,
        height: snapshot.height,
    })
}

/// Match a screenshot's placement and raster size for a blank canvas. The canvas encoder
/// enforces its own pixel and memory limits after the caller releases the source frames.
pub fn plan_blank_selection(
    displays: &[Display],
    snapshots: &[Snapshot],
    start: [i64; 2],
    end: [i64; 2],
) -> Result<CompositionPlan, &'static str> {
    if displays.is_empty() || displays.len() != snapshots.len() {
        return Err("Snapshot count does not match its layout");
    }
    let mut screens = Vec::new();
    screens
        .try_reserve_exact(displays.len())
        .map_err(|_| "Could not allocate display metadata")?;
    for (display, snapshot) in displays.iter().zip(snapshots) {
        screens.push(snapshot_size(display, snapshot)?);
    }
    plan_geometry(&screens, start, end).map(|(plan, _)| plan)
}

/// Compose an area from the same frozen snapshots used by the selection UI.
pub fn compose_snapshots(
    displays: &[Display],
    snapshots: Vec<Snapshot>,
    start: [i64; 2],
    end: [i64; 2],
    reserved_bytes: u64,
) -> Result<(CompositionPlan, Vec<u8>), &'static str> {
    if displays.is_empty() || displays.len() != snapshots.len() {
        return Err("Snapshot count does not match its layout");
    }
    let mut screens = Vec::new();
    let mut frames = Vec::new();
    screens
        .try_reserve_exact(displays.len())
        .map_err(|_| "Could not allocate display metadata")?;
    frames
        .try_reserve_exact(displays.len())
        .map_err(|_| "Could not allocate snapshot list")?;
    let metadata = (displays.len() as u64)
        .checked_mul((std::mem::size_of::<SnapshotSize>() + std::mem::size_of::<Vec<u8>>()) as u64)
        .and_then(|bytes| {
            displays.iter().try_fold(bytes, |total, display| {
                total.checked_add(display.name.len() as u64)
            })
        })
        .and_then(|bytes| reserved_bytes.checked_add(bytes))
        .ok_or("Capture memory budget exceeded")?;
    for (display, snapshot) in displays.iter().zip(snapshots) {
        screens.push(snapshot_size(display, &snapshot)?);
        frames.push(snapshot.rgba);
    }
    compose(&screens, &frames, start, end, metadata)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn size(
        id: u32,
        x: i32,
        width: u32,
        height: u32,
        pixels: [u32; 2],
        space: CoordinateSpace,
    ) -> SnapshotSize {
        SnapshotSize {
            display: Display {
                id,
                name: String::new(),
                x,
                y: 0,
                width,
                height,
                scale_factor: 1.0,
                rotation: 0.0,
                primary: id == 1,
                coordinate_space: space,
            },
            width: pixels[0],
            height: pixels[1],
        }
    }

    #[test]
    fn spec_examples_share_one_transform_in_both_directions() {
        let windows = [
            size(
                1,
                -1920,
                1920,
                1080,
                [1920, 1080],
                CoordinateSpace::PhysicalPixels,
            ),
            size(
                2,
                0,
                2560,
                1440,
                [2560, 1440],
                CoordinateSpace::PhysicalPixels,
            ),
        ];
        let a = plan(&windows, [-100, 100], [100, 200], 0).unwrap();
        assert_eq!((a.width, a.height, a.scale), (200, 100, 1.0));
        assert_eq!(a, plan(&windows, [100, 200], [-100, 100], 0).unwrap());
        assert_eq!(((0 - a.left) as f64 * a.scale).round(), 100.0);
        let mac = [
            size(
                1,
                -1440,
                1440,
                900,
                [2880, 1800],
                CoordinateSpace::LogicalPoints,
            ),
            size(
                2,
                0,
                1920,
                1080,
                [1920, 1080],
                CoordinateSpace::LogicalPoints,
            ),
        ];
        let b = plan(&mac, [-100, 100], [100, 200], 0).unwrap();
        assert_eq!((b.width, b.height, b.scale), (400, 200, 2.0));
        assert_eq!(((0 - b.left) as f64 * b.scale).round(), 200.0);
    }

    #[test]
    fn composite_preserves_gaps_overlap_priority_and_retina_scaling() {
        let left = size(1, -2, 2, 1, [4, 2], CoordinateSpace::LogicalPoints);
        let right = size(2, 0, 2, 1, [2, 1], CoordinateSpace::LogicalPoints);
        let frames = [[255, 0, 0, 255].repeat(8), [0, 255, 0, 255].repeat(2)];
        let (_, image) =
            compose(&[left.clone(), right.clone()], &frames, [-1, 0], [1, 1], 0).unwrap();
        assert_eq!(
            &image[..16],
            &[255, 0, 0, 255, 255, 0, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255]
        );
        let gap = size(2, 1, 1, 1, [1, 1], CoordinateSpace::LogicalPoints);
        let frames = [[255, 0, 0, 255].repeat(8), vec![0, 255, 0, 255]];
        let (_, image) = compose(&[left.clone(), gap], &frames, [-1, 0], [2, 1], 0).unwrap();
        assert_eq!(&image[8..16], &[0; 8]);
        let mut overlap = right;
        overlap.display.x = -2;
        let frames = [[0, 255, 0, 255].repeat(2), [255, 0, 0, 255].repeat(8)];
        let (_, image) = compose(&[overlap, left], &frames, [-2, 0], [0, 1], 0).unwrap();
        assert_eq!(&image[..4], &[255, 0, 0, 255]);
    }

    #[test]
    fn enforces_size_memory_and_invalid_selection_without_allocating_frames() {
        let eight_k = size(
            1,
            0,
            7680,
            4320,
            [7680, 4320],
            CoordinateSpace::PhysicalPixels,
        );
        assert!(plan(std::slice::from_ref(&eight_k), [0, 0], [7680, 4320], 0).is_ok());
        assert!(plan(
            std::slice::from_ref(&eight_k),
            [0, 0],
            [7680, 4320],
            MAX_SESSION_BYTES
        )
        .is_err());
        assert!(plan(std::slice::from_ref(&eight_k), [0, 0], [0, 1], 0).is_err());
        assert!(plan(&[eight_k], [i64::MIN, 0], [i64::MAX, 1], 0).is_err());
        let max = size(
            1,
            0,
            8000,
            8000,
            [8000, 8000],
            CoordinateSpace::PhysicalPixels,
        );
        let remaining = MAX_SESSION_BYTES - 64_000_000 * 8 - std::mem::size_of::<usize>() as u64;
        assert!(plan(std::slice::from_ref(&max), [0, 0], [8000, 8000], remaining).is_ok());
        assert!(plan(&[max], [0, 0], [8000, 8000], remaining + 1).is_err());
        let too_large = size(
            1,
            0,
            8001,
            8000,
            [8001, 8000],
            CoordinateSpace::PhysicalPixels,
        );
        assert!(plan(&[too_large], [0, 0], [8001, 8000], 0).is_err());
    }

    #[test]
    fn rejects_empty_gaps_bad_snapshots_and_duplicate_ids() {
        let left = size(1, -3, 1, 1, [1, 1], CoordinateSpace::PhysicalPixels);
        let right = size(2, 1, 1, 1, [1, 1], CoordinateSpace::PhysicalPixels);
        assert!(plan(&[left.clone(), right], [-2, 0], [1, 1], 0).is_err());
        assert!(plan(&[left.clone(), left.clone()], [-3, 0], [-2, 1], 0).is_err());
        assert!(compose(&[left], &[vec![0, 0, 0]], [-3, 0], [-2, 1], 0).is_err());
    }

    #[test]
    fn desktop_composition_includes_negative_origin_and_transparent_gap() {
        let left = size(1, -2, 2, 1, [2, 1], CoordinateSpace::PhysicalPixels);
        let right = size(2, 1, 1, 1, [1, 1], CoordinateSpace::PhysicalPixels);
        let displays = [left.display, right.display];
        let snapshots = vec![
            Snapshot {
                display_id: 1,
                width: 2,
                height: 1,
                rgba: [255, 0, 0, 255].repeat(2),
            },
            Snapshot {
                display_id: 2,
                width: 1,
                height: 1,
                rgba: vec![0, 255, 0, 255],
            },
        ];
        let (plan, image) = compose_desktop(&displays, snapshots, 0).unwrap();
        assert_eq!((plan.left, plan.width, plan.height), (-2, 4, 1));
        assert_eq!(
            image,
            [255, 0, 0, 255, 255, 0, 0, 255, 0, 0, 0, 0, 0, 255, 0, 255]
        );
        assert!(compose_desktop(&displays, vec![], 0).is_err());

        let snapshots = vec![
            Snapshot {
                display_id: 1,
                width: 2,
                height: 1,
                rgba: [255, 0, 0, 255].repeat(2),
            },
            Snapshot {
                display_id: 2,
                width: 1,
                height: 1,
                rgba: vec![0, 255, 0, 255],
            },
        ];
        let (plan, image) = compose_snapshots(&displays, snapshots, [2, 1], [-1, 0], 0).unwrap();
        assert_eq!((plan.left, plan.width, plan.height), (-1, 3, 1));
        assert_eq!(image, [255, 0, 0, 255, 0, 0, 0, 0, 0, 255, 0, 255]);
    }

    #[test]
    fn selected_whiteboards_match_mixed_scale_screenshots_without_copying_pixels() {
        use crate::output::{decode_captured_pixels, encode_whiteboard};

        let displays = [
            size(1, -2, 2, 1, [4, 2], CoordinateSpace::LogicalPoints).display,
            size(2, 1, 2, 1, [2, 1], CoordinateSpace::LogicalPoints).display,
        ];
        let snapshots = vec![
            Snapshot {
                display_id: 1,
                width: 4,
                height: 2,
                rgba: [255, 0, 0, 255].repeat(8),
            },
            Snapshot {
                display_id: 2,
                width: 2,
                height: 1,
                rgba: [0, 255, 0, 255].repeat(2),
            },
        ];
        assert!(plan_blank_selection(&displays, &snapshots, [0, 0], [1, 1]).is_err());
        let board = plan_blank_selection(&displays, &snapshots, [2, 1], [-1, 0]).unwrap();
        let (screenshot, _) = compose_snapshots(&displays, snapshots, [-1, 0], [2, 1], 0).unwrap();
        assert_eq!(board, screenshot);
        assert_eq!(
            (board.left, board.top, board.width, board.height),
            (-1, 0, 6, 2)
        );
        for (transparent, channel) in [(false, 255), (true, 0)] {
            let image = encode_whiteboard(board.width, board.height, transparent, 0).unwrap();
            assert_eq!(
                decode_captured_pixels(&image.png, image.width, image.height).unwrap(),
                [channel; 48],
            );
        }
    }
}
