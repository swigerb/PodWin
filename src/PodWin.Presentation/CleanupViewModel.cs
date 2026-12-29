using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.Cleanup;

namespace PodWin.Presentation;

public enum CleanupStep
{
    /// <summary>The lists are read. Nothing is shown as clean before they are.</summary>
    Reading,
    Choose,
    Review,
    Removing,
    Results
}

/// <summary>One unused item in the list. It is never selected before the person selects it.</summary>
public sealed partial class CleanupRow(CleanupItem item, string name, string detail, string size, string reason, string automationId)
    : ObservableObject
{
    public CleanupItem Item { get; } = item;
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public string SizeText { get; } = size;

    /// <summary>Why the item can't be selected, or empty.</summary>
    public string Reason { get; } = reason;
    public bool HasReason => Reason.Length > 0;
    public bool CanSelect => Item.CanRemove;
    public string AutomationId { get; } = automationId;
    public string AccessibleName =>
        string.Join(", ", new[] { Name, Detail, SizeText, Reason }.Where(text => text.Length > 0));

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (value && !CanSelect)
            IsSelected = false;
    }
}

/// <summary>One of the three lists: its items, that it has none, or why it can't be shown.</summary>
/// <param name="EmptyText">Set only when the list was read and has nothing unused.</param>
/// <param name="ErrorText">Set when the list couldn't be read, or doesn't say what is used.</param>
public sealed record CleanupSection(
    CleanupKind Kind, string Title, string Note, IReadOnlyList<CleanupRow> Rows, string EmptyText, string ErrorText, string SelectAllName)
{
    public bool HasRows => Rows.Count > 0;
    public bool IsEmpty => EmptyText.Length > 0;
    public bool HasError => ErrorText.Length > 0;
    public bool WarnsAboutData => HasRows && Kind == CleanupKind.Volume;
    public bool ShowsNote => HasRows && Note.Length > 0;

    /// <summary>Volumes hold data, so they are selected one by one.</summary>
    public bool CanSelectAll => Kind != CleanupKind.Volume && Rows.Count(row => row.CanSelect) > 1;
    public string TitleAutomationId => "CleanupTitle_" + Kind;
    public string NoteAutomationId => "CleanupNote_" + Kind;
    public string EmptyAutomationId => "CleanupEmpty_" + Kind;
    public string ErrorAutomationId => "CleanupError_" + Kind;
    public string SelectAllAutomationId => "CleanupSelectAll_" + Kind;
}

/// <summary>The exact items of one kind that the review names.</summary>
public sealed record CleanupReviewGroup(string Title, IReadOnlyList<string> Lines, string AutomationId);

/// <summary>What happened to one item.</summary>
public sealed record CleanupResultRow(string Name, string StateText, CleanupOutcome Outcome, int Index)
{
    public bool IsRemoved => Outcome is CleanupOutcome.Removed;
    public bool NeedsAttention => Outcome is CleanupOutcome.Failed or CleanupOutcome.Unknown or CleanupOutcome.NotChecked;
    public bool IsSkipped => !IsRemoved && !NeedsAttention;
    public string NameAutomationId => "CleanupResultName_" + Index.ToString(CultureInfo.InvariantCulture);
    public string StateAutomationId => "CleanupResultState_" + Index.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Clean up: it lists what nothing uses, removes only what the person selected and reviewed, and says what happened to each item.
/// </summary>
public sealed partial class CleanupViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly ICleanupPort port;
    private readonly CleanupService service;
    private readonly RuntimeSession session;
    private readonly Func<CancellationToken, Task<IReadOnlySet<string>>> managedContainers;
    private readonly Func<Exception, string> describe;
    private readonly StepGuard guard;
    private CancellationTokenSource? stop;
    private CleanupItem[] reviewed = [];
    private bool wasStopped;

    /// <param name="managedContainers">Reads the containers that agent sandboxes own now. They are never offered or removed. If it fails, no container is.</param>
    /// <param name="describe">The plain text for a read that failed. It never has output of WSLc in it.</param>
    /// <param name="stepGuard">Keeps the first button off for the double-click time of the person after each change of step.</param>
    public CleanupViewModel(
        IUiStrings strings, ICleanupPort port, RuntimeSession session, Func<CancellationToken, Task<IReadOnlySet<string>>> managedContainers,
        Func<Exception, string> describe, StepGuard? stepGuard = null)
    {
        this.strings = strings;
        this.port = port;
        this.session = session;
        this.managedContainers = managedContainers;
        this.describe = describe;
        guard = stepGuard ?? StepGuard.Standard();
        service = new(port);
        Status = strings.GetString("CleanupReading");
        IntroText = Format("CleanupIntro", session.Name);
        ReviewText = Format("CleanupReviewText", session.Name);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(IsReading))]
    [NotifyPropertyChangedFor(nameof(IsRemoving))]
    [NotifyPropertyChangedFor(nameof(IsChoose))]
    [NotifyPropertyChangedFor(nameof(IsReview))]
    [NotifyPropertyChangedFor(nameof(IsResults))]
    [NotifyPropertyChangedFor(nameof(CanPrimary))]
    public partial CleanupStep Step { get; private set; }

    /// <summary>What happens now, or the numbers of the result. It is read out when it changes.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<CleanupSection> Sections { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPrimary))]
    public partial int SelectedCount { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<CleanupReviewGroup> ReviewGroups { get; private set; } = [];

    /// <summary>Whether the review has a volume, so that it says that data is lost.</summary>
    [ObservableProperty]
    public partial bool ReviewHasVolumes { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<CleanupResultRow> Results { get; private set; } = [];

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial double ProgressMaximum { get; private set; } = 1;

    public string IntroText { get; }
    public string ReviewText { get; }
    public bool IsReading => Step == CleanupStep.Reading;
    public bool IsChoose => Step == CleanupStep.Choose;
    public bool IsReview => Step == CleanupStep.Review;
    public bool IsRemoving => Step == CleanupStep.Removing;
    public bool IsResults => Step == CleanupStep.Results;
    public bool IsBusy => IsReading || IsRemoving;

    /// <summary>
    /// Whether the first button is on: Review…, and Remove in the same place after it. It stays off for a moment after the step
    /// changed, so the second click of a double click on Review… can't remove anything.
    /// </summary>
    public bool CanPrimary => !guard.IsHolding && SelectedCount > 0 && (IsChoose || IsReview);

    /// <summary>How long the first button still stays off after the change of step.</summary>
    public TimeSpan PrimaryHoldRemaining => guard.Remaining;

    /// <summary>The hold ran out, so the first button is asked again.</summary>
    public void PrimaryHoldEnded() => OnPropertyChanged(nameof(CanPrimary));

    /// <summary>The dialog tells it when a pointer presses the first button, and asks it before a click acts.</summary>
    public StepGuard Guard => guard;

    partial void OnStepChanged(CleanupStep value) => guard.Start();

    /// <summary>A removal may have run, so the lists of the pages are out of date.</summary>
    public bool MayHaveChanged { get; private set; }

    /// <summary>The words of the button that removes, with the number of items.</summary>
    public string RemoveText => reviewed.Length == 1 ? strings.GetString("CleanupRemoveOne") : Format("CleanupRemove", reviewed.Length);

    /// <summary>
    /// Reads the lists. One that can't be read says so, and the others are still shown. Containers and images come from one read.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (!IsReading || Sections.Count > 0)
            return;
        Inventory? inventory = null;
        Exception? failure = null;
        try
        {
            inventory = await port.ReadInventoryAsync(cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            failure = error;
        }
        IReadOnlySet<string>? managed = null;
        var containerFailure = failure;
        try
        {
            if (failure is null)
                managed = await managedContainers(cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            containerFailure = error;
        }
        VolumeInventory? volumes = null;
        Exception? volumeFailure = null;
        try
        {
            volumes = await port.ReadVolumesAsync(cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            volumeFailure = error;
        }
        cancellationToken.ThrowIfCancellationRequested();
        Sections =
        [
            Section(CleanupKind.Container, containerFailure, () => CleanupCandidates.Containers(inventory!, managed!)),
            Section(CleanupKind.Image, failure, () => CleanupCandidates.Images(inventory!)),
            Section(CleanupKind.Volume, volumeFailure, () => CleanupCandidates.Volumes(volumes!))
        ];
        foreach (var row in Sections.SelectMany(section => section.Rows))
            row.PropertyChanged += (_, _) => UpdateSelection();
        UpdateSelection();
        Step = CleanupStep.Choose;
    }

    public void SelectAll(CleanupSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        if (!IsChoose || !section.CanSelectAll)
            return;
        foreach (var row in section.Rows.Where(row => row.CanSelect))
            row.IsSelected = true;
    }

    /// <summary>Names every selected item. What this shows is exactly what <see cref="RemoveAsync"/> removes.</summary>
    public void Review()
    {
        if (!IsChoose || SelectedCount == 0)
            return;
        var selected = Sections
            .Select(section => (Section: section, Rows: section.Rows.Where(row => row.IsSelected).ToArray()))
            .Where(entry => entry.Rows.Length > 0).ToArray();
        reviewed = [.. selected.SelectMany(entry => entry.Rows).Select(row => row.Item)];
        ReviewGroups = [.. selected.Select(entry => new CleanupReviewGroup(
            entry.Section.Title, [.. entry.Rows.Select(ReviewLine)], "CleanupReview_" + entry.Section.Kind))];
        ReviewHasVolumes = selected.Any(entry => entry.Section.Kind == CleanupKind.Volume);
        Status = "";
        Step = CleanupStep.Review;
    }

    /// <summary>Goes back to the lists. The selection stays.</summary>
    public void Back()
    {
        if (!IsReview)
            return;
        reviewed = [];
        UpdateSelection();
        Step = CleanupStep.Choose;
    }

    /// <summary>Removes the reviewed items. It runs once.</summary>
    public async Task RemoveAsync(CancellationToken cancellationToken)
    {
        if (!IsReview || reviewed.Length == 0)
            return;
        using var request = new CancellationTokenSource();
        stop = request;
        ProgressMaximum = reviewed.Length;
        Progress = 0;
        MayHaveChanged = true;
        Status = Format("CleanupRemoving", 1, reviewed.Length);
        Step = CleanupStep.Removing;
        try
        {
            var results = await service.RemoveAsync(
                reviewed, async (id, token) => (await managedContainers(token)).Contains(id), index =>
                {
                    Progress = index;
                    if (!request.IsCancellationRequested)
                        Status = Format("CleanupRemoving", index + 1, reviewed.Length);
                }, request.Token, cancellationToken);
            Results = [.. results.Select((result, index) =>
                new CleanupResultRow(NameOf(result.Item), strings.GetString(OutcomeKey(result.Outcome)), result.Outcome, index))];
            var removed = Results.Count(row => row.IsRemoved);
            var unknown = Results.Count(row => row.Outcome == CleanupOutcome.Unknown);
            Status = Format("CleanupSummary", removed, Results.Count - removed - unknown, unknown);
            Step = CleanupStep.Results;
        }
        finally
        {
            stop = null;
        }
    }

    /// <summary>
    /// Stop becomes Close in the same place once the results are there, so the second click of a double click on Stop doesn't close
    /// the dialog before anyone has read them.
    /// </summary>
    public bool HoldsClose => IsResults && wasStopped && guard.IsHolding;

    /// <summary>Ends the cleanup after the item that is removed now. The items after it aren't touched.</summary>
    public void Stop()
    {
        if (stop is not { IsCancellationRequested: false } request)
            return;
        wasStopped = true;
        Status = strings.GetString("CleanupStopping");
        request.Cancel();
    }

    private void UpdateSelection()
    {
        SelectedCount = Sections.Sum(section => section.Rows.Count(row => row.IsSelected));
        Status = Sections.Any(section => section.HasRows) ? Format("CleanupSelected", SelectedCount) : "";
    }

    private CleanupSection Section(CleanupKind kind, Exception? failure, Func<IReadOnlyList<CleanupItem>> read)
    {
        IReadOnlyList<CleanupItem> items = [];
        var error = "";
        try
        {
            if (failure is null)
                items = read();
        }
        catch (Exception unclear) when (unclear is CleanupUsageUnknownException or FormatException)
        {
            failure = unclear;
        }
        if (failure is CleanupUsageUnknownException)
            error = strings.GetString("CleanupListUsageUnknown");
        else if (failure is not null)
            error = strings.GetString("CleanupListFailed") + " " +
                (PolicyRefusal.Message(strings, failure) ?? describe(failure));
        var (title, note, empty) = kind switch
        {
            CleanupKind.Container => ("CleanupContainers", "CleanupContainersNote", "CleanupContainersNone"),
            CleanupKind.Image => ("CleanupImages", "CleanupImagesNote", "CleanupImagesNone"),
            _ => ("CleanupVolumes", "", "CleanupVolumesNone")
        };
        return new(kind, strings.GetString(title), note.Length == 0 ? "" : strings.GetString(note),
            [.. items.Select((item, index) => new CleanupRow(item, NameOf(item), DetailOf(item), SizeOf(item),
                item.CanRemove ? "" : strings.GetString("CleanupSeveralNames"),
                FormattableString.Invariant($"CleanupItem_{kind}_{index}")))],
            failure is null && items.Count == 0 ? strings.GetString(empty) : "", error,
            Format("CleanupSelectAllName", strings.GetString(title)));
    }

    private string NameOf(CleanupItem item) => item.Kind switch
    {
        CleanupKind.Volume => item.Name,
        _ when item.Name.Length == 0 => Format("CleanupNoName", ShortId(item.Id)),
        _ => $"{item.Name} ({ShortId(item.Id)})"
    };

    private string DetailOf(CleanupItem item) => item.Source.Length == 0 ? "" : item.Kind switch
    {
        CleanupKind.Container => Format("CleanupDetailImage", item.Source),
        CleanupKind.Volume => Format("CleanupDetailDriver", item.Source),
        _ => ""
    };

    private string SizeOf(CleanupItem item) =>
        item.Size is { } size ? Format("CleanupSize", size) : strings.GetString("CleanupSizeUnknown");

    private static string ReviewLine(CleanupRow row) => $"{row.Name}, {row.SizeText}";

    private static string ShortId(string id)
    {
        var hex = id.StartsWith("sha256:", StringComparison.Ordinal) ? id["sha256:".Length..] : id;
        return hex.Length > 12 ? hex[..12] : hex;
    }

    private static string OutcomeKey(CleanupOutcome outcome) => outcome switch
    {
        CleanupOutcome.Removed => "CleanupOutcomeRemoved",
        CleanupOutcome.InUse => "CleanupOutcomeInUse",
        CleanupOutcome.AlreadyGone => "CleanupOutcomeAlreadyGone",
        CleanupOutcome.Changed => "CleanupOutcomeChanged",
        CleanupOutcome.NotChecked => "CleanupOutcomeNotChecked",
        CleanupOutcome.Failed => "CleanupOutcomeFailed",
        CleanupOutcome.NotAttempted => "CleanupOutcomeNotAttempted",
        _ => "CleanupOutcomeUnknown"
    };

    private string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), arguments);
}
