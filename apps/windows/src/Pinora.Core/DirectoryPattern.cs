using System.Text;

namespace Pinora.Core;

public static class DirectoryPattern
{
    public static bool HasValidDriveSyntax(string expanded) =>
        expanded.Length >= 3 && char.IsAsciiLetter(expanded[0]) && expanded[1] == ':' &&
        (expanded[2] is '\\' or '/') && !expanded.AsSpan(2).Contains(':');

    public static string Expand(string value, Func<string, string?> lookup)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value.Any(char.IsControl))
            throw new InvalidDataException("Invalid directory.");
        var output = new StringBuilder();
        for (int i = 0; i < value.Length;)
        {
            char marker = value[i++];
            if (marker is not ('%' or '$'))
                output.Append(marker);
            else if (i < value.Length && value[i] == marker)
            {
                output.Append(marker);
                i++;
            }
            else
            {
                int start = i;
                string name;
                if (marker == '%' || i < value.Length && value[i] == '{')
                {
                    if (marker == '$')
                        start++;
                    int end = value.IndexOf(marker == '%' ? '%' : '}', start);
                    if (end <= start)
                        throw new InvalidDataException("Bad variable.");
                    name = value[start..end];
                    i = end + 1;
                }
                else
                {
                    while (i < value.Length && (char.IsAsciiLetterOrDigit(value[i]) || value[i] == '_'))
                        i++;
                    if (i == start || char.IsAsciiDigit(value[start]))
                        throw new InvalidDataException("Bad variable.");
                    name = value[start..i];
                }
                if (name.Contains('=') || lookup(name) is not { Length: > 0 } text || text.Any(char.IsControl))
                    throw new InvalidDataException("Unknown directory variable.");
                output.Append(text);
            }
            if (output.Length > 32760)
                throw new InvalidDataException("Directory too long.");
        }
        return output.ToString();
    }
}
