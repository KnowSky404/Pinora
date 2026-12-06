use std::ptr::NonNull;

use objc2::rc::autoreleasepool;
use objc2_app_kit::NSPasteboard;
use objc2_foundation::ns_string;

use super::{GifClipboardInput, GIF_REJECTED, READ_FAILED};

pub(super) fn read_gif(limit: usize) -> Result<GifClipboardInput, &'static str> {
    autoreleasepool(|_| {
        let board = NSPasteboard::generalPasteboard();
        let generation = board.changeCount();
        let item = board
            .pasteboardItems()
            .and_then(|items| items.firstObject());
        let gif_type = ns_string!("com.compuserve.gif");
        let item = item.filter(|item| item.types().containsObject(gif_type));
        if board.changeCount() != generation {
            return Err(READ_FAILED);
        }
        let Some(item) = item else {
            return Ok(GifClipboardInput::Missing);
        };
        if limit < 13 {
            // A stable declaration can identify a previously pasted board without asking the
            // provider to allocate NSData when even its header cannot fit the copy budget.
            return Ok(GifClipboardInput::OverBudget);
        }

        // AppKit may ask a provider for the entire representation. Limit the
        // application copy after it hands us an NSData representing this item.
        let data = item.dataForType(gif_type).ok_or(READ_FAILED)?;
        let length = data.length();
        if board.changeCount() != generation {
            return Err(READ_FAILED);
        }
        if length < 13 {
            return Err(GIF_REJECTED);
        }
        let mut magic = [0_u8; 6];
        // SAFETY: `magic` is writable and its length fits the retained NSData.
        unsafe { data.getBytes_length(NonNull::from(&mut magic).cast(), magic.len()) };
        if !matches!(&magic, b"GIF87a" | b"GIF89a") {
            return Err(GIF_REJECTED);
        }
        if length > limit {
            return if board.changeCount() == generation {
                Ok(GifClipboardInput::OverBudget)
            } else {
                Err(READ_FAILED)
            };
        }

        let mut bytes = Vec::new();
        bytes.try_reserve_exact(length).map_err(|_| GIF_REJECTED)?;
        if bytes.capacity() > limit {
            return if board.changeCount() == generation {
                Ok(GifClipboardInput::OverBudget)
            } else {
                Err(READ_FAILED)
            };
        }
        bytes.resize(length, 0);
        // SAFETY: The initialized destination has the exact length of the retained NSData.
        unsafe { data.getBytes_length(NonNull::from(bytes.as_mut_slice()).cast(), length) };
        if board.changeCount() != generation {
            return Err(READ_FAILED);
        }
        Ok(GifClipboardInput::Encoded(bytes))
    })
}
