using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Pinora.App.Workflows;

internal sealed record ProfileEntry(string Name, ServiceProfile Profile)
{
    public override string ToString() => "ProfileEntry";
}

// Number zero always uses the original service profile. No index or migration is needed.
internal sealed class ProfileSlot
{
    internal RemoteSlot Key { get; }
    internal ServiceKind Kind { get; }
    internal int Number { get; }

    private ProfileSlot(RemoteSlot key, ServiceKind kind, int number = 0) =>
        (Key, Kind, Number) = (key, kind, number);

    internal static IReadOnlyList<ProfileSlot> All { get; } =
    [
        new(RemoteSlot.Ocr, ServiceKind.RemoteOcr),
        new(RemoteSlot.OcrOne, ServiceKind.RemoteOcr, 1),
        new(RemoteSlot.OcrTwo, ServiceKind.RemoteOcr, 2),
        new(RemoteSlot.Translation, ServiceKind.RemoteTranslation),
        new(RemoteSlot.TranslationOne, ServiceKind.RemoteTranslation, 1),
        new(RemoteSlot.TranslationTwo, ServiceKind.RemoteTranslation, 2),
        new(RemoteSlot.Upload, ServiceKind.MicroBin)
    ];

    internal bool IsDefault => Number == 0;
    internal static IEnumerable<ProfileSlot> For(ServiceKind kind) => All.Where(slot => slot.Kind == kind);
    private sealed record Stored(int Version, string Name, ServiceProfile Profile);

    internal static bool ValidName(string? name) => name is { Length: >= 1 and <= 64 } &&
        name.EnumerateRunes().Count() <= 32 &&
        name == name.Trim() && name is not ("默认" or "默认配置") &&
        !name.Equals("Default", StringComparison.OrdinalIgnoreCase) &&
        !name.EnumerateRunes().Any(r => r == Rune.ReplacementChar || Rune.GetUnicodeCategory(r) is
            UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    internal string? Encode(ProfileEntry? entry)
    {
        if (entry == null) return null;
        if (IsDefault)
        {
            if (entry.Name != "") throw new ArgumentException();
            return entry.Profile.Encode(Kind);
        }
        if (!ValidName(entry.Name)) throw new ArgumentException();
        entry.Profile.Validate(Kind);
        string json = JsonSerializer.Serialize(new Stored(1, entry.Name, entry.Profile), JsonSerializerOptions.Strict);
        if (Encoding.UTF8.GetByteCount(json) > 2560) throw new ArgumentException();
        return json;
    }

    internal ProfileEntry? Decode(string? json)
    {
        if (json == null) return null;
        if (IsDefault) return new("", ServiceProfile.Decode(Kind, json));
        if (Encoding.UTF8.GetByteCount(json) > 2560) throw new InvalidDataException();
        var stored = JsonSerializer.Deserialize<Stored>(json, JsonSerializerOptions.Strict);
        if (stored is not { Version: 1, Profile: not null } || !ValidName(stored.Name)) throw new InvalidDataException();
        stored.Profile.Validate(Kind);
        return new(stored.Name, stored.Profile);
    }
}
