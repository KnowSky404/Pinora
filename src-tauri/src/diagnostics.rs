use std::{
    fs::File,
    io::Write,
    sync::{Mutex, OnceLock},
    time::{SystemTime, UNIX_EPOCH},
};
#[cfg(any(windows, test))]
use std::{
    fs::{self, OpenOptions},
    path::Path,
};

static LOG: OnceLock<Mutex<File>> = OnceLock::new();
#[cfg(any(windows, test))]
const MAX_LOG_BYTES: u64 = 256 * 1024;

#[cfg(any(windows, test))]
fn open_log(directory: &Path) -> std::io::Result<File> {
    fs::create_dir_all(directory)?;
    let path = directory.join("startup.log");
    if fs::metadata(&path).is_ok_and(|metadata| metadata.len() >= MAX_LOG_BYTES) {
        fs::rename(&path, directory.join("startup.previous.log"))?;
    }
    OpenOptions::new().create(true).append(true).open(path)
}

pub fn init() {
    #[cfg(windows)]
    if let Some(parent) = std::env::var_os("LOCALAPPDATA") {
        let directory = std::path::PathBuf::from(parent)
            .join("uk.knowsky.pinora")
            .join("logs");
        match open_log(&directory) {
            Ok(file) => {
                let _ = LOG.set(Mutex::new(file));
            }
            Err(error) => eprintln!("Cannot open startup log: {error}"),
        }
    }
    record("process.start");
}

pub fn record(stage: &str) {
    let milliseconds = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis();
    if let Some(log) = LOG.get() {
        if let Ok(mut file) = log.try_lock() {
            let _ = writeln!(file, "{milliseconds} pid={} {stage}", std::process::id());
            let _ = file.flush();
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn startup_log_appends_and_retains_previous_run_when_rotating() {
        let directory = std::env::temp_dir().join(format!(
            "pinora-log-{}-{}",
            std::process::id(),
            SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        ));
        let mut file = open_log(&directory).unwrap();
        file.write_all(b"first\n").unwrap();
        drop(file);
        let file = open_log(&directory).unwrap();
        assert_eq!(fs::read(directory.join("startup.log")).unwrap(), b"first\n");
        file.set_len(MAX_LOG_BYTES).unwrap();
        drop(file);
        drop(open_log(&directory).unwrap());
        assert_eq!(
            fs::metadata(directory.join("startup.previous.log"))
                .unwrap()
                .len(),
            MAX_LOG_BYTES
        );
        assert_eq!(
            fs::metadata(directory.join("startup.log")).unwrap().len(),
            0
        );
        fs::remove_dir_all(directory).unwrap();
    }
}
