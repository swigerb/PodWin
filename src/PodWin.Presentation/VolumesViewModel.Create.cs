using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class VolumesViewModel
{
    // What WSLc said about a volume whose creation the list hasn't settled yet, either because the list couldn't be read
    // or because it didn't show the volume. The next list that PodWin reads says what it found.
    private (string Name, ResourceCreateStatus Status)? unconfirmedCreate;

    // The read that settles that create selects its row and brings it into view, unless the person has taken the list over
    // since the result appeared: a filter, a sort or a selection that they changed is theirs, and the settling read clears
    // and takes none of it. The result settles either way.
    private bool revealUnconfirmedCreate;

    /// <summary>The free space of the drive that holds the session's storage, or null when it isn't known.</summary>
    public Func<long?> FreeBytes { get; set; } = static () => null;

    /// <summary>The new row was selected after a successful create. The page brings it into view.</summary>
    /// <remarks>
    /// It is also raised for the read that settles a create whose list read failed or didn't show the volume yet, because
    /// that is the first time that the list can show the row.
    /// </remarks>
    public event EventHandler<VolumeListItem>? CreatedRowSelected;

    /// <summary>
    /// A form needs the list that PodWin read, because the name is checked against it first. The button is off while
    /// PodWin reads or runs something, while the list isn't current, and in every session but the one that PodWin created.
    /// </summary>
    public bool CanCreate => IsOwnedSession && CanUseRows && mutationInventory is not null && mutationCapabilities is not null &&
        ResourceCreationCapability.Evaluate(mutationCapabilities).IsAvailable;

    /// <summary>Why <see cref="CanCreate"/> is off, when a person can change that. Empty while PodWin is only busy.</summary>
    public string CreateUnavailableReason
    {
        get
        {
            if (CanCreate || !IsSessionConnected)
                return "";
            if (!IsOwnedSession)
                return strings.GetString("VolumesCreateUnavailableOwner");
            if (mutationInventory is null || mutationCapabilities is null || !IsListCurrent)
                return strings.GetString("VolumesCreateUnavailableList");
            var capability = ResourceCreationCapability.Evaluate(mutationCapabilities);
            return capability.IsAvailable
                ? ""
                : strings.GetString(capability.ClientTooOld
                    ? "VolumesCreateUnavailableVersion"
                    : "VolumesCreateUnavailableCapability");
        }
    }

    /// <summary>
    /// The reason the button is off for as long as this client, device and session stay as they are. A tooltip alone is
    /// out of reach of the keyboard, so the page says it as text. A list that only needs a read has its own text.
    /// Reading the list never turns Create on in a session that PodWin didn't create, so that reason shows at once.
    /// </summary>
    public string CreateNotice => IsSessionConnected && !IsOwnedSession
        ? strings.GetString("VolumesCreateUnavailableOwner")
        : IsListCurrent && mutationCapabilities is not null &&
            !ResourceCreationCapability.Evaluate(mutationCapabilities).IsAvailable
            ? CreateUnavailableReason
            : "";

    public bool IsCreateNoticeVisible => CreateNotice.Length > 0;

    /// <summary>The Create volume form, or null when a volume can't be created from the current list.</summary>
    public VolumeCreateViewModel? CreateForm()
    {
        if (!CanCreate || mutationInventory is null || mutationCapabilities is null)
            return null;
        try
        {
            return new(strings, mutationInventory, mutationCapabilities, FreeBytes());
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reviews, creates and then reads the list once. It runs while PodWin is busy, so it never asks whether the
    /// toolbar is enabled; the button was checked before the form opened. Cancel in the review changes nothing and
    /// leaves no result. The result says what the list showed afterwards, and never claims more than that.
    /// </summary>
    public async Task<bool> CreateAsync(
        VolumeCreateRequest request,
        Func<ConsentContent, CancellationToken, Task<bool>> confirm,
        Func<VolumeCreatePlan, VolumeCreateConsent, CancellationToken, Task<ResourceCreateExecutionResult>> execute,
        Func<CancellationToken, Task<VolumeInventory>> read,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(capabilities);
        DeleteStatus = "";
        Outcome.Dismiss();
        unconfirmedCreate = null;

        VolumeCreatePlan? plan = null;
        if (IsSessionConnected && !IsOwnedSession)
        {
            // The button is off in such a session, so this call didn't come from it. Nothing is planned or run.
            Outcome.Show(NotCreatedOutsideOwner(), connectedSession);
            return false;
        }

        if (IsSessionConnected && connectedSession is not null && IsListCurrent && mutationInventory is not null)
        {
            try
            {
                plan = VolumeMutationPlanner.PlanCreate(mutationInventory, request, capabilities);
            }
            catch (ArgumentException)
            {
            }
        }

        if (plan is not { IsExecutable: true })
        {
            Outcome.Show(NotCreated(request.Name, plan), connectedSession);
            return false;
        }

        if (!await confirm(VolumeConsentText.Create(strings, plan, FreeBytes()), cancellationToken))
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        if (connectedSession != plan.Session || !IsOwnedSession)
        {
            Outcome.Show(connectedSession == plan.Session ? NotCreatedOutsideOwner() : NotCreated(request.Name, null),
                connectedSession);
            return false;
        }

        ResourceCreateExecutionResult result;
        try
        {
            result = await execute(plan, new(plan.Session, plan.Request), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CommandNotStartedException stopped)
        {
            // A check ended it before the command, so nothing was changed and there is no list to read again.
            Outcome.Show(new OperationReport(OperationResult.NotStarted, strings.GetString("VolumesCreateFailed"),
                CommandNotStartedText.For(strings, stopped.Reason)), connectedSession);
            return false;
        }
        catch
        {
            result = new(ResourceCreateStatus.Unknown, false, "");
        }

        var refresh = InventoryRefresh.Succeeded;
        VolumeInventory? listed = null;
        try
        {
            listed = await ReadMutationInventoryAsync(read, capabilities, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            refresh = InventoryRefresh.Failed;
        }

        var created = result.Status == ResourceCreateStatus.Succeeded && listed is not null &&
            Lists(listed, request.Name);
        var notListed = result.Status == ResourceCreateStatus.Succeeded && listed is not null && !created;
        // A result that the list hasn't settled keeps its name, so a later read can say what it found.
        unconfirmedCreate = result.Status is ResourceCreateStatus.Succeeded or ResourceCreateStatus.Unknown &&
            (listed is null || notListed)
            ? (request.Name, result.Status)
            : null;
        revealUnconfirmedCreate = unconfirmedCreate is { Status: ResourceCreateStatus.Succeeded };
        // "The list doesn't show it yet" has its own way forward: read the list again.
        Outcome.Show(CreateReport(result.Status, request.Name, listed), plan.Session,
            notListed ? InventoryRefresh.NotRun : refresh);

        if (created)
            SelectCreated(request.Name);
        return created;
    }

    private static bool Lists(VolumeInventory list, string name) =>
        list.Items.Any(item => string.Equals(item.Volume.Name, name, StringComparison.Ordinal));

    // What PodWin can say about a create: what WSLc answered, and what the list showed afterwards. A list that couldn't
    // be read (null) shows nothing.
    private OperationReport CreateReport(ResourceCreateStatus status, string name, VolumeInventory? listed)
    {
        var isListed = listed is null ? (bool?)null : Lists(listed, name);
        return status switch
        {
            ResourceCreateStatus.Succeeded when isListed == false =>
                new(OperationResult.NeedsAttention, Format("VolumesCreateNotListedTitle", name)),
            ResourceCreateStatus.Succeeded => new(OperationResult.Succeeded, Format("VolumesCreateSucceeded", name)),
            ResourceCreateStatus.AlreadyExists => new(OperationResult.Failed, strings.GetString("VolumesCreateFailed"),
                Format("VolumesCreateExistsDetail", name), NothingChanged: true),
            ResourceCreateStatus.Unknown when isListed is { } found => new(OperationResult.Unknown,
                strings.GetString("OutcomeUnknownTitle"),
                Format(found ? "VolumesCreateUnknownFound" : "VolumesCreateUnknownMissing", name)),
            ResourceCreateStatus.Unknown => OperationReport.Unknown(strings, name),
            ResourceCreateStatus.NotAttempted => new(OperationResult.NotStarted,
                strings.GetString("VolumesCreateFailed"), strings.GetString("OutcomeNothingChanged")),
            _ => OperationReport.Failed(strings, "VolumesCreateFailed", name)
        };
    }

    // A later read of the same session settles a result that the first read couldn't.
    private OperationReport? ObservedCreate(VolumeInventory snapshot) =>
        unconfirmedCreate is { } pending && snapshot.Session == connectedSession
            ? CreateReport(pending.Status, pending.Name, snapshot)
            : null;

    // The volume that a read settled, when the list shows it and the person has not taken the list over since the result
    // appeared. It is called only for the read that settled the result, so the row is selected and brought into view once. A
    // create that WSLc left unknown is not called created, and selects no row.
    private string? SettledCreate(VolumeInventory snapshot) =>
        revealUnconfirmedCreate && unconfirmedCreate is { Status: ResourceCreateStatus.Succeeded } pending &&
        snapshot.Session == connectedSession && Lists(snapshot, pending.Name)
            ? pending.Name
            : null;

    // The new row must be on screen. A filter that hides it is cleared, because a created volume that can't be seen
    // looks like a failure.
    private void SelectCreated(string name)
    {
        if (!Items.Any(row => string.Equals(row.Name, name, StringComparison.Ordinal)))
            SearchText = "";
        if (Items.FirstOrDefault(row => string.Equals(row.Name, name, StringComparison.Ordinal)) is not { } created)
            return;
        SelectedVolume = created;
        CreatedRowSelected?.Invoke(this, created);
    }

    // PodWin creates a volume only in the session that it created, and no command ran in any other.
    private OperationReport NotCreatedOutsideOwner() => new(OperationResult.NotStarted,
        strings.GetString("VolumesCreateFailed"),
        strings.GetString("VolumesCreateUnavailableOwner") + " " + strings.GetString("OutcomeNothingChanged"));

    private OperationReport NotCreated(string name, VolumeCreatePlan? plan)
    {
        string detail;
        if (plan is null)
            detail = strings.GetString("VolumesCreateNotStartedDetail");
        else if (!plan.Capability.IsAvailable)
            detail = strings.GetString(plan.Capability.ClientTooOld
                ? "VolumesCreateUnavailableVersion"
                : "VolumesCreateUnavailableCapability");
        else if (plan.Errors.Any(error => error.Code == ResourceCreateErrorCode.NameExists))
            detail = Format("VolumesCreateExistsDetail", name);
        else if (plan.Errors.Any(error => error.Code == ResourceCreateErrorCode.NameExistsDifferingCase))
            detail = strings.GetString("VolumesCreateExistsCaseDetail");
        else
            detail = strings.GetString("OutcomeNothingChanged");
        return new(OperationResult.NotStarted, strings.GetString("VolumesCreateFailed"), detail);
    }

    private void NotifyCreateChanged()
    {
        OnPropertyChanged(nameof(CanCreate));
        OnPropertyChanged(nameof(CreateUnavailableReason));
        OnPropertyChanged(nameof(CreateNotice));
        OnPropertyChanged(nameof(IsCreateNoticeVisible));
    }
}
