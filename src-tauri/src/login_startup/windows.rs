use std::{
    ffi::{OsStr, OsString},
    io,
    os::windows::{
        ffi::{OsStrExt, OsStringExt},
        fs::MetadataExt,
    },
    path::{Path, PathBuf},
};

use winreg::{
    enums::{HKEY_CURRENT_USER, KEY_SET_VALUE, REG_BINARY},
    RegKey,
};

use super::{Registration, ARGUMENT};

const MAX_RUN_COMMAND_UNITS: usize = 260;
const RUN: &str = r"Software\Microsoft\Windows\CurrentVersion\Run";
const APPROVAL: &str = r"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
const UNINSTALL: &str = r"Software\Microsoft\Windows\CurrentVersion\Uninstall\Pinora";
const NSIS: &str = "Pinora";
const SCOOP: &str = "Pinora.Scoop";
const EXE: &str = "pinora.exe";

#[cfg_attr(test, derive(Clone))]
struct Installation {
    name: &'static str,
    other_name: &'static str,
    executable: OsString,
}

impl Installation {
    fn matches(&self, command: &OsStr) -> bool {
        // The NSIS installer also recognizes the original command without arguments.
        (self.name == NSIS && command.eq_ignore_ascii_case(&self.executable))
            || run_command(&self.executable)
                .is_some_and(|expected| command.eq_ignore_ascii_case(&expected))
    }
}

pub(super) fn registration(enabled: Option<bool>) -> io::Result<Option<Registration>> {
    let user = RegKey::predef(HKEY_CURRENT_USER);
    let path = std::env::current_exe()?;
    let actual = path.canonicalize()?;
    let receipt = user
        .open_subkey(UNINSTALL)
        .and_then(|key| key.get_value::<OsString, _>("DisplayIcon"))
        .ok();
    let installation = if let Some(command) =
        receipt.filter(|command| resolve_quoted_executable(command).as_ref() == Some(&actual))
    {
        Installation {
            name: NSIS,
            other_name: SCOOP,
            executable: command,
        }
    } else if let Some(stable) = scoop_executable(&path, &actual) {
        Installation {
            name: SCOOP,
            other_name: NSIS,
            executable: quote_path(&stable),
        }
    } else {
        return if enabled.is_some() {
            Err(io::Error::other(
                "请从 NSIS 安装版或使用 current 目录链接的 Scoop 安装版管理开机启动。",
            ))
        } else {
            Ok(None)
        };
    };
    manage_registration(&user, &installation, enabled).map(Some)
}

fn manage_registration(
    registry: &RegKey,
    installation: &Installation,
    enabled: Option<bool>,
) -> io::Result<Registration> {
    let entry = |name| match registry
        .open_subkey(RUN)
        .and_then(|key| key.get_raw_value(name))
    {
        Ok(value) => Ok(Some(value)),
        Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(None),
        Err(error) => Err(error),
    };
    let registered = entry(installation.name)?;
    if let Some(value) = &registered {
        use winreg::{enums::REG_SZ, types::FromRegValue};
        let owned = value.vtype == REG_SZ
            && OsString::from_reg_value(value).is_ok_and(|command| installation.matches(&command));
        if !owned {
            return if enabled.is_none() {
                Ok(Registration::OtherInstallation)
            } else {
                Err(io::Error::other(
                    "现有启动项属于其他安装或路径。请先在原安装中关闭开机启动。",
                ))
            };
        }
    }

    if enabled == Some(false) {
        if registered.is_some() {
            registry
                .open_subkey_with_flags(RUN, KEY_SET_VALUE)?
                .delete_value(installation.name)?;
        }
        return Ok(Registration::Disabled);
    }

    if registered.is_none() && entry(installation.other_name)?.is_some() {
        return if enabled.is_none() {
            Ok(Registration::OtherInstallation)
        } else {
            Err(io::Error::other("请先在另一安装渠道中关闭开机启动。"))
        };
    }

    let command = run_command(&installation.executable);
    if enabled == Some(true) {
        let command = command.as_ref().ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::InvalidInput,
                "安装路径太长，请安装到较短的路径后开启开机启动。",
            )
        })?;
        registry
            .create_subkey_with_flags(RUN, KEY_SET_VALUE)?
            .0
            .set_value(installation.name, command)?;
    } else if registered.is_none() {
        return Ok(Registration::Disabled);
    }

    let status = approved_status(registry, installation.name);
    if matches!(status, Registration::Registered) && installation.name == NSIS {
        if command.is_none() {
            return Ok(Registration::LegacyPathTooLong);
        }
        use winreg::types::FromRegValue;
        if enabled.is_none()
            && registered.is_some_and(|value| {
                OsString::from_reg_value(&value)
                    .is_ok_and(|value| value.eq_ignore_ascii_case(&installation.executable))
            })
        {
            return Ok(Registration::Stale);
        }
    }
    Ok(status)
}

fn scoop_executable(path: &Path, actual: &Path) -> Option<PathBuf> {
    let version = path.parent()?;
    let app = version.parent()?;
    let name_is = |path: &Path, name| {
        path.file_name()
            .is_some_and(|part| part.eq_ignore_ascii_case(name))
    };
    if !name_is(path, EXE) || !name_is(app, "pinora") || !name_is(app.parent()?, "apps") {
        return None;
    }
    if actual.parent()?.parent()? != app.canonicalize().ok()? {
        return None;
    }
    let current = app.join("current");
    // Scoop maintains the junction on upgrade. A regular directory called current
    // or an old version outside the junction is not a stable Scoop launch target.
    const REPARSE_POINT: u32 = 0x0400;
    if std::fs::symlink_metadata(&current).ok()?.file_attributes() & REPARSE_POINT == 0 {
        return None;
    }
    let stable = current.join(EXE);
    (stable.canonicalize().ok()?.as_path() == actual).then_some(stable)
}

fn quote_path(path: &Path) -> OsString {
    let mut quoted = OsString::from("\"");
    quoted.push(path);
    quoted.push("\"");
    quoted
}

fn run_command(executable: &OsStr) -> Option<OsString> {
    let mut command = executable.to_os_string();
    command.push(" ");
    command.push(ARGUMENT);
    (command.encode_wide().count() <= MAX_RUN_COMMAND_UNITS).then_some(command)
}

fn approved_status(registry: &RegKey, name: &str) -> Registration {
    // Windows marks disabled Run entries in Startup Apps without deleting the Run value.
    match registry
        .open_subkey(APPROVAL)
        .and_then(|key| key.get_raw_value(name))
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

fn resolve_quoted_executable(command: &OsStr) -> Option<PathBuf> {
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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn resolves_only_a_quoted_absolute_executable() {
        let executable = std::env::current_exe().unwrap();
        let mut command = quote_path(&executable);
        assert_eq!(
            resolve_quoted_executable(&command),
            Some(executable.canonicalize().unwrap())
        );
        command.push(" --other-argument");
        assert!(resolve_quoted_executable(&command).is_none());
    }

    #[test]
    fn command_limit_counts_utf16_units_after_adding_the_argument() {
        let available = MAX_RUN_COMMAND_UNITS - ARGUMENT.len() - 1;
        let mut command = OsString::from(format!("\"{}🙂\"", "a".repeat(available - 4)));
        assert_eq!(
            run_command(&command).unwrap().encode_wide().count(),
            MAX_RUN_COMMAND_UNITS
        );
        command.push("a");
        assert!(run_command(&command).is_none());
    }

    fn fixture() -> String {
        format!(
            "Pinora test {} {}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        )
    }

    fn junction(link: &Path, target: &Path) {
        let mut arguments = OsString::from("/d /c mklink /J \"");
        arguments.push(link);
        arguments.push("\" \"");
        arguments.push(target);
        arguments.push("\"");
        use std::os::windows::process::CommandExt;
        let status = std::process::Command::new("cmd.exe")
            .raw_arg(arguments)
            .status()
            .unwrap();
        assert!(status.success());
    }

    #[test]
    fn scoop_junction_tracks_upgrade_and_rejects_inactive_versions() {
        let root = std::env::temp_dir().join(fixture());
        let app = root.join("apps").join("pinora");
        let old = app.join("1.0.0");
        let new = app.join("2.0.0");
        let current = app.join("current");
        for path in [&old, &new, &current] {
            std::fs::create_dir_all(path).unwrap();
            std::fs::write(path.join(EXE), b"fixture").unwrap();
        }
        let old_exe = old.join(EXE);
        let new_exe = new.join(EXE);
        let stable = current.join(EXE);
        assert!(scoop_executable(&stable, &stable.canonicalize().unwrap()).is_none());
        std::fs::remove_dir_all(&current).unwrap();
        junction(&current, &old);
        assert_eq!(
            scoop_executable(&old_exe, &old_exe.canonicalize().unwrap()),
            Some(stable.clone())
        );
        assert_eq!(
            scoop_executable(&stable, &stable.canonicalize().unwrap()),
            Some(stable.clone())
        );
        std::fs::remove_dir(&current).unwrap();
        assert!(scoop_executable(&old_exe, &old_exe.canonicalize().unwrap()).is_none());
        junction(&current, &new);
        assert!(scoop_executable(&old_exe, &old_exe.canonicalize().unwrap()).is_none());
        assert_eq!(
            scoop_executable(&new_exe, &new_exe.canonicalize().unwrap()),
            Some(stable.clone())
        );
        assert!(run_command(&quote_path(&stable))
            .unwrap()
            .to_string_lossy()
            .ends_with(r#"current\pinora.exe" --launch-at-login"#));
        std::fs::remove_dir(&current).unwrap();
        std::fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn registry_changes_are_scoped_to_an_owned_installation() {
        let user = RegKey::predef(HKEY_CURRENT_USER);
        let path = format!(r"Software\{}", fixture());
        let (registry, _) = user.create_subkey(&path).unwrap();
        let scoop = Installation {
            name: SCOOP,
            other_name: NSIS,
            executable: OsString::from(r#""C:\Scoop Space\apps\pinora\current\pinora.exe""#),
        };
        let second_root = Installation {
            executable: OsString::from(r#""D:\scoop\apps\pinora\current\pinora.exe""#),
            ..scoop.clone()
        };
        let nsis = Installation {
            name: NSIS,
            other_name: SCOOP,
            executable: OsString::from(r#""C:\Program Files\Pinora\pinora.exe""#),
        };
        assert!(matches!(
            manage_registration(&registry, &scoop, Some(true)).unwrap(),
            Registration::Registered
        ));
        assert!(matches!(
            manage_registration(&registry, &nsis, None).unwrap(),
            Registration::OtherInstallation
        ));
        assert!(manage_registration(&registry, &nsis, Some(true)).is_err());
        assert!(manage_registration(&registry, &second_root, Some(false)).is_err());
        assert!(manage_registration(&registry, &second_root, Some(true)).is_err());

        // Simulate coexistence with a legacy installer that used its own Run name.
        let run = registry.open_subkey_with_flags(RUN, KEY_SET_VALUE).unwrap();
        run.set_value(NSIS, &nsis.executable).unwrap();
        assert!(matches!(
            manage_registration(&registry, &nsis, None).unwrap(),
            Registration::Stale
        ));
        assert!(matches!(
            manage_registration(&registry, &scoop, Some(false)).unwrap(),
            Registration::Disabled
        ));
        let run = registry.open_subkey(RUN).unwrap();
        assert_eq!(run.get_value::<OsString, _>(NSIS).unwrap(), nsis.executable);
        assert!(run.get_raw_value(SCOOP).is_err());

        drop(registry);
        user.delete_subkey_all(path).unwrap();
    }
}
