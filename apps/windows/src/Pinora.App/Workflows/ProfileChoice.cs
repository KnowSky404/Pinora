using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pinora.App.Workflows;

// A short-lived snapshot for a single command. Invalid slots stay visible but cannot be applied.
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

    // Compare the raw value across the confirmation. A readable but malformed default can be repaired.
    internal static ProfileChoice ReadDefault(ServiceKind kind, IRemoteSlots slots)
    {
        var slot = ProfileSlot.For(kind).Single(s => s.IsDefault);
        lock (RemoteProxyStore.Gate) return new(slot, slots.Read(slot.Key));
    }

    internal void WriteDefault(string? json, IRemoteSlots slots)
    {
        lock (RemoteProxyStore.Gate)
        {
            if (!Slot.IsDefault || slots.Read(Slot.Key) != original) throw new InvalidDataException();
            slots.Write(Slot.Key, json);
        }
    }
}
