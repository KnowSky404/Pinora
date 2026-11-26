#[cfg(any(windows, test))]
use std::{
    fs::{self, File, OpenOptions},
    io::Write,
    path::{Path, PathBuf},
    sync::OnceLock,
};
use std::{
    sync::{
        atomic::{AtomicU64, Ordering},
        Mutex,
    },
    time::{Instant, SystemTime, UNIX_EPOCH},
};

#[cfg(any(windows, test))]
static LOG: OnceLock<Mutex<Log>> = OnceLock::new();
#[cfg(any(windows, test))]
const MAX_LOG_BYTES: u64 = 256 * 1024;
static NEXT_CAPTURE: AtomicU64 = AtomicU64::new(1);
static CAPTURE: Mutex<Option<(u64, Instant, Instant)>> = Mutex::new(None);

#[cfg(any(windows, test))]
struct Log {
    directory: PathBuf,
    file: Option<File>,
    bytes: u64,
}

#[cfg(any(windows, test))]
impl Log {
    fn open(directory: &Path) -> std::io::Result<Self> {
        fs::create_dir_all(directory)?;
        let path = directory.join("startup.log");
        let bytes = fs::metadata(&path).map_or(0, |metadata| metadata.len());
        let mut log = Self {
            directory: directory.to_owned(),
            file: None,
            bytes,
        };
        log.reopen()?;
        Ok(log)
    }

    fn reopen(&mut self) -> std::io::Result<()> {
        let path = self.directory.join("startup.log");
        if self.bytes >= MAX_LOG_BYTES {
            drop(self.file.take());
            fs::rename(&path, self.directory.join("startup.previous.log"))?;
            self.bytes = 0;
        }
        if self.file.is_none() {
            self.file = Some(OpenOptions::new().create(true).append(true).open(path)?);
        }
        Ok(())
    }

    fn append(&mut self, line: &str) -> std::io::Result<()> {
        self.reopen()?;
        if let Some(file) = &mut self.file {
            file.write_all(line.as_bytes())?;
            self.bytes += line.len() as u64;
        }
        Ok(())
    }
}

#[cfg(windows)]
pub(crate) fn log_directory(identifier: &str) -> Result<PathBuf, String> {
    let parent = std::env::var_os("LOCALAPPDATA").ok_or("无法确定本机日志目录。")?;
    Ok(Path::new(&parent).join(identifier).join("logs"))
}

pub fn init(identifier: &str, primary: bool) {
    #[cfg(not(windows))]
    let _ = (identifier, primary);
    #[cfg(windows)]
    match log_directory(identifier).and_then(|directory| {
        if primary {
            let profile = directory.parent().ok_or("无法确定本机日志目录。")?;
            let legacy = profile.with_file_name(crate::app_profile::LEGACY_PROFILE_DIRECTORY);
            if let Err(error) = crate::app_profile::move_entry(&legacy, profile, "logs") {
                eprintln!("Cannot migrate startup logs: {error}");
            }
        } else if !directory.is_dir() {
            // A secondary launch must leave the destination free for the primary migration.
            return Ok(None);
        }
        Log::open(&directory)
            .map(Some)
            .map_err(|error| error.to_string())
    }) {
        Ok(Some(log)) => {
            let _ = LOG.set(Mutex::new(log));
        }
        Ok(None) => {}
        Err(error) => eprintln!("Cannot open startup log: {error}"),
    }
    record("process.start");
    record(concat!("build.version=", env!("CARGO_PKG_VERSION")));
}

/// Start only while holding the capture gate so rejected requests cannot replace this trace.
pub struct CaptureTrace {
    id: u64,
    outcome: &'static str,
}

impl CaptureTrace {
    pub fn begin(requested: Instant) -> Self {
        let id = NEXT_CAPTURE.fetch_add(1, Ordering::Relaxed);
        if let Ok(mut capture) = CAPTURE.lock() {
            *capture = Some((id, requested, requested));
        }
        record("capture.request");
        Self {
            id,
            outcome: "capture.failed",
        }
    }

    pub fn finish(&mut self, outcome: &'static str) {
        self.outcome = outcome;
    }
}

impl Drop for CaptureTrace {
    fn drop(&mut self) {
        record(self.outcome);
        if let Ok(mut capture) = CAPTURE.lock() {
            if capture.is_some_and(|(id, _, _)| id == self.id) {
                *capture = None;
            }
        }
    }
}

fn line(stage: &str) -> String {
    let milliseconds = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis();
    let mut line = format!("{milliseconds} pid={} {stage}", std::process::id());
    if stage.starts_with("capture.") {
        if let Ok(mut capture) = CAPTURE.try_lock() {
            if let Some((id, started, previous)) = capture.as_mut() {
                let now = Instant::now();
                line.push_str(&format!(
                    " capture_id={id} elapsed_ms={} step_ms={}",
                    now.duration_since(*started).as_millis(),
                    now.duration_since(*previous).as_millis()
                ));
                *previous = now;
            }
        }
    }
    line.push('\n');
    line
}

pub fn record(stage: &str) {
    let line = line(stage);
    #[cfg(any(windows, test))]
    if let Some(log) = LOG.get() {
        if let Ok(mut log) = log.try_lock() {
            let _ = log.append(&line);
        }
    }
    #[cfg(not(any(windows, test)))]
    let _ = line;
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn startup_log_appends_and_rotates_during_the_same_run() {
        let directory = std::env::temp_dir().join(format!(
            "pinora-log-{}-{}",
            std::process::id(),
            SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        ));
        let mut log = Log::open(&directory).unwrap();
        log.append("first\n").unwrap();
        drop(log);
        let mut log = Log::open(&directory).unwrap();
        assert_eq!(fs::read(directory.join("startup.log")).unwrap(), b"first\n");
        log.append(&"x".repeat(MAX_LOG_BYTES as usize)).unwrap();
        log.append("after rotation\n").unwrap();
        assert_eq!(
            fs::metadata(directory.join("startup.previous.log"))
                .unwrap()
                .len(),
            MAX_LOG_BYTES + 6
        );
        assert_eq!(
            fs::read(directory.join("startup.log")).unwrap(),
            b"after rotation\n"
        );
        drop(log);
        fs::remove_dir_all(directory).unwrap();
    }

    #[test]
    fn capture_stages_share_an_identity_and_elapsed_time_until_the_guard_drops() {
        let requested = Instant::now() - std::time::Duration::from_millis(30);
        let mut trace = CaptureTrace::begin(requested);
        let first = line("capture.snapshot.begin");
        assert!(first.contains(&format!("capture_id={}", trace.id)));
        let elapsed = first.split("elapsed_ms=").nth(1).unwrap();
        assert!(
            elapsed
                .split_whitespace()
                .next()
                .unwrap()
                .parse::<u128>()
                .unwrap()
                >= 30
        );
        assert!(line("capture.overlay.shown").contains(&format!("capture_id={}", trace.id)));
        trace.finish("capture.completed");
        drop(trace);
        assert!(!line("capture.idle").contains("capture_id="));
        let next = CaptureTrace::begin(Instant::now());
        assert!(!first.contains(&format!("capture_id={} ", next.id)));
    }
}
