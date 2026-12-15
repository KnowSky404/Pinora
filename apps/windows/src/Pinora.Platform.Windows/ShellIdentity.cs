using System.Runtime.InteropServices;

namespace Pinora.Platform.Windows;

public static class ShellIdentity
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    public static void Apply() =>
        Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID("com.knowsky404.pinora"));
}
