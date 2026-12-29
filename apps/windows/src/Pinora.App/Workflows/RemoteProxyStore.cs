using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

// These slots hold metadata only. Never enumerate or read the separate API key/password slots.
internal enum RemoteSlot { Proxy, Pending, Ocr, Translation, Upload, OcrOne, OcrTwo, TranslationOne, TranslationTwo }
internal enum ProfileNameConflict { None, Duplicate, Unreadable }

internal interface IRemoteSlots
{
    string? Read(RemoteSlot slot);
    void Write(RemoteSlot slot, string? value);
}

internal sealed class CredentialSlots : IRemoteSlots
{
    private static WindowsSecret Get(RemoteSlot slot) => slot switch
    {
        RemoteSlot.Ocr => ServiceProfile.Slot(ServiceKind.RemoteOcr),
        RemoteSlot.Translation => ServiceProfile.Slot(ServiceKind.RemoteTranslation),
        RemoteSlot.Upload => ServiceProfile.Slot(ServiceKind.MicroBin),
        RemoteSlot.OcrOne or RemoteSlot.OcrTwo or RemoteSlot.TranslationOne or RemoteSlot.TranslationTwo =>
            new("NamedProfile/v1/" + slot, new Uri("https://profiles.invalid/")),
        RemoteSlot.Proxy or RemoteSlot.Pending => new("Network/v1/" + slot, new Uri("https://profiles.invalid/")),
        _ => throw new ArgumentException()
    };

    public string? Read(RemoteSlot slot)
    {
        try { return Get(slot).Read(); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1168) { return null; }
    }

    public void Write(RemoteSlot slot, string? value)
    {
        if (value == null) Get(slot).Forget();
        else Get(slot).Store(value);
    }
}

internal static class RemoteProxyStore
{
    // ProfileCommands and settings commits share this lock with outgoing route snapshots.
    internal static readonly object Gate = new();
    internal static readonly IRemoteSlots Slots = new CredentialSlots();
    internal static readonly JsonSerializerOptions Strict = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true };

    private sealed record Stored(int Version, ProxyMode Mode, string Host, int Port,
        ProxyOverride Ocr, ProxyOverride Translation, ProxyOverride Upload,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement Updates = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement User = default);

    // Use the oldest lossless representation. Older clients reject newer policies.
    private static int Version(RemoteProxy proxy) => proxy.Mode switch
    {
        ProxyMode.Https => 4,
        ProxyMode.Socks5 => 3,
        _ => proxy.Updates == ProxyOverride.System ? 1 : 2
    };

    internal static string Encode(RemoteProxy proxy)
    {
        proxy.Validate();
        int version = Version(proxy);
        var updates = version == 1 ? default : JsonSerializer.SerializeToElement(proxy.Updates);
        var user = version == 4 ? JsonSerializer.SerializeToElement(proxy.User) : default;
        return JsonSerializer.Serialize(new Stored(version, proxy.Mode, proxy.Host, proxy.Port,
            proxy.Ocr, proxy.Translation, proxy.Upload, updates, user), Strict);
    }

    internal static RemoteProxy Decode(string? value)
    {
        if (value == null) return new();
        var stored = JsonSerializer.Deserialize<Stored>(value, Strict);
        var (updates, user) = stored switch
        {
            { Version: 1, Updates.ValueKind: JsonValueKind.Undefined, User.ValueKind: JsonValueKind.Undefined }
                => (ProxyOverride.System, ""),
            { Version: 2 or 3, Updates.ValueKind: JsonValueKind.Number, User.ValueKind: JsonValueKind.Undefined }
                => (stored.Updates.Deserialize<ProxyOverride>(), ""),
            { Version: 4, Updates.ValueKind: JsonValueKind.Number, User.ValueKind: JsonValueKind.String }
                => (stored.Updates.Deserialize<ProxyOverride>(), stored.User.Deserialize<string>()!),
            _ => throw new InvalidDataException()
        };
        var proxy = new RemoteProxy(stored.Mode, stored.Host, stored.Port, stored.Ocr, stored.Translation,
            stored.Upload, updates, user);
        proxy.Validate();
        if (Version(proxy) != stored.Version) throw new InvalidDataException();
        return proxy;
    }

    internal static RemoteProxy Read() => Read(Slots);

    internal static RemoteProxy Read(IRemoteSlots slots, CancellationToken token = default)
    {
        lock (Gate)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (slots.Read(RemoteSlot.Pending) != null) throw new InvalidDataException();
                token.ThrowIfCancellationRequested();
                return Decode(slots.Read(RemoteSlot.Proxy));
            }
            catch (Exception e) when (IsStorageError(e))
            {
                throw new InvalidOperationException("Review remote service settings before sending.");
            }
        }
    }

    internal static bool IsStorageError(Exception e) => e is IOException or InvalidDataException or
        Win32Exception or UnauthorizedAccessException or ArgumentException or JsonException;
}

internal sealed class RemoteSaveException(bool recoveryRequired = false, bool saved = false) : Exception
{
    public bool RecoveryRequired { get; } = recoveryRequired;
    public bool Saved { get; } = saved;
}

// A snapshot lives only for this settings window. Compare the original serialized values before writing.
internal sealed class RemoteSettingsDraft
{
    private readonly IRemoteSlots slots;
    private readonly Dictionary<RemoteSlot, string?> original = new();
    private readonly Dictionary<ProfileSlot, ProfileEntry?> initial = new();
    private readonly Dictionary<ProfileSlot, ProfileEntry?> edited = new();
    private readonly Dictionary<ServiceKind, ProfileSlot> selected =
        ProfileSlot.All.Where(s => s.IsDefault).ToDictionary(s => s.Kind);

    internal RemoteProxy Proxy { get; } = new();
    internal bool NeedsReview { get; }
    internal bool NetworkUnavailable { get; }

    internal RemoteSettingsDraft(IRemoteSlots slots, CancellationToken token = default)
    {
        string? Read(RemoteSlot slot)
        {
            token.ThrowIfCancellationRequested();
            return original[slot] = slots.Read(slot);
        }

        token.ThrowIfCancellationRequested();
        this.slots = slots;
        lock (RemoteProxyStore.Gate)
        {
            try
            {
                NeedsReview = Read(RemoteSlot.Pending) != null;
                Proxy = RemoteProxyStore.Decode(Read(RemoteSlot.Proxy));
            }
            catch (Exception e) when (RemoteProxyStore.IsStorageError(e))
            {
                NetworkUnavailable = !original.ContainsKey(RemoteSlot.Proxy);
                NeedsReview = true;
            }
            foreach (var slot in ProfileSlot.All)
            {
                try
                {
                    edited[slot] = initial[slot] = slot.Decode(Read(slot.Key));
                }
                catch (Exception e) when (RemoteProxyStore.IsStorageError(e)) { /* Leave this row unavailable. */ }
            }
        }
        token.ThrowIfCancellationRequested();
    }

    internal ProfileSlot Selected(ServiceKind kind) => selected[kind];
    internal void Select(ProfileSlot slot) => selected[slot.Kind] = slot;
    internal ProfileEntry? Entry(ProfileSlot slot) => edited.GetValueOrDefault(slot);
    internal bool Unavailable(ProfileSlot slot) => !edited.ContainsKey(slot);
    internal bool Damaged(ProfileSlot slot) => Unavailable(slot) && original.ContainsKey(slot.Key);
    internal bool CanReset(ProfileSlot slot) => !slot.IsDefault && Damaged(slot);

    internal ServiceProfile? Profile(ServiceKind kind) => Entry(Selected(kind))?.Profile;

    internal ProfileNameConflict CheckName(ProfileSlot slot, string name)
    {
        if (edited.Any(pair => pair.Key.Kind == slot.Kind && pair.Key != slot &&
            string.Equals(pair.Value?.Name, name, StringComparison.OrdinalIgnoreCase)))
            return ProfileNameConflict.Duplicate;
        // An unreadable sibling can hide a duplicate. Keep existing names editable in place.
        if (!string.Equals(initial.GetValueOrDefault(slot)?.Name, name, StringComparison.OrdinalIgnoreCase) &&
            ProfileSlot.For(slot.Kind).Any(other => !other.IsDefault && !original.ContainsKey(other.Key)))
            return ProfileNameConflict.Unreadable;
        return ProfileNameConflict.None;
    }

    internal void Stage(ProfileSlot slot, ProfileEntry? entry)
    {
        if (Unavailable(slot) && (entry != null || !CanReset(slot))) throw new RemoteSaveException();
        if (entry != null && !slot.IsDefault && CheckName(slot, entry.Name) != ProfileNameConflict.None)
            throw new ArgumentException();
        slot.Encode(entry);
        edited[slot] = entry;
    }

    // A probe may preview unsaved changes, but never bypass recovery or use a stale saved profile.
    internal bool CanPreview(ProfileSlot slot) => !NeedsReview && initial.ContainsKey(slot);

    internal void VerifyProbe(ProfileSlot selectedSlot)
    {
        if (!CanPreview(selectedSlot)) throw new RouteUnavailableException();
        lock (RemoteProxyStore.Gate)
        {
            try
            {
                var slot = selectedSlot.Key;
                if (slots.Read(RemoteSlot.Pending) != null ||
                    slots.Read(RemoteSlot.Proxy) != original[RemoteSlot.Proxy] || slots.Read(slot) != original[slot])
                    throw new RouteUnavailableException(true);
            }
            catch (Exception e) when (RemoteProxyStore.IsStorageError(e)) { throw new RouteUnavailableException(); }
        }
    }

    private bool Modified(ProfileSlot slot) => !initial.TryGetValue(slot, out var value) || value != edited[slot];
    internal bool Changed => edited.Keys.Any(Modified);

    internal void Commit(RemoteProxy proxy, bool reviewed, Action savePreferences)
    {
        if (!Changed && proxy == Proxy && !reviewed) { savePreferences(); return; }
        if (NetworkUnavailable || (NeedsReview && (!reviewed || edited.Count != ProfileSlot.All.Count)))
            throw new RemoteSaveException(true);

        var changes = new Dictionary<RemoteSlot, string?>();
        foreach (var (slot, entry) in edited)
            if (Modified(slot)) changes[slot.Key] = slot.Encode(entry);
        if (proxy != Proxy || NeedsReview) changes[RemoteSlot.Proxy] = RemoteProxyStore.Encode(proxy);

        lock (RemoteProxyStore.Gate)
        {
            try
            {
                foreach (var (slot, old) in original)
                    if (old != slots.Read(slot)) throw new RemoteSaveException();
                // Persist a fail-closed marker before the first write. It also survives process termination.
                slots.Write(RemoteSlot.Pending, "review");
            }
            catch (Exception e) when (RemoteProxyStore.IsStorageError(e)) { throw new RemoteSaveException(); }

            var written = new Stack<RemoteSlot>();
            bool preferencesStarted = false;
            try
            {
                foreach (var (slot, value) in changes)
                {
                    slots.Write(slot, value);
                    written.Push(slot);
                }
                preferencesStarted = true;
                savePreferences();
            }
            catch (Exception error)
            {
                bool restored = true;
                foreach (var slot in written)
                {
                    try { slots.Write(slot, original[slot]); }
                    catch (Exception e) when (RemoteProxyStore.IsStorageError(e)) { restored = false; }
                }
                if (!restored) throw new RemoteSaveException(true);
                Finish(original[RemoteSlot.Pending]);
                if (!preferencesStarted && RemoteProxyStore.IsStorageError(error)) throw new RemoteSaveException();
                throw;
            }
            Finish(null, saved: true);
        }
    }

    private void Finish(string? marker, bool saved = false)
    {
        try { slots.Write(RemoteSlot.Pending, marker); }
        catch (Exception e) when (RemoteProxyStore.IsStorageError(e)) { throw new RemoteSaveException(true, saved); }
    }
}
