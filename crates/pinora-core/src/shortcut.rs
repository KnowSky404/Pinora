//! Apply a shortcut change without dropping the old registration before saving.
use std::sync::atomic::{AtomicU64, Ordering};

#[derive(Default)]
pub struct ShortcutLatch(AtomicU64);

impl ShortcutLatch {
    pub fn set_active(&self, id: Option<u32>) {
        let active = id.map_or(0, |id| (u64::from(id) + 1) << 1);
        let mut current = self.0.load(Ordering::Acquire);
        while current & !1 != active {
            match self
                .0
                .compare_exchange_weak(current, active, Ordering::AcqRel, Ordering::Acquire)
            {
                Ok(_) => return,
                Err(next) => current = next,
            }
        }
    }

    pub fn event(&self, id: u32, pressed: bool) -> bool {
        let active = (u64::from(id) + 1) << 1;
        let mut current = self.0.load(Ordering::Acquire);
        loop {
            if current & !1 != active {
                return false;
            }
            let next = if pressed { current | 1 } else { current & !1 };
            if next == current {
                return false;
            }
            match self
                .0
                .compare_exchange_weak(current, next, Ordering::AcqRel, Ordering::Acquire)
            {
                Ok(_) => return pressed,
                Err(value) => current = value,
            }
        }
    }
}

pub trait ShortcutRegistration<S> {
    fn register(&mut self, shortcut: &S) -> Result<(), String>;
    fn unregister(&mut self, shortcut: &S) -> Result<(), String>;
}

pub struct ShortcutChange {
    pub use_new: bool,
    pub error: Option<String>,
    pub warning: Option<String>,
    pub rollback_failed: bool,
    pub old_uncertain: bool,
}

/// `persist(true)` saves the new settings; `persist(false)` restores the old settings.
pub fn change_shortcut<S: Eq>(
    old: Option<&S>,
    new: Option<&S>,
    registry: &mut impl ShortcutRegistration<S>,
    mut persist: impl FnMut(bool) -> Result<Option<String>, String>,
) -> ShortcutChange {
    if old == new {
        return match persist(true) {
            Ok(warning) => ShortcutChange {
                use_new: true,
                error: None,
                warning,
                rollback_failed: false,
                old_uncertain: false,
            },
            Err(error) => ShortcutChange {
                use_new: false,
                error: Some(error),
                warning: None,
                rollback_failed: false,
                old_uncertain: false,
            },
        };
    }
    if let Some(shortcut) = new {
        if let Err(error) = registry.register(shortcut) {
            return ShortcutChange {
                use_new: false,
                error: Some(format!("Could not register the new shortcut: {error}")),
                warning: None,
                rollback_failed: false,
                old_uncertain: false,
            };
        }
    }
    let warning = match persist(true) {
        Ok(warning) => warning,
        Err(error) => {
            let cleanup = new.and_then(|shortcut| registry.unregister(shortcut).err());
            let detail = cleanup
                .map(|failure| format!("; the new shortcut could not be unregistered: {failure}"))
                .unwrap_or_default();
            return ShortcutChange {
                use_new: false,
                error: Some(format!("Could not save settings: {error}{detail}")),
                warning: None,
                rollback_failed: false,
                old_uncertain: false,
            };
        }
    };
    if let Some(shortcut) = old {
        if let Err(error) = registry.unregister(shortcut) {
            return match persist(false) {
                Ok(rollback_warning) => {
                    let cleanup = new.and_then(|shortcut| registry.unregister(shortcut).err());
                    let detail = cleanup.map(|failure| format!("; the new shortcut could not be unregistered: {failure}")).unwrap_or_default();
                    ShortcutChange {
                        use_new: false,
                        error: Some(format!("Could not unregister the previous shortcut: {error}; check its system registration{detail}")),
                        warning: rollback_warning.or(warning),
                        rollback_failed: false,
                        old_uncertain: true,
                    }
                }
                Err(rollback) => ShortcutChange {
                    use_new: true,
                    error: Some(format!("Could not unregister the previous shortcut: {error}; could not restore the previous settings: {rollback}; both shortcuts may remain registered")),
                    warning,
                    rollback_failed: true,
                    old_uncertain: true,
                },
            };
        }
    }
    ShortcutChange {
        use_new: true,
        error: None,
        warning,
        rollback_failed: false,
        old_uncertain: false,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::Cell;

    struct Registry {
        entries: Vec<&'static str>,
        fail_register: bool,
        fail_remove_old: bool,
        fail_remove_new: bool,
    }
    impl ShortcutRegistration<&'static str> for Registry {
        fn register(&mut self, shortcut: &&'static str) -> Result<(), String> {
            if self.fail_register {
                return Err("occupied".into());
            }
            self.entries.push(shortcut);
            Ok(())
        }
        fn unregister(&mut self, shortcut: &&'static str) -> Result<(), String> {
            if self.fail_remove_old && *shortcut == "old" {
                return Err("system refused".into());
            }
            if self.fail_remove_new && *shortcut == "new" {
                return Err("system refused".into());
            }
            self.entries.retain(|value| value != shortcut);
            Ok(())
        }
    }

    #[test]
    fn shortcut_conflict_or_save_failure_keeps_old_registration() {
        for (fail_register, fail_save) in [(true, false), (false, true)] {
            let mut registry = Registry {
                entries: vec!["old"],
                fail_register,
                fail_remove_old: false,
                fail_remove_new: false,
            };
            let saved = Cell::new(false);
            let change = change_shortcut(Some(&"old"), Some(&"new"), &mut registry, |new| {
                if fail_save && new {
                    return Err("disk full".into());
                }
                saved.set(new);
                Ok(None)
            });
            assert!(!change.use_new);
            assert!(change.error.is_some());
            assert!(!saved.get());
            assert_eq!(registry.entries, ["old"]);
        }
    }

    #[test]
    fn switches_shortcuts_when_settings_save() {
        struct Ordered<'a>(&'a Cell<bool>);
        impl ShortcutRegistration<&'static str> for Ordered<'_> {
            fn register(&mut self, _: &&'static str) -> Result<(), String> {
                Ok(())
            }
            fn unregister(&mut self, _: &&'static str) -> Result<(), String> {
                assert!(self.0.get());
                Ok(())
            }
        }
        let saved = Cell::new(false);
        let mut registry = Ordered(&saved);
        let change = change_shortcut(Some(&"old"), Some(&"new"), &mut registry, |new| {
            saved.set(new);
            Ok(None)
        });
        assert!(change.use_new);
        assert!(change.error.is_none());
        assert!(saved.get());
    }

    #[test]
    fn unregister_failure_rolls_back_or_reports_a_failed_rollback() {
        for rollback_fails in [false, true] {
            let mut registry = Registry {
                entries: vec!["old"],
                fail_register: false,
                fail_remove_old: true,
                fail_remove_new: false,
            };
            let saved = Cell::new(false);
            let change = change_shortcut(Some(&"old"), Some(&"new"), &mut registry, |new| {
                if !new && rollback_fails {
                    return Err("disk full".into());
                }
                saved.set(new);
                Ok(None)
            });
            assert_eq!(change.use_new, rollback_fails);
            assert_eq!(change.rollback_failed, rollback_fails);
            assert!(change.old_uncertain);
            assert_eq!(saved.get(), rollback_fails);
            assert!(change.error.is_some());
            assert_eq!(
                registry.entries,
                if rollback_fails {
                    vec!["old", "new"]
                } else {
                    vec!["old"]
                }
            );
        }
    }

    #[test]
    fn reports_when_a_new_shortcut_cannot_be_cleaned_up_after_save_failure() {
        let mut registry = Registry {
            entries: vec!["old"],
            fail_register: false,
            fail_remove_old: false,
            fail_remove_new: true,
        };
        let change = change_shortcut(Some(&"old"), Some(&"new"), &mut registry, |_| {
            Err("disk full".into())
        });
        assert!(!change.use_new);
        assert!(change
            .error
            .unwrap()
            .contains("new shortcut could not be unregistered"));
        assert_eq!(registry.entries, ["old", "new"]);
    }

    #[test]
    fn shortcut_latch_ignores_repeat_release_and_stale_shortcuts() {
        let latch = ShortcutLatch::default();
        latch.set_active(Some(7));
        assert!(latch.event(7, true));
        assert!(!latch.event(7, true));
        latch.set_active(Some(7));
        assert!(!latch.event(7, true));
        assert!(!latch.event(7, false));
        assert!(latch.event(7, true));
        latch.set_active(Some(8));
        assert!(!latch.event(7, false));
        assert!(latch.event(8, true));
        latch.set_active(None);
        assert!(!latch.event(8, true));
    }
}
