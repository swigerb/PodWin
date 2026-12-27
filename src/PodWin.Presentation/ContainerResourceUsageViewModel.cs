using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum ContainerResourceUsageState
{
    NotRead,
    Reading,
    Ready,
    Empty,
    Canceled,
    Failed,
    Stale
}

public sealed record ContainerResourceUsageRow(
    string Id, string Name, string Cpu, string Memory, string AccessibleName)
{
    public string ShortId { get; } = ContainersViewModel.ShortId(Id);
}

public sealed record ContainerResourceUsageContext(
    RuntimeSession? ConnectedTarget, RuntimeSession? OwnerTarget, SessionState OwnerState, bool IsQualified,
    string? UnavailableReason = null);

public sealed partial class ContainerResourceUsageViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly Func<RuntimeSession, CancellationToken, Task<IReadOnlyList<ContainerStatsSample>>> read;
    private readonly TimeProvider timeProvider;
    private ContainerResourceUsageContext context = new(null, null, SessionState.Unknown, false);
    private int contextVersion;
    // WSLc refused the read because the organization turned off containers, and the status says so.
    private bool failureRefused;

    public ContainerResourceUsageViewModel(
        IUiStrings strings,
        Func<RuntimeSession, CancellationToken, Task<IReadOnlyList<ContainerStatsSample>>> read,
        TimeProvider? timeProvider = null)
    {
        this.strings = strings;
        this.read = read;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ContainerResourceUsageState State { get; private set; }
    public bool IsBusy { get; private set; }
    public bool IsStale { get; private set; }
    public bool HasRows => Rows.Length > 0;
    public bool HasCapture => CaptureTime is not null;
    public ImmutableArray<ContainerResourceUsageRow> Rows { get; private set; } = [];
    public DateTimeOffset? CaptureTime { get; private set; }
    public string CaptureText => CaptureTime is { } value
        ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageCaptured"),
            TimeZoneInfo.ConvertTime(value, timeProvider.LocalTimeZone))
        : "";
    public string Status => liveStatusShown ? liveStatus : strings.GetString(State switch
    {
        ContainerResourceUsageState.Reading => "ResourceUsageReading",
        ContainerResourceUsageState.Ready => "ResourceUsageRead",
        ContainerResourceUsageState.Empty => "ResourceUsageEmpty",
        ContainerResourceUsageState.Canceled => "ResourceUsageCanceled",
        ContainerResourceUsageState.Failed when failureRefused =>
            WslcSdkFailureText.MessageKey(WslcSdkFailure.ContainersBlockedByPolicy)!,
        ContainerResourceUsageState.Failed => "ResourceUsageFailed",
        ContainerResourceUsageState.Stale => HasRows || CaptureTime is not null
            ? "ResourceUsageStale"
            : "ResourceUsageStaleWithoutValues",
        _ => "ResourceUsageNotRead"
    });
    public bool CanRead =>
        !IsBusy && !IsLive && TargetIsEligible;
    public string UnavailableReason => CanRead
        ? ""
        : IsLive
            ? strings.GetString("ResourceUsageLiveRefreshOff")
            : context.UnavailableReason ?? strings.GetString("ResourceUsageUnavailable");

    public void UpdateContext(ContainerResourceUsageContext value)
    {
        var changed = value != context;
        context = value;
        if (changed)
        {
            contextVersion++;
            // A session that no longer runs has nothing to say, so a reading in flight is canceled and not waited for,
            // also when its run ended earlier with the dialog. If it still runs, the person only connected somewhere
            // else, and the reading ends by itself.
            StopLive(LiveStopReason.SessionChanged,
                value.OwnerState != SessionState.Running ? ReadingCancellation.Now : ReadingCancellation.Never);
            if (State is ContainerResourceUsageState.Ready or ContainerResourceUsageState.Empty or
                ContainerResourceUsageState.Failed or ContainerResourceUsageState.Canceled)
                MarkStale();
        }
        NotifyCanReadChanged();
    }

    public ConsentContent Consent(RuntimeSession target) => new(
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageConsentTitle"),
            target.Name, target.Id),
        [
            new(strings.GetString("ResourceUsageConsentSessionLabel"), target.Name),
            new(strings.GetString("ResourceUsageConsentIdLabel"), target.Id.ToString(CultureInfo.InvariantCulture))
        ],
        strings.GetString("ResourceUsageConsentExplanation"),
        strings.GetString("ResourceUsageConsentConfirm"),
        strings.GetString("ResourceUsageCancel"));

    public async Task<bool> ReadWithConsentAsync(
        Func<ConsentContent, CancellationToken, Task<bool>> confirm, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = context.ConnectedTarget;
        if (!CanRead || target is null)
            return false;
        EndLiveStatus();
        if (!await confirm(Consent(target), cancellationToken))
        {
            if (HasRows || CaptureTime is not null)
                MarkStale(ContainerResourceUsageState.Canceled);
            else
                SetState(ContainerResourceUsageState.Canceled);
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!MatchesTarget(target))
        {
            MarkStale();
            return false;
        }

        var version = contextVersion;
        IsBusy = true;
        NotifyCanReadChanged();
        SetState(ContainerResourceUsageState.Reading, stale: HasRows || CaptureTime is not null);
        try
        {
            var samples = await read(target, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (version != contextVersion || !MatchesTarget(target))
            {
                MarkStale();
                return true;
            }

            var rows = samples.Select(SnapshotRow).ToImmutableArray();
            Rows = rows;
            CaptureTime = timeProvider.GetUtcNow();
            IsStale = false;
            SetState(rows.Length == 0 ? ContainerResourceUsageState.Empty : ContainerResourceUsageState.Ready);
            return true;
        }
        catch (OperationCanceledException)
        {
            MarkStale(ContainerResourceUsageState.Canceled);
            throw;
        }
        catch (Exception exception)
        {
            MarkStale(ContainerResourceUsageState.Failed, PolicyRefusal.Is(exception));
            return true;
        }
        finally
        {
            IsBusy = false;
            NotifyCanReadChanged();
        }
    }

    private ContainerResourceUsageRow SnapshotRow(ContainerStatsSample sample)
    {
        var cpu = CpuMetric(sample.CPUPerc);
        var memory = MemoryMetric(sample.MemUsage);
        return new(sample.ID, sample.Name, cpu, memory, string.Format(CultureInfo.CurrentCulture,
            strings.GetString("ResourceUsageRowName"), sample.Name, sample.ID, cpu, memory));
    }

    /// <summary>
    /// WSLc writes a number with a point. The person reads it as the format of the region writes it, with the digits that
    /// WSLc reported, like the memory beside it and the chart below it.
    /// </summary>
    public string CpuMetric(string? value)
    {
        var text = value?.Trim();
        return text is not null && CpuPattern().IsMatch(text) && TryParseNonnegative(text[..^1], out var cpu)
            ? cpu.ToString(CultureInfo.CurrentCulture) + "%"
            : strings.GetString("ResourceUsageNotReported");
    }

    public string MemoryMetric(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return strings.GetString("ResourceUsageNotReported");
        if (!MemoryPattern().IsMatch(text))
            return strings.GetString("ResourceUsageNotReported");

        var sides = text.Split('/', 2, StringSplitOptions.TrimEntries);
        var formatted = new string[sides.Length];
        for (var index = 0; index < sides.Length; index++)
        {
            if (!BinarySizeFormatter.TryParse(sides[index], out var bytes))
                return text;
            formatted[index] = BinarySizeFormatter.FormatBinary(bytes, CultureInfo.CurrentCulture);
        }
        return string.Join(" / ", formatted);
    }

    /// <summary>The copy is what the table shows, numbers in the format of the region included. It is not a format for programs.</summary>
    public string SnapshotText() => string.Join(
        Environment.NewLine,
        Rows.Select(row => string.Join("\t", row.Name, row.ShortId, row.Cpu, row.Memory)));

    public bool CopySnapshot(IClipboardTextWriter clipboard) =>
        ClipboardCopy.TryCopy(clipboard, SnapshotText, ClipboardWriteOptions.Private);

    private bool MatchesTarget(RuntimeSession target) =>
        TargetIsEligible && context.ConnectedTarget == target;

    private bool TargetIsEligible =>
        context.ConnectedTarget is not null &&
        context.ConnectedTarget == context.OwnerTarget &&
        context.OwnerState == SessionState.Running && context.IsQualified;

    private void MarkStale(ContainerResourceUsageState state = ContainerResourceUsageState.Stale, bool refused = false) =>
        SetState(state, stale: state == ContainerResourceUsageState.Stale || HasRows || CaptureTime is not null, refused: refused);

    private void SetState(ContainerResourceUsageState state, bool stale = false, bool refused = false)
    {
        State = state;
        IsStale = stale;
        failureRefused = refused;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsStale));
        OnPropertyChanged(nameof(IsSnapshotStale));
        OnPropertyChanged(nameof(IsLiveValuesOld));
        OnPropertyChanged(nameof(HasUsageDetails));
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(CaptureTime));
        OnPropertyChanged(nameof(HasCapture));
        OnPropertyChanged(nameof(CaptureText));
    }

    private void NotifyCanReadChanged()
    {
        OnPropertyChanged(nameof(CanRead));
        OnPropertyChanged(nameof(CanToggleLive));
        OnPropertyChanged(nameof(LiveTarget));
        OnPropertyChanged(nameof(UnavailableReason));
        OnPropertyChanged(nameof(IsBusy));
    }

    private static bool TryParseNonnegative(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value) && value >= 0;

    [GeneratedRegex(@"^\d+(?:\.\d+)?%$", RegexOptions.CultureInvariant)]
    private static partial Regex CpuPattern();

    [GeneratedRegex(
        @"^\d+(?:\.\d+)?(?:\s)?(?:B|kB|KB|MB|GB|TB|KiB|MiB|GiB|TiB|PiB)(?:\s*/\s*\d+(?:\.\d+)?(?:\s)?(?:B|kB|KB|MB|GB|TB|KiB|MiB|GiB|TiB|PiB))?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex MemoryPattern();
}
