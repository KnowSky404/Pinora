use std::{
    fs::{self, File},
    io::{ErrorKind, Read, Write},
    path::{Path, PathBuf},
};

use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};

use crate::{
    annotation::FontStyle,
    annotation_preferences::{valid_hex_color, AnnotationPreferences},
    ocr::OcrEngineKind,
    output::{
        save_using, validate_quick_save_directory_pattern, ExportBackground, JpegQuality,
        OutputBorder, OutputFormat, OutputNameTemplate, OutputShadow,
    },
    recent::{open_lock, verify_lock},
    window::ToolbarAlignment,
};

const VERSION: u32 = 1;
const MAX_CONFIG_BYTES: u64 = 64 * 1024;
const DEFAULT_BORDER_COLOR: &str = "#286447";
const DEFAULT_PIN_BORDER_WIDTH: u8 = 1;
const MAX_OUTPUT_CORNER_RADIUS: u16 = 8192;
pub const DEFAULT_RECENT_LIMIT: u16 = 10;
pub const DEFAULT_PIN_THUMBNAIL_SIZE: u16 = 160;
pub const MIN_PIN_THUMBNAIL_SIZE: u16 = 32;
pub const MAX_PIN_THUMBNAIL_SIZE: u16 = 1024;
pub const DEFAULT_RECOVERABLE_CLOSED_PINS: u8 = 1;
pub const MAX_RECOVERABLE_CLOSED_PINS: u8 = 10;

fn valid_directory_path(path: &Path) -> bool {
    path.is_absolute() && path.to_str().is_some_and(|value| !value.contains('\0'))
}

fn no_output_corner_radius(radius: &u16) -> bool {
    *radius == 0
}

fn no_export_background_color(color: &Option<String>) -> bool {
    color.as_deref().is_none_or(str::is_empty)
}

fn default_pin_thumbnail_size() -> u16 {
    DEFAULT_PIN_THUMBNAIL_SIZE
}

fn is_default_pin_thumbnail_size(size: &u16) -> bool {
    *size == DEFAULT_PIN_THUMBNAIL_SIZE
}

fn default_recoverable_closed_pins() -> u8 {
    DEFAULT_RECOVERABLE_CLOSED_PINS
}

fn is_default_recoverable_closed_pins(count: &u8) -> bool {
    *count == DEFAULT_RECOVERABLE_CLOSED_PINS
}

fn enabled() -> bool {
    true
}

fn pin_shortcut() -> String {
    "CommandOrControl+Shift+Digit0".into()
}

fn border_width() -> u8 {
    2
}

fn border_color() -> String {
    DEFAULT_BORDER_COLOR.into()
}

fn recent_limit() -> u16 {
    DEFAULT_RECENT_LIMIT
}

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, Deserialize, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum PinBorderLineStyle {
    #[default]
    Solid,
    Dashed,
}

#[derive(Clone, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct PinBorder {
    pub width: u8,
    pub color: String,
    pub line_style: PinBorderLineStyle,
}

impl Default for PinBorder {
    fn default() -> Self {
        Self {
            width: DEFAULT_PIN_BORDER_WIDTH,
            color: border_color(),
            line_style: PinBorderLineStyle::default(),
        }
    }
}

impl PinBorder {
    fn is_default(&self) -> bool {
        self.width == DEFAULT_PIN_BORDER_WIDTH
            && self.color == DEFAULT_BORDER_COLOR
            && self.line_style == PinBorderLineStyle::default()
    }
}

#[derive(Clone, Copy, Debug, Default, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "kebab-case")]
pub enum PinBackground {
    #[default]
    Transparent,
    CheckerboardDark,
    CheckerboardLight,
}

impl PinBackground {
    fn is_default(&self) -> bool {
        *self == Self::default()
    }
}

#[derive(Clone, Copy, Debug, Default, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "lowercase")]
pub enum MagnifierVisibility {
    #[default]
    Manual,
    Automatic,
    Disabled,
}

#[derive(Clone, Copy, Debug, Default, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "lowercase")]
pub enum MagnifierSize {
    Compact,
    #[default]
    Standard,
    Large,
    Custom,
}

#[derive(Clone, Copy, Debug, Default, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "lowercase")]
pub enum MagnifierMarker {
    #[default]
    Outline,
    Crosshair,
    Hidden,
}

#[derive(Clone, Copy, Debug, Default, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "lowercase")]
pub enum MagnifierUsageTips {
    #[default]
    Automatic,
    Show,
    Hide,
}

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct MagnifierPreferences {
    pub visibility: MagnifierVisibility,
    pub grid_size: u8,
    pub size: MagnifierSize,
    pub pixel_scale: u8,
    pub marker: MagnifierMarker,
    pub grid_lines: bool,
    pub show_coordinates: bool,
    pub usage_tips: MagnifierUsageTips,
}

impl Default for MagnifierPreferences {
    fn default() -> Self {
        Self {
            visibility: MagnifierVisibility::default(),
            grid_size: 9,
            size: MagnifierSize::default(),
            pixel_scale: 9,
            marker: MagnifierMarker::default(),
            grid_lines: false,
            show_coordinates: false,
            usage_tips: MagnifierUsageTips::default(),
        }
    }
}

impl MagnifierPreferences {
    fn is_default(&self) -> bool {
        *self == Self::default()
    }

    pub fn validate(&self) -> Result<(), &'static str> {
        if !matches!(self.grid_size, 5 | 9 | 15) {
            return Err("放大镜取样网格必须为 5、9 或 15 像素。");
        }
        if !(4..=18).contains(&self.pixel_scale) {
            return Err("放大镜像素尺寸必须在 4 到 18 之间。");
        }
        Ok(())
    }
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct Settings {
    pub version: u32,
    pub shortcut_enabled: bool,
    pub shortcut: String,
    #[serde(default = "enabled")]
    pub pin_shortcut_enabled: bool,
    #[serde(default = "pin_shortcut")]
    pub pin_shortcut: String,
    pub default_format: OutputFormat,
    #[serde(default, skip_serializing_if = "JpegQuality::is_default")]
    pub jpeg_quality: JpegQuality,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub quick_save_directory: Option<PathBuf>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub quick_save_directory_pattern: Option<String>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub output_name_template: Option<String>,
    #[serde(default, skip_serializing_if = "no_output_corner_radius")]
    pub output_corner_radius: u16,
    #[serde(default, skip_serializing_if = "OutputBorder::is_default")]
    pub output_border: OutputBorder,
    #[serde(default, skip_serializing_if = "OutputShadow::is_default")]
    pub output_shadow: OutputShadow,
    #[serde(default, skip_serializing_if = "no_export_background_color")]
    pub export_background_color: Option<String>,
    pub always_on_top: bool,
    #[serde(default = "enabled")]
    pub copy_on_complete: bool,
    #[serde(default = "enabled", skip_serializing_if = "crate::is_true")]
    pub step_auto_text: bool,
    #[serde(default = "border_width")]
    pub selection_border_width: u8,
    #[serde(default = "border_color")]
    pub selection_border_color: String,
    #[serde(default, skip_serializing_if = "ToolbarAlignment::is_default")]
    pub toolbar_alignment: ToolbarAlignment,
    #[serde(default, skip_serializing_if = "std::ops::Not::not")]
    pub picker_lowercase_hex: bool,
    #[serde(default, skip_serializing_if = "MagnifierPreferences::is_default")]
    pub magnifier_preferences: MagnifierPreferences,
    #[serde(default, skip_serializing_if = "PinBorder::is_default")]
    pub pin_border: PinBorder,
    #[serde(default, skip_serializing_if = "PinBackground::is_default")]
    pub pin_background: PinBackground,
    #[serde(
        default = "default_pin_thumbnail_size",
        skip_serializing_if = "is_default_pin_thumbnail_size"
    )]
    pub pin_thumbnail_size: u16,
    #[serde(
        default = "default_recoverable_closed_pins",
        skip_serializing_if = "is_default_recoverable_closed_pins"
    )]
    pub recoverable_closed_pins: u8,
    #[serde(default = "enabled", skip_serializing_if = "crate::is_true")]
    pub paste_file_paths_as_text: bool,
    #[serde(default = "recent_limit")]
    pub recent_limit: u16,
    #[serde(default)]
    pub recent_directory: Option<PathBuf>,
    pub ocr_engine: OcrEngineKind,
    pub remote_ocr_enabled: bool,
}

impl Default for Settings {
    fn default() -> Self {
        Self {
            version: VERSION,
            shortcut_enabled: true,
            shortcut: "CommandOrControl+Shift+Digit9".into(),
            pin_shortcut_enabled: true,
            pin_shortcut: pin_shortcut(),
            default_format: OutputFormat::Png,
            jpeg_quality: JpegQuality::default(),
            quick_save_directory: None,
            quick_save_directory_pattern: None,
            output_name_template: None,
            output_corner_radius: 0,
            output_border: OutputBorder::default(),
            output_shadow: OutputShadow::default(),
            export_background_color: None,
            always_on_top: false,
            copy_on_complete: true,
            step_auto_text: true,
            selection_border_width: border_width(),
            selection_border_color: border_color(),
            toolbar_alignment: ToolbarAlignment::default(),
            picker_lowercase_hex: false,
            magnifier_preferences: MagnifierPreferences::default(),
            pin_border: PinBorder::default(),
            pin_background: PinBackground::default(),
            pin_thumbnail_size: DEFAULT_PIN_THUMBNAIL_SIZE,
            recoverable_closed_pins: DEFAULT_RECOVERABLE_CLOSED_PINS,
            paste_file_paths_as_text: true,
            recent_limit: DEFAULT_RECENT_LIMIT,
            recent_directory: None,
            ocr_engine: OcrEngineKind::Native,
            remote_ocr_enabled: false,
        }
    }
}

impl Settings {
    pub fn export_background(&self) -> Result<Option<ExportBackground>, &'static str> {
        const INVALID_COLOR: &str = "导出背景颜色必须使用 #RRGGBB 格式。";
        let Some(color) = self
            .export_background_color
            .as_deref()
            .filter(|color| !color.is_empty())
        else {
            return Ok(None);
        };
        if !valid_hex_color(color) {
            return Err(INVALID_COLOR);
        }
        let [_, red, green, blue] = u32::from_str_radix(&color[1..], 16)
            .map_err(|_| INVALID_COLOR)?
            .to_be_bytes();
        Ok(Some(ExportBackground {
            color: [red, green, blue],
        }))
    }

    pub fn validate(&self) -> Result<(), &'static str> {
        if self.version != VERSION {
            return Err("Unsupported settings version");
        }
        for shortcut in [&self.shortcut, &self.pin_shortcut] {
            if shortcut.is_empty()
                || shortcut.len() > 100
                || !shortcut.is_ascii()
                || shortcut.bytes().any(|c| c.is_ascii_control())
            {
                return Err("Invalid shortcut");
            }
        }
        if !(1..=12).contains(&self.selection_border_width)
            || !valid_hex_color(&self.selection_border_color)
        {
            return Err("Selection border requires a width of 1 to 12 and a hex color");
        }
        self.magnifier_preferences.validate()?;
        if !(1..=12).contains(&self.pin_border.width) || !valid_hex_color(&self.pin_border.color) {
            return Err("Pin border requires a width of 1 to 12 and a hex color");
        }
        if !(MIN_PIN_THUMBNAIL_SIZE..=MAX_PIN_THUMBNAIL_SIZE).contains(&self.pin_thumbnail_size) {
            return Err("贴图缩略图的最长边必须为 32 到 1024 个逻辑像素。");
        }
        if self.recoverable_closed_pins > MAX_RECOVERABLE_CLOSED_PINS {
            return Err("可恢复的已关闭贴图数必须为 0 到 10。");
        }
        if !(1..=100).contains(&self.recent_limit) {
            return Err("Recent image limit must be between 1 and 100");
        }
        if self
            .recent_directory
            .as_deref()
            .is_some_and(|path| !valid_directory_path(path))
        {
            return Err("Invalid recent image directory");
        }
        if self
            .quick_save_directory
            .as_deref()
            .is_some_and(|path| !valid_directory_path(path))
        {
            return Err("快速保存目录必须是有效的绝对路径。");
        }
        if let Some(pattern) = self.quick_save_directory_pattern.as_deref() {
            validate_quick_save_directory_pattern(pattern)
                .map_err(|_| "快速保存路径模板语法无效。")?;
        }
        if let Some(template) = self.output_name_template.as_deref() {
            OutputNameTemplate::parse(template)?;
        }
        if self.output_corner_radius > MAX_OUTPUT_CORNER_RADIUS {
            return Err("导出圆角半径必须在 0 到 8192 像素之间。");
        }
        self.output_border.validate()?;
        self.output_shadow.validate()?;
        self.export_background()?;
        if self.ocr_engine == OcrEngineKind::Remote && !self.remote_ocr_enabled {
            return Err("Remote OCR requires explicit user opt-in");
        }
        Ok(())
    }
}

fn read_file(path: &Path) -> Result<Option<Vec<u8>>, String> {
    let metadata = match fs::symlink_metadata(path) {
        Ok(metadata) => metadata,
        Err(error) if error.kind() == ErrorKind::NotFound => return Ok(None),
        Err(error) => return Err(error.to_string()),
    };
    if !metadata.is_file() || metadata.len() > MAX_CONFIG_BYTES {
        return Err("Settings file is not a regular file or is too large".into());
    }
    let mut bytes = Vec::new();
    File::open(path)
        .map_err(|error| error.to_string())?
        .take(MAX_CONFIG_BYTES + 1)
        .read_to_end(&mut bytes)
        .map_err(|error| error.to_string())?;
    if bytes.len() as u64 > MAX_CONFIG_BYTES {
        return Err("Settings file is too large".into());
    }
    Ok(Some(bytes))
}

/// The original bytes are retained to reject concurrent edits instead of overwriting them.
pub struct SettingsFile {
    path: PathBuf,
    original: Option<Vec<u8>>,
}

pub struct SettingsStore(SettingsFile);

impl SettingsStore {
    pub fn path(&self) -> &Path {
        &self.0.path
    }

    pub fn load(path: PathBuf) -> Result<(Self, Settings), String> {
        let original = read_file(&path)?;
        Self::from_original(path, original)
    }

    /// Recovery requires an existing repaired file, never implicit defaults.
    pub fn load_existing(path: PathBuf) -> Result<(Self, Settings), String> {
        let original = read_file(&path)?.ok_or("Settings file does not exist")?;
        Self::from_original(path, Some(original))
    }

    fn from_original(path: PathBuf, original: Option<Vec<u8>>) -> Result<(Self, Settings), String> {
        let settings = match &original {
            None => Settings::default(),
            Some(bytes) => {
                let value: serde_json::Value = serde_json::from_slice(bytes)
                    .map_err(|error| format!("Cannot read settings: {error}"))?;
                if value.get("version").and_then(serde_json::Value::as_u64)
                    != Some(u64::from(VERSION))
                {
                    return Err("Unsupported or missing settings version".into());
                }
                serde_json::from_value(value)
                    .map_err(|error| format!("Cannot read settings: {error}"))?
            }
        };
        settings.validate().map_err(str::to_owned)?;
        Ok((Self(SettingsFile { path, original }), settings))
    }

    /// A warning means the requested data was saved but temporary cleanup reported an error.
    pub fn save(&mut self, settings: &Settings) -> Result<Option<String>, String> {
        settings.validate().map_err(str::to_owned)?;
        self.0.save(settings, ".pinora-settings.lock")
    }
}

const ANNOTATION_LOCK: &str = ".pinora-annotation-preferences.lock";

#[derive(Deserialize, Serialize)]
#[serde(untagged)]
enum StepFontStyleFile {
    Stable(FontStyle),
    Pending(PendingStepFontStyle),
}

#[derive(Deserialize, Serialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct PendingStepFontStyle {
    previous: FontStyle,
    next: FontStyle,
    #[serde(deserialize_with = "Deserialize::deserialize")]
    previous_legacy: Option<[u8; 32]>,
    expected_legacy: [u8; 32],
}

impl Default for StepFontStyleFile {
    fn default() -> Self {
        Self::Stable(FontStyle::Normal)
    }
}

impl StepFontStyleFile {
    fn style(&self, legacy: Option<&[u8]>) -> Result<FontStyle, String> {
        match self {
            Self::Stable(style) => Ok(*style),
            Self::Pending(pending) => {
                let fingerprint: Option<[u8; 32]> =
                    legacy.map(|bytes| Sha256::digest(bytes).into());
                if fingerprint == Some(pending.expected_legacy) {
                    Ok(pending.next)
                } else if fingerprint == pending.previous_legacy {
                    Ok(pending.previous)
                } else {
                    Err("标注偏好恢复冲突。主偏好文件与待完成记录不匹配，请先备份两份文件。".into())
                }
            }
        }
    }
}

pub struct AnnotationPreferencesStore {
    base: SettingsFile,
    step_font_style: SettingsFile,
}

impl AnnotationPreferencesStore {
    pub fn load(path: PathBuf) -> Result<(Self, AnnotationPreferences), String> {
        let style_path = path.with_extension("step-font-style.json");
        let (base, mut preferences) = SettingsFile::load::<AnnotationPreferences>(path.clone())
            .map_err(|error| format!("{}：{error}", path.display()))?;
        preferences
            .validate()
            .map_err(|error| format!("{}：{error}", path.display()))?;
        let style_error = |error| format!("{}：{error}", style_path.display());
        let step_font_style = SettingsFile::open(style_path.clone()).map_err(style_error)?;
        if step_font_style.existed() {
            preferences.step_font_style = step_font_style
                .decode::<StepFontStyleFile>()
                .map_err(style_error)?
                .style(base.original.as_deref())
                .map_err(style_error)?;
        }
        Ok((
            Self {
                base,
                step_font_style,
            },
            preferences,
        ))
    }

    pub fn save(&mut self, preferences: &AnnotationPreferences) -> Result<Option<String>, String> {
        preferences.validate().map_err(str::to_owned)?;
        let mut legacy = preferences.clone();
        legacy.step_font_style = FontStyle::Normal;
        let saved_base = self.base.decode::<AnnotationPreferences>()?;
        let base = (saved_base != legacy)
            .then(|| SettingsFile::encode(&legacy))
            .transpose()?;
        let saved_style = self.step_font_style.decode::<StepFontStyleFile>()?;
        let previous = if self.step_font_style.existed() {
            saved_style.style(self.base.original.as_deref())?
        } else {
            saved_base.step_font_style
        };
        let next = preferences.step_font_style;
        // Replacing the legacy file commits a mixed update.
        let pending = base.as_ref().filter(|_| previous != next).map(|bytes| {
            StepFontStyleFile::Pending(PendingStepFontStyle {
                previous,
                next,
                previous_legacy: self
                    .base
                    .original
                    .as_deref()
                    .map(|bytes| Sha256::digest(bytes).into()),
                expected_legacy: Sha256::digest(bytes).into(),
            })
        });
        let promote = pending.is_some();
        let style = pending.or_else(|| {
            (previous != next
                || matches!(saved_style, StepFontStyleFile::Pending(_))
                || (!self.step_font_style.existed() && next != FontStyle::Normal))
                .then_some(StepFontStyleFile::Stable(next))
        });

        let (lock_path, lock) = self.base.lock(ANNOTATION_LOCK)?;
        self.base.verify_original()?;
        self.step_font_style.verify_original()?;
        let previous_style = self.step_font_style.original.clone();
        let mut warnings = Vec::new();
        if let Some(style) = style {
            warnings.extend(self.step_font_style.save_bytes(
                SettingsFile::encode(&style)?,
                &lock_path,
                &lock,
            )?);
        }
        if let Some(base) = base {
            match self.base.save_bytes(base, &lock_path, &lock) {
                Ok(warning) => warnings.extend(warning),
                Err(error) => {
                    if self.step_font_style.original != previous_style {
                        self.step_font_style
                            .restore(previous_style, &lock_path, &lock)
                            .map_err(|restore_error| {
                                format!(
                                    "{error}; could not restore step font style: {restore_error}"
                                )
                            })?;
                    }
                    return Err(error);
                }
            }
        }
        if promote {
            let result = SettingsFile::encode(&StepFontStyleFile::Stable(next))
                .and_then(|bytes| self.step_font_style.save_bytes(bytes, &lock_path, &lock));
            match result {
                Ok(warning) => warnings.extend(warning),
                Err(error) => {
                    warnings.push(format!("步骤标记字形已保存，但无法清理待完成记录：{error}"))
                }
            }
        }
        Ok((!warnings.is_empty()).then(|| warnings.join("；")))
    }
}

impl SettingsFile {
    pub fn open(path: PathBuf) -> Result<Self, String> {
        let original = read_file(&path)?;
        Ok(Self { path, original })
    }

    pub fn load<T: serde::de::DeserializeOwned + Default>(
        path: PathBuf,
    ) -> Result<(Self, T), String> {
        let file = Self::open(path)?;
        let value = file.decode()?;
        Ok((file, value))
    }

    pub fn existed(&self) -> bool {
        self.original.is_some()
    }

    pub fn decode<T: serde::de::DeserializeOwned + Default>(&self) -> Result<T, String> {
        match &self.original {
            Some(bytes) => serde_json::from_slice(bytes).map_err(|error| error.to_string()),
            None => Ok(T::default()),
        }
    }

    /// A warning means the requested data was saved but temporary cleanup reported an error.
    pub fn save(
        &mut self,
        value: &impl Serialize,
        lock_name: &str,
    ) -> Result<Option<String>, String> {
        let bytes = Self::encode(value)?;
        let (lock_path, lock) = self.lock(lock_name)?;
        self.save_bytes(bytes, &lock_path, &lock)
    }

    fn encode(value: &impl Serialize) -> Result<Vec<u8>, String> {
        let mut bytes = serde_json::to_vec_pretty(value).map_err(|error| error.to_string())?;
        bytes.push(b'\n');
        if bytes.len() as u64 > MAX_CONFIG_BYTES {
            return Err(format!("设置文件不能超过 {MAX_CONFIG_BYTES} 字节。"));
        }
        Ok(bytes)
    }

    fn lock(&self, lock_name: &str) -> Result<(PathBuf, File), String> {
        let parent = self
            .path
            .parent()
            .filter(|path| !path.as_os_str().is_empty())
            .unwrap_or(Path::new("."));
        fs::create_dir_all(parent).map_err(|error| error.to_string())?;
        let lock_path = parent.join(lock_name);
        let lock =
            open_lock(&lock_path).map_err(|error| format!("Settings are locked: {error}"))?;
        Ok((lock_path, lock))
    }

    fn verify_original(&self) -> Result<(), String> {
        if read_file(&self.path)? != self.original {
            return Err("Settings changed on disk; reload them before saving".into());
        }
        Ok(())
    }

    fn save_bytes(
        &mut self,
        bytes: Vec<u8>,
        lock_path: &Path,
        lock: &File,
    ) -> Result<Option<String>, String> {
        let result = save_using(&self.path, true, |file| {
            verify_lock(lock_path, lock)?;
            self.verify_original()?;
            file.write_all(&bytes).map_err(|error| error.to_string())?;
            verify_lock(lock_path, lock)
        });
        match result {
            Ok(()) => {
                self.original = Some(bytes);
                Ok(None)
            }
            Err(error)
                if read_file(&self.path).ok().flatten().as_deref() == Some(bytes.as_slice()) =>
            {
                self.original = Some(bytes);
                Ok(Some(error))
            }
            Err(error) => Err(error),
        }
    }

    fn restore(
        &mut self,
        original: Option<Vec<u8>>,
        lock_path: &Path,
        lock: &File,
    ) -> Result<(), String> {
        if let Some(bytes) = original {
            self.save_bytes(bytes, lock_path, lock)?;
        } else {
            verify_lock(lock_path, lock)?;
            self.verify_original()?;
            fs::remove_file(&self.path).map_err(|error| error.to_string())?;
            self.original = None;
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::process::{Child, Command, Stdio};

    #[test]
    fn picker_hex_case_defaults_to_uppercase_and_only_persists_lowercase() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let legacy = serde_json::to_value(Settings::default()).unwrap();
        assert!(legacy.get("pickerLowercaseHex").is_none());
        fs::write(&path, serde_json::to_vec(&legacy).unwrap()).unwrap();

        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        assert!(!settings.picker_lowercase_hex);
        settings.picker_lowercase_hex = true;
        store.save(&settings).unwrap();
        let saved: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(saved["pickerLowercaseHex"], true);
        assert!(
            SettingsStore::load(path.clone())
                .unwrap()
                .1
                .picker_lowercase_hex
        );

        settings.picker_lowercase_hex = false;
        store.save(&settings).unwrap();
        let saved: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(saved.get("pickerLowercaseHex").is_none());
        assert!(!SettingsStore::load(path).unwrap().1.picker_lowercase_hex);
    }

    #[test]
    fn magnifier_preferences_load_legacy_defaults_persist_and_reset() {
        use serde_json::{from_slice, json, to_value};

        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let legacy = Settings {
            picker_lowercase_hex: true,
            shortcut: "F1".into(),
            ..Settings::default()
        };
        let legacy_json = to_value(&legacy).unwrap();
        assert!(legacy_json.get("magnifierPreferences").is_none());
        fs::write(&path, serde_json::to_vec(&legacy_json).unwrap()).unwrap();
        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        assert_eq!(settings, legacy);
        assert_eq!(
            to_value(settings.magnifier_preferences).unwrap(),
            json!({
                "visibility": "manual", "gridSize": 9, "size": "standard", "pixelScale": 9,
                "marker": "outline", "gridLines": false, "showCoordinates": false,
                "usageTips": "automatic",
            }),
        );

        settings.magnifier_preferences = MagnifierPreferences {
            visibility: MagnifierVisibility::Automatic,
            grid_size: 15,
            size: MagnifierSize::Custom,
            pixel_scale: 18,
            marker: MagnifierMarker::Crosshair,
            grid_lines: true,
            show_coordinates: true,
            usage_tips: MagnifierUsageTips::Hide,
        };
        store.save(&settings).unwrap();
        let saved: serde_json::Value = from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(
            saved["magnifierPreferences"],
            json!({
                "visibility": "automatic", "gridSize": 15, "size": "custom", "pixelScale": 18,
                "marker": "crosshair", "gridLines": true, "showCoordinates": true,
                "usageTips": "hide",
            }),
        );
        assert_eq!(SettingsStore::load(path.clone()).unwrap().1, settings);

        let mut invalid = settings.clone();
        invalid.magnifier_preferences.pixel_scale = 3;
        assert!(store.save(&invalid).is_err());
        assert_eq!(SettingsStore::load(path.clone()).unwrap().1, settings);

        settings.magnifier_preferences = MagnifierPreferences::default();
        store.save(&settings).unwrap();
        let reset: serde_json::Value = from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(reset, legacy_json);
        assert_eq!(SettingsStore::load(path).unwrap().1, legacy);
    }

    #[test]
    fn magnifier_preferences_reject_invalid_config_objects_without_rewriting() {
        use serde_json::{json, to_value};

        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let mut config = to_value(Settings::default()).unwrap();
        let defaults = to_value(MagnifierPreferences::default()).unwrap();
        let mut missing_field = defaults.clone();
        missing_field.as_object_mut().unwrap().remove("marker");
        for invalid in [json!(null), json!([]), missing_field] {
            config["magnifierPreferences"] = invalid;
            let bytes = serde_json::to_vec(&config).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(SettingsStore::load(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
        for (field, invalid) in [
            ("visibility", json!("always")),
            ("gridSize", json!(6)),
            ("gridSize", json!(9.5)),
            ("size", json!("wide")),
            ("pixelScale", json!(3)),
            ("pixelScale", json!(19)),
            ("marker", json!("center")),
            ("gridLines", json!(1)),
            ("showCoordinates", json!("false")),
            ("usageTips", json!("auto")),
            ("unknown", json!(true)),
        ] {
            config["magnifierPreferences"] = defaults.clone();
            config["magnifierPreferences"][field] = invalid;
            let bytes = serde_json::to_vec(&config).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(SettingsStore::load(path.clone()).is_err(), "{field}");
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    #[test]
    fn jpeg_quality_defaults_for_legacy_files_and_persists_valid_overrides() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let legacy = serde_json::to_value(Settings::default()).unwrap();
        assert!(legacy.get("jpegQuality").is_none());
        fs::write(&path, serde_json::to_vec(&legacy).unwrap()).unwrap();

        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        assert_eq!(u8::from(settings.jpeg_quality), 90);
        settings.jpeg_quality = JpegQuality::try_from(47).unwrap();
        store.save(&settings).unwrap();
        let saved: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(saved["jpegQuality"], 47);
        assert_eq!(SettingsStore::load(path.clone()).unwrap().1, settings);

        for invalid in [
            serde_json::json!(0),
            serde_json::json!(101),
            serde_json::json!(-10),
            serde_json::json!(47.5),
            serde_json::json!("47"),
        ] {
            let mut rejected = legacy.clone();
            rejected["jpegQuality"] = invalid;
            let bytes = serde_json::to_vec(&rejected).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(SettingsStore::load(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    fn wait_for_signal(path: &Path) {
        for _ in 0..500 {
            if path.exists() {
                return;
            }
            std::thread::sleep(std::time::Duration::from_millis(20));
        }
        panic!("timed out waiting for {}", path.display());
    }

    struct ChildGuard(Child);
    impl Drop for ChildGuard {
        fn drop(&mut self) {
            if matches!(self.0.try_wait(), Ok(None)) {
                let _ = self.0.kill();
                let _ = self.0.wait();
            }
        }
    }

    #[test]
    fn settings_writer_child() {
        let Some(base) = std::env::var_os("PINORA_SETTINGS_LOCK_TEST") else {
            return;
        };
        let base = PathBuf::from(base);
        let (mut store, mut settings) = SettingsStore::load(base.join("settings.json")).unwrap();
        settings.always_on_top = true;
        fs::write(base.join("child-ready"), b"ready").unwrap();
        wait_for_signal(&base.join("try-locked"));
        assert!(store
            .save(&settings)
            .unwrap_err()
            .contains("Settings are locked"));
        fs::write(base.join("lock-rejected"), b"ok").unwrap();
        wait_for_signal(&base.join("try-stale"));
        assert!(store
            .save(&settings)
            .unwrap_err()
            .contains("Settings changed on disk"));
    }

    #[test]
    fn settings_lock_prevents_another_process_overwriting_a_migration() {
        use crate::{capture::CaptureSource, output::encode_preview, recent::RecentStore};
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let source = dir.path().join("recent");
        let target = dir.path().join("recent-new");
        let (mut config, mut settings) = SettingsStore::load(path.clone()).unwrap();
        settings.recent_directory = Some(source.clone());
        config.save(&settings).unwrap();
        let mut recent = RecentStore::open(source.clone(), dir.path().join("recent.lock")).unwrap();
        let image = encode_preview(CaptureSource::Region, 1, 1, vec![1, 2, 3, 255], 0).unwrap();
        let ticket = recent.reserve().unwrap();
        recent.insert(&ticket, 42, &image, 10).unwrap();

        let mut child = ChildGuard(
            Command::new(std::env::current_exe().unwrap())
                .args(["--exact", "config::tests::settings_writer_child"])
                .env("PINORA_SETTINGS_LOCK_TEST", dir.path())
                .stdout(Stdio::null())
                .stderr(Stdio::null())
                .spawn()
                .unwrap(),
        );
        wait_for_signal(&dir.path().join("child-ready"));
        let lock = open_lock(&dir.path().join(".pinora-settings.lock")).unwrap();
        fs::write(dir.path().join("try-locked"), b"go").unwrap();
        wait_for_signal(&dir.path().join("lock-rejected"));
        drop(lock);

        let warning = recent
            .migrate(target.clone(), |selected| {
                settings.recent_directory = Some(selected.to_path_buf());
                config.save(&settings)?;
                Ok(())
            })
            .unwrap();
        let old_image = source.join(format!("{}.png", ticket.id));
        if std::env::var_os("PINORA_EXPECT_SOURCE_CLEANED").is_some() {
            assert!(warning.is_none(), "{warning:?}");
            assert!(!old_image.exists());
        }
        if warning.is_none() {
            assert!(!old_image.exists());
        }
        fs::write(dir.path().join("try-stale"), b"go").unwrap();
        assert!(child.0.wait().unwrap().success());
        let (_, actual) = SettingsStore::load(path).unwrap();
        assert_eq!(actual.recent_directory, Some(target));
        assert!(!actual.always_on_top);
        assert_eq!(recent.load(&ticket.id).unwrap().png, image.png);
    }

    #[cfg(unix)]
    #[test]
    fn settings_lock_symlink_cannot_modify_an_unrelated_file() {
        use std::os::unix::fs::symlink;
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        store.save(&settings).unwrap();
        let original = fs::read(&path).unwrap();
        let lock = dir.path().join(".pinora-settings.lock");
        let foreign = dir.path().join("foreign.txt");
        fs::write(&foreign, b"keep").unwrap();
        fs::remove_file(&lock).unwrap();
        symlink(&foreign, &lock).unwrap();
        settings.always_on_top = true;
        assert!(store.save(&settings).is_err());
        assert_eq!(fs::read(foreign).unwrap(), b"keep");
        assert_eq!(fs::read(path).unwrap(), original);
    }

    #[cfg(unix)]
    #[test]
    fn replaced_settings_lock_is_detected_without_removing_files() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join(".pinora-settings.lock");
        let held = open_lock(&path).unwrap();
        let original = dir.path().join("moved-lock");
        fs::rename(&path, &original).unwrap();
        fs::write(&path, b"replacement").unwrap();
        assert!(verify_lock(&path, &held).is_err());
        assert!(original.exists());
        assert_eq!(fs::read(path).unwrap(), b"replacement");
    }

    #[test]
    fn recovery_load_requires_an_existing_valid_file_without_writing() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        assert!(SettingsStore::load_existing(path.clone()).is_err());
        fs::write(&path, b"not json").unwrap();
        assert!(SettingsStore::load_existing(path.clone()).is_err());
        assert_eq!(fs::read(&path).unwrap(), b"not json");
        let settings = Settings {
            shortcut: "F1".into(),
            ..Settings::default()
        };
        let bytes = serde_json::to_vec(&settings).unwrap();
        fs::write(&path, &bytes).unwrap();
        let (_, recovered) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(recovered, settings);
        assert_eq!(fs::read(path).unwrap(), bytes);
    }

    #[test]
    fn copy_on_complete_defaults_on_for_legacy_settings_and_persists_opt_out() {
        let mut legacy = serde_json::to_value(Settings::default()).unwrap();
        legacy.as_object_mut().unwrap().remove("copyOnComplete");
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        fs::write(&path, serde_json::to_vec(&legacy).unwrap()).unwrap();
        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        assert!(settings.copy_on_complete);
        settings.copy_on_complete = false;
        store.save(&settings).unwrap();
        assert!(!SettingsStore::load(path).unwrap().1.copy_on_complete);
    }

    #[test]
    fn old_v1_settings_gain_pin_defaults_without_changing_capture_key() {
        let mut value = serde_json::to_value(Settings::default()).unwrap();
        value.as_object_mut().unwrap().remove("pinShortcut");
        value.as_object_mut().unwrap().remove("pinShortcutEnabled");
        value.as_object_mut().unwrap().remove("recentLimit");
        value.as_object_mut().unwrap().remove("recentDirectory");
        value["shortcut"] = "F1".into();
        let settings: Settings = serde_json::from_value(value).unwrap();
        assert_eq!(settings.shortcut, "F1");
        assert_eq!(settings.pin_shortcut, pin_shortcut());
        assert!(settings.pin_shortcut_enabled);
        assert_eq!(settings.recent_limit, 10);
        assert_eq!(settings.recent_directory, None);
        let mut invalid = settings;
        invalid.pin_shortcut = "bad\nkey".into();
        assert!(invalid.validate().is_err());
    }

    #[test]
    fn annotation_preferences_preserve_the_legacy_settings_file() {
        use crate::annotation::FontStyle;
        use crate::annotation_preferences::{AnnotationMenu, AnnotationPreferenceUpdate};

        let directory = tempfile::tempdir().unwrap();
        let settings_path = directory.path().join("settings.json");
        let preferences_path = directory.path().join("annotation-preferences.json");
        let (mut settings_store, mut settings) =
            SettingsStore::load(settings_path.clone()).unwrap();
        settings.shortcut = "F1".into();
        settings_store.save(&settings).unwrap();
        let legacy_bytes = fs::read(&settings_path).unwrap();
        let legacy: serde_json::Value = serde_json::from_slice(&legacy_bytes).unwrap();
        assert!(legacy.get("annotationPreferences").is_none());

        fs::write(&preferences_path, r#"{"stepStyle":"roman"}"#).unwrap();
        let (mut store, mut preferences) =
            AnnotationPreferencesStore::load(preferences_path.clone()).unwrap();
        let (mut stale, defaults) =
            AnnotationPreferencesStore::load(preferences_path.clone()).unwrap();
        assert_eq!(preferences.default_menu, AnnotationMenu::Shape);
        preferences.default_menu = AnnotationMenu::Text;
        for patch in [
            serde_json::json!({ "shape": "ellipse" }),
            serde_json::json!({ "fontSize": 48 }),
        ] {
            let update: AnnotationPreferenceUpdate = serde_json::from_value(patch).unwrap();
            preferences.apply(update);
        }
        store.save(&preferences).unwrap();
        assert!(stale.save(&defaults).is_err());
        let compatible_bytes = fs::read(&preferences_path).unwrap();
        let compatible: serde_json::Value = serde_json::from_slice(&compatible_bytes).unwrap();
        assert!(compatible.get("stepFontStyle").is_none());
        assert_eq!(compatible["shape"], "ellipse");
        assert_eq!(compatible["fontSize"], 48);

        let style_path = preferences_path.with_extension("step-font-style.json");
        assert!(!style_path.exists());
        let (mut stale_style, mut stale_preferences) =
            AnnotationPreferencesStore::load(preferences_path.clone()).unwrap();
        let update: AnnotationPreferenceUpdate =
            serde_json::from_value(serde_json::json!({ "stepFontStyle": "boldItalic" })).unwrap();
        preferences.apply(update);
        store.save(&preferences).unwrap();
        assert_eq!(fs::read(&preferences_path).unwrap(), compatible_bytes);
        assert_eq!(
            serde_json::from_slice::<FontStyle>(&fs::read(&style_path).unwrap()).unwrap(),
            FontStyle::BoldItalic
        );
        stale_preferences.default_menu = AnnotationMenu::Step;
        assert!(stale_style.save(&stale_preferences).is_err());
        assert_eq!(fs::read(&preferences_path).unwrap(), compatible_bytes);
        let (_, persisted) = AnnotationPreferencesStore::load(preferences_path.clone()).unwrap();
        let values = serde_json::to_value(&persisted).unwrap();
        assert_eq!(values["defaultMenu"], "text");
        assert_eq!(values["shape"], "ellipse");
        assert_eq!(values["fontSize"], 48);
        assert_eq!(values["stepFontSize"], 24);
        assert_eq!(values["stepStyle"], "roman");
        assert_eq!(values["fontStyle"], "normal");
        assert_eq!(values["stepFontStyle"], "boldItalic");
        preferences.apply(AnnotationPreferenceUpdate::FontSize(0));
        assert!(store.save(&preferences).is_err());
        assert_eq!(
            AnnotationPreferencesStore::load(preferences_path.clone())
                .unwrap()
                .1,
            persisted
        );
        assert_eq!(fs::read(&settings_path).unwrap(), legacy_bytes);

        preferences = persisted;
        preferences.apply(AnnotationPreferenceUpdate::StepFontStyle(FontStyle::Normal));
        store.save(&preferences).unwrap();
        assert_eq!(fs::read(&preferences_path).unwrap(), compatible_bytes);
        assert_eq!(
            AnnotationPreferencesStore::load(preferences_path.clone())
                .unwrap()
                .1
                .step_font_style,
            FontStyle::Normal
        );

        fs::write(&preferences_path, b"corrupt").unwrap();
        assert!(AnnotationPreferencesStore::load(preferences_path.clone()).is_err());
        assert_eq!(SettingsStore::load(settings_path).unwrap().1, settings);
        settings.copy_on_complete = false;
        settings_store.save(&settings).unwrap();
        assert_eq!(fs::read(preferences_path).unwrap(), b"corrupt");
    }

    #[test]
    fn annotation_preferences_recovers_interrupted_mixed_updates() {
        use crate::annotation_preferences::AnnotationMenu;

        let old_base = br#"{"defaultMenu":"text"}"#;
        let mut updated_legacy = AnnotationPreferences::default();
        updated_legacy.default_menu = AnnotationMenu::Step;
        let new_base = SettingsFile::encode(&updated_legacy).unwrap();
        let pending = StepFontStyleFile::Pending(PendingStepFontStyle {
            previous: FontStyle::Italic,
            next: FontStyle::Bold,
            previous_legacy: Some(Sha256::digest(old_base).into()),
            expected_legacy: Sha256::digest(&new_base).into(),
        });
        for legacy_was_replaced in [false, true] {
            let directory = tempfile::tempdir().unwrap();
            let path = directory.path().join("annotation-preferences.json");
            let style_path = path.with_extension("step-font-style.json");
            let (legacy, menu, expected_style) = if legacy_was_replaced {
                (new_base.as_slice(), AnnotationMenu::Step, FontStyle::Bold)
            } else {
                (old_base.as_slice(), AnnotationMenu::Text, FontStyle::Italic)
            };
            fs::write(&path, legacy).unwrap();
            fs::write(&style_path, SettingsFile::encode(&pending).unwrap()).unwrap();
            let (mut store, mut preferences) =
                AnnotationPreferencesStore::load(path.clone()).unwrap();
            assert_eq!(preferences.default_menu, menu);
            assert_eq!(preferences.step_font_style, expected_style);

            preferences.default_menu = AnnotationMenu::Shape;
            store.save(&preferences).unwrap();
            assert_eq!(
                serde_json::from_slice::<FontStyle>(&fs::read(&style_path).unwrap()).unwrap(),
                expected_style
            );
            assert_eq!(
                AnnotationPreferencesStore::load(path.clone()).unwrap().1,
                preferences
            );

            preferences.default_menu = AnnotationMenu::None;
            preferences.step_font_style = FontStyle::BoldItalic;
            store.save(&preferences).unwrap();
            assert_eq!(
                serde_json::from_slice::<FontStyle>(&fs::read(&style_path).unwrap()).unwrap(),
                FontStyle::BoldItalic
            );
            assert_eq!(
                AnnotationPreferencesStore::load(path).unwrap().1,
                preferences
            );
        }
    }

    #[test]
    fn annotation_preferences_retains_both_files_on_recovery_conflict() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        let style_path = path.with_extension("step-font-style.json");
        let intended = br#"{"defaultMenu":"step"}"#;
        let pending = SettingsFile::encode(&StepFontStyleFile::Pending(PendingStepFontStyle {
            previous: FontStyle::Normal,
            next: FontStyle::Bold,
            previous_legacy: None,
            expected_legacy: Sha256::digest(intended).into(),
        }))
        .unwrap();
        fs::write(&style_path, &pending).unwrap();
        assert_eq!(
            AnnotationPreferencesStore::load(path.clone())
                .unwrap()
                .1
                .step_font_style,
            FontStyle::Normal
        );
        fs::write(&path, intended).unwrap();
        assert_eq!(
            AnnotationPreferencesStore::load(path.clone())
                .unwrap()
                .1
                .step_font_style,
            FontStyle::Bold
        );

        // A downgraded app can write the legacy file without resolving the sidecar.
        let downgraded_edit = br#"{"defaultMenu":"none"}"#;
        fs::write(&path, downgraded_edit).unwrap();
        let error = AnnotationPreferencesStore::load(path.clone())
            .err()
            .unwrap();
        assert!(error.contains("恢复冲突"), "{error}");
        assert!(error.contains(style_path.to_str().unwrap()), "{error}");
        assert_eq!(fs::read(&path).unwrap(), downgraded_edit);
        assert_eq!(fs::read(&style_path).unwrap(), pending);
    }

    #[test]
    fn annotation_preferences_restore_sidecar_if_legacy_write_fails() {
        use crate::annotation_preferences::AnnotationMenu;

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        let style_path = path.with_extension("step-font-style.json");
        fs::write(&path, br#"{"defaultMenu":"text"}"#).unwrap();
        let mut permissions = fs::metadata(&path).unwrap().permissions();
        let original_permissions = permissions.clone();
        permissions.set_readonly(true);
        fs::set_permissions(&path, permissions).unwrap();

        let (mut store, mut preferences) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        preferences.default_menu = AnnotationMenu::Step;
        preferences.step_font_style = FontStyle::Bold;
        assert!(store.save(&preferences).is_err());
        assert!(!style_path.exists());
        assert_eq!(fs::read(&path).unwrap(), br#"{"defaultMenu":"text"}"#);

        fs::write(&style_path, br#""italic""#).unwrap();
        let (mut store, mut preferences) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        preferences.default_menu = AnnotationMenu::Step;
        preferences.step_font_style = FontStyle::BoldItalic;
        assert!(store.save(&preferences).is_err());
        assert_eq!(fs::read(&style_path).unwrap(), br#""italic""#);
        assert_eq!(fs::read(&path).unwrap(), br#"{"defaultMenu":"text"}"#);
        fs::set_permissions(&path, original_permissions).unwrap();
        fs::write(&style_path, b"invalid").unwrap();
        let error = AnnotationPreferencesStore::load(path).err().unwrap();
        assert!(error.contains(style_path.to_str().unwrap()), "{error}");
    }

    #[test]
    fn step_text_is_enabled_in_legacy_settings_and_persists_when_disabled() {
        let legacy = serde_json::to_value(Settings::default()).unwrap();
        assert!(legacy.get("stepAutoText").is_none());
        let mut settings: Settings = serde_json::from_value(legacy).unwrap();
        assert!(settings.step_auto_text);

        settings.step_auto_text = false;
        let saved = serde_json::to_value(settings).unwrap();
        assert_eq!(saved["stepAutoText"], false);
        let reloaded: Settings = serde_json::from_value(saved).unwrap();
        assert!(!reloaded.step_auto_text);
    }

    #[test]
    fn recent_settings_validate_capacity_and_directory() {
        let mut settings = Settings::default();
        for limit in [0, 101] {
            settings.recent_limit = limit;
            assert!(settings.validate().is_err());
        }
        settings.recent_limit = 100;
        settings.recent_directory = Some(PathBuf::from("relative"));
        assert!(settings.validate().is_err());
        settings.recent_directory = Some(tempfile::tempdir().unwrap().path().to_path_buf());
        assert!(settings.validate().is_ok());
    }

    #[test]
    fn toolbar_alignment_defaults_right_and_persists_left() {
        let path = tempfile::tempdir().unwrap();
        let file = path.path().join("settings.json");
        let legacy = serde_json::to_value(Settings::default()).unwrap();
        assert!(legacy.get("toolbarAlignment").is_none());
        fs::write(&file, serde_json::to_vec(&legacy).unwrap()).unwrap();
        let (mut store, mut settings) = SettingsStore::load(file.clone()).unwrap();
        assert_eq!(settings.toolbar_alignment, ToolbarAlignment::Right);
        settings.toolbar_alignment = ToolbarAlignment::Left;
        store.save(&settings).unwrap();
        assert_eq!(
            SettingsStore::load(file.clone())
                .unwrap()
                .1
                .toolbar_alignment,
            ToolbarAlignment::Left
        );
        settings.toolbar_alignment = ToolbarAlignment::Right;
        store.save(&settings).unwrap();
        let restored: serde_json::Value = serde_json::from_slice(&fs::read(file).unwrap()).unwrap();
        assert!(restored.get("toolbarAlignment").is_none());
    }

    #[test]
    fn legacy_settings_gain_valid_border_defaults_and_reject_invalid_styles() {
        let mut value = serde_json::to_value(Settings::default()).unwrap();
        value
            .as_object_mut()
            .unwrap()
            .remove("selectionBorderWidth");
        value
            .as_object_mut()
            .unwrap()
            .remove("selectionBorderColor");
        let mut settings: Settings = serde_json::from_value(value.clone()).unwrap();
        assert_eq!(settings.selection_border_width, 2);
        assert_eq!(settings.selection_border_color, "#286447");
        assert!(settings.validate().is_ok());
        value["selectionBorderColor"] = "#ffffff".into();
        let saved: Settings = serde_json::from_value(value).unwrap();
        assert_eq!(saved.selection_border_color, "#ffffff");
        for width in [0, 13] {
            settings.selection_border_width = width;
            assert!(settings.validate().is_err());
        }
        settings.selection_border_width = 12;
        for color in ["red", "#fffffg", "#ffffff;", "#éabcd"] {
            settings.selection_border_color = color.into();
            assert!(settings.validate().is_err());
        }
        settings.selection_border_color = "#12AbEF".into();
        assert!(settings.validate().is_ok());
    }

    #[test]
    fn pin_border_defaults_and_round_trips_independently_of_selection_border() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let mut legacy = serde_json::to_value(Settings::default()).unwrap();
        assert!(legacy.get("pinBorder").is_none());
        legacy["selectionBorderWidth"] = 7.into();
        legacy["selectionBorderColor"] = "#112233".into();
        fs::write(&path, serde_json::to_vec(&legacy).unwrap()).unwrap();
        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        assert_eq!(settings.pin_border.width, 1);
        assert_eq!(settings.pin_border.color, "#286447");
        assert_eq!(settings.pin_border.line_style, PinBorderLineStyle::Solid);

        settings.pin_border.width = 13;
        assert!(settings.validate().is_err());
        settings.pin_border.width = 3;
        settings.pin_border.color = "red".into();
        assert!(settings.validate().is_err());
        settings.pin_border.color = "#123456".into();
        settings.pin_border.line_style = PinBorderLineStyle::Dashed;
        store.save(&settings).unwrap();
        let (_, saved) = SettingsStore::load(path.clone()).unwrap();
        assert_eq!(saved.pin_border, settings.pin_border);
        assert_eq!(saved.selection_border_width, 7);
        assert_eq!(saved.selection_border_color, "#112233");

        let mut style = serde_json::to_value(&saved).unwrap();
        assert_eq!(style["pinBorder"]["lineStyle"], "dashed");
        for invalid in ["double", "dotted"] {
            style["pinBorder"]["lineStyle"] = invalid.into();
            assert!(serde_json::from_value::<PinBorder>(style["pinBorder"].clone()).is_err());
            let bytes = serde_json::to_vec(&style).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(SettingsStore::load_existing(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    #[test]
    fn dotted_annotation_preferences_can_return_to_the_legacy_solid_format() {
        use crate::{annotation::LineStyle, annotation_preferences::AnnotationPreferenceUpdate};

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        fs::write(&path, br#"{"shape":"pencil","lineWidth":9}"#).unwrap();
        let (mut store, mut preferences) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        preferences.apply(AnnotationPreferenceUpdate::LineStyle(LineStyle::Dotted));
        store.save(&preferences).unwrap();
        let (_, saved) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        assert_eq!(saved, preferences);
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(json["lineStyle"], "dotted");

        preferences.apply(AnnotationPreferenceUpdate::LineStyle(LineStyle::Solid));
        store.save(&preferences).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(path).unwrap()).unwrap();
        assert!(json.get("lineStyle").is_none());
        assert_eq!(json["shape"], "pencil");
        assert_eq!(json["lineWidth"], 9);
    }

    #[test]
    fn pin_background_loads_legacy_settings_and_omits_the_transparent_default() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        fs::write(
            &path,
            br#"{"version":1,"shortcutEnabled":false,"shortcut":"F1","defaultFormat":"png","alwaysOnTop":true,"ocrEngine":"native","remoteOcrEnabled":false}"#,
        )
        .unwrap();
        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        assert_eq!(settings.pin_background, PinBackground::Transparent);
        for (background, wire) in [
            (PinBackground::CheckerboardDark, "checkerboard-dark"),
            (PinBackground::CheckerboardLight, "checkerboard-light"),
        ] {
            settings.pin_background = background;
            store.save(&settings).unwrap();
            let json: serde_json::Value =
                serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
            assert_eq!(json["pinBackground"], wire);
            let (_, saved) = SettingsStore::load_existing(path.clone()).unwrap();
            assert_eq!(saved.pin_background, background);
            assert!(saved.always_on_top);
            assert_eq!(saved.shortcut, "F1");
        }

        settings.pin_background = PinBackground::Transparent;
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(path).unwrap()).unwrap();
        assert!(json.get("pinBackground").is_none());
        assert_eq!(json["alwaysOnTop"], true);
        assert_eq!(json["shortcut"], "F1");
        assert_eq!(json["shortcutEnabled"], false);
    }

    #[test]
    fn quick_save_directory_loads_legacy_settings_and_resets_to_an_omitted_field() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        fs::write(
            &path,
            br#"{"version":1,"shortcutEnabled":false,"shortcut":"F1","defaultFormat":"png","alwaysOnTop":true,"ocrEngine":"native","remoteOcrEnabled":false}"#,
        )
        .unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(settings.quick_save_directory, None);

        let custom = directory.path().join("自选  导出目录");
        settings.quick_save_directory = Some(custom.clone());
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(json["quickSaveDirectory"], custom.to_str().unwrap());
        let (_, reloaded) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(reloaded, settings);
        assert!(!custom.exists());

        settings.quick_save_directory = None;
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(json.get("quickSaveDirectory").is_none());
        assert_eq!(json["alwaysOnTop"], true);
        assert_eq!(json["shortcut"], "F1");
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, settings);
    }

    #[test]
    fn invalid_quick_save_directory_is_rejected_without_touching_the_settings_file() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let mut invalid = serde_json::to_value(Settings::default()).unwrap();
        for value in [
            "relative/目录".into(),
            "".into(),
            format!("{}\0", directory.path().display()).into(),
            serde_json::json!(["/directory"]),
        ] {
            invalid["quickSaveDirectory"] = value;
            let bytes = serde_json::to_vec(&invalid).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(SettingsStore::load_existing(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }

        #[cfg(unix)]
        {
            use std::os::unix::ffi::OsStringExt;
            let settings = Settings {
                quick_save_directory: Some(PathBuf::from(std::ffi::OsString::from_vec(vec![
                    b'/', 0xff,
                ]))),
                ..Settings::default()
            };
            assert!(settings.validate().is_err());
        }
    }

    #[test]
    fn quick_save_directory_pattern_round_trips_without_expanding_or_changing_literal_path() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let literal = directory.path().join("截图-$9");
        let legacy = Settings {
            quick_save_directory: Some(literal.clone()),
            ..Settings::default()
        };
        fs::write(&path, serde_json::to_vec(&legacy).unwrap()).unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(settings, legacy);
        assert_eq!(settings.quick_save_directory_pattern, None);

        let pattern = "${PINORA_TEST_UNDEFINED_VARIABLE}/截图";
        settings.quick_save_directory_pattern = Some(pattern.into());
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(json["quickSaveDirectory"], literal.to_str().unwrap());
        assert_eq!(json["quickSaveDirectoryPattern"], pattern);
        assert_eq!(
            SettingsStore::load_existing(path.clone()).unwrap().1,
            settings
        );
        assert!(!literal.exists());

        settings.quick_save_directory_pattern = None;
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(json.get("quickSaveDirectoryPattern").is_none());
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn invalid_quick_save_directory_pattern_does_not_change_settings() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        settings.quick_save_directory_pattern = Some("${HOME}/截图".into());
        store.save(&settings).unwrap();
        let bytes = fs::read(&path).unwrap();

        for pattern in ["", "%UNTERMINATED", "${A=B}", "截图\0目录"] {
            let invalid = Settings {
                quick_save_directory_pattern: Some(pattern.into()),
                ..settings.clone()
            };
            assert!(store.save(&invalid).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }

        let invalid = Settings {
            quick_save_directory_pattern: Some("${UNTERMINATED".into()),
            ..settings.clone()
        };
        let invalid_bytes = serde_json::to_vec(&invalid).unwrap();
        fs::write(&path, &invalid_bytes).unwrap();
        assert!(SettingsStore::load_existing(path.clone()).is_err());
        assert_eq!(fs::read(path).unwrap(), invalid_bytes);
    }

    #[test]
    fn oversized_quick_save_directory_pattern_preserves_the_readable_settings_file() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            shortcut: "F1".into(),
            ..Settings::default()
        };
        let bytes = serde_json::to_vec(&legacy).unwrap();
        fs::write(&path, &bytes).unwrap();
        let (mut store, _) = SettingsStore::load_existing(path.clone()).unwrap();

        let mut candidate = Settings {
            quick_save_directory_pattern: Some(String::new()),
            ..legacy.clone()
        };
        let json_overhead = serde_json::to_vec_pretty(&candidate).unwrap().len() + 1;
        let pattern_at_limit = "x".repeat(MAX_CONFIG_BYTES as usize - json_overhead);
        candidate.quick_save_directory_pattern = Some(format!("{pattern_at_limit}x"));
        assert!(candidate.validate().is_ok());
        assert_eq!(
            store.save(&candidate).unwrap_err(),
            format!("设置文件不能超过 {MAX_CONFIG_BYTES} 字节。")
        );
        assert_eq!(fs::read(&path).unwrap(), bytes);
        assert!(!directory.path().join(".pinora-settings.lock").exists());
        assert_eq!(
            SettingsStore::load_existing(path.clone()).unwrap().1,
            legacy
        );

        candidate.quick_save_directory_pattern = Some(pattern_at_limit);
        store.save(&candidate).unwrap();
        assert_eq!(fs::metadata(&path).unwrap().len(), MAX_CONFIG_BYTES);
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, candidate);
    }

    #[test]
    fn output_name_template_round_trips_and_omits_reset_in_legacy_format() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            quick_save_directory: Some(directory.path().join("另一个目录")),
            ..Settings::default()
        };
        let legacy_bytes = serde_json::to_vec(&legacy).unwrap();
        fs::write(&path, legacy_bytes).unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(settings.output_name_template, None);

        let template = "截图-$yyyy-MM-dd$-$seq$";
        settings.output_name_template = Some(template.into());
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(json["outputNameTemplate"], template);
        assert_eq!(
            SettingsStore::load_existing(path.clone()).unwrap().1,
            settings
        );

        settings.output_name_template = None;
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(json.get("outputNameTemplate").is_none());
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn invalid_output_name_templates_do_not_change_settings() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let valid = Settings {
            output_name_template: Some("截图-$seq$".into()),
            ..Settings::default()
        };
        let (mut store, _) = SettingsStore::load(path.clone()).unwrap();
        store.save(&valid).unwrap();
        let bytes = fs::read(&path).unwrap();

        for template in ["", "$unknown$", "../截图-$seq$", "截图\0"] {
            let invalid = Settings {
                output_name_template: Some(template.into()),
                ..valid.clone()
            };
            assert!(store.save(&invalid).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }

        let invalid = Settings {
            output_name_template: Some("$unknown$".into()),
            ..valid
        };
        let invalid_bytes = serde_json::to_vec(&invalid).unwrap();
        fs::write(&path, &invalid_bytes).unwrap();
        assert!(SettingsStore::load_existing(path.clone()).is_err());
        assert_eq!(fs::read(path).unwrap(), invalid_bytes);
    }

    #[test]
    fn output_corner_radius_defaults_for_legacy_settings_and_omits_zero_when_reset() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            output_name_template: Some("截图-$seq$".into()),
            ..Settings::default()
        };
        let legacy_bytes = serde_json::to_vec(&legacy).unwrap();
        fs::write(&path, legacy_bytes).unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(settings.output_corner_radius, 0);

        for radius in [18, MAX_OUTPUT_CORNER_RADIUS] {
            settings.output_corner_radius = radius;
            store.save(&settings).unwrap();
            let json: serde_json::Value =
                serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
            assert_eq!(json["outputCornerRadius"], radius);
            assert_eq!(
                SettingsStore::load_existing(path.clone()).unwrap().1,
                settings
            );
        }

        settings.output_corner_radius = 0;
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(json.get("outputCornerRadius").is_none());
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn invalid_output_corner_radius_does_not_change_settings() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let valid = Settings {
            output_corner_radius: 18,
            ..Settings::default()
        };
        let (mut store, _) = SettingsStore::load(path.clone()).unwrap();
        store.save(&valid).unwrap();
        let bytes = fs::read(&path).unwrap();

        let invalid = Settings {
            output_corner_radius: MAX_OUTPUT_CORNER_RADIUS + 1,
            ..valid.clone()
        };
        assert!(store.save(&invalid).is_err());
        assert_eq!(fs::read(&path).unwrap(), bytes);

        let mut external = serde_json::to_value(valid).unwrap();
        for radius in [
            serde_json::json!(MAX_OUTPUT_CORNER_RADIUS + 1),
            serde_json::json!(-1),
            serde_json::json!(12.5),
            serde_json::json!("12"),
        ] {
            external["outputCornerRadius"] = radius;
            let invalid_bytes = serde_json::to_vec(&external).unwrap();
            fs::write(&path, &invalid_bytes).unwrap();
            assert!(SettingsStore::load_existing(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), invalid_bytes);
        }
    }

    #[test]
    fn output_border_loads_legacy_settings_and_restores_legacy_shape_on_reset() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            output_corner_radius: 18,
            pin_border: PinBorder {
                width: 3,
                color: "#abcdef".into(),
                ..PinBorder::default()
            },
            ..Settings::default()
        };
        let legacy_bytes = serde_json::to_vec(&legacy).unwrap();
        fs::write(&path, legacy_bytes).unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(settings.output_border, OutputBorder::default());

        for width in [1024, 0] {
            settings.output_border = OutputBorder {
                width,
                color: "#aB12cD".into(),
            };
            store.save(&settings).unwrap();
            let json: serde_json::Value =
                serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
            assert_eq!(
                json["outputBorder"],
                serde_json::json!({"width": width, "color": "#aB12cD"})
            );
            assert_eq!(
                SettingsStore::load_existing(path.clone()).unwrap().1,
                settings
            );
        }

        settings.output_border = OutputBorder::default();
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(json.get("outputBorder").is_none());
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn invalid_output_border_does_not_modify_settings() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let valid = Settings {
            output_border: OutputBorder {
                width: 4,
                color: "#abcdef".into(),
            },
            ..Settings::default()
        };
        let (mut store, _) = SettingsStore::load(path.clone()).unwrap();
        store.save(&valid).unwrap();
        let bytes = fs::read(&path).unwrap();

        for (width, color) in [(1025, "#abcdef"), (4, "#fff"), (0, "#aabbcc00")] {
            let invalid = Settings {
                output_border: OutputBorder {
                    width,
                    color: color.into(),
                },
                ..valid.clone()
            };
            assert!(store.save(&invalid).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }

        let mut external = serde_json::to_value(valid).unwrap();
        external["outputBorder"] = serde_json::json!({"width": 4, "color": "red"});
        let invalid_bytes = serde_json::to_vec(&external).unwrap();
        fs::write(&path, &invalid_bytes).unwrap();
        assert!(SettingsStore::load_existing(path.clone()).is_err());
        assert_eq!(fs::read(path).unwrap(), invalid_bytes);
    }

    #[test]
    fn output_shadow_loads_legacy_settings_and_resets_without_changing_other_effects() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            output_corner_radius: 18,
            output_border: OutputBorder {
                width: 7,
                color: "#abcdef".into(),
            },
            ..Settings::default()
        };
        let legacy_bytes = serde_json::to_vec(&legacy).unwrap();
        fs::write(&path, legacy_bytes).unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(
            settings.output_shadow,
            OutputShadow {
                width: 0,
                color: "#000000".into(),
                opacity: 50,
            }
        );

        for (width, opacity) in [(1024, 100), (8, 0), (0, 50)] {
            settings.output_shadow = OutputShadow {
                width,
                color: "#aB12cD".into(),
                opacity,
            };
            store.save(&settings).unwrap();
            let json: serde_json::Value =
                serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
            assert_eq!(
                json["outputShadow"],
                serde_json::json!({"width": width, "color": "#aB12cD", "opacity": opacity})
            );
            assert_eq!(
                SettingsStore::load_existing(path.clone()).unwrap().1,
                settings
            );
        }

        settings.output_shadow = OutputShadow::default();
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(json.get("outputShadow").is_none());
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn invalid_output_shadow_does_not_modify_settings() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let valid = Settings {
            output_shadow: OutputShadow {
                width: 8,
                color: "#abcdef".into(),
                opacity: 50,
            },
            ..Settings::default()
        };
        let (mut store, _) = SettingsStore::load(path.clone()).unwrap();
        store.save(&valid).unwrap();
        let bytes = fs::read(&path).unwrap();

        for (width, color, opacity) in [(1025, "#abcdef", 50), (4, "#fff", 50), (0, "#000000", 101)]
        {
            let invalid = Settings {
                output_shadow: OutputShadow {
                    width,
                    color: color.into(),
                    opacity,
                },
                ..valid.clone()
            };
            assert!(store.save(&invalid).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }

        let mut external = serde_json::to_value(valid).unwrap();
        external["outputShadow"] =
            serde_json::json!({"width": 4, "color": "#000000", "opacity": -1});
        let invalid_bytes = serde_json::to_vec(&external).unwrap();
        fs::write(&path, &invalid_bytes).unwrap();
        assert!(SettingsStore::load_existing(path.clone()).is_err());
        assert_eq!(fs::read(path).unwrap(), invalid_bytes);
    }

    #[test]
    fn export_background_color_round_trips_and_omits_the_disabled_default() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            output_corner_radius: 18,
            output_shadow: OutputShadow {
                width: 12,
                ..OutputShadow::default()
            },
            ..Settings::default()
        };
        fs::write(&path, serde_json::to_vec(&legacy).unwrap()).unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert!(settings.export_background().unwrap().is_none());

        settings.export_background_color = Some("#aB12cD".into());
        store.save(&settings).unwrap();
        let json: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(json["exportBackgroundColor"], "#aB12cD");
        let (_, reloaded) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(reloaded, settings);
        assert_eq!(
            reloaded.export_background().unwrap().unwrap().color,
            [171, 18, 205]
        );

        settings.export_background_color = None;
        store.save(&settings).unwrap();
        let mut json: serde_json::Value =
            serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(json.get("exportBackgroundColor").is_none());
        assert_eq!(
            SettingsStore::load_existing(path.clone()).unwrap().1,
            legacy
        );

        json["exportBackgroundColor"] = "".into();
        fs::write(&path, serde_json::to_vec(&json).unwrap()).unwrap();
        let (mut store, empty) = SettingsStore::load_existing(path.clone()).unwrap();
        assert!(empty.export_background().unwrap().is_none());
        store.save(&empty).unwrap();
        let reread: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(reread.get("exportBackgroundColor").is_none());
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn invalid_export_background_color_does_not_change_settings() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let valid = Settings {
            export_background_color: Some("#123abc".into()),
            ..Settings::default()
        };
        let (mut store, _) = SettingsStore::load(path.clone()).unwrap();
        store.save(&valid).unwrap();
        let bytes = fs::read(&path).unwrap();

        for color in [" ", "red", "#abc", "#123abcd1", "#12xyz0"] {
            let invalid = Settings {
                export_background_color: Some(color.into()),
                ..valid.clone()
            };
            assert!(store.save(&invalid).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }

        let mut external = serde_json::to_value(valid).unwrap();
        external["exportBackgroundColor"] = serde_json::json!([26, 82, 20]);
        let invalid_bytes = serde_json::to_vec(&external).unwrap();
        fs::write(&path, &invalid_bytes).unwrap();
        assert!(SettingsStore::load_existing(path.clone()).is_err());
        assert_eq!(fs::read(path).unwrap(), invalid_bytes);
    }

    #[test]
    fn pin_thumbnail_size_loads_legacy_default_and_omits_reset() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            pin_background: PinBackground::CheckerboardLight,
            ..Settings::default()
        };
        let legacy_json = serde_json::to_value(&legacy).unwrap();
        assert!(legacy_json.get("pinThumbnailSize").is_none());
        fs::write(&path, serde_json::to_vec(&legacy_json).unwrap()).unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(settings.pin_thumbnail_size, 160);

        for size in [MIN_PIN_THUMBNAIL_SIZE, 251, MAX_PIN_THUMBNAIL_SIZE] {
            settings.pin_thumbnail_size = size;
            store.save(&settings).unwrap();
            let json: serde_json::Value =
                serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
            assert_eq!(json["pinThumbnailSize"], size);
            assert_eq!(
                SettingsStore::load_existing(path.clone()).unwrap().1,
                settings
            );
        }

        settings.pin_thumbnail_size = DEFAULT_PIN_THUMBNAIL_SIZE;
        store.save(&settings).unwrap();
        let persisted: serde_json::Value =
            serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(persisted, legacy_json);
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn recoverable_closed_pins_loads_legacy_settings_persists_limits_and_omits_default() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            pin_thumbnail_size: 240,
            ..Settings::default()
        };
        let legacy_json = serde_json::to_value(&legacy).unwrap();
        assert!(legacy_json.get("recoverableClosedPins").is_none());
        fs::write(&path, serde_json::to_vec(&legacy_json).unwrap()).unwrap();
        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert_eq!(settings.recoverable_closed_pins, 1);

        for count in [0, MAX_RECOVERABLE_CLOSED_PINS] {
            settings.recoverable_closed_pins = count;
            store.save(&settings).unwrap();
            let saved: serde_json::Value =
                serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
            assert_eq!(saved["recoverableClosedPins"], count);
            assert_eq!(
                SettingsStore::load_existing(path.clone()).unwrap().1,
                settings
            );
        }

        settings.recoverable_closed_pins = DEFAULT_RECOVERABLE_CLOSED_PINS;
        store.save(&settings).unwrap();
        let saved: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(saved, legacy_json);
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn invalid_recoverable_closed_pins_never_rewrites_settings() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let mut settings = Settings {
            recoverable_closed_pins: 0,
            ..Settings::default()
        };
        let (mut store, _) = SettingsStore::load(path.clone()).unwrap();
        store.save(&settings).unwrap();
        let saved = fs::read(&path).unwrap();

        settings.recoverable_closed_pins = MAX_RECOVERABLE_CLOSED_PINS + 1;
        assert!(store.save(&settings).is_err());
        assert_eq!(fs::read(&path).unwrap(), saved);

        let mut fixture: serde_json::Value = serde_json::from_slice(&saved).unwrap();
        for invalid in [
            serde_json::json!(MAX_RECOVERABLE_CLOSED_PINS + 1),
            serde_json::json!(-1),
            serde_json::json!(1.5),
            serde_json::json!(256),
            serde_json::json!("1"),
            serde_json::Value::Null,
        ] {
            fixture["recoverableClosedPins"] = invalid;
            let bytes = serde_json::to_vec(&fixture).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(SettingsStore::load_existing(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    #[test]
    fn paste_file_paths_as_text_loads_legacy_default_persists_opt_out_and_omits_reset() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let legacy = Settings {
            shortcut: "F1".into(),
            ..Settings::default()
        };
        let json = serde_json::to_value(&legacy).unwrap();
        assert!(json.get("pasteFilePathsAsText").is_none());
        fs::write(&path, serde_json::to_vec(&json).unwrap()).unwrap();

        let (mut store, mut settings) = SettingsStore::load_existing(path.clone()).unwrap();
        assert!(settings.paste_file_paths_as_text);
        settings.paste_file_paths_as_text = false;
        store.save(&settings).unwrap();
        let saved: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(saved["pasteFilePathsAsText"], false);
        assert_eq!(
            SettingsStore::load_existing(path.clone()).unwrap().1,
            settings
        );

        settings.paste_file_paths_as_text = true;
        store.save(&settings).unwrap();
        let saved: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(saved.get("pasteFilePathsAsText").is_none());
        assert_eq!(SettingsStore::load_existing(path).unwrap().1, legacy);
    }

    #[test]
    fn invalid_pin_thumbnail_size_does_not_change_saved_settings() {
        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("settings.json");
        let mut settings = Settings {
            pin_thumbnail_size: 240,
            ..Settings::default()
        };
        let (mut store, _) = SettingsStore::load(path.clone()).unwrap();
        store.save(&settings).unwrap();
        let saved = fs::read(&path).unwrap();

        for invalid in [MIN_PIN_THUMBNAIL_SIZE - 1, MAX_PIN_THUMBNAIL_SIZE + 1] {
            settings.pin_thumbnail_size = invalid;
            assert!(store.save(&settings).is_err());
            assert_eq!(fs::read(&path).unwrap(), saved);
        }

        let mut fixture = serde_json::to_value(&settings).unwrap();
        for invalid in [
            serde_json::json!(MIN_PIN_THUMBNAIL_SIZE - 1),
            serde_json::json!(MAX_PIN_THUMBNAIL_SIZE + 1),
            serde_json::json!(-1),
            serde_json::json!(32.5),
            serde_json::json!("160"),
            serde_json::json!(65536),
            serde_json::Value::Null,
        ] {
            fixture["pinThumbnailSize"] = invalid;
            let bytes = serde_json::to_vec(&fixture).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(SettingsStore::load_existing(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    #[test]
    fn invalid_pin_background_values_are_rejected_without_rewriting_the_config() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let mut invalid = serde_json::to_value(Settings::default()).unwrap();
        for value in [
            "checkerboardDark".into(),
            "white".into(),
            serde_json::Value::Null,
        ] {
            invalid["pinBackground"] = value;
            let bytes = serde_json::to_vec(&invalid).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(SettingsStore::load_existing(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    #[test]
    fn defaults_keep_remote_ocr_off_and_require_opt_in() {
        let mut settings = Settings::default();
        assert_eq!(settings.ocr_engine, OcrEngineKind::Native);
        assert!(!settings.remote_ocr_enabled);
        assert!(settings.validate().is_ok());
        settings.ocr_engine = OcrEngineKind::Remote;
        assert!(settings.validate().is_err());
        settings.remote_ocr_enabled = true;
        assert!(settings.validate().is_ok());
    }

    #[test]
    fn saves_defaults_and_preserves_concurrent_or_invalid_files() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let (mut store, mut settings) = SettingsStore::load(path.clone()).unwrap();
        assert_eq!(settings.shortcut, "CommandOrControl+Shift+Digit9");
        store.save(&settings).unwrap();
        settings.default_format = OutputFormat::Jpeg;
        settings.always_on_top = true;
        store.save(&settings).unwrap();
        assert_eq!(SettingsStore::load(path.clone()).unwrap().1, settings);
        settings.default_format = OutputFormat::Webp;
        store.save(&settings).unwrap();
        assert_eq!(SettingsStore::load(path.clone()).unwrap().1, settings);
        assert!(fs::read_to_string(&path)
            .unwrap()
            .contains("\"defaultFormat\": \"webp\""));
        fs::write(&path, b"corrupt").unwrap();
        assert!(store.save(&Settings::default()).is_err());
        assert!(SettingsStore::load(path.clone()).is_err());
        assert_eq!(fs::read(&path).unwrap(), b"corrupt");
        fs::write(&path, br#"{"version":2,"future":true}"#).unwrap();
        assert!(SettingsStore::load(path.clone()).is_err());
        assert_eq!(fs::read(&path).unwrap(), br#"{"version":2,"future":true}"#);
    }

    #[test]
    fn write_failure_preserves_existing_settings() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("settings.json");
        let (mut store, settings) = SettingsStore::load(path.clone()).unwrap();
        store.save(&settings).unwrap();
        let original = fs::read(&path).unwrap();
        let mut permissions = fs::metadata(&path).unwrap().permissions();
        permissions.set_readonly(true);
        fs::set_permissions(&path, permissions).unwrap();
        let mut changed = settings;
        changed.always_on_top = true;
        assert!(store.save(&changed).is_err());
        assert_eq!(fs::read(&path).unwrap(), original);
        #[cfg(windows)]
        #[allow(clippy::permissions_set_readonly_false)] // Windows has no Unix mode bits.
        {
            let mut permissions = fs::metadata(&path).unwrap().permissions();
            permissions.set_readonly(false);
            fs::set_permissions(&path, permissions).unwrap();
        }
    }
}
