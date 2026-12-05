use std::{
    fs::{self, File},
    io::{ErrorKind, Write},
    path::{Path, PathBuf},
};

use super::{
    decode_captured_pixels_reserved, encode, suggested_name, CapturedImage, OutputEncoding,
    OutputFormat,
};

const FOLDER: &str = "Pinora";
const MAX_NAMES: usize = 1000;

pub fn quick_save(
    downloads: &Path,
    timestamp: &str,
    encoding: OutputEncoding,
    image: &CapturedImage,
    retained: u64,
) -> Result<PathBuf, String> {
    let name = suggested_name(timestamp, encoding.format)?;
    let (stem, extension) = name.split_once('.').ok_or("保存文件名无效。")?;
    let names = std::iter::once(name.clone())
        .chain((1..MAX_NAMES).map(|index| format!("{stem}-{index}.{extension}")));
    let root = fs::canonicalize(downloads).map_err(|error| error.to_string())?;
    let name = save_exclusive(&root, names, |file| match encoding.format {
        OutputFormat::Png => file
            .write_all(&image.png)
            .map_err(|error| error.to_string()),
        OutputFormat::Jpeg | OutputFormat::Webp => {
            let rgba =
                decode_captured_pixels_reserved(&image.png, image.width, image.height, retained)?;
            encode(&rgba, image.width, image.height, encoding, retained, file)
        }
    })?;
    Ok(downloads.join(FOLDER).join(name))
}

#[cfg(unix)]
fn save_exclusive(
    root: &Path,
    names: impl Iterator<Item = String>,
    write: impl FnOnce(&mut File) -> Result<(), String>,
) -> Result<String, String> {
    use std::{
        ffi::{CStr, CString},
        fs::OpenOptions,
        io,
        os::{
            fd::{AsRawFd, FromRawFd},
            unix::fs::OpenOptionsExt,
        },
    };

    fn open_at(directory: &File, name: &CStr, flags: i32, mode: libc::c_uint) -> io::Result<File> {
        // The directory stays open, and O_NOFOLLOW rejects a substituted symbolic link.
        let fd = unsafe { libc::openat(directory.as_raw_fd(), name.as_ptr(), flags, mode) };
        if fd < 0 {
            Err(io::Error::last_os_error())
        } else {
            Ok(unsafe { File::from_raw_fd(fd) })
        }
    }

    struct TemporaryName<'a> {
        directory: &'a File,
        name: CString,
    }

    impl Drop for TemporaryName<'_> {
        fn drop(&mut self) {
            // This name was created exclusively inside the held directory.
            unsafe { libc::unlinkat(self.directory.as_raw_fd(), self.name.as_ptr(), 0) };
        }
    }

    let directory_flags = libc::O_DIRECTORY | libc::O_NOFOLLOW | libc::O_CLOEXEC;
    let root = OpenOptions::new()
        .read(true)
        .custom_flags(directory_flags)
        .open(root)
        .map_err(|error| error.to_string())?;
    let folder = CString::new(FOLDER).expect("output folder is a fixed component");
    // Relative operations keep writes inside the directory even if its path is moved.
    if unsafe { libc::mkdirat(root.as_raw_fd(), folder.as_ptr(), 0o700) } != 0 {
        let error = io::Error::last_os_error();
        if error.kind() != ErrorKind::AlreadyExists {
            return Err(error.to_string());
        }
    }
    let directory = open_at(&root, &folder, directory_flags, 0)
        .map_err(|error| format!("无法打开快速保存目录：{error}"))?;
    let temporary = CString::new(format!(".pinora-{}", uuid::Uuid::new_v4()))
        .expect("UUID contains no null byte");
    let mut file = open_at(
        &directory,
        &temporary,
        libc::O_WRONLY | libc::O_CREAT | libc::O_EXCL | libc::O_CLOEXEC | libc::O_NOFOLLOW,
        0o600,
    )
    .map_err(|error| error.to_string())?;
    let temporary = TemporaryName {
        directory: &directory,
        name: temporary,
    };
    write(&mut file)?;
    file.sync_all().map_err(|error| error.to_string())?;
    for name in names {
        let target = CString::new(name.as_str()).expect("generated name contains no null byte");
        // Hard-link publication is atomic and reports EEXIST for any existing output name.
        let result = unsafe {
            libc::linkat(
                directory.as_raw_fd(),
                temporary.name.as_ptr(),
                directory.as_raw_fd(),
                target.as_ptr(),
                0,
            )
        };
        if result == 0 {
            return Ok(name);
        }
        let error = io::Error::last_os_error();
        if error.kind() != ErrorKind::AlreadyExists {
            return Err(error.to_string());
        }
    }
    Err("快速保存文件名已用尽，请稍后重试。".into())
}

#[cfg(windows)]
fn save_exclusive(
    root: &Path,
    names: impl Iterator<Item = String>,
    write: impl FnOnce(&mut File) -> Result<(), String>,
) -> Result<String, String> {
    use std::{
        fs::OpenOptions,
        os::windows::fs::{MetadataExt, OpenOptionsExt},
    };
    use windows_sys::Win32::Storage::FileSystem::{
        FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_REPARSE_POINT, FILE_FLAG_BACKUP_SEMANTICS,
        FILE_FLAG_OPEN_REPARSE_POINT, FILE_SHARE_READ, FILE_SHARE_WRITE,
    };

    fn lock_directory(path: &Path) -> Result<File, String> {
        let directory = OpenOptions::new()
            .read(true)
            .share_mode(FILE_SHARE_READ | FILE_SHARE_WRITE)
            .custom_flags(FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT)
            .open(path)
            .map_err(|error| error.to_string())?;
        let attributes = directory
            .metadata()
            .map_err(|error| error.to_string())?
            .file_attributes();
        if attributes & FILE_ATTRIBUTE_DIRECTORY == 0
            || attributes & FILE_ATTRIBUTE_REPARSE_POINT != 0
        {
            return Err("快速保存目录必须是普通目录。".into());
        }
        Ok(directory)
    }

    // With delete sharing disabled, the directories cannot be replaced during the operation.
    let _root = lock_directory(root)?;
    let directory = root.join(FOLDER);
    if let Err(error) = fs::create_dir(&directory) {
        if error.kind() != ErrorKind::AlreadyExists {
            return Err(error.to_string());
        }
    }
    let _directory = lock_directory(&directory)?;
    let mut temporary = tempfile::Builder::new()
        .prefix(".pinora-")
        .tempfile_in(&directory)
        .map_err(|error| error.to_string())?;
    write(temporary.as_file_mut())?;
    temporary
        .as_file()
        .sync_all()
        .map_err(|error| error.to_string())?;
    for name in names {
        let target = directory.join(&name);
        match fs::symlink_metadata(&target) {
            Ok(_) => continue,
            Err(error) if error.kind() == ErrorKind::NotFound => {}
            Err(error) => return Err(error.to_string()),
        }
        match temporary.persist_noclobber(&target) {
            Ok(_) => return Ok(name),
            Err(error) if error.error.kind() == ErrorKind::AlreadyExists => temporary = error.file,
            Err(error) => return Err(error.error.to_string()),
        }
    }
    Err("快速保存文件名已用尽，请稍后重试。".into())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{capture::CaptureSource, output::encode_preview};

    #[test]
    fn quick_save_preserves_pixels_and_uses_unique_names() {
        let downloads = tempfile::tempdir().unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        let save = |format: OutputFormat| {
            quick_save(downloads.path(), "20261205100102", format.into(), &image, 0).unwrap()
        };
        let first = save(OutputFormat::Png);
        let second = save(OutputFormat::Png);
        assert_eq!(
            first,
            downloads.path().join("Pinora/Pinora_20261205100102.png")
        );
        assert_eq!(
            second,
            downloads.path().join("Pinora/Pinora_20261205100102-1.png")
        );
        assert_eq!(fs::read(first).unwrap(), image.png);
        assert_eq!(fs::read(second).unwrap(), image.png);
        let jpeg = fs::read(save(OutputFormat::Jpeg)).unwrap();
        assert_eq!(
            image::guess_format(&jpeg).unwrap(),
            image::ImageFormat::Jpeg
        );
        let webp = save(OutputFormat::Webp);
        assert_eq!(
            webp.extension().and_then(|value| value.to_str()),
            Some("webp")
        );
        let webp = image::open(webp).unwrap().into_rgba8();
        assert_eq!(webp.as_raw(), &[1, 2, 3, 4]);
        assert_eq!(
            fs::read_dir(downloads.path().join(FOLDER)).unwrap().count(),
            4
        );
    }

    #[test]
    fn quick_save_applies_preferred_jpeg_quality() {
        let downloads = tempfile::tempdir().unwrap();
        let rgba = [40, 90, 210, 255, 240, 120, 40, 255].repeat(32);
        let image = encode_preview(CaptureSource::Desktop, 8, 8, rgba, 0).unwrap();
        let save = |quality| {
            let encoding = OutputEncoding {
                format: OutputFormat::Jpeg,
                jpeg_quality: super::super::JpegQuality::try_from(quality).unwrap(),
            };
            fs::read(quick_save(downloads.path(), "20261205100102", encoding, &image, 0).unwrap())
                .unwrap()
        };
        assert_ne!(save(15), save(95));
    }

    #[cfg(unix)]
    #[test]
    fn quick_save_refuses_a_symlink_at_the_output_directory() {
        let downloads = tempfile::tempdir().unwrap();
        let unrelated = tempfile::tempdir().unwrap();
        std::os::unix::fs::symlink(unrelated.path(), downloads.path().join(FOLDER)).unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        assert!(quick_save(
            downloads.path(),
            "20261205100102",
            OutputFormat::Png.into(),
            &image,
            0
        )
        .is_err());
        assert_eq!(fs::read_dir(unrelated.path()).unwrap().count(), 0);
    }
}
