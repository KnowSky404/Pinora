using System.Globalization;
using System.Text;

namespace Pinora.Core;

public static class OutputName
{
    public const string Default = "Pinora_$yyyyMMddhhmmss$";
    private static readonly string[] Fields = ["yyyy", "yy", "MM", "dd", "HH", "hh", "mm", "ss"];

    public static string Preview(string pattern, DateTime local)
    {
        // Quick Save validates the widest sequence before trying the first candidate.
        Render(pattern, local, 1000);
        return Render(pattern, local, 1);
    }

    public static string Render(string pattern, DateTime local, int sequence)
    {
        if (sequence is < 1 or > 1000 || string.IsNullOrEmpty(pattern) || Encoding.UTF8.GetByteCount(pattern) > 480)
            throw new InvalidDataException("Invalid name length or sequence.");
        var output = new StringBuilder();
        bool numbered = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] != '$')
            {
                output.Append(pattern[i]);
                continue;
            }

            int end = pattern.IndexOf('$', i + 1);
            if (end == -1)
                throw new InvalidDataException("Unclosed name field.");
            string group = pattern[(i + 1)..end];
            i = end;
            if (group.Length == 0)
                output.Append('$');
            else if (group == "seq")
            {
                numbered = true;
                output.Append(sequence.ToString("D3", CultureInfo.InvariantCulture));
            }
            else
                WriteDate(output, group, local);
        }
        string stem = output.ToString();
        if (stem.Length == 0 || Encoding.UTF8.GetByteCount(stem) > 240 || stem.EndsWith(' ') || stem.EndsWith('.') ||
            stem.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0 || stem.Any(char.IsControl))
            throw new InvalidDataException("Invalid file name.");
        string first = stem.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        if (first is "CON" or "PRN" or "AUX" or "NUL" or "CLOCK$" or "CONIN$" or "CONOUT$" ||
            first.Length == 4 && first[..3] is "COM" or "LPT" && "123456789¹²³".Contains(first[3]))
            throw new InvalidDataException("Reserved file name.");
        return numbered || sequence == 1 ? stem : FormattableString.Invariant($"{stem}-{sequence - 1}");
    }

    private static void WriteDate(StringBuilder output, string group, DateTime local)
    {
        bool found = false;
        for (int i = 0; i < group.Length;)
        {
            if (!char.IsAsciiLetterOrDigit(group[i]))
            {
                output.Append(group[i++]);
                continue;
            }
            string field = Fields.FirstOrDefault(name => group.AsSpan(i).StartsWith(name, StringComparison.Ordinal))
                ?? throw new InvalidDataException("Unknown date field.");
            output.Append(local.ToString(field == "hh" ? "HH" : field, CultureInfo.InvariantCulture));
            i += field.Length;
            found = true;
        }
        if (!found)
            throw new InvalidDataException("Missing date field.");
    }
}
