using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class ContainersViewModel
{
    private bool ownedSessionRunning;
    private bool copyOutcomeWatched;
    private bool showingCopyOutcome;
    private (string Title, string Message) copyOutcomeShown;
    private ContainerCopyProgressViewModel? copyProgress;

    /// <summary>The progress and Cancel of the copy that runs. The page shows them only while <see cref="ContainerCopyProgressViewModel.IsRunning"/>.</summary>
    public ContainerCopyProgressViewModel CopyProgress => copyProgress ??= new(strings);

    /// <summary>The folder of the last completed copy out, so that the result can offer Open folder. Null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpenFolderVisible))]
    public partial string? CopiedFolderToOpen { get; private set; }

    public bool IsOpenFolderVisible => CopiedFolderToOpen is not null;

    public static string RowCopyFromAutomationId(string? id) => RowAutomationId("ContainerCopyFromAction", id);
    public static string RowCopyToAutomationId(string? id) => RowAutomationId("ContainerCopyToAction", id);

    public static bool IsRowCopyAction(string? automationId) =>
        automationId?.StartsWith("ContainerCopyFromAction_", StringComparison.Ordinal) == true ||
        automationId?.StartsWith("ContainerCopyToAction_", StringComparison.Ordinal) == true;

    /// <summary>
    /// Copying files needs the running session that PodWin created, not another session that it only reads.
    /// The shell says whether that is the connected one.
    /// </summary>
    public void SetCopyContext(bool ownedSessionRunning)
    {
        if (this.ownedSessionRunning == ownedSessionRunning)
            return;
        this.ownedSessionRunning = ownedSessionRunning;
        OnPropertyChanged(nameof(CanUseRows));
    }

    public bool CanCopy(ContainerSummary row) => CanUseIdentity(row) && CopyUnavailableReason(row).Length == 0;

    /// <summary>
    /// Whether the operation of a copy may go on for this container. The operation holds the gate of the page, so the page is busy
    /// while it asks, and <see cref="CanUseIdentity"/> says no for every row then. The list says whether the row is still current,
    /// as <see cref="MutateAsync"/> and <see cref="OpenShellAsync"/> ask it. The menu, which opens only on a page that is idle,
    /// asks <see cref="CopyUnavailableReason(ContainerSummary)"/>.
    /// </summary>
    public bool CanCopyDuringOperation(ContainerSummary row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return CopyUnavailableReason(row, IdentityIsCurrent(row)).Length == 0;
    }

    /// <summary>Why files can't be copied to or from this container now, or empty.</summary>
    public string CopyUnavailableReason(ContainerSummary row) => CopyUnavailableReason(row, CanUseIdentity(row));

    private string CopyUnavailableReason(ContainerSummary row, bool currentIdentity)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!currentIdentity || !IsFullRuntimeId(row.Id))
            return strings.GetString("ContainersActionUnavailableIdentity");
        if (managedContainerIds.Contains(row.Id))
            return strings.GetString("ContainersActionUnavailableCopyManaged");
        if (mutationCapabilities is null || inventorySession is null || mutationSession != inventorySession)
            return strings.GetString("ContainersActionUnavailableDisconnected");
        if (!ownedSessionRunning)
            return strings.GetString("ContainersActionUnavailableCopyOwner");
        var capability = RuntimeCapabilities.Evaluate(mutationCapabilities, RuntimeOperation.ContainerCopy);
        if (!capability.IsAvailable)
            return string.Format(System.Globalization.CultureInfo.CurrentCulture,
                strings.GetString("ContainersActionUnavailableCopyCapability"), string.Join(" ", capability.UnavailableReasons));
        return ContainerCopyFlow.IsBlockedWhileStopped(row, mutationCapabilities)
            ? strings.GetString("ContainersActionUnavailableCopyStopped")
            : "";
    }

    /// <summary>The result of a copy goes into the page's one banner. A declined review says nothing and changes nothing.</summary>
    public void ShowCopyOutcome(ContainerCopyOutcome outcome, RuntimeSession? session)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.Report is not { } report)
            return;
        if (!copyOutcomeWatched)
        {
            Outcome.PropertyChanged += Outcome_PropertyChangedForCopy;
            copyOutcomeWatched = true;
        }

        showingCopyOutcome = true;
        try
        {
            CopiedFolderToOpen = outcome.FolderToOpen;
            Outcome.Show(report, session);
            copyOutcomeShown = (Outcome.Title, Outcome.Message);
        }
        finally
        {
            showingCopyOutcome = false;
        }
    }

    // Open folder belongs to the result of the copy. Another result, or closing the banner, takes it away. The same
    // result shown again, for example after a refresh, keeps it.
    private void Outcome_PropertyChangedForCopy(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!showingCopyOutcome && e.PropertyName == nameof(OutcomeBannerViewModel.Current) &&
            copyOutcomeShown != (Outcome.Title, Outcome.Message))
            CopiedFolderToOpen = null;
    }
}
