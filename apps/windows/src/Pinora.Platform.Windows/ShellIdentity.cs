using System.Runtime.InteropServices;

namespace Pinora.Platform.Windows;

// Selected at build time. A user's update preferences must never redirect an installed app's state.
public static class ShellIdentity
{
#if PINORA_PREVIEW
    public const bool Preview = true;
    public const string Product = "Pinora Preview";
    public const string AppUserModelId = "com.knowsky404.pinora.preview";
    public const string InstallerId = "{BAA57EBF-3B89-4B2A-9670-111C0DCF70CF}";
    public const string StartupName = "Pinora.Native.Preview";
    public const string DataFolder = "Pinora Native Preview";
    public const string EventSourceName = "Pinora-Native-Preview";
#else
    // RC and stable own the original Native registration and data. Do not probe the other channel.
    public const bool Preview = false;
    public const string Product = "Pinora";
    public const string AppUserModelId = "com.knowsky404.pinora";
    public const string InstallerId = "{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}";
    public const string StartupName = "Pinora.Native";
    public const string DataFolder = "Pinora Native";
    public const string EventSourceName = "Pinora-Native";
#endif
    public const string InstanceMutex = @"Local\KnowSky404." + StartupName;
    public const string SetupGuard = @"Local\" + AppUserModelId + ".setup";
    public const string CredentialPrefix = StartupName + ".v1.";
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolder);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    public static void Apply() =>
        Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(AppUserModelId));
}
