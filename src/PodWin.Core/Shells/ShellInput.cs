using System.Globalization;
using System.Text;

namespace PodWin.Core.Shells;

/// <summary>
/// The one set of rules for what may travel to <c>wslc</c> through the shell broker. PodWin checks a request with
/// these functions before it sends it, and the broker checks it again when it arrives, so neither side trusts the other.
/// </summary>
public static class ShellInput
{
    public static bool IsValidSessionName(string? value) =>
        value is { Length: > 0 and <= ShellLimits.MaxSessionNameLength } &&
        !string.IsNullOrWhiteSpace(value) && value[0] != '-' && IsPlainText(value);

    public static bool IsValidContainerId(string? value) =>
        value is { Length: ShellLimits.ContainerIdLength } && value.All(char.IsAsciiHexDigit);

    public static bool IsValidShellPath(string? value) =>
        value is { Length: > 0 and <= ShellLimits.MaxShellPathLength } && value[0] == '/' && IsPlainText(value);

    /// <summary>A line of text that the broker shows in its window. No control characters, so no escape sequences.</summary>
    public static bool IsValidText(string? value) =>
        !string.IsNullOrWhiteSpace(value) && IsPlainText(value) &&
        Encoding.UTF8.GetByteCount(value) <= ShellLimits.MaxTextBytes;

    public static bool IsValid(ShellBrokerTexts? texts) =>
        texts is not null && IsValidText(texts.Banner) && IsValidText(texts.StartFailed) &&
        IsValidText(texts.ShellNotFound) && IsValidText(texts.EarlyExit) && IsValidText(texts.PressEnter);

    public static bool IsValid(ShellLaunchRequest? request) =>
        request is not null && IsValidSessionName(request.SessionName) && IsValidContainerId(request.ContainerId) &&
        IsValidShellPath(request.ShellPath) && IsValid(request.Texts) && IsValidText(request.DeclinedText);

    // Well-formed UTF-16 (the wire is UTF-8), and nothing a terminal would act on.
    private static bool IsPlainText(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsHighSurrogate(character))
            {
                if (++index == value.Length || !char.IsLowSurrogate(value[index]))
                    return false;
                continue;
            }
            if (char.IsLowSurrogate(character))
                return false;
            if (char.IsControl(character) ||
                CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                return false;
        }
        return true;
    }
}
