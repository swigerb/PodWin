using System.Collections.Immutable;

namespace PodWin.Core;

/// <summary>How a Run is carried out. The SDK is the default. The WSLc command line is used only for a field that the SDK lacks.</summary>
public enum OrdinaryRunRoute { Sdk, Cli }

/// <summary>What WSLc does when the container ends. WSLc 3.1.0 fixes it when the container is created.</summary>
public enum OrdinaryRestartPolicy { No, OnFailure, Always, UnlessStopped }

public enum OrdinaryRunMountKind { WindowsFolder, Volume }

/// <summary>
/// One mount of a Run. <see cref="Source"/> is a Windows folder path or a volume name, by <see cref="Kind"/>.
/// A Windows folder starts read-only and is checked again right before the run.
/// </summary>
public sealed record OrdinaryRunMount(OrdinaryRunMountKind Kind, string Source, string ContainerPath, bool ReadOnly);

public static class OrdinaryRestartPolicyNames
{
    public static string ToName(OrdinaryRestartPolicy policy) => policy switch
    {
        OrdinaryRestartPolicy.No => "no",
        OrdinaryRestartPolicy.OnFailure => "on-failure",
        OrdinaryRestartPolicy.Always => "always",
        OrdinaryRestartPolicy.UnlessStopped => "unless-stopped",
        _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };

    /// <summary>Exactly the four names that WSLc accepts. A retry count (<c>on-failure:3</c>) is not offered.</summary>
    public static bool TryParse(string? name, out OrdinaryRestartPolicy policy)
    {
        switch (name)
        {
            case "no": policy = OrdinaryRestartPolicy.No; return true;
            case "on-failure": policy = OrdinaryRestartPolicy.OnFailure; return true;
            case "always": policy = OrdinaryRestartPolicy.Always; return true;
            case "unless-stopped": policy = OrdinaryRestartPolicy.UnlessStopped; return true;
            default: policy = OrdinaryRestartPolicy.No; return false;
        }
    }
}

/// <summary>
/// A text that must reach WSLc and nowhere else: not a review, a log, an exception, a preset or a display. Its text, hash
/// and string form never show the value. Only the code that builds the request to WSLc, and the review of a value that
/// the person left visible, call <see cref="Reveal"/>; a test keeps that list short.
/// </summary>
public sealed class RunSecretText : IEquatable<RunSecretText>
{
    private readonly string value;

    public RunSecretText(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        this.value = value;
    }

    public static RunSecretText Empty { get; } = new("");

    public bool IsEmpty => value.Length == 0;

    public string Reveal() => value;

    public bool Equals(RunSecretText? other) => other is not null && string.Equals(value, other.value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as RunSecretText);

    public override int GetHashCode() => value.Length;

    public override string ToString() => "(hidden)";
}

/// <summary>
/// One environment value of a Run. <see cref="Hidden"/> keeps it out of the review. <see cref="AcceptedLicense"/> names
/// a license that the person accepted for this value, so that the review can say so.
/// </summary>
public sealed record OrdinaryRunEnvironmentValue(
    string Name, RunSecretText Value, bool Hidden, string? AcceptedLicense = null);

/// <summary>Names that suggest a secret. Their values start hidden.</summary>
public static class RunEnvironmentNames
{
    private static readonly string[] secretParts = ["PASSWORD", "SECRET", "TOKEN", "KEY", "CREDENTIAL", "PASSWD", "PASSPHRASE"];
    // Short words that are also a part of others, such as COMPASS and PWD, count only as the last word of a name.
    private static readonly string[] secretEndings = ["_PASS", "_PWD", "_AUTH"];
    private static readonly string[] secretNames = ["PASS", "AUTH", "PGPASS"];

    public static bool SuggestsSecret(string? name) =>
        !string.IsNullOrEmpty(name) &&
        (secretParts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase)) ||
            secretEndings.Any(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) ||
            secretNames.Contains(name, StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// The one function that decides the route, from the whole request. The SDK is the default. A restart policy needs the WSLc
/// command line, because the SDK has no such setting, and the command line route needs WSLc 3.1.0 on the client and on the
/// installed runtime.
/// </summary>
public static class OrdinaryRunRouter
{
    public static readonly Version CliRouteMinimumVersion = new(3, 1, 0, 0);

    public static OrdinaryRunRoute Choose(OrdinaryRestartPolicy restart) =>
        restart == OrdinaryRestartPolicy.No ? OrdinaryRunRoute.Sdk : OrdinaryRunRoute.Cli;

    /// <summary>Why the command line route can't run on this PC. Empty when it can. The texts are for diagnostics only.</summary>
    public static IReadOnlyList<string> CliRouteUnavailableReasons(RuntimeCapabilityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        List<string> reasons = [];
        if (!RuntimeCapabilities.IsAtLeast(context.ClientVersion, CliRouteMinimumVersion))
            reasons.Add("The WSLc client must be version 3.1.0 or later.");
        if (!RuntimeCapabilities.IsAtLeast(context.InstalledRuntimeVersion, CliRouteMinimumVersion))
            reasons.Add("The installed WSLc runtime must be version 3.1.0 or later.");
        return reasons;
    }

    public static bool IsCliRouteAvailable(RuntimeCapabilityContext context) => CliRouteUnavailableReasons(context).Count == 0;
}
