using System.Text.RegularExpressions;

namespace PodWin.Core;

public static partial class ContainerRunCommandBuilder
{
    private static readonly Regex reservedDeviceNamePattern = new(@"\A(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|\z)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Pure syntax checks, independent of host OS, current directory, and filesystem access.
    internal static bool IsWindowsAbsolutePath(string? value, bool file)
    {
        if (value is null || !IsWellFormedPath(value) || value.Any(char.IsControl) ||
            value.Any(character => character is '<' or '>' or '"' or '|' or '?' or '*'))
            return false;
        string remainder;
        if (value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] is '\\' or '/')
            remainder = value[3..];
        else if (value.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = value[2..].Split(['\\', '/']);
            if (parts.Length < 2 || parts[0] is "" or "." or "?" || parts[1] == "")
                return false;
            remainder = value[2..];
        }
        else return false;
        if (remainder.Contains(':')) return false;
        if (remainder.Length == 0) return !file;
        return remainder.Split(['\\', '/']).All(segment => segment.Length > 0 &&
            !segment.EndsWith('.') && !char.IsWhiteSpace(segment[0]) && !char.IsWhiteSpace(segment[^1]) &&
            !reservedDeviceNamePattern.IsMatch(segment)) &&
            (!file || !value.StartsWith(@"\\", StringComparison.Ordinal) || value[2..].Split(['\\', '/']).Length >= 3);
    }

    private static string MountCsvField(string field) =>
        field.Contains(',') || field.Contains('"') ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : field;
}
