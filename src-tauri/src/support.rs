#[cfg(windows)]
use tauri::Manager;
use tauri::WebviewWindow;

#[tauri::command]
pub async fn open_logs_directory(window: WebviewWindow) -> Result<(), String> {
    if window.label() != "main" {
        return Err("Main window required".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        #[cfg(target_os = "windows")]
        {
            let directory =
                crate::diagnostics::log_directory(&window.app_handle().config().identifier)?;
            std::fs::create_dir_all(&directory)
                .map_err(|error| format!("无法创建日志目录：{error}"))?;
            std::process::Command::new("explorer.exe")
                .arg(directory)
                .spawn()
                .map_err(|error| format!("无法打开日志目录：{error}"))?;
            Ok(())
        }
        #[cfg(not(target_os = "windows"))]
        Err("当前平台尚未启用文件日志。".into())
    })
    .await
    .map_err(|error| error.to_string())?
}
