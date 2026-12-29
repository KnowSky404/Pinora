using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Pinora.Core;

// Stored as numbers. Keep the original HTTP value when adding protocols.
public enum ProxyMode { Direct = 0, System = 1, Http = 2, Socks5 = 3, Https = 4 }
public enum ProxyOverride { Inherit, Direct, System }

public sealed record RemoteProxy(ProxyMode Mode = ProxyMode.Direct, string Host = "", int Port = 0,
    ProxyOverride Ocr = ProxyOverride.Inherit, ProxyOverride Translation = ProxyOverride.Inherit,
    ProxyOverride Upload = ProxyOverride.Inherit, ProxyOverride Updates = ProxyOverride.System,
    string User = "")
{
    public static bool IsManual(ProxyMode mode) => mode is ProxyMode.Http or ProxyMode.Socks5 or ProxyMode.Https;

    public static bool ValidUser(string? user) => user is { Length: <= 128 } && user == user.Trim() &&
        !user.Any(c => c == ':' || char.IsControl(c)) && !user.EnumerateRunes().Contains(Rune.ReplacementChar);

    public void Validate()
    {
        if (!Enum.IsDefined(Mode) || !Enum.IsDefined(Ocr) || !Enum.IsDefined(Translation) ||
            !Enum.IsDefined(Upload) || !Enum.IsDefined(Updates) ||
            (Mode == ProxyMode.Https ? !ValidUser(User) : User != "") ||
            (IsManual(Mode) ? !ValidHost(Host) || Port is < 1 or > 65535 : Host != "" || Port != 0))
            throw new ArgumentException("Invalid remote proxy settings.");
    }

    public ProxyMode Resolve(ProxyOverride value)
    {
        Validate();
        return value switch
        {
            ProxyOverride.Inherit => Mode,
            ProxyOverride.Direct => ProxyMode.Direct,
            ProxyOverride.System => ProxyMode.System,
            _ => throw new ArgumentException("Invalid proxy override.")
        };
    }

    private static bool ValidHost(string? host)
    {
        if (host is not { Length: > 0 and <= 253 } ||
            host.Any(c => !char.IsAsciiLetterOrDigit(c) && !".-:[]".Contains(c))) return false;
        if (host.Contains(':'))
        {
            if (host.StartsWith('[') && host.EndsWith(']')) host = host[1..^1];
            return !host.Contains('[') && !host.Contains(']') &&
                IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;
        }
        // Reject abbreviated, octal and hex IPv4 spellings rather than silently reinterpreting them.
        if (IPAddress.TryParse(host, out var address)) return host == address.ToString();
        return host.Any(char.IsAsciiLetter) && host.Split('.').All(label =>
            label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-' &&
            label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
    }

    public override string ToString() => $"RemoteProxy ({Mode})";
}
