using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Pinora.Platform.Windows;

// Generic credentials belonging to this Windows account on this computer. No enumeration or legacy targets.
public sealed class WindowsSecret
{
    private readonly string target;

    public WindowsSecret(string scope, Uri destination)
    {
        if (!destination.IsAbsoluteUri || destination.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope + "\n" + destination.AbsoluteUri)));
        target = ShellIdentity.CredentialPrefix + hash;
    }

    public void Store(string secret)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);
        if (bytes.Length is < 1 or > 2560) throw new ArgumentException();
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var entry = new Credential
            {
                Type = 1, TargetName = target, Persist = 2, UserName = ShellIdentity.Product,
                Blob = handle.AddrOfPinnedObject(), Size = (uint)bytes.Length
            };
            if (!CredWriteW(ref entry, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            handle.Free();
        }
    }

    public string Read()
    {
        if (!CredReadW(target, 1, 0, out nint pointer)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var entry = Marshal.PtrToStructure<Credential>(pointer);
            if (entry.Size is < 1 or > 2560 || entry.Blob == 0) throw new InvalidDataException();
            byte[] bytes = new byte[entry.Size];
            try
            {
                Marshal.Copy(entry.Blob, bytes, 0, bytes.Length);
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        finally { CredFree(pointer); }
    }

    public void Forget()
    {
        if (!CredDeleteW(target, 1, 0) && Marshal.GetLastWin32Error() != 1168)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string? TargetName, Comment;
        public long LastWritten;
        public uint Size;
        public nint Blob;
        public uint Persist, AttributeCount;
        public nint Attributes;
        public string? TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, uint flags, out nint credential);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(nint buffer);
}
