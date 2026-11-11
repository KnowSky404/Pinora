pub(super) fn with_cached_device<T, R>(
    cache: &mut Option<T>,
    healthy: impl FnOnce(&T) -> bool,
    create: impl FnOnce() -> Result<T, String>,
    capture: impl FnOnce(&T) -> Result<R, String>,
) -> Result<R, String> {
    if cache.as_ref().is_some_and(|device| !healthy(device)) {
        *cache = None;
    }
    if cache.is_none() {
        *cache = Some(create()?);
    }
    let result = capture(cache.as_ref().ok_or("Graphics device unavailable")?);
    if result.is_err() {
        *cache = None;
    }
    result
}

#[cfg(test)]
mod tests {
    use super::with_cached_device;

    #[test]
    fn healthy_device_is_reused_without_creating_another() {
        let mut cache = None;
        let first = with_cached_device(&mut cache, |_| true, || Ok(7), |device| Ok(*device));
        assert_eq!(first.unwrap(), 7);
        let next = with_cached_device(
            &mut cache,
            |_| true,
            || panic!("healthy device must be reused"),
            |device| Ok(*device),
        );
        assert_eq!(next.unwrap(), 7);
    }

    #[test]
    fn lost_device_is_replaced_before_capture() {
        let mut cache = Some(7);
        assert_eq!(
            with_cached_device(&mut cache, |_| false, || Ok(8), |device| Ok(*device)).unwrap(),
            8
        );
    }

    #[test]
    fn capture_failure_clears_device_and_next_request_recreates_it() {
        let mut cache = Some(7);
        assert!(with_cached_device(
            &mut cache,
            |_| true,
            || Ok(8),
            |_| Err::<(), _>("lost".into())
        )
        .is_err());
        assert_eq!(cache, None);
        assert_eq!(
            with_cached_device(&mut cache, |_| true, || Ok(9), |device| Ok(*device)).unwrap(),
            9
        );
    }

    #[test]
    fn creation_failure_keeps_cache_empty() {
        let mut cache: Option<u8> = None;
        assert!(with_cached_device(
            &mut cache,
            |_| true,
            || Err("create failed".into()),
            |_| Ok(())
        )
        .is_err());
        assert_eq!(cache, None);
    }
}
