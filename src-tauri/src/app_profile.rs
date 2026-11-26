use std::{
    fs::{self, Metadata},
    io::{self, ErrorKind},
    path::Path,
};

pub const LEGACY_PROFILE_DIRECTORY: &str = "uk.knowsky.pinora";

fn metadata(path: &Path) -> io::Result<Option<Metadata>> {
    match fs::symlink_metadata(path) {
        Ok(metadata) => Ok(Some(metadata)),
        Err(error) if error.kind() == ErrorKind::NotFound => Ok(None),
        Err(error) => Err(error),
    }
}

fn ordinary(metadata: &Metadata) -> bool {
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x0400;
        if metadata.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT != 0 {
            return false;
        }
    }
    !metadata.file_type().is_symlink()
}

pub fn move_entry(legacy: &Path, profile: &Path, name: &str) -> io::Result<()> {
    let move_entry = || {
        let source = legacy.join(name);
        let destination = profile.join(name);
        let Some(entry) = metadata(&source)? else {
            return Ok(());
        };
        if metadata(&destination)?.is_some() {
            return Ok(());
        }
        for directory in [legacy, profile] {
            if let Some(parent) = metadata(directory)? {
                if !parent.is_dir() || !ordinary(&parent) {
                    return Err(io::Error::other("数据目录不可用或为链接。"));
                }
            }
        }
        if !ordinary(&entry) {
            return Err(io::Error::other("旧数据为文件系统链接。"));
        }
        fs::create_dir_all(profile)?;
        if entry.is_dir() {
            fs::rename(source, destination)
        } else if entry.is_file() {
            // Creating the second name fails if another writer has populated the target.
            fs::hard_link(&source, destination)?;
            fs::remove_file(source)
        } else {
            Err(io::Error::other("旧数据类型不受支持。"))
        }
    };
    move_entry().map_err(|error| {
        io::Error::new(
            error.kind(),
            format!("无法迁移 Pinora 数据 {name}：{error}"),
        )
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn migrate_owned_entries_and_keep_both_on_conflict() {
        let base = std::env::temp_dir().join(format!(
            "pinora-profile-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        ));
        let legacy = base.join(LEGACY_PROFILE_DIRECTORY);
        let profile = base.join("com.knowsky404.pinora");
        fs::create_dir_all(legacy.join("recent")).unwrap();
        fs::write(legacy.join(".instance.lock"), b"").unwrap();
        fs::write(legacy.join("ocr-profiles.json"), b"legacy index").unwrap();
        fs::write(legacy.join("settings.json"), b"legacy preferences").unwrap();
        fs::write(legacy.join("recent/index.json"), b"legacy recent").unwrap();
        fs::create_dir(&profile).unwrap();
        fs::write(profile.join("settings.json"), b"new preferences").unwrap();

        for _ in 0..2 {
            for file in ["ocr-profiles.json", "settings.json", "recent", "logs"] {
                move_entry(&legacy, &profile, file).unwrap();
            }
        }

        assert_eq!(
            fs::read(profile.join("settings.json")).unwrap(),
            b"new preferences"
        );
        assert_eq!(
            fs::read(legacy.join("settings.json")).unwrap(),
            b"legacy preferences"
        );
        assert_eq!(
            fs::read(profile.join("ocr-profiles.json")).unwrap(),
            b"legacy index"
        );
        assert_eq!(
            fs::read(profile.join("recent/index.json")).unwrap(),
            b"legacy recent"
        );
        assert!(!legacy.join("ocr-profiles.json").exists());
        assert!(!legacy.join("recent").exists());
        assert!(legacy.join(".instance.lock").is_file());
        fs::remove_dir_all(base).unwrap();
    }
}
