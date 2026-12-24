using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class NetworksViewModel
{
    // What WSLc said about a network whose creation the list hasn't settled yet, either because the list couldn't be
    // read or because it didn't show the network. The next list that PodWin reads says what it found.
    private (string Name, ResourceCreateStatus Status)? unconfirmedCreate;

    // The read that settles that create brings its row into view, unless the person has taken the list over since the result
    // appeared: a filter or a sort that they changed is theirs, and the settling read clears none of it. The result settles
    // either way.
    private bool revealUnconfirmedCreate;

    /// <summary>
    /// Another operation of the window is running. Every action of this page waits for it, because the window runs one
    /// operation at a time. The flows themselves run inside that operation, so they never ask for this.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRead))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    public partial bool IsOperationRunning { get; set; }

    partial void OnIsOperationRunningChanged(bool value)
    {
        operationGate.IsClear = !value;
        NotifyCreateChanged();
    }
    partial void OnStateChanged(NetworkInventoryState value) => NotifyCreateChanged();
    partial void OnIsBusyChanged(bool value) => NotifyCreateChanged();

    /// <summary>The new row is in the list after a successful create. The page brings it into view.</summary>
    /// <remarks>
    /// It is also raised for the read that settles a create whose list read failed or didn't show the network yet, because
    /// that is the first time that the list can show the row.
    /// </remarks>
    public event EventHandler<NetworkListItem>? CreatedRowShown;

    /// <summary>A menu item or a button may start a delete only while nothing else of the window is running.</summary>
    public bool CanStartDelete(NetworkListItem row) => !IsOperationRunning && CanDelete(row);

    // The list is the one that was read from the owned session that is connected now, so a name or a container can be
    // checked against it. This is stricter than IsListCurrent, which only says that the page shows a list that was read.
    private bool IsListUsableForChanges => State == NetworkInventoryState.Ready && mutationInventory is not null &&
        mutationCapabilities is not null && connectedSession is not null &&
        connectedSession == mutationInventory.Session && reader?.Target == mutationInventory.Session;

    /// <summary>
    /// A form needs the list that PodWin read, because the name is checked against it first. The button is off while
    /// PodWin reads or runs something, and while the list isn't current.
    /// </summary>
    public bool CanCreate => !IsBusy && !IsOperationRunning && IsListUsableForChanges && mutationCapabilities is not null &&
        ResourceCreationCapability.Evaluate(mutationCapabilities).IsAvailable;

    /// <summary>Why <see cref="CanCreate"/> is off, when a person can change that. Empty while PodWin is only busy.</summary>
    public string CreateUnavailableReason
    {
        get
        {
            if (CanCreate)
                return "";
            if (State == NetworkInventoryState.ExternalSession)
                return strings.GetString("NetworksCreateUnavailableOwner");
            if (reader?.Target is null)
                return "";
            // A read can't make the list current while the window isn't connected to the session that PodWin created.
            if (!IsConnectedToOwner)
                return State is NetworkInventoryState.Confirming or NetworkInventoryState.Reading
                    ? ""
                    : strings.GetString("NetworksCreateUnavailableDisconnected");
            if (!IsListUsableForChanges)
                return State is NetworkInventoryState.Confirming or NetworkInventoryState.Reading
                    ? ""
                    : strings.GetString("NetworksCreateUnavailableList");
            var capability = ResourceCreationCapability.Evaluate(mutationCapabilities!);
            return capability.IsAvailable
                ? ""
                : strings.GetString(capability.ClientTooOld
                    ? "NetworksCreateUnavailableVersion"
                    : "NetworksCreateUnavailableCapability");
        }
    }

    // The session that PodWin created runs, and this window is connected to it.
    private bool IsConnectedToOwner => reader?.Target is { } owner && connectedSession == owner;

    /// <summary>
    /// The reason the button is off for as long as this client, device and connection stay as they are. A tooltip alone is
    /// out of reach of the keyboard, so the page says it as text. A list that only needs a read has its own text.
    /// </summary>
    public string CreateNotice => reader?.Target is not null && !IsConnectedToOwner
        ? strings.GetString("NetworksCreateUnavailableDisconnected")
        : IsListUsableForChanges && !ResourceCreationCapability.Evaluate(mutationCapabilities!).IsAvailable
            ? CreateUnavailableReason
            : "";

    public bool IsCreateNoticeVisible => CreateNotice.Length > 0;

    /// <summary>The Create network form, or null when a network can't be created from the current list.</summary>
    public NetworkCreateViewModel? CreateForm()
    {
        if (!CanCreate || mutationInventory is null || mutationCapabilities is null)
            return null;
        try
        {
            return new(strings, mutationInventory, mutationCapabilities);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reviews, creates and then reads the list once. It runs while the window is busy, so it never asks whether the
    /// toolbar is enabled; the button was checked before the form opened. Cancel in the review changes nothing and
    /// leaves no result. The result says what the list showed afterwards, and never claims more than that.
    /// </summary>
    public async Task<bool> CreateAsync(
        NetworkCreateRequest request,
        Func<ConsentContent, CancellationToken, Task<bool>> confirm,
        Func<NetworkCreatePlan, NetworkCreateConsent, CancellationToken, Task<ResourceCreateExecutionResult>> execute,
        Func<CancellationToken, Task<NetworkMutationInventory>> read,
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
        unconfirmedAttachment = null;

        NetworkCreatePlan? plan = null;
        if (IsListUsableForChanges && mutationInventory is not null)
        {
            try
            {
                plan = NetworkMutationPlanner.PlanCreate(mutationInventory, request, capabilities);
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

        if (!await confirm(NetworkConsentText.Create(strings, plan), cancellationToken))
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        if (connectedSession != plan.Session || reader?.Target != plan.Session)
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
        catch (CommandNotStartedException stopped)
        {
            // A check ended it before the command, so nothing was changed and there is no list to read again.
            Outcome.Show(new OperationReport(OperationResult.NotStarted, strings.GetString("NetworksCreateFailed"),
                CommandNotStartedText.For(strings, stopped.Reason)), connectedSession);
            return false;
        }
        catch
        {
            result = new(ResourceCreateStatus.Unknown, false, "");
        }

        var refresh = InventoryRefresh.Succeeded;
        bool? isListed = null;
        try
        {
            State = NetworkInventoryState.Reading;
            Status = strings.GetString("NetworksLoading");
            var refreshed = await read(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (refreshed.Session != plan.Session ||
                connectedSession != plan.Session || reader?.Target != plan.Session)
                throw new InvalidOperationException("The connected session changed during refresh.");
            ApplyMutation(refreshed, capabilities);
            isListed = refreshed.Items.Any(item => string.Equals(item.Network.Name, request.Name, StringComparison.Ordinal));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            ClearInventory();
            State = NetworkInventoryState.Failed;
            Status = strings.GetString("NetworksReadFailed");
            refresh = InventoryRefresh.Failed;
        }

        var created = result.Status == ResourceCreateStatus.Succeeded && isListed == true;
        var notListed = result.Status == ResourceCreateStatus.Succeeded && isListed == false;
        // A result that the list hasn't settled keeps its name, so a later read can say what it found.
        unconfirmedCreate = result.Status is ResourceCreateStatus.Succeeded or ResourceCreateStatus.Unknown &&
            (isListed is null || notListed)
            ? (request.Name, result.Status)
            : null;
        revealUnconfirmedCreate = unconfirmedCreate is { Status: ResourceCreateStatus.Succeeded };
        // "The list doesn't show it yet" has its own way forward: read the list again.
        Outcome.Show(CreateReport(result.Status, request.Name, isListed), plan.Session,
            notListed ? InventoryRefresh.NotRun : refresh);

        if (created)
            ShowCreated(request.Name);
        return created;
    }

    // What PodWin can say about a create: what WSLc answered, and what the list showed afterwards. A list that couldn't
    // be read (null) shows nothing.
    private OperationReport CreateReport(ResourceCreateStatus status, string name, bool? isListed) => status switch
    {
        ResourceCreateStatus.Succeeded when isListed == false =>
            new(OperationResult.NeedsAttention, Format("NetworksCreateNotListedTitle", name)),
        ResourceCreateStatus.Succeeded => new(OperationResult.Succeeded, Format("NetworksCreateSucceeded", name)),
        ResourceCreateStatus.AlreadyExists => new(OperationResult.Failed, strings.GetString("NetworksCreateFailed"),
            Format("NetworksCreateExistsDetail", name), NothingChanged: true),
        ResourceCreateStatus.Unknown when isListed is { } found => new(OperationResult.Unknown,
            strings.GetString("OutcomeUnknownTitle"),
            Format(found ? "NetworksCreateUnknownFound" : "NetworksCreateUnknownMissing", name)),
        ResourceCreateStatus.Unknown => OperationReport.Unknown(strings, name),
        ResourceCreateStatus.NotAttempted => new(OperationResult.NotStarted,
            strings.GetString("NetworksCreateFailed"), strings.GetString("OutcomeNothingChanged")),
        _ => OperationReport.Failed(strings, "NetworksCreateFailed", name)
    };

    // A later read of the same session settles a result that the first read couldn't.
    private OperationReport? ObservedCreate(RuntimeSession read) =>
        unconfirmedCreate is { } pending && read == connectedSession
            ? CreateReport(pending.Status, pending.Name,
                (observedItems ?? []).Any(row => string.Equals(row.Name, pending.Name, StringComparison.Ordinal)))
            : null;

    // The network that a read settled, when the list shows it and the person has not taken the list over since the result
    // appeared. It is called only for the read that settled the result, so the page brings the row into view once. A create
    // that WSLc left unknown is not called created, and shows no row.
    private string? SettledCreate(RuntimeSession read) =>
        revealUnconfirmedCreate && unconfirmedCreate is { Status: ResourceCreateStatus.Succeeded } pending &&
        read == connectedSession &&
        (observedItems ?? []).Any(row => string.Equals(row.Name, pending.Name, StringComparison.Ordinal))
            ? pending.Name
            : null;

    // The new row must be on screen. A filter that hides it is cleared, because a created network that can't be seen
    // looks like a failure.
    private void ShowCreated(string name)
    {
        if (!Items.Any(row => string.Equals(row.Name, name, StringComparison.Ordinal)))
            SearchText = "";
        if (Items.FirstOrDefault(row => string.Equals(row.Name, name, StringComparison.Ordinal)) is { } created)
            CreatedRowShown?.Invoke(this, created);
    }

    private OperationReport NotCreated(string name, NetworkCreatePlan? plan)
    {
        string detail;
        if (plan is null)
            detail = strings.GetString("NetworksCreateNotStartedDetail");
        else if (!plan.Capability.IsAvailable)
            detail = strings.GetString(plan.Capability.ClientTooOld
                ? "NetworksCreateUnavailableVersion"
                : "NetworksCreateUnavailableCapability");
        else if (plan.Errors.Any(error => error.Code == ResourceCreateErrorCode.NameExists))
            detail = Format("NetworksCreateExistsDetail", name);
        else
            detail = strings.GetString("OutcomeNothingChanged");
        return new(OperationResult.NotStarted, strings.GetString("NetworksCreateFailed"), detail);
    }

    private string Format(string key, string name) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, strings.GetString(key), name);

    private void NotifyCreateChanged()
    {
        OnPropertyChanged(nameof(CanCreate));
        OnPropertyChanged(nameof(CreateUnavailableReason));
        OnPropertyChanged(nameof(CreateNotice));
        OnPropertyChanged(nameof(IsCreateNoticeVisible));
    }
}
