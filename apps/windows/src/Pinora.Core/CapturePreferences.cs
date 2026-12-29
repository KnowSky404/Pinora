using System.Text.Json;
using System.Text.Json.Nodes;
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
    public bool ShowToolOptions { get; init; } // Legacy flag kept for rollback.
    public bool AutoExpandTools { get; init; } = true;
    public bool DoubleClickCopy { get; init; } = true;

    public int RecoverableClosedPins { get; init; } = 1;
    public int PinThumbnailSize { get; init; } = 160;
    // Omitted widths use the new default. Persist an explicit zero to keep borderless pins.
    public int PinBorderWidth { get; init; } = 1;
    public string PinBorderColor { get; init; } = "#286447";
    public bool PinBorderDashed { get; init; }
    public string ToolbarAlignment { get; init; } = "right";
    public CaptureToolbarPreferences Toolbar { get; init; } = new();
    // Preserve this PRE.12 preference for rollback without changing the current editor.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CollapseInlineStyle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolbarOverrides { get; init; }
    public ToolbarLayout? ToolbarLayout { get; init; }

    [JsonIgnore]
    public ToolbarLayout EffectiveToolbar => ToolbarLayout is null
        ? CaptureToolbarMigration.Import(Toolbar, null) : Core.ToolbarLayout.Normalize(ToolbarLayout);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    [JsonConverter(typeof(UpdateChannelConverter))]
    public UpdateChannel UpdateChannel { get; init; }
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

    public static CapturePreferences Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        if (stream.Length > 65536)
            throw new InvalidDataException("Settings exceed 64 KiB.");
        using var document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int value) || value != 1)
            throw new InvalidDataException("Unsupported settings version.");

        var preferences = CaptureToolbarMigration.Read(root, JsonSerializerOptions.Web);
        preferences.Validate();
        return preferences;
    }

    private void Validate()
    {
        if (Loupe is not { Valid: true } || Loupe.Disabled && StartWithLoupe ||
            SelectionBorderWidth is < 1 or > 12 || !ExportPreset.IsHex(SelectionBorderColor) ||
            Export is not { Valid: true })
            throw new InvalidDataException("Invalid capture or export settings.");
        if (RecoverableClosedPins is < 1 or > 10 || PinThumbnailSize is < 32 or > 1024 ||
            PinBorderWidth is < 0 or > 12 || !ExportPreset.IsHex(PinBorderColor) ||
            ToolbarAlignment is not ("left" or "right") || Toolbar is not { Valid: true })
            throw new InvalidDataException("Invalid pin or toolbar settings.");
        if (Theme is not ("light" or "dark" or "system") || PinOpacity is < 20 or > 100 ||
            !AnnotationPreset.KnownTool(StartTool) || PaletteOrder is not { Length: 6 } || !PaletteOrder.Order().SequenceEqual("012345") ||
            DefaultStyle is not { Valid: true } || ToolStyles != null && (!RememberStyles ||
            ToolStyles.Any(pair => !AnnotationPreset.KnownTool(pair.Key) || pair.Value is not { Valid: true })))
            throw new InvalidDataException("Invalid appearance settings.");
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
        JsonObject original;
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
                !JsonNode.DeepEquals(CaptureToolbarMigration.Read(disk.RootElement, options).ForSave(), ForSave()))
                throw new InvalidDataException("Settings changed.");
            original = JsonObject.Create(disk.RootElement.Clone())!;
        }
        var next = this with { ToolStyles = styles.Count == 0 ? null : new(styles) };
        next.Validate();
        // Remembering a brush must not silently migrate the toolbar or rewrite its rollback fields.
        original["toolStyles"] = JsonSerializer.SerializeToNode(next.ToolStyles, JsonSerializerOptions.Web);
        Write(path, original);
        return next;
    }

    private JsonNode ForSave() => JsonSerializer.SerializeToNode(
        this with
        {
            ToolbarLayout = EffectiveToolbar,
            ToolbarOverrides = CaptureToolbarMigration.Overrides(ToolbarOverrides)
        }, JsonSerializerOptions.Web)!;

    public void Save(string path)
    {
        Validate();
        Write(path, ForSave());
    }

    private static void Write(string path, JsonNode data)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, $".capture-{Guid.NewGuid():N}.tmp");
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data, JsonSerializerOptions.Web);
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
