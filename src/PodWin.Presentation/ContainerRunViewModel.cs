using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.Catalog;

namespace PodWin.Presentation;

public sealed partial class ContainerRunViewModel : ObservableObject
{
    /// <summary>The ports below the first one. The first port has its own fields at the top of the form.</summary>
    public const int MaximumMorePorts = OrdinaryContainerRunPlan.MaximumPorts - 1;

    private static readonly HashSet<string> rowInputs = new(StringComparer.Ordinal)
    {
        nameof(RunPortRow.HostPort), nameof(RunPortRow.ContainerPort),
        nameof(RunEnvironmentRow.Name), nameof(RunEnvironmentRow.Value), nameof(RunEnvironmentRow.IsHidden),
        nameof(RunEnvironmentRow.LicenseAccepted),
        nameof(RunMountRow.Source), nameof(RunMountRow.ContainerPath), nameof(RunMountRow.ReadOnly)
    };

    private readonly IUiStrings strings;
    private readonly RuntimeCapabilityContext capabilities;
    private readonly RunFormServices services;
    private readonly CachedFolderChecker? folders;
    private HostPortSnapshot inUsePorts = HostPortSnapshot.Unknown;
    private OrdinaryContainerRunValidation validation = null!;
    private bool nameEdited;
    private bool hostPortEdited;
    private bool containerPortEdited;
    private bool workingDirectoryEdited;
    private bool suspended;
    private readonly bool[] groupHadMessage = new bool[4];

    public ContainerRunViewModel(
        IUiStrings strings,
        ImageSummary image,
        RuntimeSession target,
        RuntimeCapabilityContext capabilities,
        bool isAvailable = true,
        string unavailableReason = "",
        RunFormServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(capabilities);

        this.strings = strings;
        this.capabilities = capabilities;
        this.services = services ?? RunFormServices.None;
        folders = this.services.Folders is { } checker ? new(checker) : null;
        Image = image;
        Target = target;
        IsAvailable = isAvailable;
        UnavailableReason = unavailableReason;
        ReadPorts();
        Revalidate();
    }

    public ImageSummary Image { get; }
    public RuntimeSession Target { get; }
    public string ImageReference => $"{Image.Repository}:{Image.Tag}";
    public string FullImageId => Image.Id;
    public bool IsAvailable { get; }
    public bool Available => IsAvailable;
    public string UnavailableReason { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArgumentsNote))]
    public partial string ArgumentsText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArgumentsNote))]
    private partial bool StartsShell { get; set; }

    /// <summary>What happens without arguments, for an image that is known to start a shell. PodWin never fills them in.</summary>
    public string ArgumentsNote => StartsShell && ArgumentsText.Length == 0
        ? strings.GetString("ContainerRunArgumentsShellNote")
        : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAddPort), nameof(MorePortsNote), nameof(PortsNote))]
    public partial bool PublishPort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HostPortValue), nameof(HostPortNote))]
    public partial int? HostPort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContainerPortValue))]
    public partial int? ContainerPort { get; set; }

    // A NumberBox gives and takes a double, and an empty box is NaN.
    public double HostPortValue
    {
        get => HostPort ?? double.NaN;
        set => HostPort = RunPortInput.FromNumberBox(value);
    }

    public double ContainerPortValue
    {
        get => ContainerPort ?? double.NaN;
        set => ContainerPort = RunPortInput.FromNumberBox(value);
    }

    public OrdinaryContainerRunValidation Validation => validation;
    public OrdinaryContainerRunPlan? Plan => validation.Plan;
    public IReadOnlyList<RunConfigurationError> Errors => validation.Errors;

    // A field that is still untouched has no message of its own; ReviewHint already says that it is needed.
    [ObservableProperty]
    public partial RunFormMessages Messages { get; private set; } = new();

    /// <summary>Why Review is disabled. Empty when it is enabled.</summary>
    [ObservableProperty]
    public partial string ReviewHint { get; private set; } = "";

    /// <summary>
    /// Everything the form says right now about why it can't be reviewed: the Review hint, then the message beside each
    /// field. A person who can't see the form needs to hear each of them once.
    /// </summary>
    public IReadOnlyList<string> CurrentMessages =>
        [.. ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries), .. Messages.ToLines()];

    public bool IsInReviewHint(string message) =>
        ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries).Contains(message);

    public bool IsRunEnabled => IsAvailable && Plan is not null;
    public OrdinaryContainerRunPlan? ConfirmedPlan { get; private set; }
    public bool IsReviewConfirmed => ConfirmedPlan is not null;
    public ConsentContent? ReviewContent => Plan is { } plan
        ? ContainerRunConsentText.Review(strings, plan, IsStarterLaunch)
        : null;

    partial void OnNameChanged(string value)
    {
        if (suspended)
            return;
        nameEdited = true;
        Revalidate();
    }

    partial void OnArgumentsTextChanged(string value)
    {
        if (!suspended)
            Revalidate();
    }

    partial void OnPublishPortChanged(bool value)
    {
        if (suspended)
            return;
        hostPortEdited = containerPortEdited = false;
        Revalidate();
    }

    partial void OnHostPortChanged(int? value)
    {
        if (suspended)
            return;
        hostPortEdited = true;
        ReadPorts();
        Revalidate();
    }

    partial void OnContainerPortChanged(int? value)
    {
        if (suspended)
            return;
        containerPortEdited = true;
        Revalidate();
    }

    /// <summary>
    /// Looks the image up in the starters that PodWin ships, before the form opens. It is only for a note, so a catalog that can't
    /// be read leaves the note out and never keeps the form from opening.
    /// </summary>
    public async Task LoadStarterFactsAsync(CancellationToken cancellationToken)
    {
        if (services.LoadStarters is not { } load)
            return;
        try
        {
            StartsShell = await load(cancellationToken) is { } catalog && ShellStarters.Contains(catalog, ImageReference);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            StartsShell = false;
        }
    }

    /// <summary>Reads again what changes between two clicks: the ports in use and the state of each folder.</summary>
    public void RefreshHostFacts()
    {
        folders?.Clear();
        ReadPorts();
        Revalidate();
    }

    public bool ConfirmReview()
    {
        if (!IsRunEnabled)
            return false;

        ConfirmedPlan = Plan;
        OnPropertyChanged(nameof(IsReviewConfirmed));
        OnPropertyChanged(nameof(ConfirmedPlan));
        return true;
    }

    public void CancelForm() => Cancel();

    public void CancelReview() => Cancel();

    public void Cancel()
    {
        ConfirmedPlan = null;
        OnPropertyChanged(nameof(IsReviewConfirmed));
        OnPropertyChanged(nameof(ConfirmedPlan));
    }

    public async Task<OrdinaryContainerRunResult?> ExecuteConfirmedAsync(
        Func<RuntimeSession, CancellationToken, Task<Inventory>> readInventory,
        Func<OrdinaryContainerRunPlan, CancellationToken, Task<OrdinaryContainerRunResult>> run,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(readInventory);
        ArgumentNullException.ThrowIfNull(run);
        var plan = ConfirmedPlan;
        if (plan is null)
            return null;

        var inventory = await readInventory(plan.Target, cancellationToken).ConfigureAwait(false);
        var current = inventory.Images.Any(image =>
            string.Equals(image.Id, plan.ImageId, StringComparison.Ordinal) &&
            string.Equals(
                $"{image.Repository}:{image.Tag}",
                plan.ImageReference,
                StringComparison.Ordinal));
        if (!current)
            return new(
                OrdinaryContainerRunOutcome.ImageChanged,
                OrdinaryContainerRunFailure.ImageChanged,
                null,
                null,
                null);

        return await run(plan, cancellationToken).ConfigureAwait(false);
    }

    public static ImmutableArray<string> ParseArguments(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
            return [];

        var arguments = ImmutableArray.CreateBuilder<string>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                arguments.Add(text[start..index]);
                index++;
                start = index + 1;
                continue;
            }

            // WinUI multiline TextBox values can use bare CR.
            if (text[index] is '\r' or '\n')
            {
                arguments.Add(text[start..index]);
                start = index + 1;
            }
        }

        if (start < text.Length)
            arguments.Add(text[start..]);
        return arguments.ToImmutable();
    }

    private void ReadPorts() => inUsePorts = services.Ports?.Read() ?? HostPortSnapshot.Unknown;

    private OrdinaryRunHostFacts Host() => new()
    {
        Ports = inUsePorts,
        Volumes = new(services.CurrentVolumeNames?.Invoke()),
        Folders = folders,
        ContainerNames = services.CurrentContainerNames?.Invoke() ?? []
    };

    private ContainerRunConfiguration BuildConfiguration() => new()
    {
        Image = ImageReference,
        Name = Name,
        Command = ParseArguments(ArgumentsText),
        Ports = PublishPort
            ? [Mapping(HostPort, ContainerPort), .. MorePorts.Select(row => Mapping(row.HostPort, row.ContainerPort))]
            : [],
        WorkingDirectory = WorkingDirectory.Length == 0 ? null : WorkingDirectory,
        Environment = [.. EnvironmentValues.Select(row => new ContainerEnvironmentVariable
        {
            Name = row.Name,
            Value = row.Value,
            Hidden = row.IsHidden,
            Required = row.Required,
            License = row.License?.Name,
            LicenseAccepted = row.LicenseAccepted
        })],
        Mounts = [.. UsedMounts().Select(row => new ContainerMount
        {
            Kind = row.IsFolder ? ContainerMountKind.Bind : ContainerMountKind.NamedVolume,
            Source = row.Source,
            Target = row.ContainerPath,
            ReadOnly = row.ReadOnly
        })],
        RestartPolicy = Restart == OrdinaryRestartPolicy.No ? null : OrdinaryRestartPolicyNames.ToName(Restart)
    };

    // An optional folder that nothing has filled in is only a suggestion. It is not part of the Run, so it can't keep Review off.
    private RunMountRow[] UsedMounts() => [.. Mounts.Where(row => !row.IsUnused)];

    private static ContainerPortMapping Mapping(int? hostPort, int? containerPort) => new()
    {
        HostAddress = "127.0.0.1",
        HostPort = hostPort,
        ContainerPort = containerPort ?? 0,
        Protocol = ContainerPortProtocol.Tcp
    };

    private void Revalidate()
    {
        validation = OrdinaryContainerRunPolicy.Validate(BuildConfiguration(), Image, Target, capabilities, Host());
        ConfirmedPlan = null;
        OnPropertyChanged(nameof(Validation));
        OnPropertyChanged(nameof(Plan));
        OnPropertyChanged(nameof(Errors));
        var rowOfMount = Enumerable.Range(0, Mounts.Count).Where(index => !Mounts[index].IsUnused).ToArray();
        var messages = RunFieldErrorText.ByField(strings, validation.Errors
            .Select(RunFieldPath.PortToForm)
            .Select(error => RunFieldPath.MountToForm(error, rowOfMount)));
        ReviewHint = IsAvailable ? messages.First : UnavailableReason;
        Messages = Gate(messages);
        ShowRowMessages();
        OpenGroupsWithNewMessages();
        UpdateVolumeChoices();
        OnPropertyChanged(nameof(PortsNote));
        OnPropertyChanged(nameof(IsRunEnabled));
        OnPropertyChanged(nameof(ReviewContent));
        OnPropertyChanged(nameof(ConfirmedPlan));
        OnPropertyChanged(nameof(IsReviewConfirmed));
    }

    // An untouched field has no message of its own. The Review hint already says what is missing.
    private RunFormMessages Gate(RunFormMessages messages) => messages with
    {
        Name = nameEdited ? messages.Name : "",
        HostPort = hostPortEdited ? messages.HostPort : "",
        ContainerPort = containerPortEdited ? messages.ContainerPort : "",
        WorkingDirectory = workingDirectoryEdited ? messages.WorkingDirectory : "",
        Rows = [.. messages.Rows.Where(IsTouched)]
    };

    private bool IsTouched(RunRowMessage message)
    {
        switch (message.Group)
        {
            case RunFormGroups.MorePorts when message.Index < MorePorts.Count:
                var port = MorePorts[message.Index];
                return message.Part == RunRowParts.ContainerPort ? port.ContainerPortEdited : port.HostPortEdited;
            case RunFormGroups.Environment when message.Index < EnvironmentValues.Count:
                var variable = EnvironmentValues[message.Index];
                return message.Part switch
                {
                    RunRowParts.Value => variable.ValueEdited,
                    RunRowParts.License => variable.LicenseEdited,
                    _ => variable.NameEdited
                };
            case RunFormGroups.Mounts when message.Index < Mounts.Count:
                var mount = Mounts[message.Index];
                return message.Part == RunRowParts.Target ? mount.TargetEdited : mount.SourceEdited;
            default:
                return false;
        }
    }

    private void ShowRowMessages()
    {
        foreach (var (row, index) in MorePorts.Select((row, index) => (row, index)))
        {
            row.HostPortMessage = Messages.RowText(RunFormGroups.MorePorts, index, RunRowParts.HostPort);
            row.ContainerPortMessage = Messages.RowText(RunFormGroups.MorePorts, index, RunRowParts.ContainerPort);
        }

        foreach (var (row, index) in EnvironmentValues.Select((row, index) => (row, index)))
        {
            row.NameMessage = Messages.RowText(RunFormGroups.Environment, index, RunRowParts.Name);
            row.ValueMessage = Messages.RowText(RunFormGroups.Environment, index, RunRowParts.Value);
            row.LicenseMessage = Messages.RowText(RunFormGroups.Environment, index, RunRowParts.License);
        }

        foreach (var (row, index) in Mounts.Select((row, index) => (row, index)))
        {
            row.SourceMessage = Messages.RowText(RunFormGroups.Mounts, index, RunRowParts.Source);
            row.TargetMessage = Messages.RowText(RunFormGroups.Mounts, index, RunRowParts.Target);
        }
    }

    // A group opens by itself when a message appears in it, and then stays as the person leaves it.
    private void OpenGroupsWithNewMessages()
    {
        var has = new[]
        {
            Messages.Rows.Any(row => row.Group == RunFormGroups.MorePorts),
            Messages.Rows.Any(row => row.Group == RunFormGroups.Environment),
            Messages.Rows.Any(row => row.Group == RunFormGroups.Mounts),
            Messages.WorkingDirectory.Length > 0 || Messages.Restart.Length > 0
        };
        if (has[0] && !groupHadMessage[0])
            IsMorePortsExpanded = true;
        if (has[1] && !groupHadMessage[1])
            IsEnvironmentExpanded = true;
        if (has[2] && !groupHadMessage[2])
            IsMountsExpanded = true;
        if (has[3] && !groupHadMessage[3])
            IsAdvancedExpanded = true;
        has.CopyTo(groupHadMessage, 0);
    }

    // Folder checks read the disk, so a result is kept until the form asks again.
    private sealed class CachedFolderChecker(IRunFolderChecker inner) : IRunFolderChecker
    {
        private readonly Dictionary<string, RunFolderCheck> results = new(StringComparer.Ordinal);

        public RunFolderCheck Check(string path)
        {
            if (!results.TryGetValue(path, out var check))
                results[path] = check = inner.Check(path);
            return check;
        }

        public void Clear() => results.Clear();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (suspended || e.PropertyName is null || !rowInputs.Contains(e.PropertyName))
            return;

        if (sender is RunPortRow && e.PropertyName == nameof(RunPortRow.HostPort))
            ReadPorts();
        Revalidate();
    }
}
