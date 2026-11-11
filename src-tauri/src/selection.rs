use std::{
    sync::atomic::Ordering,
    sync::{
        mpsc::{sync_channel, RecvTimeoutError},
        Arc,
    },
    time::Duration,
};

use base64::{engine::general_purpose::STANDARD, Engine};
use pinora_core::{
    capture::{preview_memory, Display, Snapshot},
    composition::{desktop_bounds, MAX_SESSION_BYTES},
    output::encode_preview_png,
    selection::{
        matches_window_bounds, Background, Point, Rect, Selection, SelectionBroker, SelectionEvent,
        SelectionInfo,
    },
};
use serde::Serialize;
use tauri::{
    AppHandle, Manager, State, WebviewUrl, WebviewWindow, WebviewWindowBuilder, WindowEvent,
};

use crate::{platform, CaptureState};

pub fn prepare(
    displays: &[Display],
    snapshots: &[Snapshot],
    retained: u64,
) -> Result<(SelectionInfo, u64), String> {
    if displays.is_empty() || displays.len() != snapshots.len() {
        return Err("Snapshot count does not match its layout".into());
    }
    let bounds = desktop_bounds(displays)?;
    let width = u32::try_from(bounds[2] - bounds[0]).map_err(|_| "Desktop is too wide")?;
    let height = u32::try_from(bounds[3] - bounds[1]).map_err(|_| "Desktop is too tall")?;
    let frame_bytes = snapshots
        .iter()
        .try_fold(0_u64, |total, snapshot| {
            total.checked_add(snapshot.rgba.capacity() as u64)
        })
        .ok_or("Capture memory budget exceeded")?;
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
        // All backgrounds are serialized together, so reserve six base64 copies per image.
        let base64_bytes = (png.len() as u64)
            .checked_add(2)
            .and_then(|bytes| (bytes / 3).checked_mul(4))
            .ok_or("Capture memory budget exceeded")?;
        let image_memory =
            preview_memory(snapshot.width, snapshot.height, png.len(), png.capacity())?
                .checked_add(
                    base64_bytes
                        .checked_mul(2)
                        .ok_or("Capture memory budget exceeded")?,
                )
                .ok_or("Capture memory budget exceeded")?;
        reserved = reserved
            .checked_add(image_memory)
            .filter(|bytes| *bytes <= MAX_SESSION_BYTES)
            .ok_or("Capture memory budget exceeded")?;
        backgrounds.push(Background {
            bounds: Rect {
                x: i64::from(display.x),
                y: i64::from(display.y),
                width: display.width,
                height: display.height,
            },
            png_base64: STANDARD.encode(&png),
        });
    }
    let [x, y] = platform::cursor_position()?;
    Ok((
        SelectionInfo {
            session_id: 0,
            desktop: Rect {
                x: bounds[0],
                y: bounds[1],
                width,
                height,
            },
            displays: backgrounds,
            initial_cursor: Point { x, y },
        },
        reserved - retained - frame_bytes,
    ))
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

pub fn dismiss(app: &AppHandle) -> Result<(), String> {
    if let Some(window) = app.get_webview_window("selection") {
        window.hide().map_err(|error| error.to_string())?;
        window.destroy().map_err(|error| error.to_string())?;
    }
    app.state::<CaptureState>()
        .selection_bytes
        .store(0, Ordering::Release);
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

pub fn choose(
    app: &AppHandle,
    broker: &Arc<SelectionBroker>,
    info: SelectionInfo,
    background_bytes: u64,
) -> Result<Option<ChosenRegion>, String> {
    dismiss(app)?;
    let x = i32::try_from(info.desktop.x).map_err(|_| "Invalid desktop origin")?;
    let y = i32::try_from(info.desktop.y).map_err(|_| "Invalid desktop origin")?;
    let width = info.desktop.width;
    let height = info.desktop.height;
    let (id, receiver) = broker.start(info)?;
    let mut cleanup = Cleanup {
        app,
        broker,
        id,
        keep_window: false,
    };
    app.state::<CaptureState>()
        .selection_bytes
        .store(background_bytes, Ordering::Release);
    let (window_sender, window_receiver) = sync_channel(1);
    let app_handle = app.clone();
    let event_broker = broker.clone();
    // WebView2 window creation must not block the Windows event-loop thread.
    std::thread::spawn(move || {
        let create = || -> Result<WebviewWindow, String> {
            let window = WebviewWindowBuilder::new(
                &app_handle,
                "selection",
                WebviewUrl::App("index.html".into()),
            )
            .decorations(false)
            .resizable(false)
            .skip_taskbar(true)
            .always_on_top(true)
            .visible_on_all_workspaces(true)
            .visible(false)
            .build()
            .map_err(|error| error.to_string())?;
            if let Err(error) = platform::disable_window_animations(&window) {
                let _ = window.destroy();
                return Err(error);
            }
            let configure = || -> tauri::Result<()> {
                #[cfg(target_os = "windows")]
                {
                    window.set_position(tauri::PhysicalPosition::new(x, y))?;
                    window.set_size(tauri::PhysicalSize::new(width, height))?;
                }
                #[cfg(target_os = "macos")]
                {
                    window.set_position(tauri::LogicalPosition::new(f64::from(x), f64::from(y)))?;
                    window
                        .set_size(tauri::LogicalSize::new(f64::from(width), f64::from(height)))?;
                }
                Ok(())
            };
            if let Err(error) = configure() {
                let _ = window.destroy();
                return Err(error.to_string());
            }
            window.on_window_event(move |event| match event {
                WindowEvent::Destroyed => {
                    let _ = event_broker.finish(id, None, None);
                }
                WindowEvent::Focused(false) => event_broker.cancel_if_ready(id),
                _ => {}
            });
            Ok(window)
        };
        if let Err(std::sync::mpsc::SendError(Ok(window))) = window_sender.send(create()) {
            let _ = window.destroy();
        }
    });
    let window = window_receiver
        .recv_timeout(Duration::from_secs(15))
        .map_err(|_| "Selection window did not start; retry")??;
    let event = match receiver.recv_timeout(Duration::from_secs(15)) {
        Ok(SelectionEvent::Ready) => receiver
            .recv()
            .map_err(|_| "Selection window closed unexpectedly")?,
        Ok(event) => event,
        Err(RecvTimeoutError::Timeout) => return Err("Selection window did not load; retry".into()),
        Err(RecvTimeoutError::Disconnected) => {
            return Err("Selection window closed unexpectedly".into())
        }
    };
    match event {
        SelectionEvent::Finished(Some(selection)) => {
            // The frozen desktop stays behind the focused result window until output succeeds.
            window
                .set_focusable(false)
                .map_err(|error| error.to_string())?;
            cleanup.keep_window = true;
            Ok(Some(ChosenRegion {
                selection,
                app: app.clone(),
                keep_window: false,
            }))
        }
        SelectionEvent::Finished(None) => Ok(None),
        SelectionEvent::Failed(reason) => Err(reason),
        SelectionEvent::Ready => Err("Invalid selection state; retry".into()),
    }
}

fn selection_window(window: &WebviewWindow) -> Result<(), String> {
    if window.label() == "selection" {
        Ok(())
    } else {
        Err("Selection window required".into())
    }
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SelectionResponse {
    #[serde(flatten)]
    info: SelectionInfo,
    border: crate::settings::SelectionBorder,
}

#[tauri::command]
pub async fn selection_init(
    window: WebviewWindow,
    state: State<'_, CaptureState>,
) -> Result<SelectionResponse, String> {
    selection_window(&window)?;
    let broker = state.selection.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let border = crate::settings::selection_border(window.app_handle())?;
        Ok(SelectionResponse {
            info: broker.take_info().map_err(str::to_owned)?,
            border,
        })
    })
    .await
    .map_err(|error| error.to_string())?
}

fn verify_window_bounds(window: &WebviewWindow, expected: Rect) -> Result<(), String> {
    let deadline = std::time::Instant::now() + Duration::from_secs(2);
    loop {
        let position = window.outer_position().map_err(|error| error.to_string())?;
        let size = window.inner_size().map_err(|error| error.to_string())?;
        #[cfg(target_os = "macos")]
        let scale = window.scale_factor().map_err(|error| error.to_string())?;
        #[cfg(not(target_os = "macos"))]
        let scale = 1.0_f64;
        if matches_window_bounds(
            expected,
            [position.x, position.y],
            [size.width, size.height],
            scale,
        ) {
            return Ok(());
        }
        if std::time::Instant::now() >= deadline {
            return Err(
                "Selection window could not cover the desktop; refresh displays and retry".into(),
            );
        }
        std::thread::sleep(Duration::from_millis(16));
    }
}

#[tauri::command]
pub async fn selection_ready(
    window: WebviewWindow,
    session_id: u32,
    state: State<'_, CaptureState>,
) -> Result<(), String> {
    selection_window(&window)?;
    let broker = state.selection.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let result = (|| -> Result<(), String> {
            verify_window_bounds(&window, broker.bounds(session_id)?)?;
            window
                .show()
                .and_then(|()| window.set_focus())
                .map_err(|error| error.to_string())?;
            verify_window_bounds(&window, broker.bounds(session_id)?)?;
            let deadline = std::time::Instant::now() + Duration::from_secs(2);
            while !window.is_focused().map_err(|error| error.to_string())? {
                if std::time::Instant::now() >= deadline {
                    return Err("Could not focus the selection window; retry".into());
                }
                std::thread::sleep(Duration::from_millis(16));
            }
            broker.ready(session_id)?;
            if !window.is_focused().map_err(|error| error.to_string())? {
                broker.cancel_if_ready(session_id);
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
    state: State<'_, CaptureState>,
) -> Result<(), String> {
    selection_window(&window)?;
    state
        .selection
        .finish(
            session_id,
            selection,
            failed.then(|| "Could not display the frozen desktop; retry".to_owned()),
        )
        .map_err(str::to_owned)
}
