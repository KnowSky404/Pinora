using System;
using System.Collections.Generic;
using System.Linq;

namespace Pinora.App.Workflows;

// A one-time copy into an empty form. Only offered fields are present.
internal sealed record ProfileFill(ProfileSlot Source, string Name, string? Address, string? Model)
{
    public override string ToString() => "ProfileFill";

    internal static IReadOnlyList<ProfileFill> Choices(RemoteSettingsDraft draft, ProfileSlot target,
        string address, string model)
    {
        if (target.Kind is not (ServiceKind.RemoteOcr or ServiceKind.RemoteTranslation) ||
            !draft.CanPreview(target) || draft.Entry(target) != null) return [];

        bool needAddress = string.IsNullOrWhiteSpace(address);
        bool needModel = string.IsNullOrWhiteSpace(model);
        if (!needAddress && !needModel) return [];

        string? endpoint = null;
        if (!needAddress)
        {
            try { endpoint = new RemoteEndpoint(address.Trim()).Chat.AbsoluteUri; }
            catch (ArgumentException) { return []; }
        }

        var other = target.Kind == ServiceKind.RemoteOcr ? ServiceKind.RemoteTranslation : ServiceKind.RemoteOcr;
        var result = new List<ProfileFill>();
        foreach (var source in ProfileSlot.For(target.Kind).Concat(ProfileSlot.For(other)))
        {
            if (source == target || draft.Entry(source) is not { } entry) continue;
            bool copyModel = needModel && source.Kind == target.Kind;
            if (!needAddress && (!copyModel || new RemoteEndpoint(entry.Profile.Address).Chat.AbsoluteUri != endpoint))
                continue;
            result.Add(new(source, entry.Name, needAddress ? entry.Profile.Address : null,
                copyModel ? entry.Profile.Model : null));
        }
        return result;
    }
}
