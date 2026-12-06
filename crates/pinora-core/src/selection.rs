//! One bounded exchange between the capture worker and its selection window.
use std::sync::{
    atomic::{AtomicU32, Ordering},
    mpsc::{sync_channel, Receiver, SyncSender},
    Mutex,
};

use serde::{Deserialize, Serialize};

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
pub struct Point {
    pub x: i64,
    pub y: i64,
}

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Rect {
    pub x: i64,
    pub y: i64,
    pub width: u32,
    pub height: u32,
}

impl Rect {
    pub fn contains(self, point: Point) -> bool {
        point
            .x
            .checked_sub(self.x)
            .is_some_and(|x| x >= 0 && x < i64::from(self.width))
            && point
                .y
                .checked_sub(self.y)
                .is_some_and(|y| y >= 0 && y < i64::from(self.height))
    }

    pub fn contains_rect(self, area: Self) -> bool {
        if area.width == 0
            || area.height == 0
            || !self.contains(Point {
                x: area.x,
                y: area.y,
            })
        {
            return false;
        }
        let Some((last_x, last_y)) = area
            .x
            .checked_add(i64::from(area.width) - 1)
            .zip(area.y.checked_add(i64::from(area.height) - 1))
        else {
            return false;
        };
        self.contains(Point {
            x: last_x,
            y: last_y,
        })
    }

    pub fn intersection(self, other: Self) -> Option<Self> {
        self.nonempty_intersection(other)
            .filter(|overlap| overlap.width > 1 && overlap.height > 1)
    }

    fn nonempty_intersection(self, other: Self) -> Option<Self> {
        let x = self.x.max(other.x);
        let y = self.y.max(other.y);
        let right = self
            .x
            .checked_add(i64::from(self.width))?
            .min(other.x.checked_add(i64::from(other.width))?);
        let bottom = self
            .y
            .checked_add(i64::from(self.height))?
            .min(other.y.checked_add(i64::from(other.height))?);
        Some(Self {
            x,
            y,
            width: u32::try_from(right.checked_sub(x)?)
                .ok()
                .filter(|n| *n > 0)?,
            height: u32::try_from(bottom.checked_sub(y)?)
                .ok()
                .filter(|n| *n > 0)?,
        })
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ElementWindow {
    pub id: u32,
    pub pid: u32,
    pub bounds: Rect,
}

/// A native window's frozen bounds can only be reused while its identity and geometry agree.
pub fn stable_foreground_window(
    before: ElementWindow,
    after: Option<ElementWindow>,
) -> Option<ElementWindow> {
    after.filter(|after| *after == before)
}

/// Window-server bounds may be fractional; expand outwards without accepting invalid coordinates.
pub fn window_selection_rect(bounds: [f64; 4]) -> Option<Rect> {
    if !bounds.iter().all(|n| n.is_finite()) || bounds[2] <= 1.0 || bounds[3] <= 1.0 {
        return None;
    }
    let edges = [
        bounds[0].floor(),
        bounds[1].floor(),
        (bounds[0] + bounds[2]).ceil(),
        (bounds[1] + bounds[3]).ceil(),
    ];
    if !edges
        .iter()
        .all(|n| *n >= f64::from(i32::MIN) && *n <= f64::from(i32::MAX))
    {
        return None;
    }
    Some(Rect {
        x: edges[0] as i64,
        y: edges[1] as i64,
        width: (edges[2] - edges[0]) as u32,
        height: (edges[3] - edges[1]) as u32,
    })
}

/// Tauri reports physical window geometry even when the target bounds use points.
pub fn matches_window_bounds(rect: Rect, position: [i32; 2], size: [u32; 2], scale: f64) -> bool {
    scale.is_finite()
        && scale > 0.0
        && [
            (f64::from(position[0]), rect.x as f64 * scale),
            (f64::from(position[1]), rect.y as f64 * scale),
            (f64::from(size[0]), f64::from(rect.width) * scale),
            (f64::from(size[1]), f64::from(rect.height) * scale),
        ]
        .iter()
        .all(|(actual, expected)| (actual - expected).abs() < 0.51)
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Background {
    #[serde(flatten)]
    pub bounds: Rect,
    pub scale_factor: f32,
    pub png_base64: String,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SelectionInfo {
    pub session_id: u32,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub scroll_only: bool,
    pub desktop: Rect,
    pub displays: Vec<Background>,
    pub initial_cursor: Point,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub initial_region: Option<Rect>,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub initial_region_unavailable: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub previous_region: Option<Rect>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub active_window: Option<Rect>,
    pub windows: Vec<Rect>,
    #[serde(skip)]
    pub element_windows: Vec<ElementWindow>,
}

impl SelectionInfo {
    /// Preselect exactly the requested bounds against the frozen layout.
    pub fn set_initial_region(&mut self, requested: Option<Rect>) {
        let requested = requested.filter(|_| !self.scroll_only);
        self.initial_region = requested.filter(|&region| {
            self.desktop.contains_rect(region)
                && self
                    .displays
                    .iter()
                    .any(|display| display.bounds.nonempty_intersection(region).is_some())
        });
        self.initial_region_unavailable = requested.is_some() && self.initial_region.is_none();
    }
}

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub enum CaptureAction {
    Text,
    Shape,
    Line,
    Arrow,
    DoubleArrow,
    Rectangle,
    RoundedRectangle,
    Ellipse,
    Pencil,
    Highlighter,
    Polyline,
    Eraser,
    #[serde(rename = "text-normal")]
    TextNormal,
    #[serde(rename = "text-bold")]
    TextBold,
    #[serde(rename = "text-italic")]
    TextItalic,
    #[serde(rename = "text-boldItalic")]
    TextBoldItalic,
    Step,
    #[serde(rename = "step-arabic")]
    StepArabic,
    #[serde(rename = "step-roman")]
    StepRoman,
    #[serde(rename = "step-circled")]
    StepCircled,
    #[serde(rename = "step-uppercase")]
    StepUppercase,
    #[serde(rename = "step-lowercase")]
    StepLowercase,
    Redact,
    Mosaic,
    Blur,
    Recognize,
    Translate,
    Upload,
    Save,
    Pin,
    Scroll,
}

#[derive(Debug, Deserialize)]
pub struct Selection {
    pub start: Point,
    pub end: Point,
    pub action: Option<CaptureAction>,
    #[serde(default, rename = "annotationUpdates")]
    pub annotation_updates: Vec<crate::annotation_preferences::AnnotationPreferenceUpdate>,
}

pub enum SelectionEvent {
    Ready,
    Finished(Option<Selection>),
    Failed(String),
}

/// Tracks the bytes held by a reusable WebView until DOM release or native destruction.
pub struct SelectionReservation {
    next: u64,
    active: Option<(u64, u64)>,
    clearing: bool,
    destroying: bool,
}

impl SelectionReservation {
    pub const fn new() -> Self {
        Self {
            next: 0,
            active: None,
            clearing: false,
            destroying: false,
        }
    }

    pub fn reserve(&mut self, window: u64) -> Result<(), &'static str> {
        if self.destroying {
            return Err("Selection window is still closing; retry");
        }
        self.next = self
            .next
            .checked_add(1)
            .ok_or("Selection state exhausted; restart Pinora")?;
        self.active = Some((self.next, window));
        self.clearing = false;
        Ok(())
    }

    pub fn begin_clear(&mut self) -> Option<u64> {
        self.active.map(|(token, _)| {
            self.clearing = true;
            token
        })
    }

    pub fn acknowledge(&mut self, token: u64) -> bool {
        if !self.destroying
            && self.clearing
            && self.active.is_some_and(|(active, _)| active == token)
        {
            self.active = None;
            self.clearing = false;
            return true;
        }
        false
    }

    pub fn is_clearing(&self) -> bool {
        self.clearing
    }

    pub fn begin_destroy(&mut self) {
        self.destroying = true;
    }

    pub fn destroyed(&mut self, window: u64) -> bool {
        if self.active.is_some_and(|(_, active)| active == window) {
            self.active = None;
            self.clearing = false;
            self.destroying = false;
            return true;
        }
        false
    }
}

impl Default for SelectionReservation {
    fn default() -> Self {
        Self::new()
    }
}

struct Pending {
    id: u32,
    data: Option<SelectionInfo>,
    desktop: Rect,
    displays: Vec<Rect>,
    scroll_only: bool,
    element_windows: Vec<ElementWindow>,
    sender: SyncSender<SelectionEvent>,
    ready: bool,
    finished: bool,
}

#[derive(Default)]
pub struct SelectionBroker {
    next_id: AtomicU32,
    pending: Mutex<Option<Pending>>,
}

impl SelectionBroker {
    pub fn start(
        &self,
        mut data: SelectionInfo,
    ) -> Result<(u32, Receiver<SelectionEvent>), &'static str> {
        let mut pending = self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        if pending.is_some() {
            return Err("A selection is already running");
        }
        let id = self.next_id.fetch_add(1, Ordering::Relaxed).wrapping_add(1);
        let (sender, receiver) = sync_channel(2);
        data.session_id = id;
        let desktop = data.desktop;
        let displays = data.displays.iter().map(|display| display.bounds).collect();
        let scroll_only = data.scroll_only;
        let element_windows = std::mem::take(&mut data.element_windows);
        *pending = Some(Pending {
            id,
            data: Some(data),
            desktop,
            displays,
            scroll_only,
            element_windows,
            sender,
            ready: false,
            finished: false,
        });
        Ok((id, receiver))
    }

    pub fn take_info(&self) -> Result<Option<SelectionInfo>, &'static str> {
        Ok(self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?
            .as_mut()
            .filter(|pending| !pending.finished)
            .and_then(|pending| pending.data.take()))
    }

    pub fn bounds(&self, id: u32) -> Result<Rect, &'static str> {
        self.pending
            .lock()
            .map_err(|_| "Selection state unavailable")?
            .as_ref()
            .filter(|pending| pending.id == id && !pending.finished)
            .map(|pending| pending.desktop)
            .ok_or("Selection session unavailable")
    }

    pub fn with_ready_session<T>(
        &self,
        id: u32,
        action: impl FnOnce() -> Result<T, String>,
    ) -> Result<T, String> {
        let pending = self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        if !pending
            .as_ref()
            .is_some_and(|pending| pending.id == id && pending.ready && !pending.finished)
        {
            return Err("Selection session unavailable".into());
        }
        action()
    }

    pub fn element_target(
        &self,
        id: u32,
        point: Point,
    ) -> Result<Option<ElementWindow>, &'static str> {
        let pending = self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        let pending = pending
            .as_ref()
            .filter(|pending| pending.id == id && pending.ready && !pending.finished)
            .ok_or("Selection session unavailable")?;
        if !pending.desktop.contains(point)
            || !pending.displays.iter().any(|rect| rect.contains(point))
        {
            return Ok(None);
        }
        Ok(pending
            .element_windows
            .iter()
            .find(|window| window.bounds.contains(point))
            .copied())
    }

    pub fn ready(&self, id: u32) -> Result<(), &'static str> {
        let mut pending = self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        let pending = pending
            .as_mut()
            .filter(|pending| {
                pending.id == id && pending.data.is_none() && !pending.ready && !pending.finished
            })
            .ok_or("Selection session unavailable")?;
        pending
            .sender
            .try_send(SelectionEvent::Ready)
            .map_err(|_| "Selection session unavailable")?;
        pending.ready = true;
        Ok(())
    }

    pub fn finish(
        &self,
        id: u32,
        selection: Option<Selection>,
        failure: Option<String>,
    ) -> Result<(), &'static str> {
        let mut pending = self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        let pending = pending
            .as_mut()
            .filter(|pending| {
                pending.id == id && !pending.finished && (pending.ready || selection.is_none())
            })
            .ok_or("Selection session unavailable")?;
        let event = if let Some(reason) = failure {
            SelectionEvent::Failed(reason)
        } else {
            if pending.scroll_only
                && selection
                    .as_ref()
                    .is_some_and(|chosen| chosen.action != Some(CaptureAction::Scroll))
            {
                return Err("请确认滚动截图选区。");
            }
            SelectionEvent::Finished(selection)
        };
        pending
            .sender
            .try_send(event)
            .map_err(|_| "Selection session unavailable")?;
        pending.finished = true;
        Ok(())
    }

    pub fn clear(&self, id: u32) {
        if let Ok(mut pending) = self.pending.lock() {
            if pending.as_ref().is_some_and(|pending| pending.id == id) {
                *pending = None;
            }
        }
    }

    pub fn cancel_active(&self) {
        if let Ok(mut pending) = self.pending.lock() {
            if let Some(pending) = pending.as_mut().filter(|pending| !pending.finished) {
                if pending
                    .sender
                    .try_send(SelectionEvent::Finished(None))
                    .is_ok()
                {
                    pending.finished = true;
                }
            }
        }
    }

    pub fn cancel_if_ready(&self, id: Option<u32>) {
        if let Ok(mut pending) = self.pending.lock() {
            if let Some(pending) = pending.as_mut().filter(|pending| {
                id.is_none_or(|id| pending.id == id) && pending.ready && !pending.finished
            }) {
                if pending
                    .sender
                    .try_send(SelectionEvent::Failed(
                        "Selection lost focus; retry capture".into(),
                    ))
                    .is_ok()
                {
                    pending.finished = true;
                }
            }
        }
    }
}

#[cfg(test)]
mod tests {
    #[test]
    fn webview_bounds_require_exact_native_pixels_for_reported_device_sizes() {
        for [width, height] in [[1163, 731], [1123, 736], [1566, 702], [400, 311]] {
            let rect = super::Rect {
                x: 0,
                y: 0,
                width,
                height,
            };
            assert!(super::matches_window_bounds(
                rect,
                [0, 0],
                [width, height],
                1.0
            ));
            assert!(!super::matches_window_bounds(
                rect,
                [0, 0],
                [width, height + 1],
                1.0
            ));
            assert!(!super::matches_window_bounds(
                rect,
                [0, 0],
                [width - 1, height],
                1.0
            ));
            assert!(!super::matches_window_bounds(
                rect,
                [1, 0],
                [width, height],
                1.0
            ));
        }
    }

    use super::*;

    fn info() -> SelectionInfo {
        SelectionInfo {
            session_id: 0,
            scroll_only: false,
            desktop: Rect {
                x: -2,
                y: 0,
                width: 3,
                height: 1,
            },
            displays: vec![],
            windows: Vec::new(),
            element_windows: Vec::new(),
            initial_cursor: Point { x: 0, y: 0 },
            initial_region: None,
            initial_region_unavailable: false,
            previous_region: None,
            active_window: None,
        }
    }

    #[test]
    fn initial_region_uses_frozen_display_pixels_without_clipping() {
        let mut selection = info();
        selection.desktop = Rect {
            x: -100,
            y: -50,
            width: 200,
            height: 100,
        };
        selection.displays = [-100, 10]
            .into_iter()
            .map(|x| Background {
                bounds: Rect {
                    x,
                    width: 90,
                    ..selection.desktop
                },
                scale_factor: 1.0,
                png_base64: String::new(),
            })
            .collect();
        let region = Rect {
            x: -11,
            y: 1,
            width: 1,
            height: 1,
        };
        let crossing_gap = Rect { width: 3, ..region };
        for expected in [region, crossing_gap, selection.desktop] {
            selection.set_initial_region(Some(expected));
            let serialized = serde_json::to_value(&selection).unwrap();
            assert_eq!(serialized["initialRegion"], serde_json::json!(expected));
            assert!(serialized.get("initialRegionUnavailable").is_none());
        }
        for unavailable in [
            Rect {
                x: -10,
                width: 20,
                ..region
            },
            Rect {
                x: -101,
                width: 2,
                ..region
            },
            Rect { width: 0, ..region },
            Rect {
                x: i64::MAX,
                ..region
            },
        ] {
            selection.set_initial_region(Some(unavailable));
            let serialized = serde_json::to_value(&selection).unwrap();
            assert!(serialized.get("initialRegion").is_none());
            assert_eq!(serialized["initialRegionUnavailable"], true);
        }

        selection.set_initial_region(None);
        let ordinary = serde_json::to_value(&selection).unwrap();
        assert!(ordinary.get("initialRegion").is_none());
        assert!(ordinary.get("initialRegionUnavailable").is_none());

        selection.scroll_only = true;
        selection.set_initial_region(Some(region));
        let scroll = serde_json::to_value(&selection).unwrap();
        assert!(scroll.get("initialRegion").is_none());
        assert!(scroll.get("initialRegionUnavailable").is_none());
    }

    #[test]
    fn selection_info_exposes_active_geometry_without_native_window_ids() {
        let mut selection = info();
        let fallback = serde_json::to_value(&selection).unwrap();
        assert!(fallback.get("activeWindow").is_none());

        let bounds = Rect {
            x: -8,
            y: 10,
            width: 30,
            height: 20,
        };
        selection.active_window = Some(bounds);
        selection.element_windows.push(ElementWindow {
            id: 34123,
            pid: 12312,
            bounds,
        });
        let payload = serde_json::to_value(&selection).unwrap();
        assert_eq!(payload["activeWindow"], serde_json::json!(bounds));
        assert!(payload.get("elementWindows").is_none());
    }

    #[test]
    fn foreground_selection_requires_the_same_native_window_and_bounds() {
        let before = ElementWindow {
            id: 1,
            pid: 2,
            bounds: Rect {
                x: -8,
                y: 10,
                width: 30,
                height: 20,
            },
        };
        let mut moved = before;
        moved.bounds.x += 1;
        let mut resized = before;
        resized.bounds.width += 1;
        for changed in [
            None,
            Some(ElementWindow { id: 3, ..before }),
            Some(ElementWindow { pid: 4, ..before }),
            Some(moved),
            Some(resized),
        ] {
            assert!(stable_foreground_window(before, changed).is_none());
        }
        assert_eq!(stable_foreground_window(before, Some(before)), Some(before));
    }

    #[test]
    fn clipboard_actions_require_the_current_ready_selection() {
        let broker = SelectionBroker::default();
        let (id, events) = broker.start(info()).unwrap();
        let verify = || Ok::<_, String>(true);
        assert!(broker.with_ready_session(id, verify).is_err());
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        assert!(broker
            .with_ready_session(id.wrapping_add(1), verify)
            .is_err());
        assert!(broker.with_ready_session(id, verify).unwrap());
        broker.finish(id, None, None).unwrap();
        assert!(broker.with_ready_session(id, verify).is_err());
    }

    #[test]
    fn scroll_only_selection_rejects_other_actions_without_ending_the_session() {
        let broker = SelectionBroker::default();
        let mut data = info();
        data.scroll_only = true;
        let (id, events) = broker.start(data).unwrap();
        assert!(broker.take_info().unwrap().unwrap().scroll_only);
        broker.ready(id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        let selection = |action| Selection {
            start: Point { x: -2, y: 0 },
            end: Point { x: -1, y: 1 },
            action,
            annotation_updates: Vec::new(),
        };
        for action in [None, Some(CaptureAction::Save)] {
            assert!(broker.finish(id, Some(selection(action)), None).is_err());
        }
        assert!(events.try_recv().is_err());
        broker
            .finish(id, Some(selection(Some(CaptureAction::Scroll))), None)
            .unwrap();
        assert!(matches!(
            events.recv().unwrap(),
            SelectionEvent::Finished(Some(Selection {
                action: Some(CaptureAction::Scroll),
                ..
            }))
        ));
    }

    #[test]
    fn toolbar_layout_bounds_require_a_live_session_and_a_nonempty_area_inside_it() {
        let broker = SelectionBroker::default();
        let (id, _events) = broker.start(info()).unwrap();
        let desktop = broker.bounds(id).unwrap();
        assert!(broker.bounds(id.wrapping_add(1)).is_err());
        assert!(desktop.contains_rect(desktop));
        assert!(desktop.contains_rect(Rect {
            x: 0,
            width: 1,
            ..desktop
        }));
        for invalid in [
            Rect {
                x: desktop.x - 1,
                ..desktop
            },
            Rect {
                width: desktop.width + 1,
                ..desktop
            },
            Rect {
                height: 0,
                ..desktop
            },
            Rect {
                x: i64::MAX,
                ..desktop
            },
        ] {
            assert!(!desktop.contains_rect(invalid));
        }
        let at_limit = Rect {
            x: i64::MAX,
            width: 1,
            ..desktop
        };
        assert!(!at_limit.contains_rect(Rect {
            width: 2,
            ..at_limit
        }));
        broker.finish(id, None, None).unwrap();
        assert!(broker.bounds(id).is_err());
    }

    #[test]
    fn element_queries_require_a_ready_live_session_and_frontmost_display_target() {
        let broker = SelectionBroker::default();
        let bounds = Rect {
            x: -100,
            y: -50,
            width: 300,
            height: 200,
        };
        let front = ElementWindow {
            id: 1234,
            pid: 5678,
            bounds: Rect {
                x: -80,
                y: -30,
                width: 120,
                height: 100,
            },
        };
        let behind = ElementWindow {
            id: 9999,
            pid: 1111,
            bounds,
        };
        let mut data = info();
        data.desktop = bounds;
        data.displays = vec![
            Background {
                bounds: Rect {
                    width: 120,
                    ..bounds
                },
                scale_factor: 1.25,
                png_base64: String::new(),
            },
            Background {
                bounds: Rect {
                    x: 40,
                    width: 160,
                    ..bounds
                },
                scale_factor: 1.5,
                png_base64: String::new(),
            },
        ];
        data.windows = vec![front.bounds, behind.bounds];
        data.element_windows = vec![front, behind];
        let serialized = serde_json::to_string(&data).unwrap();
        assert!(serialized.contains(r#""scaleFactor":1.25"#));
        assert!(serialized.contains(r#""scaleFactor":1.5"#));
        assert!(
            !serialized.contains("element_windows")
                && !serialized.contains("1234")
                && !serialized.contains("5678")
        );
        let point = Point { x: -50, y: 0 };
        let (id, _events) = broker.start(data).unwrap();
        assert!(broker.element_target(id, point).is_err());
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        assert_eq!(broker.element_target(id, point).unwrap(), Some(front));
        assert_eq!(
            broker.element_target(id, Point { x: 60, y: 0 }).unwrap(),
            Some(behind)
        );
        for point in [
            Point { x: 30, y: 0 },
            Point { x: i64::MIN, y: 0 },
            Point { x: 0, y: i64::MAX },
        ] {
            assert!(broker.element_target(id, point).unwrap().is_none());
        }
        assert!(broker.element_target(id + 1, point).is_err());
        broker.finish(id, None, None).unwrap();
        assert!(broker.element_target(id, point).is_err());
        broker.clear(id);
        let (next, _events) = broker.start(info()).unwrap();
        assert_ne!(id, next);
        assert!(broker.element_target(id, point).is_err());
    }

    #[test]
    fn carries_the_confirmed_tool_and_styles_even_after_focus_loss() {
        let broker = SelectionBroker::default();
        let (id, receiver) = broker.start(info()).unwrap();
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        let selection = serde_json::from_value(serde_json::json!({
            "start": { "x": 0, "y": 0 },
            "end": { "x": 5, "y": 5 },
            "action": "shape",
            "annotationUpdates": [{ "lineWidth": 13 }]
        }))
        .unwrap();
        broker.finish(id, Some(selection), None).unwrap();
        broker.cancel_if_ready(Some(id));
        assert!(matches!(receiver.recv().unwrap(), SelectionEvent::Ready));
        assert!(matches!(
            receiver.recv().unwrap(),
            SelectionEvent::Finished(Some(Selection {
                action: Some(CaptureAction::Shape),
                annotation_updates,
                ..
            })) if matches!(annotation_updates.as_slice(),
                [crate::annotation_preferences::AnnotationPreferenceUpdate::LineWidth(13)])
        ));
    }

    #[test]
    fn rejects_duplicate_or_stale_selection_events_and_cleans_up() {
        let broker = SelectionBroker::default();
        assert!(broker.take_info().unwrap().is_none());
        let (id, receiver) = broker.start(info()).unwrap();
        assert!(broker.start(info()).is_err());
        assert!(broker.ready(id).is_err());
        assert_eq!(broker.take_info().unwrap().unwrap().session_id, id);
        assert!(broker.take_info().unwrap().is_none());
        assert!(broker
            .finish(
                id,
                Some(Selection {
                    action: None,
                    start: Point { x: 0, y: 0 },
                    end: Point { x: 1, y: 1 },
                    annotation_updates: vec![]
                }),
                None
            )
            .is_err());
        broker.ready(id).unwrap();
        assert!(broker.ready(id).is_err());
        assert!(broker.finish(id.wrapping_add(1), None, None).is_err());
        broker.finish(id, None, None).unwrap();
        assert!(broker.finish(id, None, None).is_err());
        assert!(matches!(receiver.recv().unwrap(), SelectionEvent::Ready));
        assert!(matches!(
            receiver.recv().unwrap(),
            SelectionEvent::Finished(None)
        ));
        broker.clear(id);
        let (next, next_receiver) = broker.start(info()).unwrap();
        assert_ne!(id, next);
        broker.clear(id);
        assert_eq!(broker.take_info().unwrap().unwrap().session_id, next);
        broker.finish(next, None, Some("failed".into())).unwrap();
        assert!(broker.finish(next, None, None).is_err());
        assert!(matches!(
            next_receiver.recv().unwrap(),
            SelectionEvent::Failed(reason) if reason == "failed"
        ));
        broker.clear(next);
        let (_, receiver) = broker.start(info()).unwrap();
        broker.cancel_active();
        assert!(matches!(
            receiver.recv().unwrap(),
            SelectionEvent::Finished(None)
        ));
    }

    #[test]
    fn losing_focus_cancels_only_after_the_selection_is_ready() {
        let broker = SelectionBroker::default();
        let (id, receiver) = broker.start(info()).unwrap();
        broker.cancel_if_ready(Some(id));
        assert!(receiver.try_recv().is_err());
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        broker.cancel_if_ready(None);
        assert!(matches!(receiver.recv().unwrap(), SelectionEvent::Ready));
        assert!(matches!(
            receiver.recv().unwrap(),
            SelectionEvent::Failed(reason) if reason == "Selection lost focus; retry capture"
        ));
    }

    #[test]
    fn cancelled_background_releases_its_reservation_without_clearing_a_new_session() {
        let mut reservation = SelectionReservation::new();
        reservation.reserve(1).unwrap();
        let cancelled = reservation.begin_clear().unwrap();
        assert!(reservation.is_clearing());
        assert!(reservation.acknowledge(cancelled));
        assert!(!reservation.is_clearing());
        reservation.reserve(1).unwrap();
        assert!(!reservation.acknowledge(cancelled));
        let next = reservation.begin_clear().unwrap();
        assert_ne!(next, cancelled);
        assert!(!reservation.acknowledge(cancelled));
        assert!(reservation.is_clearing());
        reservation.reserve(1).unwrap();
        assert!(!reservation.acknowledge(next));
        let replacement = reservation.begin_clear().unwrap();
        assert!(reservation.acknowledge(replacement));
    }

    #[test]
    fn destruction_waits_for_the_matching_native_window_and_ignores_late_dom_ack() {
        let mut reservation = SelectionReservation::new();
        reservation.reserve(1).unwrap();
        let token = reservation.begin_clear().unwrap();
        reservation.begin_destroy();
        assert!(!reservation.acknowledge(token));
        assert!(reservation.reserve(2).is_err());
        assert!(!reservation.destroyed(2));
        assert!(reservation.is_clearing());
        assert!(reservation.destroyed(1));
        assert!(!reservation.is_clearing());
        reservation.reserve(2).unwrap();
        assert!(!reservation.destroyed(1));
        assert!(!reservation.acknowledge(token));
    }

    #[test]
    fn checks_overlay_geometry_in_physical_pixels_and_logical_points() {
        let rect = Rect {
            x: -100,
            y: 50,
            width: 200,
            height: 100,
        };
        assert!(matches_window_bounds(rect, [-100, 50], [200, 100], 1.0));
        assert!(matches_window_bounds(rect, [-200, 100], [400, 200], 2.0));
        assert!(!matches_window_bounds(rect, [-199, 100], [400, 200], 2.0));
        assert!(!matches_window_bounds(
            rect,
            [-200, 100],
            [400, 200],
            f64::NAN
        ));
    }
}

#[cfg(test)]
mod window_bounds_tests {
    use super::{window_selection_rect, Point, Rect};
    #[test]
    fn clips_element_bounds_with_negative_origins_without_overflow() {
        let window = Rect {
            x: -100,
            y: -50,
            width: 200,
            height: 100,
        };
        let child = Rect {
            x: -120,
            y: -60,
            width: 50,
            height: 40,
        };
        let clipped = child.intersection(window).unwrap();
        assert_eq!(
            clipped,
            Rect {
                x: -100,
                y: -50,
                width: 30,
                height: 30
            }
        );
        assert!(clipped.contains(Point { x: -90, y: -40 }));
        assert!(!clipped.contains(Point { x: -70, y: -40 }));
        assert!(!clipped.contains(Point {
            x: i64::MAX,
            y: i64::MIN
        }));
        assert!(Rect {
            x: i64::MAX,
            ..child
        }
        .intersection(window)
        .is_none());
        assert!(Rect { x: 100, ..child }.intersection(window).is_none());
    }

    #[test]
    fn normalizes_fractional_window_edges_and_rejects_invalid_metadata() {
        let rect = window_selection_rect([-20.5, 3.2, 100.1, 50.5]).unwrap();
        assert_eq!((rect.x, rect.y, rect.width, rect.height), (-21, 3, 101, 51));
        for bounds in [
            [f64::NAN, 0.0, 20.0, 20.0],
            [0.0, 0.0, 1.0, 20.0],
            [0.0, 0.0, -2.0, 20.0],
            [f64::from(i32::MAX), 0.0, 20.0, 20.0],
        ] {
            assert!(window_selection_rect(bounds).is_none());
        }
    }
}
