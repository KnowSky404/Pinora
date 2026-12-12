using System.Text.Json;

namespace Pinora.Core;

public sealed record CapturePreferences(int? ShortcutDigit = 9, string Format = "png", int JpegQuality = 90,
    int DelaySeconds = 0, int Version = 1, string? OutputNameTemplate = null)
{
    public static CapturePreferences Read(string path, bool legacy = false)
    {
        using FileStream stream = File.OpenRead(path);
        if (stream.Length > 65536)
            throw new InvalidDataException("Settings exceed 64 KiB.");
        using var document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int value) || value != 1)
            throw new InvalidDataException("Unsupported settings version.");

        CapturePreferences preferences;
        if (legacy)
        {
            var input = root.Deserialize<LegacySettings>(JsonSerializerOptions.Web)!;
            const string prefix = "CommandOrControl+Shift+Digit";
            int? digit = null;
            if (!input.ShortcutEnabled.HasValue)
                throw new InvalidDataException("Missing legacy shortcut state.");
            if (input.ShortcutEnabled.Value)
            {
                if (input.Shortcut == null || !input.Shortcut.StartsWith(prefix, StringComparison.Ordinal)
                    || input.Shortcut.Length != prefix.Length + 1 || !char.IsAsciiDigit(input.Shortcut[^1]))
                    throw new InvalidDataException("This shortcut is not supported.");
                digit = input.Shortcut[^1] - '0';
            }
            preferences = new(digit, input.DefaultFormat, input.JpegQuality, OutputNameTemplate: input.OutputNameTemplate);
        }
        else
            preferences = root.Deserialize<CapturePreferences>(JsonSerializerOptions.Web)!;

        preferences.Validate();
        return preferences;
    }

    private sealed record LegacySettings(bool? ShortcutEnabled, string Shortcut, string DefaultFormat, int JpegQuality = 90,
        string? OutputNameTemplate = null);

    private void Validate()
    {
        if (OutputNameTemplate != null)
            OutputName.Render(OutputNameTemplate, new DateTime(2000, 1, 2, 13, 4, 5), 1000);
        if (Version != 1 || ShortcutDigit is < 0 or > 9 || Format is not ("png" or "jpeg")
            || JpegQuality is < 1 or > 100 || DelaySeconds is < 0 or > 30)
            throw new InvalidDataException("Unsupported capture settings.");
    }

    public void Save(string path)
    {
        Validate();
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, $".capture-{Guid.NewGuid():N}.tmp");
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, this, JsonSerializerOptions.Web);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
