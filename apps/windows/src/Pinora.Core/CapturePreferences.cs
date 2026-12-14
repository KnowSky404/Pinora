using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinora.Core;

public sealed record CapturePreferences(int? ShortcutDigit = 9, string Format = "png", int JpegQuality = 90,
    int DelaySeconds = 0, int Version = 1, string? OutputNameTemplate = null,
    string? CustomShortcut = null, string? PinBinding = null, string? SaveDirectory = null)
{
    // Initializers also supply the original behavior for existing v1 files.
    public bool SmartWindowSelection { get; init; } = true;
    public bool StartWithLoupe { get; init; }
    public bool DoubleClickCopy { get; init; } = true;

    [JsonIgnore]
    public CaptureShortcut? Shortcut => CustomShortcut != null ? CaptureShortcut.Parse(CustomShortcut)
        : ShortcutDigit.HasValue ? CaptureShortcut.Digit(ShortcutDigit.Value) : null;

    [JsonIgnore]
    public CaptureShortcut? PinShortcut => PinBinding == null ? null : CaptureShortcut.Parse(PinBinding);

    public CapturePreferences WithShortcut(CaptureShortcut? shortcut) => this with
    {
        ShortcutDigit = shortcut?.Preset,
        CustomShortcut = shortcut?.Preset == null ? shortcut?.Serialize() : null
    };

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
            if (!input.ShortcutEnabled.HasValue)
                throw new InvalidDataException("Missing legacy shortcut state.");
            var shortcut = input.ShortcutEnabled.Value ? CaptureShortcut.Parse(input.Shortcut) : null;
            preferences = new CapturePreferences(null, input.DefaultFormat, input.JpegQuality,
                OutputNameTemplate: input.OutputNameTemplate,
                PinBinding: input.PinShortcutEnabled ? CaptureShortcut.Parse(input.PinShortcut!).Serialize() : null).WithShortcut(shortcut);
        }
        else
            preferences = root.Deserialize<CapturePreferences>(JsonSerializerOptions.Web)!;

        preferences.Validate();
        return preferences;
    }

    private sealed record LegacySettings(bool? ShortcutEnabled, string Shortcut, string DefaultFormat, int JpegQuality = 90,
        string? OutputNameTemplate = null, bool PinShortcutEnabled = false, string? PinShortcut = null);

    private void Validate()
    {
        if (SaveDirectory != null)
            DirectoryPattern.Expand(SaveDirectory, _ => "x");
        if (PinShortcut != null && PinShortcut == Shortcut)
            throw new InvalidDataException("Shortcuts must be distinct.");
        if (CustomShortcut != null && (ShortcutDigit != null || CaptureShortcut.Parse(CustomShortcut).Preset != null))
            throw new InvalidDataException("Ambiguous shortcut.");
        if (OutputNameTemplate != null)
            OutputName.Render(OutputNameTemplate, new DateTime(2000, 1, 2, 13, 4, 5), 1000);
        if (Version != 1 || ShortcutDigit is < 0 or > 9 || Format is not ("png" or "jpeg" or "webp")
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
