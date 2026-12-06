use clipboard_win::{raw, Clipboard};
use scopeguard::guard;
use windows::Win32::{
    Foundation::HGLOBAL,
    System::Memory::{GlobalLock, GlobalSize, GlobalUnlock},
};

pub(super) fn read_gif(limit: usize) -> Option<Vec<u8>> {
    const HEADER_LEN: usize = 6;
    let limit = limit.min(isize::MAX as usize);
    if limit < HEADER_LEN {
        return None;
    }

    let format = raw::register_format("image/gif")?.get();
    if !raw::is_format_avail(format) {
        return None;
    }
    let _clipboard = Clipboard::new_attempts(10).ok()?;
    if !raw::is_format_avail(format) {
        return None;
    }

    let memory = HGLOBAL(raw::get_clipboard_data(format).ok()?.as_ptr());
    // SAFETY: the clipboard remains open and owns the returned global memory handle.
    let len = unsafe { GlobalSize(memory) };
    if !(HEADER_LEN..=limit).contains(&len) {
        return None;
    }
    // SAFETY: we check for failure and keep the handle locked until the copy completes.
    let pointer = unsafe { GlobalLock(memory) }.cast::<u8>();
    if pointer.is_null() {
        return None;
    }
    let _lock = guard(memory, |memory| {
        // SAFETY: release only the successful lock above; the clipboard owns the handle.
        let _ = unsafe { GlobalUnlock(memory) };
    });
    // SAFETY: the locked allocation contains len bytes as reported by GlobalSize.
    let payload = unsafe { std::slice::from_raw_parts(pointer, len) };
    if !payload.starts_with(b"GIF87a") && !payload.starts_with(b"GIF89a") {
        return None;
    }

    let mut bytes = Vec::new();
    bytes.try_reserve_exact(len).ok()?;
    if bytes.capacity() > limit {
        return None;
    }
    bytes.extend_from_slice(payload);
    Some(bytes)
}
