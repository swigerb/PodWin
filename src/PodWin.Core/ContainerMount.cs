using System.Globalization;

namespace PodWin.Core;

public enum ContainerMountKind { Bind, NamedVolume, AnonymousVolume, Tmpfs }

/// <summary>Structured --mount input; preview never probes paths or creates volumes.</summary>
public sealed class ContainerMount
{
    public ContainerMountKind Kind { get; init; }
    public string Source { get; init; } = "";
    public string Target { get; init; } = "";
    public bool ReadOnly { get; init; }
    /// <summary>Bind-only --volume semantics, requiring separate creation consent before execution.</summary>
    public bool CreateSourceIfMissing { get; init; }
    /// <summary>Explicit --tmpfs option tokens; cannot be combined with structured size/mode or ReadOnly.</summary>
    public IReadOnlyList<string> TmpfsOptions { get; init; } = [];
    public long? TmpfsSizeBytes { get; init; }
    /// <summary>Numeric mode, formatted as octal; zero uses the runtime default.</summary>
    public uint? TmpfsMode { get; init; }
    public string? BindRecursive { get; init; }
    public string? BindPropagation { get; init; }
    public bool? BindNonRecursive { get; init; }
    public bool? VolumeNoCopy { get; init; }
    public string? VolumeDriver { get; init; }
    public IReadOnlyList<ContainerLabel> VolumeLabels { get; init; } = [];
    public IReadOnlyList<ContainerLabel> VolumeOptions { get; init; } = [];
    public string? Consistency { get; init; }
}

public static partial class ContainerRunCommandBuilder
{
    private static readonly System.Text.RegularExpressions.Regex tmpfsOptionPattern =
        new(@"\A[a-z][a-z0-9_-]*(?:=[A-Za-z0-9_./-]+)?\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    private static void ValidateMountOptions(ContainerMount mount, string field, List<RunConfigurationError> errors)
    {
        if (mount.CreateSourceIfMissing && mount.Kind != ContainerMountKind.Bind)
            errors.Add(new(field + ".CreateSourceIfMissing", "Creating a missing source is available only for bind mounts."));
        if (mount.CreateSourceIfMissing && mount.Target?.Contains(':') == true)
            errors.Add(new(field + ".Target", "The --volume grammar cannot represent a colon in the target."));
        if (mount.CreateSourceIfMissing && mount.BindRecursive is not null)
            errors.Add(new(field + ".BindRecursive", "The --volume grammar cannot represent a recursive-bind option."));
        if (mount.TmpfsOptions is null)
            errors.Add(new(field + ".TmpfsOptions", "Provide a list of tmpfs option tokens, or an empty list."));
        else if (mount.TmpfsOptions.Count > 0)
        {
            if (mount.Kind != ContainerMountKind.Tmpfs || mount.TmpfsSizeBytes is not null ||
                mount.TmpfsMode is not null || mount.ReadOnly)
                errors.Add(new(field + ".TmpfsOptions", "Explicit tmpfs tokens require tmpfs and cannot be combined with size, mode, or ReadOnly; request ro as a token instead."));
            if (mount.Target?.Contains(':') == true)
                errors.Add(new(field + ".Target", "The --tmpfs grammar cannot represent a colon in the target."));
            for (var index = 0; index < mount.TmpfsOptions.Count; index++)
                if (mount.TmpfsOptions[index] is not { } option ||
                    !tmpfsOptionPattern.IsMatch(option))
                    errors.Add(new($"{field}.TmpfsOptions[{index}]", "Use a single explicit option token without commas, colons, quotes, or controls."));
        }
        if (mount.TmpfsSizeBytes is < 0 || mount.Kind != ContainerMountKind.Tmpfs && mount.TmpfsSizeBytes is not null)
            errors.Add(new(field + ".TmpfsSizeBytes", "Use a nonnegative byte count on tmpfs mounts only."));
        if (mount.Kind != ContainerMountKind.Tmpfs && mount.TmpfsMode is not null)
            errors.Add(new(field + ".TmpfsMode", "A tmpfs mode requires a tmpfs mount."));
        if (mount.BindRecursive is not null && (mount.Kind != ContainerMountKind.Bind || mount.BindRecursive != "enabled"))
            Unsupported("BindRecursive");
        if (mount.BindPropagation is not null) Unsupported("BindPropagation");
        if (mount.BindNonRecursive is not null) Unsupported("BindNonRecursive");
        if (mount.VolumeNoCopy is not null) Unsupported("VolumeNoCopy");
        if (mount.VolumeDriver is not null) Unsupported("VolumeDriver");
        if (mount.VolumeLabels is null || mount.VolumeLabels.Count != 0) Unsupported("VolumeLabels");
        if (mount.VolumeOptions is null || mount.VolumeOptions.Count != 0) Unsupported("VolumeOptions");
        if (mount.Consistency is not null) Unsupported("Consistency");

        void Unsupported(string property) =>
            errors.Add(new(field + "." + property, "Unsupported by this runtime: the reviewed WSLc mount transport cannot represent this option."));
    }

    private static string[] FormatMountArguments(ContainerMount mount)
    {
        var target = RunInputRules.NormalizeMountTarget(mount.Target);
        if (mount.CreateSourceIfMissing)
            return ["--volume", $"{mount.Source}:{target}:{(mount.ReadOnly ? "ro" : "rw")}"];
        if (mount.TmpfsOptions.Count > 0)
            return ["--tmpfs", target + ":" + string.Join(',', mount.TmpfsOptions)];
        var type = mount.Kind switch
        {
            ContainerMountKind.Bind => "bind",
            ContainerMountKind.Tmpfs => "tmpfs",
            _ => "volume"
        };
        var result = $"type={type},{MountCsvField("source=" + mount.Source)},{MountCsvField("target=" + target)},readonly={(mount.ReadOnly ? "true" : "false")}";
        if (mount.TmpfsSizeBytes is { } size)
            result += ",tmpfs-size=" + size.ToString(CultureInfo.InvariantCulture);
        if (mount.TmpfsMode is { } mode)
            result += ",tmpfs-mode=" + Convert.ToString(mode, 8);
        if (mount.BindRecursive is not null)
            result += ",bind-recursive=enabled";
        return ["--mount", result];
    }
}
