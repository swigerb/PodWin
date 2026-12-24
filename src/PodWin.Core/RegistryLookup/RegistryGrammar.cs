using System.Text.RegularExpressions;

namespace PodWin.Core.RegistryLookup;

/// <summary>
/// The grammar of what registries may name. Registry text that does not match is dropped, never shown. The patterns follow
/// the OCI distribution specification and the reference grammar that PodWin's pull validator uses.
/// </summary>
internal static class RegistryGrammar
{
    public const int MaximumRepositoryLength = 255;
    public const int MaximumTagLength = 128;

    private static readonly Regex repositoryPattern = new(
        @"\A[a-z0-9]+(?:(?:\.|_{1,2}|-+)[a-z0-9]+)*(?:/[a-z0-9]+(?:(?:\.|_{1,2}|-+)[a-z0-9]+)*)*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex tagPattern = new(
        @"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex digestPattern = new(
        @"\Asha256:[a-f0-9]{64}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Operating system, architecture and variant names such as linux, amd64, arm64, ppc64le and v8.
    private static readonly Regex platformPattern = new(
        @"\A[a-z0-9][a-z0-9._-]{0,31}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool IsRepository(string? value) =>
        value is { Length: > 0 and <= MaximumRepositoryLength } && repositoryPattern.IsMatch(value);

    public static bool IsTag(string? value) => value is not null && tagPattern.IsMatch(value);

    public static bool IsDigest(string? value) => value is not null && digestPattern.IsMatch(value);

    public static bool IsPlatformName(string? value) => value is not null && platformPattern.IsMatch(value);
}
