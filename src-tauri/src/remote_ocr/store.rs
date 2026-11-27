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
}

fn profile_version(config: &Config) -> String {
    // The token is opaque outside this run and does not persist the API key.
    static VERSION_HASHER: OnceLock<RandomState> = OnceLock::new();
    let hasher = VERSION_HASHER.get_or_init(RandomState::new);
    format!(
        "{:016x}",
        hasher.hash_one((config.revision, config.api_key.as_str()))
    )
}

#[derive(Deserialize, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub(super) struct Settings {
    #[serde(default)]
    name: String,
    pub(super) base_url: String,
    pub(super) model: String,
}

#[derive(Clone, Deserialize, Serialize)]
struct Index {
    ids: Vec<u32>,
    default: Option<DefaultProfile>,
}

#[derive(Clone, Deserialize, Serialize)]
struct DefaultProfile {
    id: u32,
    revision: u64,
    base_url: String,
    model: String,
}

impl DefaultProfile {
    fn from_config(id: u32, config: &Config) -> Self {
        Self {
            id,
            revision: config.revision,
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

    fn selected(&self, id: u32, config: &Config) -> bool {
        self.default.as_ref().is_some_and(|approved| {
            approved.id == id
                && approved.revision == config.revision
                && approved.base_url == config.settings.base_url
                && approved.model == config.settings.model
        })
    }

    fn public(&self) -> OcrSettings {
        let mut result = OcrSettings {
            default_id: None,
            profiles: Vec::new(),
        };
        for &id in &self.ids {
            let saved_default = self
                .default
                .as_ref()
                .is_some_and(|default| default.id == id);
            let config = match self.get(id) {
                Ok(Some(config)) => config,
                Ok(None) if !saved_default => continue,
                Ok(None) | Err(_) => {
                    if saved_default {
                        result.default_id = Some(id);
                    }
                    result.profiles.push(RemoteProfile {
                        id,
                        name: format!("无法读取的配置 ({id})"),
                        base_url: String::new(),
                        model: String::new(),
                        version: None,
                        unreadable: true,
                    });
                    continue;
                }
            };
            if self.selected(id, &config) {
                result.default_id = Some(id);
            }
            let version = profile_version(&config);
            let Settings {
                name,
                base_url,
                model,
            } = config.settings;
            result.profiles.push(RemoteProfile {
                id,
                name: if name.is_empty() { model.clone() } else { name },
                base_url,
                model,
                version: Some(version),
                unreadable: false,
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
    Ok(Config {
        settings: Settings {
            name: name.into(),
            base_url,
            model: model.into(),
        },
        api_key,
        revision,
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
                let editing_default = index
                    .default
                    .as_ref()
                    .is_some_and(|approved| approved.id == id);
                if editing_default && !index.selected(id, &previous) {
                    // A legacy edit can reset the revision and make a later write reuse an old one.
                    index.default = None;
                    file.save(&index, INDEX_LOCK)?;
                }
                write(&entry, &config)?;
                if editing_default && index.default.is_some() && !index.selected(id, &config) {
                    index.default = None;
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
                    if index
                        .default
                        .as_ref()
                        .is_some_and(|default| !index.ids.contains(&default.id))
                    {
                        index.default = None;
                    }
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
            if index
                .default
                .as_ref()
                .is_some_and(|default| default.id == id)
            {
                index.default = None;
            }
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
            index.default = match id {
                Some(id) => {
                    let mut config = index.get(id)?.ok_or(MISSING_PROFILE)?;
                    if base_url.as_deref() != Some(config.settings.base_url.as_str())
                        || model.as_deref() != Some(config.settings.model.as_str())
                        || version.as_deref() != Some(profile_version(&config).as_str())
                    {
                        return Err("远程 OCR 配置已更改，请重新打开设置并确认服务。".into());
                    }
                    if id == 0 && config.revision == 0 {
                        // A previous release would replace this entry without a revision.
                        config.revision = 1;
                        write(&profile_entry(id)?, &config)?;
                    }
                    Some(DefaultProfile::from_config(id, &config))
                }
                None => None,
            };
            file.save(&index, INDEX_LOCK)?;
        }
        Some(RemoteOcrChange::Recover) => unreachable!("recovery handled before parsing"),
        Some(RemoteOcrChange::Test { .. }) => unreachable!("test handled by the caller"),
    }
    drop(transaction);
    Ok(index.public())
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
    choice: Option<&OcrChoice>,
) -> Result<Option<(u32, Config)>, String> {
    let index = load_index(path)?;
    match choice {
        Some(OcrChoice::Local) => Ok(None),
        Some(OcrChoice::Remote {
            id,
            base_url,
            model,
            version,
        }) => {
            let config = index.get(*id)?.ok_or(MISSING_PROFILE)?;
            if config.settings.base_url != *base_url
                || config.settings.model != *model
                || profile_version(&config) != *version
            {
                return Err("远程 OCR 配置已更改，请重新选择。".into());
            }
            Ok(Some((*id, config)))
        }
        None => {
            let Some(approved) = index.default.as_ref() else {
                return Ok(None);
            };
            let config = index.get(approved.id)?;
            Ok(config
                .filter(|config| index.selected(approved.id, config))
                .map(|config| (approved.id, config)))
        }
    }
}

fn resolve_default(path: &Path) -> Option<(u32, Config)> {
    // A local default must not wait for OS credentials or a profile list already reading them.
    let index = load_index(path).ok()?;
    index.default.as_ref()?;
    let _guard = SETTINGS.lock().ok()?;
    resolve_locked(path, None).ok().flatten()
}

pub(super) fn resolve(
    path: &Path,
    choice: Option<&OcrChoice>,
) -> Result<Option<(u32, Config)>, String> {
    match choice {
        Some(OcrChoice::Local) => Ok(None),
        Some(OcrChoice::Remote { .. }) => {
            let _guard = SETTINGS.lock().map_err(|_| STORE_ERROR)?;
            resolve_locked(path, choice)
        }
        None => Ok(resolve_default(path)),
    }
}

pub(super) struct DispatchGuard {
    _settings: MutexGuard<'static, ()>,
    _credentials: File,
}

pub(super) fn authorize_dispatch(
    path: &Path,
    choice: Option<&OcrChoice>,
    id: u32,
    expected: &Config,
) -> Result<DispatchGuard, String> {
    let guard = DispatchGuard {
        _settings: SETTINGS.lock().map_err(|_| STORE_ERROR)?,
        _credentials: lock_credentials(path)?,
    };
    let current = resolve_locked(path, choice)?;
    if !current.is_some_and(|(current_id, current)| current_id == id && current == *expected) {
        return Err("OCR 配置已更改，请重新识别。".into());
    }
    Ok(guard)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn local_default_does_not_wait_for_credential_access() {
        let path = std::env::temp_dir().join(format!(
            "pinora-test-ocr-no-profile-{}-{}.json",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        ));
        let guard = SETTINGS.lock().unwrap();
        let (send, receive) = std::sync::mpsc::channel();
        let thread = std::thread::spawn(move || {
            send.send(resolve_default(&path).is_none()).unwrap();
        });
        let result = receive.recv_timeout(std::time::Duration::from_secs(2));
        drop(guard);
        thread.join().unwrap();
        assert_eq!(result, Ok(true));
    }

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
        assert!(!index.selected(0, &config));
        index.default = Some(DefaultProfile::from_config(0, &config));
        assert!(index.selected(0, &config));
        assert!(!index.selected(1, &config));
        config.revision += 1;
        assert!(!index.selected(0, &config));

        // An older release may rewrite slot zero without a revision on downgrade.
        config.revision = 0;
        config.settings.model = "other-model".into();
        assert!(!index.selected(0, &config));
        config.settings.model = "vision".into();
        config.settings.base_url = "https://other.example.test/v1".into();
        assert!(!index.selected(0, &config));
    }
}
