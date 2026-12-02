#[cfg(target_os = "macos")]
mod macos {
    use std::{
        io::{Read, Write},
        path::PathBuf,
        process::{Command, ExitStatus, Stdio},
        sync::OnceLock,
        thread,
        time::{Duration, Instant},
    };

    const HELPER: &str = "pinora-apple-translation";
    const MAX_RESULT_BYTES: u64 = 1024 * 1024;

    fn helper() -> Option<PathBuf> {
        let packaged = std::env::current_exe().ok()?.with_file_name(HELPER);
        if packaged.is_file() {
            return Some(packaged);
        }
        #[cfg(debug_assertions)]
        {
            let local = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
                .join("binaries")
                .join(HELPER);
            if local.is_file() {
                return Some(local);
            }
        }
        None
    }

    pub(super) fn available() -> bool {
        static SYSTEM_SUPPORTS_TRANSLATION: OnceLock<bool> = OnceLock::new();
        helper().is_some()
            && *SYSTEM_SUPPORTS_TRANSLATION.get_or_init(|| {
                Command::new("/usr/bin/sw_vers")
                    .arg("-productVersion")
                    .env_clear()
                    .output()
                    .ok()
                    .filter(|output| output.status.success())
                    .and_then(|output| String::from_utf8(output.stdout).ok())
                    .and_then(|version| version.trim().split('.').next()?.parse::<u32>().ok())
                    .is_some_and(|major| major >= 26)
            })
    }

    fn wait(child: &mut std::process::Child) -> Result<ExitStatus, String> {
        let deadline = Instant::now() + Duration::from_secs(50);
        while Instant::now() < deadline {
            if let Some(status) = child.try_wait().map_err(|_| "无法读取 Apple 翻译结果。")?
            {
                return Ok(status);
            }
            thread::sleep(Duration::from_millis(40));
        }
        Err("Apple 翻译超时，请分段重试。".into())
    }

    pub(super) fn translate(text: &str, target: &str) -> Result<String, String> {
        if !available() {
            return Err("Apple 原生翻译需要 macOS 26 或更新系统。".into());
        }
        let path = helper().ok_or("Apple 翻译组件不可用。")?;
        let mut child = Command::new(path)
            .arg(target)
            .env_clear()
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::null())
            .spawn()
            .map_err(|_| "无法启动 Apple 翻译。")?;
        let mut input = child.stdin.take().expect("configured as a pipe");
        let output = child.stdout.take().expect("configured as a pipe");
        thread::scope(|scope| {
            let writer = scope.spawn(move || input.write_all(text.as_bytes()));
            let reader = scope.spawn(move || {
                let mut bytes = Vec::new();
                output.take(MAX_RESULT_BYTES + 1).read_to_end(&mut bytes)?;
                Ok::<_, std::io::Error>(bytes)
            });
            let status = wait(&mut child);
            if status.is_err() {
                let _ = child.kill();
                let _ = child.wait();
            }
            let sent = writer.join().ok().and_then(Result::ok);
            let bytes = reader.join().ok().and_then(Result::ok);
            match status?.code() {
                Some(0) if sent.is_some() => {}
                Some(3) => {
                    return Err("未安装 Apple 翻译所需的语言包，或系统不支持该语言组合。".into())
                }
                Some(4) => return Err("Apple 翻译未能判断原文语言，请提供更完整的原文。".into()),
                _ => return Err("Apple 翻译失败，请重试或另选翻译服务。".into()),
            }
            let bytes = bytes.ok_or("无法读取 Apple 翻译结果。")?;
            if bytes.len() as u64 > MAX_RESULT_BYTES {
                return Err("译文超过大小上限，请分段重试。".into());
            }
            String::from_utf8(bytes).map_err(|_| "Apple 翻译返回了无法读取的文字。".into())
        })
    }
}

pub(super) fn available() -> bool {
    #[cfg(target_os = "macos")]
    return macos::available();
    #[cfg(not(target_os = "macos"))]
    false
}

pub(super) fn translate(text: &str, target: &str) -> Result<String, String> {
    #[cfg(target_os = "macos")]
    return macos::translate(text, target);
    #[cfg(not(target_os = "macos"))]
    {
        let _ = (text, target);
        Err("当前系统没有可用的 Apple 翻译。".into())
    }
}
