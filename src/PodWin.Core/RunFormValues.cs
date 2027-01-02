using System.Collections.Immutable;

namespace PodWin.Core;

/// <summary>One published port, as the form shows it: the two texts of its fields.</summary>
public sealed record RunFormPort(string HostPort, string ContainerPort);

/// <summary>
/// A license that comes with a value, such as an EULA. The Run is refused until the person accepts it.
/// <see cref="AcceptedValue"/> is what the variable holds once the person accepts: the form sets it then and takes it back when
/// the person withdraws, so that a value is never typed in the person's place and no default ever accepts a license.
/// </summary>
public sealed record RunFormLicense(string Name, string? Url = null, string? AcceptedValue = null);

/// <summary>
/// One environment value of the form. <see cref="Value"/> is null when no value is given yet, such as a password that a
/// starter leaves for the person to enter. <see cref="Required"/> keeps the Run off until a value is there.
/// <see cref="Description"/> says what the value is for, in words that a starter brings along.
/// </summary>
public sealed record RunFormEnvironmentValue(
    string Name,
    RunSecretText? Value = null,
    bool Hidden = false,
    bool Required = false,
    RunFormLicense? License = null,
    bool LicenseAccepted = false,
    string Description = "");

/// <summary>
/// One folder or volume of the form. A folder starts read-only. An <see cref="Optional"/> mount is only a suggestion of a
/// starter: while its <see cref="Source"/> is empty it is not part of the Run, and <see cref="Purpose"/> says what it holds.
/// </summary>
public sealed record RunFormMount(
    OrdinaryRunMountKind Kind, string Source, string ContainerPath, bool ReadOnly, bool Optional = false, string Purpose = "")
{
    private string containerPath = RunInputRules.NormalizeMountTarget(ContainerPath);

    public string ContainerPath
    {
        get => containerPath;
        init => containerPath = RunInputRules.NormalizeMountTarget(value);
    }
}

/// <summary>
/// Everything that a person can set in the Run form, as plain values. A preset saves it, and a starter fills the form with it.
/// Applying it only fills in the form: it validates nothing and runs nothing.
/// </summary>
public sealed record RunFormValues
{
    public string Name { get; init; } = "";

    /// <summary>One argument for each element, the way the form takes one on each line.</summary>
    public ImmutableArray<string> Arguments { get; init; } = [];

    /// <summary>The first port is the one that the form shows at the top.</summary>
    public ImmutableArray<RunFormPort> Ports { get; init; } = [];

    public string WorkingDirectory { get; init; } = "";
    public OrdinaryRestartPolicy Restart { get; init; } = OrdinaryRestartPolicy.No;
    public ImmutableArray<RunFormEnvironmentValue> Environment { get; init; } = [];
    public ImmutableArray<RunFormMount> Mounts { get; init; } = [];
}
