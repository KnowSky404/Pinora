using System.Globalization;
using System.Text.RegularExpressions;

namespace Pinora.Core;

public static partial class WindowsReleaseVersion
{
    // Match the Windows subset in scripts/release_version.py, including historical native tags.
    private const string Number = @"(?:0|[1-9][0-9]*)";

    [GeneratedRegex($@"\A({Number}\.{Number}\.{Number})(?:-(?:native|pre)\.({Number}))?\z")]
    private static partial Regex VersionPattern();

    public static (Version Number, int Channel, int Iteration)? Parse(string value)
    {
        var match = VersionPattern().Match(value);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var number) ||
            number.Major > 65534 || number.Minor > 65534 || number.Build > 65534)
            return null;
        if (!match.Groups[2].Success) return (number, 1, 0);
        return int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int iteration)
            ? (number, 0, iteration) : null;
    }
}
