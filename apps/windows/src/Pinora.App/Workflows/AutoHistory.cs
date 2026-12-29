using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

// Access is serialized by CaptureController's single active session. Only the current user's
// credential contains the location. The cache is separate from explicit snapshots and legacy data.
internal sealed class AutoHistory
{
    internal sealed record Location(string Folder, Guid Id, int Limit);
    private readonly WindowsSecret settings;
    internal static string DefaultFolder => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Pinora Native", "History");
    internal Location? Current { get; private set; }
    internal bool PendingSave { get; private set; }
    internal bool Failed { get; private set; }
    internal bool Initialized { get; private set; }
    internal string Folder => Current?.Folder ?? DefaultFolder;
    internal bool Enabled => Current != null && !Failed;

    internal AutoHistory(WindowsSecret? store = null) => settings = store ??
        new WindowsSecret("HistoryLocation/v1", new Uri("https://profiles.invalid/"));

    internal static RecentArchive Archive(Location location)
    {
        if (location.Id == Guid.Empty || location.Limit is < 1 or > 20 ||
            string.IsNullOrWhiteSpace(location.Folder) || !Path.IsPathFullyQualified(location.Folder) ||
            location.Folder.Length > 1024 || Path.GetFullPath(location.Folder) != location.Folder)
            throw new InvalidDataException();
        return new RecentArchive(location.Folder, location.Id);
    }

    internal RecentImage[]? Open(CancellationToken token)
    {
        if (Initialized) return null;
        Initialized = true;
        try
        {
            string json;
            try { json = settings.Read(); }
            catch (Win32Exception error) when (error.NativeErrorCode == 1168) { return null; }
            var location = JsonSerializer.Deserialize<Location>(json) ?? throw new InvalidDataException();
            var archive = Archive(location);
            Current = location;
            return archive.Load(token);
        }
        catch
        {
            Failed = true;
            throw;
        }
    }

    internal bool EnableOrMove(string folder, RecentImage[] images, int limit, CancellationToken token)
    {
        if (Failed) throw new InvalidOperationException();
        var previous = Current;
        var next = new Location(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), Guid.NewGuid(), limit);
        var archive = Archive(next);
        archive.Save(images, token);
        try
        {
            // Validate decryption before committing the new location, including cross-volume moves.
            if (!archive.Load(token).Select(x => (x.Created.Ticks, x.Pixels, x.Name, x.Starred))
                .SequenceEqual(images.Select(x => (x.Created.Ticks, x.Pixels, x.Name, x.Starred)))) throw new InvalidDataException();
            token.ThrowIfCancellationRequested();
            settings.Store(JsonSerializer.Serialize(next));
        }
        catch
        {
            archive.Delete();
            throw;
        }
        Current = next;
        PendingSave = false;
        Initialized = true;
        return RemovePrevious(previous);
    }

    internal void Save(RecentImage[] images, int limit, CancellationToken token)
    {
        if (!Enabled) return;
        PendingSave = true;
        var next = Current! with { Limit = limit };
        Archive(next).Save(images, token);
        if (next != Current)
        {
            settings.Store(JsonSerializer.Serialize(next));
            Current = next;
        }
        PendingSave = false;
    }

    internal bool Disable()
    {
        settings.Forget();
        var previous = Current;
        bool remove = !Failed;
        Current = null;
        PendingSave = false;
        Failed = false;
        Initialized = true;
        return remove && RemovePrevious(previous);
    }

    private static bool RemovePrevious(Location? previous)
    {
        if (previous == null) return true;
        try { Archive(previous).Delete(); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}
