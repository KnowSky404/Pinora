using Microsoft.Win32;

namespace Pinora.Platform.Windows;

public static class LoginStartup
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Receipt = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}_is1";
    private const string Name = "Pinora.Native";

    public static string? Command(string? path, string? location)
    {
        if (path == null || string.IsNullOrWhiteSpace(location) || !Path.IsPathFullyQualified(location)
            || location.StartsWith(@"\\", StringComparison.Ordinal) || path.Contains('"') ||
            !string.Equals(Path.Combine(location, "Pinora.exe"), path, StringComparison.OrdinalIgnoreCase))
            return null;
        string command = $"\"{path}\" --launch-at-login";
        return command.Length <= 260 ? command : null;
    }

    public static (bool? Enabled, string Status) Change(bool? enabled = null)
    {
        using var receipt = Registry.CurrentUser.OpenSubKey(Receipt);
        var command = Command(Environment.ProcessPath, receipt?.GetValue("InstallLocation") as string);
        if (command == null)
            return (null, "Requires the installed Native application.");
        using var run = enabled.HasValue ? Registry.CurrentUser.CreateSubKey(Run) : Registry.CurrentUser.OpenSubKey(Run);
        var value = run?.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value != null && (run!.GetValueKind(Name) != RegistryValueKind.String ||
            !string.Equals(value as string, command, StringComparison.OrdinalIgnoreCase)))
            return (null, "A different installation owns this entry.");
        if (enabled == true)
            run!.SetValue(Name, command, RegistryValueKind.String);
        else if (enabled == false && value != null)
            run!.DeleteValue(Name, false);
        bool active = enabled ?? value != null;
        if (!active)
            return (false, "Start at sign-in is off.");
        using var approval = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
        return (true, approval?.GetValue(Name) is byte[] { Length: > 0 } state && (state[0] & 1) != 0
            ? "Registered but disabled by Windows. Check Startup apps." : "Registered. Windows startup policy applies.");
    }
}
