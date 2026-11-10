use std::{
    fs::{self, File},
    io::{ErrorKind, Read, Write},
    path::{Path, PathBuf},
};

use serde::{Deserialize, Serialize};

use crate::{
    ocr::OcrEngineKind,
    output::{save_using, OutputFormat},
};

const VERSION: u32 = 1;
const MAX_CONFIG_BYTES: u64 = 64 * 1024;
pub const DEFAULT_RECENT_LIMIT: u16 = 10;

fn enabled() -> bool {
    true
}

fn pin_shortcut() -> String {
    "CommandOrControl+Shift+Digit0".into()
}

fn recent_limit() -> u16 {
    DEFAULT_RECENT_LIMIT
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
    pub always_on_top: bool,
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
            always_on_top: false,
            recent_limit: DEFAULT_RECENT_LIMIT,
            recent_directory: None,
            ocr_engine: OcrEngineKind::Native,
            remote_ocr_enabled: false,
        }
    }
}

impl Settings {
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
        if !(1..=100).contains(&self.recent_limit) {
            return Err("Recent image limit must be between 1 and 100");
        }
        if self.recent_directory.as_ref().is_some_and(|path| {
            !path.is_absolute() || path.to_str().is_none_or(|value| value.contains('\0'))
        }) {
            return Err("Invalid recent image directory");
        }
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
pub struct SettingsStore {
    path: PathBuf,
    original: Option<Vec<u8>>,
}

impl SettingsStore {
    pub fn path(&self) -> &Path {
        &self.path
    }

    pub fn load(path: PathBuf) -> Result<(Self, Settings), String> {
        let original = read_file(&path)?;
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
        Ok((Self { path, original }, settings))
    }

    /// A warning means the requested data was saved but temporary cleanup reported an error.
    pub fn save(&mut self, settings: &Settings) -> Result<Option<String>, String> {
        settings.validate().map_err(str::to_owned)?;
        let mut bytes = serde_json::to_vec_pretty(settings).map_err(|error| error.to_string())?;
        bytes.push(b'\n');
        let parent = self
            .path
            .parent()
            .filter(|path| !path.as_os_str().is_empty())
            .unwrap_or(Path::new("."));
        fs::create_dir_all(parent).map_err(|error| error.to_string())?;
        let result = save_using(&self.path, true, |file| {
            if read_file(&self.path)? != self.original {
                return Err("Settings changed on disk; reload them before saving".into());
            }
            file.write_all(&bytes).map_err(|error| error.to_string())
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
}

#[cfg(test)]
mod tests {
    use super::*;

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
        {
            let mut permissions = fs::metadata(&path).unwrap().permissions();
            permissions.set_readonly(false);
            fs::set_permissions(&path, permissions).unwrap();
        }
    }
}
