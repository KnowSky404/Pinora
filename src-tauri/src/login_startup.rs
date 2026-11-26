pub const ARGUMENT: &str = "--launch-at-login";

#[cfg(target_os = "windows")]
const MAX_RUN_COMMAND_UNITS: usize = 260;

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
        windows_registration(enabled)
            .map(Some)
            .map_err(|error| error.to_string())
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

#[cfg(target_os = "windows")]
fn windows_registration(enabled: Option<bool>) -> std::io::Result<Registration> {
    use std::{
        ffi::OsString,
        io,
        os::windows::ffi::{OsStrExt, OsStringExt},
    };
    use winreg::{
        enums::{HKEY_CURRENT_USER, KEY_SET_VALUE, REG_SZ},
        types::FromRegValue,
        RegKey,
    };

    const RUN: &str = r"Software\Microsoft\Windows\CurrentVersion\Run";
    const UNINSTALL: &str = r"Software\Microsoft\Windows\CurrentVersion\Uninstall\Pinora";
    // The Windows uninstaller removes this value when Pinora is uninstalled.
    const NAME: &str = "Pinora";
    let user = RegKey::predef(HKEY_CURRENT_USER);

    if enabled == Some(false) {
        return match user
            .open_subkey_with_flags(RUN, KEY_SET_VALUE)
            .and_then(|key| key.delete_value(NAME))
        {
            Ok(()) => Ok(Registration::Disabled),
            Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(Registration::Disabled),
            Err(error) => Err(error),
        };
    }

    let actual_path = std::env::current_exe()
        .and_then(|path| path.canonicalize())
        .ok();
    // The NSIS receipt records the complete executable path in DisplayIcon.
    let installed_command = actual_path.as_ref().and_then(|path| {
        user.open_subkey(UNINSTALL)
            .and_then(|key| key.get_value::<OsString, _>("DisplayIcon"))
            .ok()
            .filter(|command| resolve_windows_command(command).as_ref() == Some(path))
    });
    if enabled == Some(true) {
        let command = installed_command
            .ok_or_else(|| io::Error::other("请从 NSIS 安装版 Pinora 开启开机启动。"))?;
        let command = windows_run_command(command).ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::InvalidInput,
                "安装路径太长，请安装到较短的路径后开启开机启动。",
            )
        })?;
        user.create_subkey_with_flags(RUN, KEY_SET_VALUE)?
            .0
            .set_value(NAME, &command)?;
        return Ok(windows_registered_status(&user));
    }

    let registered = match user
        .open_subkey(RUN)
        .and_then(|key| key.get_raw_value(NAME))
    {
        Ok(registered) => registered,
        Err(error) if error.kind() == io::ErrorKind::NotFound => {
            return Ok(Registration::Disabled);
        }
        Err(error) => return Err(error),
    };
    if installed_command.is_none() || registered.vtype != REG_SZ {
        return Ok(Registration::Stale);
    }
    let Ok(command) = OsString::from_reg_value(&registered) else {
        return Ok(Registration::Stale);
    };
    let wide: Vec<_> = command.encode_wide().collect();
    if wide.len() > MAX_RUN_COMMAND_UNITS {
        return Ok(Registration::Stale);
    }
    let suffix: Vec<_> = format!(" {ARGUMENT}").encode_utf16().collect();
    if let Some(executable) = wide.strip_suffix(suffix.as_slice()) {
        if resolve_windows_command(&OsString::from_wide(executable)) == actual_path {
            return Ok(windows_registered_status(&user));
        }
    } else if resolve_windows_command(&command) == actual_path
        && windows_run_command(command).is_none()
    {
        return Ok(match windows_registered_status(&user) {
            Registration::Registered => Registration::LegacyPathTooLong,
            status => status,
        });
    }
    Ok(Registration::Stale)
}

#[cfg(target_os = "windows")]
fn windows_run_command(mut command: std::ffi::OsString) -> Option<std::ffi::OsString> {
    use std::os::windows::ffi::OsStrExt;

    command.push(" ");
    command.push(ARGUMENT);
    (command.encode_wide().count() <= MAX_RUN_COMMAND_UNITS).then_some(command)
}

#[cfg(target_os = "windows")]
fn windows_registered_status(user: &winreg::RegKey) -> Registration {
    use std::io;
    use winreg::enums::REG_BINARY;

    // Windows marks disabled Run entries in Startup Apps without deleting the Run value.
    match user
        .open_subkey(r"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run")
        .and_then(|key| key.get_raw_value("Pinora"))
    {
        Ok(value) if value.vtype == REG_BINARY && value.bytes.len() >= 12 => {
            match value.bytes[..4] {
                [2 | 6, 0, 0, 0] => Registration::Registered,
                [3 | 7, 0, 0, 0] => Registration::Blocked,
                _ => Registration::ApprovalUnknown,
            }
        }
        Err(error) if error.kind() == io::ErrorKind::NotFound => Registration::Registered,
        _ => Registration::ApprovalUnknown,
    }
}

#[cfg(target_os = "windows")]
fn resolve_windows_command(command: &std::ffi::OsStr) -> Option<std::path::PathBuf> {
    use std::{
        ffi::OsString,
        os::windows::ffi::{OsStrExt, OsStringExt},
        path::PathBuf,
    };

    const QUOTE: u16 = b'"' as u16;
    let wide: Vec<_> = command.encode_wide().collect();
    let [QUOTE, target @ .., QUOTE] = wide.as_slice() else {
        return None;
    };
    if target.contains(&QUOTE) {
        return None;
    }
    let path = PathBuf::from(OsString::from_wide(target));
    if !path.is_absolute() {
        return None;
    }
    path.canonicalize().ok()
}

#[cfg(all(target_os = "windows", test))]
#[test]
fn windows_startup_command_resolves_only_a_quoted_executable() {
    use std::ffi::OsString;

    let executable = std::env::current_exe().unwrap();
    let mut command = OsString::from("\"");
    command.push(&executable);
    command.push("\"");
    assert_eq!(
        resolve_windows_command(&command),
        Some(executable.canonicalize().unwrap())
    );
    command.push(" --other-argument");
    assert!(resolve_windows_command(&command).is_none());
}

#[cfg(all(target_os = "windows", test))]
#[test]
fn windows_startup_command_limit_counts_utf16_units_after_adding_the_argument() {
    use std::{ffi::OsString, os::windows::ffi::OsStrExt};

    let available = MAX_RUN_COMMAND_UNITS - ARGUMENT.len() - 1;
    let mut command = OsString::from(format!("\"{}🙂\"", "a".repeat(available - 4)));
    assert_eq!(
        windows_run_command(command.clone())
            .unwrap()
            .encode_wide()
            .count(),
        MAX_RUN_COMMAND_UNITS,
    );
    command.push("a");
    assert!(windows_run_command(command).is_none());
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
