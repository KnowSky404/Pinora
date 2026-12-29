using Microsoft.Win32;

namespace Pinora.Platform.Windows;

public enum LoginStartupState { RequiresInstallation, OwnedByAnotherInstallation, Off, Registered, Blocked }

public static class LoginStartup
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Receipt = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + ShellIdentity.InstallerId + "_is1";
    private const string Name = ShellIdentity.StartupName;

    public static string? Command(string? path, string? location)
    {
        if (path == null || string.IsNullOrWhiteSpace(location) || !Path.IsPathFullyQualified(location)
            || location.StartsWith(@"\\", StringComparison.Ordinal) || path.Contains('"') ||
            !string.Equals(Path.Combine(location, "Pinora.exe"), path, StringComparison.OrdinalIgnoreCase))
            return null;
        string command = $"\"{path}\" --launch-at-login";
        return command.Length <= 260 ? command : null;
    }

    public static LoginStartupState Change(bool? enabled = null)
    {
        using var receipt = Registry.CurrentUser.OpenSubKey(Receipt);
        var command = Command(Environment.ProcessPath, receipt?.GetValue("InstallLocation") as string);
        if (command == null)
            return LoginStartupState.RequiresInstallation;
        using var run = Registry.CurrentUser.OpenSubKey(Run, writable: enabled.HasValue);
        var value = run?.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value != null && (run!.GetValueKind(Name) != RegistryValueKind.String ||
            !string.Equals(value as string, command, StringComparison.OrdinalIgnoreCase)))
            return LoginStartupState.OwnedByAnotherInstallation;
        if (enabled == true && value == null)
        {
            using var created = run == null ? Registry.CurrentUser.CreateSubKey(Run) : null;
            (run ?? created)!.SetValue(Name, command, RegistryValueKind.String);
        }
        else if (enabled == false && value != null)
            run!.DeleteValue(Name, false);
        bool active = enabled ?? value != null;
        if (!active)
            return LoginStartupState.Off;
        using var approval = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
        return approval?.GetValue(Name) is byte[] { Length: > 0 } state && (state[0] & 1) != 0
            ? LoginStartupState.Blocked : LoginStartupState.Registered;
    }
}
