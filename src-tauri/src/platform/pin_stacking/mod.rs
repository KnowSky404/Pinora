use tauri::WebviewWindow;

#[cfg(target_os = "macos")]
mod macos;
#[cfg(target_os = "windows")]
mod windows;

#[cfg(target_os = "macos")]
use macos as native;
#[cfg(target_os = "windows")]
use windows as native;

pub(crate) fn observe(windows: &[WebviewWindow]) -> Result<Vec<String>, String> {
    #[cfg(any(target_os = "windows", target_os = "macos"))]
    {
        return on_native_thread(windows, native::observe);
    }
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        let _ = windows;
        Err("Native pin stacking is unavailable".into())
    }
}

pub(crate) fn restore(windows: &[WebviewWindow]) -> Result<(), String> {
    if windows.len() < 2 {
        return Ok(());
    }
    #[cfg(any(target_os = "windows", target_os = "macos"))]
    {
        return on_native_thread(windows, native::restore);
    }
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    Err("Native pin stacking is unavailable".into())
}

#[cfg(any(target_os = "windows", target_os = "macos"))]
fn on_native_thread<T: Send + 'static>(
    windows: &[WebviewWindow],
    operation: fn(&[WebviewWindow]) -> Result<T, String>,
) -> Result<T, String> {
    use std::{
        sync::{
            atomic::{AtomicBool, Ordering},
            mpsc::{sync_channel, RecvTimeoutError},
            Arc,
        },
        time::Duration,
    };

    let dispatcher = windows.first().ok_or("No visible pin windows")?.clone();
    let windows = windows.to_vec();
    let (sender, receiver) = sync_channel(1);
    let pending = Arc::new(AtomicBool::new(true));
    let pending_on_main = pending.clone();
    dispatcher
        .run_on_main_thread(move || {
            if pending_on_main.swap(false, Ordering::AcqRel) {
                let _ = sender.send(operation(&windows));
            }
        })
        .map_err(|error| error.to_string())?;
    match receiver.recv_timeout(Duration::from_millis(500)) {
        Ok(result) => result,
        Err(RecvTimeoutError::Timeout) if !pending.swap(false, Ordering::AcqRel) => {
            // If native ordering already started, keep the caller's transition in place until
            // the bounded native operation finishes. Otherwise the queued callback is canceled.
            receiver.recv().map_err(|error| error.to_string())?
        }
        Err(error) => Err(error.to_string()),
    }
}

pub(crate) fn merge_order(order: &mut Vec<String>, observed: &[String]) {
    let mut labels = Vec::with_capacity(observed.len());
    for label in observed {
        if !labels.contains(label) {
            labels.push(label.clone());
        }
    }
    let observed = labels.as_slice();

    // Reuse the saved positions of still-visible pins, in the order just measured.
    // Leave positions for hidden pins in place so repeat Solo can restore them later.
    let known = observed
        .iter()
        .filter(|label| order.contains(label))
        .cloned()
        .collect::<Vec<_>>();
    for (slot, label) in order
        .iter_mut()
        .filter(|label| observed.contains(label))
        .zip(known)
    {
        *slot = label;
    }

    for (index, label) in observed.iter().enumerate() {
        if order.contains(label) {
            continue;
        }
        let after = observed[..index]
            .iter()
            .rev()
            .find_map(|neighbor| order.iter().position(|candidate| candidate == neighbor));
        let insertion = after.map_or_else(
            || {
                observed[index + 1..]
                    .iter()
                    .find_map(|neighbor| order.iter().position(|candidate| candidate == neighbor))
                    .unwrap_or(order.len())
            },
            |position| position + 1,
        );
        order.insert(insertion, label.clone());
    }
}

#[cfg(test)]
mod tests {
    use super::merge_order;

    fn labels(values: &[&str]) -> Vec<String> {
        values.iter().map(|value| (*value).to_owned()).collect()
    }

    #[test]
    fn adds_new_pins_around_currently_visible_anchors_without_losing_hidden_order() {
        let mut order = labels(&["front", "hidden-a", "hidden-b"]);
        merge_order(&mut order, &labels(&["above", "front", "below"]));
        assert_eq!(
            order,
            labels(&["above", "front", "below", "hidden-a", "hidden-b"])
        );

        merge_order(&mut order, &labels(&["below", "above"]));
        assert_eq!(
            order,
            labels(&["below", "front", "above", "hidden-a", "hidden-b"])
        );
    }

    #[test]
    fn appends_a_new_order_when_no_known_windows_are_visible() {
        let mut order = labels(&["old"]);
        merge_order(&mut order, &labels(&["new-1", "new-2"]));
        assert_eq!(order, labels(&["old", "new-1", "new-2"]));
    }

    #[test]
    fn repeated_observation_labels_cannot_replace_saved_pins() {
        let mut order = labels(&["a", "b"]);
        merge_order(&mut order, &labels(&["b", "b", "a"]));
        assert_eq!(order, labels(&["b", "a"]));
    }
}
