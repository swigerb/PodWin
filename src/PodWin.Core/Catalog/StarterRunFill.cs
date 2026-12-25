using System.Collections.Immutable;
using System.Globalization;

namespace PodWin.Core.Catalog;

/// <summary>The host port that PodWin proposes for one port of a starter, and what it found out about the suggested one.</summary>
/// <param name="SuggestedState">What Windows says about the suggested port: only a port that is in use or reserved is moved.</param>
public sealed record StarterPortFill(
    int ContainerPort,
    int SuggestedHostPort,
    int HostPort,
    HostPortChoiceKind Kind,
    HostPortState SuggestedState,
    string Label)
{
    /// <summary>True when the proposal is not the suggestion, so the form has to say so.</summary>
    public bool IsMoved => Kind == HostPortChoiceKind.Moved;
}

/// <summary>
/// What a starter puts into the Run form: the values, the host port that each of its ports got, and the web port that the
/// Open in browser link follows. Nothing here has been validated, and nothing runs.
/// </summary>
/// <param name="WebContainerPort">The container port of the first port that serves a web page, or null when none does.</param>
public sealed record StarterRunFill(
    RunFormValues Values,
    ImmutableArray<StarterPortFill> Ports,
    string SuggestedName,
    int? WebContainerPort);

/// <summary>
/// Turns the preset of a starter into the values of the Run form, with what this PC says: a free name and free host ports.
/// It never makes up a value. A secret and a license stay empty for the person, and a folder stays empty too: a starter
/// never proposes a Windows folder, because the form shares one only after Windows says where it really is. A folder starts
/// read-only, except where the image keeps its data: a database ends at once when it can't change its data folder. The form
/// and the review say that the container can change such a folder.
/// </summary>
public static class StarterRunFillBuilder
{
    /// <summary>The longest container name that the catalog allows.</summary>
    public const int MaximumNameLength = 63;

    /// <summary>The highest number that is added to a name that is taken: <c>nginx-web-2</c> up to <c>nginx-web-999</c>.</summary>
    public const int HighestNameNumber = 999;

    public static StarterRunFill Build(StarterImageItem starter, HostPortSnapshot ports, IEnumerable<string> takenNames)
    {
        ArgumentNullException.ThrowIfNull(starter);
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(takenNames);

        var preset = starter.RunPreset;
        var fills = ChoosePorts(preset.Ports, ports);
        var values = new RunFormValues
        {
            Name = FreeName(preset.DefaultContainerName, takenNames),
            Arguments = preset.Args,
            Ports = [.. fills.Select(fill => new RunFormPort(
                fill.HostPort.ToString(CultureInfo.InvariantCulture), fill.ContainerPort.ToString(CultureInfo.InvariantCulture)))],
            Environment = [.. preset.Environment.Select(variable => Variable(starter, variable))],
            Mounts = [.. preset.Mounts.Select(mount => new RunFormMount(
                OrdinaryRunMountKind.WindowsFolder, "", mount.ContainerPath, ReadOnly: !mount.Writable, Optional: true, mount.Purpose))]
        };
        var web = preset.Ports.FirstOrDefault(port => port.BrowserScheme is not null);
        return new(values, fills, preset.DefaultContainerName, web?.ContainerPort);
    }

    /// <summary>
    /// The name itself when no container has it, and otherwise the name with the first number from 2 that no container has:
    /// <c>nginx-web-2</c>. A number never makes a name longer than the catalog allows, so a long name loses its end first.
    /// </summary>
    public static string FreeName(string name, IEnumerable<string> takenNames)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(takenNames);

        // A container name comes with a slash in front of it when it is read from an inspect.
        var taken = takenNames.Select(taken => taken.TrimStart('/')).ToHashSet(StringComparer.Ordinal);
        if (!taken.Contains(name))
            return name;

        for (var number = 2; number <= HighestNameNumber; number++)
        {
            var suffix = "-" + number.ToString(CultureInfo.InvariantCulture);
            var kept = name.Length + suffix.Length > MaximumNameLength ? name[..(MaximumNameLength - suffix.Length)] : name;
            if (!taken.Contains(kept + suffix))
                return kept + suffix;
        }

        // Every number is taken. The name stays as it is and the Run says that it is taken, which the person can change.
        return name;
    }

    // Each port keeps its own suggestion whenever it can: a port that has to move never takes the suggestion of a later port, and
    // so the note beside it names the real reason, that a program or Windows holds the suggested port.
    private static ImmutableArray<StarterPortFill> ChoosePorts(ImmutableArray<StarterPortPreset> presets, HostPortSnapshot ports)
    {
        var chosen = new HashSet<int>();
        var result = ImmutableArray.CreateBuilder<StarterPortFill>(presets.Length);
        for (var index = 0; index < presets.Length; index++)
        {
            var preset = presets[index];
            var others = new HashSet<int>(chosen);
            for (var other = index + 1; other < presets.Length; other++)
                others.Add(presets[other].SuggestedHostPort);

            var choice = ports.Choose(preset.SuggestedHostPort, HostPortSnapshot.DefaultSearchSpan, others);
            // A port that nothing free is left for keeps its suggestion, and the form flags it as taken.
            chosen.Add(choice.Port);
            result.Add(new(
                preset.ContainerPort, preset.SuggestedHostPort, choice.Port, choice.Kind,
                ports.StateOf(preset.SuggestedHostPort), preset.Label));
        }
        return result.ToImmutable();
    }

    private static RunFormEnvironmentValue Variable(StarterImageItem starter, StarterEnvPreset variable)
    {
        // A license is a choice of the person: the variable holds nothing, and is not "required" as a typed value, until the
        // person accepts. The catalog gives a secret no default, so nothing here can make up a password.
        var license = variable.LicenseUrl is { } url ? new RunFormLicense(starter.DisplayName, url, variable.AcceptedValue) : null;
        return new(
            variable.Name,
            variable.DefaultValue.Length > 0 ? new RunSecretText(variable.DefaultValue) : null,
            Hidden: variable.IsSecret,
            Required: variable.Required && license is null,
            license,
            LicenseAccepted: false,
            variable.Description);
    }
}
