using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

// A single authenticated snapshot. No filenames, clipboard text or source paths are serialized.
internal sealed class RecentArchive(string root, Guid? cacheId = null)
{
    // Both channels may be configured to store their automatic cache in the same custom directory.
    private const string CachePrefix = ShellIdentity.Preview ? "Pinora-Preview-auto-" : "Pinora-auto-";
    private string FileName => Path.Combine(root, cacheId.HasValue ? $"{CachePrefix}{cacheId:N}.dpapi" : "recent-v1.dpapi");
    private string Pending => FileName + ".pending";
    private static readonly System.Text.UTF8Encoding Utf8 = new(false, true);
    private const int MaximumBytes = (int)RecentImages.Capacity * 4 + 65536;

    internal static bool CheckLocation(string root, string file)
    {
        if (!Path.IsPathFullyQualified(root) || !char.IsAsciiLetter(root[0]) || root[1] != ':' ||
            file != Path.Combine(root, Path.GetFileName(file)) || file.AsSpan(2).ContainsAny(':', '*', '?') ||
            file.AsSpan().ContainsAny(Path.GetInvalidPathChars()) ||
            new DriveInfo(root[..3]).DriveType != DriveType.Fixed)
            throw new IOException();

        // Inspect parents first so a junction cannot redirect the next lookup.
        var folders = new Stack<string>();
        for (DirectoryInfo? d = new(Path.TrimEndingDirectorySeparator(root)); d != null; d = d.Parent)
            folders.Push(d.FullName);
        const FileAttributes type = FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device;
        try
        {
            foreach (string folder in folders)
                if ((File.GetAttributes(folder) & type) != FileAttributes.Directory)
                    throw new IOException();
            if ((File.GetAttributes(file) & type) != 0)
                throw new IOException();
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private void DeletePending()
    {
        if (CheckLocation(root, Pending)) File.Delete(Pending);
    }

    private static readonly object Gate = new();

    public void Save(RecentImage[] images, CancellationToken token)
    {
        lock (Gate) SaveLocked(images, token);
    }

    private void SaveLocked(RecentImage[] images, CancellationToken token)
    {
        CheckLocation(root, FileName);
        if (images.Length < (cacheId.HasValue ? 0 : 1) || images.Length > 20 || images.Sum(x => x.Pixels) > RecentImages.Capacity)
            throw new InvalidDataException();
        bool metadata = images.Any(x => x.Name.Length > 0 || x.Starred);
        using var stream = new MemoryStream(checked((int)images.Sum(x => x.Pixels) * 4 + 8192));
        using var writer = new BinaryWriter(stream);
        writer.Write(metadata ? 2 : 1);
        writer.Write(images.Length);
        foreach (var item in images)
        {
            token.ThrowIfCancellationRequested();
            var image = item.Image;
            int w = image.PixelWidth, h = image.PixelHeight;
            writer.Write(item.Created.ToUniversalTime().Ticks);
            writer.Write(w);
            writer.Write(h);
            if (metadata)
            {
                if (item.Name.Length > 60 || item.Name.Any(char.IsControl)) throw new InvalidDataException();
                var name = Utf8.GetBytes(item.Name);
                writer.Write((byte)name.Length);
                writer.Write(name);
                writer.Write(item.Starred);
            }
            if (image.Format != PixelFormats.Bgra32)
                image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int offset = (int)stream.Position;
            stream.SetLength(offset + item.Pixels * 4);
            image.CopyPixels(stream.GetBuffer(), w * 4, offset);
            stream.Position = stream.Length;
        }
        token.ThrowIfCancellationRequested();
        byte[] blob = ProtectedData.Protect(stream.GetBuffer().AsSpan(0, (int)stream.Length), DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(root);
        CheckLocation(root, FileName);
        DeletePending();
        try
        {
            using (var next = new FileStream(Pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                next.Write(blob);
                next.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(Pending, FileName, true);
        }
        catch { DeletePending(); throw; }
    }

    public void Delete()
    {
        lock (Gate) DeleteLocked();
    }

    private void DeleteLocked()
    {
        bool exists = CheckLocation(root, FileName);
        DeletePending();
        if (exists) File.Delete(FileName);
    }

    public RecentImage[] Load(CancellationToken token)
    {
        CheckLocation(root, FileName);
        var raw = ProtectedData.Unprotect(ImageImport.ReadFile(FileName, MaximumBytes), null, DataProtectionScope.CurrentUser);
        using var stream = new MemoryStream(raw, false);
        using var reader = new BinaryReader(stream);
        int version = reader.ReadInt32();
        if (version is not (1 or 2)) throw new InvalidDataException();
        int count = reader.ReadInt32();
        if (count < (cacheId.HasValue ? 0 : 1) || count > 20) throw new InvalidDataException();
        var entries = new RecentImage[count];
        long remaining = RecentImages.Capacity;
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            var created = new DateTime(reader.ReadInt64(), DateTimeKind.Utc).ToLocalTime();
            int w = reader.ReadInt32(), h = reader.ReadInt32();
            if (w <= 0 || h <= 0 || (remaining -= (long)w * h) < 0) throw new InvalidDataException();
            string name = "";
            bool starred = false;
            if (version == 2)
            {
                int length = reader.ReadByte();
                if (length >= stream.Length - stream.Position) throw new InvalidDataException();
                name = Utf8.GetString(raw.AsSpan((int)stream.Position, length));
                stream.Position += length;
                int flag = reader.ReadByte();
                if (name.Length > 60 || name.Any(char.IsControl) || flag > 1) throw new InvalidDataException();
                starred = flag == 1;
            }
            byte[] pixels = new byte[w * h * 4];
            stream.ReadExactly(pixels);
            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            image.Freeze();
            entries[i] = new(image, created) { Name = name, Starred = starred };
        }
        if (stream.Position != stream.Length) throw new InvalidDataException();
        return entries;
    }

    public static RecentImage[] Legacy(string index, int limit, CancellationToken token)
    {
        if (Path.GetFileName(index) != "index.json" || limit is < 1 or > 20) throw new InvalidDataException();
        using var json = JsonDocument.Parse(ImageImport.ReadFile(index, 1024 * 1024));
        var doc = json.RootElement;
        var list = doc.GetProperty("entries");
        if (doc.GetProperty("format").GetString() != "pinora-recent-v1" || list.GetArrayLength() > 1000)
            throw new InvalidDataException();
        var result = new List<RecentImage>();
        long budget = RecentImages.Capacity;
        foreach (var entry in list.EnumerateArray().OrderByDescending(x => x.GetProperty("sequence").GetUInt64()))
        {
            token.ThrowIfCancellationRequested();
            if (result.Count == limit) break;
            if (entry.TryGetProperty("quarantine", out var quarantine) && quarantine.ValueKind != JsonValueKind.Null) continue;
            var id = entry.GetProperty("id").GetString();
            if (id?.Length != 32 || !id.All(char.IsAsciiHexDigitLower)) throw new InvalidDataException();
            int w = entry.GetProperty("width").GetInt32(), h = entry.GetProperty("height").GetInt32();
            if (w <= 0 || h <= 0) throw new InvalidDataException();
            if ((long)w * h > budget) continue;
            var data = ImageImport.ReadFile(Path.Combine(Path.GetDirectoryName(index)!, id + ".png"));
            if (data.Length != entry.GetProperty("bytes").GetInt32() ||
                data is not [137, 80, 78, 71, 13, 10, 26, 10, ..] ||
                Convert.ToHexStringLower(SHA256.HashData(data)) != entry.GetProperty("sha256").GetString())
                throw new InvalidDataException();
            var image = ImageImport.Decode(data, budget, token).Image;
            if (image.PixelWidth != w || image.PixelHeight != h) throw new InvalidDataException();
            var date = DateTimeOffset.FromUnixTimeMilliseconds(entry.GetProperty("capturedAtMs").GetInt64());
            result.Add(new(image, date.LocalDateTime));
            budget -= (long)w * h;
        }
        return result.Count > 0 ? result.ToArray() : throw new InvalidDataException();
    }
}
