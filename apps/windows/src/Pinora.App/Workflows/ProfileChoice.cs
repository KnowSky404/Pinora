using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pinora.App.Workflows;

// A short-lived snapshot for one Load command. Invalid slots stay visible but cannot be applied.
internal sealed class ProfileChoice
{
    private readonly string? original;
    private readonly ProfileEntry? entry;
    internal ProfileSlot Slot { get; }
    internal string? Name => entry?.Name;
    internal bool Available => entry != null;

    private ProfileChoice(ProfileSlot slot, string? original = null, ProfileEntry? entry = null) =>
        (Slot, this.original, this.entry) = (slot, original, entry);

    private static void CheckPending(IRemoteSlots slots)
    {
        if (slots.Read(RemoteSlot.Pending) != null) throw new InvalidDataException();
    }

    internal static IReadOnlyList<ProfileChoice> Read(ServiceKind kind, IRemoteSlots slots)
    {
        var choices = new List<ProfileChoice>();
        lock (RemoteProxyStore.Gate)
        {
            CheckPending(slots);
            foreach (var slot in ProfileSlot.For(kind))
            {
                try
                {
                    if (slots.Read(slot.Key) is { } json) choices.Add(new(slot, json, slot.Decode(json)));
                }
                catch (Exception e) when (RemoteProxyStore.IsStorageError(e))
                {
                    choices.Add(new(slot));
                }
            }
        }
        return choices;
    }

    internal ServiceProfile Verify(IRemoteSlots slots)
    {
        lock (RemoteProxyStore.Gate)
        {
            CheckPending(slots);
            if (entry == null || slots.Read(Slot.Key) != original) throw new InvalidDataException();
            return entry.Profile;
        }
    }

    internal static void WriteDefault(ServiceKind kind, string? json, IRemoteSlots slots)
    {
        // Explicit replacement or deletion can repair a broken default. Never clear Pending here.
        lock (RemoteProxyStore.Gate)
            slots.Write(ProfileSlot.For(kind).Single(slot => slot.IsDefault).Key, json);
    }
}
