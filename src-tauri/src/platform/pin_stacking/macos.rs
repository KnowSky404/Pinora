use objc2::{rc::Retained, MainThreadMarker};
use objc2_app_kit::{NSWindow, NSWindowNumberListOptions, NSWindowOrderingMode};
use tauri::WebviewWindow;

struct VisiblePin<'a> {
    label: &'a str,
    window: Retained<NSWindow>,
    number: isize,
    level: isize,
}

impl VisiblePin<'_> {
    fn remains_visible(&self) -> bool {
        self.number > 0
            && self.window.windowNumber() == self.number
            && self.window.level() == self.level
            && self.window.isVisible()
            && !self.window.isMiniaturized()
            && self.window.isOnActiveSpace()
    }
}

fn window_order(main: MainThreadMarker) -> Result<Vec<isize>, String> {
    let numbers = NSWindow::windowNumbersWithOptions(NSWindowNumberListOptions::empty(), main)
        .ok_or("无法读取当前桌面空间的贴图顺序。")?;
    Ok(numbers.iter().map(|number| number.integerValue()).collect())
}

fn visible_pins<'a>(
    windows: &'a [WebviewWindow],
    order: &[isize],
    _main: MainThreadMarker,
) -> Result<Vec<VisiblePin<'a>>, String> {
    let mut pins: Vec<VisiblePin<'_>> = Vec::with_capacity(windows.len());
    for webview in windows {
        let label = webview.label();
        if !label.starts_with("pin-") {
            return Err("只能调整贴图窗口的层叠顺序。".into());
        }
        let pointer = webview.ns_window().map_err(|error| error.to_string())?;
        // Tauri owns the NSWindow and this callback runs on the native main thread.
        // Retain it only during this call in case AppKit dispatches a close callback.
        let window = unsafe { Retained::retain(pointer.cast::<NSWindow>()) }
            .ok_or("无法获取原生贴图窗口。")?;
        let pin = VisiblePin {
            label,
            number: window.windowNumber(),
            level: window.level(),
            window,
        };
        if pin.remains_visible()
            && order.contains(&pin.number)
            && !pins.iter().any(|known| known.number == pin.number)
        {
            pins.push(pin);
        }
    }
    Ok(pins)
}

pub(super) fn observe(windows: &[WebviewWindow]) -> Result<Vec<String>, String> {
    let main = MainThreadMarker::new().ok_or("贴图顺序只能在原生主线程读取。")?;
    let order = window_order(main)?;
    let pins = visible_pins(windows, &order, main)?;
    Ok(order
        .iter()
        .filter_map(|number| pins.iter().find(|pin| pin.number == *number))
        .map(|pin| pin.label.to_owned())
        .collect())
}

pub(super) fn restore(windows: &[WebviewWindow]) -> Result<(), String> {
    let main = MainThreadMarker::new().ok_or("贴图顺序只能在原生主线程调整。")?;
    let mut order = window_order(main)?;
    let pins = visible_pins(windows, &order, main)?;
    let mut changed = false;
    // Build each window level's requested suffix from back to front. A window
    // already ahead of its next selected anchor needs no native order change.
    for (index, pin) in pins.iter().enumerate().rev() {
        let Some(anchor) = pins[index + 1..]
            .iter()
            .find(|anchor| anchor.level == pin.level && anchor.remains_visible())
        else {
            continue;
        };
        if !pin.remains_visible() {
            continue;
        }
        let from = order
            .iter()
            .position(|&number| number == pin.number)
            .ok_or("无法读取贴图窗口顺序。")?;
        let to = order
            .iter()
            .position(|&number| number == anchor.number)
            .ok_or("无法读取贴图窗口顺序。")?;
        if from > to {
            pin.window
                .orderWindow_relativeTo(NSWindowOrderingMode::Above, anchor.number);
            order.remove(from);
            order.insert(to, pin.number);
            changed = true;
        }
    }
    if changed {
        let actual = window_order(main)?;
        let mut last_by_level = std::collections::HashMap::new();
        for pin in pins.iter().filter(|pin| pin.remains_visible()) {
            let index = actual
                .iter()
                .position(|&number| number == pin.number)
                .ok_or("未能确认贴图窗口的层叠顺序。")?;
            if last_by_level
                .insert(pin.level, index)
                .is_some_and(|earlier| earlier >= index)
            {
                return Err("未能确认贴图窗口的层叠顺序。".into());
            }
        }
    }
    Ok(())
}
