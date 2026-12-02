use std::sync::{
    atomic::{AtomicBool, Ordering},
    Arc,
};

use tauri::AppHandle;
use tauri_plugin_global_shortcut::{
    Code, Error, GlobalShortcutExt, Modifiers, Shortcut, ShortcutState,
};

type Callback = Arc<dyn Fn() + Send + Sync>;

pub(super) struct HiddenShortcuts<'a> {
    app: &'a AppHandle,
    keys: [Shortcut; 2],
    labels: [&'static str; 2],
    armed: Arc<AtomicBool>,
}

impl<'a> HiddenShortcuts<'a> {
    pub(super) fn register(
        app: &'a AppHandle,
        review: impl Fn() + Send + Sync + 'static,
        cancel: impl Fn() + Send + Sync + 'static,
    ) -> Result<Self, String> {
        let review: Callback = Arc::new(review);
        let cancel: Callback = Arc::new(cancel);
        let standard = Modifiers::CONTROL | Modifiers::SHIFT;
        let candidates = [
            (standard, ["Ctrl+Shift+F8", "Ctrl+Shift+F9"]),
            (
                standard | Modifiers::ALT,
                ["Ctrl+Alt+Shift+F8", "Ctrl+Alt+Shift+F9"],
            ),
        ];
        crate::settings::with_shortcut_registry(app, || {
            let registry = app.global_shortcut();
            for (modifiers, labels) in candidates {
                let keys = [
                    Shortcut::new(Some(modifiers), Code::F8),
                    Shortcut::new(Some(modifiers), Code::F9),
                ];
                if keys.iter().any(|key| registry.is_registered(*key)) {
                    continue;
                }
                let armed = Arc::new(AtomicBool::new(false));
                let install = |key, action: &Callback| {
                    let armed = Arc::clone(&armed);
                    let action = Arc::clone(action);
                    let pressed = AtomicBool::new(false);
                    registry.on_shortcut(key, move |_, _, event| match event.state {
                        ShortcutState::Pressed => {
                            if armed.load(Ordering::Acquire)
                                && !pressed.swap(true, Ordering::AcqRel)
                            {
                                action();
                            }
                        }
                        ShortcutState::Released => pressed.store(false, Ordering::Release),
                    })
                };
                if install(keys[0], &review).is_err() {
                    continue;
                }
                if install(keys[1], &cancel).is_err() {
                    // Only the first member was registered by this attempt.
                    unregister(app, keys[0]).map_err(|error| {
                        format!(
                            "无法释放滚动截图快捷键 {}，请重启 Pinora。{error}",
                            labels[0]
                        )
                    })?;
                    continue;
                }
                armed.store(true, Ordering::Release);
                return Ok(Self {
                    app,
                    keys,
                    labels,
                    armed,
                });
            }
            Err("滚动截图临时快捷键不可用。请解除占用后重试，或缩小选区留出控制窗空间。".into())
        })
    }

    pub(super) fn labels(&self) -> [&'static str; 2] {
        self.labels
    }
}

impl Drop for HiddenShortcuts<'_> {
    fn drop(&mut self) {
        self.armed.store(false, Ordering::Release);
        if let Err(error) = crate::settings::with_shortcut_registry(self.app, || {
            for key in self.keys {
                if let Err(error) = unregister(self.app, key) {
                    crate::diagnostics::record(&format!(
                        "scroll.shortcut.unregister.failed {error}"
                    ));
                }
            }
            Ok(())
        }) {
            crate::diagnostics::record(&format!("scroll.shortcut.cleanup.failed {error}"));
        }
    }
}

fn unregister(app: &AppHandle, key: Shortcut) -> Result<(), Error> {
    let registry = app.global_shortcut();
    registry
        .unregister(key)
        .or_else(|_| registry.unregister(key))
}
