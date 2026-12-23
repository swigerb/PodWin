using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class VolumesViewModel
{
    /// <summary>The free space of the disk that holds the session's storage, or null when it isn't known.</summary>
    public Func<long?> FreeBytes { get; set; } = static () => null;

    /// <summary>The new row was selected after a successful create. The page brings it into view.</summary>
    public event EventHandler<VolumeListItem>? CreatedRowSelected;

    /// <summary>
    /// A form needs the list that PodWin read, because the name is checked against it first. The button is off while
    /// PodWin reads or runs something, and while the list isn't current.
    /// </summary>
    public bool CanCreate => CanUseRows && mutationInventory is not null && mutationCapabilities is not null &&
        ResourceCreationCapability.Evaluate(mutationCapabilities).IsAvailable;

    /// <summary>Why <see cref="CanCreate"/> is off, when a person can change that. Empty while PodWin is only busy.</summary>
    public string CreateUnavailableReason
    {
        get
        {
            if (CanCreate || !IsSessionConnected)
                return "";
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
    /// leaves no result.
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

        VolumeCreatePlan? plan = null;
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
        if (connectedSession != plan.Session)
        {
            Outcome.Show(NotCreated(request.Name, null), connectedSession);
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
        catch
        {
            result = new(ResourceCreateStatus.Unknown, false, "");
        }

        var refresh = InventoryRefresh.Succeeded;
        try
        {
            await ReadMutationInventoryAsync(read, capabilities, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            refresh = InventoryRefresh.Failed;
        }

        Outcome.Show(result.Status switch
        {
            ResourceCreateStatus.Succeeded => new(OperationResult.Succeeded, Format("VolumesCreateSucceeded", request.Name)),
            ResourceCreateStatus.AlreadyExists => new(OperationResult.Failed, strings.GetString("VolumesCreateFailed"),
                Format("VolumesCreateExistsDetail", request.Name), NothingChanged: true),
            ResourceCreateStatus.Unknown => OperationReport.Unknown(strings, request.Name),
            ResourceCreateStatus.NotAttempted => new(OperationResult.NotStarted,
                strings.GetString("VolumesCreateFailed"), strings.GetString("OutcomeNothingChanged")),
            _ => OperationReport.Failed(strings, "VolumesCreateFailed", request.Name)
        }, plan.Session, refresh);

        var created = result.Status == ResourceCreateStatus.Succeeded && refresh == InventoryRefresh.Succeeded;
        if (created)
            SelectCreated(request.Name);
        return created;
    }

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
}
