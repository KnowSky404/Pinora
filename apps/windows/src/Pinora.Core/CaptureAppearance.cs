using System.Text.Json.Serialization;

namespace Pinora.Core;

public sealed record LoupePreferences(bool Disabled = false, int GridSize = 9, int Scale = 12,
    string Marker = "outline", bool GridLines = true, bool Coordinates = true, string Tips = "auto")
{
    internal bool Valid => GridSize is 5 or 9 or 15 && Scale is >= 4 and <= 18 &&
        Marker is "outline" or "crosshair" or "hidden" && Tips is "auto" or "show" or "hide";
}

public sealed record ExportPreset(int Radius = 0, int Border = 0, string EdgeColor = "#FFFFFF",
    int Shadow = 0, string ShadowColor = "#000000", int Opacity = 50, string? Background = null)
{
    public static bool IsHex(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);

    [JsonIgnore]
    public bool Valid => Radius is >= 0 and <= 16384 && Border is >= 0 and <= 1024 &&
        Shadow is >= 0 and <= 1024 && Opacity is >= 0 and <= 100 && IsHex(EdgeColor) &&
        IsHex(ShadowColor) && (Background == null || IsHex(Background));

    public OutputStyle? ToStyle()
    {
        if (!Valid) throw new InvalidDataException("Invalid export settings.");
        if (Radius == 0 && Border == 0 && Shadow == 0 && Background == null) return null;
        return new OutputStyle(Radius, Border, Shadow, PinContent.Color(EdgeColor)!.Value,
            Background == null ? null : PinContent.Color(Background), PinContent.Color(ShadowColor)!.Value, Opacity);
    }
}
