using System;
using System.Linq;
using System.Net;
using System.Text;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

internal sealed class ProxyPasswordException : InvalidOperationException;

// The confirmed endpoint includes the account, never its password.
internal sealed record ManualProxy
{
    internal Uri Address { get; }
    internal string User { get; }
    internal bool UsesPassword => User.Length > 0;

    internal ManualProxy(RemoteProxy settings)
    {
        settings.Validate();
        string scheme = settings.Mode switch
        {
            ProxyMode.Http => Uri.UriSchemeHttp,
            ProxyMode.Https => Uri.UriSchemeHttps,
            ProxyMode.Socks5 => "socks5",
            _ => throw new ArgumentException()
        };
        Address = new UriBuilder(scheme, settings.Host, settings.Port).Uri;
        User = settings.User;
    }

    private WindowsSecret Slot => UsesPassword
        ? new("Network/ProxyBasic/v1/" + User, Address) : throw new InvalidOperationException();

    internal static void ValidatePassword(string password)
    {
        if (password.Length == 0 || password.Any(char.IsControl) ||
            new UTF8Encoding(false, true).GetByteCount(password) > 2560) throw new ArgumentException();
    }

    internal void SavePassword(string password)
    {
        ValidatePassword(password);
        Slot.Store(password);
    }

    internal void ForgetPassword() => Slot.Forget();

    // Called only when constructing the handler for a confirmed operation.
    internal ICredentials? Credentials(Func<ManualProxy, string>? read = null)
    {
        if (!UsesPassword) return null;
        try
        {
            string password = read == null ? Slot.Read() : read(this);
            ValidatePassword(password);
            return new CredentialCache { { Address, "Basic", new NetworkCredential(User, password) } };
        }
        catch (Exception e) when (RemoteProxyStore.IsStorageError(e)) { throw new ProxyPasswordException(); }
    }

    public override string ToString() => "ManualProxy";
}
