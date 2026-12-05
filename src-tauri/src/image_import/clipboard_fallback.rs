use std::path::PathBuf;

pub(super) enum ClipboardFallback {
    File(PathBuf),
    Text(String),
}

const READ_FAILED: &str = "无法读取系统剪贴板，请重试。";
const ONE_FILE: &str = "每次可从剪贴板导入一个图片文件。";
const MAX_COLOR_UNITS: usize = 256;

#[cfg(target_os = "windows")]
pub(super) fn read() -> Result<Option<ClipboardFallback>, String> {
    use std::{ffi::OsString, os::windows::ffi::OsStringExt};

    use clipboard_win::{formats, raw, Clipboard};
    use windows::Win32::UI::Shell::{DragQueryFileW, DROPFILES, HDROP};

    const MAX_DROP_BYTES: usize = 128 * 1024;
    const MAX_PATH_UNITS: usize = 32_767;

    // Hold the native clipboard open through sizing, enumeration and conversion.
    let _clipboard = Clipboard::new_attempts(10).map_err(|_| READ_FAILED)?;
    if raw::is_format_avail(formats::CF_HDROP) {
        let size = raw::size(formats::CF_HDROP).ok_or(READ_FAILED)?.get();
        if size > MAX_DROP_BYTES {
            return Err(ONE_FILE.into());
        }
        if size < std::mem::size_of::<DROPFILES>() {
            return Err(READ_FAILED.into());
        }
        let handle = raw::get_clipboard_data(formats::CF_HDROP).map_err(|_| READ_FAILED)?;
        let drop = HDROP(handle.as_ptr());
        // SAFETY: the handle is the live CF_HDROP clipboard entry. The clipboard
        // remains open and the length query supplies no buffer.
        let count = unsafe { DragQueryFileW(drop, u32::MAX, None) };
        if count > 1 {
            return Err(ONE_FILE.into());
        }
        if count == 1 {
            // SAFETY: file index 0 exists and the handle is still live.
            let length = unsafe { DragQueryFileW(drop, 0, None) } as usize;
            if length == 0 || length > MAX_PATH_UNITS {
                return Err("剪贴板中的文件路径无效。".into());
            }
            let mut path = vec![0; length + 1];
            // SAFETY: the buffer includes space for every code unit plus the terminator.
            let copied = unsafe { DragQueryFileW(drop, 0, Some(&mut path)) } as usize;
            if copied != length || path[length] != 0 {
                return Err(READ_FAILED.into());
            }
            return Ok(Some(ClipboardFallback::File(
                OsString::from_wide(&path[..length]).into(),
            )));
        }
    }
    if !raw::is_format_avail(formats::CF_UNICODETEXT) {
        return Ok(None);
    }
    let size = raw::size(formats::CF_UNICODETEXT).ok_or(READ_FAILED)?.get();
    if size > (MAX_COLOR_UNITS + 1) * std::mem::size_of::<u16>() {
        return Ok(None);
    }
    let mut text = Vec::new();
    raw::get_string(&mut text).map_err(|_| READ_FAILED)?;
    Ok(String::from_utf8(text).ok().map(ClipboardFallback::Text))
}

#[cfg(target_os = "macos")]
pub(super) fn read() -> Result<Option<ClipboardFallback>, String> {
    use objc2::rc::autoreleasepool;
    use objc2_app_kit::{NSPasteboard, NSPasteboardTypeFileURL, NSPasteboardTypeString};
    use objc2_foundation::NSURL;

    const MAX_ITEMS: usize = 64;
    const MAX_FILE_URL_UNITS: usize = 8 * 1024;

    autoreleasepool(|_| {
        let board = NSPasteboard::generalPasteboard();
        // SAFETY: these are AppKit's system-defined pasteboard type strings.
        let (file_type, text_type) = unsafe { (NSPasteboardTypeFileURL, NSPasteboardTypeString) };
        if let Some(items) = board.pasteboardItems() {
            // The framework returns item metadata. Inspect only a bounded list
            // and fetch content for at most one matching item.
            if items.count() > MAX_ITEMS {
                return Err(ONE_FILE.into());
            }
            let mut files = items
                .iter()
                .filter(|item| item.types().containsObject(file_type));
            if let Some(item) = files.next() {
                if files.next().is_some() {
                    return Err(ONE_FILE.into());
                }
                let raw_url = item.stringForType(file_type).ok_or(READ_FAILED)?;
                if raw_url.length() > MAX_FILE_URL_UNITS {
                    return Err("剪贴板中的文件路径无效。".into());
                }
                let url = NSURL::URLWithString(&raw_url)
                    .filter(|url| url.isFileURL())
                    .ok_or(READ_FAILED)?;
                if url.host().is_some_and(|host| {
                    host.length() != 0 && !host.to_string().eq_ignore_ascii_case("localhost")
                }) {
                    return Err("请复制本机图片文件。".into());
                }
                let path = url.path().ok_or(READ_FAILED)?.to_string();
                return Ok(Some(ClipboardFallback::File(PathBuf::from(path))));
            }
        }
        // AppKit can allocate an NSString internally. Check its UTF-16 length
        // before creating a Rust string or passing data into the color parser.
        Ok(board
            .stringForType(text_type)
            .filter(|text| text.length() <= MAX_COLOR_UNITS)
            .map(|text| ClipboardFallback::Text(text.to_string())))
    })
}
