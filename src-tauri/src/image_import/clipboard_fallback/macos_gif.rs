use std::ptr::NonNull;

use objc2::rc::autoreleasepool;
use objc2_app_kit::NSPasteboard;
use objc2_foundation::ns_string;

pub(super) fn read_gif(limit: usize) -> Option<Vec<u8>> {
    autoreleasepool(|_| {
        let board = NSPasteboard::generalPasteboard();
        let generation = board.changeCount();
        let item = board.pasteboardItems()?.firstObject()?;
        let gif_type = ns_string!("com.compuserve.gif");
        if !item.types().containsObject(gif_type) || board.changeCount() != generation {
            return None;
        }

        // AppKit may ask a provider for the entire representation. Limit the
        // application copy after it hands us an NSData representing this item.
        let data = item.dataForType(gif_type)?;
        let length = data.length();
        if !(13..=limit).contains(&length) || board.changeCount() != generation {
            return None;
        }
        let mut magic = [0_u8; 6];
        // SAFETY: `magic` is writable and its length fits the retained NSData.
        unsafe { data.getBytes_length(NonNull::from(&mut magic).cast(), magic.len()) };
        if !matches!(&magic, b"GIF87a" | b"GIF89a") {
            return None;
        }

        let mut bytes = Vec::new();
        bytes.try_reserve_exact(length).ok()?;
        if bytes.capacity() > limit {
            return None;
        }
        bytes.resize(length, 0);
        // SAFETY: The initialized destination has the exact length of the retained NSData.
        unsafe { data.getBytes_length(NonNull::from(bytes.as_mut_slice()).cast(), length) };
        (board.changeCount() == generation).then_some(bytes)
    })
}
