use crate::capture::CapturedImage;
use crate::geometry::PixelRect;
use crate::selection::Rect;
use serde::{Deserialize, Serialize};

#[derive(Clone, Copy, Debug, Default, Deserialize, Eq, PartialEq, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum ToolbarAlignment {
    Left,
    #[default]
    Right,
}

impl ToolbarAlignment {
    pub(crate) fn is_default(&self) -> bool {
        *self == Self::default()
    }
}

#[derive(Clone, Copy, Debug, Serialize)]
pub struct EditorLayout {
    pub window: [f64; 4],
    pub image: [f64; 4],
    pub toolbar: [f64; 4],
    pub panel: [f64; 4],
    pub vertical: bool,
    pub alignment: ToolbarAlignment,
    #[serde(rename = "unitsPerPoint", skip_serializing_if = "Option::is_none")]
    pub units_per_point: Option<f64>,
}

impl EditorLayout {
    pub fn controls_fit_at(self, origin: [f64; 2], work: [f64; 4]) -> bool {
        [self.toolbar, self.panel]
            .into_iter()
            .all(|[x, y, width, height]| {
                let left = origin[0] + x;
                let top = origin[1] + y;
                left >= work[0]
                    && top >= work[1]
                    && left + width <= work[0] + work[2]
                    && top + height <= work[1] + work[3]
            })
    }
}

/// Place the live scroll controls entirely in the selected display's work area,
/// with a gap that keeps the window and its border outside the captured pixels.
pub fn scroll_control_bounds(area: Rect, work: Rect, units_per_point: f64) -> Option<Rect> {
    if !units_per_point.is_finite() || units_per_point <= 0.0 {
        return None;
    }
    let right = work.x.checked_add(i64::from(work.width))?;
    let bottom = work.y.checked_add(i64::from(work.height))?;
    let area_right = area.x.checked_add(i64::from(area.width))?;
    let area_bottom = area.y.checked_add(i64::from(area.height))?;
    let gap = (8.0 * units_per_point).ceil() as i64;
    for (width, height) in scroll_control_sizes(work, units_per_point) {
        let x = area.x.clamp(work.x, right - i64::from(width));
        let y = area.y.clamp(work.y, bottom - i64::from(height));
        for (x, y) in [
            area_bottom.checked_add(gap).map(|y| (x, y)),
            area.y
                .checked_sub(gap)
                .and_then(|top| top.checked_sub(i64::from(height)))
                .map(|y| (x, y)),
            area_right.checked_add(gap).map(|x| (x, y)),
            area.x
                .checked_sub(gap)
                .and_then(|left| left.checked_sub(i64::from(width)))
                .map(|x| (x, y)),
        ]
        .into_iter()
        .flatten()
        {
            let controls = Rect {
                x,
                y,
                width,
                height,
            };
            if work.contains_rect(controls) {
                return Some(controls);
            }
        }
    }
    None
}

fn scroll_control_sizes(work: Rect, units_per_point: f64) -> impl Iterator<Item = (u32, u32)> {
    [(320.0, 108.0), (180.0, 132.0)]
        .into_iter()
        .filter(move |_| units_per_point.is_finite() && units_per_point > 0.0)
        .map(move |(width, height)| {
            (
                (width * units_per_point).round().max(1.0) as u32,
                (height * units_per_point).round().max(1.0) as u32,
            )
        })
        .filter(move |(width, height)| *width <= work.width && *height <= work.height)
}

fn centered_scroll_controls(work: Rect, units_per_point: f64) -> Option<Rect> {
    let (width, height) = scroll_control_sizes(work, units_per_point).next()?;
    let bounds = Rect {
        x: work.x.checked_add(i64::from((work.width - width) / 2))?,
        y: work.y.checked_add(i64::from((work.height - height) / 2))?,
        width,
        height,
    };
    work.contains_rect(bounds).then_some(bounds)
}

fn scroll_control_disjoint(a: Rect, b: Rect) -> bool {
    let right = |rect: Rect| i128::from(rect.x) + i128::from(rect.width);
    let bottom = |rect: Rect| i128::from(rect.y) + i128::from(rect.height);
    right(a) <= i128::from(b.x)
        || right(b) <= i128::from(a.x)
        || bottom(a) <= i128::from(b.y)
        || bottom(b) <= i128::from(a.y)
}

/// Return the control geometry and whether showing it must pause live capture.
pub fn scroll_control_placement(
    area: Rect,
    primary: (Rect, f64),
    alternatives: impl IntoIterator<Item = (Rect, f64)>,
) -> Option<(Rect, bool)> {
    let (work, units_per_point) = primary;
    if let Some(bounds) = scroll_control_bounds(area, work, units_per_point) {
        return Some((bounds, false));
    }
    for (other_work, other_units) in alternatives {
        if !scroll_control_disjoint(area, other_work) {
            continue;
        }
        if let Some(bounds) = centered_scroll_controls(other_work, other_units) {
            return Some((bounds, false));
        }
    }
    centered_scroll_controls(work, units_per_point).map(|bounds| (bounds, true))
}

#[cfg(test)]
#[test]
fn scroll_controls_keep_a_gap_on_a_negative_origin_scaled_display() {
    let work = Rect {
        x: -1200,
        y: 0,
        width: 1200,
        height: 900,
    };
    let area = Rect {
        x: -1200,
        y: 0,
        width: 900,
        height: 900,
    };
    assert_eq!(
        scroll_control_bounds(area, work, 1.5),
        Some(Rect {
            x: -288,
            y: 0,
            width: 270,
            height: 198
        }),
    );
    assert_eq!(scroll_control_bounds(work, work, 1.5), None);
}

#[cfg(test)]
#[test]
fn fullscreen_scroll_controls_use_a_disjoint_display_at_its_own_scale() {
    let selected = Rect {
        x: 0,
        y: 0,
        width: 1920,
        height: 1080,
    };
    let almost_disjoint = Rect {
        x: 1919,
        y: 0,
        width: 800,
        height: 600,
    };
    let other = Rect {
        x: -1440,
        y: -1000,
        width: 1000,
        height: 600,
    };
    assert_eq!(
        scroll_control_placement(
            selected,
            (selected, 1.0),
            [(almost_disjoint, 1.0), (other, 1.5)]
        ),
        Some((
            Rect {
                x: -1180,
                y: -781,
                width: 480,
                height: 162,
            },
            false,
        ))
    );
    assert_eq!(
        scroll_control_placement(selected, (selected, 1.25), []),
        Some((
            Rect {
                x: 760,
                y: 472,
                width: 400,
                height: 135,
            },
            true,
        ))
    );
}

pub fn centered_in_work_area(origin: [i32; 2], work: [u32; 2], outer: [u32; 2]) -> [i32; 2] {
    std::array::from_fn(|axis| {
        origin[axis].saturating_add((work[axis].saturating_sub(outer[axis]) / 2) as i32)
    })
}

#[cfg(test)]
#[test]
fn centers_popup_in_a_secondary_work_area_with_negative_coordinates() {
    assert_eq!(
        centered_in_work_area([-1600, -80], [1600, 860], [814, 590]),
        [-1207, 55]
    );
    assert_eq!(
        centered_in_work_area([1920, -500], [600, 400], [814, 590]),
        [1920, -500]
    );
}

/// The native event loop serializes focus and settings updates to this override.
#[derive(Default)]
pub struct FocusPriority(std::sync::atomic::AtomicU8);

impl FocusPriority {
    pub fn saved(&self) -> Option<bool> {
        match self.0.load(std::sync::atomic::Ordering::Acquire) {
            1 => Some(false),
            2 => Some(true),
            _ => None,
        }
    }
    pub fn begin(&self, previous: bool) {
        if self.saved().is_none() {
            self.0.store(
                if previous { 2 } else { 1 },
                std::sync::atomic::Ordering::Release,
            );
        }
    }
    pub fn configure(&self, requested: bool) -> bool {
        if self.saved().is_some() {
            self.0.store(
                if requested { 2 } else { 1 },
                std::sync::atomic::Ordering::Release,
            );
            true
        } else {
            requested
        }
    }
    pub fn restorable(&self, owned_dialog: bool) -> Option<bool> {
        if owned_dialog {
            None
        } else {
            self.saved()
        }
    }
    pub fn finish(&self) {
        self.0.store(0, std::sync::atomic::Ordering::Release);
    }
}

/// A dismissed result must ignore queued readiness notifications from its old WebView image.
pub fn editor_can_show(generation: u64, pending: u64, visible: bool) -> bool {
    visible || (pending != 0 && pending == generation)
}

pub fn editor_area_covered(area: Rect, work_areas: impl IntoIterator<Item = [f64; 4]>) -> bool {
    let left = area.x as f64;
    let top = area.y as f64;
    let right = left + f64::from(area.width);
    let bottom = top + f64::from(area.height);
    let mut edges = vec![left, right];
    let mut covering: Vec<_> = work_areas
        .into_iter()
        .filter_map(|[x, y, width, height]| {
            let clipped = [
                x.max(left),
                y.max(top),
                (x + width).min(right),
                (y + height).min(bottom),
            ];
            (clipped[0] < clipped[2] && clipped[1] < clipped[3]).then(|| {
                edges.extend([clipped[0], clipped[2]]);
                clipped
            })
        })
        .collect();
    edges.sort_unstable_by(f64::total_cmp);
    edges.dedup();
    covering.sort_unstable_by(|a, b| a[1].total_cmp(&b[1]));
    edges.windows(2).all(|band| {
        let mut covered = top;
        for &[x1, y1, x2, y2] in &covering {
            if y1 > covered {
                break;
            }
            if x1 <= band[0] && x2 >= band[1] {
                covered = covered.max(y2);
            }
        }
        covered >= bottom
    })
}

pub fn editor_drop_area(area: Rect, work: [f64; 4]) -> Rect {
    let fit = |position: i64, size: u32, start: f64, extent: f64| {
        let end = start + extent - f64::from(size);
        // A large image can pan between its edges while covering the work area.
        let first = start.min(end).ceil() as i64;
        let last = start.max(end).floor() as i64;
        if first <= last {
            position.clamp(first, last)
        } else {
            start.round() as i64
        }
    };
    Rect {
        x: fit(area.x, area.width, work[0], work[2]),
        y: fit(area.y, area.height, work[1], work[3]),
        ..area
    }
}

/// All coordinates use the capture desktop's units (pixels on Windows, points on macOS).
pub fn editor_layout(
    area: Rect,
    work: [f64; 4],
    units_per_point: f64,
    alignment: ToolbarAlignment,
) -> EditorLayout {
    let [x, y, width, height] = [
        area.x as f64,
        area.y as f64,
        f64::from(area.width),
        f64::from(area.height),
    ];
    let gap = (6.0 * units_per_point).round();
    let length = (380.0 * units_per_point).round();
    let thickness = (36.0 * units_per_point).round();
    let horizontal = [length.min(work[2]), thickness.min(work[3])];
    let vertical_size = [thickness.min(work[2]), length.min(work[3])];
    let right = work[0] + work[2];
    let bottom = work[1] + work[3];
    let horizontal_panel_width = (736.0 * units_per_point).round().min(work[2]);
    let side_panel_width = length.min(work[2]);
    let side_panel_height = (480.0 * units_per_point).round().min(work[3]);
    let panel_height = (136.0 * units_per_point).round().min(work[3]);
    let horizontal_x = match alignment {
        ToolbarAlignment::Left => x,
        ToolbarAlignment::Right => x + width - horizontal[0],
    };
    // A compact panel reserves a control row, status text, and a recovery button.
    let min_panel_height = (96.0 * units_per_point).round();
    let min_panel_width = (142.0 * units_per_point).round();
    enum Side {
        Below,
        Above,
        Right,
        Left,
    }
    let mut margins = [
        (
            Side::Below,
            bottom - y - height - gap - horizontal[1],
            panel_height,
            min_panel_height,
        ),
        (
            Side::Above,
            y - work[1] - gap - horizontal[1],
            panel_height,
            min_panel_height,
        ),
        (
            Side::Right,
            right - x - width - gap - vertical_size[0],
            side_panel_width,
            min_panel_width,
        ),
        (
            Side::Left,
            x - work[0] - gap - vertical_size[0],
            side_panel_width,
            min_panel_width,
        ),
    ];
    if alignment == ToolbarAlignment::Left {
        margins.swap(2, 3);
    }
    let outer_panel = margins[..2]
        .iter()
        .find(|(_, space, reserve, _)| space >= reserve)
        .or_else(|| {
            margins[..2]
                .iter()
                .find(|(_, space, _, minimum)| space >= minimum)
        })
        .or_else(|| {
            margins[2..]
                .iter()
                .find(|(_, space, reserve, _)| space >= reserve)
        })
        .or_else(|| {
            margins
                .iter()
                .rev()
                .filter(|(_, space, _, minimum)| space >= minimum)
                .max_by(|(_, a, a_reserve, _), (_, b, b_reserve, _)| {
                    (a / a_reserve).total_cmp(&(b / b_reserve))
                })
        });
    let side = outer_panel
        .or_else(|| margins.iter().find(|(_, space, ..)| *space >= 0.0))
        .map(|(side, ..)| side);
    let (bar_x, bar_y, [bar_width, bar_height], vertical, before) = match side {
        Some(Side::Below) => (horizontal_x, y + height + gap, horizontal, false, false),
        Some(Side::Above) => (
            horizontal_x,
            y - gap - horizontal[1],
            horizontal,
            false,
            true,
        ),
        Some(Side::Right) => (x + width + gap, y, vertical_size, true, false),
        Some(Side::Left) => (x - gap - vertical_size[0], y, vertical_size, true, true),
        None => (
            horizontal_x,
            y + height - horizontal[1],
            horizontal,
            false,
            true,
        ),
    };
    let bar_x = bar_x.clamp(work[0], right - bar_width);
    let bar_y = bar_y.clamp(work[1], bottom - bar_height);
    let before_space = if vertical {
        bar_x - work[0]
    } else {
        bar_y - work[1]
    }
    .max(0.0);
    let after_space = if vertical {
        right - bar_x - bar_width
    } else {
        bottom - bar_y - bar_height
    }
    .max(0.0);
    let available = if outer_panel.is_none() {
        before_space.max(after_space)
    } else if before {
        before_space
    } else {
        after_space
    };
    let [panel_width, panel_height] = if vertical {
        [side_panel_width.min(available), side_panel_height]
    } else {
        // A wider panel wraps when the shared edge is too close to the work area boundary.
        let aligned_space = match alignment {
            ToolbarAlignment::Left => right - bar_x,
            ToolbarAlignment::Right => bar_x + bar_width - work[0],
        };
        [
            horizontal_panel_width.min(aligned_space),
            panel_height.min(available),
        ]
    };
    // Parameters may overlap the image; the primary controls stay beside it.
    let panel_x = if vertical {
        if bar_x + bar_width + panel_width <= right && !before {
            bar_x + bar_width
        } else if bar_x - panel_width >= work[0] {
            bar_x - panel_width
        } else {
            bar_x + bar_width
        }
    } else if alignment == ToolbarAlignment::Right {
        bar_x + bar_width - panel_width
    } else {
        bar_x
    }
    .clamp(work[0], right - panel_width);
    let panel_y = if vertical {
        bar_y
    } else if before && before_space >= panel_height {
        bar_y - panel_height
    } else if after_space >= panel_height {
        bar_y + bar_height
    } else {
        bar_y - panel_height
    }
    .clamp(work[1], bottom - panel_height);
    let left = x.min(bar_x).min(panel_x);
    let top = y.min(bar_y).min(panel_y);
    EditorLayout {
        window: [
            left,
            top,
            (x + width)
                .max(bar_x + bar_width)
                .max(panel_x + panel_width)
                - left,
            (y + height)
                .max(bar_y + bar_height)
                .max(panel_y + panel_height)
                - top,
        ],
        image: [x - left, y - top, width, height],
        toolbar: [bar_x - left, bar_y - top, bar_width, bar_height],
        panel: [panel_x - left, panel_y - top, panel_width, panel_height],
        vertical,
        alignment,
        units_per_point: None,
    }
}

/// Calculate in device pixels before converting macOS layout coordinates to points.
pub fn pin_toolbar_layout(
    area: Rect,
    work: [f64; 4],
    scale: f64,
    physical_pixels: bool,
    alignment: ToolbarAlignment,
) -> EditorLayout {
    let mut layout = editor_layout(area, work, scale, alignment);
    if !physical_pixels {
        for rect in [
            &mut layout.window,
            &mut layout.image,
            &mut layout.toolbar,
            &mut layout.panel,
        ] {
            for value in rect {
                *value /= scale;
            }
        }
    }
    layout
}

/// Logical client size; leave room for native title bars, taskbars and screen edges.
pub fn settings_size(work_width: f64, work_height: f64) -> [f64; 2] {
    [
        (work_width - 48.0).clamp(1.0, 880.0),
        (work_height - 80.0).clamp(1.0, 620.0),
    ]
}

pub fn image_size(image: [u32; 2], work: [f64; 2], scale: f64, toolbar: bool) -> [f64; 2] {
    // A new pin starts at source pixels; only explicit wheel input changes its scale.
    if !toolbar {
        return image.map(|dimension| f64::from(dimension) / scale);
    }
    let bar = 104.0;
    let available = [(work[0] - 32.0).max(1.0), (work[1] - 32.0 - bar).max(1.0)];
    let factor = (available[0] / (f64::from(image[0]) / scale))
        .min(available[1] / (f64::from(image[1]) / scale))
        .min(1.0);
    let width = (f64::from(image[0]) / scale * factor).max(360.0_f64.min(available[0]));
    [width, f64::from(image[1]) / scale * factor + bar]
}

#[derive(Clone, Copy, Debug)]
pub struct PinZoom {
    pub position: [i32; 2],
    pub size: [u32; 2],
    center: [f64; 2],
    scale: f64,
}

impl PinZoom {
    pub fn new(position: [i32; 2], size: [u32; 2], image: [u32; 2]) -> Result<Self, String> {
        if size.contains(&0) || image.contains(&0) {
            return Err("Invalid image zoom".into());
        }
        Ok(Self {
            position,
            size,
            center: std::array::from_fn(|axis| {
                f64::from(position[axis]) + f64::from(size[axis]) / 2.0
            }),
            scale: contained_image_scale(size, image),
        })
    }

    pub fn zoomed(
        self,
        position: [i32; 2],
        size: [u32; 2],
        image: [u32; 2],
        factor: f64,
    ) -> Result<Self, String> {
        let mut next = self.rebased(position, size, image)?;
        (next.position, next.size, next.scale) =
            zoom_bounds(next.center, image, next.scale, factor)?;
        Ok(next)
    }

    pub fn zoomed_to_percent(
        self,
        position: [i32; 2],
        size: [u32; 2],
        image: [u32; 2],
        percent: f64,
    ) -> Result<Self, String> {
        if !percent.is_finite() || percent <= 0.0 || percent > 800.0 {
            return Err("缩放比例必须大于 0% 且不超过 800%。".into());
        }
        let mut next = self.rebased(position, size, image)?;
        (next.position, next.size, next.scale) =
            scaled_zoom_bounds(next.center, image, percent / 100.0)?;
        Ok(next)
    }

    /// Shrink an oriented image around its tracked center to a physical-pixel side limit.
    pub fn thumbnail(
        self,
        position: [i32; 2],
        size: [u32; 2],
        image: [u32; 2],
        max_side: u32,
    ) -> Result<Self, String> {
        if max_side == 0 {
            return Err("Invalid image zoom".into());
        }
        let next = self.rebased(position, size, image)?;
        if size[0].max(size[1]) <= max_side {
            return Ok(next);
        }
        let longest = u64::from(image[0].max(image[1]));
        let target = image.map(|side| {
            let numerator = u64::from(side) * u64::from(max_side);
            ((numerator + longest / 2) / longest).max(1) as u32
        });
        next.with_exact_size(image, target)
    }

    /// Restore measured physical dimensions about the current window center.
    pub fn restored_size(
        self,
        position: [i32; 2],
        size: [u32; 2],
        image: [u32; 2],
        target: [u32; 2],
    ) -> Result<Self, String> {
        self.rebased(position, size, image)?
            .with_exact_size(image, target)
    }

    /// Project an oriented source region into the measured physical window.
    pub fn region_thumbnail(
        position: [i32; 2],
        size: [u32; 2],
        image: [u32; 2],
        region: PixelRect,
        fill_viewport: bool,
    ) -> Result<Self, String> {
        let start = [region.x, region.y];
        let extent = [region.width, region.height];
        if size.contains(&0) || !region.fits(image[0], image[1]) {
            return Err("缩略区域必须在贴图范围内且至少包含一个像素。".into());
        }
        if start == [0, 0] && extent == image {
            return Self::new(position, size, image);
        }

        // Keep the viewport's scale exact so each physical boundary is rounded once.
        let contained_axis = usize::from(
            u64::from(size[0]) * u64::from(image[1]) > u64::from(size[1]) * u64::from(image[0]),
        );
        let mut origin = [0; 2];
        let mut target = [0; 2];
        for axis in 0..2 {
            let scale_axis = if fill_viewport { axis } else { contained_axis };
            let numerator = u128::from(size[scale_axis]);
            let denominator = u128::from(image[scale_axis]);
            let padding =
                u128::from(size[axis]) * denominator - u128::from(image[axis]) * numerator;
            let project = |point| {
                ((padding + 2 * u128::from(point) * numerator + denominator) / (2 * denominator))
                    as u32
            };
            let image_end = project(image[axis]).max(1);
            // At deep zoom a region can round to zero width, including at the far edge.
            let lower = project(start[axis]).min(image_end - 1);
            let upper = project(start[axis] + extent[axis]).max(lower + 1);
            origin[axis] = i32::try_from(i64::from(position[axis]) + i64::from(lower))
                .map_err(|_| "贴图位置超出可用范围。")?;
            target[axis] = upper - lower;
        }
        Self::new(origin, target, extent)
    }

    /// Restore the original physical dimensions and offset at the current region position.
    pub fn restored_region(
        position: [i32; 2],
        image: [u32; 2],
        full_size: [u32; 2],
        thumbnail_size: [u32; 2],
        region_offset: [u32; 2],
    ) -> Result<Self, String> {
        if thumbnail_size.contains(&0) || image.contains(&0) {
            return Err("无效的贴图缩略尺寸。".into());
        }
        let mut origin = [0; 2];
        for axis in 0..2 {
            if region_offset[axis]
                .checked_add(thumbnail_size[axis])
                .is_none_or(|boundary| boundary > full_size[axis])
            {
                return Err("无效的贴图缩略位置。".into());
            }
            origin[axis] =
                i32::try_from(i64::from(position[axis]) - i64::from(region_offset[axis]))
                    .map_err(|_| "贴图位置超出可用范围。")?;
        }
        Self::new(origin, full_size, image)
    }

    fn with_exact_size(self, image: [u32; 2], target: [u32; 2]) -> Result<Self, String> {
        if target.contains(&0) {
            return Err("Invalid image zoom".into());
        }
        if target == self.size {
            return Ok(self);
        }
        let origin = rounded_zoom_origin(self.center, target);
        if !origin
            .iter()
            .all(|value| (f64::from(i32::MIN)..=f64::from(i32::MAX)).contains(value))
        {
            return Err("贴图位置超出可用范围。".into());
        }
        Ok(Self {
            position: origin.map(|value| value as i32),
            size: target,
            scale: contained_image_scale(target, image),
            ..self
        })
    }

    /// Update the stored zoom from measured native geometry after a move or DPI change.
    pub fn rebased(
        self,
        position: [i32; 2],
        size: [u32; 2],
        image: [u32; 2],
    ) -> Result<Self, String> {
        if size.contains(&0) || image.contains(&0) {
            return Err("Invalid image zoom".into());
        }
        if size != self.size {
            // Native DPI resizing changes the displayed scale independently of wheel input.
            Self::new(position, size, image)
        } else {
            Ok(Self {
                position,
                center: std::array::from_fn(|axis| {
                    self.center[axis] + f64::from(position[axis]) - f64::from(self.position[axis])
                }),
                ..self
            })
        }
    }
}

fn contained_image_scale(size: [u32; 2], image: [u32; 2]) -> f64 {
    (f64::from(size[0]) / f64::from(image[0])).min(f64::from(size[1]) / f64::from(image[1]))
}

fn rounded_zoom_origin(center: [f64; 2], size: [u32; 2]) -> [f64; 2] {
    std::array::from_fn(|axis| (center[axis] - f64::from(size[axis]) / 2.0).round())
}

/// Resize the view around its centre; the encoded source pixels remain untouched.
fn zoom_bounds(
    center: [f64; 2],
    image: [u32; 2],
    current_scale: f64,
    factor: f64,
) -> Result<([i32; 2], [u32; 2], f64), String> {
    if !factor.is_finite() || factor <= 0.0 || !current_scale.is_finite() || current_scale <= 0.0 {
        return Err("Invalid image zoom".into());
    }
    scaled_zoom_bounds(center, image, current_scale * factor)
}

fn scaled_zoom_bounds(
    center: [f64; 2],
    image: [u32; 2],
    requested_scale: f64,
) -> Result<([i32; 2], [u32; 2], f64), String> {
    if center.iter().any(|value| !value.is_finite()) || image.contains(&0) {
        return Err("Invalid image zoom".into());
    }
    let maximum = 8.0_f64.min(32768.0 / f64::from(image[0].max(image[1])));
    let minimum = 1.0 / f64::from(image[0].max(image[1]));
    let scale = requested_scale.clamp(minimum, maximum);
    let target = image.map(|dimension| (f64::from(dimension) * scale).round().max(1.0) as u32);
    let origin = rounded_zoom_origin(center, target)
        .map(|value| value.clamp(f64::from(i32::MIN), f64::from(i32::MAX)) as i32);
    Ok((origin, target, scale))
}

/// Convert Tauri window geometry into one global space; image offsets already use that space.
pub fn pin_snap_rect(
    position: [i32; 2],
    size: [u32; 2],
    scale: f64,
    image: Option<[f64; 4]>,
) -> Option<[f64; 4]> {
    if !scale.is_finite() || scale <= 0.0 {
        return None;
    }
    let local = image.unwrap_or([
        0.0,
        0.0,
        f64::from(size[0]) / scale,
        f64::from(size[1]) / scale,
    ]);
    if !local.iter().all(|n| n.is_finite()) || local[2] <= 0.0 || local[3] <= 0.0 {
        return None;
    }
    Some([
        f64::from(position[0]) / scale + local[0],
        f64::from(position[1]) / scale + local[1],
        local[2],
        local[3],
    ])
}

/// Return a new client origin for an unreachable pin, in shared desktop units.
/// `image` and `target_image` are local to the measured and proposed clients, respectively.
/// `None` uses the whole corresponding client.
pub fn offscreen_pin_position(
    shell: [f64; 4],
    image: Option<[f64; 4]>,
    target_size: [f64; 2],
    target_image: Option<[f64; 4]>,
    displays: &[[f64; 4]],
    work_area: [f64; 4],
) -> Result<Option<[f64; 2]>, String> {
    let invalid = || "贴图或显示器范围无效。".to_owned();
    let edges = |[x, y, width, height]: [f64; 4]| {
        let start = [x, y];
        let end = [x + width, y + height];
        (0..2)
            .all(|axis| start[axis].is_finite() && end[axis].is_finite() && end[axis] > start[axis])
            .then_some((start, end))
            .ok_or_else(invalid)
    };
    let (origin, _) = edges(shell)?;
    let (work_start, work_end) = edges(work_area)?;
    edges([0.0, 0.0, target_size[0], target_size[1]])?;
    if displays.is_empty() {
        return Err("没有可用于恢复贴图的显示器。".into());
    }
    let current_edges = image.map(edges).transpose()?;
    let target_edges = target_image.map(edges).transpose()?;
    let clip = |image_edges: Option<([f64; 2], [f64; 2])>, size: [f64; 2]| {
        let (start, end) = image_edges.unwrap_or(([0.0; 2], size));
        (
            std::array::from_fn::<_, 2, _>(|axis| start[axis].clamp(0.0, size[axis])),
            std::array::from_fn::<_, 2, _>(|axis| end[axis].clamp(0.0, size[axis])),
        )
    };
    let (image_start, image_end) = clip(current_edges, [shell[2], shell[3]]);
    let mut reachable = false;
    for &display in displays {
        let (display_start, display_end) = edges(display)?;
        reachable |= (0..2).all(|axis| {
            (origin[axis] + image_start[axis]).max(display_start[axis])
                < (origin[axis] + image_end[axis]).min(display_end[axis])
        });
    }
    if reachable {
        return Ok(None);
    }

    let (image_start, image_end) = clip(target_edges, target_size);
    let mut position = origin;
    for axis in 0..2 {
        if image_start[axis] >= image_end[axis] {
            return Err(invalid());
        }
        let (start, end) = if target_size[axis] <= work_area[axis + 2] {
            (
                work_start[axis],
                work_start[axis] + (work_area[axis + 2] - target_size[axis]),
            )
        } else {
            // Fit the image itself if possible. A larger image can cover the work area.
            (
                work_start[axis] - image_start[axis],
                work_end[axis] - image_end[axis],
            )
        };
        if !start.is_finite() || !end.is_finite() {
            return Err(invalid());
        }
        position[axis] = origin[axis].clamp(start.min(end), start.max(end));
    }
    edges([position[0], position[1], target_size[0], target_size[1]])?;
    Ok(Some(position))
}

/// Snap in shared desktop units: physical pixels on Windows, logical points on macOS.
pub fn snap_position(
    image: [f64; 4],
    work: [f64; 4],
    others: &[[f64; 4]],
    threshold: f64,
) -> [f64; 2] {
    let mut result = [image[0], image[1]];
    if !image.iter().chain(work.iter()).all(|n| n.is_finite())
        || !threshold.is_finite()
        || threshold < 0.0
    {
        return result;
    }
    for axis in 0..2 {
        let cross = 1 - axis;
        let mut targets = vec![work[axis], work[axis] + work[axis + 2] - image[axis + 2]];
        for other in others {
            if !other.iter().all(|n| n.is_finite())
                || image[cross] > other[cross] + other[cross + 2] + threshold
                || image[cross] + image[cross + 2] < other[cross] - threshold
            {
                continue;
            }
            targets.extend([
                other[axis] - image[axis + 2],
                other[axis] + other[axis + 2],
                other[axis],
                other[axis] + other[axis + 2] - image[axis + 2],
            ]);
        }
        if let Some(target) = targets
            .into_iter()
            .filter(|n| (*n - image[axis]).abs() <= threshold)
            .min_by(|a, b| (a - image[axis]).abs().total_cmp(&(b - image[axis]).abs()))
        {
            result[axis] = target;
        }
    }
    result
}

pub trait PreviewWindow {
    fn set_on_top(&self, on_top: bool) -> Result<(), String>;
}

pub trait CaptureWindow {
    fn is_visible(&self) -> Result<bool, String>;
    fn is_focused(&self) -> Result<bool, String>;
    fn hide(&self) -> Result<(), String>;
    fn wait_until_hidden(&self) -> Result<(), String>;
    fn verify_hidden(&self) -> Result<(), String>;
    fn show(&self) -> Result<(), String>;
    fn focus(&self) -> Result<(), String>;
}

/// Restore the previous visibility and focus on every capture exit, including unwind.
pub fn with_window_hidden<T>(
    window: &impl CaptureWindow,
    capture: impl FnOnce() -> Result<T, String>,
) -> Result<T, String> {
    with_window_hidden_unless(window, capture, |_| false)
}

/// Successful capture may hand focus to an image window instead of restoring settings.
pub fn with_window_hidden_unless<T>(
    window: &impl CaptureWindow,
    capture: impl FnOnce() -> Result<T, String>,
    keep_hidden: impl FnOnce(&T) -> bool,
) -> Result<T, String> {
    struct Restore<'a, W: CaptureWindow> {
        window: &'a W,
        visible: bool,
        focused: bool,
    }
    impl<W: CaptureWindow> Drop for Restore<'_, W> {
        fn drop(&mut self) {
            if self.visible && self.window.show().is_ok() && self.focused {
                let _ = self.window.focus();
            }
        }
    }

    let visible = window.is_visible()?;
    let focused = visible && window.is_focused()?;
    let mut restore = Restore {
        window,
        visible,
        focused,
    };
    if visible {
        window.hide()?;
    }
    let result = window
        .wait_until_hidden()
        .and_then(|()| capture())
        .and_then(|image| window.verify_hidden().map(|()| image));
    if result.as_ref().is_ok_and(keep_hidden) {
        restore.visible = false;
        return result;
    }
    if visible {
        let restored = window
            .show()
            .and_then(|()| if focused { window.focus() } else { Ok(()) });
        if let Err(error) = restored {
            return Err(format!(
                "Capture ended but the window could not be restored: {error}"
            ));
        }
        restore.visible = false;
    }
    result
}

/// Desktop adapters own image window lifetime.
pub trait PinWindowManager {
    type WindowId;
    fn pin(&self, image: &CapturedImage) -> Result<Self::WindowId, String>;
    fn close(&self, id: &Self::WindowId) -> Result<(), String>;
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::Cell;

    #[test]
    fn foreground_priority_preserves_config_changes_until_focus_returns_to_the_editor() {
        let priority = FocusPriority::default();
        assert!(!priority.configure(false));
        priority.begin(false);
        priority.begin(true);
        assert_eq!(priority.saved(), Some(false));
        assert!(priority.configure(true));
        assert_eq!(priority.saved(), Some(true));
        assert!(priority.configure(false));
        assert_eq!(priority.saved(), Some(false));
        priority.finish();
        assert_eq!(priority.saved(), None);
        assert!(!priority.configure(false));
    }

    #[test]
    fn owned_dialog_focus_does_not_release_the_priority_override() {
        let priority = FocusPriority::default();
        priority.begin(false);
        assert_eq!(priority.restorable(true), None);
        assert!(priority.configure(true));
        assert_eq!(priority.restorable(true), None);
        assert_eq!(priority.restorable(false), Some(true));
        priority.finish();
        assert_eq!(priority.saved(), None);
    }

    #[test]
    fn foreground_priority_keeps_an_existing_topmost_preference() {
        let priority = FocusPriority::default();
        priority.begin(true);
        assert_eq!(priority.saved(), Some(true));
        priority.finish();
        assert!(priority.configure(true));
    }

    #[test]
    fn late_ready_cannot_reopen_a_closed_or_pinned_result() {
        assert!(editor_can_show(3, 3, false));
        assert!(editor_can_show(3, 0, true));
        assert!(!editor_can_show(3, 0, false));
        assert!(!editor_can_show(4, 3, false));
        assert!(!editor_can_show(0, 0, false));
        assert!(editor_can_show(4, 4, false));
    }

    #[test]
    fn editor_preserves_a_drop_across_contiguous_work_areas() {
        let area = Rect {
            x: -12,
            y: 32,
            width: 24,
            height: 20,
        };
        let left = [-960.0, 0.0, 960.0, 540.0];
        let right = [0.0, 0.0, 960.0, 540.0];
        assert!(editor_area_covered(area, [left, right]));
        assert!(!editor_area_covered(area, [left, [1.0, 0.0, 960.0, 540.0]]));
        assert!(!editor_area_covered(
            area,
            [left, [0.0, 40.0, 960.0, 540.0]]
        ));
    }

    #[test]
    fn editor_keeps_a_dropped_image_visible_where_it_fits() {
        let work = [-960.0, 20.0, 960.0, 550.0];
        let image = Rect {
            x: -5,
            y: 0,
            width: 120,
            height: 600,
        };
        let fitted = editor_drop_area(image, work);
        assert_eq!(fitted, Rect { x: -120, ..image });
        assert_eq!(
            editor_drop_area(Rect { y: -400, ..image }, work),
            Rect {
                x: -120,
                y: -30,
                ..image
            }
        );
        assert_eq!(
            editor_drop_area(
                Rect {
                    height: 100,
                    ..image
                },
                work
            ),
            Rect {
                x: -120,
                y: 20,
                height: 100,
                ..image
            }
        );
    }

    #[test]
    fn editor_detects_controls_offscreen_after_a_same_scale_drag() {
        let work = [0.0, 0.0, 1920.0, 1040.0];
        let area = Rect {
            x: 400,
            y: 200,
            width: 300,
            height: 160,
        };
        let before = editor_layout(area, work, 1.0, ToolbarAlignment::Right);
        assert!(before.controls_fit_at([before.window[0], before.window[1]], work));
        let moved = Rect { y: 870, ..area };
        assert!(
            !before.controls_fit_at([before.window[0], moved.y as f64 - before.image[1]], work,)
        );
        let after = editor_layout(moved, work, 1.0, ToolbarAlignment::Right);
        assert!(after.controls_fit_at([after.window[0], after.window[1]], work));
        assert_eq!(after.window[1] + after.image[1], moved.y as f64);
        assert_eq!(after.image[2..], before.image[2..]);
    }

    #[test]
    fn editor_keeps_capture_bounds_for_tiny_edge_and_cross_screen_regions() {
        for (area, work, scale) in [
            (
                Rect {
                    x: 300,
                    y: 200,
                    width: 600,
                    height: 400,
                },
                [0.0, 0.0, 1920.0, 1040.0],
                1.0,
            ),
            (
                Rect {
                    x: -1919,
                    y: 1010,
                    width: 2,
                    height: 2,
                },
                [-1920.0, 0.0, 1920.0, 1040.0],
                2.0,
            ),
            (
                Rect {
                    x: -100,
                    y: 0,
                    width: 1500,
                    height: 1080,
                },
                [0.0, 0.0, 1920.0, 1040.0],
                1.5,
            ),
            (
                Rect {
                    x: -900,
                    y: 40,
                    width: 800,
                    height: 500,
                },
                [-960.0, 24.0, 960.0, 516.0],
                1.0,
            ),
        ] {
            let layout = editor_layout(area, work, scale, ToolbarAlignment::Right);
            assert_eq!(layout.window[0] + layout.image[0], area.x as f64);
            assert_eq!(layout.window[1] + layout.image[1], area.y as f64);
            assert_eq!(
                layout.image[2..],
                [f64::from(area.width), f64::from(area.height)]
            );
            for rect in [layout.image, layout.toolbar] {
                assert!(rect[0] >= 0.0 && rect[1] >= 0.0);
                assert!(rect[0] + rect[2] <= layout.window[2]);
                assert!(rect[1] + rect[3] <= layout.window[3]);
            }
            let [bar_x, bar_y, bar_w, bar_h] = layout.toolbar;
            assert!(layout.window[0] + bar_x >= work[0]);
            assert!(layout.window[1] + bar_y >= work[1]);
            assert!(layout.window[0] + bar_x + bar_w <= work[0] + work[2]);
            assert!(layout.window[1] + bar_y + bar_h <= work[1] + work[3]);
        }
        let layout = editor_layout(
            Rect {
                x: 300,
                y: 200,
                width: 600,
                height: 400,
            },
            [0.0, 0.0, 1920.0, 1040.0],
            1.0,
            ToolbarAlignment::Right,
        );
        assert_eq!(layout.toolbar[1], 406.0);
        let bottom = editor_layout(
            Rect {
                x: 300,
                y: 900,
                width: 600,
                height: 100,
            },
            [0.0, 0.0, 1920.0, 1040.0],
            1.0,
            ToolbarAlignment::Right,
        );
        assert_eq!(
            bottom.window[1] + bottom.toolbar[1] + bottom.toolbar[3] + 6.0,
            900.0
        );
        assert_eq!(bottom.image[1], 178.0);
        assert_eq!(bottom.panel[1] + bottom.panel[3], bottom.toolbar[1]);
    }

    #[test]
    fn editor_prefers_a_margin_that_fits_the_toolbar_and_parameters() {
        let below_only_fits_toolbar = editor_layout(
            Rect {
                x: 300,
                y: 950,
                width: 80,
                height: 24,
            },
            [0.0, 0.0, 1920.0, 1040.0],
            1.25,
            ToolbarAlignment::Right,
        );
        let [_, image_y, ..] = below_only_fits_toolbar.image;
        let [_, bar_y, _, bar_height] = below_only_fits_toolbar.toolbar;
        let [_, panel_y, _, panel_height] = below_only_fits_toolbar.panel;
        assert_eq!(bar_y + bar_height + 8.0, image_y);
        assert_eq!(panel_y + panel_height, bar_y);
        assert_eq!(panel_height, 170.0);

        let sides_fit_more = editor_layout(
            Rect {
                x: 50,
                y: 100,
                width: 200,
                height: 160,
            },
            [0.0, 0.0, 1024.0, 360.0],
            1.0,
            ToolbarAlignment::Right,
        );
        let [image_x, _, image_width, _] = sides_fit_more.image;
        let [bar_x, _, bar_width, _] = sides_fit_more.toolbar;
        assert!(sides_fit_more.vertical);
        assert_eq!(image_x + image_width + 6.0, bar_x);
        assert_eq!(bar_x + bar_width, sides_fit_more.panel[0]);

        let compact_horizontal = editor_layout(
            Rect {
                x: 50,
                y: 20,
                width: 200,
                height: 196,
            },
            [0.0, 0.0, 1024.0, 360.0],
            1.0,
            ToolbarAlignment::Right,
        );
        assert!(!compact_horizontal.vertical);
        assert_eq!(compact_horizontal.panel[0], 0.0);
        assert_eq!(compact_horizontal.panel[2], 380.0);
        assert_eq!(compact_horizontal.panel[3], 102.0);
    }

    #[test]
    fn horizontal_toolbars_keep_the_same_edge_at_fractional_dpi() {
        let work = [-1200.0, -100.0, 1200.0, 900.0];
        for alignment in [ToolbarAlignment::Left, ToolbarAlignment::Right] {
            for x in [-1190, -850, -215] {
                let area = Rect {
                    x,
                    y: 40,
                    width: 200,
                    height: 180,
                };
                let layout = editor_layout(area, work, 1.25, alignment);
                let [bar_x, _, bar_width, _] = layout.toolbar;
                let [panel_x, _, panel_width, _] = layout.panel;
                assert_eq!(layout.alignment, alignment);
                assert!(!layout.vertical);
                assert!(layout.controls_fit_at([layout.window[0], layout.window[1]], work));
                assert!(panel_width >= bar_width);
                match alignment {
                    ToolbarAlignment::Left => {
                        assert_eq!(panel_x, bar_x);
                        assert_eq!(layout.window[0] + bar_x, (x as f64).min(-bar_width));
                    }
                    ToolbarAlignment::Right => {
                        assert_eq!(panel_x + panel_width, bar_x + bar_width);
                        assert_eq!(
                            layout.window[0] + bar_x + bar_width,
                            (x as f64 + 200.0).max(work[0] + bar_width)
                        );
                    }
                }
            }
        }
    }

    #[test]
    fn editor_uses_a_partial_outer_panel_for_full_width_captures() {
        let layout = editor_layout(
            Rect {
                x: 0,
                y: 150,
                width: 1920,
                height: 798,
            },
            [0.0, 0.0, 1920.0, 1000.0],
            1.0,
            ToolbarAlignment::Right,
        );
        assert_eq!(layout.window[1] + layout.image[1], 150.0);
        assert_eq!(layout.toolbar[1] + layout.toolbar[3] + 6.0, layout.image[1]);
        assert_eq!(layout.panel[1] + layout.panel[3], layout.toolbar[1]);
        assert_eq!(layout.panel[3], 108.0);
    }

    #[test]
    fn editor_reserves_recovery_space_when_the_outer_margin_is_too_short() {
        let layout = editor_layout(
            Rect {
                x: 0,
                y: 0,
                width: 1920,
                height: 922,
            },
            [0.0, 0.0, 1920.0, 1000.0],
            1.0,
            ToolbarAlignment::Right,
        );
        assert_eq!(layout.window[1] + layout.image[1], 0.0);
        assert_eq!(layout.toolbar[1], 928.0);
        assert_eq!(layout.panel[1] + layout.panel[3], layout.toolbar[1]);
        assert_eq!(layout.panel[3], 136.0);
    }

    #[test]
    fn compact_toolbar_uses_each_available_side_without_moving_the_image() {
        let work = [-1000.0, -100.0, 1000.0, 800.0];
        for (area, side) in [
            (
                Rect {
                    x: -700,
                    y: 100,
                    width: 300,
                    height: 200,
                },
                "bottom",
            ),
            (
                Rect {
                    x: -700,
                    y: 500,
                    width: 300,
                    height: 190,
                },
                "top",
            ),
            (
                Rect {
                    x: -900,
                    y: -100,
                    width: 500,
                    height: 800,
                },
                "right",
            ),
            (
                Rect {
                    x: -500,
                    y: -100,
                    width: 500,
                    height: 800,
                },
                "left",
            ),
            (
                Rect {
                    x: -1000,
                    y: -100,
                    width: 1000,
                    height: 800,
                },
                "overlay",
            ),
        ] {
            let layout = editor_layout(area, work, 1.0, ToolbarAlignment::Right);
            let [x, y, w, h] = layout.toolbar;
            let [ix, iy, iw, ih] = layout.image;
            assert_eq!(layout.window[0] + ix, area.x as f64);
            assert_eq!(layout.window[1] + iy, area.y as f64);
            assert_eq!([iw, ih], [area.width as f64, area.height as f64]);
            assert_eq!(layout.vertical, matches!(side, "left" | "right"));
            match side {
                "bottom" => assert_eq!(y, iy + ih + 6.0),
                "top" => assert_eq!(y + h + 6.0, iy),
                "right" => assert_eq!(x, ix + iw + 6.0),
                "left" => assert_eq!(x + w + 6.0, ix),
                _ => assert!(y >= iy && y + h <= iy + ih),
            }
            for rect in [layout.toolbar, layout.panel] {
                let ax = layout.window[0] + rect[0];
                let ay = layout.window[1] + rect[1];
                assert!(ax >= work[0] && ay >= work[1]);
                assert!(ax + rect[2] <= work[0] + work[2]);
                assert!(ay + rect[3] <= work[1] + work[3]);
            }
        }
    }

    #[test]
    fn parameter_panels_never_cover_the_primary_toolbar_in_narrow_work_areas() {
        for scale in [1.0, 1.25, 1.5, 2.0, 3.5] {
            for x in [0, 64, 128, 300, 600] {
                for height in [180, 400, 768] {
                    let layout = editor_layout(
                        Rect {
                            x,
                            y: 0,
                            width: 360,
                            height,
                        },
                        [0.0, 0.0, 1024.0, 768.0],
                        scale,
                        ToolbarAlignment::Right,
                    );
                    let [x, y, w, h] = layout.toolbar;
                    let [px, py, pw, ph] = layout.panel;
                    assert!(
                        pw == 0.0
                            || ph == 0.0
                            || px + pw <= x
                            || px >= x + w
                            || py + ph <= y
                            || py >= y + h,
                        "{layout:?}"
                    );
                }
            }
        }
    }

    #[test]
    fn fractional_dpi_does_not_put_source_pixels_between_device_pixels() {
        let area = Rect {
            x: -1850,
            y: 800,
            width: 41,
            height: 23,
        };
        let layout = editor_layout(
            area,
            [-1920.0, 0.0, 1920.0, 1040.0],
            1.1,
            ToolbarAlignment::Right,
        );
        for value in layout
            .window
            .into_iter()
            .chain(layout.image)
            .chain(layout.toolbar)
        {
            assert_eq!(value, value.round());
        }
        assert_eq!(layout.window[0] + layout.image[0], area.x as f64);
        assert_eq!(layout.window[1] + layout.image[1], area.y as f64);
        assert_eq!(layout.image[2..], [41.0, 23.0]);
    }

    #[test]
    fn pin_toolbar_roundtrips_odd_pixels_at_negative_origins_without_resampling() {
        let work = [-1920.0, -250.0, 1920.0, 1040.0];
        for scale in [1.25, 1.5, 2.0, 3.5] {
            for physical_pixels in [true, false] {
                let divisor = if physical_pixels { 1.0 } else { scale };
                for [width, height] in [[41, 23], [1, 3]] {
                    let mut area = Rect {
                        x: -1919,
                        y: -201,
                        width,
                        height,
                    };
                    for _ in 0..4 {
                        let layout = pin_toolbar_layout(
                            area,
                            work,
                            scale,
                            physical_pixels,
                            ToolbarAlignment::Right,
                        );
                        assert!((layout.image[2] * divisor - f64::from(width)).abs() < 1e-9);
                        assert!((layout.image[3] * divisor - f64::from(height)).abs() < 1e-9);
                        assert_eq!((layout.image[2] * divisor).round() as u32, width);
                        assert_eq!((layout.image[3] * divisor).round() as u32, height);
                        if physical_pixels {
                            let expected =
                                editor_layout(area, work, scale, ToolbarAlignment::Right);
                            assert_eq!(layout.window, expected.window);
                            assert_eq!(layout.image, expected.image);
                            assert_eq!(layout.toolbar, expected.toolbar);
                        }
                        let position = [
                            (layout.window[0] * divisor).round() + 35.0,
                            (layout.window[1] * divisor).round() - 17.0,
                        ];
                        let restored = Rect {
                            x: (position[0] + layout.image[0] * divisor).round() as i64,
                            y: (position[1] + layout.image[1] * divisor).round() as i64,
                            width: (layout.image[2] * divisor).round() as u32,
                            height: (layout.image[3] * divisor).round() as u32,
                        };
                        assert_eq!(restored.x, area.x + 35);
                        assert_eq!(restored.y, area.y - 17);
                        assert_eq!([restored.width, restored.height], [width, height]);
                        area = restored;
                    }
                }
            }
        }
    }

    #[test]
    fn pin_zoom_preserves_centre_and_aspect_and_rejects_invalid_input() {
        assert_eq!(
            zoom_bounds([200.0, 220.0], [600, 400], 1.0, 1.5).unwrap(),
            ([-250, -80], [900, 600], 1.5)
        );
        assert_eq!(
            zoom_bounds([0.0, 0.0], [600, 400], 1.0, 0.001).unwrap().1,
            [1, 1]
        );
        assert_eq!(
            zoom_bounds([0.0, 0.0], [600, 400], 1.0, 100.0).unwrap().1,
            [4800, 3200]
        );
        for factor in [f64::NAN, f64::INFINITY, 0.0, -1.0] {
            assert!(zoom_bounds([0.0, 0.0], [600, 400], 1.0, factor).is_err());
        }
        assert!(zoom_bounds([f64::NAN, 0.0], [600, 400], 1.0, 1.0).is_err());
        assert!(zoom_bounds([0.0, 0.0], [0, 400], 1.0, 1.0).is_err());
    }

    #[test]
    fn precision_wheel_accumulates_and_narrow_images_keep_their_centre() {
        for image in [[200, 100], [1, 1000]] {
            let center = image.map(|dimension| f64::from(dimension) / 2.0);
            let mut zoom = PinZoom::new([0, 0], image, image).unwrap();
            for _ in 0..200 {
                zoom = zoom
                    .zoomed(zoom.position, zoom.size, image, (-0.001_f64).exp())
                    .unwrap();
                for (axis, expected) in center.iter().enumerate() {
                    assert!(
                        (f64::from(zoom.position[axis]) + f64::from(zoom.size[axis]) / 2.0
                            - expected)
                            .abs()
                            <= 0.5
                    );
                }
            }
            assert!(zoom.size[1] < (f64::from(image[1]) * 0.83) as u32);
            assert!((zoom.scale - (-0.2_f64).exp()).abs() < 1e-12);
        }
    }

    #[test]
    fn pin_zoom_round_trip_keeps_the_dragged_negative_coordinate_anchor() {
        let image = [601, 403];
        let mut zoom = PinZoom::new([-1919, -201], image, image).unwrap();
        let factor = (-0.003_f64).exp();
        for _ in 0..100 {
            zoom = zoom
                .zoomed(zoom.position, zoom.size, image, factor)
                .unwrap();
        }
        for _ in 0..100 {
            zoom = zoom
                .zoomed(zoom.position, zoom.size, image, 1.0 / factor)
                .unwrap();
        }
        assert_eq!(zoom.size, image);
        assert_eq!(zoom.position, [-1919, -201]);
        let dragged = zoom.zoomed([-1019, 99], zoom.size, image, 1.1).unwrap();
        assert_eq!(dragged.center, [-718.5, 300.5]);
        assert!(
            (f64::from(dragged.position[0]) + f64::from(dragged.size[0]) / 2.0 - dragged.center[0])
                .abs()
                <= 0.5
        );
    }

    #[test]
    fn pin_zoom_reconciles_native_dpi_resizing_and_dragging() {
        let image = [600, 400];
        let zoom = PinZoom::new([0, 0], image, image).unwrap();
        let resized = zoom.zoomed([2000, 100], [1200, 800], image, 1.1).unwrap();
        assert_eq!(resized.size, [1320, 880]);
        assert_eq!(resized.position, [1940, 60]);
        assert_eq!(resized.center, [2600.0, 500.0]);
        let dragged = zoom.zoomed([100, 200], image, image, 2.0).unwrap();
        assert_eq!(dragged.size, [1200, 800]);
        assert_eq!(dragged.position, [-200, 0]);
    }

    #[test]
    fn precise_pin_zoom_uses_oriented_dimensions_and_rebases_after_wheel_or_dpi_changes() {
        use crate::image_transform::{ImageAppearance, ImageTransform};

        let source = [600, 400];
        let image = ImageAppearance::default()
            .transformed(ImageTransform::RotateClockwise)
            .orientation
            .dimensions(source);
        let origin = [-1500, -200];
        let start = PinZoom::new(origin, image, image).unwrap();
        let wheel = start.zoomed(origin, image, image, 0.5).unwrap();
        let exact = wheel
            .zoomed_to_percent(wheel.position, wheel.size, image, 125.0)
            .unwrap();
        assert_eq!(exact.size, [500, 750]);
        assert_eq!(exact.center, start.center);
        assert_eq!(exact.position, [-1550, -275]);

        let rebased = exact
            .zoomed_to_percent([-2000, 200], [800, 1200], image, 100.0)
            .unwrap();
        assert_eq!(rebased.center, [-1600.0, 800.0]);
        assert_eq!(rebased.position, [-1800, 500]);
        assert_eq!(rebased.size, image);
        assert_eq!(source, [600, 400]);
        assert_eq!(
            rebased
                .zoomed(rebased.position, rebased.size, image, 1.5)
                .unwrap()
                .size,
            [600, 900]
        );
    }

    #[test]
    fn precise_pin_zoom_rejects_invalid_percentages_and_limits_rounded_dimensions() {
        let image = [10000, 1];
        let zoom = PinZoom::new([0, 0], image, image).unwrap();
        let apply = |percent| zoom.zoomed_to_percent(zoom.position, zoom.size, image, percent);
        for percent in [f64::NAN, f64::INFINITY, 0.0, -1.0, 800.01] {
            assert!(apply(percent).is_err());
        }
        assert_eq!(apply(800.0).unwrap().size, [32768, 3]);
        assert_eq!(apply(f64::from_bits(1)).unwrap().size, [1, 1]);
        assert_eq!(apply(12.345).unwrap().size, [1235, 1]);
    }

    #[test]
    fn pin_zoom_uses_contained_pixels_and_can_shrink_an_initially_tiny_fit() {
        for size in [[360, 100], [100, 360]] {
            let image = [100, 100];
            let zoom = PinZoom::new([0, 0], size, image).unwrap();
            assert_eq!(zoom.scale, 1.0);
            let smaller = zoom.zoomed(zoom.position, zoom.size, image, 0.9).unwrap();
            assert_eq!(smaller.size, [90, 90]);
            assert_eq!(smaller.center, zoom.center);
        }
        let zoom = PinZoom::new([0, 0], [20, 1], [10000, 100]).unwrap();
        let smaller = zoom
            .zoomed(zoom.position, zoom.size, [10000, 100], 0.9)
            .unwrap();
        assert_eq!(smaller.size, [18, 1]);
    }

    #[test]
    fn thumbnail_round_trips_odd_sizes_without_drift_and_follows_a_drag() {
        let image = [501, 335];
        let mut position = [-1919, -201];
        let mut zoom = PinZoom::new(position, image, image).unwrap();
        for delta in [[0, 0], [0, 0], [473, -112], [0, 0], [-835, 227]] {
            let center = zoom.center;
            let thumb = zoom.thumbnail(position, image, image, 160).unwrap();
            assert_eq!(thumb.size, [160, 107]);
            assert_eq!(thumb.center, center);
            for (axis, &anchor) in center.iter().enumerate() {
                let measured = f64::from(thumb.position[axis]) + f64::from(thumb.size[axis]) / 2.0;
                assert!((measured - anchor).abs() <= 0.5);
            }

            let dragged = std::array::from_fn(|axis| thumb.position[axis] + delta[axis]);
            zoom = thumb
                .restored_size(dragged, thumb.size, image, image)
                .unwrap();
            position = std::array::from_fn(|axis| position[axis] + delta[axis]);
            assert_eq!(zoom.position, position);
            assert_eq!(zoom.size, image);
        }
    }

    #[test]
    fn thumbnail_preserves_orientation_and_one_pixel_minimum_without_enlarging_small_pins() {
        let image = [301, 601];
        let origin = [-950, 100];
        let zoom = PinZoom::new(origin, image, image).unwrap();
        let thumb = zoom.thumbnail(origin, image, image, 240).unwrap();
        assert_eq!(thumb.size, [120, 240]);
        let measured_size = [39, 77];
        let measured_position = [-1700, 240];
        let unchanged = thumb
            .thumbnail(measured_position, measured_size, image, 160)
            .unwrap();
        assert_eq!(unchanged.position, measured_position);
        assert_eq!(unchanged.size, measured_size);
        assert_eq!(unchanged.center, [-1680.5, 278.5]);

        let thin = [1, 10_000];
        let zoom = PinZoom::new(origin, thin, thin).unwrap();
        assert_eq!(
            zoom.thumbnail(origin, thin, thin, 160).unwrap().size,
            [1, 160]
        );
        assert_eq!(zoom.thumbnail(origin, thin, thin, 1).unwrap().size, [1, 1]);
    }

    #[test]
    fn thumbnail_restores_exact_saved_size_after_native_dpi_resize() {
        let image = [403, 601];
        let size = [531, 791];
        let zoom = PinZoom::new([-1000, -500], size, image).unwrap();
        let thumb = zoom.thumbnail(zoom.position, size, image, 160).unwrap();
        let restored = thumb
            .restored_size([-2000, 200], [214, 320], image, size)
            .unwrap();
        assert_eq!(restored.center, [-1893.0, 360.0]);
        assert_eq!(restored.position, [-2159, -36]);
        assert_eq!(restored.size, size);
        assert_eq!(restored.scale, zoom.scale);
    }

    #[test]
    fn thumbnail_geometry_rejects_zero_and_unrepresentable_positions() {
        let image = [600, 400];
        let zoom = PinZoom::new([0, 0], image, image).unwrap();
        assert!(zoom.thumbnail([0, 0], image, image, 0).is_err());
        assert!(zoom.thumbnail([0, 0], [0, 1], image, 160).is_err());
        assert!(zoom.thumbnail([0, 0], image, [1, 0], 160).is_err());
        assert!(zoom.restored_size([0, 0], image, image, [0, 1]).is_err());
        assert!(zoom.thumbnail([i32::MAX, 0], image, image, 160).is_err());
        assert!(zoom
            .restored_size([i32::MIN, 0], [100, 90], image, image)
            .is_err());
    }

    #[test]
    fn region_thumbnail_uses_contained_window_bounds_and_rounds_each_edge() {
        let origin = [-1919, -201];
        let size = [125, 100];
        let image = [100, 40];
        let full = PinZoom::region_thumbnail(
            origin,
            size,
            image,
            PixelRect {
                x: 0,
                y: 0,
                width: image[0],
                height: image[1],
            },
            false,
        )
        .unwrap();
        assert_eq!((full.position, full.size), (origin, size));

        let thumbnail = PinZoom::region_thumbnail(
            origin,
            size,
            image,
            PixelRect {
                x: 1,
                y: 1,
                width: 1,
                height: 2,
            },
            false,
        )
        .unwrap();
        assert_eq!(thumbnail.position, [-1918, -175]);
        assert_eq!(thumbnail.size, [2, 3]);
    }

    #[test]
    fn region_thumbnail_keeps_the_asymmetric_viewport_of_a_previously_cropped_pin() {
        let origin = [-1919, -201];
        for (size, image, x, y, position, extent, contained_origin) in [
            ([2, 3], [1, 3], 0, 2, [-1919, -199], [2, 1], [-1918, -199]),
            ([3, 2], [3, 1], 2, 0, [-1917, -201], [1, 2], [-1917, -200]),
        ] {
            let region = PixelRect {
                x,
                y,
                width: 1,
                height: 1,
            };
            let filled = PinZoom::region_thumbnail(origin, size, image, region, true).unwrap();
            let contained = PinZoom::region_thumbnail(origin, size, image, region, false).unwrap();
            assert_eq!((filled.position, filled.size), (position, extent));
            assert_eq!(
                (contained.position, contained.size),
                (contained_origin, [1, 1])
            );
        }
    }

    #[test]
    fn downscaled_single_pixel_region_keeps_an_anchor_at_the_far_edge() {
        let thumbnail = PinZoom::region_thumbnail(
            [-1920, -200],
            [3, 2],
            [1000, 500],
            PixelRect {
                x: 999,
                y: 499,
                width: 1,
                height: 1,
            },
            false,
        )
        .unwrap();
        assert_eq!(thumbnail.position, [-1918, -199]);
        assert_eq!(thumbnail.size, [1, 1]);
    }

    #[test]
    fn region_restore_preserves_original_physical_size_and_offset_after_a_move() {
        let image = [100, 60];
        let size = [200, 200];
        let origin = [-1919, -201];
        let thumbnail = PinZoom::region_thumbnail(
            origin,
            size,
            image,
            PixelRect {
                x: 10,
                y: 7,
                width: 21,
                height: 13,
            },
            false,
        )
        .unwrap();
        let offset = [20, 54];
        assert_eq!(thumbnail.position, [-1899, -147]);
        assert_eq!(thumbnail.size, [42, 26]);

        for (position, expected) in [(thumbnail.position, origin), ([30, -156], [10, -210])] {
            let restored =
                PinZoom::restored_region(position, image, size, thumbnail.size, offset).unwrap();
            assert_eq!(restored.position, expected);
            assert_eq!(restored.size, size);
        }
    }

    #[test]
    fn region_geometry_rejects_invalid_bounds_zero_sizes_and_overflow() {
        let region = PixelRect {
            x: 1,
            y: 2,
            width: 10,
            height: 10,
        };
        let image = [100, 100];
        for region in [
            PixelRect { width: 0, ..region },
            PixelRect { x: 91, ..region },
            PixelRect {
                x: u32::MAX,
                ..region
            },
        ] {
            assert!(PinZoom::region_thumbnail([0, 0], image, image, region, false).is_err());
        }
        assert!(PinZoom::region_thumbnail([0, 0], [0, 100], image, region, false).is_err());
        assert!(PinZoom::region_thumbnail([i32::MAX, 0], image, image, region, false).is_err());
        assert!(PinZoom::restored_region([0, 0], image, image, [0, 1], [0, 0]).is_err());
        assert!(
            PinZoom::restored_region([0, 0], image, [u32::MAX, 100], [1, 1], [u32::MAX, 0],)
                .is_err()
        );
        assert!(PinZoom::restored_region([0, 0], image, image, [10, 10], [91, 0]).is_err());
        assert!(PinZoom::restored_region([i32::MIN, 0], image, image, [1, 1], [1, 0]).is_err());
    }

    #[test]
    fn sizes_fit_small_and_high_dpi_work_areas() {
        assert_eq!(settings_size(1920.0, 1040.0), [880.0, 620.0]);
        assert_eq!(settings_size(960.0, 520.0), [880.0, 440.0]);
        assert_eq!(settings_size(640.0, 400.0), [592.0, 320.0]);
        let [width, height] = image_size([7680, 4320], [960.0, 520.0], 2.0, true);
        assert!(width <= 928.0 && height <= 488.0);
        assert_eq!(
            image_size([200, 100], [1920.0, 1040.0], 2.0, false),
            [100.0, 50.0]
        );
    }

    #[test]
    fn new_pins_keep_source_pixels_even_when_larger_than_the_work_area() {
        for scale in [1.0, 1.25, 1.5, 2.0, 3.5] {
            for image in [[41, 23], [600, 400], [7680, 4320]] {
                let size = image_size(image, [960.0, 520.0], scale, false);
                for axis in 0..2 {
                    assert!((size[axis] * scale - f64::from(image[axis])).abs() < 1e-9);
                }
            }
        }
    }

    #[test]
    fn successful_capture_can_keep_settings_hidden_but_cancel_restores_it() {
        for completed in [true, false] {
            let window = Window {
                visible: Cell::new(true),
                focused: Cell::new(true),
                fail_wait: Cell::new(false),
            };
            assert_eq!(
                with_window_hidden_unless(&window, || Ok(completed), |done| *done),
                Ok(completed)
            );
            assert_eq!(window.visible.get(), !completed);
        }
    }

    struct Window {
        visible: Cell<bool>,
        focused: Cell<bool>,
        fail_wait: Cell<bool>,
    }
    impl CaptureWindow for Window {
        fn is_visible(&self) -> Result<bool, String> {
            Ok(self.visible.get())
        }
        fn is_focused(&self) -> Result<bool, String> {
            Ok(self.focused.get())
        }
        fn hide(&self) -> Result<(), String> {
            self.visible.set(false);
            self.focused.set(false);
            Ok(())
        }
        fn wait_until_hidden(&self) -> Result<(), String> {
            if self.fail_wait.get() {
                Err("window remained visible".into())
            } else {
                Ok(())
            }
        }
        fn verify_hidden(&self) -> Result<(), String> {
            self.wait_until_hidden()
        }
        fn show(&self) -> Result<(), String> {
            self.visible.set(true);
            Ok(())
        }
        fn focus(&self) -> Result<(), String> {
            self.focused.set(true);
            Ok(())
        }
    }

    #[test]
    fn restores_visibility_and_focus_after_success_or_failure() {
        for fail_wait in [false, true] {
            let window = Window {
                visible: Cell::new(true),
                focused: Cell::new(true),
                fail_wait: Cell::new(fail_wait),
            };
            let result = with_window_hidden(&window, || {
                assert!(!window.visible.get());
                Err::<(), _>("capture failed".into())
            });
            assert!(result.is_err());
            assert!(window.visible.get());
            assert!(window.focused.get());
        }
        let window = Window {
            visible: Cell::new(false),
            focused: Cell::new(false),
            fail_wait: Cell::new(false),
        };
        assert_eq!(with_window_hidden(&window, || Ok(42)), Ok(42));
        assert!(!window.visible.get());
    }

    #[test]
    fn restores_window_on_panic() {
        let window = Window {
            visible: Cell::new(true),
            focused: Cell::new(true),
            fail_wait: Cell::new(false),
        };
        let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            let _ = with_window_hidden(&window, || -> Result<(), String> {
                panic!("capture panic")
            });
        }));
        assert!(window.visible.get());
    }

    #[test]
    fn rejects_capture_if_the_window_reappears_before_completion() {
        let window = Window {
            visible: Cell::new(true),
            focused: Cell::new(true),
            fail_wait: Cell::new(false),
        };
        let result = with_window_hidden(&window, || {
            window.fail_wait.set(true);
            Ok(42)
        });
        assert!(result.is_err());
        assert!(window.visible.get());
    }
}

#[cfg(test)]
mod snap_tests {
    use super::{offscreen_pin_position, snap_position};

    #[test]
    fn offscreen_pins_move_from_actual_monitor_gaps_and_past_touched_edges() {
        let displays = [[-1920.0, 0.0, 1000.0, 900.0], [0.0, -160.0, 1920.0, 1080.0]];
        let work = [0.0, -120.0, 1920.0, 1040.0];
        assert_eq!(
            offscreen_pin_position(
                [-700.0, -200.0, 180.0, 200.0],
                None,
                [180.0, 200.0],
                None,
                &displays,
                work
            )
            .unwrap(),
            Some([0.0, -120.0]),
        );
        assert_eq!(
            offscreen_pin_position(
                [-920.0, 0.0, 180.0, 200.0],
                None,
                [180.0, 200.0],
                None,
                &displays,
                work
            )
            .unwrap(),
            Some([0.0, 0.0]),
        );
        assert_eq!(
            offscreen_pin_position(
                [-920.25, 10.0, 0.5, 0.5],
                None,
                [0.5, 0.5],
                None,
                &displays,
                work
            )
            .unwrap(),
            None,
        );
        assert_eq!(
            offscreen_pin_position(
                [0.0, 990.0, 0.5, 0.5],
                None,
                [0.5, 0.5],
                None,
                &displays,
                [-1920.0, 22.0, 1000.0, 878.0]
            )
            .unwrap(),
            Some([-920.5, 899.5]),
        );
    }

    #[test]
    fn offscreen_detection_uses_only_the_image_within_the_measured_shell() {
        let work = [0.0, 0.0, 750.0, 500.0];
        let displays = [work];
        assert_eq!(
            offscreen_pin_position(
                [-650.0, 100.0, 700.0, 200.0],
                Some([10.0, 0.0, 500.0, 200.0]),
                [700.0, 200.0],
                Some([10.0, 0.0, 500.0, 200.0]),
                &displays,
                work
            )
            .unwrap(),
            Some([0.0, 100.0]),
        );
        assert_eq!(
            offscreen_pin_position(
                [-300.0, 100.0, 100.0, 100.0],
                Some([280.0, 10.0, 100.0, 50.0]),
                [380.0, 100.0],
                Some([280.0, 10.0, 100.0, 50.0]),
                &displays,
                work
            )
            .unwrap(),
            Some([0.0, 100.0]),
        );
        // The already positioned shell only needs its actual size repaired.
        assert_eq!(
            offscreen_pin_position(
                [100.0, 100.0, 100.0, 100.0],
                Some([120.0, 10.0, 50.0, 50.0]),
                [170.0, 100.0],
                Some([120.0, 10.0, 50.0, 50.0]),
                &displays,
                work
            )
            .unwrap(),
            Some([100.0, 100.0]),
        );
    }

    #[test]
    fn offscreen_recovery_distinguishes_current_projection_from_target_layout() {
        let work = [0.0, 0.0, 200.0, 200.0];
        let target_image = Some([280.0, 10.0, 100.0, 50.0]);
        let ratio = 100.0 / 380.0;
        let current_image = Some([280.0 * ratio, 10.0, 100.0 * ratio, 50.0]);
        let target_size = [380.0, 100.0];
        assert_eq!(
            offscreen_pin_position(
                [-90.0, 10.0, 100.0, 100.0],
                current_image,
                target_size,
                target_image,
                &[work],
                work,
            )
            .unwrap(),
            None,
        );
        assert_eq!(
            offscreen_pin_position(
                [-120.0, 10.0, 100.0, 100.0],
                current_image,
                target_size,
                target_image,
                &[work],
                work,
            )
            .unwrap(),
            Some([-180.0, 10.0]),
        );
    }

    #[test]
    fn oversized_offscreen_pins_recover_a_reachable_image_without_resizing() {
        let work = [20.0, 30.0, 499.0, 399.0];
        assert_eq!(
            offscreen_pin_position(
                [-1300.0, -800.0, 1000.0, 900.0],
                Some([650.0, 500.0, 250.0, 300.0]),
                [1000.0, 900.0],
                Some([650.0, 500.0, 250.0, 300.0]),
                &[work],
                work
            )
            .unwrap(),
            Some([-630.0, -470.0]),
        );
        let tiny = [5.0, 3.0, 0.5, 0.75];
        assert_eq!(
            offscreen_pin_position(
                [-500.0, 600.0, 200.0, 140.0],
                None,
                [200.0, 140.0],
                None,
                &[tiny],
                tiny
            )
            .unwrap(),
            Some([-194.5, 3.0]),
        );
    }

    #[test]
    fn offscreen_geometry_rejects_invalid_or_unrecoverable_geometry() {
        let shell = [-190.0, -125.0, 90.0, 60.0];
        let size = [90.0, 60.0];
        let work = [20.0, 30.0, 499.0, 399.0];
        assert!(offscreen_pin_position(
            [f64::NAN, 0.0, 15.0, 15.0],
            None,
            size,
            None,
            &[work],
            work
        )
        .is_err());
        assert!(offscreen_pin_position(shell, None, [0.0, 60.0], None, &[work], work).is_err());
        assert!(offscreen_pin_position(shell, None, size, None, &[], work).is_err());
        assert!(offscreen_pin_position(shell, None, size, None, &[[0.0; 4]], work).is_err());
        assert!(offscreen_pin_position(
            shell,
            None,
            size,
            None,
            &[work],
            [f64::MAX, 0.0, f64::MAX, 1.0]
        )
        .is_err());
        assert!(offscreen_pin_position(
            shell,
            Some([350.0, 20.0, 60.0, 50.0]),
            size,
            Some([350.0, 20.0, 60.0, 50.0]),
            &[work],
            work
        )
        .is_err());
    }

    #[test]
    fn snaps_only_near_edges_and_overlapping_pins_without_resizing() {
        let work = [-1920.0, 0.0, 1920.0, 1040.0];
        assert_eq!(
            snap_position([-1915.0, 55.0, 200.0, 100.0], work, &[], 12.5),
            [-1920.0, 55.0]
        );
        assert_eq!(
            snap_position([-400.0, 55.0, 200.0, 100.0], work, &[], 12.5),
            [-400.0, 55.0]
        );
        assert_eq!(
            snap_position(
                [205.0, 50.0, 50.0, 40.0],
                [0.0, 0.0, 1000.0, 800.0],
                &[[100.0, 40.0, 100.0, 100.0]],
                10.0
            ),
            [200.0, 40.0]
        );
        assert_eq!(
            snap_position(
                [205.0, 500.0, 50.0, 40.0],
                [0.0, 0.0, 1000.0, 800.0],
                &[[100.0, 40.0, 100.0, 100.0]],
                10.0
            ),
            [205.0, 500.0]
        );
    }
}

#[cfg(test)]
mod snap_rect_tests {
    use super::{pin_snap_rect, snap_position};
    #[test]
    fn expanded_pins_snap_to_image_edges_instead_of_toolbar_padding() {
        let other =
            pin_snap_rect([50, 50], [500, 400], 1.0, Some([10.0, 20.0, 200.0, 100.0])).unwrap();
        assert_eq!(other, [60.0, 70.0, 200.0, 100.0]);
        assert_eq!(
            snap_position(
                [265.0, 80.0, 50.0, 40.0],
                [0.0, 0.0, 1000.0, 800.0],
                &[other],
                10.0
            ),
            [260.0, 70.0]
        );
    }
    #[test]
    fn mixed_mac_scales_share_global_logical_coordinates() {
        let retina = pin_snap_rect([200, 100], [200, 100], 2.0, None).unwrap();
        let external = pin_snap_rect([205, 50], [50, 50], 1.0, None).unwrap();
        assert_eq!(retina, [100.0, 50.0, 100.0, 50.0]);
        assert_eq!(
            snap_position(external, [0.0, 0.0, 1000.0, 800.0], &[retina], 10.0),
            [200.0, 50.0]
        );
        assert!(pin_snap_rect([0, 0], [20, 20], 0.0, None).is_none());
    }
}
