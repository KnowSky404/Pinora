mod frame;
mod hidden;

use std::{
    sync::{
        atomic::{AtomicBool, AtomicU64, AtomicU8, Ordering},
        Arc, Mutex,
    },
    thread,
    time::{Duration, Instant},
};

use pinora_core::{
    capture::Display,
    scroll_capture::{ScrollFrame, ScrollStitcher},
    selection::Rect,
};
use serde::Serialize;
use tauri::{AppHandle, Manager, WebviewUrl, WebviewWindow, WebviewWindowBuilder, WindowEvent};

use crate::{image_window, lifecycle, platform, selection};
use frame::LiveRegion;
use hidden::HiddenShortcuts;

const WAIT: Duration = Duration::from_millis(50);
const SAMPLE_INTERVAL: Duration = Duration::from_millis(160);
const STILL_HINT_DELAY: Duration = Duration::from_millis(750);
const CAPTURE_TIME: Duration = Duration::from_secs(120);
const DECISION_TIME: Duration = Duration::from_secs(60);
// The stitcher can replace a 64 MB buffer and build temporary row indexes.
const STITCH_WORK_BYTES: u64 = 66_000_000;
const FINISH: u8 = 1;
const CANCEL: u8 = 2;
const RESUME: u8 = 1;
const REVIEW: u8 = 2;
static NEXT: AtomicU64 = AtomicU64::new(0);

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
enum Phase {
    Starting,
    Capturing,
    WaitingForScroll,
    Unmatched,
    Limit,
    Stopped,
}

#[derive(Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct ScrollStatus {
    state: Phase,
    width: u32,
    height: u32,
    frame_count: u32,
    message: Option<String>,
    paused: bool,
    shortcuts: Option<[&'static str; 2]>,
}

struct Session {
    label: String,
    ready: AtomicBool,
    choice: AtomicU8,
    control_request: AtomicU8,
    paused: AtomicBool,
    recheck_bounds: AtomicBool,
    status: Mutex<ScrollStatus>,
}

impl ScrollStatus {
    fn update(&mut self, phase: Phase, image: Option<&ScrollStitcher>, message: Option<String>) {
        let count = image.map_or(0, ScrollStitcher::frame_count);
        if self.state != phase || self.frame_count != count {
            crate::diagnostics::record(&format!(
                "scroll_capture.progress state={phase:?} frames={count}"
            ));
        }
        self.state = phase;
        self.width = image.map_or(0, ScrollStitcher::width);
        self.height = image.map_or(0, ScrollStitcher::height);
        self.frame_count = count;
        self.message = message;
    }
}

impl Session {
    fn choose(&self, value: u8) {
        let _ = self
            .choice
            .compare_exchange(0, value, Ordering::AcqRel, Ordering::Acquire);
    }
}

#[derive(Default)]
pub(crate) struct ScrollControl(Mutex<Option<Arc<Session>>>);

impl ScrollControl {
    fn require(&self, window: &WebviewWindow) -> Result<Arc<Session>, String> {
        self.0
            .lock()
            .map_err(|_| "滚动截图状态不可用。")?
            .as_ref()
            .filter(|session| session.label == window.label())
            .cloned()
            .ok_or_else(|| "滚动截图会话已结束。".into())
    }
}

#[tauri::command]
pub(crate) fn scroll_capture_status(window: WebviewWindow) -> Result<ScrollStatus, String> {
    let session = window.state::<ScrollControl>().require(&window)?;
    let mut status = session
        .status
        .lock()
        .map_err(|_| "滚动截图状态不可用。")?
        .clone();
    status.paused = session.paused.load(Ordering::Acquire);
    session.ready.store(true, Ordering::Release);
    Ok(status)
}

#[tauri::command]
pub(crate) fn scroll_capture_finish(
    window: WebviewWindow,
    cancel: bool,
    use_first_frame: Option<bool>,
) -> Result<(), String> {
    let session = window.state::<ScrollControl>().require(&window)?;
    if !cancel {
        let status = session.status.lock().map_err(|_| "滚动截图状态不可用。")?;
        if use_first_frame == Some(true) {
            if status.frame_count != 1 {
                return Err("采集结果已更新，请检查当前进度。".into());
            }
        } else if status.frame_count < 2 {
            return Err("尚未拼接到新的内容。".into());
        }
        // Validate the requested output and claim the decision under the same lock.
        session.choose(FINISH);
    } else {
        session.choose(CANCEL);
    }
    Ok(())
}

#[tauri::command]
pub(crate) fn scroll_capture_resume(window: WebviewWindow) -> Result<(), String> {
    let session = window.state::<ScrollControl>().require(&window)?;
    let status = session.status.lock().map_err(|_| "滚动截图状态不可用。")?;
    if status.shortcuts.is_none()
        || !session.paused.load(Ordering::Acquire)
        || matches!(status.state, Phase::Limit | Phase::Stopped)
        || session.choice.load(Ordering::Acquire) != 0
    {
        return Err("当前无法继续采集。".into());
    }
    session.control_request.store(RESUME, Ordering::Release);
    Ok(())
}

struct ControlWindow<'a> {
    app: &'a AppHandle,
    session: Arc<Session>,
    window: Option<WebviewWindow>,
    shortcuts: Option<HiddenShortcuts<'a>>,
}

impl Drop for ControlWindow<'_> {
    fn drop(&mut self) {
        if let Some(window) = &self.window {
            let _ = window.hide();
            let _ = window.destroy();
        }
        if let Ok(mut active) = self.app.state::<ScrollControl>().0.lock() {
            if active
                .as_ref()
                .is_some_and(|session| Arc::ptr_eq(session, &self.session))
            {
                *active = None;
            }
        }
    }
}

fn new_control(app: &AppHandle, overlaps_capture: bool) -> Result<ControlWindow<'_>, String> {
    let id = NEXT
        .fetch_update(Ordering::AcqRel, Ordering::Acquire, |id| id.checked_add(1))
        .map_err(|_| "滚动截图会话序号已耗尽，请重新启动 Pinora。")?;
    let session = Arc::new(Session {
        label: format!("scroll-capture-{id}"),
        ready: AtomicBool::new(false),
        choice: AtomicU8::new(0),
        control_request: AtomicU8::new(0),
        paused: AtomicBool::new(overlaps_capture),
        recheck_bounds: AtomicBool::new(false),
        status: Mutex::new(ScrollStatus {
            state: Phase::Starting,
            width: 0,
            height: 0,
            frame_count: 0,
            message: None,
            paused: overlaps_capture,
            shortcuts: None,
        }),
    });
    let managed = app.state::<ScrollControl>();
    let mut active = managed.0.lock().map_err(|_| "滚动截图状态不可用。")?;
    if active.is_some() {
        return Err("另一个滚动截图仍在进行。".into());
    }
    *active = Some(session.clone());
    Ok(ControlWindow {
        app,
        session,
        window: None,
        shortcuts: None,
    })
}

fn place_control(window: &WebviewWindow, bounds: Rect) -> Result<(), String> {
    if cfg!(target_os = "windows") {
        let x = i32::try_from(bounds.x).map_err(|_| "控制窗坐标无效。")?;
        let y = i32::try_from(bounds.y).map_err(|_| "控制窗坐标无效。")?;
        image_window::place_physical_window(window, [x, y], [bounds.width, bounds.height])?;
    } else {
        window
            .set_position(tauri::LogicalPosition::new(
                bounds.x as f64,
                bounds.y as f64,
            ))
            .and_then(|()| {
                window.set_size(tauri::LogicalSize::new(
                    f64::from(bounds.width),
                    f64::from(bounds.height),
                ))
            })
            .map_err(|error| error.to_string())?;
    }
    Ok(())
}

impl ControlWindow<'_> {
    fn arm_shortcuts(&mut self) -> Result<(), String> {
        let review = self.session.clone();
        let cancel = self.session.clone();
        let shortcuts = HiddenShortcuts::register(
            self.app,
            move || {
                if !review.paused.load(Ordering::Acquire) {
                    review.control_request.store(REVIEW, Ordering::Release);
                }
            },
            move || cancel.choose(CANCEL),
        )?;
        self.session
            .status
            .lock()
            .map_err(|_| "滚动截图状态不可用。")?
            .shortcuts = Some(shortcuts.labels());
        self.shortcuts = Some(shortcuts);
        Ok(())
    }

    fn show(&mut self, bounds: Rect) -> Result<bool, String> {
        let window = WebviewWindowBuilder::new(
            self.app,
            &self.session.label,
            WebviewUrl::App("index.html".into()),
        )
        .title("滚动截图")
        .decorations(false)
        .shadow(false)
        .resizable(false)
        .skip_taskbar(true)
        .always_on_top(true)
        .visible_on_all_workspaces(true)
        .focused(false)
        .focusable(false)
        .visible(false)
        .zoom_hotkeys_enabled(false)
        .build()
        .map_err(|error| error.to_string())?;
        self.window = Some(window.clone());
        let session = self.session.clone();
        window.on_window_event(move |event| match event {
            WindowEvent::CloseRequested { api, .. } => {
                api.prevent_close();
                session.choose(CANCEL);
            }
            WindowEvent::Destroyed => session.choose(CANCEL),
            WindowEvent::Moved(_)
            | WindowEvent::Resized(_)
            | WindowEvent::ScaleFactorChanged { .. } => {
                session.recheck_bounds.store(true, Ordering::Release);
            }
            _ => {}
        });
        place_control(&window, bounds)?;
        platform::disable_window_animations(&window)?;
        let ready_deadline = Instant::now() + Duration::from_secs(12);
        while !self.session.ready.load(Ordering::Acquire) {
            if lifecycle::is_quitting(self.app)
                || self.session.choice.load(Ordering::Acquire) == CANCEL
            {
                return Ok(false);
            }
            if Instant::now() >= ready_deadline {
                return Err("滚动截图控制窗未加载，请重试。".into());
            }
            thread::sleep(WAIT);
        }
        // Show without activating; allow keyboard focus when the user clicks the controls.
        window
            .show()
            .and_then(|()| window.set_focusable(true))
            .map_err(|error| error.to_string())?;
        selection::verify_window_bounds(&window, bounds)?;
        if self.session.paused.load(Ordering::Acquire) {
            let _ = window.set_focus();
        }
        Ok(true)
    }

    fn show_for_review(&self, window: &WebviewWindow, bounds: Rect) -> Result<(), String> {
        self.session.paused.store(true, Ordering::Release);
        window.show().map_err(|error| error.to_string())?;
        selection::verify_window_bounds(window, bounds)?;
        let _ = window.set_focus();
        Ok(())
    }
}

fn hide_for_sampling(window: &WebviewWindow, live: &LiveRegion<'_>) -> Result<(), String> {
    window.hide().map_err(|error| error.to_string())?;
    let deadline = Instant::now() + Duration::from_secs(2);
    #[cfg(target_os = "windows")]
    platform::wait_for_hidden_window(deadline)?;
    loop {
        if !window.is_visible().map_err(|error| error.to_string())? {
            match live.verify() {
                Ok(()) => return Ok(()),
                Err(error) if Instant::now() >= deadline => return Err(error),
                Err(_) => {}
            }
        } else if Instant::now() >= deadline {
            return Err("控制窗尚未隐藏，无法安全采集。".into());
        }
        thread::sleep(WAIT);
    }
}

pub(crate) fn run(
    app: &AppHandle,
    area: Rect,
    displays: &[Display],
    session_token: u64,
) -> Result<Option<ScrollStitcher>, String> {
    let placement = image_window::scroll_capture_controls(app, area)?;
    let bounds = placement.bounds;
    let overlaps_capture = placement.overlaps_capture;
    selection::dismiss(app)?;
    selection::wait_for_clear(app)?;
    #[cfg(target_os = "windows")]
    platform::wait_for_hidden_window(Instant::now() + Duration::from_secs(2))?;
    let reveal_deadline = Instant::now() + Duration::from_secs(1);
    let live = loop {
        if lifecycle::is_quitting(app) {
            return Ok(None);
        }
        match LiveRegion::new(area, displays, session_token) {
            Ok(live) => break live,
            // The macOS window list can still contain the outgoing overlay while it
            // settles. Wait for the selected area, since unrelated Pinora windows
            // can remain visible elsewhere on the desktop.
            Err(_) if cfg!(target_os = "macos") && Instant::now() < reveal_deadline => {
                thread::sleep(WAIT);
            }
            Err(error) => return Err(error),
        }
    };
    let mut control = new_control(app, overlaps_capture)?;
    if overlaps_capture {
        control.arm_shortcuts()?;
    }
    if !control.show(bounds)? {
        return Ok(None);
    }
    let session = &control.session;
    let window = control.window.as_ref().ok_or("滚动截图控制窗不可用。")?;
    let prepared = Instant::now();
    let mut started = (!overlaps_capture).then_some(prepared);
    let mut next_sample = prepared;
    let mut last_progress = prepared;
    let mut decision_deadline = None;
    let mut stitched: Option<ScrollStitcher> = None;
    let mut viewport = None;
    loop {
        if lifecycle::is_quitting(app) {
            return Ok(None);
        }
        match session.choice.load(Ordering::Acquire) {
            CANCEL => return Ok(None),
            FINISH => return Ok(stitched),
            _ => {}
        }
        let now = Instant::now();
        if let Some(deadline) = decision_deadline {
            if now >= deadline {
                return Ok(None);
            }
            thread::sleep(WAIT);
            continue;
        }
        let paused = session.paused.load(Ordering::Acquire);
        let request = session.control_request.swap(0, Ordering::AcqRel);
        let outcome = if started.is_none() && now >= prepared + DECISION_TIME {
            return Ok(None);
        } else if started.is_some_and(|start| now >= start + CAPTURE_TIME) {
            Some((Phase::Limit, Some("采集已到时限，请检查结果。".into())))
        } else if request == RESUME && paused {
            match hide_for_sampling(window, &live) {
                Ok(()) => {
                    session.paused.store(false, Ordering::Release);
                    let resumed = Instant::now();
                    started.get_or_insert(resumed);
                    next_sample = resumed;
                    continue;
                }
                Err(error) => Some((Phase::Stopped, Some(error))),
            }
        } else if request == REVIEW && !paused {
            control.show_for_review(window, bounds)?;
            continue;
        } else if !paused && now >= next_sample {
            let retained = image_window::retained_bytes(app)?
                .saturating_add(stitched.as_ref().map_or(0, ScrollStitcher::retained_bytes))
                .saturating_add(STITCH_WORK_BYTES);
            let sample = (|| {
                if overlaps_capture && window.is_visible().map_err(|error| error.to_string())? {
                    return Err("控制窗尚未隐藏，无法安全采集。".into());
                }
                if session.recheck_bounds.swap(false, Ordering::AcqRel) {
                    selection::verify_window_bounds(window, bounds)?;
                }
                live.sample(retained)
            })();
            next_sample = (now + SAMPLE_INTERVAL).max(Instant::now() + WAIT);
            // A first-frame decision and a successful append cannot race past each other.
            let mut status = session.status.lock().map_err(|_| "滚动截图状态不可用。")?;
            if session.choice.load(Ordering::Acquire) != 0 || lifecycle::is_quitting(app) {
                continue;
            }
            let (phase, message) = match sample {
                Err(error) => (Phase::Stopped, Some(error)),
                Ok((width, height, _)) if viewport.is_some_and(|size| size != (width, height)) => {
                    (Phase::Stopped, Some("选区像素尺寸已变化。".into()))
                }
                Ok((width, height, rgba)) => {
                    viewport = Some((width, height));
                    match accept_frame(&mut stitched, width, height, rgba) {
                        Ok(ScrollFrame::Appended) => {
                            last_progress = Instant::now();
                            let phase = if status.frame_count == 0 {
                                Phase::WaitingForScroll
                            } else {
                                Phase::Capturing
                            };
                            (phase, None)
                        }
                        Ok(ScrollFrame::Unchanged) => {
                            let phase = if status.state == Phase::Capturing
                                && last_progress.elapsed() < STILL_HINT_DELAY
                            {
                                Phase::Capturing
                            } else {
                                Phase::WaitingForScroll
                            };
                            (phase, None)
                        }
                        Ok(ScrollFrame::Unmatched) => (Phase::Unmatched, None),
                        Ok(ScrollFrame::Limit) => (Phase::Limit, None),
                        Err(error) => (Phase::Stopped, Some(error.into())),
                    }
                }
            };
            if matches!(phase, Phase::Stopped | Phase::Limit) {
                Some((phase, message))
            } else {
                status.update(phase, stitched.as_ref(), message);
                None
            }
        } else {
            None
        };
        if let Some((phase, message)) = outcome {
            session
                .status
                .lock()
                .map_err(|_| "滚动截图状态不可用。")?
                .update(phase, stitched.as_ref(), message);
            if overlaps_capture {
                control.show_for_review(window, bounds)?;
            }
            decision_deadline = Some(Instant::now() + DECISION_TIME);
        }
        thread::sleep(WAIT);
    }
}

fn accept_frame(
    stitched: &mut Option<ScrollStitcher>,
    width: u32,
    height: u32,
    rgba: Vec<u8>,
) -> Result<ScrollFrame, &'static str> {
    match stitched {
        Some(image) => image.append(rgba),
        None => ScrollStitcher::new(width, height, rgba).map(|image| {
            *stitched = Some(image);
            ScrollFrame::Appended
        }),
    }
}
