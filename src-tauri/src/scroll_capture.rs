mod frame;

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

const WAIT: Duration = Duration::from_millis(50);
const SAMPLE_INTERVAL: Duration = Duration::from_millis(400);
const FIRST_FRAME_TIME: Duration = Duration::from_secs(12);
const CAPTURE_TIME: Duration = Duration::from_secs(120);
const DECISION_TIME: Duration = Duration::from_secs(60);
// The stitcher can replace a 64 MB buffer and build temporary row indexes.
const STITCH_WORK_BYTES: u64 = 66_000_000;
const FINISH: u8 = 1;
const CANCEL: u8 = 2;
static NEXT: AtomicU64 = AtomicU64::new(0);

#[derive(Clone, Copy, Serialize)]
#[serde(rename_all = "camelCase")]
enum Phase {
    Starting,
    Capturing,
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
}

struct Session {
    label: String,
    ready: AtomicBool,
    choice: AtomicU8,
    recheck_bounds: AtomicBool,
    status: Mutex<ScrollStatus>,
}

impl Session {
    fn update(
        &self,
        phase: Phase,
        image: Option<&ScrollStitcher>,
        message: Option<String>,
    ) -> Result<(), String> {
        *self.status.lock().map_err(|_| "滚动截图状态不可用。")? = ScrollStatus {
            state: phase,
            width: image.map_or(0, ScrollStitcher::width),
            height: image.map_or(0, ScrollStitcher::height),
            frame_count: image.map_or(0, ScrollStitcher::frame_count),
            message,
        };
        Ok(())
    }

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
    let status = session
        .status
        .lock()
        .map_err(|_| "滚动截图状态不可用。")?
        .clone();
    session.ready.store(true, Ordering::Release);
    Ok(status)
}

#[tauri::command]
pub(crate) fn scroll_capture_finish(window: WebviewWindow, cancel: bool) -> Result<(), String> {
    let session = window.state::<ScrollControl>().require(&window)?;
    if !cancel
        && session
            .status
            .lock()
            .map_err(|_| "滚动截图状态不可用。")?
            .frame_count
            == 0
    {
        return Err("尚未采集到画面。".into());
    }
    session.choose(if cancel { CANCEL } else { FINISH });
    Ok(())
}

struct ControlWindow<'a> {
    app: &'a AppHandle,
    session: Arc<Session>,
    window: Option<WebviewWindow>,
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

fn new_control(app: &AppHandle) -> Result<ControlWindow<'_>, String> {
    let id = NEXT
        .fetch_update(Ordering::AcqRel, Ordering::Acquire, |id| id.checked_add(1))
        .map_err(|_| "滚动截图会话序号已耗尽，请重新启动 Pinora。")?;
    let session = Arc::new(Session {
        label: format!("scroll-capture-{id}"),
        ready: AtomicBool::new(false),
        choice: AtomicU8::new(0),
        recheck_bounds: AtomicBool::new(false),
        status: Mutex::new(ScrollStatus {
            state: Phase::Starting,
            width: 0,
            height: 0,
            frame_count: 0,
            message: None,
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
        Ok(true)
    }
}

pub(crate) fn run(
    app: &AppHandle,
    area: Rect,
    displays: &[Display],
    session_token: u64,
) -> Result<Option<ScrollStitcher>, String> {
    let bounds = image_window::scroll_capture_controls(app, area)?;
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
    let mut control = new_control(app)?;
    if !control.show(bounds)? {
        return Ok(None);
    }
    let session = &control.session;
    let window = control.window.as_ref().ok_or("滚动截图控制窗不可用。")?;
    let started = Instant::now();
    let capture_deadline = started + CAPTURE_TIME;
    let mut next_sample = started;
    let mut decision_deadline = None;
    let mut pending: Option<(u32, u32, Vec<u8>)> = None;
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
        } else if stitched.is_none() && now >= started + FIRST_FRAME_TIME {
            pending = None;
            session.update(
                Phase::Stopped,
                None,
                Some("未采集到稳定画面，请取消并重新框选后重试。".into()),
            )?;
            decision_deadline = Some(now + DECISION_TIME);
        } else if now >= capture_deadline {
            pending = None;
            session.update(
                Phase::Limit,
                stitched.as_ref(),
                Some("采集已到时限，请完成或取消。".into()),
            )?;
            decision_deadline = Some(now + DECISION_TIME);
        } else if now >= next_sample {
            next_sample = now + SAMPLE_INTERVAL;
            let retained = image_window::retained_bytes(app)?
                .saturating_add(stitched.as_ref().map_or(0, ScrollStitcher::retained_bytes))
                .saturating_add(
                    pending
                        .as_ref()
                        .map_or(0, |frame| frame.2.capacity() as u64),
                )
                .saturating_add(STITCH_WORK_BYTES);
            let sample = (|| {
                if session.recheck_bounds.swap(false, Ordering::AcqRel) {
                    selection::verify_window_bounds(window, bounds)?;
                }
                live.sample(retained)
            })();
            if session.choice.load(Ordering::Acquire) != 0 || lifecycle::is_quitting(app) {
                continue;
            }
            let (phase, message) = match sample {
                Err(error) => (Phase::Stopped, Some(error)),
                Ok((width, height, _)) if viewport.is_some_and(|size| size != (width, height)) => {
                    (Phase::Stopped, Some("选区像素尺寸已变化。".into()))
                }
                Ok(frame) if pending.as_ref() != Some(&frame) => {
                    pending = Some(frame);
                    continue;
                }
                Ok((width, height, rgba)) => {
                    pending = None;
                    viewport = Some((width, height));
                    accept_frame(&mut stitched, width, height, rgba)
                }
            };
            session.update(phase, stitched.as_ref(), message)?;
            if matches!(phase, Phase::Stopped | Phase::Limit) {
                pending = None;
                decision_deadline = Some(Instant::now() + DECISION_TIME);
            }
        }
        thread::sleep(WAIT);
    }
}

fn accept_frame(
    stitched: &mut Option<ScrollStitcher>,
    width: u32,
    height: u32,
    rgba: Vec<u8>,
) -> (Phase, Option<String>) {
    let result = match stitched {
        Some(image) => image.append(rgba),
        None => ScrollStitcher::new(width, height, rgba).map(|image| {
            *stitched = Some(image);
            ScrollFrame::Appended
        }),
    };
    match result {
        Ok(ScrollFrame::Appended | ScrollFrame::Unchanged) => (Phase::Capturing, None),
        Ok(ScrollFrame::Unmatched) => (Phase::Unmatched, None),
        Ok(ScrollFrame::Limit) => (Phase::Limit, None),
        Err(error) => (Phase::Stopped, Some(error.into())),
    }
}
