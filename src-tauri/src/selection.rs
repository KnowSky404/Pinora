use std::{
    sync::atomic::{AtomicU64, Ordering},
    sync::{
        mpsc::{sync_channel, RecvTimeoutError},
        Arc, Condvar, Mutex,
    },
    time::{Duration, Instant},
};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    annotation_preferences::AnnotationPreferences,
    capture::{
        capture_snapshots_checked, display_at_point, preview_memory, same_display_layout,
        verify_display_layout, CapturedImage, Display, Snapshot,
    },
    composition::{desktop_bounds, MAX_SESSION_BYTES},
    config::MagnifierPreferences,
    image_transform::ColorTextFormat,
    output::encode_preview_png,
    selection::{
        matches_window_bounds, Background, Point, Rect, Selection, SelectionBroker, SelectionEvent,
        SelectionHistory, SelectionHistoryAction, SelectionHistoryPosition, SelectionInfo,
        SelectionRefresh, SelectionReservation,
    },
    window::{EditorLayout, ToolbarAlignment},
};
use serde::Serialize;
use tauri::{
    AppHandle, Emitter, Manager, State, WebviewUrl, WebviewWindow, WebviewWindowBuilder,
    WindowEvent,
};

use crate::{platform, CaptureState};

#[path = "selection_poll.rs"]
pub(crate) mod selection_poll;

pub fn prepare(
    displays: &[Display],
    snapshots: &[Snapshot],
    retained: u64,
    scroll_only: bool,
    active: Option<platform::ForegroundWindow>,
) -> Result<(SelectionInfo, u64), String> {
    prepare_with_windows(
        displays,
        snapshots,
        retained,
        scroll_only,
        platform::visible_windows(active).unwrap_or_default(),
    )
}

fn snapshot_bytes(snapshots: &[Snapshot]) -> Result<u64, String> {
    snapshots
        .iter()
        .try_fold(0_u64, |total, snapshot| {
            total.checked_add(snapshot.rgba.capacity() as u64)
        })
        .ok_or_else(|| "Capture memory budget exceeded".into())
}

fn display_rect(display: &Display) -> Rect {
    Rect {
        x: i64::from(display.x),
        y: i64::from(display.y),
        width: display.width,
        height: display.height,
    }
}

fn background_memory(
    width: u32,
    height: u32,
    png_len: usize,
    png_capacity: usize,
) -> Result<u64, String> {
    // All backgrounds are serialized together, so allow six base64 copies per image.
    let encoded = (png_len as u64)
        .checked_add(2)
        .and_then(|bytes| (bytes / 3).checked_mul(4))
        .ok_or("Capture memory budget exceeded")?;
    preview_memory(width, height, png_len, png_capacity)?
        .checked_add(
            encoded
                .checked_mul(2)
                .ok_or("Capture memory budget exceeded")?,
        )
        .ok_or_else(|| "Capture memory budget exceeded".into())
}

fn prepare_with_windows(
    displays: &[Display],
    snapshots: &[Snapshot],
    retained: u64,
    scroll_only: bool,
    window_bounds: platform::WindowBounds,
) -> Result<(SelectionInfo, u64), String> {
    if displays.is_empty() || displays.len() != snapshots.len() {
        return Err("Snapshot count does not match its layout".into());
    }
    let bounds = desktop_bounds(displays)?;
    let width = u32::try_from(bounds[2] - bounds[0]).map_err(|_| "Desktop is too wide")?;
    let height = u32::try_from(bounds[3] - bounds[1]).map_err(|_| "Desktop is too tall")?;
    let desktop = Rect {
        x: bounds[0],
        y: bounds[1],
        width,
        height,
    };
    let frame_bytes = snapshot_bytes(snapshots)?;
    let mut reserved = retained
        .checked_add(frame_bytes)
        .ok_or("Capture memory budget exceeded")?;
    let mut backgrounds = Vec::new();
    backgrounds
        .try_reserve_exact(displays.len())
        .map_err(|_| "Could not allocate selection backgrounds")?;
    let mut order: Vec<usize> = (0..displays.len()).collect();
    order.sort_unstable_by_key(|&index| (!displays[index].primary, displays[index].id));
    for index in order.into_iter().rev() {
        let display = &displays[index];
        let snapshot = &snapshots[index];
        if display.id != snapshot.display_id {
            return Err("Snapshot does not match its display".into());
        }
        let other = reserved
            .checked_sub(snapshot.rgba.len() as u64)
            .ok_or("Capture memory budget exceeded")?;
        let png = encode_preview_png(&snapshot.rgba, snapshot.width, snapshot.height, other)?;
        let image_memory =
            background_memory(snapshot.width, snapshot.height, png.len(), png.capacity())?;
        reserved = reserved
            .checked_add(image_memory)
            .filter(|bytes| *bytes <= MAX_SESSION_BYTES)
            .ok_or("Capture memory budget exceeded")?;
        backgrounds.push(Background {
            bounds: display_rect(display),
            scale_factor: display.scale_factor,
            png_base64: STANDARD.encode(&png),
        });
    }
    let [x, y] = platform::cursor_position()?;
    Ok((
        selection_info(
            desktop,
            backgrounds,
            Point { x, y },
            scroll_only,
            window_bounds,
        ),
        reserved - retained - frame_bytes,
    ))
}

fn selection_info(
    desktop: Rect,
    displays: Vec<Background>,
    initial_cursor: Point,
    scroll_only: bool,
    window_bounds: platform::WindowBounds,
) -> SelectionInfo {
    let active_window = window_bounds
        .active_window
        .and_then(|bounds| bounds.intersection(desktop))
        .filter(|bounds| {
            displays
                .iter()
                .any(|screen| screen.bounds.intersection(*bounds).is_some())
        });
    SelectionInfo {
        session_id: 0,
        scroll_only,
        desktop,
        displays,
        initial_cursor,
        initial_region: None,
        initial_region_unavailable: false,
        refresh_from: None,
        refresh_failed: false,
        refresh_annotation_updates: Vec::new(),
        history_available: false,
        history_replay: false,
        history_failed: false,
        history_screen: None,
        history_position: None,
        previous_region: None,
        previous_regions: Vec::new(),
        active_window,
        windows: window_bounds.windows,
        element_windows: window_bounds.element_windows,
    }
}

struct Cleanup<'a> {
    app: &'a AppHandle,
    broker: &'a SelectionBroker,
    id: u32,
    keep_window: bool,
}

impl Drop for Cleanup<'_> {
    fn drop(&mut self) {
        if !self.keep_window {
            let _ = dismiss(self.app);
        }
        self.broker.clear(self.id);
    }
}

static RESERVATION: (Mutex<SelectionReservation>, Condvar) =
    (Mutex::new(SelectionReservation::new()), Condvar::new());

#[derive(Serialize, Clone)]
#[serde(rename_all = "camelCase")]
struct ClearSelection {
    clear_token: String,
    completing: bool,
}

pub fn dismiss(app: &AppHandle) -> Result<(), String> {
    clear_background(app, false)
}

pub fn prepare_completion(app: &AppHandle) -> Result<(), String> {
    clear_background(app, true)?;
    wait_for_background(app, true)
}

fn clear_background(app: &AppHandle, completing: bool) -> Result<(), String> {
    let token = RESERVATION
        .0
        .lock()
        .map_err(|_| "Selection state unavailable")?
        .begin_clear();
    if let Some(window) = app.get_webview_window("selection") {
        if !completing {
            window.hide().map_err(|error| error.to_string())?;
        }
        if let Some(token) = token {
            window
                .emit(
                    "pinora://selection-session",
                    ClearSelection {
                        clear_token: token.to_string(),
                        completing,
                    },
                )
                .map_err(|error| error.to_string())?;
        }
    }
    Ok(())
}

/// The result window now covers the selected pixels with its own image.
pub fn dim(app: &AppHandle) -> Result<(), String> {
    #[derive(Clone, Serialize)]
    struct DimSelection {
        dim: bool,
    }
    if let Some(window) = app.get_webview_window("selection") {
        window
            .emit("pinora://selection-session", DimSelection { dim: true })
            .map_err(|error| error.to_string())?;
    }
    Ok(())
}

/// Runs on the capture worker, never on the native event-loop thread.
pub fn wait_for_clear(app: &AppHandle) -> Result<(), String> {
    wait_for_background(app, false)
}

fn wait_for_background(app: &AppHandle, completing: bool) -> Result<(), String> {
    let timeout = Duration::from_millis(if completing { 2_000 } else { 250 });
    let reservation = RESERVATION
        .0
        .lock()
        .map_err(|_| "Selection state unavailable")?;
    let (mut reservation, _) = RESERVATION
        .1
        .wait_timeout_while(reservation, timeout, |state| state.is_clearing())
        .map_err(|_| "Selection state unavailable")?;
    // Completion can also copy with the outstanding background reservation charged.
    if completing || !reservation.is_clearing() {
        return Ok(());
    }
    // A suspended/broken WebView cannot acknowledge DOM release; require native destruction.
    let token = reservation.begin_clear();
    reservation.begin_destroy();
    drop(reservation);
    if let Some(window) = app.get_webview_window("selection") {
        if let Some(token) = token {
            let _ = window.emit(
                "pinora://selection-session",
                ClearSelection {
                    clear_token: token.to_string(),
                    completing: false,
                },
            );
        }
        window.destroy().map_err(|error| error.to_string())?;
    }
    let reservation = RESERVATION
        .0
        .lock()
        .map_err(|_| "Selection state unavailable")?;
    let (reservation, _) = RESERVATION
        .1
        .wait_timeout_while(reservation, Duration::from_secs(2), |state| {
            state.is_clearing()
        })
        .map_err(|_| "Selection state unavailable")?;
    if reservation.is_clearing() {
        return Err("Selection window is still closing; retry capture".into());
    }
    Ok(())
}

#[tauri::command]
pub fn selection_cleared(window: WebviewWindow, clear_token: String) -> Result<(), String> {
    selection_window(&window)?;
    let token = clear_token
        .parse::<u64>()
        .map_err(|_| "Invalid selection clear token")?;
    let mut reservation = RESERVATION
        .0
        .lock()
        .map_err(|_| "Selection state unavailable")?;
    if reservation.acknowledge(token) {
        window
            .state::<CaptureState>()
            .selection_bytes
            .store(0, Ordering::Release);
        RESERVATION.1.notify_all();
    }
    Ok(())
}

pub struct ChosenRegion {
    pub selection: Selection,
    app: AppHandle,
    keep_window: bool,
}

impl ChosenRegion {
    pub fn keep(mut self) {
        self.keep_window = true;
    }
}

impl Drop for ChosenRegion {
    fn drop(&mut self) {
        if !self.keep_window {
            let _ = dismiss(&self.app);
        }
    }
}

static WINDOW_CREATION: Mutex<()> = Mutex::new(());
static WINDOW_INSTANCE: AtomicU64 = AtomicU64::new(0);

#[cfg(target_os = "windows")]
fn disable_selection_browser_accelerators(window: &WebviewWindow) -> Result<(), String> {
    use webview2_com::Microsoft::Web::WebView2::Win32::ICoreWebView2Settings3;
    use windows::core::Interface;

    let (sender, receiver) = sync_channel(1);
    window
        .with_webview(move |webview| {
            // Tauri invokes the callback on the controller's native thread.
            let result = unsafe {
                webview
                    .controller()
                    .CoreWebView2()
                    .and_then(|view| view.Settings())
                    .and_then(|settings| settings.cast::<ICoreWebView2Settings3>())
                    .and_then(|settings| settings.SetAreBrowserAcceleratorKeysEnabled(false))
            };
            let _ = sender.send(result.map_err(|error| error.to_string()));
        })
        .map_err(|error| error.to_string())?;
    receiver
        .recv_timeout(Duration::from_secs(2))
        .map_err(|_| "Selection browser accelerator setup timed out".to_owned())?
}

fn selection_surface(app: &AppHandle) -> Result<(WebviewWindow, u64), String> {
    let _guard = WINDOW_CREATION
        .lock()
        .map_err(|_| "Selection window unavailable")?;
    if let Some(window) = app.get_webview_window("selection") {
        return Ok((window, WINDOW_INSTANCE.load(Ordering::Acquire)));
    }
    let instance = WINDOW_INSTANCE
        .fetch_update(Ordering::AcqRel, Ordering::Acquire, |id| id.checked_add(1))
        .map_err(|_| "Selection window state exhausted; restart Pinora")?
        + 1;
    let window = WebviewWindowBuilder::new(app, "selection", WebviewUrl::App("index.html".into()))
        .decorations(false)
        .shadow(false)
        .transparent(true)
        .background_color(tauri::webview::Color(0, 0, 0, 0))
        .resizable(false)
        .skip_taskbar(true)
        .always_on_top(true)
        .visible_on_all_workspaces(true)
        .zoom_hotkeys_enabled(false)
        .visible(false)
        .build()
        .map_err(|error| error.to_string())?;
    if let Err(error) = platform::disable_window_animations(&window) {
        let _ = window.destroy();
        return Err(error);
    }
    #[cfg(target_os = "windows")]
    if disable_selection_browser_accelerators(&window).is_err() {
        crate::diagnostics::record("selection.browser_accelerators.unavailable");
    }
    let handle = app.clone();
    window.on_window_event(move |event| {
        let capture = handle.state::<CaptureState>();
        let current = WINDOW_INSTANCE.load(Ordering::Acquire) == instance;
        match event {
            WindowEvent::CloseRequested { api, .. } => {
                api.prevent_close();
                if current {
                    capture.selection.close_active();
                }
            }
            WindowEvent::Destroyed => {
                if current {
                    capture.selection.cancel_active();
                }
                if let Ok(mut reservation) = RESERVATION.0.lock() {
                    if reservation.destroyed(instance) {
                        capture.selection_bytes.store(0, Ordering::Release);
                        RESERVATION.1.notify_all();
                    }
                }
            }
            WindowEvent::Focused(false) if current => capture.selection.cancel_if_ready(None),
            _ => {}
        }
    });
    Ok((window, instance))
}

pub fn warm_up(app: &AppHandle) {
    let app = app.clone();
    // WebView2 creation must stay off the Windows event-loop thread.
    std::thread::spawn(move || {
        if selection_surface(&app).is_err() {
            crate::diagnostics::record("selection.warmup.failed");
        } else {
            crate::diagnostics::record("selection.warmup.ready");
        }
    });
}

enum SelectionChoice {
    Confirmed(ChosenRegion),
    Transition {
        from: u32,
        close_generation: u32,
        action: SelectionTransition,
    },
}

enum SelectionTransition {
    Refresh {
        request: SelectionRefresh,
        window: WebviewWindow,
    },
    History(SelectionHistory),
}

fn choose(
    app: &AppHandle,
    broker: &Arc<SelectionBroker>,
    info: SelectionInfo,
    background_bytes: u64,
    close_generation: Option<u32>,
    on_ready: impl FnOnce() -> Result<(), String>,
) -> Result<Option<SelectionChoice>, String> {
    if crate::lifecycle::is_quitting(app) {
        return Err("The application is exiting".into());
    }
    dismiss(app)?;
    let x = i32::try_from(info.desktop.x).map_err(|_| "Invalid desktop origin")?;
    let y = i32::try_from(info.desktop.y).map_err(|_| "Invalid desktop origin")?;
    let width = info.desktop.width;
    let height = info.desktop.height;
    let (sender, receiver) = sync_channel(1);
    let handle = app.clone();
    std::thread::spawn(move || {
        let _ = sender.send(selection_surface(&handle));
    });
    let (window, instance) = receiver
        .recv_timeout(Duration::from_secs(15))
        .map_err(|_| "Selection window did not start; retry")??;
    crate::diagnostics::record("capture.overlay.window.ready");
    window
        .set_focusable(true)
        .map_err(|error| error.to_string())?;
    window.set_zoom(1.0).map_err(|error| error.to_string())?;
    #[cfg(target_os = "windows")]
    {
        crate::image_window::place_physical_window(&window, [x, y], [width, height])?;
    }
    #[cfg(target_os = "macos")]
    {
        window
            .set_position(tauri::LogicalPosition::new(f64::from(x), f64::from(y)))
            .and_then(|()| {
                window.set_size(tauri::LogicalSize::new(f64::from(width), f64::from(height)))
            })
            .map_err(|error| error.to_string())?;
    }
    crate::diagnostics::record("capture.overlay.configured");
    let (id, receiver) = broker.start(info)?;
    let mut cleanup = Cleanup {
        app,
        broker,
        id,
        keep_window: false,
    };
    // With a new pending session installed, later native close requests cancel it directly.
    if close_generation.is_some_and(|generation| broker.was_closed_since(generation)) {
        return Ok(None);
    }
    {
        let mut reservation = RESERVATION
            .0
            .lock()
            .map_err(|_| "Selection state unavailable")?;
        reservation.reserve(instance)?;
        app.state::<CaptureState>()
            .selection_bytes
            .store(background_bytes, Ordering::Release);
    }
    window
        .emit("pinora://selection-session", Some(id))
        .map_err(|error| error.to_string())?;
    crate::diagnostics::record("capture.overlay.requested");
    let event = match receiver.recv_timeout(Duration::from_secs(15)) {
        Ok(SelectionEvent::Ready) => {
            on_ready()?;
            receiver
                .recv()
                .map_err(|_| "Selection window closed unexpectedly")?
        }
        Ok(event) => event,
        Err(RecvTimeoutError::Timeout) => return Err("Selection window did not load; retry".into()),
        Err(RecvTimeoutError::Disconnected) => {
            return Err("Selection window closed unexpectedly".into())
        }
    };
    match event {
        SelectionEvent::Finished(Some(selection)) => {
            // Keep the frozen desktop until the decoded result has matching bounds and focus.
            window
                .set_focusable(false)
                .map_err(|error| error.to_string())?;
            cleanup.keep_window = true;
            Ok(Some(SelectionChoice::Confirmed(ChosenRegion {
                selection,
                app: app.clone(),
                keep_window: false,
            })))
        }
        SelectionEvent::Refresh {
            request,
            close_generation,
        } => {
            // The worker must obtain the compositor identity before hiding this window.
            cleanup.keep_window = true;
            Ok(Some(SelectionChoice::Transition {
                from: id,
                close_generation,
                action: SelectionTransition::Refresh { request, window },
            }))
        }
        SelectionEvent::History {
            request,
            close_generation,
        } => {
            cleanup.keep_window = true;
            Ok(Some(SelectionChoice::Transition {
                from: id,
                close_generation,
                action: SelectionTransition::History(request),
            }))
        }
        SelectionEvent::Finished(None) => Ok(None),
        SelectionEvent::Failed(reason) => Err(reason),
        SelectionEvent::Ready => Err("Invalid selection state; retry".into()),
    }
}

pub(crate) struct FrozenCapture<'a> {
    pub displays: &'a [Display],
    pub snapshots: Vec<Snapshot>,
    pub session_token: u64,
    pub retained: u64,
    pub history: Vec<CaptureHistory>, // Newest first, with session-local indices.
}

pub(crate) enum CaptureHistory {
    Current {
        bounds: Rect,
        revision: u64,
        image: Arc<CapturedImage>,
    },
    Archived(crate::recent::ArchivedReplay),
}

impl CaptureHistory {
    fn bounds(&self) -> Rect {
        match self {
            Self::Current { bounds, .. } => *bounds,
            Self::Archived(entry) => entry.bounds,
        }
    }

    fn matches(&self, revision: u64, image: Option<&Arc<CapturedImage>>) -> bool {
        match self {
            Self::Current {
                revision: expected_revision,
                image: expected_image,
                ..
            } => {
                revision == *expected_revision
                    && image.is_some_and(|image| Arc::ptr_eq(image, expected_image))
            }
            Self::Archived(_) => false,
        }
    }

    fn verify_available(&self, app: &AppHandle) -> Result<(), String> {
        let available = match self {
            Self::Current { .. } => {
                let state = app.state::<CaptureState>();
                let preview = state
                    .preview
                    .lock()
                    .map_err(|_| "Preview state unavailable")?;
                self.matches(state.revision.load(Ordering::Acquire), preview.as_ref())
            }
            Self::Archived(entry) => crate::recent::replay_available(app, entry),
        };
        if !available {
            return Err("历史截图已不可回放。".into());
        }
        Ok(())
    }
}

impl FrozenCapture<'_> {
    fn verify_live(&self, app: &AppHandle) -> Result<(), String> {
        if crate::lifecycle::is_quitting(app) {
            return Err("The application is exiting".into());
        }
        verify_display_layout(&platform::NativeCapture, self.displays, self.session_token)
    }

    fn prepare_refresh(
        &self,
        app: &AppHandle,
        visibility: platform::SelectionVisibility,
        was_closed: impl Fn() -> bool,
    ) -> Result<(Vec<Snapshot>, SelectionInfo, u64), String> {
        visibility.wait_until_hidden(Instant::now() + Duration::from_secs(2))?;
        self.verify_live(app)?;
        let retained = self
            .retained
            .checked_add(snapshot_bytes(&self.snapshots)?)
            .ok_or("Capture memory budget exceeded")?;
        let active = platform::foreground_window();
        if was_closed() {
            return Err("Selection window closed during refresh".into());
        }
        let (displays, snapshots, token) =
            capture_snapshots_checked(&platform::NativeCapture, None, retained)?;
        if was_closed() {
            return Err("Selection window closed during refresh".into());
        }
        visibility.wait_until_hidden(Instant::now())?;
        if token != self.session_token
            || !same_display_layout(self.displays, &displays)
            || self
                .snapshots
                .iter()
                .zip(&snapshots)
                .any(|(old, new)| (old.width, old.height) != (new.width, new.height))
        {
            return Err("Display layout changed during refresh; retry capture".into());
        }
        let (info, bytes) = prepare(self.displays, &snapshots, retained, false, active)?;
        self.verify_live(app)?;
        Ok((snapshots, info, bytes))
    }

    fn prepare_history(
        &self,
        app: &AppHandle,
        desktop: Rect,
        index: usize,
    ) -> Result<(SelectionInfo, u64), String> {
        self.verify_live(app)?;
        let history = self.history.get(index).ok_or("历史截图已不可回放。")?;
        let bounds = history.bounds();
        if !desktop.contains_rect(bounds) {
            return Err("历史截图的选区已不可用。".into());
        }
        let retained = self
            .retained
            .checked_add(snapshot_bytes(&self.snapshots)?)
            .ok_or("Capture memory budget exceeded")?;
        let archive;
        let (image, shared_png) = match history {
            CaptureHistory::Current { image, .. } => {
                history.verify_available(app)?;
                // The capture gate keeps the current preview allocated and already charged.
                (image.as_ref(), image.png.capacity() as u64)
            }
            CaptureHistory::Archived(entry) => {
                archive = crate::recent::load_replay(app, entry, retained)?;
                (&archive, 0)
            }
        };
        let bytes = background_memory(
            image.width,
            image.height,
            image.png.len(),
            image.png.capacity(),
        )?
        .checked_sub(shared_png)
        .ok_or("Capture memory budget exceeded")?;
        retained
            .checked_add(bytes)
            .filter(|required| *required <= MAX_SESSION_BYTES)
            .ok_or("Capture memory budget exceeded")?;
        let scale_factor = (f64::from(image.width) / f64::from(bounds.width))
            .max(f64::from(image.height) / f64::from(bounds.height))
            as f32;
        let mut info = selection_info(
            desktop,
            vec![Background {
                bounds,
                scale_factor,
                png_base64: STANDARD.encode(&image.png),
            }],
            Point {
                x: bounds.x,
                y: bounds.y,
            },
            false,
            platform::WindowBounds::default(),
        );
        info.set_initial_region(Some(bounds));
        info.history_replay = true;
        info.history_position = Some(SelectionHistoryPosition {
            index,
            total: self.history.len(),
        });
        let screen = display_at_point(self.displays, platform::cursor_position().ok());
        info.history_screen = self
            .displays
            .iter()
            .find(|display| Some(display.id) == screen)
            .map(display_rect);
        Ok((info, bytes))
    }
}

pub struct CaptureChoice {
    pub region: ChosenRegion,
    pub snapshots: Vec<Snapshot>,
    pub background_bytes: u64,
    pub retained: u64,
}

struct LiveSelection {
    desktop: Rect,
    previous_regions: Vec<Rect>,
    windows: platform::WindowBounds,
}

impl LiveSelection {
    fn restore_previous_regions(&self, info: &mut SelectionInfo) {
        info.set_previous_regions(
            self.previous_regions.iter().copied(),
            self.previous_regions.len(),
        );
    }
}

fn window_targets(info: &SelectionInfo) -> platform::WindowBounds {
    platform::WindowBounds {
        windows: info.windows.clone(),
        element_windows: info.element_windows.clone(),
        active_window: info.active_window,
    }
}

fn choose_history(
    app: &AppHandle,
    broker: &Arc<SelectionBroker>,
    frozen: &mut FrozenCapture<'_>,
    live: &LiveSelection,
    mut from: u32,
    mut close_generation: u32,
    request: SelectionHistory,
) -> Result<(Option<SelectionChoice>, u64), String> {
    if request.action != SelectionHistoryAction::Show {
        dismiss(app)?;
        return Err("没有可返回的实时选区。".into());
    }
    let mut index = 0;
    let failed = loop {
        let dismissed = dismiss(app);
        let cleared = wait_for_clear(app);
        if broker.was_closed_since(close_generation) {
            return Ok((None, 0));
        }
        cleared?;
        if dismissed.is_err() {
            break true;
        }
        frozen.retained = crate::image_window::retained_bytes(app)?;

        let mut replay_ready = false;
        let replay = (|| {
            let (info, bytes) = frozen.prepare_history(app, live.desktop, index)?;
            if broker.was_closed_since(close_generation) {
                return Ok(None);
            }
            frozen.verify_live(app)?;
            let history = frozen.history.get(index).ok_or("历史截图已不可回放。")?;
            history.verify_available(app)?;
            choose(app, broker, info, bytes, Some(close_generation), || {
                frozen.verify_live(app)?;
                history.verify_available(app)?;
                replay_ready = true;
                Ok(())
            })
        })();
        let navigation = match replay {
            Ok(None) => return Ok((None, 0)),
            Ok(Some(SelectionChoice::Transition {
                from: replay_id,
                close_generation: generation,
                action: SelectionTransition::History(navigation),
            })) => {
                from = replay_id;
                close_generation = generation;
                navigation
            }
            Ok(Some(_)) => break true,
            Err(_) if broker.was_closed_since(close_generation) => return Ok((None, 0)),
            // A shown replay can lose focus when the user switches apps. Do not steal it back.
            Err(error) if replay_ready => return Err(error),
            Err(_) => {
                // Discard only this session's reference to a replay that could not be presented.
                if index < frozen.history.len() {
                    frozen.history.remove(index);
                }
                break true;
            }
        };
        if navigation.region.is_some() || !navigation.annotation_updates.is_empty() {
            break true;
        }
        let next = match navigation.action {
            SelectionHistoryAction::Return => break false,
            SelectionHistoryAction::Older => index.checked_add(1),
            SelectionHistoryAction::Newer => index.checked_sub(1),
            SelectionHistoryAction::Show => None,
        };
        let Some(next) = next.filter(|&next| next < frozen.history.len()) else {
            break true;
        };
        index = next;
    };

    let _ = dismiss(app);
    let cleared = wait_for_clear(app);
    if broker.was_closed_since(close_generation) {
        return Ok((None, 0));
    }
    cleared?;
    frozen.retained = crate::image_window::retained_bytes(app)?;
    let restored = (|| {
        frozen.verify_live(app)?;
        let (mut info, bytes) = prepare_with_windows(
            frozen.displays,
            &frozen.snapshots,
            frozen.retained,
            false,
            live.windows.clone(),
        )?;
        frozen.verify_live(app)?;
        live.restore_previous_regions(&mut info);
        info.history_available = !frozen.history.is_empty();
        info.history_failed = failed;
        info.set_refresh(
            from,
            SelectionRefresh {
                region: request.region,
                annotation_updates: request.annotation_updates,
            },
            false,
        );
        Ok((
            choose(app, broker, info, bytes, Some(close_generation), || {
                frozen.verify_live(app)
            })?,
            bytes,
        ))
    })();
    match restored {
        Err(_) if broker.was_closed_since(close_generation) => Ok((None, 0)),
        result => result,
    }
}

pub(crate) fn choose_capture(
    app: &AppHandle,
    broker: &Arc<SelectionBroker>,
    mut frozen: FrozenCapture<'_>,
    info: SelectionInfo,
    mut background_bytes: u64,
) -> Result<Option<CaptureChoice>, String> {
    let mut live = LiveSelection {
        desktop: info.desktop,
        previous_regions: info.previous_regions.clone(),
        windows: window_targets(&info),
    };
    let mut choice = choose(app, broker, info, background_bytes, None, || Ok(()))?;
    while let Some(result) = choice {
        let (from, close_generation, transition) = match result {
            SelectionChoice::Confirmed(region) => {
                return Ok(Some(CaptureChoice {
                    region,
                    snapshots: frozen.snapshots,
                    background_bytes,
                    retained: frozen.retained,
                }))
            }
            SelectionChoice::Transition {
                from,
                close_generation,
                action,
            } => (from, close_generation, action),
        };
        let (request, window) = match transition {
            SelectionTransition::History(request) => {
                (choice, background_bytes) = choose_history(
                    app,
                    broker,
                    &mut frozen,
                    &live,
                    from,
                    close_generation,
                    request,
                )?;
                continue;
            }
            SelectionTransition::Refresh { request, window } => (request, window),
        };
        let was_closed = || broker.was_closed_since(close_generation);
        let visibility = platform::SelectionVisibility::observe(&window);
        let dismissed = dismiss(app);
        let cleared = wait_for_clear(app);
        if was_closed() {
            return Ok(None);
        }
        cleared?;
        frozen.retained = crate::image_window::retained_bytes(app)?;

        crate::diagnostics::record("capture.refresh.begin");
        let candidate = dismissed
            .and(visibility)
            .and_then(|visibility| frozen.prepare_refresh(app, visibility, was_closed));
        if was_closed() {
            return Ok(None);
        }
        if let Ok((snapshots, mut info, bytes)) = candidate {
            live.restore_previous_regions(&mut info);
            info.history_available = !frozen.history.is_empty();
            info.set_refresh(from, request.clone(), false);
            let windows = window_targets(&info);
            let mut accepted = false;
            let candidate_choice = choose(app, broker, info, bytes, Some(close_generation), || {
                frozen.verify_live(app)?;
                // The replacement WebView has decoded and shown these exact pixels.
                frozen.snapshots = snapshots;
                live.windows = windows;
                background_bytes = bytes;
                accepted = true;
                crate::diagnostics::record("capture.refresh.ready");
                Ok(())
            });
            match candidate_choice {
                Ok(result) => {
                    choice = result;
                    continue;
                }
                Err(_) if was_closed() => return Ok(None),
                Err(error) if accepted => return Err(error),
                Err(_) => {
                    let cleared = wait_for_clear(app);
                    if was_closed() {
                        return Ok(None);
                    }
                    cleared?;
                    frozen.retained = crate::image_window::retained_bytes(app)?;
                }
            }
        }

        if was_closed() {
            return Ok(None);
        }
        let restored = (|| {
            frozen.verify_live(app)?;
            // A restored frozen image has no matching live window target enumeration.
            let (mut info, bytes) = prepare_with_windows(
                frozen.displays,
                &frozen.snapshots,
                frozen.retained,
                false,
                platform::WindowBounds::default(),
            )?;
            frozen.verify_live(app)?;
            live.restore_previous_regions(&mut info);
            info.history_available = !frozen.history.is_empty();
            info.set_refresh(from, request, true);
            crate::diagnostics::record("capture.refresh.restored");
            background_bytes = bytes;
            choose(app, broker, info, bytes, Some(close_generation), || {
                frozen.verify_live(app)?;
                live.windows = platform::WindowBounds::default();
                Ok(())
            })
        })();
        choice = match restored {
            Err(_) if was_closed() => return Ok(None),
            result => result?,
        };
    }
    Ok(None)
}

fn selection_window(window: &WebviewWindow) -> Result<(), String> {
    if window.label() == "selection" {
        Ok(())
    } else {
        Err("Selection window required".into())
    }
}

#[tauri::command]
pub async fn selection_copy_color(
    window: WebviewWindow,
    session_id: u32,
    rgb: [u8; 3],
    format: ColorTextFormat,
) -> Result<(), String> {
    selection_window(&window)?;
    let app = window.app_handle().clone();
    let broker = window.state::<CaptureState>().selection.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let text = format.format(rgb);
        // Selection completion cannot interleave with a verified clipboard write.
        broker.with_ready_session(session_id, || {
            crate::output::copy_output_text(&app, None, &text)
        })
    })
    .await
    .map_err(|error| error.to_string())?
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SelectionResponse {
    #[serde(flatten)]
    info: SelectionInfo,
    border: crate::settings::SelectionBorder,
    annotation_preferences: pinora_core::annotation_preferences::AnnotationPreferences,
    physical_pixels: bool,
    element_detection: bool,
    picker_lowercase_hex: bool,
    magnifier_preferences: MagnifierPreferences,
    toolbar_alignment: ToolbarAlignment,
}

#[tauri::command]
pub async fn selection_init(
    window: WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<Option<SelectionResponse>, String> {
    selection_window(&window)?;
    crate::diagnostics::record("capture.overlay.init");
    let broker = state.selection.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let border = crate::settings::selection_border(window.app_handle())?;
        let annotation_preferences = crate::settings::annotation_preferences(window.app_handle())?;
        let (picker_lowercase_hex, magnifier_preferences) =
            crate::settings::selection_picker_preferences(window.app_handle())?;
        let toolbar_alignment = crate::settings::toolbar_alignment(window.app_handle())?;
        Ok(broker
            .take_info()
            .map_err(str::to_owned)?
            .map(|info| SelectionResponse {
                element_detection: cfg!(target_os = "windows") && !info.history_replay,
                info,
                border,
                annotation_preferences,
                physical_pixels: cfg!(target_os = "windows"),
                picker_lowercase_hex,
                magnifier_preferences,
                toolbar_alignment,
            }))
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn selection_elements(
    window: WebviewWindow,
    session_id: u32,
    point: Point,
) -> Result<Vec<Rect>, String> {
    selection_window(&window)?;
    let broker = window.state::<CaptureState>().selection.clone();
    let Some(target) = broker
        .element_target(session_id, point)
        .map_err(str::to_owned)?
    else {
        return Ok(Vec::new());
    };
    static NEXT_QUERY: AtomicU64 = AtomicU64::new(1);
    let query = NEXT_QUERY.fetch_add(1, Ordering::Relaxed);
    let started = Instant::now();
    crate::diagnostics::record(&format!(
        "selection.elements.request query={query} session={session_id}"
    ));
    let rectangles =
        tauri::async_runtime::spawn_blocking(move || platform::element_rects(target, point, query))
            .await
            .map_err(|error| error.to_string())?;
    if broker
        .element_target(session_id, point)
        .map_err(str::to_owned)?
        != Some(target)
    {
        return Err("Selection session unavailable".into());
    }
    crate::diagnostics::record(&format!(
        "selection.elements.completed query={query} session={session_id} elapsed_ms={} count={}",
        started.elapsed().as_millis(),
        rectangles.len()
    ));
    Ok(rectangles)
}

#[tauri::command]
pub async fn selection_toolbar_layout(
    window: WebviewWindow,
    session_id: u32,
    area: Rect,
) -> Result<EditorLayout, String> {
    selection_window(&window)?;
    let broker = window.state::<CaptureState>().selection.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let desktop = broker.bounds(session_id).map_err(str::to_owned)?;
        if !desktop.contains_rect(area) {
            return Err("Selection must be nonempty and inside the desktop bounds".into());
        }
        let layout = crate::image_window::region_editor_layout(window.app_handle(), area)?;
        broker.bounds(session_id).map_err(str::to_owned)?;
        Ok(layout)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[cfg(target_os = "windows")]
fn window_client_bounds(
    window: &WebviewWindow,
) -> Result<(tauri::PhysicalPosition<i32>, tauri::PhysicalSize<u32>), String> {
    let (sender, receiver) = sync_channel(1);
    let target = window.clone();
    let dispatched = Instant::now();
    window
        .run_on_main_thread(move || {
            let started = Instant::now();
            // One event-loop turn preserves client geometry without two worker round trips.
            let result = target
                .inner_position()
                .and_then(|position| target.inner_size().map(|size| (position, size)))
                .map_err(|error| error.to_string());
            let _ = sender.send((result, started - dispatched, started.elapsed()));
        })
        .map_err(|error| error.to_string())?;
    let (result, dispatch, query) = receiver
        .recv_timeout(Duration::from_secs(2))
        .map_err(|_| "Selection window bounds query timed out; retry".to_string())?;
    crate::diagnostics::record(&format!(
        "capture.overlay.bounds.query dispatch_us={} query_us={}",
        dispatch.as_micros(),
        query.as_micros()
    ));
    result
}

pub(crate) fn verify_window_bounds(window: &WebviewWindow, expected: Rect) -> Result<(), String> {
    let timing = selection_poll::wait_for_window_bounds(Duration::from_secs(2), || {
        #[cfg(target_os = "windows")]
        let (position, size) = window_client_bounds(window)?;
        #[cfg(not(target_os = "windows"))]
        let (position, size) = (
            window.outer_position().map_err(|error| error.to_string())?,
            window.inner_size().map_err(|error| error.to_string())?,
        );
        #[cfg(target_os = "macos")]
        let scale = window.scale_factor().map_err(|error| error.to_string())?;
        #[cfg(not(target_os = "macos"))]
        let scale = 1.0_f64;
        Ok(matches_window_bounds(
            expected,
            [position.x, position.y],
            [size.width, size.height],
            scale,
        ))
    })?;
    crate::diagnostics::record(&format!(
        "capture.overlay.bounds.checked attempts={} elapsed_us={} roundtrip_us={} retry_wait_us={}",
        timing.attempts,
        timing.elapsed.as_micros(),
        timing.query.as_micros(),
        timing.retry_wait.as_micros()
    ));
    Ok(())
}

#[cfg(target_os = "windows")]
fn show_selection_window(
    window: &WebviewWindow,
    broker: &Arc<SelectionBroker>,
    session_id: u32,
) -> Result<(), String> {
    let timing = selection_poll::wait_for_window_bounds(Duration::from_secs(2), || {
        let (sender, receiver) = sync_channel(1);
        let target = window.clone();
        let selection = broker.clone();
        let dispatched = Instant::now();
        window
            .run_on_main_thread(move || {
                crate::diagnostics::record(&format!(
                    "capture.overlay.prepare.dispatch dispatch_us={}",
                    dispatched.elapsed().as_micros()
                ));
                let result = (|| -> Result<bool, String> {
                    let matches = |expected: Rect| -> Result<bool, String> {
                        let (position, size) = window_client_bounds(&target)?;
                        Ok(matches_window_bounds(
                            expected,
                            [position.x, position.y],
                            [size.width, size.height],
                            1.0,
                        ))
                    };
                    if !matches(selection.bounds(session_id)?)? {
                        return Ok(false);
                    }
                    if crate::lifecycle::is_quitting(target.app_handle()) {
                        return Err("The application is exiting".into());
                    }
                    crate::diagnostics::record("capture.overlay.bounds.ready");
                    crate::diagnostics::record("capture.overlay.show.begin");
                    target.show().map_err(|error| error.to_string())?;
                    crate::diagnostics::record("capture.overlay.show.end");
                    target.set_focus().map_err(|error| error.to_string())?;
                    crate::diagnostics::record("capture.overlay.focus.requested");
                    let confirmed = matches(selection.bounds(session_id)?)?;
                    if confirmed {
                        crate::diagnostics::record("capture.overlay.bounds.confirmed");
                    }
                    Ok(confirmed)
                })();
                let _ = sender.send(result);
            })
            .map_err(|error| error.to_string())?;
        receiver
            .recv_timeout(Duration::from_secs(2))
            .map_err(|_| "Selection window show timed out; retry".to_string())?
    })?;
    crate::diagnostics::record(&format!(
        "capture.overlay.prepare.checked attempts={} elapsed_us={} roundtrip_us={} retry_wait_us={}",
        timing.attempts,
        timing.elapsed.as_micros(),
        timing.query.as_micros(),
        timing.retry_wait.as_micros()
    ));
    Ok(())
}

#[tauri::command]
pub async fn selection_ready(
    window: WebviewWindow,
    session_id: u32,
    decode_ms: Option<u32>,
    viewport_ms: Option<u32>,
    state: State<'_, CaptureState>,
) -> Result<(), String> {
    selection_window(&window)?;
    let broker = state.selection.clone();
    tauri::async_runtime::spawn_blocking(move || {
        broker.begin_show(session_id).map_err(str::to_owned)?;
        let result = (|| -> Result<(), String> {
            #[cfg(not(target_os = "windows"))]
            let bounds = broker.bounds(session_id)?;
            crate::diagnostics::record("capture.overlay.loaded");
            if let (Some(decode_ms), Some(viewport_ms)) = (decode_ms, viewport_ms) {
                crate::diagnostics::record(&format!(
                    "capture.overlay.decoded decode_ms={decode_ms} viewport_ms={viewport_ms}"
                ));
            }
            #[cfg(target_os = "windows")]
            show_selection_window(&window, &broker, session_id)?;
            #[cfg(not(target_os = "windows"))]
            {
                verify_window_bounds(&window, bounds)?;
                if crate::lifecycle::is_quitting(window.app_handle()) {
                    return Err("The application is exiting".into());
                }
                crate::diagnostics::record("capture.overlay.bounds.ready");
                crate::diagnostics::record("capture.overlay.show.begin");
                window.show().map_err(|error| error.to_string())?;
                crate::diagnostics::record("capture.overlay.show.end");
                window.set_focus().map_err(|error| error.to_string())?;
                crate::diagnostics::record("capture.overlay.focus.requested");
                verify_window_bounds(&window, broker.bounds(session_id)?)?;
                crate::diagnostics::record("capture.overlay.bounds.confirmed");
            }
            let focus_started = Instant::now();
            let deadline = focus_started + Duration::from_secs(2);
            let mut attempts = 0;
            let mut query_time = Duration::ZERO;
            let mut retry_wait = Duration::ZERO;
            loop {
                attempts += 1;
                let query_started = Instant::now();
                let focused = window.is_focused().map_err(|error| error.to_string())?;
                query_time += query_started.elapsed();
                if focused {
                    break;
                }
                if Instant::now() >= deadline {
                    return Err("Could not focus the selection window; retry".into());
                }
                let waiting = Instant::now();
                std::thread::sleep(Duration::from_millis(16));
                retry_wait += waiting.elapsed();
            }
            crate::diagnostics::record(&format!(
                "capture.overlay.focus.checked attempts={attempts} elapsed_us={} roundtrip_us={} retry_wait_us={}",
                focus_started.elapsed().as_micros(),
                query_time.as_micros(),
                retry_wait.as_micros()
            ));
            crate::diagnostics::record("capture.overlay.focus.ready");
            if crate::lifecycle::is_quitting(window.app_handle()) {
                return Err("The application is exiting".into());
            }
            broker.ready(session_id)?;
            crate::diagnostics::record("capture.overlay.shown");
            if !window.is_focused().map_err(|error| error.to_string())? {
                broker.cancel_if_ready(Some(session_id));
            }
            Ok(())
        })();
        if let Err(error) = &result {
            let _ = broker.finish(session_id, None, Some(error.clone()));
        }
        result
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub fn selection_finish(
    window: WebviewWindow,
    session_id: u32,
    selection: Option<Selection>,
    failed: bool,
    refresh: Option<SelectionRefresh>,
    history: Option<SelectionHistory>,
    state: State<'_, CaptureState>,
) -> Result<(), String> {
    selection_window(&window)?;
    if let Some(updates) = refresh
        .as_ref()
        .map(|request| &request.annotation_updates)
        .or_else(|| history.as_ref().map(|request| &request.annotation_updates))
    {
        if selection.is_some() || failed || (refresh.is_some() && history.is_some()) {
            return Err("A selection transition must be requested on its own".into());
        }
        if updates.len() > crate::settings::MAX_ANNOTATION_UPDATES {
            return Err("Invalid annotation preference updates".into());
        }
        let mut preferences = AnnotationPreferences::default();
        for update in updates {
            preferences.apply(update.clone());
            preferences.validate()?;
        }
        if crate::lifecycle::is_quitting(window.app_handle())
            || !window.is_focused().map_err(|error| error.to_string())?
        {
            return Err("Selection window is not active".into());
        }
    }
    if let Some(request) = refresh {
        return state
            .selection
            .refresh(session_id, request)
            .map_err(str::to_owned);
    }
    if let Some(request) = history {
        return state
            .selection
            .history(session_id, request)
            .map_err(str::to_owned);
    }
    if selection.as_ref().is_some_and(|selection| {
        selection.annotation_updates.len() > crate::settings::MAX_ANNOTATION_UPDATES
    }) {
        return Err("Invalid annotation preference updates".into());
    }
    state
        .selection
        .finish(
            session_id,
            selection,
            failed.then(|| "Could not display the frozen desktop; retry".to_owned()),
        )
        .map_err(str::to_owned)
}

#[cfg(test)]
mod history_tests {
    use super::*;

    #[test]
    fn replay_requires_both_the_original_preview_allocation_and_revision() {
        let image = || {
            Arc::new(CapturedImage {
                source: pinora_core::capture::CaptureSource::Region,
                width: 1,
                height: 1,
                png: vec![1, 2, 3],
            })
        };
        let original = image();
        let replay = CaptureHistory::Current {
            bounds: Rect {
                x: -1,
                y: 0,
                width: 1,
                height: 1,
            },
            revision: 4,
            image: original.clone(),
        };
        assert!(replay.matches(4, Some(&original)));
        assert!(!replay.matches(5, Some(&original)));
        assert!(!replay.matches(4, Some(&image())));
        assert!(!replay.matches(4, None));
    }
}
