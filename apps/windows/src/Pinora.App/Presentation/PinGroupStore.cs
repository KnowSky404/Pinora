using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindows
{
    internal sealed record GroupLayout(int Version, Folder[] Folders, int Current);
    internal GroupLayout Layout() => new(1, groups.ToArray(), CurrentGroup);

    internal void RestoreLayout(GroupLayout layout)
    {
        Validate(layout);
        if (open.Count != 0) throw new InvalidOperationException();
        groups.Clear();
        groups.AddRange(layout.Folders);
        CurrentGroup = layout.Current;
        nextId = groups.Max(g => g.Id) + 1;
    }

    private static void Validate(GroupLayout layout)
    {
        if (layout.Version != 1 || layout.Folders is not { Length: >= 1 and <= 32 } folders ||
            folders.Any(g => g == null || g.Id is < 1 or > 1000000 || g.Name is not { Length: >= 1 and <= 32 } ||
                g.Name.Trim() != g.Name || g.Name.Any(char.IsControl)) ||
            !folders.Any(g => g.Id == 1) || !folders.Any(g => g.Id == layout.Current) ||
            folders.Select(g => g.Id).Distinct().Count() != folders.Length ||
            folders.Select(g => g.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != folders.Length)
            throw new InvalidDataException();
    }

    internal sealed class GroupStore(string root)
    {
        private string FileName => Path.Combine(root, "pin-groups-v1.dpapi");
        private static readonly byte[] Purpose = "Pinora Native/PinGroups/v1"u8.ToArray();

        internal GroupLayout? Read()
        {
            RecentArchive.CheckLocation(root, FileName);
            if (!File.Exists(FileName)) return null;
            var data = ProtectedData.Unprotect(ImageImport.ReadFile(FileName, 32768), Purpose, DataProtectionScope.CurrentUser);
            var layout = JsonSerializer.Deserialize<GroupLayout>(data) ?? throw new InvalidDataException();
            Validate(layout);
            return layout;
        }

        internal void Save(GroupLayout layout)
        {
            Validate(layout);
            // Never silently overwrite a damaged or newer layout.
            _ = Read();
            byte[] blob = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(layout), Purpose, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(root);
            RecentArchive.CheckLocation(root, FileName);
            string temp = FileName + "." + Guid.NewGuid().ToString("N");
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                try { stream.Write(blob); stream.Flush(true); }
                catch { stream.Dispose(); File.Delete(temp); throw; }
            }
            try { File.Move(temp, FileName, true); }
            finally { File.Delete(temp); }
        }

        internal void Forget()
        {
            RecentArchive.CheckLocation(root, FileName);
            if (Directory.Exists(root)) File.Delete(FileName);
        }
    }

    internal static GroupStore SavedGroups { get; } = new(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Pinora Native"));
}
