using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

internal enum ServiceKind { LocalTranslation, RemoteTranslation, RemoteOcr, MicroBin }

// Only the fields listed here may be saved. Secrets remain in their existing per-endpoint slots.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ServiceProfile(ServiceKind Kind, string Address = "", string Model = "",
    int Port = 0, int Target = 0, string User = "", bool AutoCopy = false)
{
    public override string ToString() => $"ServiceProfile ({Kind})";

    internal void Validate(ServiceKind expected)
    {
        if (Kind != expected || Address == null || Model == null || User == null ||
            Target < 0 || Target >= ModelClient.Targets.Length || !Enum.IsDefined(Kind))
            throw new ArgumentException();
        if (Kind == ServiceKind.MicroBin)
        {
            if (Model != "" || Target != 0 || Port != 0) throw new ArgumentException();
            _ = new MicroBin(Address, User);
            return;
        }
        if (string.IsNullOrWhiteSpace(Model) || Model.Any(char.IsControl) || Encoding.UTF8.GetByteCount(Model) > 192
            || User != "" || AutoCopy) throw new ArgumentException();
        if (Kind == ServiceKind.LocalTranslation)
        {
            if (Address != "" || Port is < 1 or > 65535) throw new ArgumentException();
            return;
        }
        if (Port != 0 || (Kind == ServiceKind.RemoteOcr && Target != 0)) throw new ArgumentException();
        _ = new RemoteEndpoint(Address);
    }

    internal string Encode(ServiceKind expected)
    {
        Validate(expected);
        var json = JsonSerializer.Serialize(this);
        if (Encoding.UTF8.GetByteCount(json) > 2560) throw new ArgumentException();
        return json;
    }

    internal static ServiceProfile Decode(ServiceKind expected, string json)
    {
        var profile = JsonSerializer.Deserialize<ServiceProfile>(json) ?? throw new ArgumentException();
        profile.Validate(expected);
        return profile;
    }

    // Fixed namespace for the Credential Manager hash only. Never used as a network destination.
    internal static WindowsSecret Slot(ServiceKind kind) =>
        new("ServiceProfile/v1/" + kind, new Uri("https://profiles.invalid/"));
}
