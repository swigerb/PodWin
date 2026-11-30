using System.Text.RegularExpressions;

namespace PodWin.Core;

public static class ImageReferenceValidator
{
    // Conservative initial reference subset: IPv6 registries and non-sha256 digests are not supported.
    // Repository separators: one period, one/two underscores, or a hyphen run.
    // Reference: https://github.com/distribution/reference/blob/v0.6.0/regexp.go (pathComponent).
    private static readonly Regex referencePattern = new(
        @"\A(?:[a-z0-9]+(?:[.-][a-z0-9]+)*(?::[0-9]{1,5})?/)?"
        + @"[a-z0-9]+(?:(?:\.|_{1,2}|-+)[a-z0-9]+)*(?:/[a-z0-9]+(?:(?:\.|_{1,2}|-+)[a-z0-9]+)*)*"
        + @"(?::[A-Za-z0-9_][A-Za-z0-9_.-]{0,127})?(?:@sha256:[a-fA-F0-9]{64})?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool IsValid(string? value) =>
        value is { Length: > 0 and <= 512 } && referencePattern.IsMatch(value);
}
