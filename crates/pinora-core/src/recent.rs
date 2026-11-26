//! Managed, recoverable local screenshot history.
use std::{
    collections::HashSet,
    fs::{self, File, Metadata, OpenOptions},
    io::{ErrorKind, Read, Write},
    path::{Path, PathBuf},
};

use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use uuid::Uuid;

use crate::{
    capture::{preview_memory, validate_image_size, CaptureSource, CapturedImage},
    composition::MAX_SESSION_BYTES,
    output::save_using,
};

const FORMAT: &str = "pinora-recent-v1";
const INDEX: &str = "index.json";
const LOCK: &str = ".pinora-recent.lock";
const MAX_INDEX_BYTES: u64 = 1024 * 1024;
const MAX_PENDING_CAPTURES: usize = 8;
const MAX_PENDING_RECORDS: usize = 100;
const MAX_RECORDS: usize = 1000;
const RETIRE_PREFIX: &str = ".pinora-retire-";
const MIGRATION: &str = ".pinora-recent-migration.json";
const MIGRATION_FORMAT: &str = "pinora-recent-migration-v1";

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub enum RecentSource {
    Display(u32),
    Desktop,
    Region,
}

impl From<CaptureSource> for RecentSource {
    fn from(source: CaptureSource) -> Self {
        match source {
            CaptureSource::Display(id) => Self::Display(id),
            CaptureSource::Desktop => Self::Desktop,
            CaptureSource::Region => Self::Region,
        }
    }
}

impl From<RecentSource> for CaptureSource {
    fn from(source: RecentSource) -> Self {
        match source {
            RecentSource::Display(id) => Self::Display(id),
            RecentSource::Desktop => Self::Desktop,
            RecentSource::Region => Self::Region,
        }
    }
}

#[derive(Clone, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct RecentEntry {
    pub id: String,
    pub sequence: u64,
    pub captured_at_ms: u64,
    pub width: u32,
    pub height: u32,
    pub source: RecentSource,
    pub bytes: u64,
    sha256: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    quarantine: Option<String>,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct RecentTicket {
    pub id: String,
    pub sequence: u64,
    pub warning: Option<String>,
}

pub struct InsertResult {
    pub entry: RecentEntry,
    pub warning: Option<String>,
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct Pending {
    id: String,
    sequence: u64,
    entry: Option<RecentEntry>,
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct Index {
    format: String,
    next_sequence: u64,
    entries: Vec<RecentEntry>,
    pending: Vec<Pending>,
    garbage: Vec<RecentEntry>,
}

#[derive(Clone, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct MigrationRecord {
    format: String,
    source: PathBuf,
    target: PathBuf,
    complete: bool,
}

fn read_migration(path: &Path) -> Result<Option<MigrationRecord>, String> {
    let Some(bytes) = read_index(path)? else {
        return Ok(None);
    };
    let record: MigrationRecord =
        serde_json::from_slice(&bytes).map_err(|error| format!("迁移记录损坏：{error}"))?;
    if record.format != MIGRATION_FORMAT
        || !record.source.is_absolute()
        || !record.target.is_absolute()
        || record.source == record.target
        || record
            .source
            .components()
            .any(|part| matches!(part, std::path::Component::ParentDir))
        || record
            .target
            .components()
            .any(|part| matches!(part, std::path::Component::ParentDir))
    {
        return Err("迁移记录无效，未清理任何文件。".into());
    }
    Ok(Some(record))
}

impl Default for Index {
    fn default() -> Self {
        Self {
            format: FORMAT.into(),
            next_sequence: 1,
            entries: Vec::new(),
            pending: Vec::new(),
            garbage: Vec::new(),
        }
    }
}

fn valid_id(id: &str) -> bool {
    id.len() == 32
        && id
            .bytes()
            .all(|c| c.is_ascii_digit() || (b'a'..=b'f').contains(&c))
}

fn valid_entry(entry: &RecentEntry) -> bool {
    valid_id(&entry.id)
        && entry.sequence > 0
        && entry.bytes >= 33
        && entry.bytes <= MAX_SESSION_BYTES
        && entry.sha256.len() == 64
        && entry
            .sha256
            .bytes()
            .all(|c| c.is_ascii_digit() || (b'a'..=b'f').contains(&c))
        && entry.quarantine.as_deref().is_none_or(valid_quarantine)
        && validate_image_size(entry.width, entry.height).is_ok()
}

fn valid_quarantine(name: &str) -> bool {
    name.strip_prefix(RETIRE_PREFIX)
        .is_some_and(|tail| tail.len() == 16 && tail.bytes().all(|c| c.is_ascii_alphanumeric()))
}

impl Index {
    fn validate(&self) -> Result<(), String> {
        if self.format != FORMAT
            || self.next_sequence == 0
            || self.entries.len() > 100
            || self.pending.len() > MAX_PENDING_RECORDS
            || self.entries.len() + self.pending.len() + self.garbage.len() > MAX_RECORDS
        {
            return Err("近期图片索引无效或版本不支持。".into());
        }
        let mut ids = HashSet::new();
        let mut sequences = HashSet::new();
        for entry in self.entries.iter().chain(&self.garbage) {
            if !valid_entry(entry)
                || entry.sequence >= self.next_sequence
                || !ids.insert(&entry.id)
                || !sequences.insert(entry.sequence)
            {
                return Err("近期图片索引中的记录无效。".into());
            }
        }
        if self.entries.iter().any(|entry| entry.quarantine.is_some()) {
            return Err("近期图片索引中的活动记录无效。".into());
        }
        if self
            .entries
            .windows(2)
            .any(|pair| pair[0].sequence >= pair[1].sequence)
        {
            return Err("近期图片索引中的顺序无效。".into());
        }
        for pending in &self.pending {
            if !valid_id(&pending.id)
                || pending.sequence == 0
                || pending.sequence >= self.next_sequence
                || !ids.insert(&pending.id)
                || !sequences.insert(pending.sequence)
                || pending.entry.as_ref().is_some_and(|entry| {
                    !valid_entry(entry)
                        || entry.quarantine.is_some()
                        || entry.id != pending.id
                        || entry.sequence != pending.sequence
                })
            {
                return Err("近期图片索引中的待处理记录无效。".into());
            }
        }
        Ok(())
    }
}

fn same_identity(a: &Metadata, b: &Metadata) -> bool {
    #[cfg(unix)]
    {
        use std::os::unix::fs::MetadataExt;
        a.dev() == b.dev() && a.ino() == b.ino()
    }
    #[cfg(not(unix))]
    {
        a.created()
            .ok()
            .zip(b.created().ok())
            .is_some_and(|(a, b)| a == b)
    }
}

fn unchanged(a: &Metadata, b: &Metadata) -> bool {
    a.is_file()
        && b.is_file()
        && same_identity(a, b)
        && a.len() == b.len()
        && a.modified()
            .ok()
            .zip(b.modified().ok())
            .is_some_and(|(a, b)| a == b)
}

fn regular(path: &Path) -> Result<Option<Metadata>, String> {
    match fs::symlink_metadata(path) {
        Ok(meta) if meta.is_file() && !is_reparse(&meta) => Ok(Some(meta)),
        Ok(_) => Err("路径不是普通文件。".into()),
        Err(error) if error.kind() == ErrorKind::NotFound => Ok(None),
        Err(error) => Err(error.to_string()),
    }
}

#[cfg(windows)]
fn is_reparse(meta: &Metadata) -> bool {
    use std::os::windows::fs::MetadataExt;
    use windows_sys::Win32::Storage::FileSystem::FILE_ATTRIBUTE_REPARSE_POINT;
    meta.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT != 0
}

#[cfg(not(windows))]
fn is_reparse(_: &Metadata) -> bool {
    false
}

#[cfg(unix)]
fn private_directory(meta: &Metadata) -> bool {
    use std::os::unix::fs::MetadataExt;
    meta.mode() & 0o077 == 0
}

#[cfg(not(unix))]
fn private_directory(_: &Metadata) -> bool {
    true
}

#[cfg(unix)]
fn one_link(meta: &Metadata) -> bool {
    use std::os::unix::fs::MetadataExt;
    meta.nlink() == 1
}

#[cfg(not(unix))]
fn one_link(_: &Metadata) -> bool {
    true
}

#[cfg(any(target_os = "linux", target_os = "macos"))]
fn rename_exclusive(source: &Path, target: &Path) -> Result<(), String> {
    use std::{ffi::CString, os::unix::ffi::OsStrExt};
    let source = CString::new(source.as_os_str().as_bytes()).map_err(|_| "近期图片路径无效。")?;
    let target = CString::new(target.as_os_str().as_bytes()).map_err(|_| "近期图片路径无效。")?;
    #[cfg(target_os = "linux")]
    let result = unsafe {
        libc::renameat2(
            libc::AT_FDCWD,
            source.as_ptr(),
            libc::AT_FDCWD,
            target.as_ptr(),
            libc::RENAME_NOREPLACE,
        )
    };
    #[cfg(target_os = "macos")]
    let result = unsafe { libc::renamex_np(source.as_ptr(), target.as_ptr(), libc::RENAME_EXCL) };
    if result == 0 {
        Ok(())
    } else {
        Err(format!(
            "无法安全隔离近期图片：{}",
            std::io::Error::last_os_error()
        ))
    }
}

#[cfg(all(unix, not(any(target_os = "linux", target_os = "macos"))))]
fn rename_exclusive(_: &Path, _: &Path) -> Result<(), String> {
    Err("当前平台不支持安全隔离近期图片。".into())
}

#[cfg(windows)]
fn windows_file_info(
    file: &File,
) -> Result<windows_sys::Win32::Storage::FileSystem::BY_HANDLE_FILE_INFORMATION, String> {
    use std::os::windows::io::AsRawHandle;
    use windows_sys::Win32::Storage::FileSystem::{
        GetFileInformationByHandle, BY_HANDLE_FILE_INFORMATION,
    };
    let mut info = BY_HANDLE_FILE_INFORMATION::default();
    let result = unsafe { GetFileInformationByHandle(file.as_raw_handle().cast(), &mut info) };
    if result == 0 {
        Err(std::io::Error::last_os_error().to_string())
    } else {
        Ok(info)
    }
}

#[cfg(windows)]
fn open_directory(path: &Path) -> Result<File, String> {
    use std::os::windows::fs::OpenOptionsExt;
    use windows_sys::Win32::Storage::FileSystem::{
        FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_REPARSE_POINT, FILE_FLAG_BACKUP_SEMANTICS,
        FILE_FLAG_OPEN_REPARSE_POINT, FILE_SHARE_READ, FILE_SHARE_WRITE,
    };
    let file = OpenOptions::new()
        .read(true)
        .share_mode(FILE_SHARE_READ | FILE_SHARE_WRITE)
        .custom_flags(FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT)
        .open(path)
        .map_err(|error| error.to_string())?;
    let attributes = windows_file_info(&file)?.dwFileAttributes;
    if attributes & FILE_ATTRIBUTE_DIRECTORY == 0 || attributes & FILE_ATTRIBUTE_REPARSE_POINT != 0
    {
        return Err("近期图片目录不是受管普通目录。".into());
    }
    Ok(file)
}

fn open_regular(path: &Path) -> Result<Option<(File, Metadata)>, String> {
    let Some(before) = regular(path)? else {
        return Ok(None);
    };
    let file = File::open(path).map_err(|error| error.to_string())?;
    let opened = file.metadata().map_err(|error| error.to_string())?;
    if !unchanged(&before, &opened) {
        return Err("近期图片文件已被替换。".into());
    }
    Ok(Some((file, before)))
}

fn verify_unchanged(path: &Path, before: &Metadata, file: &File) -> Result<(), String> {
    let opened = file.metadata().map_err(|error| error.to_string())?;
    let after = regular(path)?.ok_or("近期图片文件已被移除。")?;
    if !unchanged(before, &opened) || !unchanged(before, &after) {
        return Err("近期图片文件已被修改或替换。".into());
    }
    Ok(())
}

fn read_index(path: &Path) -> Result<Option<Vec<u8>>, String> {
    let Some((mut file, before)) = open_regular(path)? else {
        return Ok(None);
    };
    if before.len() > MAX_INDEX_BYTES {
        return Err("近期图片索引过大。".into());
    }
    let mut bytes = Vec::new();
    (&mut file)
        .take(MAX_INDEX_BYTES + 1)
        .read_to_end(&mut bytes)
        .map_err(|e| e.to_string())?;
    if bytes.len() as u64 > MAX_INDEX_BYTES {
        return Err("近期图片索引过大。".into());
    }
    verify_unchanged(path, &before, &file)?;
    Ok(Some(bytes))
}

fn parse_index(bytes: &[u8]) -> Result<Index, String> {
    let index: Index =
        serde_json::from_slice(bytes).map_err(|error| format!("近期图片索引损坏：{error}"))?;
    index.validate()?;
    Ok(index)
}

/// Acquires an exclusive process lock on a regular file without waiting.
pub fn open_lock(path: &Path) -> Result<File, String> {
    let existing = regular(path)?;
    let mut options = OpenOptions::new();
    options.read(true).write(true);
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        use windows_sys::Win32::Storage::FileSystem::{FILE_SHARE_READ, FILE_SHARE_WRITE};
        options.share_mode(FILE_SHARE_READ | FILE_SHARE_WRITE);
    }
    if existing.is_none() {
        options.create_new(true);
        #[cfg(unix)]
        {
            use std::os::unix::fs::OpenOptionsExt;
            options.mode(0o600);
        }
    }
    let file = options
        .open(path)
        .map_err(|error| format!("无法打开文件锁：{error}"))?;
    let opened = file.metadata().map_err(|error| error.to_string())?;
    if !opened.is_file()
        || existing
            .as_ref()
            .is_some_and(|before| !unchanged(before, &opened))
    {
        return Err("文件锁已被替换。".into());
    }
    file.try_lock()
        .map_err(|error| format!("文件正由其他进程使用或无法加锁：{error}"))?;
    verify_lock(path, &file)?;
    Ok(file)
}

pub(crate) fn verify_lock(path: &Path, lock: &File) -> Result<(), String> {
    let held = lock.metadata().map_err(|error| error.to_string())?;
    let current = regular(path)?.ok_or("文件锁已被移除。")?;
    if !unchanged(&held, &current) {
        return Err("文件锁已被替换。".into());
    }
    Ok(())
}

fn canonical_target(path: &Path) -> Result<PathBuf, String> {
    let name = path.file_name().ok_or("近期图片目录无效。")?;
    let parent = path
        .parent()
        .filter(|p| !p.as_os_str().is_empty())
        .ok_or("近期图片目录必须为绝对路径。")?;
    if !path.is_absolute() {
        return Err("近期图片目录必须为绝对路径。".into());
    }
    Ok(fs::canonicalize(parent)
        .map_err(|error| error.to_string())?
        .join(name))
}

fn create_root(path: &Path) -> Result<(), String> {
    match fs::symlink_metadata(path) {
        Ok(meta) if meta.is_dir() && !is_reparse(&meta) => Ok(()),
        Ok(_) => Err("近期图片目录不是普通目录。".into()),
        Err(error) if error.kind() == ErrorKind::NotFound => {
            #[cfg(unix)]
            {
                let mut builder = fs::DirBuilder::new();
                use std::os::unix::fs::DirBuilderExt;
                builder.mode(0o700);
                builder.create(path).map_err(|error| error.to_string())
            }
            #[cfg(not(unix))]
            {
                fs::create_dir(path).map_err(|error| error.to_string())
            }
        }
        Err(error) => Err(error.to_string()),
    }
}

fn root_empty_except_lock(path: &Path) -> Result<bool, String> {
    for entry in fs::read_dir(path).map_err(|error| error.to_string())? {
        let entry = entry.map_err(|error| error.to_string())?;
        if entry.file_name() != LOCK {
            return Ok(false);
        }
        if !entry
            .file_type()
            .map_err(|error| error.to_string())?
            .is_file()
        {
            return Err("近期图片锁不是普通文件。".into());
        }
    }
    Ok(true)
}

struct Root {
    path: PathBuf,
    identity: Metadata,
    #[cfg(windows)]
    directory: File,
    lock: File,
    index: Index,
    original: Option<Vec<u8>>,
}

impl Root {
    fn open(path: &Path) -> Result<(Self, Option<String>), String> {
        let path = canonical_target(path)?;
        create_root(&path)?;
        let identity = fs::symlink_metadata(&path).map_err(|error| error.to_string())?;
        #[cfg(windows)]
        let directory = open_directory(&path)?;
        let original = read_index(&path.join(INDEX))?;
        if let Some(bytes) = &original {
            parse_index(bytes)?;
        } else if !root_empty_except_lock(&path)? {
            return Err("目标目录包含未知内容，不能作为近期图片目录。".into());
        }
        let lock = open_lock(&path.join(LOCK))?;
        let current_identity = fs::symlink_metadata(&path).map_err(|error| error.to_string())?;
        if !current_identity.is_dir()
            || is_reparse(&current_identity)
            || !same_identity(&identity, &current_identity)
        {
            return Err("近期图片目录已被替换。".into());
        }
        let original = read_index(&path.join(INDEX))?;
        let index = match &original {
            Some(bytes) => parse_index(bytes)?,
            None if root_empty_except_lock(&path)? => Index::default(),
            None => return Err("目标目录包含未知内容，不能作为近期图片目录。".into()),
        };
        let mut root = Self {
            path,
            identity,
            #[cfg(windows)]
            directory,
            lock,
            index,
            original,
        };
        let mut warning = if root.original.is_none() {
            root.commit(root.index.clone())?
        } else {
            None
        };
        if let Some(error) = root.recover_pending() {
            return Err(error);
        }
        warning = combine(warning, root.cleanup_garbage());
        Ok((root, warning))
    }

    fn verify(&self) -> Result<(), String> {
        let current = fs::symlink_metadata(&self.path).map_err(|error| error.to_string())?;
        if !current.is_dir() || is_reparse(&current) || !same_identity(&self.identity, &current) {
            return Err("近期图片目录已被替换。".into());
        }
        #[cfg(windows)]
        {
            let current_handle = open_directory(&self.path)?;
            let expected = windows_file_info(&self.directory)?;
            let actual = windows_file_info(&current_handle)?;
            if expected.dwVolumeSerialNumber != actual.dwVolumeSerialNumber
                || expected.nFileIndexHigh != actual.nFileIndexHigh
                || expected.nFileIndexLow != actual.nFileIndexLow
            {
                return Err("近期图片目录身份已改变。".into());
            }
        }
        verify_lock(&self.path.join(LOCK), &self.lock)?;
        if read_index(&self.path.join(INDEX))? != self.original {
            return Err("近期图片索引已在外部修改，请重新打开。".into());
        }
        Ok(())
    }

    fn commit(&mut self, next: Index) -> Result<Option<String>, String> {
        next.validate()?;
        self.verify()?;
        let mut bytes = serde_json::to_vec(&next).map_err(|error| error.to_string())?;
        bytes.push(b'\n');
        if bytes.len() as u64 > MAX_INDEX_BYTES {
            return Err("近期图片索引过大。".into());
        }
        let path = self.path.join(INDEX);
        let result = save_using(&path, true, |file| {
            if read_index(&path)? != self.original {
                return Err("近期图片索引已在外部修改。".into());
            }
            file.write_all(&bytes).map_err(|error| error.to_string())
        });
        match result {
            Ok(()) => {
                self.original = Some(bytes);
                self.index = next;
                Ok(None)
            }
            Err(error) if read_index(&path).ok().flatten().as_deref() == Some(bytes.as_slice()) => {
                self.original = Some(bytes);
                self.index = next;
                Ok(Some(error))
            }
            Err(error) => Err(error),
        }
    }

    fn image_path(&self, id: &str) -> Result<PathBuf, String> {
        if !valid_id(id) {
            return Err("近期图片 ID 无效。".into());
        }
        Ok(self.path.join(format!("{id}.png")))
    }

    fn ensure_owned_contents(&self) -> Result<(), String> {
        self.verify()?;
        let mut allowed = HashSet::from([INDEX.to_owned(), LOCK.to_owned()]);
        for entry in self.index.entries.iter().chain(&self.index.garbage) {
            allowed.insert(format!("{}.png", entry.id));
        }
        for pending in &self.index.pending {
            allowed.insert(format!("{}.png", pending.id));
        }
        for entry in fs::read_dir(&self.path).map_err(|error| error.to_string())? {
            let entry = entry.map_err(|error| error.to_string())?;
            let name = entry
                .file_name()
                .into_string()
                .map_err(|_| "目标目录包含未知内容。")?;
            if !allowed.contains(&name)
                || !entry
                    .file_type()
                    .map_err(|error| error.to_string())?
                    .is_file()
            {
                return Err("目标目录包含未知内容，未覆盖。".into());
            }
        }
        Ok(())
    }

    fn copy_checked(&self, entry: &RecentEntry, output: &mut impl Write) -> Result<(), String> {
        let path = self.image_path(&entry.id)?;
        self.copy_checked_at(entry, &path, output)
    }

    fn copy_checked_at(
        &self,
        entry: &RecentEntry,
        path: &Path,
        output: &mut impl Write,
    ) -> Result<(), String> {
        self.verify()?;
        let (mut file, before) = open_regular(path)?.ok_or("近期图片文件不存在。")?;
        if before.len() != entry.bytes {
            return Err("近期图片文件大小已改变。".into());
        }
        let mut hash = Sha256::new();
        let mut buffer = [0_u8; 64 * 1024];
        let mut total = 0_u64;
        loop {
            let count = file.read(&mut buffer).map_err(|error| error.to_string())?;
            if count == 0 {
                break;
            }
            total = total
                .checked_add(count as u64)
                .ok_or("近期图片文件过大。")?;
            if total > entry.bytes {
                return Err("近期图片文件大小已改变。".into());
            }
            hash.update(&buffer[..count]);
            output
                .write_all(&buffer[..count])
                .map_err(|error| error.to_string())?;
        }
        verify_unchanged(path, &before, &file)?;
        self.verify()?;
        if total != entry.bytes || format!("{:x}", hash.finalize()) != entry.sha256 {
            return Err("近期图片文件已损坏或被替换。".into());
        }
        Ok(())
    }

    fn deletion_path(&self, entry: &RecentEntry) -> Result<Option<PathBuf>, String> {
        let source = self.image_path(&entry.id)?;
        let source_exists = regular(&source)?.is_some();
        let Some(name) = &entry.quarantine else {
            return Ok(source_exists.then_some(source));
        };
        if !valid_quarantine(name) {
            return Err("隔离目录名称无效。".into());
        }
        let dir = self.path.join(name);
        match fs::symlink_metadata(&dir) {
            Err(error) if error.kind() == ErrorKind::NotFound && !source_exists => return Ok(None),
            Err(error) => return Err(error.to_string()),
            Ok(meta) if meta.is_dir() && !is_reparse(&meta) && private_directory(&meta) => {}
            Ok(_) => return Err("隔离目录已被替换。".into()),
        }
        for item in fs::read_dir(&dir).map_err(|error| error.to_string())? {
            let item = item.map_err(|error| error.to_string())?;
            if item.file_name() != "image.png" {
                return Err(format!("隔离目录包含未知文件：{}", dir.display()));
            }
        }
        let isolated = dir.join("image.png");
        let isolated_exists = regular(&isolated)?.is_some();
        match (source_exists, isolated_exists) {
            (true, true) => Err("近期图片在原路径和隔离目录同时存在，未清理。".into()),
            (true, false) => Ok(Some(source)),
            (false, true) => Ok(Some(isolated)),
            (false, false) => Ok(None),
        }
    }

    #[cfg(windows)]
    fn delete_held(&self, entry: &RecentEntry, path: &Path) -> Result<(), String> {
        use std::os::windows::{fs::OpenOptionsExt, io::AsRawHandle};
        use windows_sys::Win32::Storage::FileSystem::{
            FileDispositionInfo, SetFileInformationByHandle, DELETE, FILE_ATTRIBUTE_REPARSE_POINT,
            FILE_DISPOSITION_INFO, FILE_FLAG_OPEN_REPARSE_POINT, FILE_GENERIC_READ,
            FILE_SHARE_READ,
        };
        let file = OpenOptions::new()
            .read(true)
            .access_mode(FILE_GENERIC_READ | DELETE)
            .share_mode(FILE_SHARE_READ)
            .custom_flags(FILE_FLAG_OPEN_REPARSE_POINT)
            .open(path)
            .map_err(|error| error.to_string())?;
        let before = windows_file_info(&file)?;
        if before.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT != 0 || before.nNumberOfLinks != 1
        {
            return Err("近期图片是重解析点或存在其他硬链接，未删除。".into());
        }
        self.copy_checked_at(entry, path, &mut std::io::sink())?;
        let after = windows_file_info(&file)?;
        if before.dwVolumeSerialNumber != after.dwVolumeSerialNumber
            || before.nFileIndexHigh != after.nFileIndexHigh
            || before.nFileIndexLow != after.nFileIndexLow
            || after.nNumberOfLinks != 1
            || after.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT != 0
        {
            return Err("近期图片身份已改变，未删除。".into());
        }
        self.verify()?;
        let disposition = FILE_DISPOSITION_INFO { DeleteFile: true };
        let result = unsafe {
            SetFileInformationByHandle(
                file.as_raw_handle().cast(),
                FileDispositionInfo,
                (&disposition as *const FILE_DISPOSITION_INFO).cast(),
                std::mem::size_of::<FILE_DISPOSITION_INFO>() as u32,
            )
        };
        if result == 0 {
            return Err(std::io::Error::last_os_error().to_string());
        }
        drop(file);
        Ok(())
    }

    #[cfg(unix)]
    fn delete_isolated(&mut self, position: usize) -> Result<Option<String>, String> {
        use std::os::unix::fs::PermissionsExt;
        let mut warning = None;
        let mut entry = self.index.garbage[position].clone();
        if entry.quarantine.is_none() && self.deletion_path(&entry)?.is_some() {
            let directory = tempfile::Builder::new()
                .prefix(RETIRE_PREFIX)
                .rand_bytes(16)
                .permissions(fs::Permissions::from_mode(0o700))
                .tempdir_in(&self.path)
                .map_err(|error| error.to_string())?
                .keep();
            let name = directory
                .file_name()
                .and_then(|name| name.to_str())
                .ok_or("隔离目录名称无效。")?
                .to_owned();
            let mut next = self.index.clone();
            next.garbage[position].quarantine = Some(name.clone());
            match self.commit(next) {
                Ok(saved_warning) => warning = saved_warning,
                Err(error) => {
                    let _ = fs::remove_dir(directory);
                    return Err(error);
                }
            }
            entry.quarantine = Some(name);
        }
        if let Some(path) = self.deletion_path(&entry)? {
            let name = entry.quarantine.as_ref().ok_or("缺少隔离目录。")?;
            let dir = self.path.join(name);
            let isolated = dir.join("image.png");
            let directory_identity =
                fs::symlink_metadata(&dir).map_err(|error| error.to_string())?;
            if !directory_identity.is_dir() || !private_directory(&directory_identity) {
                return Err("隔离目录不再私有，未删除。".into());
            }
            if path != isolated {
                let (file, before) = open_regular(&path)?.ok_or("近期图片文件已被移除。")?;
                if !one_link(&before) {
                    return Err("近期图片存在其他硬链接，未删除。".into());
                }
                self.copy_checked_at(&entry, &path, &mut std::io::sink())?;
                verify_unchanged(&path, &before, &file)?;
                let directory_before =
                    fs::symlink_metadata(&dir).map_err(|error| error.to_string())?;
                rename_exclusive(&path, &isolated)?;
                let directory_after =
                    fs::symlink_metadata(&dir).map_err(|error| error.to_string())?;
                let moved = regular(&isolated)?.ok_or("隔离后的近期图片不存在。")?;
                if !directory_after.is_dir()
                    || !same_identity(&directory_before, &directory_after)
                    || !same_identity(&directory_identity, &directory_after)
                    || !private_directory(&directory_after)
                    || !unchanged(&before, &moved)
                    || !one_link(&moved)
                {
                    return Err(format!(
                        "隔离文件身份发生变化，已保留：{}",
                        isolated.display()
                    ));
                }
            }
            let (file, before) = open_regular(&isolated)?.ok_or("隔离后的近期图片不存在。")?;
            if !one_link(&before) {
                return Err("隔离的近期图片存在其他硬链接，未删除。".into());
            }
            self.copy_checked_at(&entry, &isolated, &mut std::io::sink())?;
            verify_unchanged(&isolated, &before, &file)?;
            let current_directory =
                fs::symlink_metadata(&dir).map_err(|error| error.to_string())?;
            if !current_directory.is_dir()
                || !private_directory(&current_directory)
                || !same_identity(&directory_identity, &current_directory)
            {
                return Err("隔离目录身份已改变，未删除。".into());
            }
            fs::remove_file(&isolated).map_err(|error| error.to_string())?;
        }
        if let Some(name) = entry.quarantine {
            let dir = self.path.join(name);
            match fs::remove_dir(&dir) {
                Ok(()) => {}
                Err(error) if error.kind() == ErrorKind::NotFound => {}
                Err(error) => return Err(format!("隔离目录未清理：{error}")),
            }
        }
        Ok(warning)
    }

    fn cleanup_garbage(&mut self) -> Option<String> {
        if self.index.garbage.is_empty() {
            return None;
        }
        if let Err(error) = self.verify() {
            return Some(error);
        }
        for entry in &self.index.garbage {
            let path = match self.deletion_path(entry) {
                Ok(path) => path,
                Err(error) => return Some(format!("旧暂存文件未清理：{error}")),
            };
            if let Some(path) = path {
                let result = regular(&path).and_then(|metadata| {
                    let metadata = metadata.ok_or("近期图片文件已被移除。")?;
                    if !one_link(&metadata) {
                        return Err("近期图片存在其他硬链接，未删除。".into());
                    }
                    self.copy_checked_at(entry, &path, &mut std::io::sink())
                });
                if let Err(error) = result {
                    return Some(format!("旧暂存文件未清理：{error}"));
                }
            }
        }
        let mut warning = None;
        while !self.index.garbage.is_empty() {
            #[cfg(windows)]
            let entry = self.index.garbage[0].clone();
            #[cfg(unix)]
            let deletion = self.delete_isolated(0);
            #[cfg(windows)]
            let deletion = match self.deletion_path(&entry) {
                Ok(Some(path)) => self.delete_held(&entry, &path).map(|()| None),
                Ok(None) => Ok(None),
                Err(error) => Err(error),
            };
            #[cfg(not(any(unix, windows)))]
            let deletion: Result<Option<String>, String> =
                Err("当前平台无法安全清理近期图片。".into());
            match deletion {
                Ok(result) => warning = combine(warning, result),
                Err(error) => return combine(warning, Some(format!("旧暂存文件未清理：{error}"))),
            }
            let mut next = self.index.clone();
            next.garbage.remove(0);
            match self.commit(next) {
                Ok(result) => warning = combine(warning, result),
                Err(error) => {
                    return combine(warning, Some(format!("旧暂存清理记录未更新：{error}")))
                }
            }
        }
        warning
    }

    fn recover_pending(&mut self) -> Option<String> {
        if self.index.pending.is_empty() {
            return None;
        }
        if let Err(error) = self.verify() {
            return Some(error);
        }
        for pending in &self.index.pending {
            let path = match self.image_path(&pending.id) {
                Ok(path) => path,
                Err(error) => return Some(error),
            };
            match regular(&path) {
                Ok(None) => {}
                Ok(Some(_)) => match &pending.entry {
                    Some(entry) => {
                        if let Err(error) = self.copy_checked(entry, &mut std::io::sink()) {
                            return Some(format!("中断的暂存文件未清理：{error}"));
                        }
                    }
                    None => return Some("待处理截图对应未知文件，未清理。".into()),
                },
                Err(error) => return Some(error),
            }
        }
        let mut next = self.index.clone();
        for pending in next.pending.drain(..) {
            if let Some(entry) = pending.entry {
                next.garbage.push(entry);
            }
        }
        match self.commit(next) {
            Ok(warning) => warning,
            Err(error) => Some(format!("中断的暂存记录未更新：{error}")),
        }
    }
}

fn combine(first: Option<String>, second: Option<String>) -> Option<String> {
    match (first, second) {
        (Some(a), Some(b)) => Some(format!("{a}；{b}")),
        (Some(a), None) | (None, Some(a)) => Some(a),
        (None, None) => None,
    }
}

fn limit(limit: u16) -> Result<usize, String> {
    if !(1..=100).contains(&limit) {
        return Err("近期图片数量必须为 1 到 100。".into());
    }
    Ok(usize::from(limit))
}

fn png_header(image: &CapturedImage) -> Result<(), String> {
    validate_image_size(image.width, image.height).map_err(str::to_owned)?;
    if image.png.len() < 33
        || image.png.len() as u64 > MAX_SESSION_BYTES
        || &image.png[..8] != b"\x89PNG\r\n\x1a\n"
        || &image.png[12..16] != b"IHDR"
        || u32::from_be_bytes(image.png[16..20].try_into().unwrap()) != image.width
        || u32::from_be_bytes(image.png[20..24].try_into().unwrap()) != image.height
    {
        return Err("截图不是有效的 PNG，或尺寸不匹配。".into());
    }
    Ok(())
}

/// The global and directory locks are held until this value is dropped.
pub struct RecentStore {
    global_lock_path: PathBuf,
    global_lock: File,
    root: Root,
    warning: Option<String>,
}

pub struct RecentEntryCheck {
    store: RecentStore,
    id: String,
}

impl RecentEntryCheck {
    pub fn verify(&self) -> Result<bool, String> {
        self.store.contains_valid(&self.id)
    }

    pub fn matches_store(&self, store: &RecentStore) -> bool {
        self.store.root.path == store.root.path
            && same_identity(&self.store.root.identity, &store.root.identity)
            && self.store.root.original == store.root.original
    }
}

impl RecentStore {
    pub fn open(path: PathBuf, global_lock_path: PathBuf) -> Result<Self, String> {
        let parent = global_lock_path.parent().ok_or("近期图片锁路径无效。")?;
        fs::create_dir_all(parent).map_err(|error| error.to_string())?;
        let global_lock = open_lock(&global_lock_path)?;
        let (root, warning) = Root::open(&path)?;
        let mut store = Self {
            global_lock_path,
            global_lock,
            root,
            warning,
        };
        store.warning = combine(store.warning.take(), store.migration_warning());
        Ok(store)
    }

    fn migration_path(&self) -> PathBuf {
        self.global_lock_path.with_file_name(MIGRATION)
    }

    fn migration_warning(&self) -> Option<String> {
        match read_migration(&self.migration_path()) {
            Ok(Some(record)) if !record.complete => {
                if record.target == self.root.path {
                    Some(format!(
                        "上次目录切换已指向新目录，旧目录 {} 可能仍有副本，请核实。",
                        record.source.display()
                    ))
                } else if record.source == self.root.path {
                    Some(format!(
                        "上次目录切换未完成，目标目录 {} 可能仍有副本；原历史保留。",
                        record.target.display()
                    ))
                } else {
                    Some(format!(
                        "存在未核实的近期图片迁移：{} → {}。",
                        record.source.display(),
                        record.target.display()
                    ))
                }
            }
            Ok(_) => None,
            Err(error) => Some(format!("无法读取近期图片迁移记录，未清理旧目录：{error}")),
        }
    }

    fn write_migration(&self, record: &MigrationRecord) -> Result<Option<String>, String> {
        self.verify()?;
        let path = self.migration_path();
        let original = read_index(&path)?;
        if let Some(previous) = read_migration(&path)? {
            if !previous.complete
                && (previous.source != record.source || previous.target != record.target)
            {
                return Err("上次迁移尚未核实，不能覆盖其恢复记录。".into());
            }
        }
        let mut bytes = serde_json::to_vec(record).map_err(|error| error.to_string())?;
        bytes.push(b'\n');
        let result = save_using(&path, true, |file| {
            if read_index(&path)? != original {
                return Err("迁移记录已在外部修改。".into());
            }
            file.write_all(&bytes).map_err(|error| error.to_string())
        });
        match result {
            Ok(()) => Ok(None),
            Err(error) if read_index(&path).ok().flatten().as_deref() == Some(bytes.as_slice()) => {
                Ok(Some(error))
            }
            Err(error) => Err(error),
        }
    }

    fn verify(&self) -> Result<(), String> {
        verify_lock(&self.global_lock_path, &self.global_lock)?;
        self.root.verify()
    }

    pub fn directory(&self) -> &Path {
        &self.root.path
    }

    pub fn take_warning(&mut self) -> Option<String> {
        self.warning.take()
    }

    pub fn list(&self) -> Result<Vec<RecentEntry>, String> {
        self.verify()?;
        Ok(self.root.index.entries.iter().rev().cloned().collect())
    }

    /// Reserve after capture succeeds; the sequence is persisted before returning.
    pub fn reserve(&mut self) -> Result<RecentTicket, String> {
        self.verify()?;
        if self.root.index.pending.len() >= MAX_PENDING_CAPTURES {
            return Err("近期图片暂存队列已满。".into());
        }
        let mut next = self.root.index.clone();
        let sequence = next.next_sequence;
        next.next_sequence = sequence.checked_add(1).ok_or("近期图片序号已耗尽。")?;
        let id = Uuid::new_v4().simple().to_string();
        next.pending.push(Pending {
            id: id.clone(),
            sequence,
            entry: None,
        });
        let warning = self.root.commit(next)?;
        Ok(RecentTicket {
            id,
            sequence,
            warning,
        })
    }

    pub fn insert(
        &mut self,
        ticket: &RecentTicket,
        captured_at_ms: u64,
        image: &CapturedImage,
        maximum: u16,
    ) -> Result<InsertResult, String> {
        let maximum = limit(maximum)?;
        self.verify()?;
        png_header(image)?;
        if let Some(entry) = self
            .root
            .index
            .entries
            .iter()
            .find(|entry| entry.id == ticket.id)
            .cloned()
        {
            if entry.sequence != ticket.sequence {
                return Err("近期图片身份不匹配。".into());
            }
            self.root.copy_checked(&entry, &mut std::io::sink())?;
            return Ok(InsertResult {
                entry,
                warning: ticket.warning.clone(),
            });
        }
        let position = self
            .root
            .index
            .pending
            .iter()
            .position(|pending| pending.id == ticket.id && pending.sequence == ticket.sequence)
            .ok_or("近期图片身份已失效。")?;
        if self.root.index.entries.len() >= maximum
            && self
                .root
                .index
                .entries
                .iter()
                .take(self.root.index.entries.len() - maximum + 1)
                .any(|entry| entry.sequence > ticket.sequence)
        {
            return Err("该截图较旧，近期图片已被更新截图占满。".into());
        }
        let entry = RecentEntry {
            id: ticket.id.clone(),
            sequence: ticket.sequence,
            captured_at_ms,
            width: image.width,
            height: image.height,
            source: image.source.into(),
            bytes: image.png.len() as u64,
            sha256: format!("{:x}", Sha256::digest(&image.png)),
            quarantine: None,
        };
        if self.root.index.pending[position]
            .entry
            .as_ref()
            .is_some_and(|existing| existing != &entry)
        {
            return Err("待暂存的截图内容或身份已变化。".into());
        }
        let mut warning = ticket.warning.clone();
        if self.root.index.pending[position].entry.is_none() {
            let mut next = self.root.index.clone();
            next.pending[position].entry = Some(entry.clone());
            warning = combine(warning, self.root.commit(next)?);
        }
        let path = self.root.image_path(&ticket.id)?;
        if regular(&path)?.is_some() {
            self.root.copy_checked(&entry, &mut std::io::sink())?;
        } else {
            save_using(&path, false, |file| {
                file.write_all(&image.png)
                    .map_err(|error| error.to_string())
            })?;
        }
        let mut next = self.root.index.clone();
        next.pending.remove(position);
        next.entries.push(entry.clone());
        next.entries.sort_by_key(|item| item.sequence);
        while next.entries.len() > maximum {
            next.garbage.push(next.entries.remove(0));
        }
        warning = combine(warning, self.root.commit(next)?);
        warning = combine(warning, self.root.cleanup_garbage());
        Ok(InsertResult { entry, warning })
    }

    /// Capture the expected store identity for a read-only check without its caller's mutex.
    pub fn snapshot_entry_check(&self, id: String) -> Result<RecentEntryCheck, String> {
        let duplicate = |file: &File| file.try_clone().map_err(|error| error.to_string());
        let snapshot = Self {
            global_lock_path: self.global_lock_path.clone(),
            global_lock: duplicate(&self.global_lock)?,
            root: Root {
                path: self.root.path.clone(),
                identity: self.root.identity.clone(),
                #[cfg(windows)]
                directory: duplicate(&self.root.directory)?,
                lock: duplicate(&self.root.lock)?,
                index: self.root.index.clone(),
                original: self.root.original.clone(),
            },
            warning: None,
        };
        Ok(RecentEntryCheck {
            store: snapshot,
            id,
        })
    }

    pub fn contains_valid(&self, id: &str) -> Result<bool, String> {
        self.verify()?;
        match self.root.index.entries.iter().find(|entry| entry.id == id) {
            Some(entry) => {
                self.root.copy_checked(entry, &mut std::io::sink())?;
                Ok(true)
            }
            None => Ok(false),
        }
    }

    pub fn load(&self, id: &str) -> Result<CapturedImage, String> {
        self.load_reserved(id, 0)
    }

    /// Include all other retained windows and buffers before loading an image.
    pub fn load_reserved(&self, id: &str, retained_bytes: u64) -> Result<CapturedImage, String> {
        self.load_with_budget(id, retained_bytes, true)
    }

    /// Load the compressed image before reserving downstream editor memory.
    pub fn load_png_reserved(
        &self,
        id: &str,
        retained_bytes: u64,
    ) -> Result<CapturedImage, String> {
        self.load_with_budget(id, retained_bytes, false)
    }

    fn load_with_budget(
        &self,
        id: &str,
        retained_bytes: u64,
        include_preview: bool,
    ) -> Result<CapturedImage, String> {
        self.verify()?;
        let entry = self
            .root
            .index
            .entries
            .iter()
            .find(|entry| entry.id == id)
            .ok_or("近期图片不存在或已被淘汰。")?;
        let size = usize::try_from(entry.bytes).map_err(|_| "近期图片过大。")?;
        let check_budget = |capacity| {
            let bytes = if include_preview {
                preview_memory(entry.width, entry.height, size, capacity).map_err(str::to_owned)?
            } else {
                capacity as u64
            };
            if bytes.saturating_add(retained_bytes) > MAX_SESSION_BYTES {
                return Err("Capture memory budget exceeded".to_owned());
            }
            Ok(())
        };
        check_budget(size)?;
        let mut png = Vec::new();
        png.try_reserve_exact(size)
            .map_err(|_| "无法分配近期图片内存。")?;
        check_budget(png.capacity())?;
        self.root.copy_checked(entry, &mut png)?;
        let image = CapturedImage {
            source: entry.source.into(),
            width: entry.width,
            height: entry.height,
            png,
        };
        png_header(&image)?;
        Ok(image)
    }

    /// Retire a reservation that will not be retried, without deleting unknown files.
    pub fn abandon(&mut self, ticket: &RecentTicket) -> Result<Option<String>, String> {
        self.verify()?;
        let position = self
            .root
            .index
            .pending
            .iter()
            .position(|pending| pending.id == ticket.id && pending.sequence == ticket.sequence)
            .ok_or("近期图片身份已失效。")?;
        let pending = &self.root.index.pending[position];
        if pending.entry.is_none() && regular(&self.root.image_path(&pending.id)?)?.is_some() {
            return Err("待处理截图对应未知文件，未清理。".into());
        }
        let mut next = self.root.index.clone();
        if let Some(entry) = next.pending.remove(position).entry {
            next.garbage.push(entry);
        }
        let warning = self.root.commit(next)?;
        Ok(combine(warning, self.root.cleanup_garbage()))
    }

    /// Remove indexed images only; reuse the verified garbage journal for physical cleanup.
    pub fn remove(&mut self, id: Option<&str>) -> Result<Option<String>, String> {
        self.verify()?;
        if !self.root.index.pending.is_empty() {
            return Err("近期图片正在暂存，请稍后清理。".into());
        }
        if id.is_some_and(|id| !self.root.index.entries.iter().any(|entry| entry.id == id)) {
            return Err("近期图片不存在或已被淘汰。".into());
        }
        let mut next = self.root.index.clone();
        for entry in &self.root.index.entries {
            if id.is_none_or(|id| entry.id == id) {
                self.root.copy_checked(entry, &mut std::io::sink())?;
                next.garbage.push(entry.clone());
            }
        }
        next.entries
            .retain(|entry| id.is_some_and(|id| entry.id != id));
        let warning = self.root.commit(next)?;
        Ok(combine(warning, self.root.cleanup_garbage()))
    }

    /// Persist the setting before publishing the reduced index; errors leave old images intact.
    pub fn resize_with(
        &mut self,
        maximum: u16,
        persist: impl FnOnce() -> Result<(), String>,
    ) -> Result<Option<String>, String> {
        let maximum = limit(maximum)?;
        self.verify()?;
        let count = self.root.index.entries.len().saturating_sub(maximum);
        for entry in self.root.index.entries.iter().take(count) {
            self.root.copy_checked(entry, &mut std::io::sink())?;
        }
        persist()?;
        let mut next = self.root.index.clone();
        for _ in 0..count {
            next.garbage.push(next.entries.remove(0));
        }
        let warning = match self.root.commit(next) {
            Ok(warning) => warning,
            Err(error) => return Ok(Some(format!("设置已保存，但近期图片尚未缩容：{error}"))),
        };
        Ok(combine(warning, self.root.cleanup_garbage()))
    }

    /// Publish a verified destination before the callback commits its path in settings.
    pub fn migrate(
        &mut self,
        target: PathBuf,
        persist: impl FnOnce(&Path) -> Result<(), String>,
    ) -> Result<Option<String>, String> {
        self.verify()?;
        if !self.root.index.pending.is_empty() {
            return Err("近期图片正在暂存，请完成后再更改目录。".into());
        }
        let target = canonical_target(&target)?;
        if target == self.root.path {
            persist(&self.root.path)?;
            return Ok(None);
        }
        if let Ok(existing) = fs::symlink_metadata(&target) {
            if existing.is_dir() && same_identity(&self.root.identity, &existing) {
                persist(&self.root.path)?;
                return Ok(None);
            }
        }
        if let Some(previous) = read_migration(&self.migration_path())? {
            if !previous.complete
                && (previous.source != self.root.path || previous.target != target)
            {
                return Err("上次迁移尚未核实，不能覆盖其恢复记录。".into());
            }
        }
        let (mut destination, destination_warning) = Root::open(&target)?;
        if destination_warning.is_some()
            || !destination.index.pending.is_empty()
            || !destination.index.garbage.is_empty()
        {
            return Err("目标目录存在未完成的近期图片操作，请先处理。".into());
        }
        destination.ensure_owned_contents()?;
        let source_entries = self.root.index.entries.clone();
        if !destination.index.entries.is_empty() && destination.index.entries != source_entries {
            return Err("目标目录已有不同的近期图片，未覆盖。".into());
        }
        for entry in &source_entries {
            self.root.copy_checked(entry, &mut std::io::sink())?;
        }
        let mut warning = None;
        if destination.index.entries.is_empty() && !source_entries.is_empty() {
            let mut staged = destination.index.clone();
            staged.next_sequence = self.root.index.next_sequence;
            staged.pending = source_entries
                .iter()
                .map(|entry| Pending {
                    id: entry.id.clone(),
                    sequence: entry.sequence,
                    entry: Some(entry.clone()),
                })
                .collect();
            warning = combine(warning, destination.commit(staged)?);
            for entry in &source_entries {
                let path = destination.image_path(&entry.id)?;
                save_using(&path, false, |file| self.root.copy_checked(entry, file))?;
            }
            let mut published = destination.index.clone();
            published.entries = source_entries;
            published.pending.clear();
            warning = combine(warning, destination.commit(published)?);
        } else if destination.index.next_sequence < self.root.index.next_sequence {
            let mut updated = destination.index.clone();
            updated.next_sequence = self.root.index.next_sequence;
            warning = combine(warning, destination.commit(updated)?);
        }
        Ok(combine(
            warning,
            self.finish_migration(destination, persist)?,
        ))
    }

    fn finish_migration(
        &mut self,
        destination: Root,
        persist: impl FnOnce(&Path) -> Result<(), String>,
    ) -> Result<Option<String>, String> {
        for entry in &destination.index.entries {
            destination.copy_checked(entry, &mut std::io::sink())?;
        }
        self.verify()?;
        let mut record = MigrationRecord {
            format: MIGRATION_FORMAT.into(),
            source: self.root.path.clone(),
            target: destination.path.clone(),
            complete: false,
        };
        let mut warning = self.write_migration(&record)?;
        persist(&destination.path)
            .map_err(|error| format!("设置未切换，原历史保留；目标副本可能残留：{error}"))?;
        let mut old = std::mem::replace(&mut self.root, destination);
        let mut retired = old.index.clone();
        retired.garbage.append(&mut retired.entries);
        let retired_warning = match old.commit(retired) {
            Ok(warning) => warning,
            Err(error) => {
                return Ok(combine(
                    warning,
                    Some(format!("目录已切换，旧副本未清理：{error}")),
                ))
            }
        };
        let cleanup_warning = combine(retired_warning, old.cleanup_garbage());
        if cleanup_warning.is_none() {
            record.complete = true;
            let final_warning = match self.write_migration(&record) {
                Ok(result) => result,
                Err(error) => Some(format!("目录已切换，迁移记录未完成：{error}")),
            };
            warning = combine(warning, final_warning);
        }
        Ok(combine(warning, cleanup_warning))
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::output::encode_preview;
    use std::{cell::Cell, process::Command};

    fn image(value: u8) -> CapturedImage {
        encode_preview(CaptureSource::Region, 1, 1, vec![value, 2, 3, 255], 0).unwrap()
    }

    fn store(base: &Path) -> RecentStore {
        RecentStore::open(
            base.join("recent"),
            base.join("settings").join("recent.lock"),
        )
        .unwrap()
    }

    fn add(store: &mut RecentStore, value: u8, max: u16) -> RecentEntry {
        let ticket = store.reserve().unwrap();
        store
            .insert(&ticket, 1234, &image(value), max)
            .unwrap()
            .entry
    }

    #[test]
    fn retains_newest_and_restarts_with_stable_sequence() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let entries: Vec<_> = (0..11).map(|value| add(&mut history, value, 10)).collect();
        let list = history.list().unwrap();
        assert_eq!(list.len(), 10);
        assert_eq!(list.first().unwrap().id, entries[10].id);
        assert!(!history.contains_valid(&entries[0].id).unwrap());
        let old_exists = history.root.image_path(&entries[0].id).unwrap().exists();
        assert_eq!(
            old_exists,
            history
                .root
                .index
                .garbage
                .iter()
                .any(|item| item.id == entries[0].id)
        );
        assert_eq!(history.load(&entries[4].id).unwrap().png, image(4).png);
        let retained = MAX_SESSION_BYTES - entries[4].bytes;
        assert!(history.load_reserved(&entries[4].id, retained).is_err());
        assert_eq!(
            history
                .load_png_reserved(&entries[4].id, retained)
                .unwrap()
                .png,
            image(4).png
        );
        assert!(history
            .load_png_reserved(&entries[4].id, retained + 1)
            .is_err());
        assert!(history
            .load_reserved(&entries[4].id, MAX_SESSION_BYTES)
            .is_err());
        drop(history);
        let mut reopened = store(dir.path());
        assert_eq!(reopened.list().unwrap(), list);
        let next = reopened.reserve().unwrap();
        assert!(next.sequence > entries[10].sequence);
        reopened.abandon(&next).unwrap();
    }

    #[test]
    fn removing_one_or_all_images_preserves_foreign_files_and_survives_restart() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let first = add(&mut history, 1, 10);
        let second = add(&mut history, 2, 10);
        let foreign = history.directory().join("personal.png");
        fs::write(&foreign, b"keep").unwrap();
        assert!(history.remove(Some("../personal")).is_err());
        assert!(history
            .snapshot_entry_check(first.id.clone())
            .unwrap()
            .verify()
            .unwrap());
        let removed_check = history.snapshot_entry_check(first.id.clone()).unwrap();
        let warning = history.remove(Some(&first.id)).unwrap();
        assert!(!removed_check.matches_store(&history));
        assert!(removed_check.verify().is_err());
        drop(removed_check);
        assert!(!history.contains_valid(&first.id).unwrap());
        assert_eq!(history.list().unwrap(), vec![second.clone()]);
        if std::env::var_os("PINORA_EXPECT_CLEANUP_COMPLETE").is_some() {
            assert!(warning.is_none(), "{warning:?}");
        }
        if warning.is_none() {
            assert!(!history.root.image_path(&first.id).unwrap().exists());
        }
        assert_eq!(history.load(&second.id).unwrap().png, image(2).png);
        let warning = history.remove(None).unwrap();
        assert!(history.list().unwrap().is_empty());
        if std::env::var_os("PINORA_EXPECT_CLEANUP_COMPLETE").is_some() {
            assert!(warning.is_none(), "{warning:?}");
        }
        if warning.is_none() {
            assert!(!history.root.image_path(&second.id).unwrap().exists());
        }
        assert_eq!(fs::read(&foreign).unwrap(), b"keep");
        drop(history);
        assert!(store(dir.path()).list().unwrap().is_empty());
    }

    #[test]
    fn cleanup_rejects_changed_images_and_pending_archives_without_changing_the_index() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let entry = add(&mut history, 1, 10);
        let pending = history.reserve().unwrap();
        assert!(history.remove(None).is_err());
        assert_eq!(history.list().unwrap(), vec![entry.clone()]);
        history.abandon(&pending).unwrap();
        let path = history.root.image_path(&entry.id).unwrap();
        fs::write(&path, b"foreign replacement").unwrap();
        assert!(history.remove(Some(&entry.id)).is_err());
        assert_eq!(history.list().unwrap(), vec![entry]);
        assert_eq!(fs::read(path).unwrap(), b"foreign replacement");
    }

    #[test]
    fn old_retry_never_evicts_a_newer_capture() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let old = history.reserve().unwrap();
        let new = history.reserve().unwrap();
        history.insert(&new, 10, &image(2), 1).unwrap();
        assert!(history.insert(&old, 20, &image(1), 1).is_err());
        history.abandon(&old).unwrap();
        assert_eq!(history.list().unwrap()[0].id, new.id);
    }

    #[test]
    fn resize_is_transactional_and_preserves_changed_files() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let first = add(&mut history, 1, 2);
        let second = add(&mut history, 2, 2);
        let first_path = history.root.image_path(&first.id).unwrap();
        assert!(history
            .resize_with(1, || Err("settings write failed".into()))
            .is_err());
        assert!(first_path.exists());
        assert_eq!(history.list().unwrap().len(), 2);
        let called = Cell::new(false);
        let warning = history
            .resize_with(1, || {
                called.set(true);
                Ok(())
            })
            .unwrap();
        assert!(called.get());
        assert_eq!(first_path.exists(), warning.is_some());
        assert_eq!(history.list().unwrap()[0].id, second.id);
    }

    #[test]
    fn file_corruption_and_index_corruption_do_not_delete_other_data() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let first = add(&mut history, 1, 2);
        let second = add(&mut history, 2, 2);
        let first_path = history.root.image_path(&first.id).unwrap();
        let mut corrupt = fs::read(&first_path).unwrap();
        let offset = corrupt.len() - 8;
        corrupt[offset] ^= 1;
        fs::write(&first_path, &corrupt).unwrap();
        let called = Cell::new(false);
        assert!(history.contains_valid(&first.id).is_err());
        assert!(history
            .resize_with(1, || {
                called.set(true);
                Ok(())
            })
            .is_err());
        assert!(!called.get());
        assert_eq!(fs::read(&first_path).unwrap(), corrupt);
        let second_path = history.root.image_path(&second.id).unwrap();
        drop(history);
        fs::write(dir.path().join("recent").join(INDEX), b"not an index").unwrap();
        assert!(RecentStore::open(
            dir.path().join("recent"),
            dir.path().join("settings/recent.lock")
        )
        .is_err());
        assert!(first_path.exists());
        assert!(second_path.exists());
    }

    #[cfg(unix)]
    #[test]
    fn symlink_replacement_cannot_remove_an_unrelated_file() {
        use std::os::unix::fs::symlink;
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let first = add(&mut history, 1, 2);
        add(&mut history, 2, 2);
        let path = history.root.image_path(&first.id).unwrap();
        let foreign = dir.path().join("foreign.png");
        fs::write(&foreign, b"keep me").unwrap();
        fs::remove_file(&path).unwrap();
        symlink(&foreign, &path).unwrap();
        assert!(history.resize_with(1, || Ok(())).is_err());
        assert_eq!(fs::read(&foreign).unwrap(), b"keep me");
        assert!(fs::symlink_metadata(path).unwrap().file_type().is_symlink());
    }

    #[test]
    fn hard_linked_image_is_preserved_with_warning() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let first = add(&mut history, 1, 2);
        add(&mut history, 2, 2);
        let original = history.root.image_path(&first.id).unwrap();
        let other = dir.path().join("formal-save.png");
        fs::hard_link(&original, &other).unwrap();
        let warning = history.resize_with(1, || Ok(())).unwrap();
        assert!(warning.is_some());
        assert_eq!(fs::read(&other).unwrap(), image(1).png);
        assert!(original.exists());
    }

    #[cfg(unix)]
    #[test]
    fn retirement_quarantine_is_private_even_with_a_permissive_umask() {
        use std::os::unix::fs::PermissionsExt;
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let first = add(&mut history, 1, 2);
        add(&mut history, 2, 2);
        let old_path = history.root.image_path(&first.id).unwrap();
        let warning = history.resize_with(1, || Ok(())).unwrap();
        if warning.is_some() {
            let entry = &history.root.index.garbage[0];
            let name = entry.quarantine.as_ref().expect("quarantine was journaled");
            let mode = fs::symlink_metadata(history.root.path.join(name))
                .unwrap()
                .permissions()
                .mode();
            assert_eq!(mode & 0o077, 0);
            assert!(old_path.exists());
        } else {
            assert!(!old_path.exists());
        }
    }

    #[test]
    fn changed_isolated_file_is_never_removed() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let entry = add(&mut history, 1, 2);
        let source = history.root.image_path(&entry.id).unwrap();
        let isolated_dir = history
            .root
            .path
            .join(format!("{RETIRE_PREFIX}1234567890abcdef"));
        fs::create_dir(&isolated_dir).unwrap();
        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            fs::set_permissions(&isolated_dir, fs::Permissions::from_mode(0o700)).unwrap();
        }
        let isolated = isolated_dir.join("image.png");
        fs::rename(source, &isolated).unwrap();
        fs::write(&isolated, b"replacement data").unwrap();
        let mut index = history.root.index.clone();
        let mut retired = index.entries.remove(0);
        retired.quarantine = Some(isolated_dir.file_name().unwrap().to_str().unwrap().into());
        index.garbage.push(retired);
        history.root.commit(index).unwrap();
        assert!(history.root.cleanup_garbage().is_some());
        assert_eq!(fs::read(isolated).unwrap(), b"replacement data");
    }

    #[test]
    fn restart_recovers_committed_eviction_and_interrupted_write() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let first = add(&mut history, 1, 3);
        let second = add(&mut history, 2, 3);
        let first_path = history.root.image_path(&first.id).unwrap();
        let second_path = history.root.image_path(&second.id).unwrap();
        let mut interrupted = history.root.index.clone();
        interrupted.garbage.push(interrupted.entries.remove(0));
        let staged = interrupted.entries.remove(0);
        interrupted.pending.push(Pending {
            id: staged.id.clone(),
            sequence: staged.sequence,
            entry: Some(staged),
        });
        history.root.commit(interrupted).unwrap();
        drop(history);
        let mut reopened = store(dir.path());
        assert!(reopened.list().unwrap().is_empty());
        if reopened.take_warning().is_some() {
            assert!(first_path.exists() || second_path.exists());
        } else {
            assert!(!first_path.exists());
            assert!(!second_path.exists());
        }
        assert!(reopened.root.index.pending.is_empty());
        assert_eq!(
            reopened.root.index.garbage.is_empty(),
            !first_path.exists() && !second_path.exists()
        );
    }

    #[test]
    fn replaced_pending_file_stops_recovery_without_removing_it() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let item = add(&mut history, 1, 1);
        let path = history.root.image_path(&item.id).unwrap();
        let mut staged = history.root.index.clone();
        let entry = staged.entries.remove(0);
        staged.pending.push(Pending {
            id: entry.id.clone(),
            sequence: entry.sequence,
            entry: Some(entry),
        });
        history.root.commit(staged).unwrap();
        fs::write(&path, b"not our screenshot").unwrap();
        drop(history);
        assert!(RecentStore::open(
            dir.path().join("recent"),
            dir.path().join("settings/recent.lock")
        )
        .is_err());
        assert_eq!(fs::read(path).unwrap(), b"not our screenshot");
    }

    #[test]
    fn migration_preserves_order_and_recovers_failed_commit() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let entries: Vec<_> = (0..12).map(|value| add(&mut history, value, 20)).collect();
        let old = history.directory().to_owned();
        fs::write(old.join("foreign.txt"), b"keep").unwrap();
        let target = dir.path().join("chosen");
        assert!(history
            .migrate(target.clone(), |_| Err("settings failed".into()))
            .is_err());
        assert_eq!(history.directory(), old);
        assert_eq!(history.list().unwrap().len(), 12);
        let expected = target.clone();
        let warning = history
            .migrate(target.clone(), |path| {
                assert_eq!(path, expected);
                Ok(())
            })
            .unwrap();
        assert_eq!(history.directory(), target);
        assert_eq!(history.list().unwrap().len(), 12);
        assert_eq!(history.load(&entries[3].id).unwrap().png, image(3).png);
        assert_eq!(fs::read(old.join("foreign.txt")).unwrap(), b"keep");
        assert_eq!(
            old.join(format!("{}.png", entries[3].id)).exists(),
            warning.is_some()
        );
    }

    #[test]
    fn migration_does_not_overwrite_an_unknown_directory() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let entry = add(&mut history, 1, 10);
        let target = dir.path().join("chosen");
        fs::create_dir(&target).unwrap();
        fs::write(target.join("other.txt"), b"keep").unwrap();
        assert!(history.migrate(target.clone(), |_| Ok(())).is_err());
        assert_eq!(fs::read(target.join("other.txt")).unwrap(), b"keep");
        assert!(history.contains_valid(&entry.id).unwrap());
    }

    #[test]
    fn migration_to_same_directory_still_persists_the_setting() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let current = history.directory().to_owned();
        let called = Cell::new(false);
        history
            .migrate(current.clone(), |path| {
                assert_eq!(path, current);
                called.set(true);
                Ok(())
            })
            .unwrap();
        assert!(called.get());
    }

    #[test]
    fn restart_after_migration_commit_reports_retained_old_copy() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let entry = add(&mut history, 7, 10);
        let source = history.directory().to_owned();
        let target = dir.path().join("target");
        let saved_path = dir.path().join("settings").join("saved-path");
        let interrupted = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            let _ = history.migrate(target.clone(), |path| {
                fs::write(&saved_path, path.to_string_lossy().as_bytes()).unwrap();
                panic!("simulate process exit after saving the new directory");
            });
        }));
        assert!(interrupted.is_err());
        assert_eq!(
            fs::read_to_string(saved_path).unwrap(),
            target.to_string_lossy()
        );
        drop(history);
        let mut reopened =
            RecentStore::open(target, dir.path().join("settings/recent.lock")).unwrap();
        let warning = reopened.take_warning().unwrap();
        assert!(warning.contains(source.to_str().unwrap()));
        assert!(warning.contains("可能仍有副本"));
        assert_eq!(reopened.load(&entry.id).unwrap().png, image(7).png);
        assert_eq!(
            fs::read(source.join(format!("{}.png", entry.id))).unwrap(),
            image(7).png
        );
    }

    #[test]
    fn destination_lock_prevents_migration_from_another_profile() {
        let dir = tempfile::tempdir().unwrap();
        let mut source = store(dir.path());
        add(&mut source, 1, 10);
        let target = dir.path().join("target");
        let _other = RecentStore::open(target.clone(), dir.path().join("other.lock")).unwrap();
        let called = Cell::new(false);
        assert!(source
            .migrate(target, |_| {
                called.set(true);
                Ok(())
            })
            .is_err());
        assert!(!called.get());
        assert_eq!(source.list().unwrap().len(), 1);
    }

    #[test]
    fn changed_source_after_migration_commit_is_not_deleted() {
        let dir = tempfile::tempdir().unwrap();
        let mut history = store(dir.path());
        let entry = add(&mut history, 1, 10);
        let old_path = history.root.image_path(&entry.id).unwrap();
        let result = history
            .migrate(dir.path().join("chosen"), |_| {
                fs::write(&old_path, b"external replacement").unwrap();
                Ok(())
            })
            .unwrap();
        assert!(result.is_some());
        assert_eq!(fs::read(old_path).unwrap(), b"external replacement");
        assert!(history.contains_valid(&entry.id).unwrap());
    }

    #[test]
    fn lock_child() {
        let Ok(base) = std::env::var("PINORA_RECENT_LOCK_TEST") else {
            return;
        };
        let should_fail = std::env::var("PINORA_RECENT_LOCK_FAIL").unwrap() == "1";
        let base = PathBuf::from(base);
        let result = RecentStore::open(base.join("recent"), base.join("settings/recent.lock"));
        assert_eq!(result.is_err(), should_fail);
    }

    #[test]
    fn cross_process_lock_releases_on_exit() {
        let dir = tempfile::tempdir().unwrap();
        let history = store(dir.path());
        let child = |locked| {
            Command::new(std::env::current_exe().unwrap())
                .args(["--exact", "recent::tests::lock_child"])
                .env("PINORA_RECENT_LOCK_TEST", dir.path())
                .env("PINORA_RECENT_LOCK_FAIL", if locked { "1" } else { "0" })
                .status()
                .unwrap()
        };
        assert!(child(true).success());
        drop(history);
        assert!(child(false).success());
    }

    #[test]
    fn lock_holder_child() {
        let Ok(base) = std::env::var("PINORA_RECENT_HOLDER") else {
            return;
        };
        let base = PathBuf::from(base);
        let _history = store(&base);
        fs::write(base.join("holder-ready"), b"ready").unwrap();
        loop {
            std::thread::sleep(std::time::Duration::from_secs(1));
        }
    }

    #[test]
    fn killed_process_releases_its_lock() {
        use std::process::Stdio;
        let dir = tempfile::tempdir().unwrap();
        drop(store(dir.path()));
        let mut child = Command::new(std::env::current_exe().unwrap())
            .args(["--exact", "recent::tests::lock_holder_child"])
            .env("PINORA_RECENT_HOLDER", dir.path())
            .stdout(Stdio::null())
            .stderr(Stdio::null())
            .spawn()
            .unwrap();
        for _ in 0..500 {
            if dir.path().join("holder-ready").exists() {
                break;
            }
            if child.try_wait().unwrap().is_some() {
                break;
            }
            std::thread::sleep(std::time::Duration::from_millis(20));
        }
        let ready = dir.path().join("holder-ready").exists();
        let blocked = RecentStore::open(
            dir.path().join("recent"),
            dir.path().join("settings/recent.lock"),
        )
        .is_err();
        let _ = child.kill();
        let _ = child.wait();
        assert!(ready && blocked);
        assert!(RecentStore::open(
            dir.path().join("recent"),
            dir.path().join("settings/recent.lock")
        )
        .is_ok());
    }
}
