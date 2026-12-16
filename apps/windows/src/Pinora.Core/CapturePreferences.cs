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
    public LoupePreferences Loupe { get; init; } = new();
    public int SelectionBorderWidth { get; init; } = 1;
    public string SelectionBorderColor { get; init; } = "#286447";
    public ExportPreset Export { get; init; } = new();
    public string PaletteOrder { get; init; } = "012345";
    public bool EditOnDone { get; init; }
    public bool FilePathAsText { get; init; }
    public string StartTool { get; init; } = "Arrow";
    public bool ShowToolOptions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CollapseInlineStyle { get; init; }
    // Only deviations from the default menu levels are persisted. Null keeps v1 files compact.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolbarOverrides { get; init; }
    public bool DoubleClickCopy { get; init; } = true;

    public int RecoverableClosedPins { get; init; } = 1;
    public int PinThumbnailSize { get; init; } = 160;
    // Omitted widths use the new default. Persist an explicit zero to keep borderless pins.
    public int PinBorderWidth { get; init; } = 1;
    public string PinBorderColor { get; init; } = "#286447";
    public bool PinBorderDashed { get; init; }
    public string ToolbarAlignment { get; init; } = "right";
    public string Theme { get; init; } = "light";
    public bool PinTopmost { get; init; } = true;
    public bool PinSnap { get; init; }
    public bool PinLocked { get; init; }
    public bool PinActualSize { get; init; }
    public int PinOpacity { get; init; } = 100;
    public AnnotationPreset DefaultStyle { get; init; } = new();
    public bool RememberStyles { get; init; }
    public Dictionary<string, AnnotationPreset>? ToolStyles { get; init; }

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
        if (Loupe is not { Valid: true } || Loupe.Disabled && StartWithLoupe ||
            SelectionBorderWidth is < 1 or > 12 || !ExportPreset.IsHex(SelectionBorderColor) ||
            Export is not { Valid: true })
            throw new InvalidDataException("Invalid capture or export settings.");
        if (RecoverableClosedPins is < 1 or > 10 || PinThumbnailSize is < 32 or > 1024 ||
            PinBorderWidth is < 0 or > 12 || !ExportPreset.IsHex(PinBorderColor) ||
            ToolbarAlignment is not ("left" or "right"))
            throw new InvalidDataException("Invalid pin or toolbar settings.");
        if (Theme is not ("light" or "dark" or "system") || PinOpacity is < 20 or > 100 ||
            !AnnotationPreset.KnownTool(StartTool) || PaletteOrder is not { Length: 6 } || !PaletteOrder.Order().SequenceEqual("012345") ||
            DefaultStyle is not { Valid: true } || ToolStyles != null && (!RememberStyles ||
            ToolStyles.Any(pair => !AnnotationPreset.KnownTool(pair.Key) || pair.Value is not { Valid: true })))
            throw new InvalidDataException("Invalid appearance settings.");
        if (ToolbarOverrides != null)
        {
            string[] ids = ToolbarOverrides.Split(',');
            if (ToolbarOverrides.Length > 512 || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length ||
                ids.Any(id => !ToolbarLayout.Known(id)))
                throw new InvalidDataException("Invalid toolbar layout.");
        }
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

    public CapturePreferences SaveStyles(string path, Dictionary<string, AnnotationPreset> styles)
    {
        if (!RememberStyles || (ToolStyles?.Count ?? 0) == styles.Count &&
            styles.All(pair => ToolStyles?.GetValueOrDefault(pair.Key) == pair.Value))
            return this;

        // Background updates must not silently replace externally edited or newer settings.
        using (var stream = File.OpenRead(path))
        {
            if (stream.Length > 65536) throw new InvalidDataException("Settings too large.");
            using var disk = JsonDocument.Parse(stream);
            // Earlier v1 files omit optional settings. Compare their effective defaults, never discard unknown fields.
            var options = new JsonSerializerOptions(JsonSerializerOptions.Web)
            {
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
            };
            if (disk.RootElement.ValueKind != JsonValueKind.Object ||
                !disk.RootElement.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out int v) || v != Version ||
                !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(disk.RootElement.Deserialize<CapturePreferences>(options), options),
                    JsonSerializer.SerializeToElement(this, options)))
                throw new InvalidDataException("Settings changed.");
        }
        var next = this with { ToolStyles = styles.Count == 0 ? null : new(styles) };
        next.Save(path);
        return next;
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
                if (stream.Length > 65536) throw new InvalidDataException("Settings too large.");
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
