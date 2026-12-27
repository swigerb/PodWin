using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class ContainerDetailsViewModel(
    IUiStrings strings,
    Func<CancellationToken, Task<string>> readInspect,
    Action<ContainerInspect>? inspected = null,
    ContainerSummary? row = null) : ObservableObject
{
    private ContainerInspectRedactor? redactor;
    private ContainerInspect? inspect;
    private int loadGeneration;

    // The pinned dialog header shows the row the user opened; a successful inspect read replaces the
    // snapshot state with the live state. Nothing is invented: unknown values read as "not reported".
    [ObservableProperty]
    public partial string HeaderName { get; private set; } = DisplayName(row?.Name, strings);

    [ObservableProperty]
    public partial string HeaderState { get; private set; } = ContainerStateText.Display(row?.State, strings);

    [ObservableProperty]
    public partial ContainerStateTone HeaderStateTone { get; private set; } =
        ContainersViewModel.StateTone(row?.State);

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReveal))]
    [NotifyPropertyChangedFor(nameof(CanCopyEnvironmentVariable))]
    public partial bool HasInspect { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReveal))]
    [NotifyPropertyChangedFor(nameof(IsSensitiveNoticeVisible))]
    [NotifyPropertyChangedFor(nameof(RevealLabel))]
    [NotifyPropertyChangedFor(nameof(RevealAccessibleName))]
    public partial bool EnvironmentValuesRevealed { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = strings.GetString("ContainerDetailsLoading");

    [ObservableProperty]
    public partial string Json { get; private set; } = "";

    [ObservableProperty]
    public partial string Overview { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<PropertyRow> RuntimeImageRows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<PropertyRow> NetworkingMountRows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCopyEnvironmentVariable))]
    public partial string? SelectedEnvironmentVariable { get; set; } = "";

    [ObservableProperty]
    public partial string ActionStatus { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverviewActionStatus))]
    public partial string OverviewActionStatus { get; private set; } = "";

    public bool HasOverviewActionStatus => OverviewActionStatus.Length > 0;

    [ObservableProperty]
    public partial IReadOnlyList<string> EnvironmentVariables { get; private set; } = [];

    public bool CanReveal => HasInspect && !EnvironmentValuesRevealed;
    public bool CanCopyEnvironmentVariable =>
        HasInspect && !string.IsNullOrEmpty(SelectedEnvironmentVariable);
    public bool IsSensitiveNoticeVisible => !EnvironmentValuesRevealed;
    public string RevealLabel => strings.GetString(EnvironmentValuesRevealed
        ? "SensitiveValuesRevealedLabel"
        : "ContainerDetailsRevealText");
    public string RevealAccessibleName => strings.GetString(EnvironmentValuesRevealed
        ? "ContainerDetailsValuesRevealedAccessibleName"
        : "ContainerDetailsRevealAccessibleName");

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        Discard();
        var currentLoad = loadGeneration;
        IsLoading = true;
        Status = strings.GetString("ContainerDetailsLoading");
        try
        {
            var rawJson = await readInspect(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (currentLoad != loadGeneration)
            {
                return;
            }

            var nextRedactor = new ContainerInspectRedactor(
                rawJson,
                strings.GetString("SensitiveValueRedacted"));
            var parsedInspect = WslcJson.ParseContainerInspect(rawJson);
            redactor = nextRedactor;
            inspect = parsedInspect;
            Json = nextRedactor.Json;
            Overview = CreateOverview(parsedInspect);
            (RuntimeImageRows, NetworkingMountRows) = CreateOverviewRows(parsedInspect);
            HasInspect = true;
            RenderEnvironmentVariables();
            if (!string.IsNullOrWhiteSpace(parsedInspect.State.Status))
            {
                HeaderState = ContainerStateText.Display(parsedInspect.State.Status, strings);
                HeaderStateTone = ContainersViewModel.StateTone(parsedInspect.State.Status);
            }
            if (row is null && !string.IsNullOrWhiteSpace(parsedInspect.Name))
                HeaderName = DisplayName(parsedInspect.Name, strings);
            Status = strings.GetString("ContainerDetailsReady");
            // The reporter keeps display strings only; it never retains the inspect payload. A faulty reporter
            // must never turn a successful inspect into a failed one, so its exceptions are swallowed.
            try
            {
                inspected?.Invoke(parsedInspect);
            }
            catch (Exception)
            {
                // Intentionally ignored: the inspector summary is best-effort.
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (currentLoad != loadGeneration)
            {
                return;
            }

            Discard();
            // WSLc refuses every call once the organization turned off containers, and the reason is plain.
            Status = PolicyRefusal.Message(strings, exception) ?? strings.GetString("ContainerDetailsFailed");
        }
        finally
        {
            if (currentLoad == loadGeneration)
            {
                IsLoading = false;
            }
        }
    }

    public void RevealEnvironmentValues()
    {
        if (!CanReveal)
            return;
        redactor = RequireRedactor().RevealEnvironmentValues();
        Json = redactor.Json;
        EnvironmentValuesRevealed = true;
        RenderEnvironmentVariables();
        Status = strings.GetString("ContainerDetailsRevealed");
    }

    public string CopyJson() => RequireRedactor().CopyJson();

    public string CopyEnvironmentVariable() =>
        RequireRedactor().CopyEnvironmentVariable(SelectedEnvironmentVariable);

    public string CopyAllEnvironmentVariables() => RequireRedactor().CopyAllEnvironmentVariables();

    public static string CopyOverviewValue(PropertyRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return string.Equals(row.Key, "Id", StringComparison.Ordinal)
            ? row.ValueTooltip ?? row.Value
            : row.Value;
    }

    public void LoadPublishedPortLinks(PublishedPortLinksViewModel portLinks)
    {
        ArgumentNullException.ThrowIfNull(portLinks);
        if (inspect is { } currentInspect)
            portLinks.Load(currentInspect);
    }

    // Every press is confirmed, so the same result is new again after it is cleared.
    public void SetActionStatus(string message)
    {
        OverviewActionStatus = "";
        ActionStatus = "";
        ActionStatus = message;
    }

    public void ReportOverviewCopy(PropertyRow row, bool copied)
    {
        ArgumentNullException.ThrowIfNull(row);
        ActionStatus = "";
        OverviewActionStatus = strings.GetString(!copied
            ? "ContainerDetailsClipboardUnavailable"
            : row.Key switch
            {
                "Id" => "ContainerDetailsCopiedId",
                "Image" => "ContainerDetailsCopiedImage",
                _ => "ContainerDetailsCopiedValue"
            });
    }

    public void ClearActionStatus()
    {
        ActionStatus = "";
        OverviewActionStatus = "";
    }

    public void Discard()
    {
        loadGeneration++;
        redactor = null;
        inspect = null;
        IsLoading = false;
        HasInspect = false;
        EnvironmentValuesRevealed = false;
        Json = "";
        Overview = "";
        RuntimeImageRows = [];
        NetworkingMountRows = [];
        EnvironmentVariables = [];
        SelectedEnvironmentVariable = "";
        ActionStatus = "";
        OverviewActionStatus = "";
    }

    private static string DisplayName(string? value, IUiStrings strings)
    {
        if (string.IsNullOrWhiteSpace(value))
            return strings.GetString("ContainerDetailsNotReported");

        var display = value.StartsWith('/') ? value[1..] : value;
        return string.IsNullOrWhiteSpace(display)
            ? strings.GetString("ContainerDetailsNotReported")
            : display;
    }

    private ContainerInspectRedactor RequireRedactor() =>
        redactor ?? throw new InvalidOperationException("Container inspect is not available.");

    private (IReadOnlyList<PropertyRow> RuntimeImage, IReadOnlyList<PropertyRow> NetworkingMounts)
        CreateOverviewRows(ContainerInspect inspect)
    {
        var missing = strings.GetString("ContainerDetailsNotReported");
        var ports = string.Join(", ", inspect.Ports.Keys);
        var mounts = string.Join(", ", inspect.Mounts.Select(mount => mount.Destination));
        var networks = string.Join(", ", inspect.NetworkSettings.Networks.Keys);
        var runtimeImage = new List<PropertyRow>
        {
            new("Name", strings.GetString("ContainerDetailsPropertyName"), DisplayName(inspect.Name, strings)),
            new("Id", strings.GetString("ContainerDetailsPropertyId"),
                Display(ContainersViewModel.ShortId(inspect.Id), missing), true,
                strings.GetString("ContainerDetailsCopyContainerId"))
            {
                ValueTooltip = string.IsNullOrWhiteSpace(inspect.Id) ? null : inspect.Id
            },
            new("Image", strings.GetString("ContainerDetailsPropertyImage"),
                Display(inspect.Config.Image, missing), CopyName: strings.GetString("ContainerDetailsCopyImage")),
            new("Created", strings.GetString("ContainerDetailsPropertyCreated"),
                InspectTimestampText.Format(inspect.Created, strings))
            {
                ValueTooltip = InspectTimestampText.Tooltip(inspect.Created)
            },
            new("State", strings.GetString("ContainerDetailsPropertyState"),
                ContainerStateText.Display(inspect.State.Status, strings)),
            new("User", strings.GetString("ContainerDetailsPropertyUser"),
                Display(inspect.Config.User, missing)),
            new("WorkingDirectory", strings.GetString("ContainerDetailsPropertyWorkingDirectory"),
                Display(inspect.Config.WorkingDir, missing)),
        };
        if (ContainerExitCodeText.Display(inspect.State, strings) is { } exitCode)
            runtimeImage.Insert(5, new("ExitCode", strings.GetString("ContainerDetailsPropertyExitCode"), exitCode));
        runtimeImage.InsertRange(5, HealthRows(inspect, missing));
        var networkingMounts = new PropertyRow[]
        {
            new("NetworkMode", strings.GetString("ContainerDetailsPropertyNetworkMode"),
                Display(inspect.HostConfig.NetworkMode, missing)),
            new("Ports", strings.GetString("ContainerDetailsPropertyPorts"), Display(ports, missing)),
            new("MountDestinations", strings.GetString("ContainerDetailsPropertyMountDestinations"),
                Display(mounts, missing)),
            new("Networks", strings.GetString("ContainerDetailsPropertyNetworks"), Display(networks, missing)),
        };
        return (runtimeImage, networkingMounts);
    }

    // The health word, and the failures in a row and the time of the last check when the runtime reported a result.
    // The output of a health command is never read, so it can't appear here.
    private IEnumerable<PropertyRow> HealthRows(ContainerInspect inspect, string missing)
    {
        var report = ContainerHealth.FromInspect(inspect);
        yield return new("Health", strings.GetString("ContainerDetailsPropertyHealth"),
            ContainerHealthText.Word(report.State, strings))
        {
            Glyph = ContainerHealthText.Glyph(report.State),
            GlyphTone = ContainerHealthText.Tone(report.State)
        };
        if (report.State == ContainerHealthState.NoHealthCheck || inspect.State.Health is null)
            yield break;
        yield return new("HealthFailures", strings.GetString("ContainerDetailsPropertyHealthFailures"),
            report.FailingStreak is { } failures ? failures.ToString(CultureInfo.CurrentCulture) : missing);
        yield return new("HealthLastCheck", strings.GetString("ContainerDetailsPropertyHealthLastCheck"),
            report.LastCheck is { } checkedAt
                ? checkedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
                : missing)
        {
            ValueTooltip = report.LastCheck?.ToString("O", CultureInfo.InvariantCulture)
        };
    }

    private void RenderEnvironmentVariables()
    {
        var selectedEntry = SelectedEnvironmentVariable;
        var selectedName = selectedEntry?.Split('=', 2)[0];
        EnvironmentVariables = RequireRedactor().EnvironmentEntries;
        if (selectedEntry is null)
        {
            SelectedEnvironmentVariable = null;
            return;
        }
        SelectedEnvironmentVariable = EnvironmentVariables.FirstOrDefault(entry =>
            string.Equals(entry.Split('=', 2)[0], selectedName, StringComparison.Ordinal))
            ?? (EnvironmentVariables.Count > 0 ? EnvironmentVariables[0] : "");
    }

    private static string Display(string? value, string missing) =>
        string.IsNullOrWhiteSpace(value) ? missing : value;

    private string CreateOverview(ContainerInspect inspect)
    {
        var ports = string.Join(", ", inspect.Ports.Keys);
        var mounts = string.Join(", ", inspect.Mounts.Select(mount => mount.Destination));
        var networks = string.Join(", ", inspect.NetworkSettings.Networks.Keys);
        var exitCode = ContainerExitCodeText.Display(inspect.State, strings);
        var format = strings.GetString("ContainerDetailsOverviewFormat");
        // The line of the exit code goes with the row: a container that has not exited has neither.
        if (exitCode is null)
            format = string.Join('\n', format.Split('\n').Where(line => !line.Contains("{5}", StringComparison.Ordinal)));
        return string.Format(CultureInfo.CurrentCulture, format,
            DisplayName(inspect.Name, strings),
            Display(inspect.Id, strings.GetString("ContainerDetailsNotReported")),
            Display(inspect.Config.Image, strings.GetString("ContainerDetailsNotReported")),
            InspectTimestampText.Format(inspect.Created, strings),
            ContainerStateText.Display(inspect.State.Status, strings),
            exitCode,
            Display(inspect.Config.User, strings.GetString("ContainerDetailsNotReported")),
            Display(inspect.Config.WorkingDir, strings.GetString("ContainerDetailsNotReported")),
            Display(inspect.HostConfig.NetworkMode, strings.GetString("ContainerDetailsNotReported")),
            Display(ports, strings.GetString("ContainerDetailsNotReported")),
            Display(mounts, strings.GetString("ContainerDetailsNotReported")),
            Display(networks, strings.GetString("ContainerDetailsNotReported")));
    }
}
