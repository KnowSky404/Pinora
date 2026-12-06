use std::{num::NonZeroU64, path::PathBuf};

use super::text_pin::MAX_TEXT_UNITS;

#[cfg_attr(target_os = "windows", path = "clipboard_fallback/windows_gif.rs")]
#[cfg_attr(target_os = "macos", path = "clipboard_fallback/macos_gif.rs")]
mod gif;

pub(super) enum GifClipboardInput {
    Missing,
    Encoded(Vec<u8>),
    /// The format exceeded the copy budget. A sub-header macOS budget checks only the declared type.
    OverBudget,
}

pub(super) fn read_gif(limit: usize) -> Result<GifClipboardInput, &'static str> {
    gif::read_gif(limit)
}

#[cfg(target_os = "windows")]
pub(super) fn input_generation() -> Option<NonZeroU64> {
    use windows::Win32::System::DataExchange::GetClipboardSequenceNumber;

    // SAFETY: this Win32 query takes no pointers and returns zero when unavailable.
    NonZeroU64::new(u64::from(unsafe { GetClipboardSequenceNumber() }))
}

#[cfg(target_os = "macos")]
pub(super) fn input_generation() -> Option<NonZeroU64> {
    use objc2::rc::autoreleasepool;
    use objc2_app_kit::NSPasteboard;

    autoreleasepool(|_| positive_generation(NSPasteboard::generalPasteboard().changeCount()))
}

#[cfg(target_os = "macos")]
fn positive_generation(generation: isize) -> Option<NonZeroU64> {
    u64::try_from(generation).ok().and_then(NonZeroU64::new)
}

pub(super) enum ClipboardFallback {
    File {
        path: PathBuf,
        generation: Option<NonZeroU64>,
    },
    Text(String),
}

const READ_FAILED: &str = "无法读取系统剪贴板，请重试。";
const GIF_REJECTED: &str = "剪贴板 GIF 无效或超出导入限制。";
const ONE_FILE: &str = "每次可从剪贴板导入一个图片文件。";
const TEXT_TOO_LONG: &str = "剪贴板文本过长，最多支持 4096 个 UTF-16 代码单元。";
const INVALID_TEXT: &str = "剪贴板中的文本编码无效。";

fn decode_clipboard_utf16(units: &[u16]) -> Result<String, String> {
    if units.len() > MAX_TEXT_UNITS {
        return Err(TEXT_TOO_LONG.into());
    }
    if units.contains(&0) {
        return Err(INVALID_TEXT.into());
    }
    String::from_utf16(units).map_err(|_| INVALID_TEXT.into())
}

#[cfg(any(target_os = "windows", test))]
fn windows_text_length(
    available_units: usize,
    mut unit_at: impl FnMut(usize) -> u16,
) -> Result<usize, String> {
    // The allocation may include unused padding after the first terminator.
    let scan = available_units.min(MAX_TEXT_UNITS + 1);
    if let Some(length) = (0..scan).find(|&index| unit_at(index) == 0) {
        return Ok(length);
    }
    Err(if scan > MAX_TEXT_UNITS {
        TEXT_TOO_LONG
    } else {
        INVALID_TEXT
    }
    .into())
}

#[cfg(target_os = "windows")]
pub(super) fn read() -> Result<Option<ClipboardFallback>, String> {
    use std::{ffi::OsString, os::windows::ffi::OsStringExt};

    use clipboard_win::{formats, raw, Clipboard};
    use scopeguard::guard;
    use windows::Win32::{
        Foundation::HGLOBAL,
        System::Memory::{GlobalLock, GlobalSize, GlobalUnlock},
        UI::Shell::{DragQueryFileW, DROPFILES, HDROP},
    };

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
            let path = OsString::from_wide(&path[..length]).into();
            // Read the sequence while the clipboard is still open, after any delayed rendering.
            let generation = input_generation();
            return Ok(Some(ClipboardFallback::File { path, generation }));
        }
    }
    if !raw::is_format_avail(formats::CF_UNICODETEXT) {
        return Ok(None);
    }
    let handle = raw::get_clipboard_data(formats::CF_UNICODETEXT).map_err(|_| READ_FAILED)?;
    let memory = HGLOBAL(handle.as_ptr());
    // SAFETY: CF_UNICODETEXT supplies a global memory handle owned by the
    // clipboard. Keep both the clipboard and the memory open while reading.
    let pointer = unsafe { GlobalLock(memory) }.cast::<u16>();
    if pointer.is_null() {
        return Err(READ_FAILED.into());
    }
    let _lock = guard(memory, |memory| {
        // SAFETY: this releases the successful lock above; the clipboard owns the handle.
        let _ = unsafe { GlobalUnlock(memory) };
    });
    // SAFETY: the clipboard memory handle remains locked. Any incomplete final
    // code unit is padding and must not be read.
    let available_units = unsafe { GlobalSize(memory) } / std::mem::size_of::<u16>();
    let length = windows_text_length(available_units, |index| {
        // SAFETY: the scan is bounded by the allocation and GlobalLock yields
        // an aligned pointer to its UTF-16 text.
        unsafe { *pointer.add(index) }
    })?;
    // SAFETY: the scan reached a terminator within the locked allocation.
    let units = unsafe { std::slice::from_raw_parts(pointer, length) };
    decode_clipboard_utf16(units).map(|text| Some(ClipboardFallback::Text(text)))
}

#[cfg(target_os = "macos")]
pub(super) fn read() -> Result<Option<ClipboardFallback>, String> {
    use objc2::rc::autoreleasepool;
    use objc2_app_kit::{NSPasteboard, NSPasteboardTypeFileURL, NSPasteboardTypeString};
    use objc2_foundation::NSURL;

    const MAX_ITEMS: usize = 64;
    const MAX_FILE_URL_UNITS: usize = 8 * 1024;
    const INVALID_FILE_PATH: &str = "剪贴板中的文件路径无效。";

    autoreleasepool(|_| {
        let board = NSPasteboard::generalPasteboard();
        let generation = board.changeCount();
        let check_generation = || {
            (board.changeCount() == generation)
                .then_some(())
                .ok_or(READ_FAILED)
        };
        // SAFETY: these are AppKit's system-defined pasteboard type strings.
        let (file_type, text_type) = unsafe { (NSPasteboardTypeFileURL, NSPasteboardTypeString) };
        let Some(items) = board.pasteboardItems() else {
            check_generation()?;
            return Ok(None);
        };
        // Inspect only a bounded list and fetch content for at most one matching item.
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
            let raw_url = item.stringForType(file_type);
            check_generation()?;
            let raw_url = raw_url.ok_or(READ_FAILED)?;
            if raw_url.length() > MAX_FILE_URL_UNITS {
                return Err(INVALID_FILE_PATH.into());
            }
            let url = NSURL::URLWithString(&raw_url)
                .filter(|url| url.isFileURL())
                .ok_or(READ_FAILED)?;
            if url.host().is_some_and(|host| {
                host.length() != 0 && !host.to_string().eq_ignore_ascii_case("localhost")
            }) {
                return Err("请复制本机图片文件。".into());
            }
            let path = url.path().ok_or(READ_FAILED)?;
            let length = path.length();
            if length > MAX_FILE_URL_UNITS {
                return Err(INVALID_FILE_PATH.into());
            }
            let units: Vec<_> = (0..length)
                .map(|index| path.characterAtIndex(index))
                .collect();
            if units.contains(&0) {
                return Err(INVALID_FILE_PATH.into());
            }
            let path = PathBuf::from(String::from_utf16(&units).map_err(|_| INVALID_FILE_PATH)?);
            check_generation()?;
            let generation = positive_generation(generation);
            return Ok(Some(ClipboardFallback::File { path, generation }));
        }
        // The board-level string API can concatenate items and resolve every provider.
        let text_item = items
            .iter()
            .find(|item| item.types().containsObject(text_type));
        let Some(item) = text_item else {
            check_generation()?;
            return Ok(None);
        };
        let text = item.stringForType(text_type);
        check_generation()?;
        let text = text.ok_or(READ_FAILED)?;
        // AppKit can allocate an NSString internally. Bound its UTF-16 length
        // before copying any code units into Rust.
        let length = text.length();
        if length > MAX_TEXT_UNITS {
            return Err(TEXT_TOO_LONG.into());
        }
        let units: Vec<_> = (0..length)
            .map(|index| text.characterAtIndex(index))
            .collect();
        decode_clipboard_utf16(&units).map(|text| Some(ClipboardFallback::Text(text)))
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[cfg(target_os = "macos")]
    #[test]
    fn pasteboard_generation_only_accepts_positive_counts() {
        assert_eq!(positive_generation(-1), None);
        assert_eq!(positive_generation(0), None);
        assert_eq!(positive_generation(42), NonZeroU64::new(42));
    }

    #[test]
    fn bounded_clipboard_utf16_decodes_exactly_and_rejects_malformed_text() {
        let text = "剪贴板 \u{1f600}\r\n line";
        let units: Vec<_> = text.encode_utf16().collect();
        assert_eq!(decode_clipboard_utf16(&units).unwrap(), text);
        assert!(decode_clipboard_utf16(&[0xd800]).is_err());
        assert!(decode_clipboard_utf16(&[b'a' as u16, 0, b'b' as u16]).is_err());
        assert_eq!(
            decode_clipboard_utf16(&vec![b'a' as u16; MAX_TEXT_UNITS + 1]).unwrap_err(),
            TEXT_TOO_LONG,
        );
    }

    #[test]
    fn clipboard_windows_terminator_limits_the_scan_and_ignores_allocation_padding() {
        let mut read = 0;
        let length = windows_text_length(1_000_000, |index| {
            read += 1;
            if index == 4 {
                0
            } else {
                b'a' as u16
            }
        })
        .unwrap();
        assert_eq!((length, read), (4, 5));
        assert_eq!(
            windows_text_length(MAX_TEXT_UNITS + 1, |index| {
                if index == MAX_TEXT_UNITS {
                    0
                } else {
                    b'a' as u16
                }
            })
            .unwrap(),
            MAX_TEXT_UNITS,
        );
        let mut read = 0;
        assert_eq!(
            windows_text_length(1_000_000, |_| {
                read += 1;
                b'a' as u16
            })
            .unwrap_err(),
            TEXT_TOO_LONG,
        );
        assert_eq!(read, MAX_TEXT_UNITS + 1);
        assert_eq!(
            windows_text_length(8, |_| b'a' as u16).unwrap_err(),
            INVALID_TEXT,
        );
    }
}
