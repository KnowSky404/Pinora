//! One bounded exchange between the capture worker and its selection window.
use std::sync::{
    atomic::{AtomicU32, Ordering},
    mpsc::{sync_channel, Receiver, SyncSender},
    Mutex,
};

use serde::{Deserialize, Serialize};

use crate::annotation_preferences::AnnotationPreferenceUpdate;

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

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SelectionHistoryPosition {
    /// Zero-based index in newest-first replay order.
    pub index: usize,
    pub total: usize,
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
    pub refresh_from: Option<u32>,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub refresh_failed: bool,
    #[serde(skip_serializing_if = "Vec::is_empty")]
    pub refresh_annotation_updates: Vec<AnnotationPreferenceUpdate>,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub history_available: bool,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub history_replay: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub history_screen: Option<Rect>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub history_position: Option<SelectionHistoryPosition>,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub history_failed: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub previous_region: Option<Rect>,
    #[serde(skip_serializing_if = "Vec::is_empty")]
    pub previous_regions: Vec<Rect>,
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
        self.initial_region = requested.filter(|&region| self.can_select_region(region));
        self.initial_region_unavailable = requested.is_some() && self.initial_region.is_none();
    }

    /// Keep the newest distinct regions that can be selected on the frozen layout.
    pub fn set_previous_regions(
        &mut self,
        candidates: impl IntoIterator<Item = Rect>,
        limit: usize,
    ) {
        self.previous_regions.clear();
        if !self.scroll_only && !self.history_replay {
            for region in candidates {
                if self.previous_regions.len() == limit {
                    break;
                }
                if self.can_select_region(region) && !self.previous_regions.contains(&region) {
                    self.previous_regions.push(region);
                }
            }
        }
        self.previous_region = self.previous_regions.first().copied();
    }

    fn can_select_region(&self, region: Rect) -> bool {
        selectable_region(
            self.desktop,
            self.displays.iter().map(|display| display.bounds),
            region,
        )
    }

    pub fn set_refresh(&mut self, from: u32, request: SelectionRefresh, failed: bool) {
        self.set_initial_region(request.region);
        self.refresh_from = Some(from);
        self.refresh_failed = failed;
        self.refresh_annotation_updates = request.annotation_updates;
    }
}

fn selectable_region(
    desktop: Rect,
    mut displays: impl Iterator<Item = Rect>,
    region: Rect,
) -> bool {
    desktop.contains_rect(region)
        && displays.any(|display| display.nonempty_intersection(region).is_some())
}

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub enum CaptureAction {
    Text,
    Shape,
    Line,
    Arrow,
    ReverseArrow,
    DoubleArrow,
    Rectangle,
    RoundedRectangle,
    Ellipse,
    Magnify,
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
    Whiteboard,
    TransparentWhiteboard,
}

#[derive(Debug, Deserialize)]
pub struct Selection {
    pub start: Point,
    pub end: Point,
    pub action: Option<CaptureAction>,
    #[serde(default, rename = "annotationUpdates")]
    pub annotation_updates: Vec<AnnotationPreferenceUpdate>,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct SelectionRefresh {
    pub region: Option<Rect>,
    #[serde(default)]
    pub annotation_updates: Vec<AnnotationPreferenceUpdate>,
}

#[derive(Clone, Copy, Debug, Deserialize, Eq, PartialEq)]
#[serde(rename_all = "camelCase")]
pub enum SelectionHistoryAction {
    Show,
    Older,
    Newer,
    Return,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct SelectionHistory {
    pub action: SelectionHistoryAction,
    pub region: Option<Rect>,
    #[serde(default)]
    pub annotation_updates: Vec<AnnotationPreferenceUpdate>,
}

pub enum SelectionEvent {
    Ready,
    Finished(Option<Selection>),
    Refresh {
        request: SelectionRefresh,
        close_generation: u32,
    },
    History {
        request: SelectionHistory,
        close_generation: u32,
    },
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
    history_available: bool,
    history_replay: bool,
    history_position: Option<SelectionHistoryPosition>,
    element_windows: Vec<ElementWindow>,
    sender: SyncSender<SelectionEvent>,
    showing: bool,
    ready: bool,
    finished: bool,
}

impl Pending {
    fn send_terminal(&mut self, event: SelectionEvent) -> Result<(), &'static str> {
        self.sender
            .try_send(event)
            .map_err(|_| "Selection session unavailable")?;
        self.finished = true;
        Ok(())
    }

    fn accepts_region(&self, region: Option<Rect>) -> bool {
        region.is_none_or(|region| {
            selectable_region(self.desktop, self.displays.iter().copied(), region)
        })
    }
}

#[derive(Default)]
pub struct SelectionBroker {
    next_id: AtomicU32,
    close_generation: AtomicU32,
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
        let history_available = data.history_available;
        let history_replay = data.history_replay;
        data.history_position = data
            .history_position
            .filter(|position| history_replay && !scroll_only && position.index < position.total);
        let history_position = data.history_position;
        let element_windows = std::mem::take(&mut data.element_windows);
        *pending = Some(Pending {
            id,
            data: Some(data),
            desktop,
            displays,
            scroll_only,
            history_available,
            history_replay,
            history_position,
            element_windows,
            sender,
            showing: false,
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
        if !pending.as_ref().is_some_and(|pending| {
            pending.id == id && pending.ready && !pending.finished && !pending.history_replay
        }) {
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
            .filter(|pending| {
                pending.id == id && pending.ready && !pending.finished && !pending.history_replay
            })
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

    /// Reserve the native show/focus step before it can affect the window.
    pub fn begin_show(&self, id: u32) -> Result<(), &'static str> {
        let mut pending = self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        let pending = pending
            .as_mut()
            .filter(|pending| {
                pending.id == id
                    && pending.data.is_none()
                    && !pending.showing
                    && !pending.ready
                    && !pending.finished
            })
            .ok_or("Selection session unavailable")?;
        pending.showing = true;
        Ok(())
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
        if pending.history_replay && selection.is_some() {
            return Err("历史截图仅供预览。");
        }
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
        pending.send_terminal(event)
    }

    pub fn refresh(&self, id: u32, request: SelectionRefresh) -> Result<(), &'static str> {
        let mut pending = self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        let pending = pending
            .as_mut()
            .filter(|pending| {
                pending.id == id
                    && pending.ready
                    && !pending.scroll_only
                    && !pending.finished
                    && !pending.history_replay
            })
            .ok_or("Selection session unavailable")?;
        if !pending.accepts_region(request.region) {
            return Err("刷新选区超出当前屏幕范围。");
        }
        pending.send_terminal(SelectionEvent::Refresh {
            request,
            close_generation: self.close_generation.load(Ordering::Relaxed),
        })
    }

    pub fn history(&self, id: u32, request: SelectionHistory) -> Result<(), &'static str> {
        let mut pending = self
            .pending
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        let pending = pending
            .as_mut()
            .filter(|pending| {
                pending.id == id && pending.ready && !pending.scroll_only && !pending.finished
            })
            .ok_or("Selection session unavailable")?;
        match request.action {
            SelectionHistoryAction::Show
                if pending.history_available && !pending.history_replay =>
            {
                if !pending.accepts_region(request.region) {
                    return Err("回看前的选区超出当前屏幕范围。");
                }
            }
            action => {
                let allowed = pending.history_replay
                    && match action {
                        SelectionHistoryAction::Older => pending
                            .history_position
                            .is_some_and(|position| position.index + 1 < position.total),
                        SelectionHistoryAction::Newer => pending
                            .history_position
                            .is_some_and(|position| position.index > 0),
                        SelectionHistoryAction::Return => true,
                        SelectionHistoryAction::Show => false,
                    };
                if !allowed {
                    return Err("当前选区不支持此历史截图操作。");
                }
                if request.region.is_some() || !request.annotation_updates.is_empty() {
                    return Err("回放历史截图时不能修改选区或样式。");
                }
            }
        }
        pending.send_terminal(SelectionEvent::History {
            request,
            close_generation: self.close_generation.load(Ordering::Relaxed),
        })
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
            Self::cancel_pending(&mut pending);
        }
    }

    /// A user close also cancels a transition between its old and new pending sessions.
    pub fn close_active(&self) {
        if let Ok(mut pending) = self.pending.lock() {
            self.close_generation.fetch_add(1, Ordering::Release);
            Self::cancel_pending(&mut pending);
        }
    }

    pub fn was_closed_since(&self, generation: u32) -> bool {
        self.close_generation.load(Ordering::Acquire) != generation
    }

    fn cancel_pending(pending: &mut Option<Pending>) {
        if let Some(pending) = pending.as_mut().filter(|pending| !pending.finished) {
            let _ = pending.send_terminal(SelectionEvent::Finished(None));
        }
    }

    pub fn cancel_if_ready(&self, id: Option<u32>) {
        if let Ok(mut pending) = self.pending.lock() {
            if let Some(pending) = pending.as_mut().filter(|pending| {
                id.is_none_or(|id| pending.id == id) && pending.ready && !pending.finished
            }) {
                let _ = pending.send_terminal(SelectionEvent::Failed(
                    "Selection lost focus; retry capture".into(),
                ));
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
            refresh_from: None,
            refresh_failed: false,
            refresh_annotation_updates: Vec::new(),
            history_available: false,
            history_replay: false,
            history_screen: None,
            history_position: None,
            history_failed: false,
            previous_region: None,
            previous_regions: Vec::new(),
            active_window: None,
        }
    }

    fn multiscreen_info() -> SelectionInfo {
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
        selection
    }

    fn start_ready(
        broker: &SelectionBroker,
        data: SelectionInfo,
    ) -> (u32, Receiver<SelectionEvent>) {
        let (id, events) = broker.start(data).unwrap();
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        (id, events)
    }

    #[test]
    fn initial_region_uses_frozen_display_pixels_without_clipping() {
        let mut selection = multiscreen_info();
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
    fn previous_regions_keep_distinct_selectable_geometry_before_applying_limit() {
        let mut selection = multiscreen_info();
        let last_live = Rect {
            x: -11,
            y: 1,
            width: 1,
            height: 1,
        };
        let crossing_gap = Rect {
            x: -20,
            width: 41,
            ..last_live
        };
        let older = Rect { x: 20, ..last_live };
        let gap_only = Rect {
            x: -10,
            width: 20,
            ..last_live
        };
        let candidates = [
            Rect {
                width: 0,
                ..last_live
            },
            last_live,
            gap_only,
            last_live,
            Rect {
                x: -101,
                width: 2,
                ..last_live
            },
            crossing_gap,
            Rect {
                x: i64::MAX,
                ..last_live
            },
            crossing_gap,
            older,
        ];
        selection.set_previous_regions(candidates, 2);
        assert_eq!(selection.previous_region, Some(last_live));
        assert_eq!(selection.previous_regions, [last_live, crossing_gap]);
        let wire = serde_json::to_value(&selection).unwrap();
        assert_eq!(wire["previousRegion"], serde_json::json!(last_live));
        assert_eq!(
            wire["previousRegions"],
            serde_json::json!([last_live, crossing_gap])
        );

        selection.set_previous_regions(candidates, usize::MAX);
        assert_eq!(selection.previous_regions, [last_live, crossing_gap, older]);
        selection.set_previous_regions([gap_only, older], 1);
        assert_eq!(selection.previous_region, Some(older));
        assert_eq!(selection.previous_regions, [older]);
    }

    #[test]
    fn empty_scroll_and_replay_regions_keep_the_legacy_wire_shape() {
        let mut selection = multiscreen_info();
        let region = selection.displays[0].bounds;
        let ordinary = serde_json::to_value(&selection).unwrap();
        assert!(ordinary.get("previousRegion").is_none());
        assert!(ordinary.get("previousRegions").is_none());

        selection.set_previous_regions([region], 1);
        assert_eq!(selection.previous_region, Some(region));
        selection.set_previous_regions([region], 0);
        assert_eq!(serde_json::to_value(&selection).unwrap(), ordinary);

        for (scroll_only, history_replay) in [(true, false), (false, true)] {
            selection.scroll_only = false;
            selection.history_replay = false;
            selection.set_previous_regions([region], 1);
            selection.scroll_only = scroll_only;
            selection.history_replay = history_replay;
            selection.set_previous_regions([region], 1);
            let wire = serde_json::to_value(&selection).unwrap();
            assert!(wire.get("previousRegion").is_none());
            assert!(wire.get("previousRegions").is_none());
        }
    }

    #[test]
    fn native_show_is_reserved_once_per_loaded_session() {
        let broker = SelectionBroker::default();
        let (id, receiver) = broker.start(info()).unwrap();
        assert!(broker.begin_show(id).is_err());
        broker.take_info().unwrap().unwrap();
        assert!(broker.begin_show(id.wrapping_add(1)).is_err());
        broker.begin_show(id).unwrap();
        assert!(broker.begin_show(id).is_err());
        broker.ready(id).unwrap();
        assert!(matches!(receiver.try_recv(), Ok(SelectionEvent::Ready)));
        assert!(broker.begin_show(id).is_err());
        broker
            .refresh(
                id,
                SelectionRefresh {
                    region: None,
                    annotation_updates: Vec::new(),
                },
            )
            .unwrap();
        assert!(broker.begin_show(id).is_err());
        broker.clear(id);
        let (next, _receiver) = broker.start(info()).unwrap();
        broker.take_info().unwrap().unwrap();
        assert!(broker.begin_show(id).is_err());
        assert!(broker.begin_show(next).is_ok());
    }

    #[test]
    fn refreshed_info_carries_the_exact_region_origin_and_transient_preferences() {
        let mut selection = multiscreen_info();
        let ordinary = serde_json::to_value(&selection).unwrap();
        assert!(ordinary.get("refreshFrom").is_none());
        assert!(ordinary.get("refreshFailed").is_none());
        assert!(ordinary.get("refreshAnnotationUpdates").is_none());

        let region = Rect {
            x: -11,
            y: 1,
            width: 3,
            height: 1,
        };
        let request: SelectionRefresh = serde_json::from_value(serde_json::json!({
            "region": region,
            "annotationUpdates": [{"shapeColor": "#ffffff"}]
        }))
        .unwrap();
        selection.set_refresh(42, request.clone(), false);
        let fresh = serde_json::to_value(&selection).unwrap();
        assert_eq!(fresh["refreshFrom"], 42);
        assert!(fresh.get("refreshFailed").is_none());
        assert_eq!(fresh["initialRegion"], serde_json::json!(region));
        assert_eq!(
            fresh["refreshAnnotationUpdates"],
            serde_json::json!([{"shapeColor": "#ffffff"}])
        );

        selection.set_refresh(43, request, true);
        let fallback = serde_json::to_value(&selection).unwrap();
        assert_eq!(fallback["refreshFrom"], 43);
        assert_eq!(fallback["refreshFailed"], true);
        assert_eq!(fallback["initialRegion"], serde_json::json!(region));

        let no_region: SelectionRefresh = serde_json::from_str("{}").unwrap();
        selection.set_refresh(44, no_region, false);
        let without_region = serde_json::to_value(&selection).unwrap();
        assert!(without_region.get("initialRegion").is_none());
        assert!(without_region.get("initialRegionUnavailable").is_none());
        assert!(without_region.get("refreshFailed").is_none());
        assert!(without_region.get("refreshAnnotationUpdates").is_none());
    }

    #[test]
    fn history_preview_flags_are_optional_and_use_the_camel_case_wire_contract() {
        let mut data = info();
        let ordinary = serde_json::to_value(&data).unwrap();
        for field in [
            "historyAvailable",
            "historyReplay",
            "historyFailed",
            "historyPosition",
        ] {
            assert!(ordinary.get(field).is_none());
        }
        data.history_available = true;
        assert_eq!(
            serde_json::to_value(&data).unwrap()["historyAvailable"],
            true
        );
        data.history_available = false;
        data.history_replay = true;
        data.history_position = Some(SelectionHistoryPosition { index: 0, total: 3 });
        let replay = serde_json::to_value(&data).unwrap();
        assert_eq!(replay["historyReplay"], true);
        assert_eq!(
            replay["historyPosition"],
            serde_json::json!({"index":0,"total":3})
        );
        data.history_replay = false;
        data.history_position = None;
        data.history_failed = true;
        assert_eq!(serde_json::to_value(&data).unwrap()["historyFailed"], true);
    }

    #[test]
    fn history_requires_an_eligible_current_ready_session_and_preserves_its_exact_region() {
        let broker = SelectionBroker::default();
        let show = |region| SelectionHistory {
            action: SelectionHistoryAction::Show,
            region,
            annotation_updates: Vec::new(),
        };
        for scroll_only in [false, true] {
            let mut data = info();
            data.scroll_only = scroll_only;
            data.history_available = scroll_only;
            let (id, events) = start_ready(&broker, data);
            assert!(broker.history(id, show(None)).is_err());
            assert!(events.try_recv().is_err());
            broker.clear(id);
        }

        let mut data = multiscreen_info();
        data.history_available = true;
        let (id, events) = broker.start(data).unwrap();
        assert!(broker.history(id, show(None)).is_err());
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        assert!(broker.history(id.wrapping_sub(1), show(None)).is_err());
        assert!(broker
            .history(id, serde_json::from_str(r#"{"action":"return"}"#).unwrap())
            .is_err());

        let region = Rect {
            x: -11,
            y: 1,
            width: 3,
            height: 1,
        };
        assert!(broker
            .history(id, show(Some(Rect { x: -10, ..region })))
            .is_err());
        assert!(broker
            .history(id, show(Some(Rect { x: -101, ..region })))
            .is_err());
        let request = serde_json::from_value(serde_json::json!({
            "action": "show",
            "region": region,
            "annotationUpdates": [{"shapeColor":"#ffffff"}]
        }))
        .unwrap();
        broker.history(id, request).unwrap();
        let SelectionEvent::History {
            request,
            close_generation,
        } = events.recv().unwrap()
        else {
            panic!("expected history transition");
        };
        assert_eq!(request.action, SelectionHistoryAction::Show);
        assert_eq!(request.region, Some(region));
        assert!(
            matches!(&request.annotation_updates[..], [AnnotationPreferenceUpdate::ShapeColor(color)] if color == "#ffffff")
        );
        assert!(broker.history(id, show(None)).is_err());
        assert!(broker.finish(id, None, None).is_err());
        broker.clear(id);
        assert!(!broker.was_closed_since(close_generation));
        broker.close_active();
        assert!(broker.was_closed_since(close_generation));
    }

    #[test]
    fn replay_only_returns_without_changes_or_cancels() {
        let broker = SelectionBroker::default();
        let replay = || {
            let mut data = info();
            data.history_replay = true;
            data
        };
        let (id, events) = start_ready(&broker, replay());
        let show = serde_json::from_str(r#"{"action":"show"}"#).unwrap();
        assert!(broker.history(id, show).is_err());
        assert!(broker
            .refresh(id, serde_json::from_str("{}").unwrap())
            .is_err());
        assert!(broker.with_ready_session(id, || Ok(())).is_err());
        assert!(broker.element_target(id, Point { x: 0, y: 0 }).is_err());
        let selection = Selection {
            start: Point { x: -2, y: 0 },
            end: Point { x: -1, y: 1 },
            action: Some(CaptureAction::Save),
            annotation_updates: Vec::new(),
        };
        assert!(broker.finish(id, Some(selection), None).is_err());

        for invalid in [
            r#"{"action":"return","region":{"x":-2,"y":0,"width":1,"height":1}}"#,
            r##"{"action":"return","annotationUpdates":[{"shapeColor":"#ffffff"}]}"##,
        ] {
            assert!(broker
                .history(id, serde_json::from_str(invalid).unwrap())
                .is_err());
        }
        assert!(events.try_recv().is_err());
        let returned: SelectionHistory = serde_json::from_str(r#"{"action":"return"}"#).unwrap();
        broker.history(id, returned.clone()).unwrap();
        assert!(matches!(
            events.recv().unwrap(),
            SelectionEvent::History {
                request: SelectionHistory {
                    action: SelectionHistoryAction::Return,
                    region: None,
                    ..
                },
                ..
            }
        ));
        assert!(broker.history(id, returned.clone()).is_err());
        broker.clear(id);

        let (next, events) = start_ready(&broker, replay());
        assert!(broker.history(id, returned.clone()).is_err());
        broker.finish(next, None, None).unwrap();
        assert!(matches!(
            events.recv().unwrap(),
            SelectionEvent::Finished(None)
        ));
        assert!(broker.history(next, returned).is_err());
    }

    #[test]
    fn replay_navigation_uses_only_the_current_native_position() {
        let broker = SelectionBroker::default();
        let request = |action: &str| {
            serde_json::from_value::<SelectionHistory>(serde_json::json!({"action":action}))
                .unwrap()
        };
        for (index, action, allowed) in [
            (0, "older", true),
            (0, "newer", false),
            (1, "older", true),
            (1, "newer", true),
            (2, "older", false),
            (2, "newer", true),
        ] {
            let mut data = info();
            data.history_replay = true;
            data.history_position = Some(SelectionHistoryPosition { index, total: 3 });
            let (id, events) = broker.start(data).unwrap();
            assert!(broker.history(id, request(action)).is_err());
            broker.take_info().unwrap();
            broker.ready(id).unwrap();
            assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
            assert!(broker.history(id + 1, request(action)).is_err());

            for fields in [
                serde_json::json!({"region":{"x":-2,"y":0,"width":1,"height":1}}),
                serde_json::json!({"annotationUpdates":[{"shapeColor":"#ffffff"}]}),
            ] {
                let mut forged = fields;
                forged["action"] = action.into();
                let forged = serde_json::from_value(forged).unwrap();
                assert!(broker.history(id, forged).is_err());
            }
            assert!(events.try_recv().is_err());
            let expected = request(action).action;
            assert_eq!(broker.history(id, request(action)).is_ok(), allowed);
            if allowed {
                assert!(matches!(
                    events.recv().unwrap(),
                    SelectionEvent::History { request, .. } if request.action == expected
                ));
                assert!(broker.history(id, request(action)).is_err());
            } else {
                assert!(events.try_recv().is_err());
            }
            broker.clear(id);
        }

        for request in [
            r#"{"action":"older","index":1}"#,
            r#"{"action":"newer","entryId":"untrusted"}"#,
            r#"{"action":"older","historyPosition":{"index":0,"total":2}}"#,
            r#"{"action":"Older"}"#,
        ] {
            assert!(serde_json::from_str::<SelectionHistory>(request).is_err());
        }
    }

    #[test]
    fn missing_or_invalid_replay_positions_allow_return_without_navigation() {
        let broker = SelectionBroker::default();
        let request = |action| SelectionHistory {
            action,
            region: None,
            annotation_updates: Vec::new(),
        };
        for (replay, scroll_only, position) in [
            (true, false, None),
            (
                true,
                false,
                Some(SelectionHistoryPosition { index: 0, total: 0 }),
            ),
            (
                true,
                false,
                Some(SelectionHistoryPosition {
                    index: usize::MAX,
                    total: usize::MAX,
                }),
            ),
            (
                false,
                false,
                Some(SelectionHistoryPosition { index: 1, total: 3 }),
            ),
            (
                true,
                true,
                Some(SelectionHistoryPosition { index: 1, total: 3 }),
            ),
        ] {
            let mut data = info();
            data.history_replay = replay;
            data.scroll_only = scroll_only;
            data.history_position = position;
            let (id, events) = broker.start(data).unwrap();
            assert!(broker
                .take_info()
                .unwrap()
                .unwrap()
                .history_position
                .is_none());
            broker.ready(id).unwrap();
            assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
            assert!(broker
                .history(id, request(SelectionHistoryAction::Older))
                .is_err());
            assert!(broker
                .history(id, request(SelectionHistoryAction::Newer))
                .is_err());
            assert!(events.try_recv().is_err());
            let returned = broker.history(id, request(SelectionHistoryAction::Return));
            assert_eq!(returned.is_ok(), replay && !scroll_only);
            broker.clear(id);
        }
    }

    #[test]
    fn refresh_requires_a_current_ready_non_scroll_session_and_exact_visible_region() {
        let broker = SelectionBroker::default();
        let request = |region| SelectionRefresh {
            region,
            annotation_updates: Vec::new(),
        };
        let (id, events) = broker.start(multiscreen_info()).unwrap();
        assert!(broker.refresh(id, request(None)).is_err());
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        assert!(broker.refresh(id.wrapping_add(1), request(None)).is_err());

        let area = Rect {
            x: -11,
            y: 1,
            width: 3,
            height: 1,
        };
        for invalid in [
            Rect { x: -10, ..area },
            Rect { x: -101, ..area },
            Rect {
                x: i64::MAX,
                ..area
            },
            Rect { width: 0, ..area },
        ] {
            assert!(broker.refresh(id, request(Some(invalid))).is_err());
        }
        assert!(events.try_recv().is_err());
        broker.refresh(id, request(Some(area))).unwrap();
        assert!(matches!(
            events.recv().unwrap(),
            SelectionEvent::Refresh {
                request: SelectionRefresh { region: Some(region), .. }, ..
            } if region == area
        ));
        assert!(broker.refresh(id, request(None)).is_err());
        assert!(broker.finish(id, None, None).is_err());
        broker.clear(id);

        let mut scroll = info();
        scroll.scroll_only = true;
        let (scroll_id, events) = broker.start(scroll).unwrap();
        broker.take_info().unwrap();
        broker.ready(scroll_id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        assert!(broker.refresh(id, request(None)).is_err());
        assert!(broker.refresh(scroll_id, request(None)).is_err());
        assert!(broker.bounds(scroll_id).is_ok());
        broker.clear(scroll_id);

        let (regionless_id, events) = broker.start(info()).unwrap();
        broker.take_info().unwrap();
        broker.ready(regionless_id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        broker.refresh(regionless_id, request(None)).unwrap();
        assert!(matches!(
            events.recv().unwrap(),
            SelectionEvent::Refresh {
                request: SelectionRefresh { region: None, .. },
                ..
            }
        ));
    }

    #[test]
    fn refresh_without_region_and_finish_are_mutually_exclusive() {
        use std::sync::Barrier;

        let broker = SelectionBroker::default();
        let (id, events) = broker.start(info()).unwrap();
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        let barrier = Barrier::new(2);
        let (refreshed, finished) = std::thread::scope(|scope| {
            let refresh = scope.spawn(|| {
                barrier.wait();
                broker.refresh(id, serde_json::from_str("{}").unwrap())
            });
            barrier.wait();
            let finished = broker.finish(id, None, None);
            (refresh.join().unwrap(), finished)
        });
        assert_ne!(refreshed.is_ok(), finished.is_ok());
        let event = events.recv().unwrap();
        if refreshed.is_ok() {
            assert!(matches!(
                event,
                SelectionEvent::Refresh {
                    request: SelectionRefresh { region: None, .. },
                    ..
                }
            ));
        } else {
            assert!(matches!(event, SelectionEvent::Finished(None)));
        }
        assert!(events.try_recv().is_err());
    }

    #[test]
    fn a_refresh_only_finishes_the_session_after_the_event_was_queued() {
        let broker = SelectionBroker::default();
        let (id, events) = broker.start(info()).unwrap();
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        drop(events);
        assert!(broker
            .refresh(id, serde_json::from_str("{}").unwrap())
            .is_err());
        assert!(broker.bounds(id).is_ok());
    }

    #[test]
    fn native_close_invalidates_a_refresh_even_between_sessions() {
        let broker = SelectionBroker::default();
        let (id, events) = broker.start(info()).unwrap();
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        assert!(matches!(events.recv().unwrap(), SelectionEvent::Ready));
        broker
            .refresh(id, serde_json::from_str("{}").unwrap())
            .unwrap();
        let SelectionEvent::Refresh {
            close_generation, ..
        } = events.recv().unwrap()
        else {
            panic!("expected a queued refresh");
        };
        broker.clear(id);
        broker.cancel_active();
        assert!(!broker.was_closed_since(close_generation));
        broker.close_active();
        assert!(broker.was_closed_since(close_generation));

        let (next, events) = broker.start(info()).unwrap();
        broker.close_active();
        assert!(matches!(
            events.recv().unwrap(),
            SelectionEvent::Finished(None)
        ));
        assert!(broker.ready(next).is_err());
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
        for action in [
            None,
            Some(CaptureAction::Save),
            Some(CaptureAction::Whiteboard),
            Some(CaptureAction::TransparentWhiteboard),
        ] {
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
            "action": "reverseArrow",
            "annotationUpdates": [{ "lineWidth": 13 }]
        }))
        .unwrap();
        broker.finish(id, Some(selection), None).unwrap();
        broker.cancel_if_ready(Some(id));
        assert!(matches!(receiver.recv().unwrap(), SelectionEvent::Ready));
        assert!(matches!(
            receiver.recv().unwrap(),
            SelectionEvent::Finished(Some(Selection {
                action: Some(CaptureAction::ReverseArrow),
                annotation_updates,
                ..
            })) if matches!(annotation_updates.as_slice(),
                [crate::annotation_preferences::AnnotationPreferenceUpdate::LineWidth(13)])
        ));
    }

    #[test]
    fn hands_off_magnify_from_the_frozen_selection() {
        let broker = SelectionBroker::default();
        let (id, receiver) = broker.start(info()).unwrap();
        broker.take_info().unwrap();
        broker.ready(id).unwrap();
        let selection: Selection = serde_json::from_value(serde_json::json!({
            "start": { "x": 0, "y": 0 },
            "end": { "x": 5, "y": 5 },
            "action": "magnify",
            "annotationUpdates": [{ "shape": "magnify" }]
        }))
        .unwrap();
        assert_eq!(
            serde_json::to_value(selection.action).unwrap(),
            serde_json::json!("magnify")
        );
        broker.finish(id, Some(selection), None).unwrap();
        assert!(matches!(receiver.recv().unwrap(), SelectionEvent::Ready));
        assert!(matches!(
            receiver.recv().unwrap(),
            SelectionEvent::Finished(Some(Selection {
                action: Some(CaptureAction::Magnify),
                annotation_updates,
                ..
            })) if matches!(
                annotation_updates.as_slice(),
                [crate::annotation_preferences::AnnotationPreferenceUpdate::Shape(
                    crate::annotation_preferences::AnnotationShape::Magnify
                )]
            )
        ));
    }

    #[test]
    fn accepts_whiteboard_actions_only_for_a_live_regular_selection() {
        for (wire, expected) in [
            ("whiteboard", CaptureAction::Whiteboard),
            (
                "transparentWhiteboard",
                CaptureAction::TransparentWhiteboard,
            ),
        ] {
            let broker = SelectionBroker::default();
            let (id, receiver) = broker.start(info()).unwrap();
            broker.take_info().unwrap();
            broker.ready(id).unwrap();
            let selection = serde_json::from_value(serde_json::json!({
                "start": { "x": 0, "y": 0 },
                "end": { "x": 5, "y": 5 },
                "action": wire
            }))
            .unwrap();
            broker.finish(id, Some(selection), None).unwrap();
            assert!(matches!(receiver.recv().unwrap(), SelectionEvent::Ready));
            assert!(matches!(
                receiver.recv().unwrap(),
                SelectionEvent::Finished(Some(Selection { action: Some(action), .. }))
                    if action == expected
            ));
        }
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
