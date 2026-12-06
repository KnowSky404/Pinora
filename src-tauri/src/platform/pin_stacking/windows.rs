use std::collections::VecDeque;

use tauri::WebviewWindow;
use windows::Win32::{
    Foundation::HWND,
    UI::WindowsAndMessaging::{
        GetWindow, GetWindowLongW, GetWindowThreadProcessId, IsIconic, IsWindowVisible,
        SetWindowPos, GET_WINDOW_CMD, GWL_EXSTYLE, GW_HWNDNEXT, GW_HWNDPREV, SWP_NOACTIVATE,
        SWP_NOMOVE, SWP_NOOWNERZORDER, SWP_NOSIZE, WS_EX_TOPMOST,
    },
};

const ORDER_UNAVAILABLE: &str = "无法确认贴图窗口层级。";
const MAX_STACK_WINDOWS: usize = 4096;

struct NativePin<'a> {
    label: &'a str,
    handle: HWND,
    topmost: bool,
}

// These functions run on the Tauri main thread. Handles are sampled only for this operation.
fn native_pins(windows: &[WebviewWindow]) -> Result<Vec<NativePin<'_>>, String> {
    let mut pins: Vec<NativePin<'_>> = Vec::with_capacity(windows.len());
    for window in windows {
        let label = window.label();
        let handle = HWND(window.hwnd().map_err(|error| error.to_string())?.0);
        if !label.starts_with("pin-")
            || handle.is_invalid()
            || pins
                .iter()
                .any(|pin| pin.handle == handle || pin.label == label)
        {
            return Err(ORDER_UNAVAILABLE.into());
        }
        pins.push(NativePin {
            label,
            handle,
            topmost: visible_pin_band(handle)?,
        });
    }
    Ok(pins)
}

fn visible_pin_band(handle: HWND) -> Result<bool, String> {
    let mut owner = 0;
    // SAFETY: owner is writable, and the window manager validates its own handles.
    let thread = unsafe { GetWindowThreadProcessId(handle, Some(&mut owner)) };
    if thread == 0
        || owner != std::process::id()
        || !unsafe { IsWindowVisible(handle).as_bool() }
        || unsafe { IsIconic(handle).as_bool() }
    {
        return Err(ORDER_UNAVAILABLE.into());
    }
    // SAFETY: this handle identifies a live window owned by the current process.
    Ok(unsafe { GetWindowLongW(handle, GWL_EXSTYLE) } as u32 & WS_EX_TOPMOST.0 != 0)
}

fn native_order(pins: &[NativePin<'_>]) -> Result<Vec<usize>, String> {
    let order = collect_order(pins, |handle, direction| {
        // SAFETY: handle is an owned pin or came from the window manager, which tolerates stale HWNDs.
        unsafe { GetWindow(handle, direction) }.ok()
    })?;
    for &index in &order {
        let pin = &pins[index];
        if visible_pin_band(pin.handle)? != pin.topmost {
            return Err(ORDER_UNAVAILABLE.into());
        }
    }
    Ok(order)
}

fn collect_order(
    pins: &[NativePin<'_>],
    mut adjacent: impl FnMut(HWND, GET_WINDOW_CMD) -> Option<HWND>,
) -> Result<Vec<usize>, String> {
    let mut order = Vec::with_capacity(pins.len());
    for topmost in [true, false] {
        let mut band = pins
            .iter()
            .enumerate()
            .filter(|(_, pin)| pin.topmost == topmost);
        let Some((anchor_index, anchor)) = band.next() else {
            continue;
        };
        let expected_len = 1 + band.count();
        let mut observed = VecDeque::with_capacity(expected_len);
        observed.push_back(anchor_index);
        // GetWindow walks windows of the specified kind. Take a known anchor in
        // each band, walking outward in both directions to find every owned pin.
        let mut cursors = [Some(anchor.handle); 2];
        for step in 0..MAX_STACK_WINDOWS {
            if observed.len() == expected_len {
                break;
            }
            let preferred = step % 2;
            let side = if cursors[preferred].is_some() {
                preferred
            } else {
                1 - preferred
            };
            let Some(handle) = cursors[side] else { break };
            let direction = [GW_HWNDPREV, GW_HWNDNEXT][side];
            let neighbor = adjacent(handle, direction);
            cursors[side] = neighbor;
            if let Some(index) = neighbor.and_then(|handle| {
                pins.iter()
                    .position(|pin| pin.handle == handle && pin.topmost == topmost)
            }) {
                if observed.contains(&index) {
                    return Err(ORDER_UNAVAILABLE.into());
                }
                if side == 0 {
                    observed.push_front(index);
                } else {
                    observed.push_back(index);
                }
            }
        }
        if observed.len() != expected_len {
            return Err(ORDER_UNAVAILABLE.into());
        }
        order.extend(observed);
    }
    Ok(order)
}

pub(super) fn observe(windows: &[WebviewWindow]) -> Result<Vec<String>, String> {
    let pins = native_pins(windows)?;
    Ok(native_order(&pins)?
        .into_iter()
        .map(|index| pins[index].label.to_owned())
        .collect())
}

pub(super) fn restore(windows: &[WebviewWindow]) -> Result<(), String> {
    let pins = native_pins(windows)?;
    let order = native_order(&pins)?;
    let mut changed = false;
    for topmost in [true, false] {
        let mut current: Vec<_> = order
            .iter()
            .copied()
            .filter(|&index| pins[index].topmost == topmost)
            .collect();
        let desired: Vec<_> = (0..pins.len())
            .filter(|&index| pins[index].topmost == topmost)
            .collect();
        // Win32 inherits the insertion anchor's topmost status, so only pair pins
        // from the same band. Leave the leading desired pin as the band's anchor.
        restore_band(&mut current, &desired, |target, anchor| {
            let target = pins[target].handle;
            let anchor = pins[anchor].handle;
            if visible_pin_band(target)? != topmost || visible_pin_band(anchor)? != topmost {
                return Err(ORDER_UNAVAILABLE.into());
            }
            // SAFETY: both handles identify visible Pinora pins on this main thread.
            unsafe {
                SetWindowPos(
                    target,
                    Some(anchor),
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER,
                )
            }
            .map_err(|error| error.to_string())?;
            changed = true;
            Ok(())
        })?;
    }
    if changed {
        let verified = native_order(&pins)?;
        for topmost in [true, false] {
            if verified
                .iter()
                .copied()
                .filter(|&index| pins[index].topmost == topmost)
                .ne((0..pins.len()).filter(|&index| pins[index].topmost == topmost))
            {
                return Err(ORDER_UNAVAILABLE.into());
            }
        }
    }
    Ok(())
}

fn restore_band(
    order: &mut [usize],
    desired: &[usize],
    mut place_after: impl FnMut(usize, usize) -> Result<(), String>,
) -> Result<(), String> {
    let mut previous = None;
    for &target in desired {
        let position = order
            .iter()
            .position(|&index| index == target)
            .ok_or(ORDER_UNAVAILABLE)?;
        if let Some(anchor) = previous.filter(|&anchor| position < anchor) {
            place_after(target, order[anchor])?;
            order[position..=anchor].rotate_left(1);
            previous = Some(anchor);
        } else {
            previous = Some(position);
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn handle(id: usize) -> HWND {
        HWND(std::ptr::without_provenance_mut(id))
    }

    #[test]
    fn collects_both_bands_from_independent_anchors() {
        let pins = [
            NativePin {
                label: "pin-1",
                handle: handle(1),
                topmost: false,
            },
            NativePin {
                label: "pin-2",
                handle: handle(2),
                topmost: true,
            },
            NativePin {
                label: "pin-3",
                handle: handle(3),
                topmost: false,
            },
            NativePin {
                label: "pin-4",
                handle: handle(4),
                topmost: true,
            },
            NativePin {
                label: "pin-5",
                handle: handle(5),
                topmost: false,
            },
        ];
        let desktop = [
            [handle(4), handle(6), handle(2), handle(7)],
            [handle(3), handle(1), handle(8), handle(5)],
        ];
        let order = collect_order(&pins, |current, direction| {
            let (band, position) = desktop.iter().find_map(|band| {
                band.iter()
                    .position(|&candidate| candidate == current)
                    .map(|position| (band, position))
            })?;
            let neighbor = if direction == GW_HWNDPREV {
                position.checked_sub(1)?
            } else {
                position + 1
            };
            band.get(neighbor).copied()
        });
        assert_eq!(order.unwrap(), [3, 1, 2, 0, 4]);
    }

    #[test]
    fn incomplete_or_cyclic_band_observation_fails() {
        let pins = [
            NativePin {
                label: "pin-1",
                handle: handle(1),
                topmost: true,
            },
            NativePin {
                label: "pin-2",
                handle: handle(2),
                topmost: true,
            },
        ];
        assert!(collect_order(&pins, |_, _| None).is_err());
        assert!(collect_order(&pins, |current, _| Some(current)).is_err());
    }

    #[test]
    fn correct_band_order_skips_native_placement() {
        assert!(restore_band(&mut [0, 1, 2], &[0, 1, 2], |_, _| {
            panic!("native order already matches")
        })
        .is_ok());
    }

    #[test]
    fn reversed_pins_move_behind_their_preceding_known_pin() {
        let mut order = [3, 1, 0, 2];
        let mut placements = Vec::new();
        restore_band(&mut order, &[0, 1, 2, 3], |target, anchor| {
            placements.push((target, anchor));
            Ok(())
        })
        .unwrap();
        assert_eq!(order, [0, 1, 2, 3]);
        assert_eq!(placements, [(1, 0), (3, 2)]);
    }

    #[test]
    fn failed_native_placement_stops_the_band() {
        let mut order = [2, 1, 0];
        let mut attempts = 0;
        let outcome = restore_band(&mut order, &[0, 1, 2], |_, _| {
            attempts += 1;
            Err("native placement failed".into())
        });
        assert!(outcome.is_err());
        assert_eq!(attempts, 1);
        assert_eq!(order, [2, 1, 0]);
    }
}
