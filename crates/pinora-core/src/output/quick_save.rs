use std::{
    ffi::OsString,
    fs::{self, File},
    io::{ErrorKind, Write},
    path::{Component, Path, PathBuf},
};

use super::{
    encode, prepare_export_pixels, CapturedImage, ExportStyle, OutputEncoding, OutputFormat,
    OutputNameTemplate, DEFAULT_NAME_TEMPLATE,
};

const FOLDER: &str = "Pinora";
const MAX_NAMES: usize = 1000;
const MAX_EXPANDED_DIRECTORY_BYTES: usize = 128 * 1024;
const INVALID_VARIABLE_NAME: &str = "快速保存路径模板中的环境变量名称无效。";

enum DirectoryPart<'a> {
    Literal(&'a str),
    Variable(&'a str),
}

fn variable_start(byte: u8) -> bool {
    byte.is_ascii_alphabetic() || byte == b'_'
}

fn variable_byte(byte: u8) -> bool {
    variable_start(byte) || byte.is_ascii_digit()
}

fn visit_directory_pattern(
    pattern: &str,
    mut visit: impl FnMut(DirectoryPart<'_>) -> Result<(), String>,
) -> Result<(), String> {
    if pattern.is_empty() || pattern.contains('\0') {
        return Err("快速保存路径模板不能为空或包含空字符。".into());
    }
    let mut rest = pattern;
    while let Some(offset) = rest.find(['%', '$']) {
        visit(DirectoryPart::Literal(&rest[..offset]))?;
        let marker = &rest[offset..offset + 1];
        rest = &rest[offset + 1..];
        if let Some(after_escape) = rest.strip_prefix(marker) {
            visit(DirectoryPart::Literal(marker))?;
            rest = after_escape;
            continue;
        }
        let (name, after_variable) = if marker == "%" {
            rest.split_once('%')
                .ok_or("快速保存路径模板中的 % 变量未闭合。")?
        } else if let Some(braced) = rest.strip_prefix('{') {
            braced
                .split_once('}')
                .ok_or("快速保存路径模板中的 ${} 变量未闭合。")?
        } else {
            if !rest.as_bytes().first().copied().is_some_and(variable_start) {
                return Err(INVALID_VARIABLE_NAME.into());
            }
            let length = rest.bytes().take_while(|&byte| variable_byte(byte)).count();
            rest.split_at(length)
        };
        if name.is_empty() || name.contains('=') {
            return Err(INVALID_VARIABLE_NAME.into());
        }
        visit(DirectoryPart::Variable(name))?;
        rest = after_variable;
    }
    visit(DirectoryPart::Literal(rest))
}

/// Check directory template syntax without reading environment values or the filesystem.
pub fn validate_quick_save_directory_pattern(pattern: &str) -> Result<(), String> {
    visit_directory_pattern(pattern, |_| Ok(()))
}

fn append_directory_part(expanded: &mut String, part: &str) -> Result<(), String> {
    if expanded
        .len()
        .checked_add(part.len())
        .is_none_or(|length| length > MAX_EXPANDED_DIRECTORY_BYTES)
    {
        return Err("展开后的快速保存路径过长。".into());
    }
    expanded.push_str(part);
    Ok(())
}

/// Expand only the named variables; their values are inserted verbatim.
pub fn expand_quick_save_directory_pattern(
    pattern: &str,
    mut lookup: impl FnMut(&str) -> Option<OsString>,
) -> Result<PathBuf, String> {
    let mut expanded = String::new();
    visit_directory_pattern(pattern, |part| match part {
        DirectoryPart::Literal(literal) => append_directory_part(&mut expanded, literal),
        DirectoryPart::Variable(name) => {
            let shown_name = name.escape_debug();
            let value = lookup(name).ok_or_else(|| format!("未设置环境变量 {shown_name}。"))?;
            let value = value
                .into_string()
                .map_err(|_| format!("环境变量 {shown_name} 不是有效的 Unicode 文本。"))?;
            if value.is_empty() {
                return Err(format!("环境变量 {shown_name} 的值为空。"));
            }
            if value.contains('\0') {
                return Err(format!("环境变量 {shown_name} 的值包含空字符。"));
            }
            append_directory_part(&mut expanded, &value)
        }
    })?;
    let path = PathBuf::from(expanded);
    if !path.is_absolute()
        && (path.has_root() || matches!(path.components().next(), Some(Component::Prefix(_))))
    {
        return Err("快速保存目录必须是完整的绝对路径或相对路径。".into());
    }
    Ok(path)
}

pub enum QuickSaveDirectory<'a> {
    Downloads(&'a Path),
    Configured(&'a Path),
    /// An existing directory resolved from a saved user template.
    ResolvedPattern(&'a Path),
}

pub fn quick_save(
    downloads: &Path,
    timestamp: &str,
    encoding: OutputEncoding,
    image: &CapturedImage,
    retained: u64,
) -> Result<PathBuf, String> {
    quick_save_named(
        QuickSaveDirectory::Downloads(downloads),
        timestamp,
        encoding,
        image,
        retained,
        None,
    )
}

/// Save directly to an existing absolute directory selected by the user.
pub fn quick_save_to_directory(
    directory: &Path,
    timestamp: &str,
    encoding: OutputEncoding,
    image: &CapturedImage,
    retained: u64,
) -> Result<PathBuf, String> {
    quick_save_named(
        QuickSaveDirectory::Configured(directory),
        timestamp,
        encoding,
        image,
        retained,
        None,
    )
}

pub fn quick_save_named(
    directory: QuickSaveDirectory<'_>,
    timestamp: &str,
    encoding: OutputEncoding,
    image: &CapturedImage,
    retained: u64,
    template: Option<&str>,
) -> Result<PathBuf, String> {
    quick_save_styled(directory, timestamp, encoding, image, retained, template, 0)
}

pub fn quick_save_styled(
    directory: QuickSaveDirectory<'_>,
    timestamp: &str,
    encoding: OutputEncoding,
    image: &CapturedImage,
    retained: u64,
    template: Option<&str>,
    corner_radius: u16,
) -> Result<PathBuf, String> {
    quick_save_export(
        directory,
        timestamp,
        encoding,
        image,
        retained,
        template,
        &ExportStyle {
            corner_radius,
            ..ExportStyle::default()
        },
    )
}

pub fn quick_save_export(
    directory: QuickSaveDirectory<'_>,
    timestamp: &str,
    encoding: OutputEncoding,
    image: &CapturedImage,
    retained: u64,
    template: Option<&str>,
    style: &ExportStyle,
) -> Result<PathBuf, String> {
    style.border.validate()?;
    style.shadow.validate()?;
    let redact_directory = matches!(directory, QuickSaveDirectory::ResolvedPattern(_));
    let (root, output_directory, create_pinora_folder) = match directory {
        QuickSaveDirectory::Downloads(downloads) => (
            fs::canonicalize(downloads).map_err(|error| error.to_string())?,
            downloads.join(FOLDER),
            true,
        ),
        QuickSaveDirectory::Configured(directory)
        | QuickSaveDirectory::ResolvedPattern(directory) => {
            if !directory.is_absolute() {
                return Err("快速保存目录必须是绝对路径。".into());
            }
            // Strip trailing separators and `.` so the final directory is checked for links.
            let directory: PathBuf = directory.components().collect();
            (directory.clone(), directory, false)
        }
    };
    let pattern = OutputNameTemplate::parse(template.unwrap_or(DEFAULT_NAME_TEMPLATE))?;
    let stem = pattern.render_stem(timestamp, 1)?;
    let extension = encoding.format.extensions()[0];
    let sequence = pattern.includes_sequence();
    let names = (0..MAX_NAMES).map(|index| {
        let name = if index == 0 {
            format!("{stem}.{extension}")
        } else if sequence {
            let stem = pattern.render_stem(timestamp, index + 1)?;
            format!("{stem}.{extension}")
        } else {
            format!("{stem}-{index}.{extension}")
        };
        Ok(name)
    });
    let name = save_exclusive(
        &root,
        create_pinora_folder,
        redact_directory,
        names,
        |file| {
            if style.is_identity() && encoding.format == OutputFormat::Png {
                return file
                    .write_all(&image.png)
                    .map_err(|error| error.to_string());
            }
            let output = prepare_export_pixels(image, retained, style)?;
            encode(
                &output.rgba,
                output.width,
                output.height,
                encoding,
                output.encoding_reserved,
                file,
            )
        },
    )?;
    Ok(output_directory.join(name))
}

#[cfg(unix)]
fn save_exclusive(
    root: &Path,
    create_pinora_folder: bool,
    _redact_directory: bool,
    names: impl Iterator<Item = Result<String, &'static str>>,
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
        .map_err(|error| format!("无法打开快速保存目录：{error}"))?;
    // Relative operations keep writes inside the directory even if its path is moved.
    let directory = if create_pinora_folder {
        let folder = CString::new(FOLDER).expect("output folder is a fixed component");
        if unsafe { libc::mkdirat(root.as_raw_fd(), folder.as_ptr(), 0o700) } != 0 {
            let error = io::Error::last_os_error();
            if error.kind() != ErrorKind::AlreadyExists {
                return Err(error.to_string());
            }
        }
        open_at(&root, &folder, directory_flags, 0)
            .map_err(|error| format!("无法打开快速保存目录：{error}"))?
    } else {
        root
    };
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
        let name = name?;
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
    create_pinora_folder: bool,
    redact_directory: bool,
    names: impl Iterator<Item = Result<String, &'static str>>,
    write: impl FnOnce(&mut File) -> Result<(), String>,
) -> Result<String, String> {
    use std::{
        ffi::OsString,
        fs::OpenOptions,
        io,
        os::windows::{
            ffi::OsStringExt,
            fs::{MetadataExt, OpenOptionsExt},
            io::AsRawHandle,
        },
    };
    use windows_sys::Win32::Storage::FileSystem::{
        GetFinalPathNameByHandleW, FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_REPARSE_POINT,
        FILE_FLAG_BACKUP_SEMANTICS, FILE_FLAG_OPEN_REPARSE_POINT, FILE_NAME_NORMALIZED,
        FILE_SHARE_READ, FILE_SHARE_WRITE, VOLUME_NAME_DOS,
    };

    fn lock_directory(path: &Path) -> Result<File, String> {
        let directory = OpenOptions::new()
            .read(true)
            .share_mode(FILE_SHARE_READ | FILE_SHARE_WRITE)
            .custom_flags(FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT)
            .open(path)
            .map_err(|error| format!("无法打开快速保存目录：{error}"))?;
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

    fn resolved_path(directory: &File) -> Result<PathBuf, String> {
        let handle = directory.as_raw_handle();
        let flags = FILE_NAME_NORMALIZED | VOLUME_NAME_DOS;
        // The lookup uses the checked, held directory handle, so a junction in
        // the originally selected path cannot redirect subsequent writes.
        let capacity = unsafe { GetFinalPathNameByHandleW(handle, std::ptr::null_mut(), 0, flags) };
        if capacity == 0 {
            return Err(format!(
                "无法解析快速保存目录：{}",
                io::Error::last_os_error()
            ));
        }
        let mut path = vec![0_u16; capacity as usize];
        let length =
            unsafe { GetFinalPathNameByHandleW(handle, path.as_mut_ptr(), capacity, flags) };
        if length == 0 {
            return Err(format!(
                "无法解析快速保存目录：{}",
                io::Error::last_os_error()
            ));
        }
        if length >= capacity {
            return Err("快速保存目录已变化，请重试。".into());
        }
        Ok(OsString::from_wide(&path[..length as usize]).into())
    }

    // With delete sharing disabled, the directories cannot be replaced during the operation.
    let root_handle = lock_directory(root)?;
    let (directory, _subfolder_handle) = if create_pinora_folder {
        let directory = root.join(FOLDER);
        if let Err(error) = fs::create_dir(&directory) {
            if error.kind() != ErrorKind::AlreadyExists {
                return Err(error.to_string());
            }
        }
        let handle = lock_directory(&directory)?;
        (directory, Some(handle))
    } else {
        (resolved_path(&root_handle)?, None)
    };
    let mut temporary = tempfile::Builder::new()
        .prefix(".pinora-")
        .tempfile_in(&directory)
        .map_err(|error| tempfile_error("创建快速保存临时文件失败", &error, redact_directory))?;
    write(temporary.as_file_mut())?;
    temporary
        .as_file()
        .sync_all()
        .map_err(|error| error.to_string())?;
    for name in names {
        let name = name?;
        let target = directory.join(&name);
        match fs::symlink_metadata(&target) {
            Ok(_) => continue,
            Err(error) if error.kind() == ErrorKind::NotFound => {}
            Err(error) => return Err(error.to_string()),
        }
        match temporary.persist_noclobber(&target) {
            Ok(_) => return Ok(name),
            Err(error) if error.error.kind() == ErrorKind::AlreadyExists => temporary = error.file,
            Err(error) => {
                return Err(tempfile_error(
                    "发布快速保存文件失败",
                    &error.error,
                    redact_directory,
                ))
            }
        }
    }
    Err("快速保存文件名已用尽，请稍后重试。".into())
}

#[cfg(any(windows, test))]
fn tempfile_error(action: &str, error: &std::io::Error, redact_directory: bool) -> String {
    if redact_directory {
        format!("{action}（{}）。", std::io::Error::from(error.kind()))
    } else {
        error.to_string()
    }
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
    fn quick_save_uses_template_sequence_and_preserves_literal_dots() {
        let directory = tempfile::tempdir().unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        let existing = directory.path().join("讲义.截图_2026-12-06_001.png");
        fs::write(&existing, b"existing").unwrap();
        let save = |template| {
            quick_save_named(
                QuickSaveDirectory::Configured(directory.path()),
                "20261206100102",
                OutputFormat::Png.into(),
                &image,
                0,
                Some(template),
            )
            .unwrap()
        };
        let sequence = "讲义.截图_$yyyy-MM-dd$_$seq$";
        assert_eq!(
            save(sequence),
            directory.path().join("讲义.截图_2026-12-06_002.png")
        );
        assert_eq!(
            save(sequence),
            directory.path().join("讲义.截图_2026-12-06_003.png")
        );
        assert_eq!(fs::read(existing).unwrap(), b"existing");
        assert_eq!(save("讲义.截图"), directory.path().join("讲义.截图.png"));
        assert_eq!(save("讲义.截图"), directory.path().join("讲义.截图-1.png"));
    }

    #[test]
    fn invalid_name_template_does_not_create_a_default_output_directory() {
        let downloads = tempfile::tempdir().unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        assert!(quick_save_named(
            QuickSaveDirectory::Downloads(downloads.path()),
            "20261206100102",
            OutputFormat::Png.into(),
            &image,
            0,
            Some("../$yyyy$"),
        )
        .is_err());
        assert!(!downloads.path().join(FOLDER).exists());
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

    #[test]
    fn styled_quick_save_applies_corners_only_to_the_encoded_file() {
        let directory = tempfile::tempdir().unwrap();
        let original = [9, 24, 38, 255].repeat(32 * 32);
        let image = encode_preview(CaptureSource::Desktop, 32, 32, original.clone(), 0).unwrap();
        let save = |format: OutputFormat, radius| {
            quick_save_styled(
                QuickSaveDirectory::Configured(directory.path()),
                "20261205100102",
                format.into(),
                &image,
                0,
                Some("截图.$seq$"),
                radius,
            )
            .unwrap()
        };
        let unstyled = save(OutputFormat::Png, 0);
        assert_eq!(fs::read(unstyled).unwrap(), image.png);
        let png_path = save(OutputFormat::Png, 12);
        assert_eq!(png_path, directory.path().join("截图.002.png"));
        let png = image::open(png_path).unwrap().to_rgba8();
        let webp = image::open(save(OutputFormat::Webp, 12))
            .unwrap()
            .to_rgba8();
        assert_eq!(png, webp);
        assert_eq!(png.get_pixel(0, 0).0, [0; 4]);
        assert_eq!(png.get_pixel(16, 16).0, [9, 24, 38, 255]);
        assert!(png.pixels().any(|pixel| (1..255).contains(&pixel.0[3])));

        let jpeg = image::open(save(OutputFormat::Jpeg, 12)).unwrap().to_rgb8();
        assert!(jpeg.get_pixel(0, 0).0.iter().all(|&channel| channel > 230));
        assert!(jpeg.get_pixel(16, 16).0.iter().all(|&channel| channel < 50));
        assert_eq!(
            crate::output::decode_captured_pixels(&image.png, 32, 32).unwrap(),
            original
        );
        assert_eq!(fs::read_dir(directory.path()).unwrap().count(), 4);
    }

    #[test]
    fn styled_quick_save_cleans_temporary_output_on_budget_failure() {
        let directory = tempfile::tempdir().unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        let result = quick_save_styled(
            QuickSaveDirectory::Configured(directory.path()),
            "20261205100102",
            OutputFormat::Png.into(),
            &image,
            crate::composition::MAX_SESSION_BYTES,
            None,
            8,
        );
        assert!(result.is_err());
        assert_eq!(fs::read_dir(directory.path()).unwrap().count(), 0);
    }

    #[test]
    fn bordered_quick_save_preserves_format_behavior_and_growth() {
        use crate::output::OutputBorder;

        let directory = tempfile::tempdir().unwrap();
        let original = [9, 24, 38, 255].repeat(32 * 32);
        let image = encode_preview(CaptureSource::Desktop, 32, 32, original.clone(), 0).unwrap();
        let style = ExportStyle {
            corner_radius: 8,
            border: OutputBorder {
                width: 8,
                color: "#14af23".into(),
            },
            ..ExportStyle::default()
        };
        let save = |format: OutputFormat| {
            quick_save_export(
                QuickSaveDirectory::Configured(directory.path()),
                "20261205100102",
                format.into(),
                &image,
                image.png.capacity() as u64,
                Some("边框.$seq$"),
                &style,
            )
            .unwrap()
        };
        let png_path = save(OutputFormat::Png);
        assert_eq!(png_path, directory.path().join("边框.001.png"));
        let png = image::open(png_path).unwrap().to_rgba8();
        let webp = image::open(save(OutputFormat::Webp)).unwrap().to_rgba8();
        assert_eq!(png, webp);
        assert_eq!(png.dimensions(), (48, 48));
        assert_eq!(png.get_pixel(0, 0).0, [0; 4]);
        assert_eq!(png.get_pixel(24, 0).0, [20, 175, 35, 255]);
        assert_eq!(png.get_pixel(24, 24).0, [9, 24, 38, 255]);

        let jpeg = image::open(save(OutputFormat::Jpeg)).unwrap().to_rgb8();
        assert_eq!(jpeg.dimensions(), (48, 48));
        assert!(jpeg.get_pixel(0, 0).0.iter().all(|&channel| channel > 230));
        let [red, green, blue] = jpeg.get_pixel(24, 1).0;
        assert!(red < 45 && green > 150 && blue < 65);
        assert_eq!(
            crate::output::decode_captured_pixels(&image.png, 32, 32).unwrap(),
            original
        );
        assert_eq!(fs::read_dir(directory.path()).unwrap().count(), 3);
    }

    #[test]
    fn bordered_quick_save_leaves_no_partial_file_on_invalid_style_or_expansion() {
        let directory = tempfile::tempdir().unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        let save = |style: &ExportStyle, retained| {
            quick_save_export(
                QuickSaveDirectory::Configured(directory.path()),
                "20261205100102",
                OutputFormat::Png.into(),
                &image,
                retained,
                None,
                style,
            )
        };
        let mut style = ExportStyle::default();
        style.border.color = "bad".into();
        assert!(save(&style, 0).is_err());
        style.border.color = "#123456".into();
        style.border.width = 1024;
        assert!(save(
            &style,
            crate::composition::MAX_SESSION_BYTES - 9 * 1024 * 1024
        )
        .is_err());
        assert_eq!(fs::read_dir(directory.path()).unwrap().count(), 0);
    }

    #[test]
    fn shadowed_quick_save_outputs_halo_and_keeps_disabled_png_exact() {
        use crate::output::OutputShadow;

        let directory = tempfile::tempdir().unwrap();
        let original = [180, 90, 10, 255].repeat(32 * 32);
        let image = encode_preview(CaptureSource::Desktop, 32, 32, original.clone(), 0).unwrap();
        let save = |format: OutputFormat, style: &ExportStyle| {
            quick_save_export(
                QuickSaveDirectory::Configured(directory.path()),
                "20261205100102",
                format.into(),
                &image,
                image.png.capacity() as u64,
                Some("阴影.$seq$"),
                style,
            )
            .unwrap()
        };
        let mut style = ExportStyle {
            shadow: OutputShadow {
                width: 6,
                opacity: 0,
                color: "#193b77".into(),
            },
            ..ExportStyle::default()
        };
        assert_eq!(
            fs::read(save(OutputFormat::Png, &style)).unwrap(),
            image.png
        );
        style.shadow.opacity = 100;
        style.corner_radius = 8;
        let png_path = save(OutputFormat::Png, &style);
        assert_eq!(png_path, directory.path().join("阴影.002.png"));
        let png = image::open(png_path).unwrap().to_rgba8();
        let webp = image::open(save(OutputFormat::Webp, &style))
            .unwrap()
            .to_rgba8();
        assert_eq!(png.dimensions(), (44, 44));
        assert_eq!(png, webp);
        assert_eq!(png.get_pixel(0, 0).0, [0; 4]);
        assert_eq!(png.get_pixel(22, 22).0, [180, 90, 10, 255]);
        let halo = png.get_pixel(5, 22).0;
        assert_eq!(halo[..3], [25, 59, 119]);
        assert!((1..255).contains(&halo[3]));
        let jpeg = image::open(save(OutputFormat::Jpeg, &style))
            .unwrap()
            .to_rgb8();
        assert_eq!(jpeg.dimensions(), (44, 44));
        assert!(jpeg.get_pixel(0, 0).0.iter().all(|&channel| channel > 240));
        assert!(jpeg.get_pixel(5, 22).0[0] < 225);
        assert_eq!(
            crate::output::decode_captured_pixels(&image.png, 32, 32).unwrap(),
            original
        );
    }

    #[test]
    fn shadowed_quick_save_cleans_output_on_budget_or_validation_failure() {
        let directory = tempfile::tempdir().unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        let save = |style: &ExportStyle, retained| {
            quick_save_export(
                QuickSaveDirectory::Configured(directory.path()),
                "20261205100102",
                OutputFormat::Png.into(),
                &image,
                retained,
                None,
                style,
            )
        };
        let mut style = ExportStyle::default();
        style.shadow.opacity = 101;
        assert!(save(&style, 0).is_err());
        style.shadow.opacity = 50;
        style.shadow.width = 1024;
        assert!(save(
            &style,
            crate::composition::MAX_SESSION_BYTES - 18 * 1024 * 1024
        )
        .is_err());
        assert_eq!(fs::read_dir(directory.path()).unwrap().count(), 0);
    }

    #[test]
    fn quick_save_uses_optional_opaque_background_in_each_codec() {
        use crate::output::ExportBackground;

        let directory = tempfile::tempdir().unwrap();
        let original = [250, 100, 50, 0].repeat(32 * 32);
        let image = encode_preview(CaptureSource::Desktop, 32, 32, original.clone(), 0).unwrap();
        let save = |format: OutputFormat, style: &ExportStyle| {
            quick_save_export(
                QuickSaveDirectory::Configured(directory.path()),
                "20261205100102",
                format.into(),
                &image,
                image.png.capacity() as u64,
                None,
                style,
            )
            .unwrap()
        };
        let raw = save(OutputFormat::Png, &ExportStyle::default());
        assert_eq!(fs::read(raw).unwrap(), image.png);
        let color = [24, 87, 162];
        let style = ExportStyle {
            background: Some(ExportBackground { color }),
            ..ExportStyle::default()
        };
        let png = image::open(save(OutputFormat::Png, &style))
            .unwrap()
            .to_rgba8();
        let webp = image::open(save(OutputFormat::Webp, &style))
            .unwrap()
            .to_rgba8();
        assert_eq!(png.dimensions(), (32, 32));
        assert_eq!(png, webp);
        assert!(png.pixels().all(|pixel| pixel.0 == [24, 87, 162, 255]));
        let jpeg = image::open(save(OutputFormat::Jpeg, &style))
            .unwrap()
            .to_rgb8();
        assert_eq!(jpeg.dimensions(), png.dimensions());
        assert!(jpeg.pixels().all(|pixel| pixel
            .0
            .into_iter()
            .zip(color)
            .all(|(actual, target)| actual.abs_diff(target) <= 3)));
        assert_eq!(
            crate::output::decode_captured_pixels(&image.png, 32, 32).unwrap(),
            original
        );
    }

    #[test]
    fn custom_directory_preserves_existing_names_and_saves_directly() {
        let parent = tempfile::tempdir().unwrap();
        let directory = parent.path().join("截图 保存");
        fs::create_dir(&directory).unwrap();
        let existing = directory.join("Pinora_20261205100102.png");
        fs::write(&existing, b"keep this file").unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        let save = || {
            quick_save_to_directory(
                &directory,
                "20261205100102",
                OutputFormat::Png.into(),
                &image,
                0,
            )
            .unwrap()
        };
        let first = save();
        let second = save();
        assert_eq!(first, directory.join("Pinora_20261205100102-1.png"));
        assert_eq!(second, directory.join("Pinora_20261205100102-2.png"));
        assert_eq!(fs::read(existing).unwrap(), b"keep this file");
        assert_eq!(fs::read(first).unwrap(), image.png);
        assert_eq!(fs::read(second).unwrap(), image.png);
        assert_eq!(fs::read_dir(directory).unwrap().count(), 3);
    }

    #[test]
    fn custom_directory_requires_an_existing_absolute_directory() {
        let parent = tempfile::tempdir().unwrap();
        let missing = parent.path().join("missing");
        let blocked = parent.path().join("ordinary file");
        fs::write(&blocked, b"keep this file").unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        for path in [&missing, &blocked, Path::new("relative")] {
            assert!(quick_save_to_directory(
                path,
                "20261205100102",
                OutputFormat::Png.into(),
                &image,
                0,
            )
            .is_err());
        }
        assert!(!missing.exists());
        assert_eq!(fs::read(blocked).unwrap(), b"keep this file");
        assert_eq!(fs::read_dir(parent.path()).unwrap().count(), 1);
    }

    #[cfg(unix)]
    #[test]
    fn custom_directory_refuses_terminal_symlinks_with_or_without_separators() {
        let parent = tempfile::tempdir().unwrap();
        let real = parent.path().join("real");
        fs::create_dir(&real).unwrap();
        let alias = parent.path().join("alias");
        std::os::unix::fs::symlink(&real, &alias).unwrap();
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        let save = |path: &Path| {
            quick_save_to_directory(path, "20261205100102", OutputFormat::Png.into(), &image, 0)
        };
        for suffix in ["", "/", "/.", "/.//"] {
            let mut path = alias.clone().into_os_string();
            path.push(suffix);
            assert!(save(Path::new(&path)).is_err());
        }
        assert_eq!(fs::read_dir(&real).unwrap().count(), 0);

        let nested = real.join("nested");
        fs::create_dir(&nested).unwrap();
        assert_eq!(
            fs::read(save(&alias.join("nested")).unwrap()).unwrap(),
            image.png
        );
        assert_eq!(fs::read_dir(nested).unwrap().count(), 1);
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

    #[test]
    fn directory_pattern_expands_mixed_variables_and_preserves_literals() {
        let mut names = Vec::new();
        let expanded = expand_quick_save_directory_pattern(
            " 周报/%YEAR%${_WEEK}/$USER名/100%%-$$ 末尾 ",
            |name| {
                names.push(name.to_owned());
                match name {
                    "YEAR" => Some("2026".into()),
                    "_WEEK" => Some("-32".into()),
                    "USER" => Some("开发者".into()),
                    _ => None,
                }
            },
        )
        .unwrap();
        assert_eq!(names, ["YEAR", "_WEEK", "USER"]);
        assert_eq!(
            expanded,
            PathBuf::from(" 周报/2026-32/开发者名/100%-$ 末尾 ")
        );
        assert!(!expanded.is_absolute());

        assert_eq!(
            expand_quick_save_directory_pattern("%A%%B%/$$$C", |name| match name {
                "A" => Some("one".into()),
                "B" => Some("two".into()),
                "C" => Some("three".into()),
                _ => None,
            })
            .unwrap(),
            PathBuf::from("onetwo/$three"),
        );

        let literal = expand_quick_save_directory_pattern("$ROOT/$$HOME/~/[*]", |name| {
            assert_eq!(name, "ROOT");
            Some("%NO_EXPANSION%/${ALSO_LITERAL}".into())
        })
        .unwrap();
        assert_eq!(
            literal,
            PathBuf::from("%NO_EXPANSION%/${ALSO_LITERAL}/$HOME/~/[*]")
        );
        assert_eq!(
            expand_quick_save_directory_pattern(" without variables ", |_| unreachable!()).unwrap(),
            PathBuf::from(" without variables "),
        );
    }

    #[test]
    fn directory_pattern_accepts_delimited_os_variable_names_verbatim() {
        let template = "%ProgramFiles(x86)%/${发布 目录-01}/%9ENV%/${HOME:-fallback}";
        let resolved = expand_quick_save_directory_pattern(template, |name| match name {
            "ProgramFiles(x86)" => Some("Program Files (x86)".into()),
            "发布 目录-01" => Some("照片".into()),
            "9ENV" => Some("9".into()),
            "HOME:-fallback" => Some("literal key".into()),
            _ => panic!("unexpected lookup"),
        })
        .unwrap();
        assert_eq!(
            resolved,
            PathBuf::from("Program Files (x86)/照片/9/literal key")
        );
        assert!(validate_quick_save_directory_pattern(template).is_ok());
        assert_eq!(
            expand_quick_save_directory_pattern("${KEY\nNEWLINE}", |_| None).unwrap_err(),
            r"未设置环境变量 KEY\nNEWLINE。",
        );
    }

    #[test]
    fn malformed_directory_patterns_fail_before_producing_paths() {
        for invalid in [
            "",
            "ab\0cd",
            "%",
            "%VAR",
            "%BAD=NAME%",
            "$",
            "$9",
            "$é",
            "${HOME",
            "${}",
            "${BAD=NAME}",
            "${=C:}",
            "%%$.",
            "%A%%",
        ] {
            assert!(
                validate_quick_save_directory_pattern(invalid).is_err(),
                "{invalid:?}"
            );
            assert!(
                expand_quick_save_directory_pattern(invalid, |_| Some("value".into())).is_err(),
                "{invalid:?}"
            );
        }
        for valid in [
            "%%",
            "$$",
            " ",
            "%MISSING%",
            "$MISSING",
            "${MISSING}",
            "${_A2}",
        ] {
            assert!(
                validate_quick_save_directory_pattern(valid).is_ok(),
                "{valid:?}"
            );
        }
    }

    #[test]
    fn directory_pattern_variable_errors_name_the_variable_without_its_contents() {
        for (value, expected) in [
            (None, "未设置环境变量 FOLDER。"),
            (Some(OsString::new()), "环境变量 FOLDER 的值为空。"),
            (
                Some(OsString::from("secret\0value")),
                "环境变量 FOLDER 的值包含空字符。",
            ),
        ] {
            assert_eq!(
                expand_quick_save_directory_pattern("${FOLDER}", |_| value.clone()).unwrap_err(),
                expected,
            );
        }
    }

    #[test]
    fn directory_pattern_caps_expanded_bytes_before_each_append() {
        let base = "界".repeat(MAX_EXPANDED_DIRECTORY_BYTES / 6);
        let value = OsString::from(&base);
        let result =
            expand_quick_save_directory_pattern("a${PART}${PART}b", |_| Some(value.clone()))
                .unwrap();
        assert_eq!(result.to_str().unwrap().len(), MAX_EXPANDED_DIRECTORY_BYTES);
        for pattern in ["a${PART}${PART}bc", "${PART}${PART}${PART}"] {
            assert_eq!(
                expand_quick_save_directory_pattern(pattern, |_| Some(value.clone())).unwrap_err(),
                "展开后的快速保存路径过长。",
            );
        }
        let large = "a".repeat(MAX_EXPANDED_DIRECTORY_BYTES + 1);
        assert!(validate_quick_save_directory_pattern(&large).is_ok());
        assert_eq!(
            expand_quick_save_directory_pattern(&large, |_| unreachable!()).unwrap_err(),
            "展开后的快速保存路径过长。",
        );
        assert_eq!(
            expand_quick_save_directory_pattern("%PART%", |_| Some(OsString::from(&large)))
                .unwrap_err(),
            "展开后的快速保存路径过长。",
        );
    }

    #[test]
    fn pattern_tempfile_errors_keep_error_kind_without_the_directory() {
        let error = std::io::Error::new(ErrorKind::PermissionDenied, "secret directory/path");
        let action = "创建快速保存临时文件失败";
        let redacted = tempfile_error(action, &error, true);
        assert!(redacted.contains(action));
        assert!(redacted.contains(&std::io::Error::from(ErrorKind::PermissionDenied).to_string()));
        assert!(!redacted.contains("secret directory/path"));
        assert_eq!(tempfile_error(action, &error, false), error.to_string());
    }

    #[cfg(any(unix, windows))]
    #[test]
    fn directory_pattern_rejects_non_unicode_environment_values() {
        #[cfg(unix)]
        let value = {
            use std::os::unix::ffi::OsStringExt;
            OsString::from_vec(vec![0xff])
        };
        #[cfg(windows)]
        let value = {
            use std::os::windows::ffi::OsStringExt;
            OsString::from_wide(&[0xd800])
        };
        assert_eq!(
            expand_quick_save_directory_pattern("%FOLDER%", |_| Some(value.clone())).unwrap_err(),
            "环境变量 FOLDER 不是有效的 Unicode 文本。",
        );
    }

    #[cfg(windows)]
    #[test]
    fn directory_pattern_rejects_windows_partial_roots_after_expansion() {
        for partial in [r"C:Screens", "C:", r"\Screens", "/Screens"] {
            assert!(
                expand_quick_save_directory_pattern("%FOLDER%", |_| Some(partial.into())).is_err()
            );
        }
        for absolute in [r"C:\Screens", r"\\server\share\Screens"] {
            assert!(
                expand_quick_save_directory_pattern("%FOLDER%", |_| Some(absolute.into()))
                    .unwrap()
                    .is_absolute()
            );
        }
        assert_eq!(
            expand_quick_save_directory_pattern(r"${DRIVE}:\Screens", |_| Some("C".into()))
                .unwrap(),
            PathBuf::from(r"C:\Screens"),
        );
    }

    #[test]
    fn expanded_directory_uses_the_existing_quick_save_writer() {
        let parent = tempfile::tempdir().unwrap();
        let directory = parent.path().join("照片 100%$");
        fs::create_dir(&directory).unwrap();
        let path = expand_quick_save_directory_pattern("$ROOT/照片 100%%$$", |name| {
            assert_eq!(name, "ROOT");
            Some(parent.path().as_os_str().to_owned())
        })
        .unwrap();
        assert_eq!(path, directory);
        let image = encode_preview(CaptureSource::Desktop, 1, 1, vec![1, 2, 3, 4], 0).unwrap();
        let existing = directory.join("Pinora_20261205100102.png");
        fs::write(&existing, b"previous capture").unwrap();
        let saved = quick_save_named(
            QuickSaveDirectory::ResolvedPattern(&path),
            "20261205100102",
            OutputFormat::Png.into(),
            &image,
            0,
            None,
        )
        .unwrap();
        assert_eq!(saved, directory.join("Pinora_20261205100102-1.png"));
        assert_eq!(fs::read(saved).unwrap(), image.png);
        assert_eq!(fs::read(existing).unwrap(), b"previous capture");
        assert!(!parent.path().join(FOLDER).exists());
    }
}
