using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Pinora.Platform.Windows;

public static class QuickSaveFolder
{
    public static string Downloads()
    {
        Guid downloads = new("374DE290-123F-4565-9164-39C4925E467B");
        int result = SHGetKnownFolderPath(ref downloads, 0, 0, out nint path);
        try
        {
            Marshal.ThrowExceptionForHR(result);
            return Marshal.PtrToStringUni(path) ?? throw new IOException("Downloads unavailable.");
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    public static void WriteConfigured(string pattern, Action<string> save)
    {
        string path = Pinora.Core.DirectoryPattern.Expand(pattern, Environment.GetEnvironmentVariable);
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path.AsSpan(2).Contains(':') || new DriveInfo(path[..3]).DriveType == DriveType.Network)
            throw new IOException("Select an existing local directory.");
        var locks = new Stack<SafeFileHandle>();
        try
        {
            var info = new DirectoryInfo(path);
            var hierarchy = new Stack<string>();
            for (DirectoryInfo? parent = info; parent != null; parent = parent.Parent)
                hierarchy.Push(parent.FullName);
            foreach (var folder in hierarchy)
                locks.Push(Lock(folder));
            save(Resolve(locks.Peek()));
        }
        finally
        {
            while (locks.TryPop(out var handle))
                handle.Dispose();
        }
    }

    public static void Write(string downloads, Action<string> save)
    {
        using var root = Lock(downloads);
        var resolved = Resolve(root);
        string folder = Path.Combine(resolved, ShellIdentity.Product);
        Directory.CreateDirectory(folder);
        using var target = Lock(folder);
        save(Resolve(target));
    }

    private static SafeFileHandle Lock(string path)
    {
        const uint attributes = 0x80;
        const uint backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        var handle = CreateFile(path, attributes, FileShare.ReadWrite, 0, FileMode.Open,
            backupSemantics | openReparsePoint, 0);
        try
        {
            if (handle.IsInvalid)
                throw new Win32Exception();
            if ((File.GetAttributes(handle) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                throw new IOException("Quick save requires an ordinary directory.");
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static string Resolve(SafeFileHandle handle)
    {
        char[] path = new char[32768];
        uint length = GetFinalPathNameByHandle(handle, path, (uint)path.Length, 0);
        if (length == 0 || length >= path.Length)
            throw new Win32Exception();
        return new string(path, 0, (int)length);
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, nint token, out nint path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, nint security,
        FileMode mode, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, [Out] char[] path, uint size, uint flags);
}
