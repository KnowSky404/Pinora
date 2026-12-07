use std::{
    collections::{HashMap, VecDeque},
    num::NonZeroU64,
    sync::{
        atomic::{AtomicBool, AtomicU64, Ordering},
        Arc, Condvar, Mutex, MutexGuard, TryLockError,
    },
    time::{Duration, Instant},
};

use base64::{engine::general_purpose::STANDARD, Engine};
#[cfg(any(target_os = "windows", target_os = "macos"))]
use pinora_core::image_import::GifAnimation;
use pinora_core::{
    annotation::validated_png,
    capture::{preview_budget, preview_memory, CaptureSource, CapturedImage},
    composition::MAX_SESSION_BYTES,
    config::{PinBackground, MAX_RECOVERABLE_CLOSED_PINS},
    geometry::PixelRect,
    image_import::encode_color_card,
    image_transform::{crop_captured_image, ImageAppearance, ImageTransform},
    selection::{CaptureAction, Rect},
    window::{
        editor_area_covered, editor_can_show, editor_drop_area, editor_layout, image_size,
        offscreen_pin_position, pin_snap_rect, pin_toolbar_layout, settings_size, EditorLayout,
        PinZoom,
    },
};
use serde::Serialize;
use tauri::{
    App, AppHandle, Emitter, Manager, State, WebviewUrl, WebviewWindow, WebviewWindowBuilder,
};
use tauri_plugin_dialog::{DialogExt, MessageDialogKind};

use crate::{
    image_import::ClipboardSource,
    pin_groups::{PinGroupSnapshot, PinGroups},
    CaptureResponse, CaptureState,
};

const MAX_ACTIVE_PINS: usize = 8;

struct Pin {
    closed: bool,
    selected: bool,
    group_id: u32,
    snap: bool,
    visibility: PinVisibility,
    click_through: bool,
    image: Arc<CapturedImage>,
    source: ClipboardSource,
    background: PinBackground,
    appearance: ImageAppearance,
    transformed: Option<Arc<CapturedImage>>,
    crop_revision: u64,
    zoom: PinZoom,
    thumbnail: Option<PinThumbnail>,
    layout: Option<EditorLayout>,
    close_request: Option<Arc<AtomicBool>>,
    gif_delivery: PinGifDeliveryState,
}

impl Pin {
    fn ready_for_update(&self) -> bool {
        !self.closed
            && self.visibility.ready
            && !self.visibility.is_hidden()
            && self.close_request.is_none()
    }

    fn rendered_image(&self) -> &Arc<CapturedImage> {
        self.transformed.as_ref().unwrap_or(&self.image)
    }

    fn thumbnail_region(&self) -> Option<PixelRect> {
        self.thumbnail.and_then(PinThumbnail::region)
    }

    fn is_cropped(&self) -> bool {
        self.crop_revision > 0
    }

    fn require_full_view(&self) -> Result<(), String> {
        if self.thumbnail_region().is_some() {
            return Err("请先恢复区域缩略图。".into());
        }
        Ok(())
    }

    fn require_interactive(&self) -> Result<(), String> {
        if !self.ready_for_update() || self.click_through {
            return Err("贴图窗口不可用。".into());
        }
        Ok(())
    }

    fn eligible_for_selection(&self) -> bool {
        self.ready_for_update() && !self.click_through && self.visibility.can_recover()
    }

    fn require_still_frame(&self) -> Result<(), String> {
        self.require_open()?;
        if matches!(&self.source, ClipboardSource::AnimatedGif(_)) {
            return Err("请先固定 GIF 当前帧。".into());
        }
        Ok(())
    }

    fn require_open(&self) -> Result<(), String> {
        self.require_open_in_group()?;
        if self.visibility.temporarily_hidden {
            return Err("贴图已暂时隐藏。".into());
        }
        Ok(())
    }

    fn require_open_in_group(&self) -> Result<(), String> {
        if self.closed {
            return Err("贴图已经关闭。".into());
        }
        if self.visibility.group_inactive {
            return Err("请先切换到此贴图所属分组。".into());
        }
        Ok(())
    }

    fn gif_frame(&self, index: u16) -> Result<(Arc<CapturedImage>, u32), String> {
        let ClipboardSource::AnimatedGif(animation) = &self.source else {
            return Err("此贴图没有可播放的 GIF。".into());
        };
        if index == 0 {
            return Ok((self.image.clone(), animation.first_delay_ms));
        }
        let frame = animation
            .frames
            .get(usize::from(index) - 1)
            .ok_or("GIF 帧位置无效。")?;
        Ok((frame.image.clone(), frame.delay_ms))
    }

    fn gif_output_frame(&self, index: u16) -> Result<Arc<CapturedImage>, String> {
        self.require_interactive()?;
        if self.gif_delivery.pending.is_some() {
            return Err("请等待当前 GIF 帧显示完成。".into());
        }
        self.gif_frame(index).map(|(image, _)| image)
    }

    fn copyable_source_text(&self) -> Result<Arc<str>, String> {
        self.require_interactive()?;
        match &self.source {
            ClipboardSource::PlainText(text) => Ok(text.clone()),
            _ => Err("此贴图没有可复制的原文。".into()),
        }
    }

    fn region_for_in_place_crop(&self) -> Result<PixelRect, String> {
        self.require_interactive()?;
        self.thumbnail_region()
            .ok_or_else(|| "请先选择区域缩略图。".into())
    }

    fn commit_cropped_thumbnail(
        &mut self,
        source: &Arc<CapturedImage>,
        region: PixelRect,
        cropped: Arc<CapturedImage>,
        zoom: PinZoom,
    ) -> Result<(), String> {
        if self.region_for_in_place_crop()? != region || !Arc::ptr_eq(source, self.rendered_image())
        {
            return Err("贴图或缩略区域已变化，请重试。".into());
        }
        let crop_revision = self
            .crop_revision
            .checked_add(1)
            .ok_or("贴图裁剪次数已耗尽。")?;
        self.image = cropped;
        self.transformed = None;
        self.source = ClipboardSource::Image;
        self.appearance = ImageAppearance::default();
        self.thumbnail = None;
        self.zoom = zoom;
        self.crop_revision = crop_revision;
        Ok(())
    }

    fn require_collapsed(&self) -> Result<(), String> {
        if self.layout.is_some() {
            return Err("请先收起操作栏，再缩放贴图。".into());
        }
        Ok(())
    }
}

#[derive(Clone, Copy)]
enum PinThumbnail {
    Whole(WholePinThumbnail),
    Region(RegionPinThumbnail),
}

impl PinThumbnail {
    fn region(self) -> Option<PixelRect> {
        match self {
            Self::Whole(_) => None,
            Self::Region(saved) => Some(saved.region),
        }
    }
}

#[derive(Clone, Copy)]
struct WholePinThumbnail {
    size: [u32; 2],
    swaps_axes: bool,
}

impl WholePinThumbnail {
    fn size_for_orientation(self, swaps_axes: bool) -> [u32; 2] {
        if self.swaps_axes == swaps_axes {
            self.size
        } else {
            [self.size[1], self.size[0]]
        }
    }
}

#[derive(Clone, Copy)]
struct RegionPinThumbnail {
    region: PixelRect,
    full_size: [u32; 2],
    thumbnail_size: [u32; 2],
    region_offset: [u32; 2],
}

#[derive(Clone, Copy, Default)]
struct PinVisibility {
    hidden: bool,
    group_inactive: bool,
    temporarily_hidden: bool,
    ready: bool,
    preview_failed: bool,
}

impl PinVisibility {
    fn is_hidden(self) -> bool {
        self.hidden || self.group_inactive || self.temporarily_hidden
    }

    fn keep_geometry_on_reload(self, is_thumbnail: bool, toolbar_open: bool) -> bool {
        self.ready && (is_thumbnail || toolbar_open)
    }

    fn mark_ready(&mut self, failed: bool) -> bool {
        self.ready = true;
        self.preview_failed = failed;
        !self.is_hidden()
    }

    fn can_recover(self) -> bool {
        self.ready && !self.preview_failed
    }

    fn set_hidden<E>(
        &mut self,
        hide: bool,
        apply: impl FnOnce(bool) -> Result<(), E>,
    ) -> Result<(), E> {
        // A pending pin can already have revealed its transparent shell. Hide it,
        // but leave a restored pin to finish its handshake before showing content.
        if !self.group_inactive && !self.temporarily_hidden && (hide || self.ready) {
            apply(hide)?;
        }
        self.hidden = hide;
        Ok(())
    }
}

#[derive(Clone)]
struct EditingImage {
    source: Arc<CapturedImage>,
    rendered: std::sync::Weak<CapturedImage>,
    document: pinora_core::annotation::AnnotationDocument,
}

#[derive(Clone, Copy)]
struct EditorRetirement {
    generation: u64,
    bytes: u64,
    reload_on_release: bool,
}

#[derive(Default)]
struct ClosedPins {
    recoverable: VecDeque<String>,
    // The pin registry holds the bytes until native destruction has completed.
    pending_destroy: Vec<RetiredPin>,
}

struct RetiredPin {
    label: String,
    requested_at: Option<Instant>,
}

#[derive(Default)]
struct TemporaryRestoreWork {
    groups: Vec<u32>,
    running: bool,
}

#[derive(Default)]
pub struct ImageWindows {
    pins: Mutex<HashMap<String, Pin>>,
    pin_groups: Mutex<PinGroups>,
    // Serializes native visibility changes and the ordered close records.
    recently_closed: Mutex<ClosedPins>,
    temporary_restore_work: Mutex<TemporaryRestoreWork>,
    temporary_pin_order: Mutex<HashMap<u32, Vec<String>>>,
    documents: Mutex<HashMap<String, EditingImage>>,
    next: AtomicU64,
    clipboard_file_generation: AtomicU64,
    clipboard_paste_generation: AtomicU64,
    editor_generation: AtomicU64,
    editor_pending: AtomicU64,
    editor_view_bytes: AtomicU64,
    editor_response_bytes: AtomicU64,
    editor_response_generation: AtomicU64,
    editor_idle: Mutex<Option<EditorRetirement>>,
    editor_idle_changed: Condvar,
    resetting_editor: AtomicBool,
    editor_suspended: AtomicU64,
    suspended_editing: AtomicBool,
    suspended_archive: Mutex<Option<crate::recent::ArchiveReceipt>>,
    suspension_id: AtomicU64,
    restore_requested: AtomicU64,
    editor_watchdog: AtomicBool,
    fitting: AtomicBool,
    editor_bounds: Mutex<Option<Rect>>,
    initial_action: Mutex<Option<CaptureAction>>,
    annotation_handoff: Mutex<Option<EditorAnnotationHandoff>>,
    editor_layout: Mutex<Option<EditorLayout>>,
}

impl ImageWindows {
    fn suspension_matches(&self, expected: Option<u64>) -> bool {
        let generation = self.editor_generation.load(Ordering::Acquire);
        generation != 0
            && self.editor_suspended.load(Ordering::Acquire) == generation
            && expected.is_none_or(|id| self.suspension_id.load(Ordering::Acquire) == id)
    }

    fn pending_editor_action(
        &self,
        generation: Option<u64>,
    ) -> Result<Option<CaptureAction>, String> {
        if generation.is_none_or(|generation| {
            generation == 0 || self.editor_pending.load(Ordering::Acquire) != generation
        }) {
            return Ok(None);
        }
        self.initial_action
            .lock()
            .map(|action| *action)
            .map_err(|_| "Editor action unavailable".into())
    }
}

#[derive(Clone)]
pub struct EditorAnnotationHandoff {
    pub preferences: Option<pinora_core::annotation_preferences::AnnotationPreferences>,
    pub warning: String,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ImageResponse {
    #[serde(flatten)]
    image: Option<CaptureResponse>,
    image_id: Option<String>,
    layout: Option<EditorLayout>,
    #[serde(skip_serializing_if = "Option::is_none")]
    initial_action: Option<CaptureAction>,
    error: Option<String>,
    border: crate::settings::SelectionBorder,
    #[serde(skip_serializing_if = "Option::is_none")]
    pin_border: Option<pinora_core::config::PinBorder>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pin_background: Option<PinBackground>,
    #[serde(skip_serializing_if = "Option::is_none")]
    thumbnail: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    thumbnail_region: Option<PixelRect>,
    #[serde(skip_serializing_if = "Option::is_none")]
    cropped_pin: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    color_card: Option<[u8; 3]>,
    #[serde(skip_serializing_if = "Option::is_none")]
    can_copy_source_text: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    gif_animation: Option<PinGifAnimation>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pin_closed: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pin_group_inactive: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pin_temporarily_hidden: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pin_selected: Option<bool>,
    #[serde(flatten)]
    appearance: Option<ImageAppearance>,
    #[serde(skip_serializing_if = "Option::is_none")]
    always_on_top: Option<bool>,
    annotation_preferences: pinora_core::annotation_preferences::AnnotationPreferences,
    annotation_preference_warning: Option<String>,
    physical_pixels: bool,
    annotations: Option<pinora_core::annotation::AnnotationDocument>,
}

pub fn configure_main(app: &App, background: bool) -> Result<(), Box<dyn std::error::Error>> {
    if let Some(window) = app.get_webview_window("main") {
        let animation_error = crate::platform::disable_window_animations(&window).err();
        fit_main(&window)?;
        if background {
            if animation_error.is_some() {
                crate::diagnostics::record("setup.window.animation.failed");
            }
            return Ok(());
        }
        window.show()?;
        if let Some(error) = animation_error {
            app.dialog()
                .message(format!("无法关闭主窗口动画：{error}"))
                .title("窗口设置")
                .parent(&window)
                .kind(MessageDialogKind::Warning)
                .show(|_| {});
        }
    }
    Ok(())
}

fn fit_main(window: &WebviewWindow) -> tauri::Result<()> {
    let current_monitor = window.current_monitor()?;
    let offscreen = current_monitor.is_none();
    if let Some(monitor) = current_monitor.or(window.primary_monitor()?) {
        let scale = monitor.scale_factor();
        let work = monitor.work_area();
        let [width, height] = settings_size(
            f64::from(work.size.width) / scale,
            f64::from(work.size.height) / scale,
        );
        let current = window.inner_size()?.to_logical::<f64>(scale);
        let resized = (current.width - width).abs() > 1.0 || (current.height - height).abs() > 1.0;
        if resized {
            window.set_size(tauri::LogicalSize::new(width, height))?;
        }
        // Clamping every move would prevent dragging the window onto another monitor.
        if !resized && !offscreen {
            return Ok(());
        }
        let outer = window.outer_size()?;
        let pos = window.outer_position()?;
        let x = pos.x.clamp(
            work.position.x,
            work.position.x + work.size.width.saturating_sub(outer.width) as i32,
        );
        let y = pos.y.clamp(
            work.position.y,
            work.position.y + work.size.height.saturating_sub(outer.height) as i32,
        );
        if [x, y] != [pos.x, pos.y] {
            window.set_position(tauri::PhysicalPosition::new(x, y))?;
        }
    }
    Ok(())
}

pub fn refit_main(app: &AppHandle) {
    if app
        .state::<ImageWindows>()
        .fitting
        .swap(true, Ordering::AcqRel)
    {
        return;
    }
    let app = app.clone();
    std::thread::spawn(move || {
        if let Some(window) = app.get_webview_window("main") {
            if let Err(error) = fit_main(&window) {
                let _ = app.emit_to("main", "pinora://window-error", error.to_string());
            }
        }
        app.state::<ImageWindows>()
            .fitting
            .store(false, Ordering::Release);
    });
}

pub fn retained_bytes(app: &AppHandle) -> Result<u64, String> {
    retained_image_bytes(app, true, None)
}

pub(crate) fn retained_for_captured_pixels(app: &AppHandle) -> Result<u64, String> {
    retained_image_bytes(app, false, None)
}

fn retained_image_bytes(
    app: &AppHandle,
    include_preview: bool,
    rollback_preview: Option<&Arc<CapturedImage>>,
) -> Result<u64, String> {
    let capture = app.state::<CaptureState>();
    let preview = capture
        .preview
        .lock()
        .map_err(|_| "Preview state unavailable")?;
    let state = app.state::<ImageWindows>();
    let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
    let editor_bytes = state.editor_view_bytes.load(Ordering::Acquire);
    let mut retained = capture.selection_bytes.load(Ordering::Acquire);
    retained = retained
        .checked_add(editor_bytes)
        .and_then(|bytes| bytes.checked_add(crate::ocr::reserved_bytes(app)))
        .and_then(|bytes| bytes.checked_add(crate::image_host::reserved_bytes()))
        .ok_or("Capture memory budget exceeded")?;
    let projected_preview = rollback_preview.or(preview.as_ref());
    if let Some(image) = projected_preview.filter(|_| include_preview) {
        retained = retained
            .checked_add(image.png.capacity() as u64)
            .ok_or("Capture memory budget exceeded")?;
    }
    let retained = pins.values().try_fold(retained, |sum, pin| {
        let image = &pin.image;
        let source_bytes = pin_source_memory(image, &pin.source)?;
        sum.checked_add(preview_memory(
            image.width,
            image.height,
            image.png.len(),
            image.png.capacity(),
        )?)
        .and_then(|bytes| bytes.checked_add(source_bytes))
        .and_then(|bytes| bytes.checked_add(pin.gif_delivery.retained_bytes()))
        .and_then(|bytes| {
            bytes.checked_add(
                pin.transformed
                    .as_ref()
                    .map_or(0, |image| image.png.capacity() as u64),
            )
        })
        .ok_or_else(|| "Capture memory budget exceeded".to_string())
    })?;
    drop(pins);
    let current_preview = projected_preview.cloned();
    drop(preview);
    let retained = app
        .state::<ImageWindows>()
        .documents
        .lock()
        .map_err(|_| "Annotation state unavailable")?
        .iter()
        .try_fold(retained, |sum, (label, editing)| {
            let source = &editing.source;
            let bytes = if label == "editor" {
                source.png.capacity() as u64
            } else {
                preview_memory(
                    source.width,
                    source.height,
                    source.png.len(),
                    source.png.capacity(),
                )?
            };
            sum.checked_add(bytes)
                .and_then(|bytes| bytes.checked_add(editing.document.memory_bytes()))
                .ok_or_else(|| "Capture memory budget exceeded".to_string())
        })?;
    retained
        .checked_add(crate::recent::pending_bytes(app, current_preview.as_ref())?)
        .ok_or_else(|| "Capture memory budget exceeded".into())
}

pub fn image_for(window: &WebviewWindow) -> Result<Arc<CapturedImage>, String> {
    find_image(window, |pin| {
        pin.require_open()?;
        Ok(pin.rendered_image())
    })
}

pub(crate) fn require_open_pin(window: &WebviewWindow) -> Result<(), String> {
    if !window.label().starts_with("pin-") {
        return Ok(());
    }
    window
        .state::<ImageWindows>()
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .get(window.label())
        .ok_or("贴图已经关闭。")?
        .require_open()
}

pub(crate) fn require_still_pin(window: &WebviewWindow) -> Result<(), String> {
    if !window.label().starts_with("pin-") {
        return Ok(());
    }
    window
        .state::<ImageWindows>()
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .get(window.label())
        .ok_or("贴图已经关闭。")?
        .require_still_frame()
}

pub(crate) fn pin_output_image(
    window: &WebviewWindow,
    image_id: Option<&str>,
    gif_frame_index: Option<u16>,
) -> Result<Arc<CapturedImage>, String> {
    let Some(index) = gif_frame_index else {
        require_still_pin(window)?;
        return image_for(window);
    };
    check_gif_pin_identity(window.label(), image_id)?;
    check_pin_window_available(window)?;
    window
        .state::<ImageWindows>()
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .get(window.label())
        .ok_or("贴图已经关闭。")?
        .gif_output_frame(index)
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
pub(crate) fn gif_clipboard_source(
    window: &WebviewWindow,
    image_id: Option<&str>,
) -> Result<(Arc<GifAnimation>, Arc<CapturedImage>), String> {
    check_gif_pin_identity(window.label(), image_id)?;
    check_pin_window_available(window)?;
    let windows = window.state::<ImageWindows>();
    let pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
    let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
    pin.require_interactive()?;
    let ClipboardSource::AnimatedGif(animation) = &pin.source else {
        return Err("此贴图没有可复制的 GIF 动画。".into());
    };
    if animation.original_gif.is_empty() {
        return Err("GIF 动画原始数据不可用。".into());
    }
    Ok((animation.clone(), pin.image.clone()))
}

pub(crate) fn annotation_image_for(window: &WebviewWindow) -> Result<Arc<CapturedImage>, String> {
    find_image(window, |pin| Ok(&pin.image))
}

fn find_image(
    window: &WebviewWindow,
    image_for_pin: impl FnOnce(&Pin) -> Result<&Arc<CapturedImage>, String>,
) -> Result<Arc<CapturedImage>, String> {
    if window.label().starts_with("pin-") {
        return window
            .state::<ImageWindows>()
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .get(window.label())
            .ok_or_else(|| "贴图已经关闭。".to_string())
            .and_then(image_for_pin)
            .cloned();
    }
    if !matches!(window.label(), "main" | "editor") {
        return Err("Invalid image window".into());
    }
    window
        .state::<CaptureState>()
        .preview
        .lock()
        .map_err(|_| "Preview state unavailable")?
        .clone()
        .ok_or_else(|| "当前没有截图。".into())
}

fn create_surface(app: &AppHandle, label: &str, editor: bool) -> Result<WebviewWindow, String> {
    let builder = WebviewWindowBuilder::new(app, label, WebviewUrl::App("index.html".into()))
        .title(if editor {
            "Pinora · 截图"
        } else {
            "Pinora · 贴图"
        })
        .decorations(false)
        .shadow(false)
        .resizable(false)
        .maximizable(false)
        .zoom_hotkeys_enabled(false)
        .always_on_top(true)
        .skip_taskbar(true)
        .focused(false)
        .visible(false);
    let builder = builder
        .transparent(true)
        .background_color(tauri::webview::Color(0, 0, 0, 0));
    let builder = if editor {
        builder
    } else {
        builder.on_page_load(|window, payload| {
            if payload.event() != tauri::webview::PageLoadEvent::Finished {
                return;
            }
            let state = window.state::<ImageWindows>();
            let Ok(mut pins) = state.pins.lock() else {
                return;
            };
            if let Some(pin) = pins.get_mut(window.label()) {
                pin.gif_delivery.finish_page_load();
            }
        })
    };
    let window = builder.build().map_err(|error| error.to_string())?;
    if let Err(error) = crate::platform::disable_window_animations(&window) {
        let _ = window.destroy();
        return Err(error);
    }
    Ok(window)
}

fn active_pin_count(pins: &HashMap<String, Pin>) -> usize {
    pins.values().filter(|pin| !pin.closed).count()
}

fn apply_closed_pin_limit(
    app: &AppHandle,
    state: &ImageWindows,
    closed: &mut ClosedPins,
    limit: usize,
) -> Result<(), String> {
    {
        let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        let is_closed = |label: &String| pins.get(label).is_some_and(|pin| pin.closed);
        closed.recoverable.retain(is_closed);
        closed.pending_destroy.retain(|pin| is_closed(&pin.label));
    }
    let excess = closed.recoverable.len().saturating_sub(limit);
    closed
        .pending_destroy
        .extend(closed.recoverable.drain(..excess).map(|label| RetiredPin {
            label,
            requested_at: None,
        }));
    closed.pending_destroy.retain_mut(|pin| {
        let Some(window) = app.get_webview_window(&pin.label) else {
            return false;
        };
        // Destroy queues an OS event. Retry accepted requests only if that event stalls.
        if pin
            .requested_at
            .is_some_and(|time| time.elapsed() < Duration::from_secs(2))
        {
            return true;
        }
        if let Err(error) = window.destroy() {
            crate::diagnostics::record(&format!(
                "pin.close.retire.failed window={} error={error}",
                pin.label
            ));
        } else {
            pin.requested_at = Some(Instant::now());
        }
        true
    });
    Ok(())
}

pub(crate) fn reconcile_closed_pins(app: &AppHandle) {
    let state = app.state::<ImageWindows>();
    let result = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图关闭记录不可用。".to_owned())
        .and_then(|mut closed| {
            let limit = crate::settings::recoverable_closed_pin_limit(app);
            apply_closed_pin_limit(app, &state, &mut closed, limit)
        });
    if let Err(error) = result {
        crate::diagnostics::record(&format!("pin.close.reconcile.failed error={error}"));
    }
}

#[derive(Clone, Serialize)]
struct PinLifecycleEvent<'a> {
    label: &'a str,
}

fn close_recoverable_pin(window: &WebviewWindow) -> Result<(), String> {
    let app = window.app_handle();
    if crate::lifecycle::is_quitting(app) {
        return window.destroy().map_err(|error| error.to_string());
    }
    let state = app.state::<ImageWindows>();
    let mut recently_closed = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图关闭记录不可用。")?;
    let limit = crate::settings::recoverable_closed_pin_limit(app);
    apply_closed_pin_limit(app, &state, &mut recently_closed, limit)?;
    let oldest = if recently_closed.recoverable.len() >= limit {
        recently_closed.recoverable.front().cloned()
    } else {
        None
    };
    let (previous, group, was_selected) = {
        let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
        if pin.closed {
            return Ok(());
        }
        // A close requested while this pin was visible may finish after temporary hiding.
        pin.require_open_in_group()?;
        if limit == 0 || !pin.visibility.can_recover() {
            drop(pins);
            return window.destroy().map_err(|error| error.to_string());
        }
        let previous = pin.visibility;
        if let Some(request) = pin.close_request.take() {
            request.store(true, Ordering::Release);
        }
        pin.closed = true;
        pin.visibility.hidden = true;
        (previous, pin.group_id, std::mem::take(&mut pin.selected))
    };
    // Destroyed callbacks take the pins lock, so do not hold it across native window operations.
    let closed = (|| {
        window.hide()?;
        if let Some(previous_window) = oldest
            .as_deref()
            .and_then(|label| app.get_webview_window(label))
        {
            previous_window.destroy()?;
        }
        Ok::<_, tauri::Error>(())
    })();
    if let Err(error) = closed {
        let show_failed = !previous.is_hidden() && window.show().is_err();
        if let Some(pin) = state
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .get_mut(window.label())
        {
            pin.closed = false;
            pin.selected = was_selected;
            pin.visibility = previous;
            pin.visibility.hidden |= show_failed;
        }
        return Err(if show_failed {
            format!("无法关闭贴图（{error}），可从主窗口恢复显示。")
        } else {
            format!("无法关闭贴图（{error}）。")
        });
    }
    let label = window.label();
    if let Some(label) = oldest {
        recently_closed.recoverable.pop_front();
        recently_closed.pending_destroy.push(RetiredPin {
            label,
            requested_at: Some(Instant::now()),
        });
    }
    recently_closed.recoverable.push_back(label.to_owned());
    let _ = window.emit_to(label, "pinora://pin-closed", PinLifecycleEvent { label });
    if was_selected {
        notify_committed_pin_selection(app, label, false);
    }
    drop(recently_closed);
    queue_temporary_restore(app, group);
    Ok(())
}

fn defer_pin_close(window: &WebviewWindow) -> bool {
    let state = window.state::<ImageWindows>();
    let request = {
        let Ok(mut pins) = state.pins.lock() else {
            return false;
        };
        let Some(pin) = pins.get_mut(window.label()) else {
            return false;
        };
        if pin.closed {
            return false;
        }
        if pin.close_request.is_some() {
            return true;
        }
        let request = Arc::new(AtomicBool::new(false));
        pin.close_request = Some(request.clone());
        request
    };
    let label = window.label();
    if window
        .emit_to(
            label,
            "pinora://close-requested",
            PinLifecycleEvent { label },
        )
        .is_err()
    {
        return false;
    }
    let window = window.clone();
    std::thread::spawn(move || {
        std::thread::sleep(std::time::Duration::from_secs(2));
        if !request.swap(true, Ordering::AcqRel) {
            let _ = window.destroy();
        }
    });
    true
}

fn configure_image_events(app: &AppHandle, window: &WebviewWindow, label: &str) {
    let handle = app.clone();
    let label = label.to_owned();
    let listener = window.clone();
    window.on_window_event(move |event| {
        if let tauri::WindowEvent::CloseRequested { api, .. } = event {
            if label == "editor" {
                api.prevent_close();
                let _ = handle.emit_to("editor", "pinora://close-requested", ());
            } else if defer_pin_close(&listener) {
                api.prevent_close();
            }
        }
        if matches!(event, tauri::WindowEvent::Destroyed) {
            let windows = handle.state::<ImageWindows>();
            let resetting = label == "editor" && windows.resetting_editor.load(Ordering::Acquire);
            let removed_group = windows.pins.lock().ok().and_then(|mut pins| {
                pins.remove(&label)
                    .and_then(|pin| (!pin.closed).then_some(pin.group_id))
            });
            if !resetting {
                if let Ok(mut documents) = windows.documents.lock() {
                    documents.remove(&label);
                }
            }
            if label == "editor" {
                if let Ok(mut idle) = windows.editor_idle.lock() {
                    *idle = None;
                    windows.editor_view_bytes.store(0, Ordering::Release);
                    windows.editor_idle_changed.notify_all();
                }
                if resetting {
                    windows.resetting_editor.store(false, Ordering::Release);
                } else {
                    let _ = crate::selection::dismiss(&handle);
                    let _ = crate::lifecycle::restore_without_tray(&handle);
                }
            }
            if let Some(group) = removed_group {
                queue_temporary_restore(&handle, group);
            }
        }
    });
}

fn create(
    app: &AppHandle,
    label: &str,
    image: &CapturedImage,
    editor: bool,
    bounds: Option<Rect>,
) -> Result<WebviewWindow, String> {
    let window = create_surface(app, label, editor)?;
    if let Err(error) = place(app, &window, image, editor, bounds) {
        let _ = window.destroy();
        return Err(error);
    }
    configure_image_events(app, &window, label);
    Ok(window)
}

fn editor_work_bounds(monitor: &tauri::Monitor) -> [f64; 4] {
    let work = monitor.work_area();
    let divisor = if cfg!(target_os = "windows") {
        1.0
    } else {
        monitor.scale_factor()
    };
    [
        f64::from(work.position.x) / divisor,
        f64::from(work.position.y) / divisor,
        f64::from(work.size.width) / divisor,
        f64::from(work.size.height) / divisor,
    ]
}

fn editor_monitor(monitors: &[tauri::Monitor], area: Rect) -> Option<&tauri::Monitor> {
    monitors
        .iter()
        .map(|monitor| {
            let divisor = if cfg!(target_os = "windows") {
                1.0
            } else {
                monitor.scale_factor()
            };
            let left = f64::from(monitor.position().x) / divisor;
            let top = f64::from(monitor.position().y) / divisor;
            let right = left + f64::from(monitor.size().width) / divisor;
            let bottom = top + f64::from(monitor.size().height) / divisor;
            let x = area.x as f64;
            let y = area.y as f64;
            let width = ((x + f64::from(area.width)).min(right) - x.max(left)).max(0.0);
            let height = ((y + f64::from(area.height)).min(bottom) - y.max(top)).max(0.0);
            (monitor, width * height)
        })
        .filter(|(_, overlap)| *overlap > 0.0)
        .max_by(|(_, a), (_, b)| a.total_cmp(b))
        .map(|(monitor, _)| monitor)
}

fn placement_monitor(app: &AppHandle, area: Option<Rect>) -> Result<tauri::Monitor, String> {
    let anchor = app
        .get_webview_window("main")
        .ok_or("Main window unavailable")?;
    if let Some(area) = area {
        let monitors = anchor
            .available_monitors()
            .map_err(|error| error.to_string())?;
        if let Some(monitor) = editor_monitor(&monitors, area) {
            return Ok(monitor.clone());
        }
    }
    anchor
        .current_monitor()
        .map_err(|error| error.to_string())?
        .or(anchor
            .primary_monitor()
            .map_err(|error| error.to_string())?)
        .ok_or_else(|| "Monitor unavailable".to_owned())
}

fn editor_units_per_point(monitor: &tauri::Monitor) -> f64 {
    if cfg!(target_os = "windows") {
        monitor.scale_factor()
    } else {
        1.0
    }
}

pub(crate) struct ScrollControlPlacement {
    pub bounds: Rect,
    pub overlaps_capture: bool,
}

pub(crate) fn scroll_capture_controls(
    app: &AppHandle,
    area: Rect,
) -> Result<ScrollControlPlacement, String> {
    let main = app
        .get_webview_window("main")
        .ok_or("Main window unavailable")?;
    let monitors = main
        .available_monitors()
        .map_err(|error| error.to_string())?;
    let target = editor_monitor(&monitors, area).ok_or("无法确定滚动截图所在的显示器。")?;
    let work = |monitor: &tauri::Monitor| {
        let [x, y, width, height] = editor_work_bounds(monitor);
        pinora_core::selection::window_selection_rect([
            x.ceil(),
            y.ceil(),
            (x + width).floor() - x.ceil(),
            (y + height).floor() - y.ceil(),
        ])
        .map(|bounds| (bounds, editor_units_per_point(monitor)))
    };
    let primary = work(target).ok_or("无法确定滚动截图控制窗的位置。")?;
    let alternatives = monitors
        .iter()
        .filter(|monitor| !std::ptr::eq(*monitor, target))
        .filter_map(work);
    pinora_core::window::scroll_control_placement(area, primary, alternatives)
        .map(|(bounds, overlaps_capture)| ScrollControlPlacement {
            bounds,
            overlaps_capture,
        })
        .ok_or_else(|| "显示器工作区太小，无法完整显示滚动截图控制窗。".into())
}

pub(crate) fn region_editor_layout(app: &AppHandle, area: Rect) -> Result<EditorLayout, String> {
    let monitor = placement_monitor(app, Some(area))?;
    let units = editor_units_per_point(&monitor);
    let alignment = crate::settings::toolbar_alignment(app)?;
    let mut layout = editor_layout(area, editor_work_bounds(&monitor), units, alignment);
    layout.units_per_point = Some(units);
    Ok(layout)
}

fn place_editor_layout(window: &WebviewWindow, layout: EditorLayout) -> Result<(), String> {
    let [x, y, width, height] = layout.window;
    if cfg!(target_os = "windows") {
        place_physical_window(
            window,
            [x.round() as i32, y.round() as i32],
            [width.round() as u32, height.round() as u32],
        )
    } else {
        window
            .set_position(tauri::LogicalPosition::new(x, y))
            .and_then(|()| window.set_size(tauri::LogicalSize::new(width, height)))
            .map_err(|error| error.to_string())
    }?;
    *window
        .state::<ImageWindows>()
        .editor_layout
        .lock()
        .map_err(|_| "Image layout unavailable")? = Some(layout);
    Ok(())
}

fn place(
    app: &AppHandle,
    window: &WebviewWindow,
    image: &CapturedImage,
    editor: bool,
    bounds: Option<Rect>,
) -> Result<(), String> {
    if let (true, Some(area)) = (editor, bounds) {
        let layout = region_editor_layout(app, area)?;
        return place_editor_layout(window, layout);
    }
    let monitor = placement_monitor(app, None)?;
    if editor {
        let work = editor_work_bounds(&monitor);
        let units = editor_units_per_point(&monitor);
        let size = image_size(
            [image.width, image.height],
            [work[2] / units, work[3] / units],
            monitor.scale_factor(),
            true,
        );
        let area = Rect {
            x: (work[0] + (work[2] - size[0] * units) / 2.0).round() as i64,
            y: (work[1] + (work[3] - size[1] * units) / 2.0).round() as i64,
            width: (size[0] * units).round().max(1.0) as u32,
            height: ((size[1] - 104.0) * units).round().max(1.0) as u32,
        };
        let alignment = crate::settings::toolbar_alignment(app)?;
        return place_editor_layout(window, editor_layout(area, work, units, alignment));
    }
    if let Some(area) = bounds {
        if cfg!(target_os = "windows") {
            place_physical_window(
                window,
                [area.x as i32, area.y as i32],
                [area.width, area.height],
            )?;
        } else {
            window
                .set_position(tauri::LogicalPosition::new(area.x as f64, area.y as f64))
                .and_then(|()| {
                    window.set_size(tauri::LogicalSize::new(
                        f64::from(area.width),
                        f64::from(area.height),
                    ))
                })
                .map_err(|error| error.to_string())?;
        }
        return Ok(());
    }
    let scale = monitor.scale_factor();
    let work = monitor.work_area();
    let logical = [
        f64::from(work.size.width) / scale,
        f64::from(work.size.height) / scale,
    ];
    let size = image_size([image.width, image.height], logical, scale, editor);
    let x = work.position.x + ((f64::from(work.size.width) - size[0] * scale) / 2.0).round() as i32;
    let y =
        work.position.y + ((f64::from(work.size.height) - size[1] * scale) / 2.0).round() as i32;
    if cfg!(target_os = "windows") {
        return place_physical_window(window, [x, y], [image.width, image.height]);
    }
    window
        .set_position(tauri::PhysicalPosition::new(x, y))
        .map_err(|error| error.to_string())?;
    window
        .set_size(tauri::LogicalSize::new(size[0], size[1]))
        .map_err(|error| error.to_string())
}

static EDITOR_GEOMETRY: Mutex<()> = Mutex::new(());

pub fn warm_up(app: &AppHandle) {
    let app = app.clone();
    // WebView2 creation stays off the event loop and does not reserve the capture gate.
    if std::thread::Builder::new()
        .name("pinora-editor-warmup".into())
        .spawn(move || {
            let Ok(_guard) = EDITOR_GEOMETRY.lock() else {
                crate::diagnostics::record("editor.warmup.failed");
                return;
            };
            if crate::lifecycle::is_quitting(&app) {
                crate::diagnostics::record("editor.warmup.skipped");
                return;
            }
            if app.get_webview_window("editor").is_none() {
                let Ok(window) = create_surface(&app, "editor", true) else {
                    crate::diagnostics::record("editor.warmup.failed");
                    return;
                };
                configure_image_events(&app, &window, "editor");
            }
            crate::diagnostics::record("editor.warmup.ready");
        })
        .is_err()
    {
        crate::diagnostics::record("editor.warmup.failed");
    }
}

pub fn prepare_editor(
    app: &AppHandle,
    image: &CapturedImage,
    previous: Option<&Arc<CapturedImage>>,
    bounds: Option<Rect>,
    action: Option<CaptureAction>,
    annotation_handoff: Option<EditorAnnotationHandoff>,
) -> Result<(), String> {
    let _geometry = EDITOR_GEOMETRY
        .lock()
        .map_err(|_| "Editor window unavailable")?;
    let state = app.state::<ImageWindows>();
    let generation = state
        .editor_generation
        .load(Ordering::Acquire)
        .checked_add(1)
        .ok_or("截图窗口状态已耗尽，请重新启动 Pinora。")?;
    if state.resetting_editor.load(Ordering::Acquire) {
        wait_for_editor_destruction(app)?;
    }
    let editor = app.get_webview_window("editor");
    let was_visible = editor
        .as_ref()
        .map(WebviewWindow::is_visible)
        .transpose()
        .map_err(|error| error.to_string())?
        .unwrap_or(false);
    let previous_layout = *state
        .editor_layout
        .lock()
        .map_err(|_| "Image layout unavailable")?;
    let (peak, rollback_source) = {
        let documents = state
            .documents
            .lock()
            .map_err(|_| "Annotation state unavailable")?;
        let annotation_source = |rendered: &CapturedImage| {
            documents
                .get("editor")
                .filter(|editing| std::ptr::eq(editing.rendered.as_ptr(), rendered))
                .map(|editing| &editing.source)
        };
        let source = annotation_source(image).map_or(image, Arc::as_ref);
        let rollback_source =
            previous.map(|previous| annotation_source(previous).unwrap_or(previous).clone());
        (editor_load_peak(source)?, rollback_source)
    };
    let (release, previous_pending) = {
        let mut idle = state
            .editor_idle
            .lock()
            .map_err(|_| "Editor memory unavailable")?;
        let bytes = state.editor_view_bytes.load(Ordering::Acquire);
        let fits = |retained: u64, peak: u64| {
            retained.saturating_sub(bytes).saturating_add(peak)
                <= pinora_core::composition::MAX_SESSION_BYTES
        };
        if !fits(retained_bytes(app)?, peak) {
            return Err("Capture memory budget exceeded".into());
        }
        if let Some((previous, source)) = previous.zip(rollback_source).filter(|_| bytes != 0) {
            if was_visible
                || editor_is_suspended(app)
                || state.editor_pending.load(Ordering::Acquire) != 0
            {
                let (_, rollback_peak) = editor_load_memory(&source)?;
                let rollback_retained = retained_image_bytes(app, true, Some(previous))?;
                let outgoing_overlay = if action.is_some() {
                    // The capture guard dismisses this selection before restoring the previous image.
                    app.state::<CaptureState>()
                        .selection_bytes
                        .load(Ordering::Acquire)
                } else {
                    0
                };
                if !fits(
                    rollback_retained.saturating_sub(outgoing_overlay),
                    rollback_peak,
                ) {
                    return Err("内存不足，无法安全替换当前截图。请关闭部分贴图后重试。".into());
                }
            }
        }
        *idle = (bytes != 0).then_some(EditorRetirement {
            generation,
            bytes,
            reload_on_release: false,
        });
        state.editor_response_generation.store(0, Ordering::Release);
        (
            idle.is_some(),
            state.editor_pending.swap(0, Ordering::AcqRel),
        )
    };
    let retiring = release
        && app
            .emit_to("editor", "pinora://preview-changed", generation.to_string())
            .is_ok();
    let mut moved_editor = false;
    let prepared = (|| -> Result<(), String> {
        if retiring {
            wait_for_editor_release(app)?;
        }
        if retained_bytes(app)?.saturating_add(peak) > pinora_core::composition::MAX_SESSION_BYTES {
            if let Some(window) = editor.as_ref().filter(|_| {
                release && !was_visible && previous_pending == 0 && !editor_is_suspended(app)
            }) {
                reset_hidden_editor(app, window)?;
            }
            if retained_bytes(app)?.saturating_add(peak)
                > pinora_core::composition::MAX_SESSION_BYTES
            {
                return Err("Capture memory budget exceeded".into());
            }
        }
        if let Some(window) = app.get_webview_window("editor") {
            window.hide().map_err(|error| error.to_string())?;
            moved_editor = true;
            place(app, &window, image, true, bounds)?;
        } else {
            create(app, "editor", image, true, bounds)?;
        }
        let mut documents = state
            .documents
            .lock()
            .map_err(|_| "Annotation state unavailable")?;
        let mut editor_bounds = state
            .editor_bounds
            .lock()
            .map_err(|_| "Image bounds unavailable")?;
        let mut initial_action = state
            .initial_action
            .lock()
            .map_err(|_| "Editor action unavailable")?;
        let mut handoff = state
            .annotation_handoff
            .lock()
            .map_err(|_| "Annotation settings unavailable")?;
        let _idle = state
            .editor_idle
            .lock()
            .map_err(|_| "Editor memory unavailable")?;
        state.editor_pending.store(generation, Ordering::Release);
        if let Err(error) = start_editor_watchdog(app) {
            state.editor_pending.store(0, Ordering::Release);
            return Err(error);
        }
        if documents.get("editor").is_some_and(|editing| {
            editing
                .rendered
                .upgrade()
                .is_none_or(|rendered| !std::ptr::eq(rendered.as_ref(), image))
        }) {
            documents.remove("editor");
        }
        // Reserve the accepted editor's first response before another capture operation can run.
        let reservation = state.editor_view_bytes.load(Ordering::Acquire) + peak;
        reserve_editor_response(&state, generation, peak, reservation);
        state.editor_generation.store(generation, Ordering::Release);
        *editor_bounds = bounds;
        *initial_action = action;
        *handoff = annotation_handoff;
        crate::diagnostics::record(&format!("capture.editor.prepared image_id={generation}"));
        Ok(())
    })();
    if prepared.is_err() {
        if let Some(window) = editor.as_ref().filter(|_| moved_editor) {
            if let Some(layout) = previous_layout {
                let _ = place_editor_layout(window, layout);
            }
            if was_visible {
                let _ = window.show().and_then(|()| window.set_focus());
            }
        }
        state
            .editor_pending
            .store(previous_pending, Ordering::Release);
        if previous_pending != 0 {
            let _ = start_editor_watchdog(app);
        }
        if retiring {
            let mut idle = state
                .editor_idle
                .lock()
                .map_err(|_| "Editor memory unavailable")?;
            if let Some(retirement) = idle.as_mut() {
                retirement.reload_on_release = true;
            } else {
                reload_after_capture(app);
            }
        } else if previous_pending != 0 {
            reload_after_capture(app);
        }
    }
    prepared
}

pub(crate) fn finish_region_capture(app: &AppHandle, bounds: Rect) -> Result<u64, String> {
    let windows = app.state::<ImageWindows>();
    let generation = windows
        .editor_generation
        .load(Ordering::Acquire)
        .checked_add(1)
        .ok_or("截图窗口状态已耗尽，请重新启动 Pinora。")?;
    let mut editor_bounds = windows
        .editor_bounds
        .lock()
        .map_err(|_| "Image bounds unavailable")?;
    let mut archive = windows
        .suspended_archive
        .lock()
        .map_err(|_| "截图状态不可用。")?;
    let mut documents = windows
        .documents
        .lock()
        .map_err(|_| "Annotation state unavailable")?;
    if let Some(editor) = app.get_webview_window("editor") {
        editor.hide().map_err(|error| error.to_string())?;
    }
    retire_editor_view(&windows, generation)?;
    *editor_bounds = Some(bounds);
    *archive = None;
    windows.editor_suspended.store(0, Ordering::Release);
    documents.remove("editor");
    Ok(generation)
}

fn retire_editor_view(windows: &ImageWindows, generation: u64) -> Result<(), String> {
    let mut idle = windows
        .editor_idle
        .lock()
        .map_err(|_| "Editor memory unavailable")?;
    windows.editor_pending.store(0, Ordering::Release);
    windows
        .editor_generation
        .store(generation, Ordering::Release);
    *idle = Some(EditorRetirement {
        generation,
        bytes: windows.editor_view_bytes.load(Ordering::Acquire),
        reload_on_release: false,
    });
    Ok(())
}

fn retire_hidden_editor(window: &WebviewWindow) -> Result<(), String> {
    let windows = window.state::<ImageWindows>();
    let generation = windows
        .editor_generation
        .load(Ordering::Acquire)
        .checked_add(1)
        .ok_or("截图窗口状态已耗尽，请重新启动 Pinora。")?;
    retire_editor_view(&windows, generation)?;
    let app = window.app_handle();
    let _ = app.emit_to("editor", "pinora://preview-changed", generation.to_string());
    Ok(())
}

pub(crate) fn wait_for_editor_release(app: &AppHandle) -> Result<(), String> {
    let windows = app.state::<ImageWindows>();
    let idle = windows
        .editor_idle
        .lock()
        .map_err(|_| "Editor memory unavailable")?;
    let _release = windows
        .editor_idle_changed
        .wait_timeout_while(idle, std::time::Duration::from_millis(250), |idle| {
            idle.is_some() && windows.editor_view_bytes.load(Ordering::Acquire) != 0
        })
        .map_err(|_| "Editor memory unavailable")?;
    Ok(())
}

pub(crate) fn release_closed_editor(app: &AppHandle) -> Result<(), String> {
    wait_for_editor_release(app)?;
    let windows = app.state::<ImageWindows>();
    if windows.resetting_editor.load(Ordering::Acquire) {
        return wait_for_editor_destruction(app);
    }
    if windows.editor_view_bytes.load(Ordering::Acquire) == 0
        || windows.editor_pending.load(Ordering::Acquire) != 0
        || editor_is_suspended(app)
        || windows
            .editor_idle
            .lock()
            .map_err(|_| "Editor memory unavailable")?
            .is_none()
    {
        return Ok(());
    }
    if let Some(window) = app.get_webview_window("editor") {
        if !window.is_visible().map_err(|error| error.to_string())? {
            let _geometry = EDITOR_GEOMETRY
                .lock()
                .map_err(|_| "Editor window unavailable")?;
            reset_hidden_editor(app, &window)?;
        }
    }
    Ok(())
}

fn reset_hidden_editor(app: &AppHandle, window: &WebviewWindow) -> Result<(), String> {
    let windows = app.state::<ImageWindows>();
    if !windows.resetting_editor.swap(true, Ordering::AcqRel) {
        if let Err(error) = window.destroy() {
            windows.resetting_editor.store(false, Ordering::Release);
            return Err(error.to_string());
        }
    }
    wait_for_editor_destruction(app)
}

fn wait_for_editor_destruction(app: &AppHandle) -> Result<(), String> {
    let windows = app.state::<ImageWindows>();
    let deadline = std::time::Instant::now() + std::time::Duration::from_millis(500);
    while windows.resetting_editor.load(Ordering::Acquire)
        || app.get_webview_window("editor").is_some()
    {
        if std::time::Instant::now() >= deadline {
            return Err("等待关闭无响应的截图编辑器超时，请重试。".into());
        }
        std::thread::sleep(std::time::Duration::from_millis(8));
    }
    Ok(())
}

fn start_editor_watchdog(app: &AppHandle) -> Result<(), String> {
    let state = app.state::<ImageWindows>();
    if state.editor_watchdog.swap(true, Ordering::AcqRel) {
        return Ok(());
    }
    let handle = app.clone();
    if let Err(error) = std::thread::Builder::new()
        .name("pinora-editor-watchdog".into())
        .spawn(move || editor_watchdog(&handle))
    {
        state.editor_watchdog.store(false, Ordering::Release);
        return Err(format!("无法监控截图窗口：{error}"));
    }
    Ok(())
}

fn editor_watchdog(app: &AppHandle) {
    loop {
        let windows = app.state::<ImageWindows>();
        let pending = windows.editor_pending.load(Ordering::Acquire);
        if pending == 0 {
            windows.editor_watchdog.store(false, Ordering::Release);
            if windows.editor_pending.load(Ordering::Acquire) == 0
                || windows.editor_watchdog.swap(true, Ordering::AcqRel)
            {
                return;
            }
            continue;
        }
        std::thread::sleep(std::time::Duration::from_secs(15));
        let capture = app.state::<CaptureState>();
        let Ok(_guard) = capture.gate.lock() else {
            windows.editor_watchdog.store(false, Ordering::Release);
            return;
        };
        let current = windows.editor_generation.load(Ordering::Acquire);
        let active = windows.editor_pending.load(Ordering::Acquire);
        let quitting = crate::lifecycle::is_quitting(app);
        let discarded = capture
            .preview
            .lock()
            .map(|preview| preview.is_none())
            .unwrap_or(false);
        if watchdog_should_restore(pending, active, current, quitting, discarded) {
            if let Some(editor) = app.get_webview_window("editor") {
                if editor.hide().is_ok() {
                    let _ = retire_hidden_editor(&editor);
                }
            }
            let _ = crate::selection::dismiss(app);
            if let Some(main) = app.get_webview_window("main") {
                if main.show().and_then(|()| main.set_focus()).is_ok() {
                    let _ = app.emit_to(
                        "main",
                        "pinora://window-error",
                        "截图操作栏未能打开，请重新打开截图。",
                    );
                    let _ = windows.editor_pending.compare_exchange(
                        pending,
                        0,
                        Ordering::AcqRel,
                        Ordering::Acquire,
                    );
                }
            }
        } else if pending == active && (quitting || discarded) {
            let _ = windows.editor_pending.compare_exchange(
                pending,
                0,
                Ordering::AcqRel,
                Ordering::Acquire,
            );
        }
    }
}

fn watchdog_should_restore(
    pending: u64,
    active: u64,
    current: u64,
    quitting: bool,
    discarded: bool,
) -> bool {
    pending != 0 && pending == active && pending == current && !quitting && !discarded
}

fn image_only_layout(size: [u32; 2], scale: f64) -> EditorLayout {
    let [width, height] = size.map(|value| f64::from(value) / scale);
    EditorLayout {
        window: [0.0, 0.0, width, height],
        image: [0.0, 0.0, width, height],
        toolbar: [0.0; 4],
        panel: [0.0; 4],
        vertical: false,
        alignment: Default::default(),
        units_per_point: None,
    }
}

fn editor_image_gate<'a>(
    window: &WebviewWindow,
    capture: &'a CaptureState,
) -> Result<Option<MutexGuard<'a, ()>>, String> {
    if window.label() != "editor" {
        return capture
            .gate
            .lock()
            .map(Some)
            .map_err(|_| "Capture state unavailable".into());
    }
    let windows = window.state::<ImageWindows>();
    loop {
        match capture.gate.try_lock() {
            Ok(guard) => return Ok(Some(guard)),
            Err(TryLockError::Poisoned(_)) => return Err("Capture state unavailable".into()),
            Err(TryLockError::WouldBlock) => {
                // An idle editor cannot use the image request that predates this capture.
                if windows.editor_pending.load(Ordering::Acquire) == 0
                    && windows
                        .editor_idle
                        .lock()
                        .map_err(|_| "Editor memory unavailable")?
                        .is_some()
                {
                    return Ok(None);
                }
                std::thread::sleep(std::time::Duration::from_millis(8));
            }
        }
    }
}

pub(crate) fn editor_load_peak(image: &CapturedImage) -> Result<u64, String> {
    let (_, peak) = editor_load_memory(image)?;
    if peak.saturating_add(image.png.len() as u64) > pinora_core::composition::MAX_SESSION_BYTES {
        return Err("截图过大，无法在编辑器中打开。暂存成功后可在近期图片目录查看 PNG。".into());
    }
    Ok(peak)
}

fn editor_load_memory(image: &CapturedImage) -> Result<(u64, u64), String> {
    // The editor mounts a full-resolution annotation canvas alongside the decoded image.
    let canvas = u64::from(image.width) * u64::from(image.height) * 4;
    let steady = preview_memory(
        image.width,
        image.height,
        image.png.len(),
        image.png.capacity(),
    )? - image.png.capacity() as u64
        + canvas;
    let base64_bytes =
        base64::encoded_len(image.png.len(), true).ok_or("Capture memory budget exceeded")? as u64;
    let peak = steady
        .saturating_add(base64_bytes.saturating_mul(2))
        .saturating_add(16 * 1024 * 1024);
    Ok((steady, peak))
}

// The caller holds editor_idle so a retirement or delivery acknowledgement cannot overlap.
fn reserve_editor_response(windows: &ImageWindows, generation: u64, bytes: u64, reservation: u64) {
    windows
        .editor_response_bytes
        .store(bytes, Ordering::Release);
    windows
        .editor_response_generation
        .store(generation, Ordering::Release);
    windows
        .editor_view_bytes
        .store(reservation, Ordering::Release);
}

fn settle_editor_view(windows: &ImageWindows, generation: u64) -> Result<(), String> {
    let idle = windows
        .editor_idle
        .lock()
        .map_err(|_| "Editor memory unavailable")?;
    if windows.editor_generation.load(Ordering::Acquire) == generation
        && windows.editor_response_generation.load(Ordering::Acquire) == generation
    {
        let retired = idle.map_or(0, |retirement| retirement.bytes);
        windows.editor_view_bytes.store(
            windows
                .editor_response_bytes
                .load(Ordering::Acquire)
                .saturating_add(retired),
            Ordering::Release,
        );
    }
    Ok(())
}

#[tauri::command]
pub async fn image_init(
    window: WebviewWindow,
    cleared_generation: Option<String>,
    consumed_generation: Option<String>,
) -> Result<Option<ImageResponse>, String> {
    if let Some(token) = consumed_generation {
        if window.label() != "editor" {
            return Err("Screenshot editor required".into());
        }
        let token = token
            .parse::<u64>()
            .map_err(|_| "Invalid editor generation")?;
        settle_editor_view(&window.state::<ImageWindows>(), token)?;
        return Ok(None);
    }
    if let Some(token) = cleared_generation {
        if window.label() != "editor" {
            return Err("Screenshot editor required".into());
        }
        let token = token
            .parse::<u64>()
            .map_err(|_| "Invalid editor generation")?;
        let windows = window.state::<ImageWindows>();
        let mut idle = windows
            .editor_idle
            .lock()
            .map_err(|_| "Editor memory unavailable")?;
        if let Some(retirement) = idle.filter(|retirement| retirement.generation == token) {
            *idle = None;
            let remaining = windows
                .editor_view_bytes
                .load(Ordering::Acquire)
                .saturating_sub(retirement.bytes);
            windows
                .editor_view_bytes
                .store(remaining, Ordering::Release);
            windows.editor_idle_changed.notify_all();
            drop(idle);
            if retirement.reload_on_release {
                reload_after_capture(window.app_handle());
            }
        }
        return Ok(None);
    }
    tauri::async_runtime::spawn_blocking(move || {
        let capture = window.state::<CaptureState>();
        let Some(_guard) = editor_image_gate(&window, &capture)? else {
            return Ok(None);
        };
        let generation = if window.label() == "editor" {
            let windows = window.state::<ImageWindows>();
            let generation = windows.editor_generation.load(Ordering::Acquire);
            let pending = windows.editor_pending.load(Ordering::Acquire);
            let visible = window.is_visible().map_err(|error| error.to_string())?;
            if !editor_can_show(generation, pending, visible)
                && !editor_is_suspended(window.app_handle())
            {
                return Ok(None);
            }
            Some(generation)
        } else {
            None
        };
        let image_id = generation.map(|id| id.to_string()).or_else(|| {
            window
                .label()
                .starts_with("pin-")
                .then(|| window.label().to_owned())
        });
        let editing = window
            .state::<ImageWindows>()
            .documents
            .lock()
            .map_err(|_| "Annotation state unavailable")?
            .get(window.label())
            .cloned();
        let annotations = editing.as_ref().map(|editing| editing.document.clone());
        let (image, error) = match editing
            .map(|editing| editing.source)
            .map(Ok)
            .unwrap_or_else(|| annotation_image_for(&window))
        {
            Ok(image) => {
                if let Some(generation) = generation {
                    let (bytes, peak) = editor_load_memory(&image)?;
                    let windows = window.state::<ImageWindows>();
                    let idle = windows
                        .editor_idle
                        .lock()
                        .map_err(|_| "Editor memory unavailable")?;
                    let already_reserved = windows.editor_view_bytes.load(Ordering::Acquire);
                    let previous_generation =
                        windows.editor_response_generation.load(Ordering::Acquire);
                    let reservation = if generation == previous_generation {
                        already_reserved
                            .max(peak.saturating_add(idle.map_or(0, |retirement| retirement.bytes)))
                    } else {
                        already_reserved.saturating_add(peak)
                    };
                    if retained_bytes(window.app_handle())?
                        .saturating_add(reservation.saturating_sub(already_reserved))
                        > pinora_core::composition::MAX_SESSION_BYTES
                    {
                        return Err("Capture memory budget exceeded".into());
                    }
                    reserve_editor_response(&windows, generation, bytes, reservation);
                }
                let response = CaptureResponse {
                    display_id: match image.source {
                        CaptureSource::Display(id) => Some(id),
                        _ => None,
                    },
                    width: image.width,
                    height: image.height,
                    png_base64: STANDARD.encode(&image.png),
                };
                (Some(response), None)
            }
            Err(error) => (None, Some(error)),
        };
        let handoff = if generation.is_some() {
            window
                .state::<ImageWindows>()
                .annotation_handoff
                .lock()
                .map_err(|_| "Annotation settings unavailable")?
                .clone()
        } else {
            None
        };
        let (preferences, warning) = handoff
            .map(|handoff| (handoff.preferences, Some(handoff.warning)))
            .unwrap_or_default();
        let (
            appearance,
            pin_background,
            thumbnail,
            thumbnail_region,
            cropped_pin,
            color_card,
            can_copy_source_text,
            gif_animation,
            pin_closed,
            pin_group_inactive,
            pin_temporarily_hidden,
            pin_selected,
        ) = if window.label().starts_with("pin-") {
            window
                .state::<ImageWindows>()
                .pins
                .lock()
                .map_err(|_| "Pin state unavailable")?
                .get(window.label())
                .map(|pin| {
                    (
                        Some(pin.appearance),
                        Some(pin.background),
                        Some(pin.thumbnail.is_some()),
                        pin.thumbnail_region(),
                        pin.is_cropped().then_some(true),
                        pin.source.color_card(),
                        matches!(&pin.source, ClipboardSource::PlainText(_)).then_some(true),
                        PinGifAnimation::from_source(&pin.source),
                        pin.closed.then_some(true),
                        pin.visibility.group_inactive.then_some(true),
                        pin.visibility.temporarily_hidden.then_some(true),
                        (pin.selected && !pin.closed).then_some(true),
                    )
                })
                .unwrap_or_default()
        } else {
            (
                None, None, None, None, None, None, None, None, None, None, None, None,
            )
        };
        // The capture gate keeps the response and its initial action on the same generation.
        Ok(Some(ImageResponse {
            initial_action: window
                .state::<ImageWindows>()
                .pending_editor_action(generation)?,
            border: crate::settings::selection_border(window.app_handle())?,
            pin_border: if window.label().starts_with("pin-") {
                Some(crate::settings::pin_border(window.app_handle())?)
            } else {
                None
            },
            pin_background,
            thumbnail,
            thumbnail_region,
            cropped_pin,
            color_card,
            can_copy_source_text,
            gif_animation,
            pin_closed,
            pin_group_inactive,
            pin_temporarily_hidden,
            pin_selected,
            appearance,
            always_on_top: if window.label().starts_with("pin-") {
                window.is_always_on_top().ok()
            } else {
                None
            },
            annotation_preferences: match preferences {
                Some(preferences) => preferences,
                None => crate::settings::annotation_preferences(window.app_handle())?,
            },
            annotation_preference_warning: warning,
            physical_pixels: cfg!(target_os = "windows"),
            layout: if window.label() == "editor" {
                *window
                    .state::<ImageWindows>()
                    .editor_layout
                    .lock()
                    .map_err(|_| "Image layout unavailable")?
            } else {
                let layout = window
                    .state::<ImageWindows>()
                    .pins
                    .lock()
                    .map_err(|_| "Pin state unavailable")?
                    .get(window.label())
                    .ok_or("贴图已经关闭。")?
                    .layout;
                if let Some(layout) = layout {
                    Some(layout)
                } else {
                    let size = window.inner_size().map_err(|error| error.to_string())?;
                    let divisor = if cfg!(target_os = "windows") {
                        1.0
                    } else {
                        window.scale_factor().map_err(|error| error.to_string())?
                    };
                    Some(image_only_layout([size.width, size.height], divisor))
                }
            },
            image_id,
            image,
            error,
            annotations,
        }))
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn image_ready(
    window: WebviewWindow,
    image_id: Option<String>,
    failed: Option<bool>,
    viewport: Option<[f64; 5]>,
) -> Result<Option<CaptureAction>, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = window.state::<CaptureState>();
        let Some(_guard) = editor_image_gate(&window, &state)? else {
            return Ok(None);
        };
        if window.label() != "editor" && !window.label().starts_with("pin-") {
            return Err("Invalid image window".into());
        }
        let windows = window.state::<ImageWindows>();
        let _close = window
            .label()
            .starts_with("pin-")
            .then(|| windows.recently_closed.lock().map_err(|_| "贴图关闭记录不可用。"))
            .transpose()?;
        #[cfg(target_os = "windows")]
        let mut reapply_pin_zoom = false;
        if window.label().starts_with("pin-") {
            let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
            let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
            #[cfg(target_os = "windows")]
            {
                // A thumbnail can move after its last resize, and an expanded toolbar
                // has a larger shell than the image area tracked by zoom.
                reapply_pin_zoom = !pin
                    .visibility
                    .keep_geometry_on_reload(pin.thumbnail.is_some(), pin.layout.is_some());
            }
            if !pin.visibility.mark_ready(failed.unwrap_or(false)) {
                return Ok(None);
            }
        }
        if window.label() == "editor" {
            let windows = window.state::<ImageWindows>();
            let visible = window.is_visible().map_err(|error| error.to_string())?;
            if !editor_can_show(
                windows.editor_generation.load(Ordering::Acquire),
                windows.editor_pending.load(Ordering::Acquire),
                visible,
            ) {
                return Ok(None);
            }
            let Some(image_id) = image_id else {
                if !window.is_visible().map_err(|error| error.to_string())? {
                    let app = window.app_handle();
                    crate::selection::dismiss(app)?;
                    let main = app
                        .get_webview_window("main")
                        .ok_or("Main window unavailable")?;
                    main.show()
                        .and_then(|()| main.set_focus())
                        .map_err(|error| error.to_string())?;
                    let _ = app.emit_to(
                        "main",
                        "pinora://window-error",
                        "无法读取截图操作栏，请从主窗口重新打开截图。",
                    );
                }
                return Err("截图状态未知，请从主窗口重新打开截图。".into());
            };
            check_editor_generation(&window, Some(&image_id))?;
            if failed.unwrap_or(false) {
                if let Some([width, height, ratio, image_width, image_height]) = viewport.filter(|values| values.iter().all(|value| value.is_finite() && *value >= 0.0)) {
                    crate::diagnostics::record(&format!("editor.viewport.failed image_id={image_id} css={width}x{height} dpr={ratio} image_css={image_width}x{image_height}"));
                }
                crate::selection::dismiss(window.app_handle())?;
            }
        }
        let shown = (|| -> Result<(), String> {
            #[cfg(target_os = "windows")]
            if window.label() == "editor" && !failed.unwrap_or(false) {
                verify_editor_bounds(&window)?;
            }
            window
                .show()
                .and_then(|()| window.set_focus())
                .map_err(|error| error.to_string())?;
            #[cfg(target_os = "windows")]
            if reapply_pin_zoom && !failed.unwrap_or(false) {
                let zoom = window
                    .state::<ImageWindows>()
                    .pins
                    .lock()
                    .map_err(|_| "Pin state unavailable")?
                    .get(window.label())
                    .map(|pin| (pin.zoom, pin.layout))
                    .ok_or("贴图已经关闭。")?;
                if zoom.1.is_none() {
                    place_physical_window(&window, zoom.0.position, zoom.0.size)?;
                }
            }
            if window.label() == "editor" && !failed.unwrap_or(false) {
                #[cfg(target_os = "windows")]
                verify_editor_bounds(&window)?;
                let deadline = std::time::Instant::now() + std::time::Duration::from_secs(2);
                while !window.is_focused().map_err(|error| error.to_string())? {
                    if std::time::Instant::now() >= deadline {
                        return Err("Could not focus the image window; retry".into());
                    }
                    std::thread::sleep(std::time::Duration::from_millis(16));
                }
            }
            Ok(())
        })();
        if let Err(error) = shown {
            if window.label() == "editor" {
                let app = window.app_handle();
                if window.hide().is_ok() {
                    let _ = retire_hidden_editor(&window);
                }
                let _ = crate::selection::dismiss(app);
                app.state::<ImageWindows>()
                    .editor_pending
                    .store(0, Ordering::Release);
                if let Some(main) = app.get_webview_window("main") {
                    let _ = main.show().and_then(|()| main.set_focus());
                    let _ = app.emit_to("main", "pinora://window-error", error.clone());
                }
            }
            return Err(error);
        }
        if window.label() == "editor" {
            // Keep the dimmed frozen desktop while the result toolbar remains open.
            let windows = window.state::<ImageWindows>();
            let generation = windows.editor_generation.load(Ordering::Acquire);
            crate::diagnostics::record(&format!("editor.shown image_id={generation}"));
            let was_pending = windows
                .editor_pending
                .compare_exchange(generation, 0, Ordering::AcqRel, Ordering::Acquire)
                .is_ok();
            if !failed.unwrap_or(false) {
                if was_pending && crate::selection::dim(window.app_handle()).is_err() {
                    let _ = crate::selection::dismiss(window.app_handle());
                }
                return Ok(windows
                    .initial_action
                    .lock()
                    .map_err(|_| "Editor action unavailable")?
                    .take());
            }
        }
        Ok(None)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[cfg(target_os = "windows")]
fn prepare_webview_bounds(window: &WebviewWindow, size: [u32; 2]) -> Result<(), String> {
    let webview: &tauri::Webview = window.as_ref();
    webview
        .set_bounds(tauri::Rect {
            position: tauri::PhysicalPosition::new(0, 0).into(),
            size: tauri::PhysicalSize::new(size[0], size[1]).into(),
        })
        .map_err(|error| error.to_string())?;
    verify_webview_bounds(window, size)
}

#[cfg(target_os = "windows")]
fn webview_client_bounds(
    window: &WebviewWindow,
) -> Result<(tauri::PhysicalPosition<i32>, tauri::PhysicalSize<u32>), String> {
    let target = window.clone();
    let (sender, receiver) = std::sync::mpsc::sync_channel(1);
    window
        .run_on_main_thread(move || {
            let result = (|| -> Result<_, String> {
                let scale = target.scale_factor().map_err(|error| error.to_string())?;
                let webview: &tauri::Webview = target.as_ref();
                let bounds = webview.bounds().map_err(|error| error.to_string())?;
                Ok((
                    bounds.position.to_physical(scale),
                    bounds.size.to_physical(scale),
                ))
            })();
            let _ = sender.send(result);
        })
        .map_err(|error| error.to_string())?;
    receiver
        .recv_timeout(std::time::Duration::from_secs(2))
        .map_err(|_| "Image WebView bounds query timed out; retry".to_string())?
}

#[cfg(target_os = "windows")]
fn verify_webview_bounds(window: &WebviewWindow, size: [u32; 2]) -> Result<(), String> {
    let expected = Rect {
        x: 0,
        y: 0,
        width: size[0],
        height: size[1],
    };
    let mut observed = ([0, 0], [0, 0]);
    let result = crate::selection::selection_poll::wait_for_window_bounds(
        std::time::Duration::from_secs(2),
        || {
            let (position, actual) = webview_client_bounds(window)?;
            observed = ([position.x, position.y], [actual.width, actual.height]);
            Ok(pinora_core::selection::matches_window_bounds(
                expected, observed.0, observed.1, 1.0,
            ))
        },
    );
    crate::diagnostics::record(&format!(
        "image.viewport.native.checked window={} expected={}x{} origin={},{} actual={}x{} ok={}",
        window.label(),
        size[0],
        size[1],
        observed.0[0],
        observed.0[1],
        observed.1[0],
        observed.1[1],
        result.is_ok()
    ));
    result.map(|_| ()).map_err(|error| {
        format!(
            "截图视图原生边界校验失败：{error} expected={}x{} actual={},{} {}x{}",
            size[0], size[1], observed.0[0], observed.0[1], observed.1[0], observed.1[1]
        )
    })
}

#[cfg(target_os = "windows")]
fn verify_editor_bounds(window: &WebviewWindow) -> Result<(), String> {
    let layout = window
        .state::<ImageWindows>()
        .editor_layout
        .lock()
        .map_err(|_| "Image layout unavailable")?
        .ok_or("Image layout unavailable")?;
    crate::selection::verify_window_bounds(
        window,
        Rect {
            x: layout.window[0].round() as i64,
            y: layout.window[1].round() as i64,
            width: layout.window[2].round() as u32,
            height: layout.window[3].round() as u32,
        },
    )?;
    verify_webview_bounds(
        window,
        [
            layout.window[2].round() as u32,
            layout.window[3].round() as u32,
        ],
    )
}

pub(crate) fn check_editor_generation(
    window: &WebviewWindow,
    image_id: Option<&str>,
) -> Result<(), String> {
    let generation = window
        .state::<ImageWindows>()
        .editor_generation
        .load(Ordering::Acquire);
    validate_editor_generation(generation, image_id)
}

fn validate_editor_generation(generation: u64, image_id: Option<&str>) -> Result<(), String> {
    if image_id.and_then(|id| id.parse::<u64>().ok()) == Some(generation) {
        Ok(())
    } else {
        Err("截图已更新，请等待图片加载后重试。".into())
    }
}

#[cfg(test)]
mod tests {
    use super::{
        check_color_card_annotations, check_pin_source_text_identity, complete_clipboard_pin,
        crop_captured_image, cropped_pin_zoom, decode_annotated_color_card, encode_color_card,
        encode_pin_crop_replacement, image_only_layout, parse_pin_transform_request,
        parse_pin_zoom_request, reserve_editor_response, settle_editor_view, thumbnail_pixel_limit,
        thumbnail_zoom_percent, validate_editor_generation, watchdog_should_restore, Arc,
        CaptureAction, CaptureSource, ClipboardSource, EditorRetirement, ImageAppearance,
        ImageTransform, ImageWindows, NonZeroU64, Ordering, Pin, PinBackground,
        PinColorCardRequest, PinColorCardResponse, PinThumbnail, PinTransformRequest,
        PinTransformResponse, PinVisibility, PinZoomRequest, PixelRect, RegionPinThumbnail,
        ThumbnailRequest, WholePinThumbnail, STANDARD,
    };
    use base64::Engine;
    use pinora_core::config::{
        DEFAULT_PIN_THUMBNAIL_SIZE, MAX_PIN_THUMBNAIL_SIZE, MIN_PIN_THUMBNAIL_SIZE,
    };

    #[test]
    fn animated_pin_delivers_and_outputs_only_checked_frames() {
        use pinora_core::{
            capture::CapturedImage,
            image_import::{GifAnimation, GifAnimationFrame},
            window::PinZoom,
        };

        let image = |rgba: [u8; 4]| {
            Arc::new(CapturedImage {
                source: CaptureSource::Desktop,
                width: 1,
                height: 1,
                png: pinora_core::output::encode_preview_png(&rgba, 1, 1, 0).unwrap(),
            })
        };
        let poster = image([0, 0, 255, 255]);
        let second = image([255, 0, 0, 255]);
        let mut pin = Pin {
            closed: false,
            selected: false,
            group_id: 0,
            snap: true,
            visibility: PinVisibility {
                ready: true,
                hidden: false,
                group_inactive: false,
                temporarily_hidden: false,
                preview_failed: false,
            },
            click_through: true,
            image: poster.clone(),
            source: ClipboardSource::AnimatedGif(Arc::new(GifAnimation {
                first_delay_ms: 40,
                repeat: Some(1),
                frames: vec![GifAnimationFrame {
                    image: second.clone(),
                    delay_ms: 80,
                }],
                original_gif: Vec::new(),
            })),
            background: PinBackground::CheckerboardDark,
            appearance: ImageAppearance::default(),
            transformed: None,
            crop_revision: 0,
            zoom: PinZoom::new([0, 0], [1, 1], [1, 1]).unwrap(),
            thumbnail: None,
            layout: None,
            close_request: None,
            gif_delivery: Default::default(),
        };
        assert!(pin.require_still_frame().is_err());
        assert!(pin.gif_output_frame(0).is_err());
        assert!(super::prepare_gif_frame(&mut pin, 1, true).is_err());
        let frame = super::prepare_gif_frame(&mut pin, 1, false)
            .unwrap()
            .gif_frame
            .unwrap();
        assert_eq!(frame.delay_ms, 80);
        assert_eq!(STANDARD.decode(frame.png_base64).unwrap(), second.png);
        assert!(Arc::ptr_eq(pin.rendered_image(), &poster));
        pin.click_through = false;
        assert!(pin.gif_output_frame(1).is_err());
        pin.gif_delivery.finish_page_load();
        assert!(super::prepare_gif_frame(&mut pin, 0, false).is_err());
        pin.gif_delivery.acknowledge(frame.token + 1);
        assert!(super::prepare_gif_frame(&mut pin, 0, false).is_err());
        pin.gif_delivery.acknowledge(frame.token);
        assert!(super::prepare_gif_frame(&mut pin, 2, false).is_err());
        let pre_reload = super::prepare_gif_frame(&mut pin, 0, false)
            .unwrap()
            .gif_frame
            .unwrap();
        pin.gif_delivery.finish_page_load();
        let post_reload = super::prepare_gif_frame(&mut pin, 0, false)
            .unwrap()
            .gif_frame
            .unwrap();
        assert_ne!(pre_reload.token, post_reload.token);
        pin.gif_delivery.acknowledge(pre_reload.token);
        assert!(super::prepare_gif_frame(&mut pin, 0, false).is_err());
        pin.gif_delivery.acknowledge(post_reload.token);
        assert!(Arc::ptr_eq(&pin.gif_output_frame(0).unwrap(), &poster));
        assert!(Arc::ptr_eq(&pin.gif_output_frame(1).unwrap(), &second));
        assert!(pin.gif_output_frame(2).is_err());
        assert!(Arc::ptr_eq(pin.rendered_image(), &poster));

        let frozen = super::prepare_gif_frame(&mut pin, 1, true)
            .unwrap()
            .gif_frame
            .unwrap();
        assert!(pin.require_still_frame().is_ok());
        assert!(Arc::ptr_eq(pin.rendered_image(), &second));
        assert!(pin.gif_delivery.retained_bytes() > 0);
        pin.gif_delivery.acknowledge(frame.token);
        assert!(pin.gif_delivery.retained_bytes() > 0);
        pin.gif_delivery.acknowledge(frozen.token);
        assert_eq!(pin.gif_delivery.retained_bytes(), 0);
        assert!(super::prepare_gif_frame(&mut pin, 0, false).is_err());
        assert!(pin.gif_output_frame(0).is_err());
        pin.closed = true;
        assert!(pin.require_still_frame().is_err());
        assert!(!pin.ready_for_update());
        let mut pins = std::collections::HashMap::from([("pin-1".to_string(), pin)]);
        assert_eq!(super::active_pin_count(&pins), 0);
        pins.get_mut("pin-1").unwrap().closed = false;
        assert_eq!(super::active_pin_count(&pins), 1);
    }

    #[test]
    fn gif_frame_requests_require_the_invoking_pin_identity() {
        assert!(super::check_gif_pin_identity("pin-5", Some("pin-5")).is_ok());
        for label in ["main", "editor", "pin-6"] {
            assert!(super::check_gif_pin_identity(label, Some("pin-5")).is_err());
        }
        assert!(super::check_gif_pin_identity("pin-5", None).is_err());
    }

    #[test]
    fn clipboard_remembers_only_successful_pastes_and_keeps_the_file_stamp_separate() {
        let windows = ImageWindows::default();
        let stamps = || {
            (
                windows.clipboard_file_generation.load(Ordering::Relaxed),
                windows.clipboard_paste_generation.load(Ordering::Relaxed),
            )
        };
        let file = NonZeroU64::new(7);
        let paste = NonZeroU64::new(8);
        assert_eq!(stamps(), (0, 0));
        complete_clipboard_pin(&windows, file, paste, Err("pin failed".into())).unwrap_err();
        assert_eq!(stamps(), (0, 0));
        complete_clipboard_pin(&windows, file, paste, Ok(())).unwrap();
        assert_eq!(stamps(), (7, 8));
        complete_clipboard_pin(&windows, NonZeroU64::new(9), None, Err("pin failed".into()))
            .unwrap_err();
        assert_eq!(stamps(), (7, 8));
        complete_clipboard_pin(&windows, None, None, Ok(())).unwrap();
        assert_eq!(stamps(), (7, 0));
    }

    #[test]
    fn thumbnail_saved_size_follows_current_orientation_axes() {
        let saved = WholePinThumbnail {
            size: [501, 303],
            swaps_axes: false,
        };
        assert_eq!(saved.size_for_orientation(false), [501, 303]);
        assert_eq!(saved.size_for_orientation(true), [303, 501]);

        let saved_after_rotation = WholePinThumbnail {
            size: [303, 501],
            swaps_axes: true,
        };
        assert_eq!(saved_after_rotation.size_for_orientation(false), [501, 303]);
        assert_eq!(saved_after_rotation.size_for_orientation(true), [303, 501]);
    }

    #[test]
    fn regional_thumbnail_request_requires_a_single_mode_and_the_current_pin_identity() {
        let region = PixelRect {
            x: 12,
            y: 8,
            width: 33,
            height: 11,
        };
        assert_eq!(
            parse_pin_zoom_request("pin-4", None, None, None, Some(region), Some("pin-4")),
            Ok(PinZoomRequest::Thumbnail(ThumbnailRequest::Region(region)))
        );
        assert_eq!(
            parse_pin_zoom_request("pin-4", None, None, Some(false), None, None),
            Ok(PinZoomRequest::Thumbnail(ThumbnailRequest::Whole(false)))
        );
        for image_id in [None, Some("pin-2"), Some("editor")] {
            assert!(
                parse_pin_zoom_request("pin-4", None, None, None, Some(region), image_id).is_err()
            );
        }
        assert!(
            parse_pin_zoom_request("editor", None, None, None, Some(region), Some("editor"))
                .is_err()
        );
        for (factor, percent, whole) in [
            (Some(1.1), None, None),
            (None, Some(50.0), None),
            (None, None, Some(true)),
            (None, None, Some(false)),
        ] {
            assert!(parse_pin_zoom_request(
                "pin-4",
                factor,
                percent,
                whole,
                Some(region),
                Some("pin-4"),
            )
            .is_err());
        }
    }

    #[test]
    fn regional_thumbnail_reports_the_display_scale_against_its_crop() {
        let region = PixelRect {
            x: 10,
            y: 20,
            width: 30,
            height: 40,
        };
        let thumbnail = PinThumbnail::Region(RegionPinThumbnail {
            region,
            full_size: [45, 50],
            thumbnail_size: [15, 20],
            region_offset: [5, 10],
        });
        assert_eq!(thumbnail.region(), Some(region));
        assert_eq!(
            thumbnail_zoom_percent([15, 20], [90, 100], Some(thumbnail)),
            50.0
        );
    }

    #[test]
    fn thumbnail_limit_uses_physical_pixels_for_current_scale() {
        for (logical, scale, expected) in [
            (DEFAULT_PIN_THUMBNAIL_SIZE, 1.0, 160),
            (DEFAULT_PIN_THUMBNAIL_SIZE, 1.25, 200),
            (DEFAULT_PIN_THUMBNAIL_SIZE, 1.333, 213),
            (DEFAULT_PIN_THUMBNAIL_SIZE, 2.0, 320),
            (MIN_PIN_THUMBNAIL_SIZE, 1.333, 42),
            (MAX_PIN_THUMBNAIL_SIZE, 1.25, 1280),
            (MIN_PIN_THUMBNAIL_SIZE, 0.001, 1),
        ] {
            assert_eq!(thumbnail_pixel_limit(logical, scale).unwrap(), expected);
        }
        for invalid in [0.0, -1.0, f64::NAN, f64::INFINITY] {
            assert!(thumbnail_pixel_limit(DEFAULT_PIN_THUMBNAIL_SIZE, invalid).is_err());
        }
    }

    #[test]
    fn only_ready_thumbnails_or_open_toolbars_keep_live_geometry_on_reload() {
        let mut pin = PinVisibility::default();
        assert!(!pin.keep_geometry_on_reload(false, false));
        assert!(!pin.keep_geometry_on_reload(true, false));
        assert!(!pin.keep_geometry_on_reload(false, true));

        assert!(pin.mark_ready(false));
        assert!(!pin.keep_geometry_on_reload(false, false));
        assert!(pin.keep_geometry_on_reload(true, false));
        assert!(pin.keep_geometry_on_reload(false, true));
    }

    #[test]
    fn crop_requires_an_exclusive_request_bound_to_the_calling_pin() {
        let region = PixelRect {
            x: 1,
            y: 2,
            width: 3,
            height: 4,
        };
        assert!(matches!(
            parse_pin_transform_request("pin-1", None, Some(region), None, None, Some("pin-1")),
            Ok(PinTransformRequest::Crop(rect)) if rect == region
        ));
        for image_id in [None, Some("pin-2"), Some("editor")] {
            assert!(
                parse_pin_transform_request("pin-1", None, Some(region), None, None, image_id)
                    .is_err()
            );
        }
        assert!(parse_pin_transform_request(
            "editor",
            None,
            Some(region),
            None,
            None,
            Some("editor")
        )
        .is_err());
        assert!(parse_pin_transform_request(
            "pin-1",
            Some(ImageTransform::Reset),
            Some(region),
            None,
            None,
            Some("pin-1")
        )
        .is_err());
        assert!(
            parse_pin_transform_request("pin-1", None, None, None, None, Some("pin-1")).is_err()
        );
        assert!(matches!(
            parse_pin_transform_request(
                "pin-1",
                Some(ImageTransform::Reset),
                None,
                None,
                None,
                None
            ),
            Ok(PinTransformRequest::Appearance(ImageTransform::Reset))
        ));
    }

    #[test]
    fn in_place_crop_requires_an_exclusive_true_request_for_the_calling_pin() {
        assert!(matches!(
            parse_pin_transform_request("pin-1", None, None, Some(true), None, Some("pin-1")),
            Ok(PinTransformRequest::CropThumbnail)
        ));
        for (label, flag, id) in [
            ("pin-1", Some(false), Some("pin-1")),
            ("pin-1", Some(true), Some("pin-2")),
            ("pin-1", Some(true), None),
            ("editor", Some(true), Some("editor")),
        ] {
            assert!(parse_pin_transform_request(label, None, None, flag, None, id).is_err());
        }
        let region = PixelRect {
            x: 0,
            y: 0,
            width: 1,
            height: 1,
        };
        let color_card = PinColorCardRequest {
            rgb: [1, 2, 3],
            annotated_png_base64: None,
        };
        for (action, crop, color_card) in [
            (Some(ImageTransform::Reset), None, None),
            (None, Some(region), None),
            (None, None, Some(color_card)),
        ] {
            assert!(parse_pin_transform_request(
                "pin-1",
                action,
                crop,
                Some(true),
                color_card,
                Some("pin-1"),
            )
            .is_err());
        }
    }

    #[test]
    fn copy_source_text_requires_exact_calling_pin_identity() {
        assert!(check_pin_source_text_identity("pin-7", Some("pin-7")).is_ok());
        assert!(check_pin_source_text_identity("pin-7", Some("pin-8")).is_err());
        assert!(check_pin_source_text_identity("pin-7", None).is_err());
        for label in ["main", "editor", "selection"] {
            assert!(check_pin_source_text_identity(label, Some(label)).is_err());
        }
    }

    #[test]
    fn in_place_crop_keeps_composed_roi_pixels_and_live_view_state() {
        use pinora_core::{
            composition::MAX_SESSION_BYTES,
            output::{decode_captured_pixels, encode_preview},
        };
        let rgba = (1..=6).flat_map(|n| [n, n * 2, n * 3, n * 10]).collect();
        let image = Arc::new(encode_preview(CaptureSource::Region, 3, 2, rgba, 0).unwrap());
        let appearance = ImageAppearance::default()
            .transformed(ImageTransform::RotateClockwise)
            .transformed(ImageTransform::ToggleInvert);
        let source = Arc::new(appearance.apply(&image, 0).unwrap());
        let region = PixelRect {
            x: 1,
            y: 1,
            width: 1,
            height: 2,
        };
        let mut layout = image_only_layout([5, 10], 1.25);
        layout.image[0] = 13.0 / 1.25;
        layout.image[1] = 4.0 / 1.25;
        let display = cropped_pin_zoom([-36, 10], [24, 18], Some(layout), 1.25, [1, 2]).unwrap();
        assert!(cropped_pin_zoom([-36, 10], [13, 18], Some(layout), 1.25, [1, 2]).is_err());
        assert!(cropped_pin_zoom([-36, 10], [0, 18], None, 1.25, [1, 2]).is_err());
        let original_text = Arc::<str>::from("  原文\r\n文字 😀  ");
        let mut pin = Pin {
            closed: false,
            selected: false,
            group_id: 0,
            snap: true,
            visibility: PinVisibility {
                hidden: false,
                group_inactive: false,
                temporarily_hidden: false,
                ready: true,
                preview_failed: false,
            },
            click_through: false,
            image: image.clone(),
            source: ClipboardSource::PlainText(original_text.clone()),
            background: PinBackground::CheckerboardDark,
            appearance,
            transformed: Some(source.clone()),
            crop_revision: 0,
            zoom: display,
            thumbnail: Some(PinThumbnail::Whole(WholePinThumbnail {
                size: [10, 15],
                swaps_axes: true,
            })),
            layout: Some(layout),
            close_request: None,
            gif_delivery: Default::default(),
        };
        assert!(pin.region_for_in_place_crop().is_err());
        assert!(Arc::ptr_eq(
            &original_text,
            &pin.copyable_source_text().unwrap()
        ));
        assert!(pin.source.retained_source_bytes() >= original_text.len() as u64);
        pin.thumbnail = Some(PinThumbnail::Region(RegionPinThumbnail {
            region,
            full_size: [10, 15],
            thumbnail_size: [5, 10],
            region_offset: [5, 5],
        }));
        assert!(Arc::ptr_eq(
            &original_text,
            &pin.copyable_source_text().unwrap()
        ));
        pin.click_through = true;
        assert!(pin.copyable_source_text().is_err());
        pin.click_through = false;
        let cropped = Arc::new(crop_captured_image(pin.rendered_image(), region, 0).unwrap());
        assert!(encode_pin_crop_replacement(&cropped, MAX_SESSION_BYTES).is_err());
        let replacement = encode_pin_crop_replacement(&cropped, 0).unwrap();
        let wire = serde_json::to_value(&replacement).unwrap();
        assert_eq!(wire["width"], 1);
        assert_eq!(wire["height"], 2);
        let png = STANDARD
            .decode(wire["pngBase64"].as_str().unwrap())
            .unwrap();
        let expected_pixels = [253, 251, 249, 20, 252, 249, 246, 30];
        assert_eq!(decode_captured_pixels(&png, 1, 2).unwrap(), expected_pixels);
        assert!(pin
            .commit_cropped_thumbnail(&image, region, cropped.clone(), display)
            .is_err());
        pin.visibility.hidden = true;
        assert!(pin.copyable_source_text().is_err());
        assert!(pin
            .commit_cropped_thumbnail(&source, region, cropped.clone(), display)
            .is_err());
        assert_eq!(pin.thumbnail_region(), Some(region));
        assert!(Arc::ptr_eq(pin.rendered_image(), &source));
        assert_eq!(pin.crop_revision, 0);
        pin.visibility.hidden = false;
        assert!(Arc::ptr_eq(
            &original_text,
            &pin.copyable_source_text().unwrap()
        ));
        pin.commit_cropped_thumbnail(&source, region, cropped.clone(), display)
            .unwrap();
        assert!(Arc::ptr_eq(pin.rendered_image(), &cropped));
        assert_eq!(pin.crop_revision, 1);
        assert_eq!(pin.appearance, ImageAppearance::default());
        assert!(pin.thumbnail.is_none() && pin.transformed.is_none());
        assert!(matches!(&pin.source, ClipboardSource::Image));
        assert!(pin.copyable_source_text().is_err());
        assert_eq!(pin.source.retained_source_bytes(), 0);
        assert_eq!(pin.zoom.position, [-23, 14]);
        assert_eq!(pin.zoom.size, [5, 10]);
        assert_eq!(pin.layout.unwrap().image, layout.image);
        assert_eq!(pin.background, PinBackground::CheckerboardDark);
        assert!(pin.snap && pin.ready_for_update());
        assert!(pin
            .visibility
            .keep_geometry_on_reload(pin.thumbnail.is_some(), pin.layout.is_some()));
    }

    #[test]
    fn appearance_response_keeps_its_wire_shape_and_crop_success_is_null() {
        let response = PinTransformResponse {
            appearance: ImageAppearance::default(),
            layout: None,
            color_card: None,
            replacement: None,
            gif_frame: None,
        };
        assert_eq!(
            serde_json::to_value(Some(&response)).unwrap(),
            serde_json::to_value(&response).unwrap()
        );
        assert!(serde_json::to_value(&response)
            .unwrap()
            .get("colorCard")
            .is_none());
        assert!(serde_json::to_value(&response)
            .unwrap()
            .get("replacement")
            .is_none());
        assert!(serde_json::to_value(None::<PinTransformResponse>)
            .unwrap()
            .is_null());
    }

    #[test]
    fn color_card_requires_exclusive_own_pin_request_and_strict_rgb() {
        use serde_json::{from_value, json};

        let create = || from_value::<PinColorCardRequest>(json!({"rgb":[1, 2, 3]})).unwrap();
        assert!(matches!(
            parse_pin_transform_request("pin-1", None, None, None, Some(create()), Some("pin-1")),
            Ok(PinTransformRequest::ColorCard(card))
                if card.rgb == [1, 2, 3] && card.annotated_png_base64.is_none()
        ));
        for (label, image_id) in [
            ("pin-1", None),
            ("pin-1", Some("pin-2")),
            ("main", Some("main")),
        ] {
            assert!(
                parse_pin_transform_request(label, None, None, None, Some(create()), image_id)
                    .is_err()
            );
        }
        let region = PixelRect {
            x: 1,
            y: 2,
            width: 3,
            height: 4,
        };
        for (action, crop) in [(Some(ImageTransform::Reset), None), (None, Some(region))] {
            assert!(parse_pin_transform_request(
                "pin-1",
                action,
                crop,
                None,
                Some(create()),
                Some("pin-1")
            )
            .is_err());
        }
        for invalid in [
            json!([1, 2]),
            json!([1, 2, 3, 4]),
            json!([0, 255, 256]),
            json!([0, -1, 255]),
            json!([0, 1.5, 255]),
            json!(["1", 2, 3]),
        ] {
            assert!(from_value::<PinColorCardRequest>(json!({"rgb":invalid})).is_err());
        }
        assert!(from_value::<PinColorCardRequest>(
            json!({"rgb":[0, 128, 255],"annotatedPngBase64":12})
        )
        .is_err());
        assert!(
            from_value::<PinColorCardRequest>(json!({"rgb":[0, 128, 255],"imageId":"pin-2"}))
                .is_err()
        );

        let encoded = serde_json::to_value(PinTransformResponse {
            appearance: ImageAppearance::default(),
            layout: None,
            color_card: Some(PinColorCardResponse {
                rgb: [1, 2, 3],
                png_base64: "AAAA".into(),
            }),
            replacement: None,
            gif_frame: None,
        })
        .unwrap();
        assert_eq!(
            encoded["colorCard"],
            json!({"rgb":[1, 2, 3], "pngBase64":"AAAA"})
        );
    }

    #[test]
    fn color_card_annotations_require_matching_source_size_and_budget() {
        use pinora_core::{composition::MAX_SESSION_BYTES, output::encode_preview_png};

        for (has_annotations, has_rendered_png) in
            [(true, true), (true, false), (false, true), (false, false)]
        {
            assert_eq!(
                check_color_card_annotations(has_annotations, has_rendered_png).is_ok(),
                has_annotations == has_rendered_png,
            );
        }
        let source = encode_color_card([10, 20, 30], 0).unwrap();
        let annotated = encode_color_card([40, 50, 60], 0).unwrap();
        let encoded = STANDARD.encode(&annotated.png);
        let rendered = decode_annotated_color_card(&source, encoded.clone(), 0).unwrap();
        assert_eq!((rendered.width, rendered.height), (160, 100));
        assert_eq!(rendered.png, annotated.png);
        assert_ne!(rendered.png, source.png);
        assert!(decode_annotated_color_card(&source, encoded, MAX_SESSION_BYTES).is_err());
        let wrong_size = encode_preview_png(&[0, 0, 0, 255], 1, 1, 0).unwrap();
        for invalid in [
            STANDARD.encode(wrong_size),
            STANDARD.encode(b"not PNG"),
            "invalid!".into(),
        ] {
            assert!(decode_annotated_color_card(&source, invalid, 0).is_err());
        }
    }

    #[test]
    fn hide_all_suppresses_pending_pins_until_they_are_restored_and_ready() {
        let mut pin = PinVisibility::default();
        let mut effects = Vec::new();
        let mut apply = |hidden| {
            effects.push(hidden);
            Ok::<(), ()>(())
        };

        pin.set_hidden(true, &mut apply).unwrap();
        assert!(!pin.mark_ready(false));
        pin.set_hidden(false, &mut apply).unwrap();
        assert_eq!(effects, vec![true, false]);

        let mut pin = PinVisibility::default();
        pin.set_hidden(true, |_| Ok::<(), ()>(())).unwrap();
        pin.set_hidden(false, |_| -> Result<(), ()> {
            panic!("pending pin may only be shown after it is ready")
        })
        .unwrap();
        assert!(pin.mark_ready(false));
    }

    #[test]
    fn temporary_hiding_targets_only_open_visible_group_peers() {
        let image = Arc::new(encode_color_card([20, 40, 60], 0).unwrap());
        let pin = |group_id, ready, hidden| Pin {
            closed: false,
            selected: false,
            group_id,
            snap: true,
            visibility: PinVisibility {
                ready,
                hidden,
                ..PinVisibility::default()
            },
            click_through: false,
            image: image.clone(),
            source: ClipboardSource::Image,
            background: PinBackground::CheckerboardDark,
            appearance: ImageAppearance::default(),
            transformed: None,
            crop_revision: 0,
            zoom: super::PinZoom::new([0, 0], [160, 100], [160, 100]).unwrap(),
            thumbnail: None,
            layout: None,
            close_request: None,
            gif_delivery: Default::default(),
        };
        let mut pins = std::collections::HashMap::from([
            ("pin-1".to_owned(), pin(1, true, false)),
            ("pin-2".to_owned(), pin(1, true, false)),
            ("pin-3".to_owned(), pin(1, true, true)),
            ("pin-4".to_owned(), pin(1, false, false)),
            ("pin-5".to_owned(), pin(2, true, false)),
        ]);
        pins.get_mut("pin-2").unwrap().click_through = true;
        let hide_targets = pins
            .iter()
            .filter(|(label, pin)| {
                super::temporary_pin_target(
                    label,
                    pin,
                    1,
                    super::TemporaryPinAction::HideOthers("pin-1"),
                ) == Some(true)
            })
            .map(|(label, _)| label.as_str())
            .collect::<Vec<_>>();
        assert_eq!(hide_targets, vec!["pin-2"]);

        let selected = super::TemporaryPinAction::ShowSelected("pin-1");
        assert!(selected.validate_caller(&pins, 1).is_err());
        for label in ["pin-1", "pin-2", "pin-3", "pin-5"] {
            pins.get_mut(label).unwrap().selected = true;
        }
        assert!(selected.validate_caller(&pins, 1).is_ok());
        assert_eq!(
            super::temporary_pin_target("pin-1", &pins["pin-1"], 1, selected),
            None
        );
        assert_eq!(
            super::temporary_pin_target("pin-2", &pins["pin-2"], 1, selected),
            Some(true)
        );
        pins.get_mut("pin-2").unwrap().click_through = false;
        assert_eq!(
            super::temporary_pin_target("pin-2", &pins["pin-2"], 1, selected),
            None
        );
        pins.get_mut("pin-2").unwrap().click_through = true;

        let peer = pins.get_mut("pin-2").unwrap();
        peer.visibility.temporarily_hidden = true;
        assert!(peer.require_open().is_err());
        assert!(peer.require_open_in_group().is_ok());
        assert!(!peer.visibility.mark_ready(false));
        peer.visibility.group_inactive = true;
        assert_eq!(
            super::temporary_pin_target("pin-2", peer, 1, super::TemporaryPinAction::Restore),
            Some(false)
        );
        assert!(peer.click_through);
        let mut cleared = super::clear_group_pin_selection(&mut pins, 1);
        cleared.sort();
        assert_eq!(cleared, ["pin-1", "pin-2", "pin-3"]);
        assert!(pins["pin-5"].selected);
        for label in ["pin-1", "pin-4"] {
            pins.get_mut(label).unwrap().closed = true;
        }
        assert!(!super::can_auto_restore_temporary_pins(&pins, 1));
        pins.get_mut("pin-3").unwrap().closed = true;
        assert!(super::can_auto_restore_temporary_pins(&pins, 1));
        assert!(!super::can_auto_restore_temporary_pins(&pins, 2));
        pins.insert("pin-6".to_owned(), pin(1, true, false));
        assert!(!super::can_auto_restore_temporary_pins(&pins, 1));
        let second = pins.get_mut("pin-6").unwrap();
        second.visibility.temporarily_hidden = true;
        second.close_request = Some(Arc::new(super::AtomicBool::new(false)));
        assert!(!super::can_auto_restore_temporary_pins(&pins, 1));
        pins.get_mut("pin-6").unwrap().close_request = None;
        assert!(super::can_auto_restore_temporary_pins(&pins, 1));
    }

    #[test]
    fn an_unready_or_failed_preview_is_never_cached_as_a_recent_close() {
        let mut pin = PinVisibility::default();
        assert!(!pin.can_recover());
        assert!(pin.mark_ready(true));
        assert!(!pin.can_recover());
        assert!(pin.mark_ready(false));
        assert!(pin.can_recover());
    }

    #[test]
    fn same_generation_does_not_authorize_another_suspension() {
        let windows = ImageWindows::default();
        windows.editor_generation.store(7, Ordering::Release);
        windows.suspension_id.store(1, Ordering::Release);
        windows.editor_suspended.store(7, Ordering::Release);
        assert!(windows.suspension_matches(Some(1)));
        windows.editor_suspended.store(0, Ordering::Release);
        assert!(!windows.suspension_matches(Some(1)));
        windows.suspension_id.store(2, Ordering::Release);
        windows.editor_suspended.store(7, Ordering::Release);
        assert!(!windows.suspension_matches(Some(1)));
        assert!(windows.suspension_matches(Some(2)));
        windows.editor_generation.store(8, Ordering::Release);
        assert!(!windows.suspension_matches(Some(2)));
    }

    #[test]
    fn initial_action_can_be_read_before_focus_without_consuming_it() {
        let windows = ImageWindows::default();
        assert_eq!(windows.pending_editor_action(Some(0)).unwrap(), None);
        *windows.initial_action.lock().unwrap() = Some(CaptureAction::Step);
        windows.editor_pending.store(2, Ordering::Release);
        assert_eq!(windows.pending_editor_action(None).unwrap(), None);
        assert_eq!(windows.pending_editor_action(Some(1)).unwrap(), None);
        assert_eq!(
            windows.pending_editor_action(Some(2)).unwrap(),
            Some(CaptureAction::Step)
        );
        assert_eq!(
            windows.initial_action.lock().unwrap().take(),
            Some(CaptureAction::Step)
        );
        windows.editor_pending.store(0, Ordering::Release);
        assert_eq!(windows.pending_editor_action(Some(2)).unwrap(), None);
    }

    #[test]
    fn pending_editor_preserves_peak_until_the_response_is_consumed() {
        let windows = ImageWindows::default();
        windows.editor_generation.store(2, Ordering::Release);
        {
            let mut idle = windows.editor_idle.lock().unwrap();
            *idle = Some(EditorRetirement {
                generation: 2,
                bytes: 12,
                reload_on_release: false,
            });
            reserve_editor_response(&windows, 2, 40, 52);
        }
        settle_editor_view(&windows, 2).unwrap();
        assert_eq!(windows.editor_view_bytes.load(Ordering::Acquire), 52);
        {
            let _idle = windows.editor_idle.lock().unwrap();
            reserve_editor_response(&windows, 2, 24, 52);
        }
        settle_editor_view(&windows, 1).unwrap();
        assert_eq!(windows.editor_view_bytes.load(Ordering::Acquire), 52);
        settle_editor_view(&windows, 2).unwrap();
        assert_eq!(windows.editor_view_bytes.load(Ordering::Acquire), 36);
    }

    #[test]
    fn stale_editor_generation_cannot_close_or_show_new_image() {
        assert!(validate_editor_generation(2, Some("2")).is_ok());
        assert!(validate_editor_generation(2, Some("1")).is_err());
        assert!(validate_editor_generation(2, Some("invalid")).is_err());
        assert!(validate_editor_generation(2, None).is_err());
    }

    #[test]
    fn watchdog_restores_only_its_unready_generation() {
        assert!(watchdog_should_restore(3, 3, 3, false, false));
        assert!(!watchdog_should_restore(3, 4, 4, false, false));
        assert!(!watchdog_should_restore(3, 0, 3, false, false));
        assert!(!watchdog_should_restore(3, 3, 3, true, false));
        assert!(!watchdog_should_restore(3, 3, 3, false, true));
    }
}

pub(crate) fn editor_image_id(window: &WebviewWindow) -> String {
    window
        .state::<ImageWindows>()
        .editor_generation
        .load(Ordering::Acquire)
        .to_string()
}

pub(crate) fn has_editor_annotations(window: &WebviewWindow) -> Result<bool, String> {
    Ok(window
        .state::<ImageWindows>()
        .documents
        .lock()
        .map_err(|_| "Annotation state unavailable")?
        .contains_key("editor"))
}

fn hide_editor(window: &WebviewWindow, restore_main: bool) -> Result<(), String> {
    crate::selection::dismiss(window.app_handle())?;
    if restore_main {
        crate::lifecycle::restore_without_tray(window.app_handle())?;
    }
    window.hide().map_err(|error| error.to_string())?;
    window
        .state::<CaptureState>()
        .annotations_editing
        .store(false, Ordering::Release);
    let windows = window.state::<ImageWindows>();
    let generation = windows.editor_generation.load(Ordering::Acquire);
    let _ =
        windows
            .editor_pending
            .compare_exchange(generation, 0, Ordering::AcqRel, Ordering::Acquire);
    Ok(())
}

pub(crate) fn finish_editor(window: &WebviewWindow) -> Result<(), String> {
    hide_editor(window, true)?;
    retire_hidden_editor(window)?;
    report_editor_annotation_warning(window);
    Ok(())
}

fn report_editor_annotation_warning(window: &WebviewWindow) {
    let app = window.app_handle();
    let state = app.state::<ImageWindows>();
    let warning = state
        .annotation_handoff
        .lock()
        .ok()
        .and_then(|mut handoff| handoff.take());
    if let Some(handoff) = warning {
        let _ = app.emit_to("main", "pinora://window-error", handoff.warning);
        crate::lifecycle::show_main(app, false);
    }
}

pub(crate) fn suspend_editor(
    window: &WebviewWindow,
    id: u64,
    receipt: Option<crate::recent::ArchiveReceipt>,
) -> Result<(), String> {
    let windows = window.state::<ImageWindows>();
    let mut archive = windows
        .suspended_archive
        .lock()
        .map_err(|_| "截图状态不可用。")?;
    let was_editing = window
        .state::<CaptureState>()
        .annotations_editing
        .load(Ordering::Acquire);
    hide_editor(window, false)?;
    *archive = receipt;
    windows
        .suspended_editing
        .store(was_editing, Ordering::Release);
    windows.suspension_id.store(id, Ordering::Release);
    windows.editor_suspended.store(
        windows.editor_generation.load(Ordering::Acquire),
        Ordering::Release,
    );
    Ok(())
}

fn editor_is_suspended(app: &AppHandle) -> bool {
    app.state::<ImageWindows>().suspension_matches(None)
}

pub(crate) fn editor_suspension_matches(app: &AppHandle, id: u64) -> bool {
    app.state::<ImageWindows>().suspension_matches(Some(id))
}

pub(crate) fn check_suspended_archive(app: &AppHandle) -> Result<(), String> {
    if !editor_is_suspended(app) {
        return Ok(());
    }
    let windows = app.state::<ImageWindows>();
    let archive = windows
        .suspended_archive
        .lock()
        .map_err(|_| "截图状态不可用。")?;
    if let Some(receipt) = archive.as_ref() {
        let capture = app.state::<CaptureState>();
        let preview = capture.preview.lock().map_err(|_| "截图状态不可用。")?;
        let image = Arc::downgrade(preview.as_ref().ok_or("当前没有截图。")?);
        crate::recent::check_archive(app, &image, receipt)?;
    }
    Ok(())
}

pub(crate) fn verify_suspended_archive(app: &AppHandle) -> Result<(), String> {
    if !editor_is_suspended(app) {
        return Ok(());
    }
    let windows = app.state::<ImageWindows>();
    let receipt = windows
        .suspended_archive
        .lock()
        .map_err(|_| "截图状态不可用。")?
        .clone();
    let Some(receipt) = receipt else {
        return Ok(());
    };
    let image = {
        let capture = app.state::<CaptureState>();
        let preview = capture.preview.lock().map_err(|_| "截图状态不可用。")?;
        Arc::downgrade(preview.as_ref().ok_or("当前没有截图。")?)
    };
    let (send, receive) = std::sync::mpsc::sync_channel(1);
    let app = app.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let _ = send.try_send(crate::recent::verify_archived_image(&app, &image, &receipt));
    });
    receive
        .recv_timeout(std::time::Duration::from_secs(5))
        .map_err(|_| "等待上一张截图暂存校验超时。".to_owned())?
}

pub(crate) fn queue_suspended_editor_restore(app: &AppHandle) {
    if !editor_is_suspended(app) {
        return;
    }
    let windows = app.state::<ImageWindows>();
    let id = windows.suspension_id.load(Ordering::Acquire);
    if app
        .state::<CaptureState>()
        .check_editor_scroll_idle()
        .is_err()
    {
        return;
    }
    if windows.restore_requested.swap(id, Ordering::AcqRel) != 0 {
        return;
    }
    let app = app.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let capture = app.state::<CaptureState>();
        let windows = app.state::<ImageWindows>();
        let Ok(_gate) = capture.gate.lock() else {
            windows.restore_requested.store(0, Ordering::Release);
            return;
        };
        let id = windows.restore_requested.swap(0, Ordering::AcqRel);
        if id == windows.suspension_id.load(Ordering::Acquire)
            && !crate::lifecycle::is_quitting(&app)
        {
            if let Err(error) = resume_suspended_editor(&app) {
                crate::diagnostics::record(&format!("editor.restore.failed error={error}"));
            }
        }
    });
}

fn reload_after_capture(app: &AppHandle) {
    let app = app.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let capture = app.state::<CaptureState>();
        // Rollback loads must wait until the replacement releases the capture gate.
        let Ok(gate) = capture.gate.lock() else {
            return;
        };
        if let Err(error) = crate::selection::wait_for_clear(&app) {
            crate::diagnostics::record(&format!("editor.restore.overlay_retained error={error}"));
        }
        drop(gate);
        let _ = app.emit_to("editor", "pinora://preview-changed", ());
    });
}

pub(crate) fn resume_suspended_editor(app: &AppHandle) -> Result<bool, String> {
    if !editor_is_suspended(app) {
        return Ok(false);
    }
    let windows = app.state::<ImageWindows>();
    let Some(window) = app.get_webview_window("editor") else {
        return Ok(false);
    };
    let mut archive = windows
        .suspended_archive
        .lock()
        .map_err(|_| "截图状态不可用。")?;
    window.show().map_err(|error| error.to_string())?;
    app.state::<CaptureState>().annotations_editing.store(
        windows.suspended_editing.load(Ordering::Acquire),
        Ordering::Release,
    );
    windows.editor_suspended.store(0, Ordering::Release);
    *archive = None;
    window.set_focus().map_err(|error| error.to_string())?;
    Ok(true)
}

pub(crate) struct RestoreSuspendedEditor<'a> {
    app: &'a AppHandle,
    _gate: MutexGuard<'a, ()>,
    suspension: Option<u64>,
}

impl<'a> RestoreSuspendedEditor<'a> {
    pub(crate) fn new(
        app: &'a AppHandle,
        gate: MutexGuard<'a, ()>,
        suspension: Option<u64>,
    ) -> Self {
        Self {
            app,
            _gate: gate,
            suspension,
        }
    }
}

impl Drop for RestoreSuspendedEditor<'_> {
    fn drop(&mut self) {
        let owns_editor = match self.suspension {
            Some(id) => editor_suspension_matches(self.app, id),
            None => self
                .app
                .state::<CaptureState>()
                .check_editor_scroll_idle()
                .is_ok(),
        };
        if owns_editor && !crate::lifecycle::is_quitting(self.app) {
            if let Err(error) = resume_suspended_editor(self.app) {
                crate::diagnostics::record(&format!("editor.restore.failed error={error}"));
            }
        }
    }
}

#[tauri::command]
pub async fn close_image(
    window: WebviewWindow,
    image_id: Option<String>,
    skip_copy: Option<bool>,
    acknowledge: Option<bool>,
    discard: Option<bool>,
) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        if window.label().starts_with("pin-") {
            if acknowledge == Some(true) {
                if discard == Some(true) {
                    return Err("请选择一种关闭操作。".into());
                }
                let state = window.state::<ImageWindows>();
                let retry_group = {
                    let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
                    pins.get_mut(window.label()).and_then(|pin| {
                        pin.close_request.take()?.store(true, Ordering::Release);
                        (!pin.closed && pin.visibility.temporarily_hidden).then_some(pin.group_id)
                    })
                };
                if let Some(group) = retry_group {
                    queue_temporary_restore(window.app_handle(), group);
                }
                return Ok(());
            }
            return if discard == Some(true) {
                let state = window.state::<ImageWindows>();
                let _close = state
                    .recently_closed
                    .lock()
                    .map_err(|_| "贴图关闭记录不可用。")?;
                {
                    let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
                    pins.get(window.label())
                        .ok_or("贴图已经关闭。")?
                        .require_open_in_group()?;
                }
                window.destroy().map_err(|error| error.to_string())
            } else {
                close_recoverable_pin(&window)
            };
        }
        if window.label() != "editor" || acknowledge == Some(true) || discard == Some(true) {
            return Err("Invalid image window".into());
        }
        let state = window.state::<CaptureState>();
        let _guard = state
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        state.check_editor_scroll_idle()?;
        if !window.is_visible().map_err(|error| error.to_string())? {
            return Err("截图窗口已关闭。".into());
        }
        check_editor_generation(&window, image_id.as_deref())?;
        if !skip_copy.unwrap_or(false) && crate::settings::copy_on_complete(window.app_handle())? {
            let image = image_for(&window)?;
            let mode = crate::output::ImageCopy::EditorComplete(image_id.as_deref());
            if crate::output::copy_image(&window, &image, mode).is_err() {
                crate::diagnostics::record("clipboard.auto_copy.failed");
            }
        }
        finish_editor(&window)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn drag_image(
    window: WebviewWindow,
    image_id: Option<String>,
) -> Result<Option<EditorLayout>, String> {
    tauri::async_runtime::spawn_blocking(move || {
        image_for(&window)?;
        let editor = window.label() == "editor";
        let geometry = if editor {
            let guard = EDITOR_GEOMETRY
                .lock()
                .map_err(|_| "Editor window unavailable")?;
            check_editor_generation(&window, image_id.as_deref())?;
            if !window.is_visible().map_err(|error| error.to_string())? {
                return Err("截图窗口已关闭。".into());
            }
            Some(guard)
        } else {
            None
        };
        let scale_before = if editor {
            window.scale_factor().map_err(|error| error.to_string())?
        } else {
            1.0
        };
        window.start_dragging().map_err(|error| error.to_string())?;
        drop(geometry);
        // Native drag APIs differ in whether they return before mouse release.
        for _ in 0..500 {
            if !crate::platform::pointer_is_down() {
                if editor {
                    return fit_dragged_editor(&window, image_id.as_deref(), scale_before);
                }
                snap_pin(&window)?;
                return Ok(None);
            }
            std::thread::sleep(std::time::Duration::from_millis(60));
        }
        Ok(None)
    })
    .await
    .map_err(|error| error.to_string())?
}

fn fit_dragged_editor(
    window: &WebviewWindow,
    image_id: Option<&str>,
    scale_before: f64,
) -> Result<Option<EditorLayout>, String> {
    let _geometry = EDITOR_GEOMETRY
        .lock()
        .map_err(|_| "Editor window unavailable")?;
    if check_editor_generation(window, image_id).is_err()
        || !window.is_visible().map_err(|error| error.to_string())?
    {
        return Ok(None);
    }
    let windows = window.state::<ImageWindows>();
    let layout = windows
        .editor_layout
        .lock()
        .map_err(|_| "Image layout unavailable")?
        .ok_or("Image layout unavailable")?;
    let size = window.inner_size().map_err(|error| error.to_string())?;
    let scale = window.scale_factor().map_err(|error| error.to_string())?;
    let position = window.inner_position().map_err(|error| error.to_string())?;
    let divisor = if cfg!(target_os = "windows") {
        1.0
    } else {
        scale
    };
    let origin = [
        f64::from(position.x) / divisor,
        f64::from(position.y) / divisor,
    ];
    let area = Rect {
        x: (origin[0] + layout.image[0]).round() as i64,
        y: (origin[1] + layout.image[1]).round() as i64,
        width: layout.image[2].round() as u32,
        height: layout.image[3].round() as u32,
    };
    let monitors = window
        .available_monitors()
        .map_err(|error| error.to_string())?;
    let current = window
        .current_monitor()
        .map_err(|error| error.to_string())?;
    let monitor = editor_monitor(&monitors, area)
        .or(current.as_ref())
        .ok_or("Monitor unavailable")?;
    let work = editor_work_bounds(monitor);
    let destination_scale = monitor.scale_factor();
    let mut fitted = editor_drop_area(area, work);
    if fitted != area && editor_area_covered(area, monitors.iter().map(editor_work_bounds)) {
        fitted = area;
    }
    if area == fitted
        && scale == scale_before
        && destination_scale == scale_before
        && [size.width, size.height]
            == [
                (layout.window[2] * divisor).round() as u32,
                (layout.window[3] * divisor).round() as u32,
            ]
        && layout.controls_fit_at(origin, work)
    {
        return Ok(None);
    }

    let units = if cfg!(target_os = "windows") {
        destination_scale
    } else {
        1.0
    };
    let moved = editor_layout(fitted, work, units, layout.alignment);
    place_editor_layout(window, moved)?;
    Ok(Some(moved))
}

#[tauri::command]
pub fn set_pin_snap(window: WebviewWindow, enabled: bool) -> Result<(), String> {
    let state = window.state::<ImageWindows>();
    let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
    let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
    pin.require_open()?;
    pin.snap = enabled;
    Ok(())
}

fn snap_pin(window: &WebviewWindow) -> Result<(), String> {
    let labels = {
        let state = window.state::<ImageWindows>();
        let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        let Some(pin) = pins.get(window.label()) else {
            return Ok(());
        };
        if pin.closed || pin.visibility.is_hidden() || !pin.snap || pin.layout.is_some() {
            return Ok(());
        }
        pins.iter()
            .filter(|(label, pin)| {
                label.as_str() != window.label() && !pin.closed && !pin.visibility.is_hidden()
            })
            .map(|(label, pin)| (label.clone(), pin.layout))
            .collect::<Vec<_>>()
    };
    let Some(monitor) = window
        .current_monitor()
        .map_err(|error| error.to_string())?
    else {
        return Ok(());
    };
    let area = monitor.work_area();
    let position = window.outer_position().map_err(|error| error.to_string())?;
    let size = window.inner_size().map_err(|error| error.to_string())?;
    let scale = if cfg!(target_os = "windows") {
        1.0
    } else {
        window.scale_factor().map_err(|error| error.to_string())?
    };
    let image = pinora_core::window::pin_snap_rect(
        [position.x, position.y],
        [size.width, size.height],
        scale,
        None,
    )
    .ok_or("Invalid pin bounds")?;
    let mut others = Vec::new();
    for (label, layout) in labels {
        if let Some(other) = window.app_handle().get_webview_window(&label) {
            if !other.is_visible().unwrap_or(false) {
                continue;
            }
            if let (Ok(p), Ok(s), Ok(factor)) = (
                other.outer_position(),
                other.inner_size(),
                other.scale_factor(),
            ) {
                let factor = if cfg!(target_os = "windows") {
                    1.0
                } else {
                    factor
                };
                if let Some(rect) = pinora_core::window::pin_snap_rect(
                    [p.x, p.y],
                    [s.width, s.height],
                    factor,
                    layout.map(|layout| layout.image),
                ) {
                    others.push(rect);
                }
            }
        }
    }
    let work_scale = if cfg!(target_os = "windows") {
        1.0
    } else {
        monitor.scale_factor()
    };
    let target = pinora_core::window::snap_position(
        image,
        [
            f64::from(area.position.x) / work_scale,
            f64::from(area.position.y) / work_scale,
            f64::from(area.size.width) / work_scale,
            f64::from(area.size.height) / work_scale,
        ],
        &others,
        if cfg!(target_os = "windows") {
            10.0 * monitor.scale_factor()
        } else {
            10.0
        },
    );
    window
        .set_position(tauri::PhysicalPosition::new(
            (target[0] * scale).round() as i32,
            (target[1] * scale).round() as i32,
        ))
        .map_err(|error| error.to_string())
}

pub(crate) fn pin_imported(
    app: &AppHandle,
    image: CapturedImage,
    source: ClipboardSource,
) -> Result<(), String> {
    pin(app, Arc::new(image), None, None, source)
}

fn pin_source_memory(image: &CapturedImage, source: &ClipboardSource) -> Result<u64, &'static str> {
    let stored = source.retained_source_bytes();
    let ClipboardSource::AnimatedGif(animation) = source else {
        return Ok(stored);
    };
    let largest_preview = std::iter::once(image)
        .chain(animation.frames.iter().map(|frame| frame.image.as_ref()))
        .max_by_key(|frame| frame.png.len())
        .ok_or("GIF 贴图不可用。")?;
    let frame_view = preview_memory(
        image.width,
        image.height,
        largest_preview.png.len(),
        largest_preview.png.capacity(),
    )? - largest_preview.png.capacity() as u64;
    // Keep the poster and reserve the displayed animation frame and one staged frame.
    stored
        .checked_add(frame_view.saturating_mul(2))
        .ok_or("Capture memory budget exceeded")
}

fn pin(
    app: &AppHandle,
    image: Arc<CapturedImage>,
    bounds: Option<Rect>,
    editing: Option<EditingImage>,
    source: ClipboardSource,
) -> Result<(), String> {
    let cost = preview_memory(
        image.width,
        image.height,
        image.png.len(),
        image.png.capacity(),
    )?;
    let cost = cost.saturating_add(
        editing
            .as_ref()
            .map(|editing| {
                preview_memory(
                    editing.source.width,
                    editing.source.height,
                    editing.source.png.len(),
                    editing.source.png.capacity(),
                )
                .unwrap_or(u64::MAX)
                .saturating_add(editing.document.memory_bytes())
            })
            .unwrap_or(0),
    );
    let baseline = retained_bytes(app)?.saturating_add(cost);
    let admitted = baseline.saturating_add(pin_source_memory(&image, &source)?);
    let source =
        if admitted > MAX_SESSION_BYTES && matches!(&source, ClipboardSource::AnimatedGif(_)) {
            ClipboardSource::Image
        } else {
            source
        };
    if baseline.saturating_add(pin_source_memory(&image, &source)?) > MAX_SESSION_BYTES {
        return Err("Capture memory budget exceeded".into());
    }
    let background = crate::settings::pin_background(app)?;
    let state = app.state::<ImageWindows>();
    let label = format!("pin-{}", state.next.fetch_add(1, Ordering::Relaxed));
    {
        let mut closed = state
            .recently_closed
            .lock()
            .map_err(|_| "贴图关闭记录不可用。")?;
        let limit = crate::settings::recoverable_closed_pin_limit(app);
        apply_closed_pin_limit(app, &state, &mut closed, limit)?;
        let group_id = state
            .pin_groups
            .lock()
            .map_err(|_| "贴图分组不可用。")?
            .current_id();
        let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        if active_pin_count(&pins) >= MAX_ACTIVE_PINS {
            return Err("所有分组共可打开 8 张贴图，请先关闭一张。".into());
        }
        if pins.len() >= MAX_ACTIVE_PINS + usize::from(MAX_RECOVERABLE_CLOSED_PINS) {
            return Err("贴图窗口达到上限。窗口释放后可重试。".into());
        }
        pins.insert(
            label.clone(),
            Pin {
                closed: false,
                selected: false,
                group_id,
                snap: true,
                visibility: PinVisibility::default(),
                click_through: false,
                image: image.clone(),
                source,
                background,
                appearance: ImageAppearance::default(),
                transformed: None,
                crop_revision: 0,
                thumbnail: None,
                layout: None,
                close_request: None,
                gif_delivery: Default::default(),
                zoom: PinZoom::new(
                    [0, 0],
                    [image.width, image.height],
                    [image.width, image.height],
                )?,
            },
        );
    }
    if let Some(editing) = editing {
        state
            .documents
            .lock()
            .map_err(|_| "Annotation state unavailable")?
            .insert(label.clone(), editing);
    }
    let configure = || -> Result<(), String> {
        let window = create(app, &label, &image, false, bounds)?;
        let size = window.inner_size().map_err(|error| error.to_string())?;
        let position = window.outer_position().map_err(|error| error.to_string())?;
        if let Some(pin) = state
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .get_mut(&label)
        {
            pin.zoom = PinZoom::new(
                [position.x, position.y],
                [size.width, size.height],
                [image.width, image.height],
            )?;
        }
        Ok(())
    };
    if let Err(error) = configure() {
        if let Some(window) = app.get_webview_window(&label) {
            let _ = window.destroy();
        }
        if let Ok(mut pins) = state.pins.lock() {
            pins.remove(&label);
        }
        if let Ok(mut documents) = state.documents.lock() {
            documents.remove(&label);
        }
        return Err(error);
    }
    Ok(())
}

fn pin_current_editor(app: &AppHandle, editor: &WebviewWindow) -> Result<(), String> {
    let layout = app
        .state::<ImageWindows>()
        .editor_layout
        .lock()
        .map_err(|_| "Image layout unavailable")?
        .ok_or("Image layout unavailable")?;
    #[cfg(target_os = "windows")]
    let position = editor.inner_position().map_err(|error| error.to_string())?;
    #[cfg(not(target_os = "windows"))]
    let position = editor.outer_position().map_err(|error| error.to_string())?;
    let divisor = if cfg!(target_os = "windows") {
        1.0
    } else {
        editor.scale_factor().map_err(|error| error.to_string())?
    };
    let (sx, sy) = if cfg!(target_os = "windows") {
        // The editor renders absolute physical pixels even after a native DPI resize.
        (1.0, 1.0)
    } else {
        let size = editor.inner_size().map_err(|error| error.to_string())?;
        (
            f64::from(size.width) / divisor / layout.window[2],
            f64::from(size.height) / divisor / layout.window[3],
        )
    };
    let area = Rect {
        x: (f64::from(position.x) / divisor + layout.image[0] * sx).round() as i64,
        y: (f64::from(position.y) / divisor + layout.image[1] * sy).round() as i64,
        width: (layout.image[2] * sx).round().max(1.0) as u32,
        height: (layout.image[3] * sy).round().max(1.0) as u32,
    };
    let editing = app
        .state::<ImageWindows>()
        .documents
        .lock()
        .map_err(|_| "Annotation state unavailable")?
        .get("editor")
        .cloned();
    pin(
        app,
        image_for(editor)?,
        Some(area),
        editing,
        ClipboardSource::Image,
    )?;
    crate::selection::dismiss(app)?;
    editor.hide().map_err(|error| error.to_string())?;
    app.state::<CaptureState>()
        .annotations_editing
        .store(false, Ordering::Release);
    retire_hidden_editor(editor)?;
    report_editor_annotation_warning(editor);
    crate::lifecycle::restore_without_tray(app)
}

#[tauri::command]
pub async fn pin_preview(
    app: AppHandle,
    window: WebviewWindow,
    image_id: Option<String>,
    state: State<'_, CaptureState>,
) -> Result<(), String> {
    let gate = state.gate.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let recent = window.state::<crate::recent::RecentState>();
        let _guard = recent.replacement_gate(&gate)?;
        if crate::lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        window.state::<CaptureState>().check_editor_scroll_idle()?;
        if window.label() == "editor" {
            check_editor_generation(&window, image_id.as_deref())?;
            if !window.is_visible().map_err(|error| error.to_string())? {
                return Err("截图窗口已关闭。".into());
            }
            return pin_current_editor(&app, &window);
        }
        pin(
            &app,
            image_for(&window)?,
            None,
            None,
            ClipboardSource::Image,
        )
    })
    .await
    .map_err(|error| error.to_string())?
}

#[cfg(target_os = "windows")]
pub(crate) fn place_physical_window(
    window: &WebviewWindow,
    position: [i32; 2],
    size: [u32; 2],
) -> Result<(), String> {
    let target = window.clone();
    let (sender, receiver) = std::sync::mpsc::sync_channel(1);
    window
        .run_on_main_thread(move || {
            use windows::Win32::{
                Foundation::{HWND, POINT, RECT},
                Graphics::Gdi::ClientToScreen,
                UI::WindowsAndMessaging::{
                    GetClientRect, GetWindowRect, SetWindowPos, SWP_NOACTIVATE, SWP_NOZORDER,
                },
            };
            let result = (|| -> Result<(), String> {
                let hwnd = HWND(target.hwnd().map_err(|error| error.to_string())?.0);
                let width = i32::try_from(size[0]).map_err(|_| "Image window is too wide")?;
                let height = i32::try_from(size[1]).map_err(|_| "Image window is too tall")?;
                // Moving across DPI boundaries can synchronously resize the client; correct once.
                for attempt in 0..2 {
                    let mut outer = RECT::default();
                    let mut client = RECT::default();
                    let mut origin = POINT::default();
                    // SAFETY: Tauri keeps this HWND alive on its event-loop thread.
                    unsafe {
                        GetWindowRect(hwnd, &mut outer).map_err(|error| error.to_string())?;
                        GetClientRect(hwnd, &mut client).map_err(|error| error.to_string())?;
                        ClientToScreen(hwnd, &mut origin)
                            .ok()
                            .map_err(|error| error.to_string())?;
                        SetWindowPos(
                            hwnd,
                            None,
                            position[0] - (origin.x - outer.left),
                            position[1] - (origin.y - outer.top),
                            width + (outer.right - outer.left) - client.right,
                            height + (outer.bottom - outer.top) - client.bottom,
                            SWP_NOACTIVATE | SWP_NOZORDER,
                        )
                        .map_err(|error| error.to_string())?;
                        GetClientRect(hwnd, &mut client).map_err(|error| error.to_string())?;
                        origin = POINT::default();
                        ClientToScreen(hwnd, &mut origin)
                            .ok()
                            .map_err(|error| error.to_string())?;
                    }
                    if [origin.x, origin.y] == position
                        && [client.right, client.bottom] == [width, height]
                    {
                        return Ok(());
                    }
                    if attempt == 1 {
                        return Err("Image window geometry changed; retry capture".into());
                    }
                }
                unreachable!()
            })();
            let _ = sender.send(result);
        })
        .map_err(|error| error.to_string())?;
    receiver
        .recv_timeout(std::time::Duration::from_secs(5))
        .map_err(|_| "Image window placement timed out; retry".to_string())?
}

#[cfg(not(target_os = "windows"))]
pub(crate) fn place_physical_window(
    window: &WebviewWindow,
    position: [i32; 2],
    size: [u32; 2],
) -> Result<(), String> {
    window
        .set_size(tauri::PhysicalSize::new(size[0], size[1]))
        .and_then(|()| window.set_position(tauri::PhysicalPosition::new(position[0], position[1])))
        .map_err(|error| error.to_string())
}

fn pin_physical_geometry(window: &WebviewWindow) -> Result<([i32; 2], [u32; 2]), String> {
    let position = window.inner_position().map_err(|error| error.to_string())?;
    let size = window.inner_size().map_err(|error| error.to_string())?;
    Ok(([position.x, position.y], [size.width, size.height]))
}

fn place_pin_thumbnail_geometry(
    window: &WebviewWindow,
    position: [i32; 2],
    size: [u32; 2],
) -> Result<(), String> {
    place_physical_window(window, position, size)?;
    if pin_physical_geometry(window)? != (position, size) {
        return Err("贴图窗口尺寸或位置已变化，请重试。".into());
    }
    Ok(())
}

fn rollback_pin_thumbnail_geometry(
    window: &WebviewWindow,
    position: [i32; 2],
    size: [u32; 2],
    error: String,
) -> String {
    match place_pin_thumbnail_geometry(window, position, size) {
        Ok(()) => error,
        Err(rollback) => format!("{error} 恢复贴图位置和尺寸失败：{rollback}"),
    }
}

fn thumbnail_pixel_limit(logical: u16, scale: f64) -> Result<u32, String> {
    if !scale.is_finite() || scale <= 0.0 {
        return Err("无法读取贴图屏幕的缩放比例。".into());
    }
    Ok((f64::from(logical) * scale).floor().max(1.0) as u32)
}

fn pin_zoom_percent(size: [u32; 2], dimensions: [u32; 2]) -> f64 {
    (f64::from(size[0]) / f64::from(dimensions[0]))
        .min(f64::from(size[1]) / f64::from(dimensions[1]))
        * 100.0
}

#[derive(Debug, PartialEq)]
enum ThumbnailRequest {
    Whole(bool),
    Region(PixelRect),
}

#[derive(Debug, PartialEq)]
enum PinZoomRequest {
    Scale { amount: f64, absolute: bool },
    Thumbnail(ThumbnailRequest),
}

fn parse_pin_zoom_request(
    label: &str,
    factor: Option<f64>,
    percent: Option<f64>,
    thumbnail: Option<bool>,
    thumbnail_region: Option<PixelRect>,
    image_id: Option<&str>,
) -> Result<PinZoomRequest, &'static str> {
    if !label.starts_with("pin-") {
        return Err("Pin window required");
    }
    match (factor, percent, thumbnail, thumbnail_region) {
        (Some(amount), None, None, None) => Ok(PinZoomRequest::Scale {
            amount,
            absolute: false,
        }),
        (None, Some(amount), None, None) => Ok(PinZoomRequest::Scale {
            amount,
            absolute: true,
        }),
        (None, None, Some(enabled), None) => {
            Ok(PinZoomRequest::Thumbnail(ThumbnailRequest::Whole(enabled)))
        }
        (None, None, None, Some(region)) if image_id == Some(label) => {
            Ok(PinZoomRequest::Thumbnail(ThumbnailRequest::Region(region)))
        }
        (None, None, None, Some(_)) => Err("区域缩略图的贴图身份无效。"),
        _ => Err("请选择一种贴图缩放方式。"),
    }
}

fn thumbnail_zoom_percent(
    size: [u32; 2],
    dimensions: [u32; 2],
    thumbnail: Option<PinThumbnail>,
) -> f64 {
    let displayed = thumbnail
        .and_then(PinThumbnail::region)
        .map_or(dimensions, |region| [region.width, region.height]);
    pin_zoom_percent(size, displayed)
}

// The caller holds the capture gate. Layout, visibility and transforms cannot
// change concurrently, but the pin may be closed while the native window is resizing.
fn zoom_pin_thumbnail(window: &WebviewWindow, request: ThumbnailRequest) -> Result<f64, String> {
    let quitting = || crate::lifecycle::is_quitting(window.app_handle());
    let visible = || window.is_visible().map_err(|error| error.to_string());
    if quitting() || !visible()? {
        return Err("贴图窗口不可用。".into());
    }
    let windows = window.state::<ImageWindows>();
    let entering_region = matches!(request, ThumbnailRequest::Region(_));
    let (zoom, thumbnail, swaps_axes, image, fill_viewport) = {
        let pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
        pin.require_collapsed()?;
        if !pin.ready_for_update() || (entering_region && pin.click_through) {
            return Err("贴图窗口不可用。".into());
        }
        (
            pin.zoom,
            pin.thumbnail,
            pin.appearance.orientation.swaps_axes(),
            pin.rendered_image().clone(),
            pin.is_cropped(),
        )
    };
    let dimensions = [image.width, image.height];
    let (position, size) = pin_physical_geometry(window)?;
    let (next, saved) = match (request, thumbnail) {
        (ThumbnailRequest::Whole(enabled), _) if enabled == thumbnail.is_some() => {
            return Ok(thumbnail_zoom_percent(size, dimensions, thumbnail));
        }
        (ThumbnailRequest::Whole(_), Some(PinThumbnail::Whole(saved))) => (
            zoom.restored_size(
                position,
                size,
                dimensions,
                saved.size_for_orientation(swaps_axes),
            )?,
            None,
        ),
        (ThumbnailRequest::Whole(_), Some(PinThumbnail::Region(saved))) => (
            PinZoom::restored_region(
                position,
                dimensions,
                saved.full_size,
                saved.thumbnail_size,
                saved.region_offset,
            )?,
            None,
        ),
        (ThumbnailRequest::Whole(_), None) => {
            let logical = crate::settings::pin_thumbnail_size(window.app_handle())?;
            let limit = thumbnail_pixel_limit(
                logical,
                window.scale_factor().map_err(|error| error.to_string())?,
            )?;
            (
                zoom.thumbnail(position, size, dimensions, limit)?,
                Some(PinThumbnail::Whole(WholePinThumbnail { size, swaps_axes })),
            )
        }
        (ThumbnailRequest::Region(_), Some(_)) => return Err("请先恢复贴图尺寸。".into()),
        (ThumbnailRequest::Region(region), None) => {
            let next =
                PinZoom::region_thumbnail(position, size, dimensions, region, fill_viewport)?;
            if [region.width, region.height] == dimensions {
                return Err("请选择小于完整贴图的缩略区域。".into());
            }
            let offset = |axis: usize| {
                u32::try_from(i64::from(next.position[axis]) - i64::from(position[axis]))
                    .map_err(|_| "贴图区域位置无效。")
            };
            (
                next,
                Some(PinThumbnail::Region(RegionPinThumbnail {
                    region,
                    full_size: size,
                    thumbnail_size: next.size,
                    region_offset: [offset(0)?, offset(1)?],
                })),
            )
        }
    };
    let resize = (next.position, next.size) != (position, size);
    let applied = (|| -> Result<f64, String> {
        if resize {
            place_pin_thumbnail_geometry(window, next.position, next.size)?;
        }
        if quitting() || !visible()? {
            return Err("贴图窗口不可用。".into());
        }
        let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
        if !pin.ready_for_update() || (entering_region && pin.click_through) {
            return Err("贴图窗口不可用。".into());
        }
        if pin.layout.is_some() || !Arc::ptr_eq(&image, pin.rendered_image()) {
            return Err("贴图已变化，请重试。".into());
        }
        pin.zoom = next;
        pin.thumbnail = saved;
        Ok(thumbnail_zoom_percent(next.size, dimensions, saved))
    })();
    match applied {
        Err(error) if resize => Err(rollback_pin_thumbnail_geometry(
            window, position, size, error,
        )),
        applied => applied,
    }
}

#[tauri::command]
pub async fn image_zoom(
    window: WebviewWindow,
    factor: Option<f64>,
    percent: Option<f64>,
    thumbnail: Option<bool>,
    thumbnail_region: Option<PixelRect>,
    image_id: Option<String>,
) -> Result<f64, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let request = parse_pin_zoom_request(
            window.label(),
            factor,
            percent,
            thumbnail,
            thumbnail_region,
            image_id.as_deref(),
        )?;
        let state = window.state::<CaptureState>();
        let _guard = state
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        let windows = window.state::<ImageWindows>();
        let _close = windows
            .recently_closed
            .lock()
            .map_err(|_| "贴图关闭记录不可用。")?;
        let (amount, absolute) = match request {
            PinZoomRequest::Scale { amount, absolute } => (amount, absolute),
            PinZoomRequest::Thumbnail(request) => {
                require_still_pin(&window)?;
                state.check_editor_scroll_idle()?;
                return zoom_pin_thumbnail(&window, request);
            }
        };
        let (zoom, image) = {
            let pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
            let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
            pin.require_open()?;
            pin.require_collapsed()?;
            pin.require_full_view()?;
            (pin.zoom, pin.rendered_image().clone())
        };
        let position = window.outer_position().map_err(|error| error.to_string())?;
        let position = [position.x, position.y];
        let size = window.inner_size().map_err(|error| error.to_string())?;
        let size = [size.width, size.height];
        let dimensions = [image.width, image.height];
        let zoom = if absolute {
            zoom.zoomed_to_percent(position, size, dimensions, amount)
        } else {
            zoom.zoomed(position, size, dimensions, amount)
        }?;
        let actual = place_physical_window(&window, zoom.position, zoom.size)
            .and_then(|()| {
                absolute
                    .then(|| window.inner_size().map_err(|error| error.to_string()))
                    .transpose()
            })
            .inspect_err(|_| {
                if absolute {
                    let _ = place_physical_window(&window, position, size);
                }
            })?;
        if let Some(pin) = windows
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .get_mut(window.label())
        {
            pin.zoom = zoom;
        }
        let actual = match actual {
            Some(size) => size,
            None => window.inner_size().map_err(|error| error.to_string())?,
        };
        Ok(pin_zoom_percent([actual.width, actual.height], dimensions))
    })
    .await
    .map_err(|error| error.to_string())?
}

fn complete_clipboard_pin(
    windows: &ImageWindows,
    file_generation: Option<NonZeroU64>,
    paste_generation: Option<NonZeroU64>,
    pin_result: Result<(), String>,
) -> Result<(), String> {
    pin_result?;
    if let Some(file_generation) = file_generation {
        windows
            .clipboard_file_generation
            .store(file_generation.get(), Ordering::Relaxed);
    }
    windows.clipboard_paste_generation.store(
        paste_generation.map_or(0, NonZeroU64::get),
        Ordering::Relaxed,
    );
    Ok(())
}

fn clipboard_pin(app: &AppHandle, from_shortcut: bool) -> Result<(), String> {
    use crate::image_import::{
        clipboard_image, clipboard_input_generation, ClipboardImageRead, NO_CLIPBOARD_PIN,
    };

    let state = app.state::<CaptureState>();
    let _guard = state
        .gate
        .try_lock()
        .map_err(|_| "A capture or output is already running")?;
    state.check_editor_scroll_idle()?;
    if crate::lifecycle::is_quitting(app) {
        return Err("The application is exiting".into());
    }
    if from_shortcut {
        if let Some(editor) = app.get_webview_window("editor") {
            if editor.is_visible().map_err(|error| error.to_string())? {
                return editor
                    .emit("pinora://pin-requested", ())
                    .map_err(|error| error.to_string());
            }
        }
    }
    let windows = app.state::<ImageWindows>();
    let last_file_generation =
        NonZeroU64::new(windows.clipboard_file_generation.load(Ordering::Relaxed));
    let retained = retained_bytes(app)?;
    let before = clipboard_input_generation();
    let restore_acquired = || {
        let Some(generation) = before.filter(|_| from_shortcut) else {
            return Ok(false);
        };
        if windows.clipboard_paste_generation.load(Ordering::Relaxed) != generation.get()
            || clipboard_input_generation() != Some(generation)
        {
            return Ok(false);
        }
        // Sample after the platform read, since it may have rendered delayed content.
        Ok(restore_recently_closed_pin_with_capture_gate(app)? != 0)
    };
    let clipboard = match clipboard_image(app, retained, last_file_generation, restore_acquired)? {
        ClipboardImageRead::Image(clipboard) => clipboard,
        ClipboardImageRead::Restored => return Ok(()),
        ClipboardImageRead::Unsupported => {
            if from_shortcut {
                if clipboard_input_generation() != before {
                    return Err("剪贴板刚刚变化，请重试。".into());
                }
                if restore_recently_closed_pin_with_capture_gate(app)? != 0 {
                    return Ok(());
                }
            }
            return Err(NO_CLIPBOARD_PIN.into());
        }
    };
    let after = clipboard_input_generation();
    let generation = before.filter(|&before| after == Some(before));
    let pin_result = pin(app, Arc::new(clipboard.image), None, None, clipboard.source);
    complete_clipboard_pin(&windows, clipboard.file_generation, generation, pin_result)
}

#[tauri::command]
pub async fn pin_clipboard(app: AppHandle) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || clipboard_pin(&app, false))
        .await
        .map_err(|error| error.to_string())?
}

pub fn request_clipboard_pin(app: &AppHandle) {
    let app = app.clone();
    std::thread::spawn(move || {
        if let Err(error) = clipboard_pin(&app, true) {
            if app
                .state::<CaptureState>()
                .check_editor_scroll_idle()
                .is_err()
            {
                return;
            }
            app.dialog()
                .message(error)
                .title("无法贴图")
                .kind(MessageDialogKind::Error)
                .blocking_show();
        }
    });
}

#[tauri::command]
pub async fn open_preview(app: AppHandle) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<CaptureState>();
        let _guard = state
            .gate
            .try_lock()
            .map_err(|_| "A capture or output is already running")?;
        state.check_editor_scroll_idle()?;
        if resume_suspended_editor(&app)? {
            return Ok(());
        }
        if let Some(editor) = app.get_webview_window("editor") {
            if state.annotations_editing.load(Ordering::Acquire)
                || editor.is_visible().map_err(|error| error.to_string())?
            {
                return editor
                    .show()
                    .and_then(|()| editor.set_focus())
                    .map_err(|error| error.to_string());
            }
        }
        let main = app
            .get_webview_window("main")
            .ok_or("Main window unavailable")?;
        let image = image_for(&main)?;
        let bounds = *app
            .state::<ImageWindows>()
            .editor_bounds
            .lock()
            .map_err(|_| "Image bounds unavailable")?;
        prepare_editor(&app, &image, Some(&image), bounds, None, None)?;
        app.emit_to("editor", "pinora://preview-changed", ())
            .map_err(|error| error.to_string())
    })
    .await
    .map_err(|error| error.to_string())?
}

/// Reveal only the transparent shell so WebView2 can apply its monitor's viewport and DPI.
#[tauri::command]
pub async fn image_prepare(window: WebviewWindow, image_id: String) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        let capture = window.state::<CaptureState>();
        let Some(_gate) = editor_image_gate(&window, &capture)? else {
            return Ok(());
        };
        if window.label() == "editor" {
            check_editor_generation(&window, Some(&image_id))?;
        } else if window.label().starts_with("pin-") && image_id == window.label() {
            annotation_image_for(&window)?;
        } else {
            return Err("图片窗口身份无效。".into());
        }
        let windows = window.state::<ImageWindows>();
        if window.label().starts_with("pin-") {
            let _close = windows
                .recently_closed
                .lock()
                .map_err(|_| "贴图关闭记录不可用。")?;
            window.set_zoom(1.0).map_err(|error| error.to_string())?;
            if !pin_is_hidden(&window)? {
                window.show().map_err(|error| error.to_string())?;
            }
            let saved_zoom = windows
                .pins
                .lock()
                .map_err(|_| "Pin state unavailable")?
                .get(window.label())
                .map(|pin| {
                    (!pin.closed
                        && !pin.visibility.group_inactive
                        && !pin.visibility.temporarily_hidden
                        && !pin
                            .visibility
                            .keep_geometry_on_reload(pin.thumbnail.is_some(), pin.layout.is_some()))
                    .then_some(pin.zoom)
                })
                .ok_or("贴图已经关闭。")?;
            if let Some(zoom) = saved_zoom {
                place_physical_window(&window, zoom.position, zoom.size)?;
            }
            #[cfg(target_os = "windows")]
            {
                let size = match saved_zoom {
                    Some(zoom) => zoom.size,
                    None => {
                        let actual = window.inner_size().map_err(|error| error.to_string())?;
                        [actual.width, actual.height]
                    }
                };
                prepare_webview_bounds(&window, size)?;
            }
            return Ok(());
        }
        let visible = window.is_visible().map_err(|error| error.to_string())?;
        if !editor_can_show(
            windows.editor_generation.load(Ordering::Acquire),
            windows.editor_pending.load(Ordering::Acquire),
            visible,
        ) {
            return Err("截图已关闭，请重新打开截图。".into());
        }
        window.set_zoom(1.0).map_err(|error| error.to_string())?;
        window.show().map_err(|error| error.to_string())?;
        let size = window.inner_size().map_err(|error| error.to_string())?;
        let scale = window.scale_factor().map_err(|error| error.to_string())?;
        crate::diagnostics::record(&format!(
            "editor.viewport.prepare image_id={image_id} native={}x{} scale={scale}",
            size.width, size.height
        ));
        #[cfg(target_os = "windows")]
        {
            let layout = windows
                .editor_layout
                .lock()
                .map_err(|_| "Image layout unavailable")?
                .ok_or("Image layout unavailable")?;
            place_physical_window(
                &window,
                [
                    layout.window[0].round() as i32,
                    layout.window[1].round() as i32,
                ],
                [
                    layout.window[2].round() as u32,
                    layout.window[3].round() as u32,
                ],
            )?;
            prepare_webview_bounds(
                &window,
                [
                    layout.window[2].round() as u32,
                    layout.window[3].round() as u32,
                ],
            )?;
            verify_editor_bounds(&window)?;
        }
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PinToolbarResponse {
    #[serde(flatten)]
    layout: EditorLayout,
    #[serde(skip_serializing_if = "Option::is_none")]
    annotation_preferences: Option<pinora_core::annotation_preferences::AnnotationPreferences>,
}

fn pin_area(
    window: &WebviewWindow,
    layout: Option<EditorLayout>,
    divisor: f64,
) -> Result<Rect, String> {
    let (position, size) = pin_physical_geometry(window)?;
    Ok(pin_area_at(position, size, layout, divisor))
}

fn pin_area_at(
    position: [i32; 2],
    size: [u32; 2],
    layout: Option<EditorLayout>,
    divisor: f64,
) -> Rect {
    Rect {
        x: (f64::from(position[0]) + layout.map_or(0.0, |layout| layout.image[0] * divisor)).round()
            as i64,
        y: (f64::from(position[1]) + layout.map_or(0.0, |layout| layout.image[1] * divisor)).round()
            as i64,
        width: layout
            .map_or(f64::from(size[0]), |layout| layout.image[2] * divisor)
            .round()
            .max(1.0) as u32,
        height: layout
            .map_or(f64::from(size[1]), |layout| layout.image[3] * divisor)
            .round()
            .max(1.0) as u32,
    }
}

fn pin_area_geometry(
    area: Rect,
    layout: Option<EditorLayout>,
    divisor: f64,
) -> ([i32; 2], [u32; 2]) {
    let bounds = layout.map_or(
        [
            area.x as f64,
            area.y as f64,
            f64::from(area.width),
            f64::from(area.height),
        ],
        |layout| layout.window.map(|value| value * divisor),
    );
    (
        [bounds[0].round() as i32, bounds[1].round() as i32],
        [bounds[2].round() as u32, bounds[3].round() as u32],
    )
}

fn place_pin_area(
    window: &WebviewWindow,
    area: Rect,
    layout: Option<EditorLayout>,
    divisor: f64,
) -> Result<(), String> {
    let (position, size) = pin_area_geometry(area, layout, divisor);
    place_physical_window(window, position, size)
}

fn place_region_pin_toolbar(
    window: &WebviewWindow,
    area: Rect,
    layout: Option<EditorLayout>,
    divisor: f64,
) -> Result<(Option<EditorLayout>, f64), String> {
    let (previous_position, previous_size) = pin_physical_geometry(window)?;
    let (position, size) = pin_area_geometry(area, layout, divisor);
    let apply = || {
        place_pin_thumbnail_geometry(window, position, size)?;
        let actual_divisor = if cfg!(target_os = "windows") {
            1.0
        } else {
            window.scale_factor().map_err(|error| error.to_string())?
        };
        let layout = layout.map(|mut layout| {
            // Adding the toolbar can move the window to a monitor with a different
            // scale. Keep the image and chrome in their assigned physical bounds.
            let ratio = divisor / actual_divisor;
            for rect in [
                &mut layout.window,
                &mut layout.image,
                &mut layout.toolbar,
                &mut layout.panel,
            ] {
                *rect = rect.map(|value| value * ratio);
            }
            layout
        });
        if pin_area(window, layout, actual_divisor)? != area {
            return Err("贴图窗口尺寸或位置已变化，请重试。".into());
        }
        Ok((layout, actual_divisor))
    };
    apply().map_err(|error| {
        rollback_pin_thumbnail_geometry(window, previous_position, previous_size, error)
    })
}

#[derive(serde::Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct PinColorCardRequest {
    rgb: [u8; 3],
    annotated_png_base64: Option<String>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct PinColorCardResponse {
    rgb: [u8; 3],
    png_base64: String,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct PinCropReplacementResponse {
    width: u32,
    height: u32,
    png_base64: String,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PinTransformResponse {
    #[serde(flatten)]
    appearance: ImageAppearance,
    layout: Option<EditorLayout>,
    #[serde(skip_serializing_if = "Option::is_none")]
    color_card: Option<PinColorCardResponse>,
    #[serde(skip_serializing_if = "Option::is_none")]
    replacement: Option<PinCropReplacementResponse>,
    #[serde(skip_serializing_if = "Option::is_none")]
    gif_frame: Option<PinGifFrame>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct PinGifAnimation {
    frame_count: usize,
    repeat: Option<u16>,
    first_delay_ms: u32,
}

impl PinGifAnimation {
    fn from_source(source: &ClipboardSource) -> Option<Self> {
        let ClipboardSource::AnimatedGif(animation) = source else {
            return None;
        };
        Some(Self {
            frame_count: animation.frames.len() + 1,
            repeat: animation.repeat,
            first_delay_ms: animation.first_delay_ms,
        })
    }
}

#[derive(serde::Deserialize)]
#[serde(tag = "type", rename_all = "camelCase", deny_unknown_fields)]
pub enum PinGifRequest {
    Frame { index: u16 },
    Freeze { index: u16 },
    Ack { token: u32 },
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct PinGifFrame {
    index: u16,
    delay_ms: u32,
    png_base64: String,
    token: u32,
}

#[derive(Default)]
struct PinGifDeliveryState {
    sequence: u32,
    pending: Option<PinGifDelivery>,
    page_loaded: bool,
}

struct PinGifDelivery {
    token: u32,
    retirement_bytes: u64,
}

impl PinGifDeliveryState {
    fn retained_bytes(&self) -> u64 {
        self.pending
            .as_ref()
            .map_or(0, |delivery| delivery.retirement_bytes)
    }

    fn acknowledge(&mut self, token: u32) {
        if self
            .pending
            .as_ref()
            .is_some_and(|delivery| delivery.token == token)
        {
            self.pending = None;
        }
    }

    fn finish_page_load(&mut self) {
        if self.page_loaded {
            // A replaced page no longer owns its delivery or potentially held preview buffers.
            self.pending = None;
        }
        self.page_loaded = true;
    }
}

fn pin_gif_frame(
    window: &WebviewWindow,
    request: PinGifRequest,
) -> Result<Option<PinTransformResponse>, String> {
    let windows = window.state::<ImageWindows>();
    let (index, freeze) = match request {
        PinGifRequest::Frame { index } => (index, false),
        PinGifRequest::Freeze { index } => (index, true),
        PinGifRequest::Ack { token } => {
            let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
            if let Some(pin) = pins.get_mut(window.label()) {
                pin.gif_delivery.acknowledge(token);
            }
            return Ok(None);
        }
    };
    let capture = window.state::<CaptureState>();
    let _freeze_gate = if freeze {
        check_pin_window_available(window)?;
        let gate = capture
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        capture.check_editor_scroll_idle()?;
        Some(gate)
    } else {
        if crate::lifecycle::is_quitting(window.app_handle())
            || !window.is_visible().map_err(|error| error.to_string())?
        {
            return Ok(None);
        }
        None
    };
    let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
    let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
    // A frame requested during hide or group switching can be skipped without stopping playback.
    if !freeze && !pin.ready_for_update() {
        return Ok(None);
    }
    prepare_gif_frame(pin, index, freeze).map(Some)
}

fn prepare_gif_frame(
    pin: &mut Pin,
    index: u16,
    freeze: bool,
) -> Result<PinTransformResponse, String> {
    if !pin.ready_for_update() || (freeze && pin.click_through) {
        return Err("贴图窗口不可用。".into());
    }
    if pin.gif_delivery.pending.is_some() {
        return Err("请等待当前 GIF 帧显示完成。".into());
    }
    let token = pin
        .gif_delivery
        .sequence
        .checked_add(1)
        .ok_or("GIF 帧序列不可用。")?;
    let (image, delay_ms) = pin.gif_frame(index)?;
    let encoded_len =
        base64::encoded_len(image.png.len(), true).ok_or("Capture memory budget exceeded")?;
    let mut png_base64 = String::new();
    png_base64
        .try_reserve_exact(encoded_len)
        .map_err(|_| "Capture memory budget exceeded")?;
    STANDARD.encode_string(&image.png, &mut png_base64);
    let mut retirement_bytes = 0;
    if freeze {
        let preview_cost = |image: &CapturedImage| {
            preview_memory(
                image.width,
                image.height,
                image.png.len(),
                image.png.capacity(),
            )
        };
        // Keep the previous view covered until the window has replaced its poster and staged frame.
        retirement_bytes = preview_cost(&pin.image)?
            .saturating_add(pin_source_memory(&pin.image, &pin.source)?)
            .saturating_sub(preview_cost(&image)?);
        pin.image = image;
        pin.source = ClipboardSource::Image;
    }
    pin.gif_delivery.sequence = token;
    pin.gif_delivery.pending = Some(PinGifDelivery {
        token,
        retirement_bytes,
    });
    Ok(PinTransformResponse {
        appearance: pin.appearance,
        layout: pin.layout,
        color_card: None,
        replacement: None,
        gif_frame: Some(PinGifFrame {
            index,
            delay_ms,
            png_base64,
            token,
        }),
    })
}

fn pin_is_hidden(window: &WebviewWindow) -> Result<bool, String> {
    window
        .state::<ImageWindows>()
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .get(window.label())
        .map(|pin| pin.visibility.is_hidden())
        .ok_or_else(|| "贴图已经关闭。".into())
}

#[derive(serde::Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum PinWindowAction {
    Hide,
    ClickThrough,
    ToggleAlwaysOnTop,
    HideOtherPins,
    RestoreTemporarilyHiddenPins,
    TogglePinSelection,
    SelectAllPins,
    ClearPinSelection,
    ShowSelectedPins,
}

#[tauri::command]
pub async fn set_pin_behavior(
    window: WebviewWindow,
    action: PinWindowAction,
) -> Result<Option<bool>, String> {
    tauri::async_runtime::spawn_blocking(move || {
        if !window.label().starts_with("pin-") {
            return Err("Pin window required".into());
        }
        let capture = window.state::<CaptureState>();
        let _gate = capture
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        capture.check_editor_scroll_idle()?;
        let windows = window.state::<ImageWindows>();
        let _close = windows
            .recently_closed
            .lock()
            .map_err(|_| "贴图关闭记录不可用。")?;
        if crate::lifecycle::is_quitting(window.app_handle()) || pin_is_hidden(&window)? {
            return Err("贴图窗口不可用。".into());
        }
        match action {
            PinWindowAction::TogglePinSelection
            | PinWindowAction::SelectAllPins
            | PinWindowAction::ClearPinSelection => {
                let group = active_pin_group(&window, &windows)?;
                let change = match action {
                    PinWindowAction::TogglePinSelection => PinSelectionChange::Toggle,
                    PinWindowAction::SelectAllPins => PinSelectionChange::SelectAll,
                    _ => PinSelectionChange::Clear,
                };
                change_pin_selection(&window, group, change)?;
                return Ok(None);
            }
            PinWindowAction::HideOtherPins
            | PinWindowAction::RestoreTemporarilyHiddenPins
            | PinWindowAction::ShowSelectedPins => {
                let group = active_pin_group(&window, &windows)?;
                if window.is_minimized().map_err(|error| error.to_string())? {
                    return Err("贴图窗口不可用。".into());
                }
                let visibility = match action {
                    PinWindowAction::HideOtherPins => {
                        TemporaryPinAction::HideOthers(window.label())
                    }
                    PinWindowAction::ShowSelectedPins => {
                        TemporaryPinAction::ShowSelected(window.label())
                    }
                    _ => TemporaryPinAction::Restore,
                };
                change_temporarily_hidden_pins(window.app_handle(), group, visibility)?;
                return Ok(None);
            }
            PinWindowAction::Hide => window.hide().map_err(|error| error.to_string())?,
            PinWindowAction::ClickThrough => window
                .set_ignore_cursor_events(true)
                .map_err(|error| error.to_string())?,
            PinWindowAction::ToggleAlwaysOnTop => {
                let enabled = !window
                    .is_always_on_top()
                    .map_err(|error| error.to_string())?;
                window
                    .set_always_on_top(enabled)
                    .map_err(|error| error.to_string())?;
                return Ok(Some(enabled));
            }
        }
        let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
        pin.visibility.hidden |= matches!(action, PinWindowAction::Hide);
        pin.click_through |= matches!(action, PinWindowAction::ClickThrough);
        Ok(None)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[derive(Clone, Serialize)]
struct PinSelectionEvent<'a> {
    label: &'a str,
    selected: bool,
}

fn notify_pin_selection(app: &AppHandle, label: &str, selected: bool) -> Result<(), String> {
    app.emit_to(
        label,
        "pinora://pin-selection",
        PinSelectionEvent { label, selected },
    )
    .map_err(|error| error.to_string())
}

fn notify_committed_pin_selection(app: &AppHandle, label: &str, selected: bool) {
    if let Err(error) = notify_pin_selection(app, label, selected) {
        crate::diagnostics::record(&format!("pin.selection.notify.failed error={error}"));
    }
}

fn clear_group_pin_selection(pins: &mut HashMap<String, Pin>, group: u32) -> Vec<String> {
    pins.iter_mut()
        .filter_map(|(label, pin)| {
            (pin.group_id == group && std::mem::take(&mut pin.selected)).then(|| label.clone())
        })
        .collect()
}

enum PinSelectionChange {
    Toggle,
    SelectAll,
    Clear,
}

fn can_see_pin_window(window: &WebviewWindow) -> Result<bool, String> {
    Ok(window.is_visible().map_err(|error| error.to_string())?
        && !window.is_minimized().map_err(|error| error.to_string())?)
}

// Selection commands already hold the capture and native pin transitions.
fn change_pin_selection(
    window: &WebviewWindow,
    group: u32,
    change: PinSelectionChange,
) -> Result<(), String> {
    let app = window.app_handle();
    let state = window.state::<ImageWindows>();
    let candidates = if matches!(change, PinSelectionChange::SelectAll) {
        let labels = state
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .iter()
            .filter(|(_, pin)| pin.group_id == group && pin.eligible_for_selection())
            .map(|(label, _)| label.clone())
            .collect::<Vec<_>>();
        labels
            .into_iter()
            .filter(|label| {
                app.get_webview_window(label)
                    .is_some_and(|target| can_see_pin_window(&target).unwrap_or(false))
            })
            .collect::<Vec<_>>()
    } else {
        Vec::new()
    };
    if !can_see_pin_window(window)? {
        return Err("贴图窗口不可用。".into());
    }
    let changes = {
        let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        let label = window.label();
        let caller = pins.get_mut(label).ok_or("贴图已经关闭。")?;
        if caller.group_id != group || !caller.eligible_for_selection() {
            return Err("贴图窗口不可用。".into());
        }
        match change {
            PinSelectionChange::Toggle => {
                caller.selected = !caller.selected;
                vec![(label.to_owned(), caller.selected)]
            }
            PinSelectionChange::SelectAll => candidates
                .into_iter()
                .filter_map(|label| {
                    let pin = pins.get_mut(&label)?;
                    if pin.group_id != group || pin.selected || !pin.eligible_for_selection() {
                        return None;
                    }
                    pin.selected = true;
                    Some((label, true))
                })
                .collect(),
            PinSelectionChange::Clear => clear_group_pin_selection(&mut pins, group)
                .into_iter()
                .map(|label| (label, false))
                .collect(),
        }
    };
    for (label, selected) in &changes {
        if let Err(error) = notify_pin_selection(app, label, *selected) {
            if let Ok(mut pins) = state.pins.lock() {
                for (label, selected) in &changes {
                    if let Some(pin) = pins.get_mut(label) {
                        pin.selected = !*selected;
                    }
                }
            }
            for (label, selected) in &changes {
                notify_committed_pin_selection(app, label, !*selected);
            }
            return Err(error);
        }
    }
    Ok(())
}

pub(crate) fn read_pin_groups(app: &AppHandle) -> Result<PinGroupSnapshot, String> {
    let state = app.state::<ImageWindows>();
    let _transition = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图分组不可用。")?;
    let groups = state.pin_groups.lock().map_err(|_| "贴图分组不可用。")?;
    Ok(groups.snapshot())
}

pub(crate) fn create_pin_group(app: &AppHandle, title: String) -> Result<PinGroupSnapshot, String> {
    edit_pin_groups(app, |_, groups| groups.create(title))
}

pub(crate) fn rename_pin_group(
    app: &AppHandle,
    id: u32,
    title: String,
) -> Result<PinGroupSnapshot, String> {
    edit_pin_groups(app, |_, groups| groups.rename(id, title))
}

pub(crate) fn reorder_pin_groups(
    app: &AppHandle,
    ids: Vec<u32>,
) -> Result<PinGroupSnapshot, String> {
    edit_pin_groups(app, |_, groups| groups.reorder(ids))
}

pub(crate) fn delete_pin_group(app: &AppHandle, id: u32) -> Result<PinGroupSnapshot, String> {
    edit_pin_groups(app, |state, groups| {
        let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        // Closed and retiring windows retain their group until native destruction completes.
        if pins.values().any(|pin| pin.group_id == id) {
            return Err("此分组仍有贴图，清空后才能删除。".into());
        }
        let snapshot = groups.delete(id)?;
        if let Ok(mut orders) = state.temporary_pin_order.lock() {
            orders.remove(&id);
        }
        Ok(snapshot)
    })
}

fn edit_pin_groups(
    app: &AppHandle,
    edit: impl FnOnce(&ImageWindows, &mut PinGroups) -> Result<PinGroupSnapshot, String>,
) -> Result<PinGroupSnapshot, String> {
    if crate::lifecycle::is_quitting(app) {
        return Err("Pinora 正在退出。".into());
    }
    let state = app.state::<ImageWindows>();
    let _transition = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图分组不可用。")?;
    let mut groups = state.pin_groups.lock().map_err(|_| "贴图分组不可用。")?;
    edit(&state, &mut groups)
}

#[derive(Clone, Serialize)]
struct PinGroupVisibilityEvent<'a> {
    label: &'a str,
    inactive: bool,
}

struct PinGroupWindow {
    window: WebviewWindow,
    was_inactive: bool,
    inactive: bool,
    was_visible: bool,
    show: bool,
}

impl PinGroupWindow {
    fn needs_notification(&self) -> bool {
        self.was_inactive != self.inactive || self.was_visible != self.show
    }

    fn change_visibility(&self, visible: bool) -> Result<(), String> {
        if self.was_visible == self.show {
            return Ok(());
        }
        if visible {
            self.window.show()
        } else {
            self.window.hide()
        }
        .map_err(|error| error.to_string())
    }

    fn notify(&self, inactive: bool) -> Result<(), String> {
        let label = self.window.label();
        self.window
            .emit_to(
                label,
                "pinora://pin-group-visibility",
                PinGroupVisibilityEvent { label, inactive },
            )
            .map_err(|error| error.to_string())
    }
}

fn verify_group_windows(changes: &[PinGroupWindow], undo: bool) -> Result<(), String> {
    crate::selection::selection_poll::wait_for_window_bounds(Duration::from_millis(500), || {
        for change in changes {
            if change.show == change.was_visible {
                continue;
            }
            let visible = change
                .window
                .is_visible()
                .map_err(|error| error.to_string())?;
            let expected = if undo {
                change.was_visible
            } else {
                change.show
            };
            if visible != expected {
                return Ok(false);
            }
        }
        Ok(true)
    })
    .map(|_| ())
    .map_err(|_| "未能确认贴图窗口的显示状态。".into())
}

#[derive(Clone, Serialize)]
struct TemporaryPinVisibilityEvent<'a> {
    label: &'a str,
    hidden: bool,
}

fn notify_temporary_pin_visibility(window: &WebviewWindow, hidden: bool) -> Result<(), String> {
    let label = window.label();
    window
        .emit_to(
            label,
            "pinora://pin-temporary-visibility",
            TemporaryPinVisibilityEvent { label, hidden },
        )
        .map_err(|error| error.to_string())
}

#[derive(Clone, Copy)]
enum TemporaryPinAction<'a> {
    HideOthers(&'a str),
    ShowSelected(&'a str),
    Restore,
    AutoRestore,
}

impl<'a> TemporaryPinAction<'a> {
    fn caller(self) -> Option<&'a str> {
        match self {
            Self::HideOthers(label) | Self::ShowSelected(label) => Some(label),
            Self::Restore | Self::AutoRestore => None,
        }
    }

    fn validate_caller(self, pins: &HashMap<String, Pin>, group: u32) -> Result<(), String> {
        if let Some(label) = self.caller() {
            let pin = pins.get(label).ok_or("贴图已经关闭。")?;
            if pin.group_id != group || !pin.eligible_for_selection() {
                return Err("贴图窗口不可用。".into());
            }
            if matches!(self, Self::ShowSelected(_)) && !pin.selected {
                return Err("请先选中当前贴图。".into());
            }
        }
        Ok(())
    }
}

fn temporary_pin_target(
    label: &str,
    pin: &Pin,
    group: u32,
    action: TemporaryPinAction<'_>,
) -> Option<bool> {
    if pin.closed || pin.group_id != group || pin.close_request.is_some() {
        return None;
    }
    let suppress = match action {
        TemporaryPinAction::HideOthers(keep) => keep != label,
        TemporaryPinAction::ShowSelected(_) => !pin.selected || !pin.eligible_for_selection(),
        TemporaryPinAction::Restore | TemporaryPinAction::AutoRestore => {
            return pin.visibility.temporarily_hidden.then_some(false);
        }
    };
    (suppress && pin.visibility.ready && !pin.visibility.is_hidden()).then_some(true)
}

fn focused_local_window(app: &AppHandle, state: &ImageWindows) -> Option<WebviewWindow> {
    let labels = state
        .pins
        .lock()
        .ok()?
        .iter()
        .filter(|(_, pin)| pin.ready_for_update() && !pin.click_through)
        .map(|(label, _)| label.clone())
        .collect::<Vec<_>>();
    std::iter::once("main")
        .chain(labels.iter().map(String::as_str))
        .filter_map(|label| app.get_webview_window(label))
        .find(|window| window.is_focused().unwrap_or(false))
}

fn visible_stacking_windows(app: &AppHandle, labels: Vec<String>) -> Vec<WebviewWindow> {
    labels
        .iter()
        .filter_map(|label| app.get_webview_window(label))
        .filter(|window| {
            window.is_visible().unwrap_or(false) && !window.is_minimized().unwrap_or(true)
        })
        .collect()
}

fn observe_pin_stacking(app: &AppHandle, state: &ImageWindows, group: u32) -> Option<Vec<String>> {
    let labels = state
        .pins
        .lock()
        .ok()?
        .iter()
        .filter(|(_, pin)| pin.group_id == group && pin.ready_for_update())
        .map(|(label, _)| label.clone())
        .collect::<Vec<_>>();
    let windows = visible_stacking_windows(app, labels);
    if windows.is_empty() {
        return None;
    }
    crate::platform::pin_stacking::observe(&windows)
        .map_err(|error| {
            crate::diagnostics::record(&format!(
                "pin.temporary.order.observe.failed error={error}"
            ));
        })
        .ok()
}

fn remember_pin_stacking(state: &ImageWindows, group: u32, mut observed: Vec<String>) {
    let Ok(pins) = state.pins.lock() else {
        return;
    };
    let is_live = |label: &String| {
        pins.get(label)
            .is_some_and(|pin| pin.group_id == group && !pin.closed)
    };
    let Ok(mut orders) = state.temporary_pin_order.lock() else {
        return;
    };
    let order = orders.entry(group).or_default();
    order.retain(is_live);
    observed.retain(is_live);
    crate::platform::pin_stacking::merge_order(order, &observed);
}

fn has_saved_pin_stacking(state: &ImageWindows, group: u32) -> bool {
    state
        .temporary_pin_order
        .lock()
        .is_ok_and(|orders| orders.contains_key(&group))
}

fn apply_pin_stacking(app: &AppHandle, state: &ImageWindows, group: u32) {
    if !state
        .pin_groups
        .lock()
        .is_ok_and(|groups| groups.current_id() == group)
    {
        return;
    }
    let labels = {
        let Ok(pins) = state.pins.lock() else {
            return;
        };
        let still_hidden = pins
            .values()
            .any(|pin| pin.group_id == group && !pin.closed && pin.visibility.temporarily_hidden);
        let Ok(mut orders) = state.temporary_pin_order.lock() else {
            return;
        };
        let Some(order) = (if still_hidden {
            orders.get(&group).cloned()
        } else {
            orders.remove(&group)
        }) else {
            return;
        };
        order
            .into_iter()
            .filter(|label| {
                pins.get(label)
                    .is_some_and(|pin| pin.group_id == group && pin.ready_for_update())
            })
            .collect::<Vec<_>>()
    };
    let windows = visible_stacking_windows(app, labels);
    if let Err(error) = crate::platform::pin_stacking::restore(&windows) {
        crate::diagnostics::record(&format!("pin.temporary.order.restore.failed error={error}"));
    }
}

// The capture and native pin transitions are held by the caller.
fn change_temporarily_hidden_pins(
    app: &AppHandle,
    group: u32,
    action: TemporaryPinAction<'_>,
) -> Result<usize, String> {
    let state = app.state::<ImageWindows>();
    let caller = action.caller();
    let targets = {
        let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        action.validate_caller(&pins, group)?;
        if matches!(action, TemporaryPinAction::AutoRestore)
            && !can_auto_restore_temporary_pins(&pins, group)
        {
            return Ok(0);
        }
        pins.iter()
            .filter_map(|(label, pin)| {
                let hidden = temporary_pin_target(label, pin, group, action)?;
                let show = !hidden
                    && !pin.visibility.hidden
                    && !pin.visibility.group_inactive
                    && pin.visibility.ready;
                Some((label.clone(), hidden, show))
            })
            .collect::<Vec<_>>()
    };
    let mut changes = Vec::with_capacity(targets.len());
    for (label, hidden, show) in targets {
        let Some(window) = app.get_webview_window(&label) else {
            continue;
        };
        let was_visible = window.is_visible().map_err(|error| error.to_string())?;
        if hidden && (!was_visible || window.is_minimized().map_err(|error| error.to_string())?) {
            continue;
        }
        changes.push(PinGroupWindow {
            window,
            was_inactive: !hidden,
            inactive: hidden,
            was_visible,
            show,
        });
    }
    changes.sort_by(|left, right| left.window.label().cmp(right.window.label()));
    if changes.is_empty() {
        return Ok(0);
    }
    let have_order = caller.is_some() || has_saved_pin_stacking(&state, group);
    let previous_order = have_order
        .then(|| observe_pin_stacking(app, &state, group))
        .flatten();
    let focused = focused_local_window(app, &state);
    let mut placed = 0;
    let mut committed = false;
    let result = (|| {
        for change in &changes {
            placed += 1;
            change.change_visibility(change.show)?;
        }
        verify_group_windows(&changes, false)?;
        if let Some(label) = caller {
            let owner = app.get_webview_window(label).ok_or("贴图已经关闭。")?;
            if !can_see_pin_window(&owner)? {
                return Err("贴图窗口不可用。".into());
            }
        }
        let changed = {
            let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
            action.validate_caller(&pins, group)?;
            for change in &changes {
                let label = change.window.label();
                if pins.get(label).is_some_and(|pin| {
                    temporary_pin_target(label, pin, group, action) != Some(change.inactive)
                }) {
                    return Err("贴图状态已变化，请重试。".into());
                }
            }
            let mut changed = 0;
            for change in &changes {
                if let Some(pin) = pins.get_mut(change.window.label()) {
                    pin.visibility.temporarily_hidden = change.inactive;
                    changed += 1;
                }
            }
            changed
        };
        committed = true;
        for change in &changes {
            notify_temporary_pin_visibility(&change.window, change.inactive)?;
        }
        Ok(changed)
    })();
    let result = result.map_err(|error: String| {
        let mut rollback_ok = true;
        if committed {
            match state.pins.lock() {
                Ok(mut pins) => {
                    for change in &changes {
                        if let Some(pin) = pins.get_mut(change.window.label()) {
                            pin.visibility.temporarily_hidden = change.was_inactive;
                        }
                    }
                }
                Err(_) => rollback_ok = false,
            }
        }
        for change in changes[..placed].iter().rev() {
            rollback_ok &= change.change_visibility(change.was_visible).is_ok();
        }
        rollback_ok &= verify_group_windows(&changes[..placed], true).is_ok();
        if committed {
            for change in &changes {
                rollback_ok &=
                    notify_temporary_pin_visibility(&change.window, change.was_inactive).is_ok();
            }
        }
        if rollback_ok {
            error
        } else {
            format!("{error} 部分窗口未能恢复原状态，请重试。")
        }
    });
    if let Some(window) = focused.filter(|window| window.is_visible().unwrap_or(false)) {
        if !window.is_focused().unwrap_or(false) {
            let _ = window.set_focus();
        }
    }
    if result.as_ref().is_ok_and(|changed| *changed > 0) {
        if let Some(order) = previous_order {
            remember_pin_stacking(&state, group, order);
        }
        if caller.is_none() {
            apply_pin_stacking(app, &state, group);
        }
    }
    result
}

pub(crate) fn restore_temporarily_hidden_pins(app: &AppHandle) -> Result<usize, String> {
    let capture = app.state::<CaptureState>();
    let _gate = capture
        .gate
        .try_lock()
        .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
    capture.check_editor_scroll_idle()?;
    if crate::lifecycle::is_quitting(app) {
        return Err("Pinora 正在退出。".into());
    }
    let state = app.state::<ImageWindows>();
    let _transition = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图关闭记录不可用。")?;
    let group = state
        .pin_groups
        .lock()
        .map_err(|_| "贴图分组不可用。")?
        .current_id();
    change_temporarily_hidden_pins(app, group, TemporaryPinAction::Restore)
}

fn can_auto_restore_temporary_pins(pins: &HashMap<String, Pin>, group: u32) -> bool {
    let mut has_hidden = false;
    for pin in pins
        .values()
        .filter(|pin| pin.group_id == group && !pin.closed)
    {
        if !pin.visibility.temporarily_hidden || pin.close_request.is_some() {
            return false;
        }
        has_hidden = true;
    }
    has_hidden
}

fn queue_temporary_restore(app: &AppHandle, group: u32) {
    let state = app.state::<ImageWindows>();
    if crate::lifecycle::is_quitting(app)
        || !state
            .pins
            .lock()
            .is_ok_and(|pins| can_auto_restore_temporary_pins(&pins, group))
    {
        return;
    }
    let Ok(mut work) = state.temporary_restore_work.lock() else {
        return;
    };
    if !work.groups.contains(&group) {
        work.groups.push(group);
    }
    if work.running {
        return;
    }
    work.running = true;
    drop(work);
    let app = app.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<ImageWindows>();
        loop {
            let groups = {
                let Ok(mut work) = state.temporary_restore_work.lock() else {
                    return;
                };
                if work.groups.is_empty() {
                    work.running = false;
                    return;
                }
                std::mem::take(&mut work.groups)
            };
            if let Err(error) = auto_restore_temporary_pins(&app, &groups) {
                crate::diagnostics::record(&format!("pin.temporary.restore.failed error={error}"));
            }
        }
    });
}

fn auto_restore_temporary_pins(app: &AppHandle, groups: &[u32]) -> Result<(), String> {
    let capture = app.state::<CaptureState>();
    let _gate = loop {
        let gate = capture
            .gate
            .lock()
            .map_err(|_| "Capture state unavailable")?;
        if crate::lifecycle::is_quitting(app) {
            return Ok(());
        }
        if capture.check_editor_scroll_idle().is_ok() {
            break gate;
        }
        drop(gate);
        std::thread::sleep(Duration::from_millis(60));
    };
    let state = app.state::<ImageWindows>();
    let _transition = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图关闭记录不可用。")?;
    let mut failure = None;
    for &group in groups {
        if let Err(error) =
            change_temporarily_hidden_pins(app, group, TemporaryPinAction::AutoRestore)
        {
            failure.get_or_insert(error);
        }
    }
    failure.map_or(Ok(()), Err)
}

fn require_pin_for_group_move(pin: &Pin) -> Result<(), String> {
    pin.require_interactive()?;
    if !pin.visibility.can_recover() {
        return Err("贴图未能加载，无法移动到其他分组。".into());
    }
    Ok(())
}

fn active_pin_group(window: &WebviewWindow, state: &ImageWindows) -> Result<u32, String> {
    if !window.label().starts_with("pin-") {
        return Err("Pin window required".into());
    }
    check_pin_window_available(window)?;
    let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
    let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
    require_pin_for_group_move(pin)?;
    Ok(pin.group_id)
}

pub(crate) fn list_pin_group_membership(
    window: &WebviewWindow,
) -> Result<PinGroupSnapshot, String> {
    let state = window.state::<ImageWindows>();
    let _transition = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图分组不可用。")?;
    let from = active_pin_group(window, &state)?;
    let groups = state.pin_groups.lock().map_err(|_| "贴图分组不可用。")?;
    if groups.current_id() != from {
        return Err("请先切换到此贴图所属分组。".into());
    }
    Ok(groups.snapshot())
}

pub(crate) fn move_pin_to_group(
    window: &WebviewWindow,
    id: u32,
) -> Result<PinGroupSnapshot, String> {
    let capture = window.state::<CaptureState>();
    let _capture = capture
        .gate
        .try_lock()
        .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
    capture.check_editor_scroll_idle()?;
    let state = window.state::<ImageWindows>();
    let _transition = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图分组不可用。")?;
    let from = active_pin_group(window, &state)?;
    let snapshot = {
        let groups = state.pin_groups.lock().map_err(|_| "贴图分组不可用。")?;
        if groups.current_id() != from {
            return Err("请先切换到此贴图所属分组。".into());
        }
        if !groups.contains(id) {
            return Err("找不到目标贴图分组。".into());
        }
        groups.snapshot()
    };
    if from == id {
        return Ok(snapshot);
    }

    let change = PinGroupWindow {
        window: window.clone(),
        was_inactive: false,
        inactive: true,
        was_visible: true,
        show: false,
    };
    let mut placed = false;
    let result = (|| {
        change.notify(true)?;
        placed = true;
        change.change_visibility(false)?;
        verify_group_windows(std::slice::from_ref(&change), false)?;
        let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
        require_pin_for_group_move(pin)?;
        pin.group_id = id;
        pin.visibility.group_inactive = true;
        Ok((snapshot, std::mem::take(&mut pin.selected)))
    })();
    result
        .map_err(|error: String| {
            let mut restored = true;
            if placed {
                restored &= change.change_visibility(true).is_ok();
                restored &= verify_group_windows(std::slice::from_ref(&change), true).is_ok();
            }
            restored &= change.notify(false).is_ok();
            if restored {
                format!("无法移动贴图到分组（{error}）。")
            } else {
                format!("无法移动贴图到分组（{error}）。未能恢复窗口显示，请重试。")
            }
        })
        .map(|(snapshot, was_selected)| {
            if was_selected {
                notify_committed_pin_selection(window.app_handle(), window.label(), false);
            }
            snapshot
        })
}

fn select_pin_group(state: &ImageWindows, id: u32) -> Result<PinGroupSnapshot, String> {
    let mut groups = state.pin_groups.lock().map_err(|_| "贴图分组不可用。")?;
    let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
    groups.select(id)?;
    for pin in pins.values_mut() {
        pin.visibility.group_inactive = pin.group_id != id;
    }
    Ok(groups.snapshot())
}

pub(crate) fn switch_pin_group(app: &AppHandle, id: u32) -> Result<PinGroupSnapshot, String> {
    let capture = app.state::<CaptureState>();
    let _capture = capture
        .gate
        .try_lock()
        .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
    capture.check_editor_scroll_idle()?;
    if crate::lifecycle::is_quitting(app) {
        return Err("Pinora 正在退出。".into());
    }
    let state = app.state::<ImageWindows>();
    let _close = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图关闭记录不可用。")?;
    let previous_id = {
        let groups = state.pin_groups.lock().map_err(|_| "贴图分组不可用。")?;
        if !groups.contains(id) {
            return Err("找不到该贴图分组。".into());
        }
        groups.current_id()
    };
    let previous_order = (previous_id != id && has_saved_pin_stacking(&state, previous_id))
        .then(|| observe_pin_stacking(app, &state, previous_id))
        .flatten();
    let targets = state
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .iter()
        .filter_map(|(label, pin)| {
            let inactive = pin.group_id != id;
            let was_inactive = pin.visibility.group_inactive;
            let shown = !inactive
                && !pin.closed
                && !pin.visibility.hidden
                && !pin.visibility.temporarily_hidden;
            // A pending pin in the current group still owns its native reveal handshake.
            if shown && !was_inactive && !pin.visibility.ready {
                return None;
            }
            Some((
                label.clone(),
                was_inactive,
                inactive,
                shown && pin.visibility.ready,
            ))
        })
        .collect::<Vec<_>>();
    let mut changes = Vec::with_capacity(targets.len());
    for (label, was_inactive, inactive, show) in targets {
        let Some(window) = app.get_webview_window(&label) else {
            continue;
        };
        let was_visible = window.is_visible().map_err(|error| error.to_string())?;
        changes.push(PinGroupWindow {
            window,
            was_inactive,
            inactive,
            was_visible,
            show,
        });
    }
    changes.sort_by(|left, right| right.inactive.cmp(&left.inactive));
    let focused_main = app
        .get_webview_window("main")
        .filter(|window| window.is_focused().unwrap_or(false));

    let mut placed = 0;
    let mut selected = false;
    let result = (|| {
        // Suspend outgoing renderers before hiding their windows.
        for change in changes
            .iter()
            .filter(|change| change.inactive && change.needs_notification())
        {
            change.notify(true)?;
        }
        for change in &changes {
            placed += 1;
            change.change_visibility(change.show)?;
        }
        verify_group_windows(&changes, false)?;
        let snapshot = select_pin_group(&state, id)?;
        selected = true;
        for change in changes
            .iter()
            .filter(|change| !change.inactive && change.needs_notification())
        {
            change.notify(false)?;
        }
        Ok(snapshot)
    })();

    let result = result.map_err(|error: String| {
        let mut rollback_ok = !selected || select_pin_group(&state, previous_id).is_ok();
        for change in changes[..placed].iter().rev() {
            rollback_ok &= change.change_visibility(change.was_visible).is_ok();
        }
        rollback_ok &= verify_group_windows(&changes[..placed], true).is_ok();
        for change in changes.iter().filter(|change| change.needs_notification()) {
            rollback_ok &= change.notify(change.was_inactive).is_ok();
        }
        if rollback_ok {
            format!("无法切换贴图分组（{error}）。")
        } else {
            format!("无法切换贴图分组（{error}）。部分窗口未能恢复原状态，请重试。")
        }
    });
    if let Some(window) = focused_main {
        let _ = window.set_focus();
    }
    if result.is_ok() && previous_id != id {
        let cleared = match state.pins.lock() {
            Ok(mut pins) => clear_group_pin_selection(&mut pins, previous_id),
            Err(_) => {
                crate::diagnostics::record("pin.selection.clear.failed");
                Vec::new()
            }
        };
        for label in cleared {
            notify_committed_pin_selection(app, &label, false);
        }
        if let Some(order) = previous_order {
            remember_pin_stacking(&state, previous_id, order);
        }
        apply_pin_stacking(app, &state, id);
    }
    result
}

pub(crate) fn set_all_pins_hidden(app: &AppHandle, hide: bool) -> Result<usize, String> {
    let capture = app.state::<CaptureState>();
    let _gate = capture
        .gate
        .try_lock()
        .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
    capture.check_editor_scroll_idle()?;
    if crate::lifecycle::is_quitting(app) {
        return Err("Pinora 正在退出。".into());
    }
    let state = app.state::<ImageWindows>();
    let _close = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图关闭记录不可用。")?;
    let targets = state
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .iter()
        .filter(|(_, pin)| {
            if pin.closed || pin.visibility.group_inactive || pin.visibility.temporarily_hidden {
                false
            } else if hide {
                !pin.visibility.hidden
            } else {
                pin.visibility.hidden || pin.click_through
            }
        })
        .map(|(label, pin)| (label.clone(), pin.visibility, pin.click_through))
        .collect::<Vec<_>>();
    let mut changed = 0;
    let mut failure = None;
    for (label, mut pin_visibility, click_through) in targets {
        let Some(window) = app.get_webview_window(&label) else {
            continue;
        };
        let visibility = if hide || pin_visibility.hidden {
            pin_visibility.set_hidden(
                hide,
                |hidden| {
                    if hidden {
                        window.hide()
                    } else {
                        window.show()
                    }
                },
            )
        } else {
            Ok(())
        };
        let clicks = if !hide && click_through {
            window.set_ignore_cursor_events(false)
        } else {
            Ok(())
        };
        let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        if let Some(pin) = pins.get_mut(&label) {
            pin.visibility = pin_visibility;
            if !hide && clicks.is_ok() {
                pin.click_through = false;
            }
            if let Err(error) = visibility.and(clicks) {
                failure.get_or_insert(error);
            } else {
                changed += 1;
            }
        }
    }
    match failure {
        Some(error) => {
            let action = if hide { "隐藏" } else { "恢复" };
            Err(format!(
                "已{action} {changed} 张贴图。部分贴图{action}失败：{error}"
            ))
        }
        None => Ok(changed),
    }
}

pub(crate) fn restore_offscreen_pins(app: &AppHandle) -> Result<usize, String> {
    let capture = app.state::<CaptureState>();
    let _gate = capture
        .gate
        .try_lock()
        .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
    capture.check_editor_scroll_idle()?;
    if crate::lifecycle::is_quitting(app) {
        return Err("Pinora 正在退出。".into());
    }
    let state = app.state::<ImageWindows>();
    let _close = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图关闭记录不可用。")?;
    let mut labels = state
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .iter()
        .filter(|(_, pin)| pin.ready_for_update() && pin.visibility.can_recover())
        .map(|(label, _)| label.clone())
        .collect::<Vec<_>>();
    if labels.is_empty() {
        return Ok(0);
    }
    labels.sort_unstable();

    let monitors = app
        .available_monitors()
        .map_err(|error| error.to_string())?;
    let displays = monitors
        .iter()
        .filter_map(|monitor| {
            let position = monitor.position();
            let size = monitor.size();
            pin_snap_rect(
                [position.x, position.y],
                [size.width, size.height],
                pin_desktop_divisor(monitor.scale_factor()),
                None,
            )
        })
        .collect::<Vec<_>>();
    let primary = app.primary_monitor().ok().flatten();
    let destination = primary
        .as_ref()
        .or_else(|| monitors.first())
        .ok_or("找不到可以恢复贴图的显示器。")?;
    let work = editor_work_bounds(destination);

    let mut moved = 0;
    let mut failure = None;
    for label in labels {
        let Some(window) = app.get_webview_window(&label) else {
            continue;
        };
        match restore_offscreen_pin(&window, &state, &displays, work) {
            Ok(true) => moved += 1,
            Ok(false) => (),
            Err(error) => {
                failure.get_or_insert(error);
            }
        }
    }
    match failure {
        Some(error) => Err(format!(
            "已移回 {moved} 张离屏贴图。其余贴图恢复失败（{error}）。"
        )),
        None => Ok(moved),
    }
}

fn pin_desktop_divisor(scale: f64) -> f64 {
    if cfg!(target_os = "windows") {
        1.0
    } else {
        scale
    }
}

fn pin_image_in_shell(layout: EditorLayout, shell: [f64; 4]) -> [f64; 4] {
    if cfg!(target_os = "windows") {
        return layout.image;
    }
    // The logical renderer positions the image as percentages of the actual client.
    let width_ratio = shell[2] / layout.window[2];
    let height_ratio = shell[3] / layout.window[3];
    let [x, y, width, height] = layout.image;
    [
        x * width_ratio,
        y * height_ratio,
        width * width_ratio,
        height * height_ratio,
    ]
}

fn restore_offscreen_pin(
    window: &WebviewWindow,
    state: &ImageWindows,
    displays: &[[f64; 4]],
    work: [f64; 4],
) -> Result<bool, String> {
    if !window.is_visible().map_err(|error| error.to_string())? {
        return Ok(false);
    }
    let layout = {
        let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        let Some(pin) = pins
            .get(window.label())
            .filter(|pin| pin.ready_for_update() && pin.visibility.can_recover())
        else {
            return Ok(false);
        };
        pin.layout
    };
    let (position, size) = pin_physical_geometry(window)?;
    // AppKit reports each window and monitor origin in its own backing units.
    let divisor = pin_desktop_divisor(window.scale_factor().map_err(|error| error.to_string())?);
    let shell = pin_snap_rect(position, size, divisor, None).ok_or("贴图窗口尺寸无效。")?;
    let image = layout.map(|layout| pin_image_in_shell(layout, shell));
    let target_image = layout.map(|layout| layout.image);
    let target_size = layout.map_or([shell[2], shell[3]], |layout| {
        [layout.window[2], layout.window[3]]
    });
    let Some(target) =
        offscreen_pin_position(shell, image, target_size, target_image, displays, work)?
    else {
        return Ok(false);
    };
    let placement = place_offscreen_pin_window(window, target, target_size, shell);
    let (position, size) = match pin_physical_geometry(window) {
        Ok(geometry) => geometry,
        Err(error) => return Err(placement.err().unwrap_or(error)),
    };
    let divisor = pin_desktop_divisor(window.scale_factor().map_err(|error| error.to_string())?);
    let shell = pin_snap_rect(position, size, divisor, None).ok_or("贴图窗口尺寸无效。")?;
    let visible_layout = layout.map(|mut layout| {
        layout.image = pin_image_in_shell(layout, shell);
        layout
    });
    let image_area = pin_area_at(position, size, visible_layout, divisor);
    let image_position = [image_area.x, image_area.y].map(i32::try_from);
    let [Ok(x), Ok(y)] = image_position else {
        return Err("贴图位置超出可用范围。".into());
    };
    {
        let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        let Some(pin) = pins.get_mut(window.label()) else {
            return Ok(false);
        };
        let dimensions = pin.thumbnail_region().map_or_else(
            || {
                let image = pin.rendered_image();
                [image.width, image.height]
            },
            |region| [region.width, region.height],
        );
        pin.zoom = pin
            .zoom
            .rebased([x, y], [image_area.width, image_area.height], dimensions)?;
        if let Some(layout) = pin.layout.as_mut() {
            layout.window[..2].copy_from_slice(&shell[..2]);
        }
    }
    placement?;
    let image = visible_layout.map(|layout| layout.image);
    if offscreen_pin_position(shell, image, target_size, target_image, displays, work)?.is_some() {
        return Err("贴图仍在显示器范围外，请重试。".into());
    }
    window.is_visible().map_err(|error| error.to_string())
}

#[cfg(target_os = "windows")]
fn place_offscreen_pin_window(
    window: &WebviewWindow,
    target: [f64; 2],
    size: [f64; 2],
    _current_shell: [f64; 4],
) -> Result<(), String> {
    if !target
        .iter()
        .all(|value| (f64::from(i32::MIN)..=f64::from(i32::MAX)).contains(value))
        || !size
            .iter()
            .all(|value| (1.0..=f64::from(i32::MAX)).contains(value))
    {
        return Err("贴图窗口尺寸或位置超出可用范围。".into());
    }
    place_physical_window(
        window,
        target.map(|value| value.round() as i32),
        size.map(|value| value.round() as u32),
    )
}

#[cfg(not(target_os = "windows"))]
fn place_offscreen_pin_window(
    window: &WebviewWindow,
    target: [f64; 2],
    size: [f64; 2],
    current_shell: [f64; 4],
) -> Result<(), String> {
    window
        .set_position(tauri::LogicalPosition::new(target[0], target[1]))
        .map_err(|error| error.to_string())?;
    let resize = if size != [current_shell[2], current_shell[3]] {
        window
            .set_size(tauri::LogicalSize::new(size[0], size[1]))
            .map_err(|error| error.to_string())
    } else {
        Ok(())
    };
    // Cocoa applies both setters on its dispatch queue after the Tauri calls return.
    let confirmed = crate::selection::selection_poll::wait_for_window_bounds(
        std::time::Duration::from_millis(500),
        || {
            let (position, native_size) = pin_physical_geometry(window)?;
            let divisor = window.scale_factor().map_err(|error| error.to_string())?;
            let shell =
                pin_snap_rect(position, native_size, divisor, None).ok_or("贴图窗口尺寸无效。")?;
            let tolerance = 1.0 / divisor;
            let expected = [target[0], target[1], size[0], size[1]];
            Ok(shell != current_shell
                && shell
                    .iter()
                    .zip(expected)
                    .all(|(actual, expected)| (actual - expected).abs() <= tolerance))
        },
    )
    .map(|_| ())
    .map_err(|_| "未能确认贴图的新位置或尺寸，请重试。".to_owned());
    resize.and(confirmed)
}

pub(crate) fn restore_recently_closed_pin(app: &AppHandle) -> Result<usize, String> {
    let capture = app.state::<CaptureState>();
    let _gate = capture
        .gate
        .try_lock()
        .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
    capture.check_editor_scroll_idle()?;
    restore_recently_closed_pin_with_capture_gate(app)
}

fn restore_recently_closed_pin_with_capture_gate(app: &AppHandle) -> Result<usize, String> {
    if crate::lifecycle::is_quitting(app) {
        return Err("Pinora 正在退出。".into());
    }
    let state = app.state::<ImageWindows>();
    let mut recently_closed = state
        .recently_closed
        .lock()
        .map_err(|_| "贴图关闭记录不可用。")?;
    let limit = crate::settings::recoverable_closed_pin_limit(app);
    apply_closed_pin_limit(app, &state, &mut recently_closed, limit)?;
    let (index, label, window) = loop {
        let (index, label) = {
            let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
            let Some(index) = recently_closed.recoverable.iter().rposition(|label| {
                pins.get(label)
                    .is_some_and(|pin| pin.closed && !pin.visibility.group_inactive)
            }) else {
                return Ok(0);
            };
            (index, recently_closed.recoverable[index].clone())
        };
        let Some(window) = app.get_webview_window(&label) else {
            recently_closed.recoverable.remove(index);
            continue;
        };
        let pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        if !pins
            .get(&label)
            .is_some_and(|pin| pin.closed && !pin.visibility.group_inactive)
        {
            recently_closed.recoverable.remove(index);
            continue;
        }
        if active_pin_count(&pins) >= MAX_ACTIVE_PINS {
            return Err(
                "所有分组共可打开 8 张贴图。可按 Shift+Esc 销毁一张活动贴图后重试。".into(),
            );
        }
        break (index, label, window);
    };
    window.show().map_err(|error| error.to_string())?;
    let (click_through, temporarily_hidden) = {
        let mut pins = state.pins.lock().map_err(|_| "Pin state unavailable")?;
        let Some(pin) = pins.get_mut(&label) else {
            recently_closed.recoverable.remove(index);
            return Ok(0);
        };
        pin.closed = false;
        pin.visibility.hidden = false;
        let temporarily_hidden = std::mem::take(&mut pin.visibility.temporarily_hidden);
        (pin.click_through, temporarily_hidden)
    };
    let label = label.as_str();
    let restored = (|| -> Result<(), String> {
        if temporarily_hidden {
            notify_temporary_pin_visibility(&window, false)?;
        }
        window
            .emit_to(label, "pinora://pin-restored", PinLifecycleEvent { label })
            .map_err(|error| error.to_string())
    })();
    if let Err(error) = restored {
        if let Some(pin) = state
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .get_mut(label)
        {
            pin.closed = true;
            pin.visibility.hidden = true;
            pin.visibility.temporarily_hidden = temporarily_hidden;
        }
        if temporarily_hidden {
            let _ = notify_temporary_pin_visibility(&window, true);
        }
        let hidden = window.hide();
        return Err(match hidden {
            Ok(()) => format!("无法恢复贴图（{error}）。"),
            Err(hide_error) => format!("无法恢复贴图（{error}），重新隐藏失败（{hide_error}）。"),
        });
    }
    recently_closed.recoverable.remove(index);
    if !click_through {
        let _ = window.set_focus();
    }
    Ok(1)
}

#[tauri::command]
pub async fn restore_pins(
    window: WebviewWindow,
    recently_closed: Option<bool>,
    off_screen: Option<bool>,
    temporarily_hidden: Option<bool>,
) -> Result<usize, String> {
    if window.label() != "main" {
        return Err("Main window required".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        match (
            recently_closed.unwrap_or(false),
            off_screen.unwrap_or(false),
            temporarily_hidden.unwrap_or(false),
        ) {
            (true, false, false) => restore_recently_closed_pin(window.app_handle()),
            (false, true, false) => restore_offscreen_pins(window.app_handle()),
            (false, false, true) => restore_temporarily_hidden_pins(window.app_handle()),
            (false, false, false) => set_all_pins_hidden(window.app_handle(), false),
            _ => Err("请选择一种贴图恢复方式。".into()),
        }
    })
    .await
    .map_err(|error| error.to_string())?
}

enum PinTransformRequest {
    Appearance(ImageTransform),
    Crop(PixelRect),
    CropThumbnail,
    ColorCard(PinColorCardRequest),
}

fn check_gif_pin_identity(label: &str, image_id: Option<&str>) -> Result<(), &'static str> {
    if !label.starts_with("pin-") || image_id != Some(label) {
        return Err("GIF 贴图身份无效。");
    }
    Ok(())
}

fn parse_pin_transform_request(
    label: &str,
    action: Option<ImageTransform>,
    crop: Option<PixelRect>,
    crop_thumbnail: Option<bool>,
    color_card: Option<PinColorCardRequest>,
    image_id: Option<&str>,
) -> Result<PinTransformRequest, &'static str> {
    if !label.starts_with("pin-") {
        return Err("Pin window required");
    }
    match (action, crop, crop_thumbnail, color_card) {
        (Some(action), None, None, None) => Ok(PinTransformRequest::Appearance(action)),
        (None, Some(region), None, None) if image_id == Some(label) => {
            Ok(PinTransformRequest::Crop(region))
        }
        (None, None, Some(true), None) if image_id == Some(label) => {
            Ok(PinTransformRequest::CropThumbnail)
        }
        (None, Some(_), None, None) | (None, None, Some(true), None) => {
            Err("裁剪贴图的图像身份无效。")
        }
        (None, None, None, Some(card)) if image_id == Some(label) => {
            Ok(PinTransformRequest::ColorCard(card))
        }
        (None, None, None, Some(_)) => Err("更换颜色的贴图身份无效。"),
        _ => Err("请选择一种贴图操作。"),
    }
}

fn check_pin_window_available(window: &WebviewWindow) -> Result<(), String> {
    if crate::lifecycle::is_quitting(window.app_handle())
        || !window.is_visible().map_err(|error| error.to_string())?
    {
        return Err("贴图窗口不可用。".into());
    }
    Ok(())
}

pub(crate) fn pin_crop_revision(window: &WebviewWindow) -> Result<Option<u64>, String> {
    if window.label() == "editor" {
        return Ok(None);
    }
    if !window.label().starts_with("pin-") {
        return Err("Invalid image window".into());
    }
    window
        .state::<ImageWindows>()
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .get(window.label())
        .map(|pin| Some(pin.crop_revision))
        .ok_or_else(|| "贴图已经关闭。".into())
}

pub(crate) fn check_interactive_pin(window: &WebviewWindow) -> Result<(), String> {
    check_pin_window_available(window)?;
    let windows = window.state::<ImageWindows>();
    let pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
    let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
    pin.require_interactive()?;
    pin.require_full_view()
}

fn check_pin_source_text_identity(label: &str, image_id: Option<&str>) -> Result<(), &'static str> {
    if !label.starts_with("pin-") || image_id != Some(label) {
        return Err("复制原文的贴图身份无效。");
    }
    Ok(())
}

pub(crate) fn pin_source_text(
    window: &WebviewWindow,
    image_id: Option<&str>,
) -> Result<Arc<str>, String> {
    check_pin_source_text_identity(window.label(), image_id)?;
    check_pin_window_available(window)?;
    window
        .state::<ImageWindows>()
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .get(window.label())
        .ok_or("贴图已经关闭。")?
        .copyable_source_text()
}

// The caller keeps the capture gate while reading and creating the new pin.
fn crop_pin_region(window: &WebviewWindow, region: PixelRect) -> Result<(), String> {
    check_interactive_pin(window)?;
    let app = window.app_handle();
    let retained = retained_bytes(app)?;
    let source = image_for(window)?;
    let cropped = crop_captured_image(&source, region, retained)?;
    drop(source);
    // Native close requests may arrive while the image encoder is running.
    check_interactive_pin(window)?;
    pin_imported(app, cropped, ClipboardSource::Image)
}

fn encode_pin_crop_replacement(
    cropped: &CapturedImage,
    retained: u64,
) -> Result<PinCropReplacementResponse, String> {
    let needed = preview_memory(
        cropped.width,
        cropped.height,
        cropped.png.len(),
        cropped.png.capacity(),
    )?;
    if retained
        .checked_add(needed)
        .is_none_or(|total| total > MAX_SESSION_BYTES)
    {
        return Err("Capture memory budget exceeded".into());
    }
    let len =
        base64::encoded_len(cropped.png.len(), true).ok_or("Capture memory budget exceeded")?;
    let mut png_base64 = String::new();
    png_base64
        .try_reserve_exact(len)
        .map_err(|_| "无法分配裁剪图像内存。")?;
    STANDARD.encode_string(&cropped.png, &mut png_base64);
    Ok(PinCropReplacementResponse {
        width: cropped.width,
        height: cropped.height,
        png_base64,
    })
}

fn cropped_pin_zoom(
    position: [i32; 2],
    size: [u32; 2],
    layout: Option<EditorLayout>,
    divisor: f64,
    dimensions: [u32; 2],
) -> Result<PinZoom, String> {
    let area = pin_area_at(position, size, layout, divisor);
    let client = pin_area_at(position, size, None, divisor);
    if size.contains(&0) || !client.contains_rect(area) {
        return Err("贴图窗口尺寸或位置已变化，请重试。".into());
    }
    let x = i32::try_from(area.x).map_err(|_| "贴图位置无效。")?;
    let y = i32::try_from(area.y).map_err(|_| "贴图位置无效。")?;
    PinZoom::new([x, y], [area.width, area.height], dimensions)
}

// The capture gate keeps the layout, source and thumbnail stable during the crop.
fn crop_pin_thumbnail(window: &WebviewWindow) -> Result<PinTransformResponse, String> {
    check_pin_window_available(window)?;
    let retained = retained_bytes(window.app_handle())?;
    let windows = window.state::<ImageWindows>();
    let (region, source, layout) = {
        let pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
        (
            pin.region_for_in_place_crop()?,
            pin.rendered_image().clone(),
            pin.layout,
        )
    };
    let cropped = Arc::new(crop_captured_image(&source, region, retained)?);
    let replacement = encode_pin_crop_replacement(&cropped, retained)?;
    let divisor = if cfg!(target_os = "windows") {
        1.0
    } else {
        window.scale_factor().map_err(|error| error.to_string())?
    };
    let (position, size) = pin_physical_geometry(window)?;
    let zoom = cropped_pin_zoom(
        position,
        size,
        layout,
        divisor,
        [cropped.width, cropped.height],
    )?;

    // A native close request can arrive outside the capture gate while encoding.
    check_pin_window_available(window)?;
    let mut documents = windows
        .documents
        .lock()
        .map_err(|_| "Annotation state unavailable")?;
    let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
    let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
    pin.commit_cropped_thumbnail(&source, region, cropped, zoom)?;
    documents.remove(window.label());
    Ok(PinTransformResponse {
        appearance: pin.appearance,
        layout: pin.layout,
        color_card: None,
        replacement: Some(replacement),
        gif_frame: None,
    })
}

fn check_color_card_annotations(
    has_annotations: bool,
    has_rendered_png: bool,
) -> Result<(), String> {
    match (has_annotations, has_rendered_png) {
        (true, false) => Err("请提交新颜色上的完整标注图像。".into()),
        (false, true) => Err("此颜色贴图没有需要更新的标注。".into()),
        _ => Ok(()),
    }
}

fn decode_annotated_color_card(
    source: &CapturedImage,
    encoded: String,
    retained: u64,
) -> Result<CapturedImage, String> {
    let retained = retained
        .checked_add((encoded.capacity() as u64).saturating_mul(4))
        .ok_or("标注内存预算不足。")?;
    let upper = encoded
        .len()
        .div_ceil(4)
        .checked_mul(3)
        .ok_or("标注内容过大。")?;
    if upper > preview_budget(source.width, source.height, retained)? {
        return Err("标注内容超出内存预算。".into());
    }
    let mut png = Vec::new();
    png.try_reserve_exact(upper)
        .map_err(|_| "无法分配标注图像内存。")?;
    png.resize(upper, 0);
    let decoded = STANDARD
        .decode_slice(&encoded, &mut png)
        .map_err(|_| "标注 PNG 编码无效。")?;
    drop(encoded);
    png.truncate(decoded);
    validated_png(source, png, retained)
}

// The capture gate keeps the current annotations and appearance stable while preparing pixels.
fn recolor_pin_card(
    window: &WebviewWindow,
    request: PinColorCardRequest,
) -> Result<PinTransformResponse, String> {
    check_interactive_pin(window)?;
    let app = window.app_handle();
    let windows = window.state::<ImageWindows>();
    let retained = retained_bytes(app)?;
    let (appearance, has_annotations) = {
        let documents = windows
            .documents
            .lock()
            .map_err(|_| "Annotation state unavailable")?;
        let pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
        if pin.source.color_card().is_none() {
            return Err("此贴图不是剪贴板颜色贴图。".into());
        }
        let has_annotations = documents
            .get(window.label())
            .is_some_and(|editing| !editing.document.is_empty());
        (pin.appearance, has_annotations)
    };
    let PinColorCardRequest {
        rgb,
        annotated_png_base64,
    } = request;
    check_color_card_annotations(has_annotations, annotated_png_base64.is_some())?;
    let incoming_bytes = annotated_png_base64
        .as_ref()
        .map_or(0, |encoded| (encoded.capacity() as u64).saturating_mul(4));
    let source = Arc::new(encode_color_card(
        rgb,
        retained.saturating_add(incoming_bytes),
    )?);
    let retained = retained
        .checked_add(preview_memory(
            source.width,
            source.height,
            source.png.len(),
            source.png.capacity(),
        )?)
        .ok_or("Capture memory budget exceeded")?;
    let rendered = if let Some(encoded) = annotated_png_base64 {
        Arc::new(decode_annotated_color_card(&source, encoded, retained)?)
    } else {
        source.clone()
    };
    let transformed = if appearance == ImageAppearance::default() {
        None
    } else {
        let rendered_bytes = if has_annotations {
            preview_memory(
                rendered.width,
                rendered.height,
                rendered.png.len(),
                rendered.png.capacity(),
            )?
        } else {
            0
        };
        Some(Arc::new(
            appearance.apply(&rendered, retained.saturating_add(rendered_bytes))?,
        ))
    };
    let png_base64 = STANDARD.encode(&source.png);

    // A native close request can arrive outside the capture gate while encoding.
    check_interactive_pin(window)?;
    let mut documents = windows
        .documents
        .lock()
        .map_err(|_| "Annotation state unavailable")?;
    let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
    let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
    if !pin.ready_for_update() || pin.click_through {
        return Err("贴图窗口不可用。".into());
    }
    if let Some(editing) = documents.get_mut(window.label()) {
        editing.source = source;
        editing.rendered = Arc::downgrade(&rendered);
    }
    pin.image = rendered;
    pin.transformed = transformed;
    pin.source = ClipboardSource::ColorCard(rgb);
    Ok(PinTransformResponse {
        appearance,
        layout: None,
        color_card: Some(PinColorCardResponse { rgb, png_base64 }),
        replacement: None,
        gif_frame: None,
    })
}

#[tauri::command]
pub async fn transform_pin(
    window: WebviewWindow,
    action: Option<ImageTransform>,
    crop: Option<PixelRect>,
    crop_thumbnail: Option<bool>,
    color_card: Option<PinColorCardRequest>,
    image_id: Option<String>,
    animation: Option<PinGifRequest>,
) -> Result<Option<PinTransformResponse>, String> {
    tauri::async_runtime::spawn_blocking(move || {
        if let Some(animation) = animation {
            check_gif_pin_identity(window.label(), image_id.as_deref())?;
            if action.is_some()
                || crop.is_some()
                || crop_thumbnail.is_some()
                || color_card.is_some()
            {
                return Err("请选择一种贴图操作。".into());
            }
            return pin_gif_frame(&window, animation);
        }
        let request = parse_pin_transform_request(
            window.label(),
            action,
            crop,
            crop_thumbnail,
            color_card,
            image_id.as_deref(),
        )?;
        let app = window.app_handle();
        let capture = window.state::<CaptureState>();
        let _gate = capture
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        require_still_pin(&window)?;
        let action = match request {
            PinTransformRequest::Appearance(action) => action,
            PinTransformRequest::Crop(region) => {
                capture.check_editor_scroll_idle()?;
                crop_pin_region(&window, region)?;
                return Ok(None);
            }
            PinTransformRequest::CropThumbnail => {
                capture.check_editor_scroll_idle()?;
                return crop_pin_thumbnail(&window).map(Some);
            }
            PinTransformRequest::ColorCard(card) => {
                capture.check_editor_scroll_idle()?;
                return recolor_pin_card(&window, card).map(Some);
            }
        };
        if crate::lifecycle::is_quitting(app)
            || !window.is_visible().map_err(|error| error.to_string())?
        {
            return Err("贴图窗口不可用。".into());
        }
        let windows = window.state::<ImageWindows>();
        let (old, appearance, image, layout) = {
            let pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
            let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
            let appearance = pin.appearance.transformed(action);
            if pin.appearance.orientation != appearance.orientation {
                pin.require_full_view()?;
            }
            (pin.appearance, appearance, pin.image.clone(), pin.layout)
        };
        if old == appearance {
            return Ok(Some(PinTransformResponse {
                appearance,
                layout: None,
                color_card: None,
                replacement: None,
                gif_frame: None,
            }));
        }
        let transformed = if appearance == ImageAppearance::default() {
            None
        } else {
            Some(Arc::new(appearance.apply(&image, retained_bytes(app)?)?))
        };
        let image_size = [image.width, image.height];
        let dimensions = appearance.orientation.dimensions(image_size);
        let axes_changed = old.orientation.swaps_axes() != appearance.orientation.swaps_axes();
        let geometry = if axes_changed {
            let monitor = window
                .current_monitor()
                .map_err(|error| error.to_string())?
                .ok_or("Monitor unavailable")?;
            let scale = window.scale_factor().map_err(|error| error.to_string())?;
            let divisor = if cfg!(target_os = "windows") {
                1.0
            } else {
                scale
            };
            let previous = pin_area(&window, layout, divisor)?;
            let work = monitor.work_area();
            let fit = (f64::from(work.size.width) / f64::from(previous.height))
                .min(f64::from(work.size.height) / f64::from(previous.width))
                .min(1.0);
            let width = (f64::from(previous.height) * fit).round().max(1.0) as u32;
            let height = (f64::from(previous.width) * fit).round().max(1.0) as u32;
            let centered =
                |start: i64, old_size: u32, new_size: u32, work_start: i32, work_size: u32| {
                    (start + (i64::from(old_size) - i64::from(new_size)) / 2).clamp(
                        i64::from(work_start),
                        i64::from(work_start) + i64::from(work_size.saturating_sub(new_size)),
                    )
                };
            let area = Rect {
                x: centered(
                    previous.x,
                    previous.width,
                    width,
                    work.position.x,
                    work.size.width,
                ),
                y: centered(
                    previous.y,
                    previous.height,
                    height,
                    work.position.y,
                    work.size.height,
                ),
                width,
                height,
            };
            let next_layout = layout.map(|layout| {
                pin_toolbar_layout(
                    area,
                    [
                        f64::from(work.position.x),
                        f64::from(work.position.y),
                        f64::from(work.size.width),
                        f64::from(work.size.height),
                    ],
                    scale,
                    cfg!(target_os = "windows"),
                    layout.alignment,
                )
            });
            let zoom = PinZoom::new([area.x as i32, area.y as i32], [width, height], dimensions)?;
            if let Err(error) = place_pin_area(&window, area, next_layout, divisor) {
                let _ = place_pin_area(&window, previous, layout, divisor);
                return Err(error);
            }
            Some((
                next_layout,
                next_layout.unwrap_or_else(|| image_only_layout([width, height], divisor)),
                zoom,
            ))
        } else {
            None
        };
        let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
        pin.appearance = appearance;
        pin.transformed = transformed;
        let layout = geometry.map(|(layout, view, zoom)| {
            pin.layout = layout;
            pin.zoom = zoom;
            view
        });
        Ok(Some(PinTransformResponse {
            appearance,
            layout,
            color_card: None,
            replacement: None,
            gif_frame: None,
        }))
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn set_image_toolbar(
    window: WebviewWindow,
    open: bool,
) -> Result<PinToolbarResponse, String> {
    tauri::async_runtime::spawn_blocking(move || {
        if !window.label().starts_with("pin-") {
            return Err("Pin window required".into());
        }
        let capture = window.state::<CaptureState>();
        let _gate = capture
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        let annotation_preferences = open
            .then(|| crate::settings::annotation_preferences(window.app_handle()))
            .transpose()?;
        let alignment = if open {
            crate::settings::toolbar_alignment(window.app_handle())?
        } else {
            Default::default()
        };
        let windows = window.state::<ImageWindows>();
        let _close = windows
            .recently_closed
            .lock()
            .map_err(|_| "贴图关闭记录不可用。")?;
        let (old, regional) = {
            let pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
            let pin = pins.get(window.label()).ok_or("贴图已经关闭。")?;
            pin.require_open()?;
            (pin.layout, pin.thumbnail_region().is_some())
        };
        if let Some(layout) = old.filter(|_| open) {
            return Ok(PinToolbarResponse {
                layout,
                annotation_preferences,
            });
        }
        let scale = window.scale_factor().map_err(|error| error.to_string())?;
        let divisor = if cfg!(target_os = "windows") {
            1.0
        } else {
            scale
        };
        let area = pin_area(&window, old, divisor)?;
        let layout = if open {
            let monitor = window
                .current_monitor()
                .map_err(|error| error.to_string())?
                .ok_or("Monitor unavailable")?;
            let work = monitor.work_area();
            Some(pin_toolbar_layout(
                area,
                [
                    f64::from(work.position.x),
                    f64::from(work.position.y),
                    f64::from(work.size.width),
                    f64::from(work.size.height),
                ],
                scale,
                cfg!(target_os = "windows"),
                alignment,
            ))
        } else {
            None
        };
        let (layout, divisor) = if regional {
            place_region_pin_toolbar(&window, area, layout, divisor)?
        } else {
            place_pin_area(&window, area, layout, divisor)?;
            (layout, divisor)
        };
        windows
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .get_mut(window.label())
            .ok_or("贴图已经关闭。")?
            .layout = layout;
        Ok(PinToolbarResponse {
            layout: layout.unwrap_or_else(|| image_only_layout([area.width, area.height], divisor)),
            annotation_preferences,
        })
    })
    .await
    .map_err(|error| error.to_string())?
}

pub(crate) fn require_full_pin_view(window: &WebviewWindow) -> Result<(), String> {
    window
        .state::<ImageWindows>()
        .pins
        .lock()
        .map_err(|_| "Pin state unavailable")?
        .get(window.label())
        .ok_or("贴图已经关闭。")?
        .require_full_view()
}

pub(crate) fn validate_annotation_window(
    window: &WebviewWindow,
    image_id: &str,
) -> Result<(), String> {
    if window.label() == "editor" {
        check_editor_generation(window, Some(image_id))?;
    } else if !window.label().starts_with("pin-") || image_id != window.label() {
        return Err("标注窗口身份无效。".into());
    } else {
        require_full_pin_view(window)?;
    }
    image_for(window)?;
    if !window.is_visible().map_err(|error| error.to_string())? {
        return Err("图片窗口已关闭。".into());
    }
    Ok(())
}

pub(crate) fn replace_annotated_image(
    window: &WebviewWindow,
    edited: Arc<CapturedImage>,
    document: pinora_core::annotation::AnnotationDocument,
) -> Result<(), String> {
    let windows = window.state::<ImageWindows>();
    let transformed = if window.label().starts_with("pin-") {
        let appearance = windows
            .pins
            .lock()
            .map_err(|_| "Pin state unavailable")?
            .get(window.label())
            .ok_or("贴图已经关闭。")?
            .appearance;
        if appearance == ImageAppearance::default() {
            None
        } else {
            let retained = retained_bytes(window.app_handle())?
                .saturating_add(edited.png.capacity() as u64)
                .saturating_add(document.memory_bytes());
            Some(Arc::new(appearance.apply(&edited, retained)?))
        }
    } else {
        None
    };
    let mut documents = windows
        .documents
        .lock()
        .map_err(|_| "Annotation state unavailable")?;
    if window.label() == "editor" {
        let state = window.state::<CaptureState>();
        let revision = state
            .revision
            .load(Ordering::Acquire)
            .checked_add(1)
            .ok_or("截图序号已耗尽。")?;
        let mut preview = state
            .preview
            .lock()
            .map_err(|_| "Preview state unavailable")?;
        let source = documents
            .get("editor")
            .map(|editing| editing.source.clone())
            .or_else(|| preview.clone())
            .ok_or("当前没有截图。")?;
        documents.insert(
            "editor".into(),
            EditingImage {
                source,
                rendered: Arc::downgrade(&edited),
                document,
            },
        );
        *preview = Some(edited.clone());
        state.revision.store(revision, Ordering::Release);
        state.saved.store(false, Ordering::Release);
        drop(preview);
        drop(documents);
        crate::recent::captured(window.app_handle(), edited);
        let _ = window
            .app_handle()
            .emit_to("main", "pinora://preview-edited", ());
    } else {
        let mut pins = windows.pins.lock().map_err(|_| "Pin state unavailable")?;
        let pin = pins.get_mut(window.label()).ok_or("贴图已经关闭。")?;
        pin.require_full_view()?;
        let source = documents
            .get(window.label())
            .map(|editing| editing.source.clone())
            .unwrap_or_else(|| pin.image.clone());
        documents.insert(
            window.label().into(),
            EditingImage {
                source,
                rendered: Arc::downgrade(&edited),
                document,
            },
        );
        pin.image = edited;
        pin.transformed = transformed;
    }
    Ok(())
}
