using System.Globalization;
using System.Text.RegularExpressions;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>The parts of a row that a message can belong to. They go into the field of an error, such as Environment[2].Value.</summary>
public static class RunRowParts
{
    public const string HostPort = "HostPort";
    public const string ContainerPort = "ContainerPort";
    public const string Name = "Name";
    public const string Value = "Value";
    public const string License = "License";
    public const string Source = "Source";
    public const string Target = "Target";

    /// <summary>The parts in the order that a row shows them.</summary>
    public static IReadOnlyList<string> InRowOrder { get; } = [HostPort, ContainerPort, Name, Value, License, Source, Target];
}

/// <summary>
/// Finds the row of the form that an error belongs to. The policy counts every port from 0 and names a field such as
/// Ports[1].HostPort. The form shows the first port on its own and the others as rows, so it renames those fields first.
/// </summary>
public static partial class RunFieldPath
{
    /// <summary>The groups whose rows carry messages, in the order that the form shows them.</summary>
    public static IReadOnlyList<string> RowGroups { get; } = [RunFormGroups.MorePorts, RunFormGroups.Environment, RunFormGroups.Mounts];

    /// <summary>Moves a port error to the first port's fields or to the row of the port, counting the rows from 0.</summary>
    public static RunConfigurationError PortToForm(RunConfigurationError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var match = PolicyPort().Match(error.Field);
        if (!match.Success)
            return error;

        var index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var rest = match.Groups[2].Value;
        return error with
        {
            Field = index == 0 ? RunFormGroups.MainPort + rest : $"{RunFormGroups.MorePorts}[{index - 1}]{rest}"
        };
    }

    /// <summary>
    /// Moves a mount error to the row that it belongs to. The policy counts only the mounts that are part of the Run, and the form
    /// also shows the optional folders that nothing has filled in, so the Nth mount of the policy is the row <c>rowOfMount[N]</c>.
    /// </summary>
    public static RunConfigurationError MountToForm(RunConfigurationError error, IReadOnlyList<int> rowOfMount)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(rowOfMount);

        var match = PolicyMount().Match(error.Field);
        if (!match.Success)
            return error;

        var index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        if (index >= rowOfMount.Count)
            return error;

        var row = rowOfMount[index];
        return error with
        {
            Field = $"{RunFormGroups.Mounts}[{row}]{match.Groups[2].Value}",
            Index = error.Index is null ? null : row
        };
    }

    /// <summary>The group, the row (counted from 0) and the part of a field such as Environment[2].Value, or null for any other field.</summary>
    public static (string Group, int Index, string Part)? RowOf(string field)
    {
        ArgumentNullException.ThrowIfNull(field);

        var match = FormRow().Match(field);
        if (!match.Success)
            return null;

        var group = match.Groups[1].Value;
        var suffix = match.Groups[3].Value;
        var part = group switch
        {
            RunFormGroups.MorePorts => suffix == RunRowParts.ContainerPort ? RunRowParts.ContainerPort : RunRowParts.HostPort,
            RunFormGroups.Environment => suffix is RunRowParts.Value or RunRowParts.License ? suffix : RunRowParts.Name,
            _ => suffix == RunRowParts.Target ? RunRowParts.Target : RunRowParts.Source
        };
        return (group, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), part);
    }

    [GeneratedRegex(@"\APorts\[(\d{1,3})\](.*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PolicyPort();

    [GeneratedRegex(@"\AMounts\[(\d{1,3})\](.*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PolicyMount();

    [GeneratedRegex(@"\A(MorePorts|Environment|Mounts)\[(\d{1,3})\](?:\.(\w+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex FormRow();
}
