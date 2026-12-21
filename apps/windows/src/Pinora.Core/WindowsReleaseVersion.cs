using System.Globalization;
using System.Text.RegularExpressions;

namespace Pinora.Core;

public static partial class WindowsReleaseVersion
{
    // Match the Windows subset in scripts/release_version.py, including historical native tags.
    private const string Number = @"(?:0|[1-9][0-9]*)";

    [GeneratedRegex($@"\A({Number}\.{Number}\.{Number})(?:-(alpha|beta|native|pre|rc)\.({Number}))?\z")]
    private static partial Regex VersionPattern();

    public static (Version Number, bool IsStable, int Stage, int Iteration)? Parse(string value)
    {
        var match = VersionPattern().Match(value);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var number) ||
            number.Major > 65534 || number.Minor > 65534 || number.Build > 65534)
            return null;
        if (!match.Groups[2].Success) return (number, true, 0, 0);
        if (!int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int iteration))
            return null;
        // The supported text identifiers sort ordinally under SemVer.
        int stage = match.Groups[2].Value switch
        {
            "alpha" => 0,
            "beta" => 1,
            "native" => 2,
            "pre" => 3,
            "rc" => 4,
            _ => throw new InvalidOperationException("Unsupported Windows release stage.")
        };
        return (number, false, stage, iteration);
    }
}
