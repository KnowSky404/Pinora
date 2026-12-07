use std::{
    path::PathBuf,
    sync::{
        atomic::{AtomicU8, Ordering},
        Mutex,
    },
};

use pinora_core::{
    annotation_preferences::{AnnotationMenu, AnnotationPreferenceUpdate, AnnotationPreferences},
    config::{
        AnnotationPreferencesStore, MagnifierPreferences, PinBackground, PinBorder, Settings,
        SettingsStore, DEFAULT_RECOVERABLE_CLOSED_PINS,
    },
    output::{ExportStyle, JpegQuality, OutputBorder, OutputEncoding, OutputFormat, OutputShadow},
    shortcut::{change_shortcuts, ShortcutLatch, ShortcutRegistration},
    window::ToolbarAlignment,
};
use serde::{Deserialize, Serialize};
use tauri::{App, AppHandle, Emitter, Manager, WebviewWindow};
use tauri_plugin_global_shortcut::{Code, GlobalShortcutExt, Shortcut, ShortcutState};

use crate::lifecycle;

struct Runtime {
    settings: Settings,
    store: Option<SettingsStore>,
    annotation_preferences: AnnotationPreferences,
    annotation_preferences_store: Option<AnnotationPreferencesStore>,
    annotation_preferences_error: Option<String>,
    registered: Vec<Shortcut>,
    active: Vec<Shortcut>,
    config_error: Option<String>,
    startup_load_failed: bool,
    shortcut_error: Option<String>,
    warning: Option<String>,
    plugin_ready: bool,
    initializing: bool,
}

impl Default for Runtime {
    fn default() -> Self {
        Self {
            settings: Settings::default(),
            store: None,
            annotation_preferences: AnnotationPreferences::default(),
            annotation_preferences_store: None,
            annotation_preferences_error: None,
            registered: Vec::new(),
            active: Vec::new(),
            config_error: None,
            startup_load_failed: false,
            shortcut_error: None,
            warning: None,
            plugin_ready: false,
            initializing: true,
        }
    }
}

impl Runtime {
    fn annotation_preferences_for_editor(&self) -> AnnotationPreferences {
        let mut preferences = self.annotation_preferences.clone();
        preferences.step_auto_text = self.settings.step_auto_text;
        preferences
    }

    fn load_annotation_preferences(&mut self, path: PathBuf) {
        match AnnotationPreferencesStore::load(path) {
            Ok((store, preferences)) => {
                self.annotation_preferences = preferences;
                self.annotation_preferences_store = Some(store);
                self.annotation_preferences_error = None;
            }
            Err(error) => {
                self.annotation_preferences_error = Some(format!(
                    "无法读取标注偏好文件：{error}。当前使用默认样式，请修复该文件后重启应用。"
                ));
            }
        }
    }

    fn save_annotation_preferences(
        &mut self,
        preferences: AnnotationPreferences,
    ) -> Result<Option<String>, String> {
        if preferences == self.annotation_preferences {
            return Ok(None);
        }
        if let Some(error) = &self.annotation_preferences_error {
            return Err(error.clone());
        }
        let warning = self
            .annotation_preferences_store
            .as_mut()
            .ok_or("标注偏好存储不可用。")?
            .save(&preferences)?;
        self.annotation_preferences = preferences;
        Ok(warning)
    }

    fn add_warning(&mut self, warning: String) {
        self.warning = Some(match self.warning.take() {
            Some(previous) => format!("{previous}；{warning}"),
            None => warning,
        });
    }
}

pub struct SettingsState {
    recording: std::sync::atomic::AtomicBool,
    settings_changes: Mutex<()>,
    runtime: Mutex<Runtime>,
    latch: ShortcutLatch,
    pin_latch: ShortcutLatch,
    recoverable_closed_pins: AtomicU8,
}

impl Default for SettingsState {
    fn default() -> Self {
        Self {
            recording: Default::default(),
            settings_changes: Default::default(),
            runtime: Default::default(),
            latch: Default::default(),
            pin_latch: Default::default(),
            recoverable_closed_pins: AtomicU8::new(DEFAULT_RECOVERABLE_CLOSED_PINS),
        }
    }
}

#[derive(Clone, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct EditableSettings {
    shortcut_enabled: bool,
    shortcut: String,
    pin_shortcut_enabled: bool,
    pin_shortcut: String,
    default_format: OutputFormat,
    #[serde(default)]
    jpeg_quality: Option<JpegQuality>,
    #[serde(default)]
    quick_save_directory: Option<String>,
    #[serde(default)]
    quick_save_directory_pattern: Option<String>,
    #[serde(default)]
    output_name_template: Option<String>,
    #[serde(default)]
    output_corner_radius: Option<u16>,
    #[serde(default)]
    output_border: Option<OutputBorder>,
    #[serde(default)]
    output_shadow: Option<OutputShadow>,
    #[serde(default)]
    export_background_color: Option<String>,
    always_on_top: bool,
    copy_on_complete: bool,
    #[serde(default = "step_auto_text_default")]
    step_auto_text: bool,
    selection_border_width: u8,
    selection_border_color: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    toolbar_alignment: Option<ToolbarAlignment>,
    #[serde(default)]
    picker_lowercase_hex: Option<bool>,
    #[serde(
        default,
        deserialize_with = "deserialize_magnifier_preferences",
        skip_serializing_if = "Option::is_none"
    )]
    magnifier_preferences: Option<MagnifierPreferences>,
    pin_border: PinBorder,
    #[serde(default)]
    pin_background: Option<PinBackground>,
    #[serde(default)]
    pin_thumbnail_size: Option<u16>,
    #[serde(default)]
    recoverable_closed_pins: Option<u8>,
    #[serde(default)]
    paste_file_paths_as_text: Option<bool>,
    annotation_default_menu: AnnotationMenu,
}

fn step_auto_text_default() -> bool {
    true
}

fn deserialize_magnifier_preferences<'de, D>(
    deserializer: D,
) -> Result<Option<MagnifierPreferences>, D::Error>
where
    D: serde::Deserializer<'de>,
{
    let preferences = MagnifierPreferences::deserialize(deserializer)?;
    preferences.validate().map_err(serde::de::Error::custom)?;
    Ok(Some(preferences))
}

impl EditableSettings {
    fn new(settings: &Settings, annotation_default_menu: AnnotationMenu) -> Self {
        Self {
            shortcut_enabled: settings.shortcut_enabled,
            shortcut: settings.shortcut.clone(),
            pin_shortcut_enabled: settings.pin_shortcut_enabled,
            pin_shortcut: settings.pin_shortcut.clone(),
            default_format: settings.default_format,
            jpeg_quality: Some(settings.jpeg_quality),
            quick_save_directory: Some(
                settings
                    .quick_save_directory
                    .as_ref()
                    .and_then(|path| path.to_str())
                    .unwrap_or_default()
                    .to_owned(),
            ),
            quick_save_directory_pattern: Some(
                settings
                    .quick_save_directory_pattern
                    .clone()
                    .unwrap_or_default(),
            ),
            output_name_template: Some(settings.output_name_template.clone().unwrap_or_default()),
            output_corner_radius: Some(settings.output_corner_radius),
            output_border: Some(settings.output_border.clone()),
            output_shadow: Some(settings.output_shadow.clone()),
            export_background_color: Some(
                settings.export_background_color.clone().unwrap_or_default(),
            ),
            always_on_top: settings.always_on_top,
            copy_on_complete: settings.copy_on_complete,
            step_auto_text: settings.step_auto_text,
            selection_border_width: settings.selection_border_width,
            selection_border_color: settings.selection_border_color.clone(),
            toolbar_alignment: Some(settings.toolbar_alignment),
            picker_lowercase_hex: Some(settings.picker_lowercase_hex),
            magnifier_preferences: Some(settings.magnifier_preferences),
            pin_border: settings.pin_border.clone(),
            pin_background: Some(settings.pin_background),
            pin_thumbnail_size: Some(settings.pin_thumbnail_size),
            recoverable_closed_pins: Some(settings.recoverable_closed_pins),
            paste_file_paths_as_text: Some(settings.paste_file_paths_as_text),
            annotation_default_menu,
        }
    }
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SettingsStatus {
    settings: EditableSettings,
    defaults: EditableSettings,
    config_error: Option<String>,
    can_reload_config: bool,
    shortcut_error: Option<String>,
    warning: Option<String>,
    shortcut_active: bool,
    pin_shortcut_active: bool,
    initializing: bool,
    on_top_active: Option<bool>,
}

fn status(runtime: &Runtime, window: &WebviewWindow) -> SettingsStatus {
    let warning = match (&runtime.warning, &runtime.annotation_preferences_error) {
        (Some(base), Some(preferences)) => Some(format!("{base}；{preferences}")),
        (warning, preferences) => warning.clone().or_else(|| preferences.clone()),
    };
    SettingsStatus {
        settings: EditableSettings::new(
            &runtime.settings,
            runtime.annotation_preferences.default_menu,
        ),
        defaults: EditableSettings::new(&Settings::default(), AnnotationMenu::default()),
        config_error: runtime.config_error.clone(),
        can_reload_config: can_reload_config(runtime),
        shortcut_error: runtime.shortcut_error.clone(),
        warning,
        shortcut_active: active_key(
            runtime.settings.shortcut_enabled,
            &runtime.settings.shortcut,
            &runtime.active,
        )
        .is_some(),
        pin_shortcut_active: active_key(
            runtime.settings.pin_shortcut_enabled,
            &runtime.settings.pin_shortcut,
            &runtime.active,
        )
        .is_some(),
        initializing: runtime.initializing,
        on_top_active: window.is_always_on_top().ok(),
    }
}

fn active_key(enabled: bool, value: &str, active: &[Shortcut]) -> Option<Shortcut> {
    if !enabled {
        return None;
    }
    value
        .parse::<Shortcut>()
        .ok()
        .filter(|key| active.contains(key))
}

fn can_reload_config(runtime: &Runtime) -> bool {
    runtime.startup_load_failed && runtime.registered.is_empty() && runtime.active.is_empty()
}

fn parse_key(value: &str, windows: bool) -> Result<Shortcut, String> {
    let key = value
        .parse::<Shortcut>()
        .map_err(|error| format!("快捷键无效：{error}"))?;
    if windows && key.key == Code::F12 {
        return Err("Windows 的 F12 是系统保留键，不能用作全局快捷键。".into());
    }
    Ok(key)
}

fn keys_for(settings: &Settings, windows: bool) -> Result<Vec<Shortcut>, String> {
    let mut result = Vec::new();
    for (enabled, value) in [
        (settings.shortcut_enabled, &settings.shortcut),
        (settings.pin_shortcut_enabled, &settings.pin_shortcut),
    ] {
        if enabled {
            let key = parse_key(value, windows)?;
            if result.contains(&key) {
                return Err("截图和贴图快捷键不能相同。".into());
            }
            result.push(key);
        }
    }
    Ok(result)
}

fn keys(settings: &Settings) -> Result<Vec<Shortcut>, String> {
    keys_for(settings, cfg!(target_os = "windows"))
}

fn startup_keys(
    settings: &Settings,
    windows: bool,
) -> Result<(Vec<Shortcut>, Option<String>), String> {
    let mut effective = settings.clone();
    let mut errors = Vec::new();
    for (enabled, value, action) in [
        (&mut effective.shortcut_enabled, &effective.shortcut, "截图"),
        (
            &mut effective.pin_shortcut_enabled,
            &effective.pin_shortcut,
            "贴图",
        ),
    ] {
        if *enabled
            && windows
            && value
                .parse::<Shortcut>()
                .is_ok_and(|key| key.key == Code::F12)
        {
            *enabled = false;
            errors.push(format!("{action}快捷键使用 Windows 保留的 F12，未注册。"));
        }
    }
    let keys = keys_for(&effective, windows).map_err(|error| {
        errors.push(error);
        errors.join("；")
    })?;
    Ok((keys, (!errors.is_empty()).then(|| errors.join("；"))))
}

fn update_latches(state: &SettingsState, runtime: &Runtime) {
    state
        .recoverable_closed_pins
        .store(runtime.settings.recoverable_closed_pins, Ordering::Release);
    let active = |enabled: bool, value: &str| {
        active_key(enabled, value, &runtime.active).map(|key| key.id())
    };
    state.latch.set_active(active(
        runtime.settings.shortcut_enabled,
        &runtime.settings.shortcut,
    ));
    state.pin_latch.set_active(active(
        runtime.settings.pin_shortcut_enabled,
        &runtime.settings.pin_shortcut,
    ));
}

fn changed(app: &AppHandle) {
    let _ = app.emit_to("main", "pinora://settings-changed", ());
}

fn plugin() -> tauri::plugin::TauriPlugin<tauri::Wry> {
    tauri_plugin_global_shortcut::Builder::new()
        .with_handler(|app, shortcut, event| {
            let state = app.state::<SettingsState>();
            let recording = state.recording.load(Ordering::Acquire);
            let capture = state
                .latch
                .event(shortcut.id(), event.state == ShortcutState::Pressed);
            let pin = state
                .pin_latch
                .event(shortcut.id(), event.state == ShortcutState::Pressed);
            crate::diagnostics::record(&format!(
                "shortcut.event state={:?} capture={capture} pin={pin} recording={recording}",
                event.state
            ));
            if recording {
                // Registered system hotkeys may never reach the WebView's keydown handler.
                if capture || pin {
                    let _ = app.emit_to("main", "pinora://shortcut-recorded", shortcut.to_string());
                }
                return;
            }
            if capture {
                lifecycle::request_capture(app);
            }
            if pin {
                crate::image_window::request_clipboard_pin(app);
            }
        })
        .build()
}

pub fn setup(app: &App) {
    let state = app.state::<SettingsState>();
    let mut runtime = match state.runtime.lock() {
        Ok(runtime) => runtime,
        Err(_) => return,
    };
    match crate::profile_config_dir(app.handle()) {
        Ok(dir) => {
            runtime.load_annotation_preferences(dir.join("annotation-preferences.json"));
            let path = dir.join("settings.json");
            match SettingsStore::load(path.clone()) {
                Ok((store, settings)) => {
                    runtime.settings = settings;
                    runtime.store = Some(store);
                }
                Err(error) => {
                    runtime.startup_load_failed = true;
                    runtime.config_error = Some(format!(
                        "无法读取设置文件 {}：{error}；原文件未被覆盖。",
                        path.display()
                    ))
                }
            }
        }
        Err(error) => {
            runtime.startup_load_failed = true;
            runtime.config_error = Some(format!("无法定位应用配置目录：{error}"));
        }
    }
    if let Some(window) = app.get_webview_window("main") {
        if let Err(error) = window.set_always_on_top(runtime.settings.always_on_top) {
            runtime.warning = Some(format!("无法应用窗口置顶设置：{error}"));
        }
    }
    update_latches(&state, &runtime);
    drop(runtime);
    let handle = app.handle().clone();
    let callback = handle.clone();
    if let Err(error) = handle.run_on_main_thread(move || initialize_plugin(callback)) {
        let state = app.state::<SettingsState>();
        if let Ok(mut runtime) = state.runtime.lock() {
            runtime.initializing = false;
            runtime.shortcut_error = Some(format!("无法初始化全局快捷键：{error}"));
        };
    }
}

fn initialize_plugin(app: AppHandle) {
    crate::diagnostics::record("shortcuts.begin");
    let result = app.plugin(plugin()).map_err(|error| error.to_string());
    // Registration waits for the main thread; finish here before setup reads settings again.
    finish_initialization(app, result);
    crate::diagnostics::record("shortcuts.end");
}

fn finish_initialization(app: AppHandle, result: Result<(), String>) {
    let state = app.state::<SettingsState>();
    let mut runtime = match state.runtime.lock() {
        Ok(runtime) => runtime,
        Err(_) => return,
    };
    match result {
        Err(error) => {
            runtime.initializing = false;
            runtime.shortcut_error = Some(format!("无法初始化全局快捷键：{error}"));
            drop(runtime);
            changed(&app);
        }
        Ok(()) => {
            runtime.plugin_ready = true;
            if runtime.config_error.is_none() && !lifecycle::is_quitting(&app) {
                match startup_keys(&runtime.settings, cfg!(target_os = "windows")) {
                    Err(error) => runtime.shortcut_error = Some(error),
                    Ok((next, reserved_error)) => {
                        let result = change_shortcuts(
                            &[],
                            &next,
                            &mut Registry {
                                app: &app,
                                registered: &mut runtime.registered,
                            },
                            |_| Ok(None),
                        );
                        if result.use_new {
                            runtime.active = next;
                        }
                        runtime.shortcut_error = match (reserved_error, result.error) {
                            (Some(reserved), Some(error)) => Some(format!("{reserved}；{error}")),
                            (Some(error), None) | (None, Some(error)) => Some(error),
                            (None, None) => None,
                        };
                        update_latches(&state, &runtime);
                    }
                }
            }
            runtime.initializing = false;
            drop(runtime);
            changed(&app);
        }
    }
}

/// Serialize temporary shortcut operations with configured shortcut updates.
pub(crate) fn with_shortcut_registry<T>(
    app: &AppHandle,
    operation: impl FnOnce() -> Result<T, String>,
) -> Result<T, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    if !runtime.plugin_ready {
        return Err("全局快捷键不可用。".into());
    }
    operation()
}

struct Registry<'a> {
    app: &'a AppHandle,
    registered: &'a mut Vec<Shortcut>,
}

fn registration_error(shortcut: &Shortcut, reason: &str) -> String {
    // shortcut: the pinned plugin flattens native errors to strings, recheck this prefix on upgrades.
    let explanation = if reason.starts_with("HotKey already registered:") {
        "已被其他程序或当前实例占用"
    } else {
        "注册失败"
    };
    format!(
        "快捷键 {shortcut} {explanation}。请更换组合键，或解除占用后再次点击“保存设置”重试；无法强制覆盖其他程序。系统信息：{reason}"
    )
}

impl ShortcutRegistration<Shortcut> for Registry<'_> {
    fn register(&mut self, shortcut: &Shortcut) -> Result<(), String> {
        crate::diagnostics::record("shortcut.register.begin");
        let registry = self.app.global_shortcut();
        if registry.is_registered(*shortcut) {
            return Err(registration_error(
                shortcut,
                "HotKey already registered: Pinora",
            ));
        }
        registry.register(*shortcut).map_err(|error| {
            crate::diagnostics::record("shortcut.register.failed");
            registration_error(shortcut, &error.to_string())
        })?;
        self.registered.push(*shortcut);
        crate::diagnostics::record("shortcut.register.ok");
        Ok(())
    }
    fn unregister(&mut self, shortcut: &Shortcut) -> Result<(), String> {
        crate::diagnostics::record("shortcut.unregister.begin");
        self.app
            .global_shortcut()
            .unregister(*shortcut)
            .map_err(|error| {
                crate::diagnostics::record("shortcut.unregister.failed");
                format!("无法注销快捷键 {shortcut}：{error}")
            })?;
        self.registered.retain(|value| value != shortcut);
        crate::diagnostics::record("shortcut.unregister.ok");
        Ok(())
    }
}

#[tauri::command]
pub async fn get_settings(app: AppHandle, window: WebviewWindow) -> Result<SettingsStatus, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<SettingsState>();
        let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
        Ok(status(&runtime, &window))
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn reload_settings(
    app: AppHandle,
    window: WebviewWindow,
) -> Result<SettingsStatus, String> {
    if window.label() != "main" {
        return Err("Main window required".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<SettingsState>();
        let _change = state
            .settings_changes
            .lock()
            .map_err(|_| "Settings unavailable")?;
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        let capture = app.state::<crate::CaptureState>();
        let capture_guard = capture
            .gate
            .try_lock()
            .map_err(|_| "截图或输出正在进行，请稍后重试。")?;
        let mut runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
        if !can_reload_config(&runtime) {
            return Err("当前设置状态不能直接重读，请检查文件并重启应用。".into());
        }
        if runtime.initializing {
            return Err("快捷键仍在初始化，请稍后重试。".into());
        }
        let directory = crate::profile_config_dir(&app).map_err(|error| error.to_string())?;
        let (store, settings) = SettingsStore::load_existing(directory.join("settings.json"))
            .map_err(|error| format!("设置仍无法读取：{error}；请修复原文件后重试。"))?;
        if runtime.annotation_preferences_store.is_none() {
            runtime.load_annotation_preferences(directory.join("annotation-preferences.json"));
        }

        if runtime.plugin_ready {
            runtime.shortcut_error = match startup_keys(&settings, cfg!(target_os = "windows")) {
                Err(error) => Some(error),
                Ok((next, reserved_error)) => {
                    let result = change_shortcuts(
                        &[],
                        &next,
                        &mut Registry {
                            app: &app,
                            registered: &mut runtime.registered,
                        },
                        |_| Ok(None),
                    );
                    if result.use_new {
                        runtime.active = next;
                    }
                    match (reserved_error, result.error) {
                        (Some(a), Some(b)) => Some(format!("{a}；{b}")),
                        (Some(error), None) | (None, Some(error)) => Some(error),
                        (None, None) => None,
                    }
                }
            };
        }
        let closed_pin_limit_changed =
            runtime.settings.recoverable_closed_pins != settings.recoverable_closed_pins;
        runtime.settings = settings;
        runtime.store = Some(store);
        runtime.config_error = None;
        runtime.startup_load_failed = false;
        update_latches(&state, &runtime);
        if let Err(error) =
            crate::lifecycle::set_main_on_top(&window, runtime.settings.always_on_top)
        {
            runtime.warning = Some(format!("设置已读取，但无法应用窗口置顶：{error}"));
        }
        let result = status(&runtime, &window);
        drop(runtime);
        changed(&app);
        crate::recent::settings_recovered(&app);
        drop(capture_guard);
        if closed_pin_limit_changed {
            crate::image_window::reconcile_closed_pins(&app);
        }
        Ok(result)
    })
    .await
    .map_err(|error| error.to_string())?
}

#[tauri::command]
pub async fn save_settings(
    app: AppHandle,
    window: WebviewWindow,
    requested: EditableSettings,
) -> Result<SettingsStatus, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<SettingsState>();
        let _change = state
            .settings_changes
            .lock()
            .map_err(|_| "Settings unavailable")?;
        if lifecycle::is_quitting(&app) {
            return Err("The application is exiting".into());
        }
        let mut runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
        if runtime.initializing {
            return Err("快捷键仍在初始化，请稍后重试。".into());
        }
        if let Some(error) = &runtime.config_error {
            return Err(error.clone());
        }
        let mut candidate = runtime.settings.clone();
        candidate.shortcut_enabled = requested.shortcut_enabled;
        candidate.shortcut = requested.shortcut;
        candidate.default_format = requested.default_format;
        if let Some(quality) = requested.jpeg_quality {
            candidate.jpeg_quality = quality;
        }
        if let Some(path) = requested.quick_save_directory {
            candidate.quick_save_directory = (!path.is_empty()).then(|| PathBuf::from(path));
        }
        if let Some(pattern) = requested.quick_save_directory_pattern {
            candidate.quick_save_directory_pattern = (!pattern.is_empty()).then_some(pattern);
        }
        if let Some(template) = requested.output_name_template {
            candidate.output_name_template = (!template.is_empty()).then_some(template);
        }
        if let Some(radius) = requested.output_corner_radius {
            candidate.output_corner_radius = radius;
        }
        if let Some(border) = requested.output_border {
            candidate.output_border = border;
        }
        if let Some(shadow) = requested.output_shadow {
            candidate.output_shadow = shadow;
        }
        if let Some(color) = requested.export_background_color {
            candidate.export_background_color = (!color.is_empty()).then_some(color);
        }
        candidate.always_on_top = requested.always_on_top;
        candidate.copy_on_complete = requested.copy_on_complete;
        candidate.step_auto_text = requested.step_auto_text;
        candidate.selection_border_width = requested.selection_border_width;
        candidate.selection_border_color = requested.selection_border_color;
        if let Some(alignment) = requested.toolbar_alignment {
            candidate.toolbar_alignment = alignment;
        }
        if let Some(lowercase) = requested.picker_lowercase_hex {
            candidate.picker_lowercase_hex = lowercase;
        }
        if let Some(preferences) = requested.magnifier_preferences {
            candidate.magnifier_preferences = preferences;
        }
        candidate.pin_border = requested.pin_border;
        if let Some(background) = requested.pin_background {
            candidate.pin_background = background;
        }
        if let Some(size) = requested.pin_thumbnail_size {
            candidate.pin_thumbnail_size = size;
        }
        if let Some(count) = requested.recoverable_closed_pins {
            candidate.recoverable_closed_pins = count;
        }
        if let Some(paste_file_paths_as_text) = requested.paste_file_paths_as_text {
            candidate.paste_file_paths_as_text = paste_file_paths_as_text;
        }
        candidate.pin_shortcut_enabled = requested.pin_shortcut_enabled;
        candidate.pin_shortcut = requested.pin_shortcut;
        candidate.validate().map_err(str::to_owned)?;
        let next = keys(&candidate)?;
        if !next.is_empty() && !runtime.plugin_ready {
            return Err("全局快捷键不可用；可先关闭两个快捷键并保存其他设置。".into());
        }
        let old = runtime.active.clone();
        if runtime.plugin_ready {
            let extras: Vec<Shortcut> = runtime
                .registered
                .iter()
                .copied()
                .filter(|value| !old.contains(value))
                .collect();
            for extra in extras {
                app.global_shortcut()
                    .unregister(extra)
                    .map_err(|error| format!("无法清理多余的快捷键：{error}"))?;
                runtime.registered.retain(|value| *value != extra);
            }
        }
        let previous = runtime.settings.clone();
        let change = {
            let Runtime {
                store, registered, ..
            } = &mut *runtime;
            let store = store.as_mut().ok_or("Settings storage unavailable")?;
            let mut registry = Registry {
                app: &app,
                registered,
            };
            change_shortcuts(&old, &next, &mut registry, |new| {
                store.save(if new { &candidate } else { &previous })
            })
        };
        let closed_pin_limit_changed =
            change.use_new && previous.recoverable_closed_pins != candidate.recoverable_closed_pins;
        if change.use_new {
            runtime.settings = candidate;
            runtime.active = next;
            update_latches(&state, &runtime);
        } else if change.old_uncertain {
            runtime.active.clear();
            update_latches(&state, &runtime);
        }
        runtime.shortcut_error = change.error.map(|error| {
            if change.old_uncertain && !change.use_new {
                format!("{error}；系统注册状态无法确认，应用当前不响应旧快捷键。")
            } else {
                error
            }
        });
        runtime.warning = change.warning;
        if change.rollback_failed {
            let path = runtime
                .store
                .as_ref()
                .map(|store| store.path().display().to_string())
                .unwrap_or_default();
            runtime.config_error = Some(format!(
                "设置回滚失败，磁盘文件状态可能已变化；请检查 {path} 后重启应用。"
            ));
        }
        if change.use_new {
            let mut preferences = runtime.annotation_preferences.clone();
            preferences.default_menu = requested.annotation_default_menu;
            match runtime.save_annotation_preferences(preferences) {
                Ok(Some(warning)) => runtime.add_warning(format!("标注偏好已保存：{warning}")),
                Ok(None) => {}
                Err(error) => {
                    runtime.add_warning(format!("常规设置已保存，但无法保存默认标注菜单：{error}"))
                }
            }
            if let Err(error) =
                crate::lifecycle::set_main_on_top(&window, runtime.settings.always_on_top)
            {
                runtime.add_warning(format!("设置已保存，但无法应用窗口置顶：{error}"));
            }
        }
        let result = status(&runtime, &window);
        drop(runtime);
        if closed_pin_limit_changed {
            crate::image_window::reconcile_closed_pins(&app);
        }
        Ok(result)
    })
    .await
    .map_err(|error| error.to_string())?
}

pub fn shutdown(app: &AppHandle) {
    let state = app.state::<SettingsState>();
    if let Ok(mut runtime) = state.runtime.lock() {
        state.latch.set_active(None);
        state.pin_latch.set_active(None);
        if runtime.plugin_ready {
            for shortcut in &runtime.registered {
                let _ = app.global_shortcut().unregister(*shortcut);
            }
        }
        runtime.active.clear();
        runtime.registered.clear();
    };
}

#[derive(Serialize)]
pub struct SelectionBorder {
    width: u8,
    color: String,
}

fn export_style(settings: &Settings) -> Result<ExportStyle, &'static str> {
    Ok(ExportStyle {
        corner_radius: settings.output_corner_radius,
        border: settings.output_border.clone(),
        shadow: settings.output_shadow.clone(),
        background: settings.export_background()?,
    })
}

pub fn save_dialog_options(
    app: &AppHandle,
    format: Option<OutputFormat>,
) -> Result<(OutputEncoding, Option<String>, ExportStyle), String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    let settings = &runtime.settings;
    Ok((
        OutputEncoding {
            format: format.unwrap_or(settings.default_format),
            jpeg_quality: settings.jpeg_quality,
        },
        settings.output_name_template.clone(),
        export_style(settings)?,
    ))
}

pub(crate) struct QuickSaveOptions {
    pub(crate) encoding: OutputEncoding,
    pub(crate) directory: Option<PathBuf>,
    pub(crate) directory_pattern: Option<String>,
    pub(crate) name_template: Option<String>,
    pub(crate) style: ExportStyle,
}

pub(crate) fn quick_save_options(app: &AppHandle) -> Result<QuickSaveOptions, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    if let Some(error) = &runtime.config_error {
        return Err(error.clone());
    }
    let settings = &runtime.settings;
    Ok(QuickSaveOptions {
        encoding: OutputEncoding {
            format: settings.default_format,
            jpeg_quality: settings.jpeg_quality,
        },
        directory: settings.quick_save_directory.clone(),
        directory_pattern: settings.quick_save_directory_pattern.clone(),
        name_template: settings.output_name_template.clone(),
        style: export_style(settings)?,
    })
}

pub fn copy_on_complete(app: &AppHandle) -> Result<bool, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok(runtime.settings.copy_on_complete)
}

pub fn selection_border(app: &AppHandle) -> Result<SelectionBorder, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok(SelectionBorder {
        width: runtime.settings.selection_border_width,
        color: runtime.settings.selection_border_color.clone(),
    })
}

pub(crate) fn picker_lowercase_hex(app: &AppHandle) -> Result<bool, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok(runtime.settings.picker_lowercase_hex)
}

pub(crate) fn toolbar_alignment(app: &AppHandle) -> Result<ToolbarAlignment, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok(runtime.settings.toolbar_alignment)
}

pub(crate) fn selection_picker_preferences(
    app: &AppHandle,
) -> Result<(bool, MagnifierPreferences), String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok((
        runtime.settings.picker_lowercase_hex,
        runtime.settings.magnifier_preferences,
    ))
}

pub fn pin_border(app: &AppHandle) -> Result<PinBorder, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok(runtime.settings.pin_border.clone())
}

pub fn pin_background(app: &AppHandle) -> Result<PinBackground, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok(runtime.settings.pin_background)
}

pub fn pin_thumbnail_size(app: &AppHandle) -> Result<u16, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok(runtime.settings.pin_thumbnail_size)
}

pub(crate) fn recoverable_closed_pin_limit(app: &AppHandle) -> usize {
    usize::from(
        app.state::<SettingsState>()
            .recoverable_closed_pins
            .load(Ordering::Acquire),
    )
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
pub(crate) fn paste_file_paths_as_text(app: &AppHandle) -> Result<bool, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    if runtime.config_error.is_some() {
        return Err("无法读取文件路径贴图设置，请恢复设置后重试。".into());
    }
    Ok(runtime.settings.paste_file_paths_as_text)
}

pub fn annotation_preferences(app: &AppHandle) -> Result<AnnotationPreferences, String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    Ok(runtime.annotation_preferences_for_editor())
}

#[tauri::command]
pub async fn save_annotation_preferences(
    window: WebviewWindow,
    updates: Vec<AnnotationPreferenceUpdate>,
) -> Result<Option<String>, String> {
    if window.label() != "editor" && !window.label().starts_with("pin-") {
        return Err("Image window required".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        crate::image_window::require_open_pin(&window)?;
        save_annotation_updates(window.app_handle(), updates)?.stored
    })
    .await
    .map_err(|error| error.to_string())?
}

// One update for each distinct editable annotation preference.
pub const MAX_ANNOTATION_UPDATES: usize = 17;

pub struct AnnotationPreferenceSave {
    pub preferences: AnnotationPreferences,
    pub stored: Result<Option<String>, String>,
}

pub fn save_annotation_updates(
    app: &AppHandle,
    updates: Vec<AnnotationPreferenceUpdate>,
) -> Result<AnnotationPreferenceSave, String> {
    if updates.len() > MAX_ANNOTATION_UPDATES {
        return Err("Invalid annotation preference updates".into());
    }
    if lifecycle::is_quitting(app) {
        return Err("The application is exiting".into());
    }
    let state = app.state::<SettingsState>();
    let mut runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    let mut preferences = runtime.annotation_preferences.clone();
    for update in updates {
        preferences.apply(update);
    }
    preferences.validate()?;
    let stored = runtime.save_annotation_preferences(preferences.clone());
    preferences.step_auto_text = runtime.settings.step_auto_text;
    Ok(AnnotationPreferenceSave {
        preferences,
        stored,
    })
}

pub fn recent_settings(app: &AppHandle) -> Result<(u16, Option<PathBuf>), String> {
    let state = app.state::<SettingsState>();
    let runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    if let Some(error) = &runtime.config_error {
        return Err(error.clone());
    }
    Ok((
        runtime.settings.recent_limit,
        runtime.settings.recent_directory.clone(),
    ))
}

pub fn save_recent_settings(
    app: &AppHandle,
    limit: u16,
    directory: Option<PathBuf>,
) -> Result<Option<String>, String> {
    let state = app.state::<SettingsState>();
    let mut runtime = state.runtime.lock().map_err(|_| "Settings unavailable")?;
    if let Some(error) = &runtime.config_error {
        return Err(error.clone());
    }
    let mut candidate = runtime.settings.clone();
    candidate.recent_limit = limit;
    candidate.recent_directory = directory;
    candidate.validate().map_err(str::to_owned)?;
    let warning = runtime
        .store
        .as_mut()
        .ok_or("Settings storage unavailable")?
        .save(&candidate)?;
    runtime.settings = candidate;
    drop(runtime);
    changed(app);
    Ok(warning)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn editable_picker_hex_case_distinguishes_legacy_updates_and_reset() {
        let settings = Settings {
            picker_lowercase_hex: true,
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(requested["pickerLowercaseHex"], true);
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(configured.picker_lowercase_hex, Some(true));

        requested["pickerLowercaseHex"] = false.into();
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.picker_lowercase_hex, Some(false));
        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(
            serde_json::to_value(defaults).unwrap()["pickerLowercaseHex"],
            false
        );

        requested
            .as_object_mut()
            .unwrap()
            .remove("pickerLowercaseHex");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.picker_lowercase_hex, None);
    }

    #[test]
    fn editable_magnifier_preferences_distinguish_legacy_updates_and_reset() {
        use serde_json::{from_value, json, to_value};

        let mut settings = Settings::default();
        settings.magnifier_preferences.grid_size = 5;
        settings.magnifier_preferences.pixel_scale = 4;
        settings.magnifier_preferences.grid_lines = true;
        let mut requested =
            to_value(EditableSettings::new(&settings, AnnotationMenu::Shape)).unwrap();
        assert_eq!(requested["magnifierPreferences"]["gridSize"], 5);
        assert_eq!(requested["magnifierPreferences"]["pixelScale"], 4);
        assert_eq!(requested["magnifierPreferences"]["gridLines"], true);
        let saved: EditableSettings = from_value(requested.clone()).unwrap();
        assert_eq!(
            saved.magnifier_preferences,
            Some(settings.magnifier_preferences)
        );

        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::Shape);
        requested["magnifierPreferences"] =
            to_value(&defaults).unwrap()["magnifierPreferences"].clone();
        let reset: EditableSettings = from_value(requested.clone()).unwrap();
        assert_eq!(
            reset.magnifier_preferences,
            Some(MagnifierPreferences::default())
        );

        for invalid in [json!(null), json!({"size": "large"})] {
            let mut malformed = requested.clone();
            malformed["magnifierPreferences"] = invalid;
            assert!(from_value::<EditableSettings>(malformed).is_err());
        }
        for (field, invalid) in [
            ("gridSize", json!(7)),
            ("pixelScale", json!(19)),
            ("visibility", json!("once")),
            ("unknown", json!(true)),
        ] {
            let mut malformed = requested.clone();
            malformed["magnifierPreferences"][field] = invalid;
            assert!(
                from_value::<EditableSettings>(malformed).is_err(),
                "{field}"
            );
        }

        requested
            .as_object_mut()
            .unwrap()
            .remove("magnifierPreferences");
        let legacy: EditableSettings = from_value(requested).unwrap();
        assert_eq!(legacy.magnifier_preferences, None);
        assert!(to_value(legacy)
            .unwrap()
            .get("magnifierPreferences")
            .is_none());
    }

    #[cfg(any(target_os = "windows", target_os = "macos"))]
    #[test]
    fn editable_pin_background_is_explicit_on_read_and_optional_on_legacy_save() {
        let encode = |pin_background| {
            let settings = Settings {
                pin_background,
                ..Settings::default()
            };
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap()
        };
        assert_eq!(
            encode(PinBackground::Transparent)["pinBackground"],
            "transparent"
        );
        let mut configured = encode(PinBackground::CheckerboardDark);
        assert_eq!(configured["pinBackground"], "checkerboard-dark");
        let parsed: EditableSettings = serde_json::from_value(configured.clone()).unwrap();
        assert_eq!(parsed.pin_background, Some(PinBackground::CheckerboardDark));
        configured.as_object_mut().unwrap().remove("pinBackground");
        let legacy: EditableSettings = serde_json::from_value(configured).unwrap();
        assert_eq!(legacy.pin_background, None);
    }

    #[test]
    fn editable_quick_save_directory_distinguishes_legacy_updates_and_reset() {
        let custom = std::env::current_dir().unwrap().join("自选  导出目录");
        let settings = Settings {
            quick_save_directory: Some(custom.clone()),
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(requested["quickSaveDirectory"], custom.to_str().unwrap());
        let custom: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(
            custom.quick_save_directory.as_deref(),
            requested["quickSaveDirectory"].as_str()
        );

        requested["quickSaveDirectory"] = "".into();
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.quick_save_directory.as_deref(), Some(""));
        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.quick_save_directory.as_deref(), Some(""));

        requested
            .as_object_mut()
            .unwrap()
            .remove("quickSaveDirectory");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.quick_save_directory, None);
    }

    #[test]
    fn editable_quick_save_directory_pattern_distinguishes_legacy_updates_and_reset() {
        let pattern = "${HOME}/截图";
        let settings = Settings {
            quick_save_directory_pattern: Some(pattern.into()),
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(requested["quickSaveDirectoryPattern"], pattern);
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(
            configured.quick_save_directory_pattern.as_deref(),
            Some(pattern)
        );

        requested["quickSaveDirectoryPattern"] = "".into();
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.quick_save_directory_pattern.as_deref(), Some(""));
        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.quick_save_directory_pattern.as_deref(), Some(""));

        requested
            .as_object_mut()
            .unwrap()
            .remove("quickSaveDirectoryPattern");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.quick_save_directory_pattern, None);
    }

    #[test]
    fn editable_output_name_template_distinguishes_legacy_updates_and_reset() {
        let template = "截图-$yyyy-MM-dd$-$seq$";
        let settings = Settings {
            output_name_template: Some(template.into()),
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(requested["outputNameTemplate"], template);
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(configured.output_name_template.as_deref(), Some(template));

        requested["outputNameTemplate"] = "".into();
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.output_name_template.as_deref(), Some(""));
        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.output_name_template.as_deref(), Some(""));

        requested
            .as_object_mut()
            .unwrap()
            .remove("outputNameTemplate");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.output_name_template, None);
    }

    #[test]
    fn editable_output_corner_radius_distinguishes_legacy_updates_and_reset() {
        let settings = Settings {
            output_corner_radius: 18,
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(requested["outputCornerRadius"], 18);
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(configured.output_corner_radius, Some(18));

        requested["outputCornerRadius"] = 0.into();
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.output_corner_radius, Some(0));
        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.output_corner_radius, Some(0));

        requested
            .as_object_mut()
            .unwrap()
            .remove("outputCornerRadius");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.output_corner_radius, None);
    }

    #[test]
    fn editable_output_border_distinguishes_legacy_updates_and_reset() {
        let border = OutputBorder {
            width: 18,
            color: "#abcd12".into(),
        };
        let settings = Settings {
            output_border: border.clone(),
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(
            requested["outputBorder"],
            serde_json::json!({"width": 18, "color": "#abcd12"})
        );
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(configured.output_border, Some(border));

        requested["outputBorder"] = serde_json::json!({"width": 0, "color": "#ffffff"});
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.output_border, Some(OutputBorder::default()));
        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.output_border, Some(OutputBorder::default()));

        requested.as_object_mut().unwrap().remove("outputBorder");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.output_border, None);
    }

    #[test]
    fn editable_output_shadow_distinguishes_legacy_updates_and_reset() {
        let shadow = OutputShadow {
            width: 18,
            color: "#abcd12".into(),
            opacity: 28,
        };
        let settings = Settings {
            output_shadow: shadow.clone(),
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(
            requested["outputShadow"],
            serde_json::json!({"width": 18, "color": "#abcd12", "opacity": 28})
        );
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(configured.output_shadow, Some(shadow));

        requested["outputShadow"] =
            serde_json::json!({"width": 0, "color": "#000000", "opacity": 50});
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.output_shadow, Some(OutputShadow::default()));
        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.output_shadow, Some(OutputShadow::default()));

        requested.as_object_mut().unwrap().remove("outputShadow");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.output_shadow, None);
    }

    #[test]
    fn editable_export_background_distinguishes_legacy_updates_and_clear() {
        let settings = Settings {
            export_background_color: Some("#aB12cD".into()),
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(requested["exportBackgroundColor"], "#aB12cD");
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(
            configured.export_background_color.as_deref(),
            Some("#aB12cD")
        );

        requested["exportBackgroundColor"] = "".into();
        let clear: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(clear.export_background_color.as_deref(), Some(""));
        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.export_background_color.as_deref(), Some(""));

        requested
            .as_object_mut()
            .unwrap()
            .remove("exportBackgroundColor");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.export_background_color, None);
    }

    #[test]
    fn editable_pin_thumbnail_size_distinguishes_legacy_updates_and_reset() {
        let settings = Settings {
            pin_thumbnail_size: 252,
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(requested["pinThumbnailSize"], 252);
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(configured.pin_thumbnail_size, Some(252));

        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.pin_thumbnail_size, Some(160));
        requested["pinThumbnailSize"] = serde_json::to_value(defaults.pin_thumbnail_size).unwrap();
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.pin_thumbnail_size, Some(160));

        requested
            .as_object_mut()
            .unwrap()
            .remove("pinThumbnailSize");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.pin_thumbnail_size, None);
    }

    #[test]
    fn editable_closed_pin_limit_distinguishes_zero_default_and_omission() {
        use pinora_core::config::MAX_RECOVERABLE_CLOSED_PINS;

        let defaults = Settings::default();
        let mut requested =
            serde_json::to_value(EditableSettings::new(&defaults, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(
            requested["recoverableClosedPins"],
            DEFAULT_RECOVERABLE_CLOSED_PINS
        );
        for count in [
            0,
            DEFAULT_RECOVERABLE_CLOSED_PINS,
            MAX_RECOVERABLE_CLOSED_PINS,
        ] {
            requested["recoverableClosedPins"] = count.into();
            let parsed: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
            assert_eq!(parsed.recoverable_closed_pins, Some(count));
        }

        requested
            .as_object_mut()
            .unwrap()
            .remove("recoverableClosedPins");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.recoverable_closed_pins, None);
    }

    #[test]
    fn closed_pin_limit_latch_tracks_published_settings() {
        use pinora_core::config::MAX_RECOVERABLE_CLOSED_PINS;

        let state = SettingsState::default();
        let mut runtime = Runtime {
            settings: Settings {
                recoverable_closed_pins: 0,
                ..Settings::default()
            },
            ..Runtime::default()
        };
        assert_eq!(
            state.recoverable_closed_pins.load(Ordering::Acquire),
            DEFAULT_RECOVERABLE_CLOSED_PINS
        );
        update_latches(&state, &runtime);
        assert_eq!(state.recoverable_closed_pins.load(Ordering::Acquire), 0);
        runtime.settings.recoverable_closed_pins = MAX_RECOVERABLE_CLOSED_PINS;
        update_latches(&state, &runtime);
        assert_eq!(
            state.recoverable_closed_pins.load(Ordering::Acquire),
            MAX_RECOVERABLE_CLOSED_PINS
        );
    }

    #[test]
    fn editable_paste_file_paths_as_text_distinguishes_legacy_updates_and_reset() {
        let settings = Settings {
            paste_file_paths_as_text: false,
            ..Settings::default()
        };
        let mut requested =
            serde_json::to_value(EditableSettings::new(&settings, AnnotationMenu::default()))
                .unwrap();
        assert_eq!(requested["pasteFilePathsAsText"], false);
        let configured: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(configured.paste_file_paths_as_text, Some(false));

        let defaults = EditableSettings::new(&Settings::default(), AnnotationMenu::default());
        assert_eq!(defaults.paste_file_paths_as_text, Some(true));
        requested["pasteFilePathsAsText"] = true.into();
        let reset: EditableSettings = serde_json::from_value(requested.clone()).unwrap();
        assert_eq!(reset.paste_file_paths_as_text, Some(true));

        requested
            .as_object_mut()
            .unwrap()
            .remove("pasteFilePathsAsText");
        let legacy: EditableSettings = serde_json::from_value(requested).unwrap();
        assert_eq!(legacy.paste_file_paths_as_text, None);
    }

    #[test]
    fn registration_errors_identify_the_key_and_only_label_known_conflicts() {
        let key = "F3".parse().unwrap();
        let conflict = registration_error(&key, "HotKey already registered: HotKey { ... }");
        assert!(conflict.contains("F3") && conflict.contains("已被其他程序或当前实例占用"));
        assert!(conflict.contains("保存设置") && conflict.contains("无法强制覆盖"));
        let failure = registration_error(&key, "Access is denied. (os error 5)");
        assert!(failure.contains("F3") && failure.contains("注册失败"));
        assert!(failure.contains("os error 5"));
        assert!(!failure.contains("已被其他程序或当前实例占用"));
    }

    #[test]
    fn recovery_is_limited_to_failed_startup_without_registered_keys() {
        let mut runtime = Runtime::default();
        assert!(!can_reload_config(&runtime));
        runtime.config_error = Some("rollback failed".into());
        assert!(!can_reload_config(&runtime));
        runtime.startup_load_failed = true;
        assert!(can_reload_config(&runtime));
        runtime.registered.push("F1".parse().unwrap());
        assert!(!can_reload_config(&runtime));
        runtime.registered.clear();
        runtime.active.push("F2".parse().unwrap());
        assert!(!can_reload_config(&runtime));
    }

    #[test]
    fn function_keys_can_be_registered_without_modifiers() {
        let settings = Settings {
            shortcut: "F1".into(),
            pin_shortcut: "F2".into(),
            ..Settings::default()
        };
        for windows in [false, true] {
            let keys = keys_for(&settings, windows).unwrap();
            assert_eq!(keys[0].key, Code::F1);
            assert_eq!(keys[1].key, Code::F2);
            assert!(keys.iter().all(|key| key.mods.is_empty()));
        }
    }

    #[test]
    fn windows_rejects_f12_and_keeps_the_other_existing_key_active() {
        let settings = Settings {
            shortcut: "Ctrl+F12".into(),
            pin_shortcut: "F2".into(),
            ..Settings::default()
        };
        assert!(keys_for(&settings, true).unwrap_err().contains("F12"));
        assert!(keys_for(&settings, false).is_ok());
        let previous = settings.clone();
        let (active, error) = startup_keys(&settings, true).unwrap();
        assert_eq!(settings, previous);
        assert!(error.unwrap().contains("截图"));
        assert_eq!(active.len(), 1);
        assert!(active_key(true, &settings.shortcut, &active).is_none());
        assert!(active_key(true, &settings.pin_shortcut, &active).is_some());

        let settings = Settings {
            shortcut: "F1".into(),
            pin_shortcut: "F12".into(),
            ..Settings::default()
        };
        let (active, error) = startup_keys(&settings, true).unwrap();
        assert!(error.unwrap().contains("贴图"));
        assert!(active_key(true, &settings.shortcut, &active).is_some());
        assert!(active_key(true, &settings.pin_shortcut, &active).is_none());
        assert!(active_key(false, &settings.shortcut, &active).is_none());

        let mut disabled = settings;
        disabled.pin_shortcut_enabled = false;
        assert!(keys_for(&disabled, true).is_ok());
        disabled.pin_shortcut_enabled = true;
        disabled.shortcut = "not-a-key".into();
        let error = startup_keys(&disabled, true).unwrap_err();
        assert!(error.contains("F12") && error.contains("快捷键无效"));
    }

    #[test]
    fn two_enabled_actions_cannot_use_the_same_parsed_key() {
        let mut settings = Settings {
            shortcut: "Ctrl+Shift+F1".into(),
            pin_shortcut: "Control+Shift+F1".into(),
            ..Settings::default()
        };
        assert!(keys(&settings).is_err());
        settings.pin_shortcut_enabled = false;
        assert_eq!(keys(&settings).unwrap().len(), 1);
    }
}

#[tauri::command]
pub fn set_shortcut_recording(window: tauri::WebviewWindow, recording: bool) -> Result<(), String> {
    if window.label() != "main" {
        return Err("Main window required".into());
    }
    if recording && !window.is_focused().map_err(|error| error.to_string())? {
        return Err("请在快捷键设置中开始录制。".into());
    }
    window
        .state::<SettingsState>()
        .recording
        .store(recording, Ordering::Release);
    Ok(())
}

pub fn stop_recording(app: &AppHandle) {
    app.state::<SettingsState>()
        .recording
        .store(false, Ordering::Release);
}
