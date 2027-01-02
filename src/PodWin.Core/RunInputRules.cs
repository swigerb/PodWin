namespace PodWin.Core;

/// <summary>Shared checks of what a person types into the Run form. Each one reads text and nothing else.</summary>
internal static class RunInputRules
{
    public const int MaximumPathLength = 4096;
    public const int MaximumEnvironmentNameLength = 255;
    public const int MaximumEnvironmentValueLength = 32768;

    /// <summary>True when every surrogate has its pair, so the text can be sent to WSLc as UTF-8.</summary>
    public static bool IsWellFormed(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (char.IsHighSurrogate(value[index]))
            {
                if (++index == value.Length || !char.IsLowSurrogate(value[index]))
                    return false;
            }
            else if (char.IsLowSurrogate(value[index]))
                return false;
        }
        return true;
    }

    /// <summary>
    /// An absolute path inside the container, such as <c>/app</c>. It has no control character and no space at its end,
    /// which a person would not mean and WSLc would turn into a folder with that name.
    /// </summary>
    public static bool IsLinuxAbsolutePath(string? value) =>
        value is { Length: > 0 and <= MaximumPathLength } &&
        value[0] == '/' &&
        IsWellFormed(value) &&
        !value.Any(char.IsControl) &&
        !char.IsWhiteSpace(value[^1]);

    /// <summary>Removes only one final slash from an absolute mount target; repeated slashes stay for validation to refuse.</summary>
    public static string NormalizeMountTarget(string? value) =>
        value is { Length: > 1 } && value[0] == '/' && value[^1] == '/' && value[^2] != '/'
            ? value[..^1]
            : value ?? "";

    /// <summary>A portable variable name: ASCII letters, digits and underscores, and not a digit first.</summary>
    public static bool IsEnvironmentName(string? name) =>
        name is { Length: > 0 and <= MaximumEnvironmentNameLength } &&
        !char.IsAsciiDigit(name[0]) &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    /// <summary>
    /// A value that WSLc can carry. A line break, a tab or a quote is fine. A NUL ends a C string, so it can't be sent, and a
    /// lone surrogate has no UTF-8 form.
    /// </summary>
    public static bool CanBeSent(string? value) =>
        value is { Length: <= MaximumEnvironmentValueLength } &&
        !value.Contains('\0') &&
        IsWellFormed(value);

    /// <summary>
    /// True when the value has U+001A (Ctrl+Z). WSLc reads an environment file in text mode, where that character ends the
    /// file: the value would be cut there and every value after it dropped, without an error. No route sends such a value, so it
    /// stays valid when the restart policy, which chooses the file, changes.
    /// </summary>
    public static bool HasEndOfFileCharacter(string? value) => value is not null && value.Contains('\u001A');
}
