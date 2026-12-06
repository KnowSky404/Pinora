use std::{
    cmp::Reverse,
    collections::HashMap,
    io::Cursor,
    path::PathBuf,
    sync::{
        atomic::{AtomicBool, AtomicU64, AtomicUsize, Ordering},
        Arc, Mutex, MutexGuard, TryLockError, Weak,
    },
    time::{Duration, Instant, SystemTime, UNIX_EPOCH},
};

use base64::{engine::general_purpose::STANDARD, Engine};
use image::ImageFormat;
use pinora_core::{
    capture::{same_display_layout, CapturedImage, Display},
    composition::{desktop_bounds, MAX_SESSION_BYTES},
    config::DEFAULT_RECENT_LIMIT,
    output::{decode_captured_pixels, encode_whiteboard},
    recent::{RecentEntry, RecentSource, RecentStore, RecentTicket},
    selection::{CaptureAction, Rect},
};
use serde::Serialize;
use tauri::{App, AppHandle, Emitter, Manager, WebviewWindow};
use tauri_plugin_dialog::{DialogExt, MessageDialogButtons, MessageDialogKind};

use crate::{image_window, lifecycle, settings, CaptureState};

enum ArchiveStatus {
    Pending,
    Ready(String),
    Failed(Option<RecentTicket>, String),
}

#[derive(Debug)]
pub(crate) struct RegionReplayMetadata {
    pub(crate) bounds: Rect,
    pub(crate) revision: u64,
    pub(crate) session_token: u64,
    pub(crate) displays: Vec<Display>,
}

impl RegionReplayMetadata {
    fn has_valid_bounds(&self) -> bool {
        let Ok([left, top, right, bottom]) = desktop_bounds(&self.displays) else {
            return false;
        };
        let Rect {
            x,
            y,
            width,
            height,
        } = self.bounds;
        width != 0
            && height != 0
            && x >= left
            && y >= top
            && x.checked_add(i64::from(width))
                .is_some_and(|end| end <= right)
            && y.checked_add(i64::from(height))
                .is_some_and(|end| end <= bottom)
    }
}

struct ReplayEntry {
    entry: RecentEntry,
    metadata: Arc<RegionReplayMetadata>,
}

#[derive(Clone)]
pub(crate) struct ArchivedReplay {
    pub(crate) bounds: Rect,
    pub(crate) revision: u64,
    receipt: ArchiveReceipt,
}

struct Current {
    image: Weak<CapturedImage>,
    captured_at_ms: u64,
    status: ArchiveStatus,
    replay: Option<Arc<RegionReplayMetadata>>,
}

#[derive(Default)]
struct View {
    entries: Vec<RecentEntry>,
    directory: PathBuf,
    replays: HashMap<String, ReplayEntry>,
    warning: Option<String>,
    current: Option<Current>,
    pending: Option<Arc<CapturedImage>>,
}

impl View {
    fn replace_entries(&mut self, directory: PathBuf, entries: Vec<RecentEntry>) {
        if self.directory == directory {
            self.replays
                .retain(|_, replay| entries.contains(&replay.entry));
        } else {
            self.replays.clear();
        }
        self.directory = directory;
        self.entries = entries;
        if let Some(current) = self.current.as_mut().filter(|current| {
            matches!(&current.status, ArchiveStatus::Ready(id)
                if !self.entries.iter().any(|entry| &entry.id == id))
        }) {
            current.status =
                ArchiveStatus::Failed(None, "上一张截图的暂存条目已移除，可重新暂存。".into());
        }
    }

    fn remember_replay(&mut self, entry: RecentEntry, metadata: Arc<RegionReplayMetadata>) {
        if entry.source == RecentSource::Region
            && self.entries.contains(&entry)
            && metadata.revision != 0
            && metadata.has_valid_bounds()
        {
            self.replays
                .insert(entry.id.clone(), ReplayEntry { entry, metadata });
        }
    }

    fn replay_regions(&self, displays: &[Display], session_token: u64) -> Vec<ArchivedReplay> {
        let mut replays: Vec<_> = self
            .entries
            .iter()
            .filter_map(|entry| {
                let replay = self.replays.get(&entry.id)?;
                let metadata = &replay.metadata;
                (metadata.session_token == session_token
                    && same_display_layout(&metadata.displays, displays))
                .then(|| ArchivedReplay {
                    bounds: metadata.bounds,
                    revision: metadata.revision,
                    receipt: ArchiveReceipt {
                        id: entry.id.clone(),
                        directory: self.directory.clone(),
                    },
                })
            })
            .collect();
        replays.sort_by_key(|item| Reverse(item.revision));
        replays
    }

    fn replay_entry(&self, item: &ArchivedReplay) -> Option<&RecentEntry> {
        let replay = self.replays.get(&item.receipt.id)?;
        (self.directory == item.receipt.directory
            && replay.metadata.revision == item.revision
            && replay.metadata.bounds == item.bounds
            && self.entries.contains(&replay.entry))
        .then_some(&replay.entry)
    }
}

#[derive(Default)]
pub struct RecentState {
    store: Mutex<Option<RecentStore>>,
    view: Mutex<View>,
    transition: Mutex<()>,
    thumbnail_serial: Mutex<()>,
    thumbnail_requests: AtomicUsize,
    thumbnail_loading: AtomicBool,
    shortcut_waiting: AtomicBool,
    thumbnail_bytes: AtomicU64,
    opening_bytes: AtomicU64,
    archive_check: Mutex<()>,
}

const THUMBNAIL_CACHE_BYTES: u64 = 8 * 1024 * 1024;
const MAX_THUMBNAIL_REQUESTS: usize = 8;
const THUMBNAIL_WAIT: Duration = Duration::from_secs(30);
const SHORTCUT_WAIT: Duration = Duration::from_secs(10);
const GATE_POLL: Duration = Duration::from_millis(10);

impl RecentState {
    pub fn lock_transition(&self) -> MutexGuard<'_, ()> {
        self.transition
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
    }

    fn thumbnail_slot(&self) -> Result<ThumbnailSlot<'_>, String> {
        self.thumbnail_requests
            .fetch_update(Ordering::SeqCst, Ordering::SeqCst, |count| {
                (count < MAX_THUMBNAIL_REQUESTS).then_some(count + 1)
            })
            .map_err(|_| "缩略图请求过多，请稍后重试。")?;
        Ok(ThumbnailSlot(self))
    }

    fn thumbnail_gate<'a>(&'a self, gate: &'a Mutex<()>) -> Result<ThumbnailLoading<'a>, String> {
        let deadline = Instant::now() + THUMBNAIL_WAIT;
        loop {
            if !self.shortcut_waiting.load(Ordering::SeqCst) {
                // Mark before trying the gate so a shortcut cannot miss its owner.
                self.thumbnail_loading.store(true, Ordering::SeqCst);
                match gate.try_lock() {
                    Ok(guard) => {
                        return Ok(ThumbnailLoading {
                            guard: Some(guard),
                            state: self,
                        })
                    }
                    Err(TryLockError::Poisoned(_)) => {
                        self.thumbnail_loading.store(false, Ordering::SeqCst);
                        return Err("Capture state unavailable".into());
                    }
                    Err(TryLockError::WouldBlock) => {
                        self.thumbnail_loading.store(false, Ordering::SeqCst);
                    }
                }
            }
            if Instant::now() >= deadline {
                return Err("截图正在进行，缩略图读取超时。".into());
            }
            std::thread::sleep(GATE_POLL);
        }
    }

    pub fn capture_gate<'a>(
        &self,
        gate: &'a Mutex<()>,
    ) -> Result<Option<MutexGuard<'a, ()>>, String> {
        match gate.try_lock() {
            Ok(guard) => return Ok(Some(guard)),
            Err(TryLockError::Poisoned(_)) => return Err("Capture state unavailable".into()),
            Err(TryLockError::WouldBlock) => {}
        }
        if !self.thumbnail_loading.load(Ordering::SeqCst)
            || self
                .shortcut_waiting
                .compare_exchange(false, true, Ordering::SeqCst, Ordering::SeqCst)
                .is_err()
        {
            return Ok(None);
        }
        let _priority = ShortcutPriority(&self.shortcut_waiting);
        let deadline = Instant::now() + SHORTCUT_WAIT;
        loop {
            match gate.try_lock() {
                Ok(guard) => return Ok(Some(guard)),
                Err(TryLockError::Poisoned(_)) => return Err("Capture state unavailable".into()),
                Err(TryLockError::WouldBlock) => {}
            }
            if !self.thumbnail_loading.load(Ordering::SeqCst) {
                return Ok(None);
            }
            if Instant::now() >= deadline {
                return Err("近期图片读取超时，请重试截图。".into());
            }
            std::thread::sleep(GATE_POLL);
        }
    }

    pub fn replacement_gate<'a>(&self, gate: &'a Mutex<()>) -> Result<MutexGuard<'a, ()>, String> {
        if let Some(guard) = self.capture_gate(gate)? {
            return Ok(guard);
        }
        wait_for_lock(
            gate,
            Duration::from_secs(1),
            "截图或输出正在进行，请稍后重试。",
        )
    }

    pub fn lock_capture_transition(&self) -> Result<MutexGuard<'_, ()>, String> {
        wait_for_lock(
            &self.transition,
            Duration::from_secs(5),
            "近期图片仍在暂存，请稍后重试。",
        )
    }
}

fn wait_for_lock<'a>(
    lock: &'a Mutex<()>,
    timeout: Duration,
    message: &str,
) -> Result<MutexGuard<'a, ()>, String> {
    let deadline = Instant::now() + timeout;
    loop {
        match lock.try_lock() {
            Ok(guard) => return Ok(guard),
            Err(TryLockError::Poisoned(_)) => return Err("截图状态不可用。".into()),
            Err(TryLockError::WouldBlock) if Instant::now() >= deadline => {
                return Err(message.into());
            }
            Err(TryLockError::WouldBlock) => std::thread::sleep(GATE_POLL),
        }
    }
}

struct ThumbnailSlot<'a>(&'a RecentState);

impl Drop for ThumbnailSlot<'_> {
    fn drop(&mut self) {
        self.0.thumbnail_requests.fetch_sub(1, Ordering::SeqCst);
    }
}

struct ThumbnailLoading<'a> {
    guard: Option<MutexGuard<'a, ()>>,
    state: &'a RecentState,
}

impl Drop for ThumbnailLoading<'_> {
    fn drop(&mut self) {
        drop(self.guard.take());
        self.state.thumbnail_loading.store(false, Ordering::SeqCst);
    }
}

struct ShortcutPriority<'a>(&'a AtomicBool);

impl Drop for ShortcutPriority<'_> {
    fn drop(&mut self) {
        self.0.store(false, Ordering::SeqCst);
    }
}

struct ImageBudget<'a>(&'a AtomicU64);

impl Drop for ImageBudget<'_> {
    fn drop(&mut self) {
        self.0.store(0, Ordering::SeqCst);
    }
}

// The PNG is dropped before its reservation; the decoder and thumbnail buffers
// are declared after this value and therefore drop first as well.
struct ThumbnailWork<'a> {
    image: CapturedImage,
    _budget: ImageBudget<'a>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Entry {
    id: String,
    captured_at_ms: u64,
    width: u32,
    height: u32,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct RecentStatus {
    default_limit: u16,
    entries: Vec<Entry>,
    limit: u16,
    directory: String,
    pending: bool,
    retryable: bool,
    warning: Option<String>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct RecentFeedback {
    pending: bool,
    retryable: bool,
    warning: Option<String>,
}

pub struct PreviewCheck {
    pub required: bool,
    pub revision: String,
}

fn main_only(window: &WebviewWindow) -> Result<(), String> {
    if window.label() == "main" {
        Ok(())
    } else {
        Err("Main window required".into())
    }
}

fn combine(first: Option<String>, second: Option<String>) -> Option<String> {
    match (first, second) {
        (Some(a), Some(b)) => Some(format!("{a}；{b}")),
        (Some(a), None) | (None, Some(a)) => Some(a),
        (None, None) => None,
    }
}

fn directory(app: &AppHandle) -> Result<PathBuf, String> {
    let (_, configured) = settings::recent_settings(app)?;
    if let Some(directory) = configured {
        return Ok(directory);
    }
    let destination = default_directory(app)?;
    let legacy = app
        .path()
        .data_dir()
        .map_err(|error| error.to_string())?
        .join(crate::app_profile::LEGACY_PROFILE_DIRECTORY);
    crate::app_profile::move_entry(
        &legacy,
        destination.parent().ok_or("无法定位应用数据目录。")?,
        "recent",
    )
    .map_err(|error| error.to_string())?;
    Ok(destination)
}

fn default_directory(app: &AppHandle) -> Result<PathBuf, String> {
    let parent = crate::profile_data_dir(app).map_err(|error| error.to_string())?;
    std::fs::create_dir_all(&parent).map_err(|error| error.to_string())?;
    Ok(parent.join("recent"))
}

fn open_store(app: &AppHandle) -> Result<RecentStore, String> {
    let lock = crate::profile_config_dir(app)
        .map_err(|error| error.to_string())?
        .join("recent.lock");
    RecentStore::open(directory(app)?, lock)
}

fn changed(app: &AppHandle) {
    let _ = app.emit_to("main", "pinora://recent-changed", ());
    let _ = app.emit_to("editor", "pinora://recent-changed", ());
}

pub fn setup(app: &App) {
    let handle = app.handle();
    let state = handle.state::<RecentState>();
    let result = (|| {
        if let Ok((_, configured)) = settings::recent_settings(handle) {
            let attempted = configured.or_else(|| {
                crate::profile_data_dir(handle)
                    .ok()
                    .map(|parent| parent.join("recent"))
            });
            if let (Some(attempted), Ok(mut view)) = (attempted, state.view.lock()) {
                view.directory = attempted;
            }
        }
        let configured = directory(handle)?;
        if let Ok(mut view) = state.view.lock() {
            view.directory = configured;
        }
        let mut store = open_store(handle)?;
        let (limit, _) = settings::recent_settings(handle)?;
        let warning = combine(store.take_warning(), store.resize_with(limit, || Ok(()))?);
        let entries = store.list()?;
        let directory = store.directory().to_path_buf();
        *state.store.lock().map_err(|_| "近期图片存储不可用。")? = Some(store);
        let mut view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
        view.replace_entries(directory, entries);
        view.warning = warning;
        Ok::<_, String>(())
    })();
    if let Err(error) = result {
        if let Ok(mut view) = state.view.lock() {
            view.warning = Some(format!("近期图片不可用：{error}"));
        }
    }
    changed(handle);
}

/// Reopen history after a failed startup configuration is repaired; keep the current preview.
pub fn settings_recovered(app: &AppHandle) {
    let state = app.state::<RecentState>();
    let result = (|| {
        let mut guard = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
        if guard.is_some() {
            return Ok(());
        }
        let mut store = open_store(app)?;
        let (limit, _) = settings::recent_settings(app)?;
        let entries = store.list()?;
        let warning = combine(
            store.take_warning(),
            (entries.len() > usize::from(limit))
                .then(|| "现有近期图片超过设置上限，可保存数量并确认缩容。".to_owned()),
        );
        let directory = store.directory().to_path_buf();
        *guard = Some(store);
        let mut view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
        view.replace_entries(directory, entries);
        view.warning = warning;
        Ok::<(), String>(())
    })();
    if let Err(error) = result {
        if let Ok(mut view) = state.view.lock() {
            view.warning = Some(format!("近期图片不可用：{error}"));
        }
    }
    changed(app);
}

pub fn pending_bytes(
    app: &AppHandle,
    current_preview: Option<&Arc<CapturedImage>>,
) -> Result<u64, String> {
    let state = app.state::<RecentState>();
    let view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
    view.pending
        .as_ref()
        .filter(|image| !current_preview.is_some_and(|current| Arc::ptr_eq(image, current)))
        .map_or(0, |image| image.png.capacity() as u64)
        .checked_add(state.thumbnail_bytes.load(Ordering::SeqCst))
        .and_then(|bytes| bytes.checked_add(state.opening_bytes.load(Ordering::SeqCst)))
        .and_then(|bytes| bytes.checked_add(THUMBNAIL_CACHE_BYTES))
        .ok_or_else(|| "Capture memory budget exceeded".into())
}

fn snapshot(app: &AppHandle) -> Result<RecentStatus, String> {
    let (limit, configured) = settings::recent_settings(app)?;
    let state = app.state::<RecentState>();
    let view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
    let current_warning = view
        .current
        .as_ref()
        .and_then(|current| match &current.status {
            ArchiveStatus::Failed(_, error) => Some(format!("当前截图未暂存：{error}")),
            _ => None,
        });
    let directory = if view.directory.as_os_str().is_empty() {
        configured.unwrap_or_default()
    } else {
        view.directory.clone()
    };
    Ok(RecentStatus {
        default_limit: DEFAULT_RECENT_LIMIT,
        entries: view
            .entries
            .iter()
            .map(|entry| Entry {
                id: entry.id.clone(),
                captured_at_ms: entry.captured_at_ms,
                width: entry.width,
                height: entry.height,
            })
            .collect(),
        limit,
        directory: directory.display().to_string(),
        pending: view
            .current
            .as_ref()
            .is_some_and(|current| matches!(current.status, ArchiveStatus::Pending)),
        retryable: view
            .current
            .as_ref()
            .is_some_and(|current| matches!(current.status, ArchiveStatus::Failed(..))),
        warning: combine(view.warning.clone(), current_warning),
    })
}

fn cleanup_ticket(app: AppHandle, ticket: RecentTicket) {
    std::thread::spawn(move || {
        let state = app.state::<RecentState>();
        let result = state
            .store
            .lock()
            .map_err(|_| "近期图片存储不可用。".to_owned())
            .and_then(|mut store| {
                store
                    .as_mut()
                    .ok_or_else(|| "近期图片存储不可用。".to_owned())?
                    .abandon(&ticket)
            });
        let warning = match result {
            Ok(warning) => warning,
            Err(error) => Some(error),
        };
        if let Some(warning) = warning {
            if let Ok(mut view) = state.view.lock() {
                view.warning = combine(view.warning.take(), Some(warning));
            }
            changed(&app);
        }
    });
}

fn same(current: &Current, image: &Arc<CapturedImage>) -> bool {
    current
        .image
        .upgrade()
        .is_some_and(|item| Arc::ptr_eq(&item, image))
}

fn now_ms() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis()
        .min(u64::MAX as u128) as u64
}

enum ArchiveRequest {
    Capture(Option<RegionReplayMetadata>),
    Retry,
}

#[derive(Debug)]
struct Scheduled {
    ticket: Option<RecentTicket>,
    old_ticket: Option<RecentTicket>,
    captured_at_ms: u64,
    replay: Option<Arc<RegionReplayMetadata>>,
}

fn schedule(
    view: &mut View,
    image: &Arc<CapturedImage>,
    request: ArchiveRequest,
) -> Result<Scheduled, (String, Option<RecentTicket>)> {
    let previous = view.current.take();
    let scheduled = match request {
        ArchiveRequest::Retry => match previous {
            Some(mut current) if same(&current, image) => {
                match std::mem::replace(&mut current.status, ArchiveStatus::Pending) {
                    ArchiveStatus::Failed(ticket, _) => Scheduled {
                        ticket,
                        old_ticket: None,
                        captured_at_ms: current.captured_at_ms,
                        replay: current.replay,
                    },
                    status => {
                        current.status = status;
                        view.current = Some(current);
                        return Err(("当前截图无需重试暂存。".into(), None));
                    }
                }
            }
            other => {
                view.current = other;
                return Err(("当前截图已变化，请重试。".into(), None));
            }
        },
        ArchiveRequest::Capture(replay) => Scheduled {
            ticket: None,
            old_ticket: previous.and_then(|current| match current.status {
                ArchiveStatus::Failed(ticket, _) => ticket,
                _ => None,
            }),
            captured_at_ms: now_ms(),
            replay: replay.map(Arc::new),
        },
    };
    if view.pending.is_some() {
        let error = "上一张截图仍在暂存，请稍后重试。".to_string();
        view.current = Some(Current {
            image: Arc::downgrade(image),
            captured_at_ms: scheduled.captured_at_ms,
            status: ArchiveStatus::Failed(scheduled.ticket, error.clone()),
            replay: scheduled.replay,
        });
        return Err((error, scheduled.old_ticket));
    }
    view.pending = Some(image.clone());
    view.current = Some(Current {
        image: Arc::downgrade(image),
        captured_at_ms: scheduled.captured_at_ms,
        status: ArchiveStatus::Pending,
        replay: scheduled.replay.clone(),
    });
    Ok(scheduled)
}

fn start(
    app: &AppHandle,
    image: Arc<CapturedImage>,
    request: ArchiveRequest,
) -> Result<(), String> {
    let state = app.state::<RecentState>();
    let result = {
        let mut view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
        schedule(&mut view, &image, request)
    };
    let scheduled = match result {
        Ok(scheduled) => scheduled,
        Err((error, old_ticket)) => {
            if let Some(old) = old_ticket {
                cleanup_ticket(app.clone(), old);
            }
            changed(app);
            return Err(error);
        }
    };
    changed(app);
    let app = app.clone();
    std::thread::spawn(move || archive(app, image, scheduled));
    Ok(())
}

fn archive(
    app: AppHandle,
    image: Arc<CapturedImage>,
    Scheduled {
        mut ticket,
        old_ticket,
        captured_at_ms,
        replay,
    }: Scheduled,
) {
    let state = app.state::<RecentState>();
    let mut warning = None;
    let transition = state.lock_transition();
    let result = (|| {
        if lifecycle::is_quitting(&app) {
            return Err("Pinora 正在退出。".into());
        }
        let mut guard = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
        if guard.is_none() {
            let mut store = open_store(&app)?;
            warning = combine(warning.take(), store.take_warning());
            *guard = Some(store);
        }
        let store = guard.as_mut().ok_or("近期图片存储不可用。")?;
        if let Some(old) = old_ticket {
            warning = combine(
                warning.take(),
                match store.abandon(&old) {
                    Ok(warning) => warning,
                    Err(error) => Some(error),
                },
            );
        }
        if ticket.is_none() {
            ticket = Some(store.reserve()?);
        }
        let (limit, _) = settings::recent_settings(&app)?;
        let result = store.insert(
            ticket.as_ref().ok_or("近期图片身份不可用。")?,
            captured_at_ms,
            &image,
            limit,
        )?;
        warning = combine(warning.take(), result.warning);
        let entries = store.list()?;
        Ok::<_, String>((entries, store.directory().to_path_buf(), result.entry))
    })();

    let mut stale_ticket = None;
    if let Ok(mut view) = state.view.lock() {
        let is_current = view
            .current
            .as_ref()
            .is_some_and(|current| same(current, &image));
        match result {
            Ok((entries, directory, entry)) => {
                view.replace_entries(directory, entries);
                view.warning = warning;
                if is_current {
                    if let Some(current) = &mut view.current {
                        current.status = ArchiveStatus::Ready(entry.id.clone());
                        current.replay = None;
                    }
                }
                if let Some(replay) = replay {
                    view.remember_replay(entry, replay);
                }
            }
            Err(error) => {
                crate::diagnostics::record("recent.archive.failed");
                if is_current {
                    if let Some(current) = &mut view.current {
                        current.status = ArchiveStatus::Failed(ticket, error.clone());
                    }
                } else {
                    view.warning = combine(
                        view.warning.take(),
                        Some(format!("旧截图暂存失败：{error}")),
                    );
                    stale_ticket = ticket;
                }
            }
        }
        view.pending = None;
        drop(image);
    } else {
        drop(image);
    }
    drop(transition);
    if let Some(ticket) = stale_ticket {
        let cleanup = state
            .store
            .lock()
            .map_err(|_| "近期图片存储不可用。".to_owned())
            .and_then(|mut store| {
                store
                    .as_mut()
                    .ok_or_else(|| "近期图片存储不可用。".to_owned())?
                    .abandon(&ticket)
            });
        if let Err(error) = cleanup {
            if let Ok(mut view) = state.view.lock() {
                view.warning = combine(view.warning.take(), Some(error));
            }
        }
    }
    changed(&app);
}

pub fn captured(app: &AppHandle, image: Arc<CapturedImage>) {
    if start(app, image, ArchiveRequest::Capture(None)).is_err() {
        crate::diagnostics::record("recent.archive.failed");
    }
}

pub(crate) fn captured_region(
    app: &AppHandle,
    image: Arc<CapturedImage>,
    metadata: RegionReplayMetadata,
) {
    if start(app, image, ArchiveRequest::Capture(Some(metadata))).is_err() {
        crate::diagnostics::record("recent.archive.failed");
    }
}

#[derive(Clone)]
pub(crate) struct ArchiveReceipt {
    id: String,
    directory: PathBuf,
}

pub(crate) fn replay_regions(
    app: &AppHandle,
    displays: &[Display],
    session_token: u64,
) -> Vec<ArchivedReplay> {
    app.state::<RecentState>()
        .view
        .lock()
        .map(|view| view.replay_regions(displays, session_token))
        .unwrap_or_default()
}

pub(crate) fn replay_available(app: &AppHandle, item: &ArchivedReplay) -> bool {
    app.state::<RecentState>()
        .view
        .lock()
        .is_ok_and(|view| view.replay_entry(item).is_some())
}

// The capture gate and transition are already held by the selection worker.
pub(crate) fn load_replay(
    app: &AppHandle,
    item: &ArchivedReplay,
    retained: u64,
) -> Result<CapturedImage, String> {
    let state = app.state::<RecentState>();
    let store = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
    let store = store.as_ref().ok_or("近期图片存储不可用。")?;
    let entry = state
        .view
        .lock()
        .map_err(|_| "近期图片状态不可用。")?
        .replay_entry(item)
        .cloned()
        .ok_or("该截图已不可回放。")?;
    load_replay_entry(store, item, &entry, retained)
}

fn load_replay_entry(
    store: &RecentStore,
    item: &ArchivedReplay,
    entry: &RecentEntry,
    retained: u64,
) -> Result<CapturedImage, String> {
    if store.directory() != item.receipt.directory.as_path() || entry.id != item.receipt.id {
        return Err("近期图片目录或截图身份已变化。".into());
    }
    if !store.list()?.contains(entry) {
        return Err("该截图已不可回放。".into());
    }
    store.load_reserved(&entry.id, retained)
}

pub fn wait_for_archive(
    app: &AppHandle,
    image: &Weak<CapturedImage>,
) -> Result<ArchiveReceipt, String> {
    let state = app.state::<RecentState>();
    let deadline = Instant::now() + Duration::from_secs(5);
    loop {
        {
            let view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
            match view
                .current
                .as_ref()
                .filter(|current| current.image.ptr_eq(image))
            {
                Some(current) => match &current.status {
                    ArchiveStatus::Ready(id) => {
                        return Ok(ArchiveReceipt {
                            id: id.clone(),
                            directory: view.directory.clone(),
                        });
                    }
                    ArchiveStatus::Failed(_, error) => {
                        return Err(format!("上一张截图暂存失败：{error}"));
                    }
                    ArchiveStatus::Pending => (),
                },
                None => return Err("上一张截图尚未暂存。".into()),
            }
        }
        if Instant::now() >= deadline {
            return Err("上一张截图仍在暂存，请稍后重试。".into());
        }
        std::thread::sleep(Duration::from_millis(20));
    }
}

pub fn verify_archived_image(
    app: &AppHandle,
    image: &Weak<CapturedImage>,
    receipt: &ArchiveReceipt,
) -> Result<(), String> {
    let state = app.state::<RecentState>();
    let _check = state
        .archive_check
        .try_lock()
        .map_err(|_| "上一张截图仍在验证暂存，请稍后重试。")?;
    let ArchiveReceipt { id, directory } = receipt;
    let check = {
        let store = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
        let store = store.as_ref().ok_or("近期图片存储不可用。")?;
        if store.directory() != directory.as_path() {
            return Err("近期图片目录已变化，请重试。".into());
        }
        store.snapshot_entry_check(id.clone())?
    };
    let result = check.verify().and_then(|valid| {
        if valid {
            Ok(())
        } else {
            Err("上一张截图的暂存条目已移除，请重新暂存。".into())
        }
    });
    if let Err(error) = &result {
        let store = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
        if !store
            .as_ref()
            .is_some_and(|store| check.matches_store(store))
        {
            return Err("近期图片在校验期间已变化，请重试。".into());
        }
        let mut view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
        if &view.directory == directory {
            view.replays.remove(id);
            if let Some(current) = view
                .current
                .as_mut()
                .filter(|current| current.image.ptr_eq(image))
            {
                if matches!(&current.status, ArchiveStatus::Ready(current_id) if current_id == id) {
                    current.status = ArchiveStatus::Failed(None, error.clone());
                }
            }
        }
        drop(view);
        drop(store);
        changed(app);
    }
    result
}

pub fn check_archive(
    app: &AppHandle,
    image: &Weak<CapturedImage>,
    receipt: &ArchiveReceipt,
) -> Result<(), String> {
    let state = app.state::<RecentState>();
    let view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
    let ArchiveReceipt { id, directory } = receipt;
    if &view.directory != directory
        || !view.entries.iter().any(|entry| &entry.id == id)
        || !view.current.as_ref().is_some_and(|current| {
            current.image.ptr_eq(image)
                && matches!(&current.status, ArchiveStatus::Ready(current_id) if current_id == id)
        })
    {
        return Err("上一张截图的暂存状态已变化，请重试。".into());
    }
    Ok(())
}

pub fn cleared(app: &AppHandle) {
    let ticket = app
        .state::<RecentState>()
        .view
        .lock()
        .ok()
        .and_then(|mut view| {
            view.current
                .take()
                .and_then(|current| match current.status {
                    ArchiveStatus::Failed(ticket, _) => ticket,
                    _ => None,
                })
        });
    if let Some(ticket) = ticket {
        cleanup_ticket(app.clone(), ticket);
    }
    changed(app);
}

pub fn check_locked(state: &CaptureState) -> PreviewCheck {
    PreviewCheck {
        required: state.annotations_editing.load(Ordering::Acquire),
        revision: state.revision.load(Ordering::Acquire).to_string(),
    }
}

pub fn authorize_locked(
    state: &CaptureState,
    revision: &str,
    confirmed: bool,
) -> Result<(), String> {
    authorize_revision(
        state.revision.load(Ordering::Acquire),
        revision,
        state.annotations_editing.load(Ordering::Acquire),
        confirmed,
    )
}

fn authorize_revision(
    current: u64,
    revision: &str,
    required: bool,
    confirmed: bool,
) -> Result<(), String> {
    if revision != current.to_string() {
        return Err("当前截图已变化，请重新操作。".into());
    }
    if required && !confirmed {
        return Err("当前标注尚在编辑，请先提交后重试。".into());
    }
    Ok(())
}

fn prepare_replacement_locked(
    app: &AppHandle,
    capture: &CaptureState,
    guard: MutexGuard<'_, ()>,
    preview_overhead: u64,
) -> Result<String, String> {
    capture.check_editor_scroll_idle()?;
    let check = check_locked(capture);
    if !check.required {
        return Ok(check.revision);
    }
    let editor = app.get_webview_window("editor").ok_or("截图窗口不可用。")?;
    let image_id = image_window::editor_image_id(&editor);
    drop(guard);
    crate::annotations::flush_editor_for_replacement(&editor, image_id, preview_overhead, false)
        .map(|(revision, _)| revision)
}

#[tauri::command]
pub async fn prepare_preview_replacement(
    app: AppHandle,
    window: WebviewWindow,
    entry: Option<crate::CaptureEntry>,
) -> Result<String, String> {
    main_only(&window)?;
    let requested = Instant::now();
    let source = crate::capture_entry_label(entry);
    crate::diagnostics::record(&format!("preview_check.requested source={source}"));
    tauri::async_runtime::spawn_blocking(move || {
        let result = (|| {
            let state = app.state::<CaptureState>();
            let recent = app.state::<RecentState>();
            let _guard = recent
                .capture_gate(&state.gate)?
                .ok_or("截图或输出正在进行。")?;
            crate::diagnostics::record(&format!(
                "preview_check.gate.ready source={source} elapsed_ms={}",
                requested.elapsed().as_millis()
            ));
            prepare_replacement_locked(&app, &state, _guard, 0)
        })();
        crate::diagnostics::record(&format!(
            "preview_check.finished source={source} ok={} elapsed_ms={}",
            result.is_ok(),
            requested.elapsed().as_millis()
        ));
        result
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recent_status(app: AppHandle, window: WebviewWindow) -> Result<RecentStatus, String> {
    main_only(&window)?;
    tauri::async_runtime::spawn_blocking(move || snapshot(&app))
        .await
        .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recent_feedback(
    app: AppHandle,
    window: WebviewWindow,
    image_id: String,
) -> Result<RecentFeedback, String> {
    if window.label() != "editor" {
        return Err("Screenshot window required".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        image_window::check_editor_generation(&window, Some(&image_id))?;
        let image = Arc::downgrade(&image_window::image_for(&window)?);
        // Feedback only needs the image identity. Keep it off the capture/output gate.
        let state = app.state::<RecentState>();
        let view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
        image_window::check_editor_generation(&window, Some(&image_id))?;
        let current = view
            .current
            .as_ref()
            .filter(|current| current.image.ptr_eq(&image));
        let current_warning = current.and_then(|current| match &current.status {
            ArchiveStatus::Failed(_, error) => Some(format!("截图未暂存：{error}")),
            _ => None,
        });
        Ok(RecentFeedback {
            pending: current
                .is_some_and(|current| matches!(current.status, ArchiveStatus::Pending)),
            retryable: current
                .is_some_and(|current| matches!(current.status, ArchiveStatus::Failed(..))),
            warning: combine(view.warning.clone(), current_warning),
        })
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recent_retry(app: AppHandle, window: WebviewWindow) -> Result<RecentStatus, String> {
    main_only(&window)?;
    tauri::async_runtime::spawn_blocking(move || {
        let capture = app.state::<CaptureState>();
        let recent = app.state::<RecentState>();
        let _guard = recent
            .capture_gate(&capture.gate)?
            .ok_or("截图或输出正在进行。")?;
        let image = capture
            .preview
            .lock()
            .map_err(|_| "Preview state unavailable")?
            .clone()
            .ok_or("当前没有截图。")?;
        start(&app, image, ArchiveRequest::Retry)?;
        snapshot(&app)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recent_thumbnail(
    app: AppHandle,
    window: WebviewWindow,
    id: String,
) -> Result<String, String> {
    main_only(&window)?;
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<RecentState>();
        let _slot = state.thumbnail_slot()?;
        let deadline = Instant::now() + THUMBNAIL_WAIT;
        let _serial = loop {
            match state.thumbnail_serial.try_lock() {
                Ok(guard) => break guard,
                Err(TryLockError::Poisoned(_)) => return Err("缩略图状态不可用。".into()),
                Err(TryLockError::WouldBlock) if Instant::now() >= deadline => {
                    return Err("缩略图读取超时，请稍后重试。".into());
                }
                Err(TryLockError::WouldBlock) => std::thread::sleep(GATE_POLL),
            }
        };
        let capture = app.state::<CaptureState>();
        let store_deadline = Instant::now() + THUMBNAIL_WAIT;
        let work = loop {
            let _loading = state.thumbnail_gate(&capture.gate)?;
            let store = match state.store.try_lock() {
                Ok(store) => store,
                Err(TryLockError::Poisoned(_)) => return Err("近期图片存储不可用。".into()),
                Err(TryLockError::WouldBlock) => {
                    // A background archive may hold the store for slow I/O. Do
                    // not hold the screenshot gate while waiting for it.
                    drop(_loading);
                    if Instant::now() >= store_deadline {
                        return Err("近期图片存储正忙，请稍后重试。".into());
                    }
                    std::thread::sleep(GATE_POLL);
                    continue;
                }
            };
            let retained = image_window::retained_bytes(&app)?;
            let image = store
                .as_ref()
                .ok_or("近期图片存储不可用。")?
                .load_png_reserved(&id, retained)?;
            drop(store);
            let raster = u64::from(image.width) * u64::from(image.height) * 4;
            // Keep the PNG, the bounded decoder workspace, and the small thumbnail response.
            let bytes = image.png.capacity() as u64 + raster * 2 + 8 * 1024 * 1024 + 512 * 1024;
            if retained
                .checked_add(bytes)
                .is_none_or(|n| n > MAX_SESSION_BYTES)
            {
                return Err("Capture memory budget exceeded".into());
            }
            state.thumbnail_bytes.store(bytes, Ordering::SeqCst);
            break ThumbnailWork {
                image,
                _budget: ImageBudget(&state.thumbnail_bytes),
            };
        };
        let image = &work.image;
        let rgba = decode_captured_pixels(&image.png, image.width, image.height)?;
        let pixels = image::RgbaImage::from_raw(image.width, image.height, rgba)
            .ok_or("近期图片尺寸无效。")?;
        let thumb = image::DynamicImage::ImageRgba8(pixels).thumbnail(160, 100);
        let mut png = Cursor::new(Vec::new());
        thumb
            .write_to(&mut png, ImageFormat::Png)
            .map_err(|error| error.to_string())?;
        Ok(STANDARD.encode(png.into_inner()))
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn open_whiteboard(
    window: WebviewWindow,
    width: u32,
    height: u32,
    transparent: bool,
) -> Result<(), String> {
    main_only(&window)?;
    tauri::async_runtime::spawn_blocking(move || {
        let app = window.app_handle();
        let capture = app.state::<CaptureState>();
        let recent = app.state::<RecentState>();
        let gate = recent
            .capture_gate(&capture.gate)?
            .ok_or("截图或输出正在进行。")?;
        if lifecycle::is_quitting(app) {
            return Err("Pinora 正在退出。".into());
        }
        let preview_revision = prepare_replacement_locked(app, &capture, gate, 0)?;
        let gate = recent.replacement_gate(&capture.gate).inspect_err(|_| {
            image_window::queue_suspended_editor_restore(app);
        })?;
        let _guard = image_window::RestoreSuspendedEditor::new(app, gate, None);
        capture.check_editor_scroll_idle()?;
        let _transition = recent.lock_capture_transition()?;
        if lifecycle::is_quitting(app) {
            return Err("Pinora 正在退出。".into());
        }
        authorize_locked(&capture, &preview_revision, false)?;
        image_window::check_suspended_archive(app)?;
        crate::selection::dismiss(app)?;
        crate::selection::wait_for_clear(app)?;
        image_window::release_closed_editor(app)?;
        let image = Arc::new(encode_whiteboard(
            width,
            height,
            transparent,
            image_window::retained_bytes(app)?,
        )?);
        image_window::verify_suspended_archive(app)?;
        let revision = capture
            .revision
            .load(Ordering::Acquire)
            .checked_add(1)
            .ok_or("截图序号已耗尽。")?;
        let previous = capture
            .preview
            .lock()
            .map_err(|_| "Preview state unavailable")?
            .replace(image.clone());
        if let Err(error) = image_window::prepare_editor(
            app,
            &image,
            previous.as_ref(),
            None,
            Some(CaptureAction::Pencil),
            None,
        ) {
            *capture
                .preview
                .lock()
                .map_err(|_| "Preview state unavailable")? = previous;
            return Err(error);
        }
        drop(previous);
        capture.annotations_editing.store(false, Ordering::Release);
        capture.revision.store(revision, Ordering::Release);
        capture.saved.store(false, Ordering::Release);
        cleared(app);
        let _ = app.emit_to("editor", "pinora://preview-changed", ());
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recent_open(app: AppHandle, window: WebviewWindow, id: String) -> Result<(), String> {
    main_only(&window)?;
    tauri::async_runtime::spawn_blocking(move || {
        let capture = app.state::<CaptureState>();
        let recent = app.state::<RecentState>();
        let gate = recent
            .capture_gate(&capture.gate)?
            .ok_or("截图或输出正在进行。")?;
        capture.check_editor_scroll_idle()?;
        let transition = recent.lock_capture_transition()?;
        if lifecycle::is_quitting(&app) {
            return Err("Pinora 正在退出。".into());
        }
        if recent.opening_bytes.load(Ordering::SeqCst) != 0 {
            return Err("近期图片正在打开。".into());
        }
        let retained = image_window::retained_bytes(&app)?;
        let _budget = ImageBudget(&recent.opening_bytes);
        let (entry, image) = {
            let guard = recent.store.lock().map_err(|_| "近期图片存储不可用。")?;
            let store = guard.as_ref().ok_or("近期图片存储不可用。")?;
            let entry = store
                .list()?
                .into_iter()
                .find(|entry| entry.id == id)
                .ok_or("近期图片不存在或已被淘汰。")?;
            let image = Arc::new(store.load_png_reserved(&id, retained)?);
            (entry, image)
        };
        image_window::editor_load_peak(&image)?;
        recent
            .opening_bytes
            .store(image.png.capacity() as u64, Ordering::SeqCst);
        // Keep the selected PNG alive if saving the current annotation evicts its history entry.
        let was_editing = capture.annotations_editing.load(Ordering::Acquire);
        let (_gate, _transition) = if was_editing {
            drop(transition);
            let revision = prepare_replacement_locked(&app, &capture, gate, 0)?;
            let gate = recent.replacement_gate(&capture.gate).inspect_err(|_| {
                image_window::queue_suspended_editor_restore(&app);
            })?;
            capture.check_editor_scroll_idle()?;
            let gate = image_window::RestoreSuspendedEditor::new(&app, gate, None);
            let transition = recent.lock_capture_transition()?;
            authorize_locked(&capture, &revision, false)?;
            image_window::check_suspended_archive(&app)?;
            (gate, transition)
        } else {
            (
                image_window::RestoreSuspendedEditor::new(&app, gate, None),
                transition,
            )
        };
        if lifecycle::is_quitting(&app) {
            return Err("Pinora 正在退出。".into());
        }
        image_window::verify_suspended_archive(&app)?;
        let revision = capture
            .revision
            .load(Ordering::Acquire)
            .checked_add(1)
            .ok_or("截图序号已耗尽。")?;
        let previous = capture
            .preview
            .lock()
            .map_err(|_| "Preview state unavailable")?
            .replace(image.clone());
        recent.opening_bytes.store(0, Ordering::SeqCst);
        if let Err(error) =
            image_window::prepare_editor(&app, &image, previous.as_ref(), None, None, None)
        {
            *capture
                .preview
                .lock()
                .map_err(|_| "Preview state unavailable")? = previous;
            return Err(error);
        }
        drop(previous);
        crate::selection::dismiss(&app)?;
        let mut view = recent.view.lock().map_err(|_| "近期图片状态不可用。")?;
        capture.annotations_editing.store(false, Ordering::Release);
        capture.revision.store(revision, Ordering::Release);
        capture.saved.store(false, Ordering::Release);
        let status = if !was_editing || view.entries.iter().any(|listed| listed.id == id) {
            ArchiveStatus::Ready(id)
        } else {
            ArchiveStatus::Failed(None, "选择的图片已从近期图片中淘汰，可重新暂存。".into())
        };
        let old_ticket = view
            .current
            .replace(Current {
                image: Arc::downgrade(&image),
                captured_at_ms: entry.captured_at_ms,
                status,
                replay: None,
            })
            .and_then(|current| match current.status {
                ArchiveStatus::Failed(ticket, _) => ticket,
                _ => None,
            });
        drop(view);
        if let Some(ticket) = old_ticket {
            cleanup_ticket(app.clone(), ticket);
        }
        let _ = app.emit_to("editor", "pinora://preview-changed", ());
        changed(&app);
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recent_remove(
    app: AppHandle,
    window: WebviewWindow,
    id: Option<String>,
) -> Result<Option<RecentStatus>, String> {
    main_only(&window)?;
    tauri::async_runtime::spawn_blocking(move || {
        let capture = app.state::<CaptureState>();
        let state = app.state::<RecentState>();
        let _guard = state
            .capture_gate(&capture.gate)?
            .ok_or("截图或输出正在进行。")?;
        let _transition = state.lock_transition();
        if lifecycle::is_quitting(&app) {
            return Err("Pinora 正在退出。".into());
        }
        if state
            .view
            .lock()
            .map_err(|_| "近期图片状态不可用。")?
            .pending
            .is_some()
        {
            return Err("近期图片正在暂存，请稍后清理。".into());
        }
        let mut guard = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
        let store = guard.as_mut().ok_or("近期图片存储不可用。")?;
        let entries = store.list()?;
        if id
            .as_ref()
            .is_some_and(|id| !entries.iter().any(|entry| &entry.id == id))
        {
            return Err("近期图片不存在或已被淘汰。".into());
        }
        if entries.is_empty() {
            return snapshot(&app).map(Some);
        }
        let message = if id.is_some() {
            "确定清理这张暂存图片？此操作无法撤销；已另存的文件和打开的图片不受影响。".to_owned()
        } else {
            format!(
                "确定清空全部 {} 张暂存图片？此操作无法撤销；已另存的文件和打开的图片不受影响。",
                entries.len()
            )
        };
        if !app
            .dialog()
            .message(message)
            .title("清理近期图片")
            .parent(&window)
            .kind(MessageDialogKind::Warning)
            .buttons(MessageDialogButtons::OkCancel)
            .blocking_show()
        {
            return Ok(None);
        }
        let warning = store.remove(id.as_deref())?;
        let mut view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
        view.replace_entries(store.directory().to_path_buf(), store.list()?);
        view.warning = combine(view.warning.take(), warning);
        drop(view);
        drop(guard);
        changed(&app);
        snapshot(&app).map(Some)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recent_set_limit(
    app: AppHandle,
    window: WebviewWindow,
    limit: u16,
) -> Result<Option<RecentStatus>, String> {
    main_only(&window)?;
    if !(1..=100).contains(&limit) {
        return Err("请输入 1 到 100 之间的整数。".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let capture = app.state::<CaptureState>();
        let state = app.state::<RecentState>();
        let _capture_guard = state
            .capture_gate(&capture.gate)?
            .ok_or("截图或输出正在进行。")?;
        let _transition = state.lock_transition();
        if lifecycle::is_quitting(&app) {
            return Err("Pinora 正在退出。".into());
        }
        let mut guard = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
        let store = guard.as_mut().ok_or("近期图片存储不可用。")?;
        let remove = store.list()?.len().saturating_sub(usize::from(limit));
        if remove > 0
            && !app
                .dialog()
                .message(format!("将淘汰最旧的 {remove} 张暂存图片，是否继续？"))
                .title("调整近期图片数量")
                .parent(&window)
                .kind(MessageDialogKind::Warning)
                .buttons(MessageDialogButtons::OkCancel)
                .blocking_show()
        {
            return Ok(None);
        }
        let (_, directory) = settings::recent_settings(&app)?;
        let mut setting_warning = None;
        let warning = store.resize_with(limit, || {
            setting_warning = settings::save_recent_settings(&app, limit, directory)?;
            Ok(())
        })?;
        let mut view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
        view.replace_entries(store.directory().to_path_buf(), store.list()?);
        view.warning = combine(setting_warning, warning);
        drop(view);
        drop(guard);
        changed(&app);
        snapshot(&app).map(Some)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn recent_choose_directory(
    app: AppHandle,
    window: WebviewWindow,
    reset: Option<bool>,
) -> Result<Option<RecentStatus>, String> {
    main_only(&window)?;
    tauri::async_runtime::spawn_blocking(move || {
        let reset = reset.unwrap_or(false);
        let target = if reset {
            default_directory(&app)?
        } else {
            let Some(selected) = app
                .dialog()
                .file()
                .set_parent(&window)
                .blocking_pick_folder()
            else {
                return Ok(None);
            };
            selected
                .into_path()
                .map_err(|error| error.to_string())?
                .join("Pinora-Recent")
        };
        let capture = app.state::<CaptureState>();
        let state = app.state::<RecentState>();
        let _capture_guard = state
            .capture_gate(&capture.gate)?
            .ok_or("截图或输出正在进行。")?;
        let _transition = state.lock_transition();
        if lifecycle::is_quitting(&app) {
            return Err("Pinora 正在退出。".into());
        }
        let mut guard = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
        let store = guard.as_mut().ok_or("近期图片存储不可用。")?;
        let (limit, _) = settings::recent_settings(&app)?;
        let mut setting_warning = None;
        let warning = store.migrate(target, |path| {
            setting_warning =
                settings::save_recent_settings(&app, limit, (!reset).then(|| path.to_path_buf()))?;
            Ok(())
        })?;
        let mut view = state.view.lock().map_err(|_| "近期图片状态不可用。")?;
        view.replace_entries(store.directory().to_path_buf(), store.list()?);
        view.warning = combine(setting_warning, warning);
        drop(view);
        drop(guard);
        changed(&app);
        snapshot(&app).map(Some)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn open_recent_directory(app: AppHandle, window: WebviewWindow) -> Result<(), String> {
    main_only(&window)?;
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<RecentState>();
        let guard = state.store.lock().map_err(|_| "近期图片存储不可用。")?;
        let store = guard.as_ref().ok_or("近期图片存储不可用。")?;
        // Validate the store identity before passing its existing directory to the OS.
        store.list()?;
        #[cfg(target_os = "windows")]
        let mut command = std::process::Command::new("explorer.exe");
        #[cfg(not(target_os = "windows"))]
        let mut command = std::process::Command::new("open");
        command
            .arg(store.directory())
            .spawn()
            .map_err(|error| format!("无法打开所在目录：{error}"))?;
        Ok(())
    })
    .await
    .map_err(|error| error.to_string())?
}

#[cfg(test)]
mod tests {
    use super::{
        authorize_revision, check_locked, load_replay_entry, schedule, ArchiveRequest,
        ArchiveStatus, Current, ImageBudget, RecentState, RegionReplayMetadata, View,
        MAX_THUMBNAIL_REQUESTS,
    };
    use pinora_core::{
        capture::{CaptureSource, CapturedImage, CoordinateSpace, Display},
        composition::MAX_SESSION_BYTES,
        output::encode_preview_png,
        recent::{RecentEntry, RecentStore, RecentTicket},
        selection::Rect,
    };
    use std::path::PathBuf;
    use std::sync::{
        atomic::{AtomicU64, Ordering},
        Arc, Mutex,
    };
    use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

    struct ReplayTestDirectory(PathBuf);

    impl ReplayTestDirectory {
        fn new() -> Self {
            static NEXT: AtomicU64 = AtomicU64::new(0);
            let path = std::env::temp_dir().join(format!(
                "pinora-replay-{}-{}-{}",
                std::process::id(),
                SystemTime::now()
                    .duration_since(UNIX_EPOCH)
                    .unwrap()
                    .as_nanos(),
                NEXT.fetch_add(1, Ordering::Relaxed),
            ));
            std::fs::create_dir(&path).unwrap();
            Self(path)
        }
    }

    impl Drop for ReplayTestDirectory {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.0);
        }
    }

    fn image() -> Arc<CapturedImage> {
        Arc::new(CapturedImage {
            source: CaptureSource::Region,
            width: 1,
            height: 1,
            png: vec![1],
        })
    }

    fn replay_metadata(revision: u64, session_token: u64) -> RegionReplayMetadata {
        RegionReplayMetadata {
            bounds: Rect {
                x: -1,
                y: 2,
                width: 2,
                height: 2,
            },
            revision,
            session_token,
            displays: vec![Display {
                id: 1,
                name: "test".into(),
                x: -100,
                y: 0,
                width: 200,
                height: 200,
                scale_factor: 2.0,
                rotation: 0.0,
                primary: true,
                coordinate_space: CoordinateSpace::LogicalPoints,
            }],
        }
    }

    fn archive_replay_fixture(
        store: &mut RecentStore,
        view: &mut View,
        image: &CapturedImage,
        limit: u16,
        replay: Option<RegionReplayMetadata>,
    ) -> RecentEntry {
        let ticket = store.reserve().unwrap();
        let entry = store
            .insert(&ticket, ticket.sequence, image, limit)
            .unwrap()
            .entry;
        view.replace_entries(store.directory().to_path_buf(), store.list().unwrap());
        if let Some(replay) = replay {
            view.remember_replay(entry.clone(), Arc::new(replay));
        }
        entry
    }

    fn region_pixels() -> CapturedImage {
        CapturedImage {
            source: CaptureSource::Region,
            width: 4,
            height: 4,
            png: encode_preview_png(&[10, 20, 30, 255].repeat(16), 4, 4, 0).unwrap(),
        }
    }

    #[test]
    fn archive_replays_are_scope_and_layout_bound_and_newest_first() {
        let dir = ReplayTestDirectory::new();
        let mut store = RecentStore::open(dir.0.join("recent"), dir.0.join("recent.lock")).unwrap();
        let mut view = View::default();
        let mut image = region_pixels();
        let first = replay_metadata(3, 7);
        let displays = first.displays.clone();
        archive_replay_fixture(&mut store, &mut view, &image, 10, Some(first));
        archive_replay_fixture(&mut store, &mut view, &image, 10, None);
        archive_replay_fixture(
            &mut store,
            &mut view,
            &image,
            10,
            Some(replay_metadata(1, 7)),
        );
        archive_replay_fixture(
            &mut store,
            &mut view,
            &image,
            10,
            Some(replay_metadata(4, 8)),
        );
        let mut invalid = replay_metadata(5, 7);
        invalid.bounds.x = i64::MAX;
        archive_replay_fixture(&mut store, &mut view, &image, 10, Some(invalid));
        image.source = CaptureSource::Desktop;
        archive_replay_fixture(
            &mut store,
            &mut view,
            &image,
            10,
            Some(replay_metadata(6, 7)),
        );

        let replays = view.replay_regions(&displays, 7);
        assert_eq!(
            replays
                .iter()
                .map(|entry| entry.revision)
                .collect::<Vec<_>>(),
            [3, 1]
        );
        assert_eq!(view.replay_regions(&displays, 8)[0].revision, 4);
        assert!(view.replay_regions(&displays, 9).is_empty());
        let mut changed = displays.clone();
        changed[0].scale_factor = 1.0;
        assert!(view.replay_regions(&changed, 7).is_empty());
        assert!(view.replay_regions(&[], 7).is_empty());
        assert_eq!(replays[0].bounds, replay_metadata(3, 7).bounds);
        assert!(view.replay_entry(&replays[0]).is_some());
        let mut stale = replays[0].clone();
        stale.revision = 2;
        assert!(view.replay_entry(&stale).is_none());

        let old_directory = store.directory().to_path_buf();
        let entries = store.list().unwrap();
        let target = dir.0.join("migrated");
        assert!(store
            .migrate(target.clone(), |_| Err("settings changed".into()))
            .is_err());
        view.replace_entries(store.directory().to_path_buf(), store.list().unwrap());
        assert!(view.replay_entry(&replays[0]).is_some());
        store.migrate(target, |_| Ok(())).unwrap();
        assert_ne!(store.directory(), old_directory.as_path());
        assert_eq!(store.list().unwrap(), entries);
        view.replace_entries(store.directory().to_path_buf(), store.list().unwrap());
        assert!(view.replay_regions(&displays, 7).is_empty());
        assert!(view.replay_entry(&replays[0]).is_none());
    }

    #[test]
    fn archive_replay_load_checks_budget_digest_and_current_entries() {
        let dir = ReplayTestDirectory::new();
        let mut store = RecentStore::open(dir.0.join("recent"), dir.0.join("recent.lock")).unwrap();
        let mut view = View::default();
        let image = region_pixels();
        let first = replay_metadata(1, 7);
        let displays = first.displays.clone();
        let entry = archive_replay_fixture(&mut store, &mut view, &image, 1, Some(first));
        let item = view.replay_regions(&displays, 7).pop().unwrap();
        let loaded = load_replay_entry(&store, &item, &entry, 0).unwrap();
        assert_eq!(loaded.png, image.png);
        assert!(matches!(loaded.source, CaptureSource::Region));
        assert!(load_replay_entry(&store, &item, &entry, MAX_SESSION_BYTES).is_err());
        let mut wrong_entry = entry.clone();
        wrong_entry.captured_at_ms += 1;
        assert!(load_replay_entry(&store, &item, &wrong_entry, 0).is_err());

        let png_path = store.directory().join(format!("{}.png", entry.id));
        let mut corrupt = image.png.clone();
        let last_byte = corrupt.last_mut().unwrap();
        *last_byte ^= 1;
        std::fs::write(&png_path, &corrupt).unwrap();
        assert!(load_replay_entry(&store, &item, &entry, 0).is_err());
        std::fs::write(png_path, &image.png).unwrap();

        let replacement = archive_replay_fixture(
            &mut store,
            &mut view,
            &image,
            1,
            Some(replay_metadata(2, 7)),
        );
        assert!(view.replay_entry(&item).is_none());
        assert!(load_replay_entry(&store, &item, &entry, 0).is_err());
        let item = view.replay_regions(&displays, 7).pop().unwrap();
        store.remove(Some(&replacement.id)).unwrap();
        view.replace_entries(store.directory().to_path_buf(), store.list().unwrap());
        assert!(view.replay_entry(&item).is_none());
        assert!(load_replay_entry(&store, &item, &replacement, 0).is_err());
    }

    #[test]
    fn clearing_the_current_archive_makes_the_open_image_retryable() {
        let image = image();
        let mut view = View {
            current: Some(Current {
                image: Arc::downgrade(&image),
                captured_at_ms: 1,
                status: ArchiveStatus::Ready("removed".into()),
                replay: None,
            }),
            ..View::default()
        };
        view.replace_entries(Default::default(), Vec::new());
        assert!(matches!(
            view.current.unwrap().status,
            ArchiveStatus::Failed(None, _)
        ));
    }

    #[test]
    fn unsaved_preview_does_not_require_recovery_but_active_annotations_do() {
        let state = crate::CaptureState::default();
        *state.preview.lock().unwrap() = Some(image());
        assert!(!check_locked(&state).required);
        assert!(super::authorize_locked(&state, "0", false).is_ok());
        state.annotations_editing.store(true, Ordering::Release);
        assert!(check_locked(&state).required);
        assert!(super::authorize_locked(&state, "0", false).is_err());
        assert!(super::authorize_locked(&state, "0", true).is_ok());
        state.revision.store(1, Ordering::Release);
        assert!(super::authorize_locked(&state, "0", true).is_err());
    }

    #[test]
    fn replacement_requires_matching_revision_and_confirmation() {
        let revision = u64::MAX - 1;
        let current = revision.to_string();
        assert!(authorize_revision(revision, &current, false, false).is_ok());
        assert!(authorize_revision(revision, &current, true, false).is_err());
        assert!(authorize_revision(revision, &current, true, true).is_ok());
        assert!(authorize_revision(revision, "9007199254740992", false, true).is_err());
    }

    #[test]
    fn full_queue_returns_abandoned_ticket_and_preserves_inflight_image() {
        let inflight = image();
        let old = image();
        let next = image();
        let ticket = RecentTicket {
            id: "old".into(),
            sequence: 1,
            warning: None,
        };
        let mut view = View {
            pending: Some(inflight.clone()),
            current: Some(Current {
                image: Arc::downgrade(&old),
                captured_at_ms: 1,
                status: ArchiveStatus::Failed(Some(ticket.clone()), "disk".into()),
                replay: None,
            }),
            ..View::default()
        };
        let (_, abandon) = schedule(&mut view, &next, ArchiveRequest::Capture(None)).unwrap_err();
        assert_eq!(abandon, Some(ticket));
        assert!(Arc::ptr_eq(view.pending.as_ref().unwrap(), &inflight));
        assert!(matches!(
            view.current.unwrap().status,
            ArchiveStatus::Failed(None, _)
        ));
    }

    #[test]
    fn full_queue_keeps_the_current_retry_ticket() {
        let inflight = image();
        let current = image();
        let ticket = RecentTicket {
            id: "retry".into(),
            sequence: 2,
            warning: None,
        };
        let mut view = View {
            pending: Some(inflight),
            current: Some(Current {
                image: Arc::downgrade(&current),
                captured_at_ms: 2,
                status: ArchiveStatus::Failed(Some(ticket.clone()), "disk".into()),
                replay: Some(Arc::new(replay_metadata(2, 7))),
            }),
            ..View::default()
        };
        let (_, abandoned) = schedule(&mut view, &current, ArchiveRequest::Retry).unwrap_err();
        assert!(abandoned.is_none());
        assert!(
            matches!(view.current.as_ref().unwrap().status, ArchiveStatus::Failed(Some(ref found), _) if found == &ticket)
        );
        view.pending = None;
        let retry = schedule(&mut view, &current, ArchiveRequest::Retry).unwrap();
        assert_eq!(retry.ticket, Some(ticket));
        assert_eq!(retry.replay.unwrap().revision, 2);
    }

    #[test]
    fn archive_transition_waits_for_preview_decision() {
        let state = Arc::new(RecentState::default());
        let guard = state.lock_transition();
        let other = state.clone();
        let (sender, receiver) = std::sync::mpsc::channel();
        let thread = std::thread::spawn(move || {
            let _guard = other.lock_transition();
            sender.send(()).unwrap();
        });
        assert!(receiver
            .recv_timeout(std::time::Duration::from_millis(50))
            .is_err());
        drop(guard);
        receiver
            .recv_timeout(std::time::Duration::from_secs(1))
            .unwrap();
        thread.join().unwrap();
    }

    #[test]
    fn shortcut_waits_for_one_thumbnail_and_coalesces_duplicates() {
        let state = Arc::new(RecentState::default());
        let gate = Arc::new(Mutex::new(()));
        let loading = state.thumbnail_gate(&gate).unwrap();
        let worker_state = state.clone();
        let worker_gate = gate.clone();
        let (send, recv) = std::sync::mpsc::channel();
        let worker = std::thread::spawn(move || {
            let guard = worker_state.capture_gate(&worker_gate).unwrap();
            send.send(guard.is_some()).unwrap();
        });
        let deadline = Instant::now() + Duration::from_secs(1);
        while !state.shortcut_waiting.load(Ordering::SeqCst) && Instant::now() < deadline {
            std::thread::yield_now();
        }
        assert!(state.shortcut_waiting.load(Ordering::SeqCst));
        assert!(state.capture_gate(&gate).unwrap().is_none());
        assert!(recv.recv_timeout(Duration::from_millis(50)).is_err());
        drop(loading);
        assert!(recv.recv_timeout(Duration::from_secs(1)).unwrap());
        worker.join().unwrap();
    }

    #[test]
    fn replacement_gate_waits_for_a_short_history_read() {
        let gate = Arc::new(Mutex::new(()));
        let reader = gate.lock().unwrap();
        let (send, recv) = std::sync::mpsc::channel();
        let worker_gate = gate.clone();
        let worker = std::thread::spawn(move || {
            send.send(
                RecentState::default()
                    .replacement_gate(&worker_gate)
                    .is_ok(),
            )
            .unwrap();
        });
        assert!(recv.recv_timeout(Duration::from_millis(30)).is_err());
        drop(reader);
        assert!(recv.recv_timeout(Duration::from_secs(1)).unwrap());
        worker.join().unwrap();
    }

    #[test]
    fn shortcut_does_not_queue_behind_an_active_capture() {
        let state = RecentState::default();
        let gate = Mutex::new(());
        let _capture = gate.lock().unwrap();
        assert!(state.capture_gate(&gate).unwrap().is_none());
        assert!(!state.shortcut_waiting.load(Ordering::SeqCst));
    }

    #[test]
    fn thumbnail_requests_and_reserved_memory_are_bounded() {
        let state = RecentState::default();
        let slots: Vec<_> = (0..MAX_THUMBNAIL_REQUESTS)
            .map(|_| state.thumbnail_slot().unwrap())
            .collect();
        assert!(state.thumbnail_slot().is_err());
        drop(slots);
        assert!(state.thumbnail_slot().is_ok());
        state.thumbnail_bytes.store(123, Ordering::SeqCst);
        let budget = ImageBudget(&state.thumbnail_bytes);
        drop(budget);
        assert_eq!(state.thumbnail_bytes.load(Ordering::SeqCst), 0);
    }
}
