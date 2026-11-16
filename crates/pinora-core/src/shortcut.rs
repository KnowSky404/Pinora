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

/// A group transaction also supports swapping two shortcuts without re-registering either.
pub fn change_shortcuts<S: Eq>(
    old: &[S],
    new: &[S],
    registry: &mut impl ShortcutRegistration<S>,
    mut persist: impl FnMut(bool) -> Result<Option<String>, String>,
) -> ShortcutChange {
    let mut added = Vec::new();
    let mut removed = Vec::new();
    let mut result = ShortcutChange {
        use_new: false,
        error: None,
        warning: None,
        rollback_failed: false,
        old_uncertain: false,
    };
    let register_and_save = (|| {
        for key in new.iter().filter(|key| !old.contains(key)) {
            registry.register(key)?;
            added.push(key);
        }
        result.warning = persist(true)?;
        Ok::<_, String>(())
    })();
    if let Err(error) = register_and_save {
        let mut errors = vec![error];
        for key in added.into_iter().rev() {
            if let Err(error) = registry.unregister(key) {
                errors.push(format!(
                    "the new shortcut could not be unregistered: {error}"
                ));
            }
        }
        result.error = Some(errors.join("; "));
        return result;
    }
    for key in old.iter().filter(|key| !new.contains(key)) {
        if let Err(error) = registry.unregister(key) {
            result.old_uncertain = true;
            let mut errors = vec![error];
            match persist(false) {
                Err(error) => {
                    result.use_new = true;
                    result.rollback_failed = true;
                    errors.push(error);
                }
                Ok(warning) => {
                    result.warning = warning.or(result.warning);
                    for key in removed {
                        if let Err(error) = registry.register(key) {
                            errors.push(error);
                        }
                    }
                    for key in added.into_iter().rev() {
                        if let Err(error) = registry.unregister(key) {
                            errors.push(error);
                        }
                    }
                }
            }
            result.error = Some(errors.join("; "));
            return result;
        }
        removed.push(key);
    }
    result.use_new = true;
    result
}

/// `persist(true)` saves the new settings; `persist(false)` restores the old settings.
pub fn change_shortcut<S: Eq>(
    old: Option<&S>,
    new: Option<&S>,
    registry: &mut impl ShortcutRegistration<S>,
    persist: impl FnMut(bool) -> Result<Option<String>, String>,
) -> ShortcutChange {
    change_shortcuts(
        old.map(std::slice::from_ref).unwrap_or(&[]),
        new.map(std::slice::from_ref).unwrap_or(&[]),
        registry,
        persist,
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::Cell;

    #[test]
    fn group_swap_reuses_keys_and_partial_conflict_rolls_back() {
        let mut registry = Registry {
            entries: vec!["old", "new"],
            fail_register: true,
            fail_remove_old: false,
            fail_remove_new: false,
        };
        let swapped = change_shortcuts(&["old", "new"], &["new", "old"], &mut registry, |_| {
            Ok(None)
        });
        assert!(swapped.use_new);
        registry.fail_register = false;
        let failed = change_shortcuts(&["old", "new"], &["extra", "old"], &mut registry, |_| {
            Err("disk full".into())
        });
        assert!(!failed.use_new);
        assert_eq!(registry.entries, ["old", "new"]);
    }

    #[test]
    fn group_remove_failure_restores_disk_and_disables_uncertain_keys() {
        let mut registry = Registry {
            entries: vec!["new", "old"],
            fail_register: false,
            fail_remove_old: true,
            fail_remove_new: false,
        };
        let saved = Cell::new(false);
        let result = change_shortcuts(&["new", "old"], &["extra"], &mut registry, |new| {
            saved.set(new);
            Ok(None)
        });
        assert!(!result.use_new && result.old_uncertain);
        assert!(!saved.get());
        assert!(registry.entries.contains(&"new") && registry.entries.contains(&"old"));
        assert!(!registry.entries.contains(&"extra"));
    }

    #[test]
    fn second_key_conflict_cleans_up_the_first_new_registration() {
        struct Partial(Vec<&'static str>);
        impl ShortcutRegistration<&'static str> for Partial {
            fn register(&mut self, key: &&'static str) -> Result<(), String> {
                if *key == "occupied" {
                    return Err("occupied".into());
                }
                self.0.push(key);
                Ok(())
            }
            fn unregister(&mut self, key: &&'static str) -> Result<(), String> {
                self.0.retain(|value| value != key);
                Ok(())
            }
        }
        let mut registry = Partial(vec!["old"]);
        let result = change_shortcuts(&["old"], &["first", "occupied"], &mut registry, |_| {
            panic!("must not save after a registration failure")
        });
        assert!(!result.use_new);
        assert_eq!(registry.0, ["old"]);
    }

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
    fn registration_conflict_can_retry_without_changing_saved_shortcuts() {
        let mut registry = Registry {
            entries: vec!["old"],
            fail_register: true,
            fail_remove_old: false,
            fail_remove_new: false,
        };
        let failed = change_shortcuts(&["old"], &["F1", "F3"], &mut registry, |_| {
            panic!("must not save after a registration conflict")
        });
        assert!(!failed.use_new && failed.error.is_some());
        assert_eq!(registry.entries, ["old"]);
        registry.fail_register = false;
        let retried = change_shortcuts(&["old"], &["F1", "F3"], &mut registry, |_| Ok(None));
        assert!(retried.use_new && retried.error.is_none());
        assert_eq!(registry.entries, ["F1", "F3"]);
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
