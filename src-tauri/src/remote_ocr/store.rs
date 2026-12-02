use std::{
    fs::File,
    hash::{BuildHasher, RandomState},
    path::Path,
    sync::{Mutex, MutexGuard, OnceLock},
};

use pinora_core::{config::SettingsFile, recent::open_lock};

use serde::{de::DeserializeOwned, Deserialize, Serialize};

use super::{client, OcrChoice, OcrSettings, ProfileInput, RemoteOcrChange, RemoteProfile};

const STORE_ERROR: &str = "无法访问系统凭据存储，请检查 Windows 凭据管理器或 macOS 钥匙串。";
const MISSING_PROFILE: &str = "找不到该远程 OCR 配置，请在「远程服务 → 远程 OCR」中检查。";
const INVALID_PROFILE: &str = "远程 OCR 配置无法读取，请移除该配置后重新添加。";
const RECOVERY_REQUIRED: &str = "远程 OCR 配置列表需要恢复。";
const UNINDEXED_CREDENTIALS: &str = "远程 OCR 配置列表需要恢复：发现未登记的系统凭据。";
const MAX_PROFILES: usize = 32;
const INDEX_LOCK: &str = ".pinora-ocr-profiles.lock";
static SETTINGS: Mutex<()> = Mutex::new(());

#[derive(Deserialize, PartialEq, Eq, Serialize)]
pub(super) struct Config {
    pub(super) settings: Settings,
    pub(super) api_key: String,
    #[serde(default)]
    revision: u64,
    #[serde(default)]
    translation_revision: u64,
}

fn profile_version(config: &Config) -> String {
    // The token is opaque outside this run and does not persist the API key.
    static VERSION_HASHER: OnceLock<RandomState> = OnceLock::new();
    let hasher = VERSION_HASHER.get_or_init(RandomState::new);
    format!(
        "{:016x}",
        hasher.hash_one((
            config.revision,
            config.translation_revision,
            config.api_key.as_str(),
        ))
    )
}

#[derive(Deserialize, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub(super) struct Settings {
    #[serde(default)]
    name: String,
    pub(super) base_url: String,
    pub(super) model: String,
    #[serde(default)]
    translation_enabled: bool,
}

#[derive(Clone, Copy)]
pub(super) enum Purpose {
    Ocr,
    Translation,
}

impl Purpose {
    fn enabled(self, config: &Config) -> bool {
        match self {
            Self::Ocr => true,
            Self::Translation => config.settings.translation_enabled,
        }
    }

    fn changed_message(self) -> &'static str {
        match self {
            Self::Ocr => "远程 OCR 配置已更改，请重新选择。",
            Self::Translation => "远程翻译配置已更改，请重新选择。",
        }
    }
}

#[derive(Clone, Deserialize, Serialize)]
struct Index {
    ids: Vec<u32>,
    default: Option<DefaultProfile>,
    #[serde(default)]
    translation_default: Option<DefaultProfile>,
}

#[derive(Clone, Deserialize, Serialize)]
struct DefaultProfile {
    id: u32,
    revision: u64,
    #[serde(default)]
    translation_revision: u64,
    base_url: String,
    model: String,
}

impl DefaultProfile {
    fn from_config(id: u32, config: &Config) -> Self {
        Self {
            id,
            revision: config.revision,
            translation_revision: config.translation_revision,
            base_url: config.settings.base_url.clone(),
            model: config.settings.model.clone(),
        }
    }
}

impl Default for Index {
    fn default() -> Self {
        // The previous versions stored their single remote profile in the "remote" entry.
        Self {
            ids: vec![0],
            default: None,
            translation_default: None,
        }
    }
}

impl Index {
    fn get(&self, id: u32) -> Result<Option<Config>, String> {
        if !self.ids.contains(&id) {
            return Ok(None);
        }
        read(&profile_entry(id)?, INVALID_PROFILE)
    }

    fn default_for(&self, purpose: Purpose) -> &Option<DefaultProfile> {
        match purpose {
            Purpose::Ocr => &self.default,
            Purpose::Translation => &self.translation_default,
        }
    }

    fn selected(&self, id: u32, config: &Config, purpose: Purpose) -> bool {
        self.default_for(purpose).as_ref().is_some_and(|approved| {
            approved.id == id
                && approved.revision == config.revision
                && approved.base_url == config.settings.base_url
                && approved.model == config.settings.model
                && purpose.enabled(config)
                && (matches!(purpose, Purpose::Ocr)
                    || approved.translation_revision == config.translation_revision)
        })
    }

    fn matches_choice(
        &self,
        choice: &OcrChoice,
        config: &Config,
        purpose: Purpose,
        use_default: bool,
    ) -> bool {
        let OcrChoice::Remote {
            id,
            base_url,
            model,
            version,
        } = choice
        else {
            return false;
        };
        config.settings.base_url == *base_url
            && config.settings.model == *model
            && profile_version(config) == *version
            && purpose.enabled(config)
            && (!use_default || self.selected(*id, config, purpose))
    }

    fn clear_mismatched_defaults(&mut self, id: u32, config: &Config) -> bool {
        let ocr_mismatch = self.default.as_ref().is_some_and(|item| item.id == id)
            && !self.selected(id, config, Purpose::Ocr);
        let translation_mismatch = self
            .translation_default
            .as_ref()
            .is_some_and(|item| item.id == id)
            && !self.selected(id, config, Purpose::Translation);
        if ocr_mismatch {
            self.default = None;
        }
        if translation_mismatch {
            self.translation_default = None;
        }
        ocr_mismatch || translation_mismatch
    }

    fn clear_missing_defaults(&mut self) {
        for default in [&mut self.default, &mut self.translation_default] {
            if default
                .as_ref()
                .is_some_and(|item| !self.ids.contains(&item.id))
            {
                *default = None;
            }
        }
    }

    fn public(&self) -> OcrSettings {
        let mut result = OcrSettings {
            default_id: None,
            translation_default_id: None,
            profiles: Vec::new(),
        };
        for &id in &self.ids {
            let saved_default = self
                .default
                .as_ref()
                .is_some_and(|default| default.id == id);
            let saved_translation_default = self
                .translation_default
                .as_ref()
                .is_some_and(|default| default.id == id);
            let config = match self.get(id) {
                Ok(Some(config)) => config,
                Ok(None) if !saved_default && !saved_translation_default => continue,
                Ok(None) | Err(_) => {
                    if saved_default {
                        result.default_id = Some(id);
                    }
                    if saved_translation_default {
                        result.translation_default_id = Some(id);
                    }
                    result.profiles.push(RemoteProfile {
                        id,
                        name: format!("无法读取的配置 ({id})"),
                        base_url: String::new(),
                        model: String::new(),
                        version: None,
                        unreadable: true,
                        translation_enabled: false,
                    });
                    continue;
                }
            };
            if self.selected(id, &config, Purpose::Ocr) {
                result.default_id = Some(id);
            }
            if self.selected(id, &config, Purpose::Translation) {
                result.translation_default_id = Some(id);
            }
            let version = profile_version(&config);
            let Settings {
                name,
                base_url,
                model,
                translation_enabled,
            } = config.settings;
            result.profiles.push(RemoteProfile {
                id,
                name: if name.is_empty() { model.clone() } else { name },
                base_url,
                model,
                version: Some(version),
                unreadable: false,
                translation_enabled,
            });
        }
        result
    }
}

fn credential(account: &str) -> Result<keyring::Entry, String> {
    keyring::Entry::new("com.knowsky404.pinora.ocr", account).map_err(|_| STORE_ERROR.to_owned())
}

fn profile_entry(id: u32) -> Result<keyring::Entry, String> {
    if id == 0 {
        credential("remote")
    } else {
        credential(&format!("remote-profile-{id}"))
    }
}

fn read<T: DeserializeOwned>(entry: &keyring::Entry, invalid: &str) -> Result<Option<T>, String> {
    match entry.get_secret() {
        Ok(bytes) => serde_json::from_slice(&bytes)
            .map(Some)
            .map_err(|_| invalid.into()),
        Err(keyring::Error::NoEntry) => Ok(None),
        Err(_) => Err(STORE_ERROR.into()),
    }
}

fn write(entry: &keyring::Entry, value: &impl Serialize) -> Result<(), String> {
    let bytes = serde_json::to_vec(value).map_err(|_| STORE_ERROR)?;
    entry.set_secret(&bytes).map_err(|_| STORE_ERROR.into())
}

fn credential_exists(entry: &keyring::Entry) -> Result<bool, String> {
    match entry.get_secret() {
        Ok(_) => Ok(true),
        Err(keyring::Error::NoEntry) => Ok(false),
        Err(_) => Err(STORE_ERROR.into()),
    }
}

fn remove(entry: &keyring::Entry) -> Result<(), String> {
    match entry.delete_credential() {
        Ok(()) | Err(keyring::Error::NoEntry) => Ok(()),
        Err(_) => Err(STORE_ERROR.into()),
    }
}

fn open_index(path: &Path) -> Result<SettingsFile, String> {
    SettingsFile::open(path.to_path_buf())
        .map_err(|error| format!("无法打开 OCR 配置文件 ocr-profiles.json：{error}"))
}

fn decode_index(file: &SettingsFile) -> Result<Index, String> {
    let index = file.decode::<Index>().map_err(|_| RECOVERY_REQUIRED)?;
    if index.ids.len() > MAX_PROFILES + 1 || index.ids.iter().any(|id| *id > MAX_PROFILES as u32) {
        return Err(RECOVERY_REQUIRED.into());
    }
    Ok(index)
}

fn load_index(path: &Path) -> Result<Index, String> {
    decode_index(&open_index(path)?)
}

fn build_config(previous: Option<&Config>, profile: ProfileInput) -> Result<Config, String> {
    let ProfileInput {
        name,
        base_url,
        model,
        api_key,
        translation_enabled,
        ..
    } = profile;
    let name = name.trim();
    if name.is_empty() || name.len() > 80 || name.chars().any(char::is_control) {
        return Err("请输入有效的配置名称（最多 80 字节）。".into());
    }
    let base = client::base_url(&base_url)?;
    let base_url = base.as_str().trim_end_matches('/').to_owned();
    let model = model.trim();
    if model.is_empty()
        || model.len() > 128
        || model
            .chars()
            .any(|ch| ch.is_whitespace() || ch.is_control())
    {
        return Err("请输入有效的视觉模型名称。".into());
    }
    let api_key = match api_key {
        Some(key) => key.trim().to_owned(),
        None => previous
            .filter(|current| current.settings.base_url == base_url)
            .ok_or("首次配置或更改服务地址时，请填写 API 密钥。")?
            .api_key
            .clone(),
    };
    if api_key.is_empty()
        || api_key.len() > 512
        || !api_key.bytes().all(|byte| byte.is_ascii_graphic())
    {
        return Err("请输入有效的 API 密钥。".into());
    }
    let revision = match previous {
        Some(config)
            if config.settings.base_url != base_url
                || config.settings.model != model
                || config.api_key != api_key =>
        {
            config.revision.checked_add(1).ok_or(INVALID_PROFILE)?
        }
        Some(config) => config.revision,
        None => 0,
    };
    let translation_enabled = translation_enabled
        .unwrap_or_else(|| previous.is_some_and(|config| config.settings.translation_enabled));
    let translation_revision = match previous {
        Some(config) if config.settings.translation_enabled != translation_enabled => config
            .translation_revision
            .checked_add(1)
            .ok_or(INVALID_PROFILE)?,
        Some(config) => config.translation_revision,
        None => 0,
    };
    Ok(Config {
        settings: Settings {
            name: name.into(),
            base_url,
            model: model.into(),
            translation_enabled,
        },
        api_key,
        revision,
        translation_revision,
    })
}

fn lock_credentials(path: &Path) -> Result<File, String> {
    let parent = path.parent().ok_or("远程 OCR 设置目录不可用。")?;
    std::fs::create_dir_all(parent).map_err(|error| error.to_string())?;
    open_lock(&parent.join(".pinora-ocr-credentials.lock"))
}

pub(super) fn settings(
    path: &Path,
    change: Option<RemoteOcrChange>,
) -> Result<OcrSettings, String> {
    let _guard = SETTINGS.lock().map_err(|_| STORE_ERROR)?;
    let transaction = if change.is_some() {
        Some(lock_credentials(path)?)
    } else {
        None
    };
    let mut file = open_index(path)?;
    if matches!(change, Some(RemoteOcrChange::Recover)) {
        let mut index = Index {
            ids: Vec::new(),
            default: None,
            translation_default: None,
        };
        for id in 0..=MAX_PROFILES as u32 {
            if credential_exists(&profile_entry(id)?)? {
                index.ids.push(id);
            }
        }
        file.save(&index, INDEX_LOCK)?;
        drop(transaction);
        return Ok(index.public());
    }
    let mut index = decode_index(&file)?;
    if change.is_none() || !file.existed() && matches!(change, Some(RemoteOcrChange::Save { .. })) {
        for id in 0..=MAX_PROFILES as u32 {
            // A best-effort listing must leave the option to disable an existing remote default.
            // Allocation and recovery still require definitive answers from the credential store.
            if !index.ids.contains(&id)
                && matches!(
                    profile_entry(id).and_then(|entry| credential_exists(&entry)),
                    Ok(true)
                )
            {
                return Err(UNINDEXED_CREDENTIALS.into());
            }
        }
    }
    match change {
        None => {}
        Some(RemoteOcrChange::Save { profile }) => {
            let id = profile.id;
            if let Some(id) = id {
                let previous = index.get(id)?.ok_or(MISSING_PROFILE)?;
                let config = build_config(Some(&previous), profile)?;
                let entry = profile_entry(id)?;
                if index.clear_mismatched_defaults(id, &previous) {
                    // A legacy edit can reset the revision and make a later write reuse an old one.
                    file.save(&index, INDEX_LOCK)?;
                }
                write(&entry, &config)?;
                if index.clear_mismatched_defaults(id, &config) {
                    if let Err(error) = file.save(&index, INDEX_LOCK) {
                        write(&entry, &previous)?;
                        return Err(error);
                    }
                }
            } else {
                let config = build_config(None, profile)?;
                if index.ids.len() >= MAX_PROFILES {
                    let mut present = Vec::new();
                    for &id in &index.ids {
                        if profile_entry(id)?.get_secret().map_or_else(
                            |error| !matches!(error, keyring::Error::NoEntry),
                            |_| true,
                        ) {
                            present.push(id);
                        }
                    }
                    index.ids = present;
                    index.clear_missing_defaults();
                }
                if index.ids.len() >= MAX_PROFILES {
                    return Err("最多可保存 32 个远程 OCR 配置。".into());
                }
                let id = (1..=MAX_PROFILES as u32)
                    .find(|id| !index.ids.contains(id))
                    .ok_or(INVALID_PROFILE)?;
                index.ids.push(id);
                let entry = profile_entry(id)?;
                if credential_exists(&entry)? {
                    return Err(UNINDEXED_CREDENTIALS.into());
                }
                write(&entry, &config)?;
                if let Err(error) = file.save(&index, INDEX_LOCK) {
                    let _ = remove(&entry);
                    return Err(error);
                }
            }
        }
        Some(RemoteOcrChange::Remove { id }) => {
            if !index.ids.contains(&id) {
                return Err(MISSING_PROFILE.into());
            }
            let entry = profile_entry(id)?;
            let previous = index.clone();
            index.ids.retain(|stored| *stored != id);
            index.clear_missing_defaults();
            file.save(&index, INDEX_LOCK)?;
            if let Err(error) = remove(&entry) {
                file.save(&previous, INDEX_LOCK)?;
                return Err(error);
            }
        }
        Some(RemoteOcrChange::SetDefault {
            id,
            base_url,
            model,
            version,
        }) => {
            index.default = approved_default(
                &index,
                id,
                base_url.as_deref(),
                model.as_deref(),
                version.as_deref(),
                Purpose::Ocr,
            )?;
            file.save(&index, INDEX_LOCK)?;
        }
        Some(RemoteOcrChange::SetTranslationDefault {
            id,
            base_url,
            model,
            version,
        }) => {
            index.translation_default = approved_default(
                &index,
                id,
                base_url.as_deref(),
                model.as_deref(),
                version.as_deref(),
                Purpose::Translation,
            )?;
            file.save(&index, INDEX_LOCK)?;
        }
        Some(RemoteOcrChange::Recover) => unreachable!("recovery handled before parsing"),
        Some(RemoteOcrChange::Test { .. }) => unreachable!("test handled by the caller"),
    }
    drop(transaction);
    Ok(index.public())
}

fn approved_default(
    index: &Index,
    id: Option<u32>,
    base_url: Option<&str>,
    model: Option<&str>,
    version: Option<&str>,
    purpose: Purpose,
) -> Result<Option<DefaultProfile>, String> {
    let Some(id) = id else {
        return Ok(None);
    };
    let mut config = index.get(id)?.ok_or(MISSING_PROFILE)?;
    if base_url != Some(config.settings.base_url.as_str())
        || model != Some(config.settings.model.as_str())
        || version != Some(profile_version(&config).as_str())
        || !purpose.enabled(&config)
    {
        return Err(purpose.changed_message().into());
    }
    if id == 0 && config.revision == 0 {
        // A previous release would replace this entry without a revision.
        config.revision = 1;
        write(&profile_entry(id)?, &config)?;
    }
    Ok(Some(DefaultProfile::from_config(id, &config)))
}

pub(super) fn test_config(path: &Path, profile: ProfileInput) -> Result<Config, String> {
    let _guard = SETTINGS.lock().map_err(|_| STORE_ERROR)?;
    let index = load_index(path)?;
    let previous = match profile.id {
        Some(id) => Some(index.get(id)?.ok_or(MISSING_PROFILE)?),
        None => None,
    };
    build_config(previous.as_ref(), profile)
}

fn resolve_locked(
    path: &Path,
    choice: &OcrChoice,
    purpose: Purpose,
    use_default: bool,
) -> Result<Config, String> {
    let OcrChoice::Remote { id, .. } = choice else {
        return Err(purpose.changed_message().into());
    };
    let index = load_index(path)?;
    let config = index.get(*id)?.ok_or(MISSING_PROFILE)?;
    if !index.matches_choice(choice, &config, purpose, use_default) {
        return Err(purpose.changed_message().into());
    }
    Ok(config)
}

pub(super) fn resolve(
    path: &Path,
    choice: &OcrChoice,
    purpose: Purpose,
    use_default: bool,
) -> Result<Config, String> {
    let _guard = SETTINGS.lock().map_err(|_| STORE_ERROR)?;
    resolve_locked(path, choice, purpose, use_default)
}

pub(super) struct DispatchGuard {
    _settings: MutexGuard<'static, ()>,
    _credentials: File,
}

pub(super) fn authorize_dispatch(
    path: &Path,
    choice: &OcrChoice,
    expected: &Config,
    purpose: Purpose,
    use_default: bool,
) -> Result<DispatchGuard, String> {
    let guard = DispatchGuard {
        _settings: SETTINGS.lock().map_err(|_| STORE_ERROR)?,
        _credentials: lock_credentials(path)?,
    };
    let current = resolve_locked(path, choice, purpose, use_default)?;
    if current != *expected {
        return Err(purpose.changed_message().into());
    }
    Ok(guard)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn changing_the_key_revises_the_approved_profile() {
        let previous: Config = serde_json::from_str(
            r#"{"settings":{"baseUrl":"https://example.test/v1","model":"vision"},"api_key":"original","revision":7}"#,
        ).unwrap();
        let draft = |api_key: Option<&str>| ProfileInput {
            id: Some(0),
            name: "Provider".into(),
            base_url: previous.settings.base_url.clone(),
            model: previous.settings.model.clone(),
            api_key: api_key.map(str::to_owned),
            translation_enabled: None,
        };
        for key in [None, Some("original")] {
            assert_eq!(
                build_config(Some(&previous), draft(key)).unwrap().revision,
                7
            );
        }
        let mut updated = build_config(Some(&previous), draft(Some("updated"))).unwrap();
        assert_eq!(updated.revision, 8);
        updated.revision = previous.revision;
        assert_ne!(profile_version(&updated), profile_version(&previous));
    }

    #[test]
    fn legacy_profile_is_local_until_explicit_opt_in_and_revision_must_match() {
        let mut index = Index::default();
        let mut config: Config = serde_json::from_str(
            r#"{"settings":{"baseUrl":"https://example.test/v1","model":"vision"},"api_key":"fixture"}"#,
        ).unwrap();
        assert!(index.ids.contains(&0));
        assert_eq!(config.revision, 0);
        assert_eq!(config.settings.name, "");
        assert!(!index.selected(0, &config, Purpose::Ocr));
        index.default = Some(DefaultProfile::from_config(0, &config));
        assert!(index.selected(0, &config, Purpose::Ocr));
        assert!(!index.selected(0, &config, Purpose::Translation));
        assert!(!config.settings.translation_enabled);
        assert!(!index.selected(1, &config, Purpose::Ocr));
        config.revision += 1;
        assert!(!index.selected(0, &config, Purpose::Ocr));

        // An older release may rewrite slot zero without a revision on downgrade.
        config.revision = 0;
        config.settings.model = "other-model".into();
        assert!(!index.selected(0, &config, Purpose::Ocr));
        config.settings.model = "vision".into();
        config.settings.base_url = "https://other.example.test/v1".into();
        assert!(!index.selected(0, &config, Purpose::Ocr));
    }

    #[test]
    fn translation_opt_in_and_default_are_separate_and_revocation_is_sticky() {
        let mut index: Index = serde_json::from_str(r#"{"ids":[0],"default":null}"#).unwrap();
        assert!(index.translation_default.is_none());
        let config: Config = serde_json::from_str(
            r#"{"settings":{"baseUrl":"https://example.test/v1","model":"vision"},"api_key":"fixture","revision":1}"#,
        ).unwrap();
        index.default = Some(DefaultProfile::from_config(0, &config));
        let edit = |enabled| ProfileInput {
            id: Some(0),
            name: "Provider".into(),
            base_url: config.settings.base_url.clone(),
            model: config.settings.model.clone(),
            api_key: None,
            translation_enabled: Some(enabled),
        };
        let enabled = build_config(Some(&config), edit(true)).unwrap();
        assert!(index.selected(0, &enabled, Purpose::Ocr));
        assert!(!index.selected(0, &enabled, Purpose::Translation));
        index.translation_default = Some(DefaultProfile::from_config(0, &enabled));
        assert!(index.selected(0, &enabled, Purpose::Translation));

        let disabled = build_config(Some(&enabled), edit(false)).unwrap();
        let reenabled = build_config(Some(&disabled), edit(true)).unwrap();
        assert!(!index.selected(0, &disabled, Purpose::Translation));
        assert!(!index.selected(0, &reenabled, Purpose::Translation));
        assert_ne!(profile_version(&enabled), profile_version(&reenabled));
        assert!(index.clear_mismatched_defaults(0, &disabled));
        assert!(index.translation_default.is_none());
        assert!(index.selected(0, &reenabled, Purpose::Ocr));

        index.translation_default = Some(DefaultProfile::from_config(0, &reenabled));
        let key_change = ProfileInput {
            api_key: Some("replacement".into()),
            ..edit(true)
        };
        let changed = build_config(Some(&reenabled), key_change).unwrap();
        assert!(index.clear_mismatched_defaults(0, &changed));
        assert!(index.default.is_none());
        assert!(index.translation_default.is_none());
    }

    #[test]
    fn automatic_dispatch_requires_the_exact_active_default_for_each_purpose() {
        let mut index = Index::default();
        let mut config: Config = serde_json::from_str(
            r#"{"settings":{"baseUrl":"https://example.test/v1","model":"vision","translationEnabled":true},"api_key":"fixture","revision":1}"#,
        ).unwrap();
        let choice = OcrChoice::Remote {
            id: 0,
            base_url: config.settings.base_url.clone(),
            model: config.settings.model.clone(),
            version: profile_version(&config),
        };
        assert!(index.matches_choice(&choice, &config, Purpose::Ocr, false));
        assert!(!index.matches_choice(&choice, &config, Purpose::Ocr, true));
        index.default = Some(DefaultProfile::from_config(0, &config));
        assert!(index.matches_choice(&choice, &config, Purpose::Ocr, true));
        assert!(!index.matches_choice(&choice, &config, Purpose::Translation, true));
        index.translation_default = Some(DefaultProfile::from_config(0, &config));
        assert!(index.matches_choice(&choice, &config, Purpose::Translation, true));

        index.default = Some(DefaultProfile::from_config(1, &config));
        assert!(!index.matches_choice(&choice, &config, Purpose::Ocr, true));
        assert!(index.matches_choice(&choice, &config, Purpose::Translation, true));
        config.revision += 1;
        index.translation_default = Some(DefaultProfile::from_config(0, &config));
        assert!(!index.matches_choice(&choice, &config, Purpose::Translation, true));
    }
}
