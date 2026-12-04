pub const ARGUMENT: &str = "--launch-at-login";

#[cfg(target_os = "windows")]
mod windows;

pub fn is_login_launch() -> bool {
    std::env::args_os().skip(1).any(|arg| arg == ARGUMENT)
}

#[cfg(target_os = "macos")]
pub fn migrate_macos_registration(app: &tauri::AppHandle) {
    if !tauri::is_dev() && macos_registration(app, None).is_err() {
        crate::diagnostics::record("login_startup.migration.failed");
    }
}

#[derive(serde::Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Registration {
    Disabled,
    Registered,
    Stale,
    #[cfg(target_os = "windows")]
    LegacyPathTooLong,
    #[cfg(target_os = "windows")]
    OtherInstallation,
    #[cfg(target_os = "windows")]
    Blocked,
    #[cfg(target_os = "windows")]
    ApprovalUnknown,
}

#[tauri::command]
pub fn login_startup(
    _app: tauri::AppHandle,
    enabled: Option<bool>,
) -> Result<Option<Registration>, String> {
    if tauri::is_dev() {
        return if enabled.is_some() {
            Err("请从安装版 Pinora 管理开机启动。".into())
        } else {
            Ok(None)
        };
    }

    #[cfg(target_os = "windows")]
    {
        windows::registration(enabled).map_err(|error| error.to_string())
    }

    #[cfg(target_os = "macos")]
    {
        macos_registration(&_app, enabled)
            .map(Some)
            .map_err(|error| error.to_string())
    }

    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        let _ = enabled;
        Ok(None)
    }
}

#[cfg(target_os = "macos")]
fn macos_registration(
    app: &tauri::AppHandle,
    enabled: Option<bool>,
) -> Result<Registration, Box<dyn std::error::Error>> {
    use std::{fs, io, path::Path};
    use tauri::Manager;

    #[derive(serde::Deserialize, serde::Serialize)]
    #[serde(rename_all = "PascalCase", deny_unknown_fields)]
    struct LaunchAgent {
        label: String,
        associated_bundle_identifiers: [String; 1],
        program_arguments: Vec<String>,
        run_at_load: bool,
    }

    let identifier = &app.config().identifier;
    let home = app.path().home_dir()?;
    let directory = home.join("Library/LaunchAgents");
    let path = directory.join(format!("{identifier}.plist"));
    match enabled {
        Some(true) => {
            let executable = std::env::current_exe()?.canonicalize()?;
            let install_message = "请将 Pinora 安装到“应用程序”文件夹并重新打开，再开启开机启动。";
            let bundle = app_bundle(&executable).ok_or(install_message)?;
            let system_apps = Path::new("/Applications").canonicalize();
            let system_install = system_apps
                .is_ok_and(|path| !path.starts_with("/Volumes") && bundle.starts_with(path));
            let user_install = home.canonicalize().is_ok_and(|home| {
                home.join("Applications")
                    .canonicalize()
                    .is_ok_and(|path| path.starts_with(&home) && bundle.starts_with(path))
            });
            if !system_install && !user_install {
                return Err(install_message.into());
            }
            let bundle = bundle.to_str().ok_or("安装路径无法写入启动项。")?;
            let agent = LaunchAgent {
                label: identifier.clone(),
                associated_bundle_identifiers: [identifier.clone()],
                program_arguments: macos_login_arguments(bundle).map(String::from).to_vec(),
                run_at_load: true,
            };
            fs::create_dir_all(&directory)?;
            let mut file = tempfile::NamedTempFile::new_in(directory)?;
            plist::to_writer_xml(file.as_file_mut(), &agent)?;
            file.persist(path)?;
            Ok(Registration::Registered)
        }
        Some(false) => match fs::remove_file(path) {
            Ok(()) => Ok(Registration::Disabled),
            Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(Registration::Disabled),
            Err(error) => Err(error.into()),
        },
        None => {
            let file = match fs::File::open(path) {
                Ok(file) => file,
                Err(error) if error.kind() == io::ErrorKind::NotFound => {
                    return Ok(Registration::Disabled)
                }
                Err(error) => return Err(error.into()),
            };
            let Ok(agent) = plist::from_reader::<_, LaunchAgent>(file) else {
                return Ok(Registration::Stale);
            };
            let executable = std::env::current_exe()
                .and_then(|path| path.canonicalize())
                .ok();
            let Some(bundle) = executable
                .as_deref()
                .and_then(app_bundle)
                .and_then(Path::to_str)
            else {
                return Ok(Registration::Stale);
            };
            if !agent.run_at_load
                || &agent.label != identifier
                || &agent.associated_bundle_identifiers[0] != identifier
            {
                return Ok(Registration::Stale);
            }
            if agent.program_arguments == macos_login_arguments(bundle) {
                Ok(Registration::Registered)
            } else if agent.program_arguments == ["/usr/bin/open", "-a", bundle] {
                // Migrate an existing registration without creating or enabling a new one.
                macos_registration(app, Some(true))
            } else {
                Ok(Registration::Stale)
            }
        }
    }
}

#[cfg(target_os = "macos")]
fn macos_login_arguments(bundle: &str) -> [&str; 7] {
    // Start without a Reopen event; the instance guard exits if Pinora is already running.
    [
        "/usr/bin/open",
        "-g",
        "-n",
        "-a",
        bundle,
        "--args",
        ARGUMENT,
    ]
}

#[cfg(target_os = "macos")]
fn app_bundle(executable: &std::path::Path) -> Option<&std::path::Path> {
    executable
        .ancestors()
        .nth(3)
        .filter(|directory| directory.extension().is_some_and(|ext| ext == "app"))
}
