use clipboard_win::{raw, Clipboard};
use scopeguard::guard;
use windows::Win32::{
    Foundation::HGLOBAL,
    System::Memory::{GlobalLock, GlobalSize, GlobalUnlock},
};

use super::{GifClipboardInput, GIF_REJECTED, READ_FAILED};

pub(super) fn read_gif(limit: usize) -> Result<GifClipboardInput, &'static str> {
    const HEADER_LEN: usize = 13;
    let limit = limit.min(isize::MAX as usize);

    let format = raw::register_format("image/gif").ok_or(READ_FAILED)?.get();
    if !raw::is_format_avail(format) {
        return Ok(GifClipboardInput::Missing);
    }
    let _clipboard = Clipboard::new_attempts(10).map_err(|_| READ_FAILED)?;
    if !raw::is_format_avail(format) {
        return Ok(GifClipboardInput::Missing);
    }

    let memory = HGLOBAL(
        raw::get_clipboard_data(format)
            .map_err(|_| READ_FAILED)?
            .as_ptr(),
    );
    // SAFETY: the clipboard remains open and owns the returned global memory handle.
    let len = unsafe { GlobalSize(memory) };
    if len < HEADER_LEN {
        return Err(GIF_REJECTED);
    }
    // SAFETY: we check for failure and keep the handle locked until the copy completes.
    let pointer = unsafe { GlobalLock(memory) }.cast::<u8>();
    if pointer.is_null() {
        return Err(READ_FAILED);
    }
    let _lock = guard(memory, |memory| {
        // SAFETY: release only the successful lock above; the clipboard owns the handle.
        let _ = unsafe { GlobalUnlock(memory) };
    });
    // SAFETY: the locked allocation is at least HEADER_LEN bytes.
    let magic = unsafe { std::slice::from_raw_parts(pointer, 6) };
    if !matches!(magic, b"GIF87a" | b"GIF89a") {
        return Err(GIF_REJECTED);
    }
    if len > limit {
        return Ok(GifClipboardInput::OverBudget);
    }

    let mut bytes = Vec::new();
    bytes.try_reserve_exact(len).map_err(|_| GIF_REJECTED)?;
    if bytes.capacity() > limit {
        return Ok(GifClipboardInput::OverBudget);
    }
    // SAFETY: GlobalSize reported len bytes and the checked limit is at most isize::MAX.
    let payload = unsafe { std::slice::from_raw_parts(pointer, len) };
    bytes.extend_from_slice(payload);
    Ok(GifClipboardInput::Encoded(bytes))
}
