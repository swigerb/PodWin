using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>What came of filling in the form with a preset or a starter. When it did not apply, the form is as it was.</summary>
public sealed record RunFormApplyResult(bool Applied, string Problem = "");

// The groups of the form below the first port: more ports, environment values, folders and volumes, and the advanced fields.
public sealed partial class ContainerRunViewModel
{
    public ObservableCollection<RunPortRow> MorePorts { get; } = [];
    public ObservableCollection<RunEnvironmentRow> EnvironmentValues { get; } = [];
    public ObservableCollection<RunMountRow> Mounts { get; } = [];

    [ObservableProperty]
    public partial bool IsMorePortsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsEnvironmentExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsMountsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsAdvancedExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsPresetsExpanded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdvancedHeader))]
    public partial string WorkingDirectory { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestartIndex), nameof(AdvancedHeader), nameof(RestartConsequence))]
    public partial OrdinaryRestartPolicy Restart { get; set; }

    public string MorePortsHeader => Header("ContainerRunGroupMorePorts", MorePorts.Count);
    public string EnvironmentHeader => Header("ContainerRunGroupEnvironment", EnvironmentValues.Count);
    public string MountsHeader => Header("ContainerRunGroupMounts", Mounts.Count);

    public string AdvancedHeader =>
        Header("ContainerRunGroupAdvanced", (WorkingDirectory.Length > 0 ? 1 : 0) + (Restart == OrdinaryRestartPolicy.No ? 0 : 1));

    public bool CanAddPort => PublishPort && MorePorts.Count < MaximumMorePorts;
    public bool CanAddEnvironment => EnvironmentValues.Count < OrdinaryContainerRunPlan.MaximumEnvironmentValues;
    public bool CanAddFolder => services.Folders is not null && Mounts.Count < OrdinaryContainerRunPlan.MaximumMounts;
    public bool CanAddVolume => VolumeNames() is not null && Mounts.Count < OrdinaryContainerRunPlan.MaximumMounts;
    public bool CanBrowse => services.FolderPicker is not null;

    /// <summary>Why more ports can't be added yet. Every port goes to this PC only, and only when the first port is published.</summary>
    public string MorePortsNote => PublishPort ? "" : strings.GetString("ContainerRunMorePortsNeedPublish");

    /// <summary>Said when PodWin could not read which ports are in use, so the form doesn't claim that a port is free.</summary>
    public string PortsNote =>
        PublishPort && services.Ports is not null && !inUsePorts.IsKnown ? strings.GetString("ContainerRunPortsUnknown") : "";

    public string VolumesUnavailableReason => VolumeNames() is null ? strings.GetString("ContainerRunVolumesUnavailable") : "";

    public bool IsRestartAvailable => OrdinaryRunRouter.IsCliRouteAvailable(capabilities);
    public string RestartUnavailableReason => IsRestartAvailable ? "" : strings.GetString("ContainerRunRestartUnavailable");
    public string RestartNoLabel => RunRestartText.Label(strings, OrdinaryRestartPolicy.No);
    public string RestartOnFailureLabel => RunRestartText.Label(strings, OrdinaryRestartPolicy.OnFailure);
    public string RestartAlwaysLabel => RunRestartText.Label(strings, OrdinaryRestartPolicy.Always);
    public string RestartUnlessStoppedLabel => RunRestartText.Label(strings, OrdinaryRestartPolicy.UnlessStopped);

    /// <summary>What the chosen policy does, and that it can't be changed after the container is created.</summary>
    public string RestartConsequence => strings.GetString(
        Restart == OrdinaryRestartPolicy.No ? "ContainerRunRestartNoteNo" : "ContainerRunRestartNote");

    public int RestartIndex
    {
        get => (int)Restart;
        set
        {
            if (Enum.IsDefined((OrdinaryRestartPolicy)value))
                Restart = (OrdinaryRestartPolicy)value;
        }
    }

    partial void OnWorkingDirectoryChanged(string value)
    {
        if (suspended)
            return;
        workingDirectoryEdited = true;
        Revalidate();
    }

    partial void OnRestartChanged(OrdinaryRestartPolicy value)
    {
        if (!suspended)
            Revalidate();
    }

    public RunPortRow? AddPort()
    {
        if (!CanAddPort)
            return null;

        var row = new RunPortRow(strings);
        Add(MorePorts, row);
        return row;
    }

    public RunEnvironmentRow? AddEnvironment()
    {
        if (!CanAddEnvironment)
            return null;

        var row = new RunEnvironmentRow(strings);
        Add(EnvironmentValues, row);
        return row;
    }

    public RunMountRow? AddFolder() => CanAddFolder ? AddMount(OrdinaryRunMountKind.WindowsFolder) : null;

    public RunMountRow? AddVolume() => CanAddVolume ? AddMount(OrdinaryRunMountKind.Volume) : null;

    public void RemovePort(RunPortRow row) => Remove(MorePorts, row);

    public void RemoveEnvironment(RunEnvironmentRow row) => Remove(EnvironmentValues, row);

    public void RemoveMount(RunMountRow row) => Remove(Mounts, row);

    /// <summary>Lets the person pick a folder for a mount. The pick only fills in the path, and the form checks it like any other.</summary>
    public async Task BrowseAsync(RunMountRow row, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (services.FolderPicker is not { } picker || !row.IsFolder)
            return;

        string? path;
        try
        {
            path = await picker.PickAsync(cancellationToken);
        }
        catch (Exception exception) when (
            exception is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            row.BrowseMessage = strings.GetString("ContainerRunBrowseFailed");
            return;
        }

        if (path is { Length: > 0 })
            row.Source = path;
    }

    /// <summary>Everything that the form holds, as plain values. A preset saves it, and a starter fills the form with it.</summary>
    public RunFormValues GetValues() => new()
    {
        Name = Name,
        Arguments = ParseArguments(ArgumentsText),
        Ports = PublishPort
            ? [new(Text(HostPort), Text(ContainerPort)), .. MorePorts.Select(row => new RunFormPort(Text(row.HostPort), Text(row.ContainerPort)))]
            : [],
        WorkingDirectory = WorkingDirectory,
        Restart = Restart,
        Environment = [.. EnvironmentValues.Select(row => new RunFormEnvironmentValue(
            row.Name, new RunSecretText(row.Value), row.IsHidden, row.Required, row.License, row.LicenseAccepted, row.Description))],
        // An optional folder that nothing has filled in is a suggestion and not a value, so a preset does not keep it.
        Mounts = [.. Mounts.Where(row => !row.IsUnused).Select(row =>
            new RunFormMount(row.Kind, row.Source, row.ContainerPath, row.ReadOnly, row.IsOptional, row.Purpose))]
    };

    /// <summary>
    /// Fills in the form with these values. It validates nothing and runs nothing: the person still reviews and confirms. A
    /// value that the form can't show is refused as a whole, so nothing is dropped quietly.
    /// </summary>
    public RunFormApplyResult Apply(RunFormValues values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var arguments = values.Arguments.IsDefault ? [] : values.Arguments;
        var ports = values.Ports.IsDefault ? [] : values.Ports;
        var variables = values.Environment.IsDefault ? [] : values.Environment;
        var mounts = values.Mounts.IsDefault ? [] : values.Mounts;
        if (arguments.Any(argument => argument.AsSpan().IndexOfAny('\r', '\n') >= 0))
            return new(false, strings.GetString("ContainerRunApplyArgumentLineBreak"));
        if (ports.Length > OrdinaryContainerRunPlan.MaximumPorts ||
            variables.Length > OrdinaryContainerRunPlan.MaximumEnvironmentValues ||
            mounts.Length > OrdinaryContainerRunPlan.MaximumMounts)
            return new(false, strings.GetString("ContainerRunApplyTooMany"));

        suspended = true;
        try
        {
            Name = values.Name ?? "";
            ArgumentsText = string.Join('\n', arguments);
            PublishPort = ports.Length > 0;
            WorkingDirectory = values.WorkingDirectory ?? "";
            Restart = values.Restart;
            if (ports.Length > 0)
            {
                HostPort = RunPortInput.FromText(ports[0].HostPort);
                ContainerPort = RunPortInput.FromText(ports[0].ContainerPort);
            }
            else
                HostPort = ContainerPort = null;

            Replace(MorePorts, ports.Skip(1), _ => new RunPortRow(strings), (row, port) => row.Fill(port));
            Replace(EnvironmentValues, variables, _ => new RunEnvironmentRow(strings), (row, variable) => row.Fill(variable));
            Replace(Mounts, mounts, mount => new RunMountRow(strings, mount.Kind), (row, mount) => row.Fill(mount));
            Renumber();
        }
        finally
        {
            suspended = false;
        }

        nameEdited = Name.Length > 0;
        hostPortEdited = ports.Length > 0 && ports[0].HostPort.Length > 0;
        containerPortEdited = ports.Length > 0 && ports[0].ContainerPort.Length > 0;
        workingDirectoryEdited = WorkingDirectory.Length > 0;
        IsMorePortsExpanded |= MorePorts.Count > 0;
        IsEnvironmentExpanded |= EnvironmentValues.Count > 0;
        IsMountsExpanded |= Mounts.Count > 0;
        IsAdvancedExpanded |= WorkingDirectory.Length > 0 || Restart != OrdinaryRestartPolicy.No;
        folders?.Clear();
        ReadPorts();
        NotifyRowsChanged();
        Revalidate();
        return new(true);
    }

    private RunMountRow AddMount(OrdinaryRunMountKind kind)
    {
        var row = new RunMountRow(strings, kind);
        Add(Mounts, row);
        return row;
    }

    private void Add<T>(ObservableCollection<T> rows, T row) where T : ObservableObject
    {
        row.PropertyChanged += OnRowChanged;
        rows.Add(row);
        Renumber();
        NotifyRowsChanged();
        Revalidate();
    }

    private void Remove<T>(ObservableCollection<T> rows, T row) where T : ObservableObject
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!rows.Remove(row))
            return;

        row.PropertyChanged -= OnRowChanged;
        Renumber();
        NotifyRowsChanged();
        Revalidate();
    }

    // Rows are built again for a preset. The old ones stop reporting, and the new ones are numbered from 1.
    private void Replace<TRow, TValue>(
        ObservableCollection<TRow> rows, IEnumerable<TValue> values, Func<TValue, TRow> create, Action<TRow, TValue> fill)
        where TRow : ObservableObject
    {
        foreach (var row in rows)
            row.PropertyChanged -= OnRowChanged;
        rows.Clear();
        foreach (var value in values)
        {
            var row = create(value);
            fill(row, value);
            row.PropertyChanged += OnRowChanged;
            rows.Add(row);
        }
    }

    private void Renumber()
    {
        for (var index = 0; index < MorePorts.Count; index++)
            MorePorts[index].Number = index + 1;
        for (var index = 0; index < EnvironmentValues.Count; index++)
            EnvironmentValues[index].Number = index + 1;
        for (var index = 0; index < Mounts.Count; index++)
            Mounts[index].Number = index + 1;
    }

    private void NotifyRowsChanged()
    {
        OnPropertyChanged(nameof(MorePortsHeader));
        OnPropertyChanged(nameof(EnvironmentHeader));
        OnPropertyChanged(nameof(MountsHeader));
        OnPropertyChanged(nameof(CanAddPort));
        OnPropertyChanged(nameof(CanAddEnvironment));
        OnPropertyChanged(nameof(CanAddFolder));
        OnPropertyChanged(nameof(CanAddVolume));
        OnPropertyChanged(nameof(PortsNote));
    }

    private IReadOnlyList<string>? VolumeNames() => services.CurrentVolumeNames?.Invoke();

    // A volume row chooses from the current list. The name it already holds stays in the choices, so it is shown and not lost.
    private void UpdateVolumeChoices()
    {
        var names = VolumeNames() ?? [];
        foreach (var row in Mounts.Where(row => row.IsVolume))
        {
            string[] choices = [.. names.Concat(row.Source.Length > 0 && !names.Contains(row.Source) ? [row.Source] : []).Order(StringComparer.Ordinal)];
            if (!row.VolumeChoices.SequenceEqual(choices))
                row.VolumeChoices = choices;
        }

        OnPropertyChanged(nameof(CanAddVolume));
        OnPropertyChanged(nameof(VolumesUnavailableReason));
    }

    private string Header(string titleKey, int count) => count == 0
        ? strings.GetString(titleKey)
        : string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerRunGroupHeaderCount"), strings.GetString(titleKey), count);

    private static string Text(int? port) => port?.ToString(CultureInfo.InvariantCulture) ?? "";
}
