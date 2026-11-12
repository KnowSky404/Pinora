use std::time::{Duration, Instant};

pub(crate) struct BoundsTiming {
    pub attempts: u32,
    pub elapsed: Duration,
    pub query: Duration,
    pub retry_wait: Duration,
}

pub(crate) fn wait_for_window_bounds(
    timeout: Duration,
    mut check: impl FnMut() -> Result<bool, String>,
) -> Result<BoundsTiming, String> {
    let started = Instant::now();
    let deadline = started + timeout;
    let mut timing = BoundsTiming {
        attempts: 0,
        elapsed: Duration::ZERO,
        query: Duration::ZERO,
        retry_wait: Duration::ZERO,
    };
    loop {
        timing.attempts += 1;
        let query_started = Instant::now();
        let matches = check()?;
        timing.query += query_started.elapsed();
        if matches {
            timing.elapsed = started.elapsed();
            return Ok(timing);
        }
        if Instant::now() >= deadline {
            return Err(
                "Selection window could not cover the desktop; refresh displays and retry".into(),
            );
        }
        let waiting = Instant::now();
        std::thread::sleep(Duration::from_millis(16));
        timing.retry_wait += waiting.elapsed();
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn accepts_first_match_without_waiting() {
        let timing = wait_for_window_bounds(Duration::ZERO, || Ok(true)).unwrap();
        assert_eq!(timing.attempts, 1);
        assert_eq!(timing.retry_wait, Duration::ZERO);
    }

    #[test]
    fn retries_mismatch_until_geometry_matches() {
        let mut checks = 0;
        let timing = wait_for_window_bounds(Duration::from_secs(1), || {
            checks += 1;
            Ok(checks == 2)
        })
        .unwrap();
        assert_eq!(timing.attempts, 2);
        assert!(timing.retry_wait >= Duration::from_millis(16));
    }

    #[test]
    fn propagates_query_failure_after_retry() {
        let mut checks = 0;
        let result = wait_for_window_bounds(Duration::from_secs(1), || {
            checks += 1;
            if checks == 1 {
                Ok(false)
            } else {
                Err("window destroyed".into())
            }
        });
        assert_eq!(result.err().unwrap(), "window destroyed");
        assert_eq!(checks, 2);
    }

    #[test]
    fn rejects_mismatch_at_deadline() {
        let mut checks = 0;
        let result = wait_for_window_bounds(Duration::ZERO, || {
            checks += 1;
            Ok(false)
        });
        assert!(result
            .err()
            .unwrap()
            .contains("could not cover the desktop"));
        assert_eq!(checks, 1);
    }
}
