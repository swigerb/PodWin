using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public sealed record HumanSandboxTrialImage(
    string Id, string Repository, string Tag, ImmutableArray<string> RepositoryDigests)
{
    /// <summary>The operating system and the processor that the image says it is built for. Null when it did not say.</summary>
    public string? Os { get; init; }

    public string? Architecture { get; init; }

    public static HumanSandboxTrialImage From(ImageSummary image, ImageInspect? inspect = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        var same = inspect is not null && string.Equals(image.Id, inspect.Id, StringComparison.Ordinal);
        var digests = same ? inspect!.RepoDigests ?? [] : [];
        return new(image.Id, image.Repository, image.Tag, [.. digests])
        {
            Os = same ? inspect!.Os : null,
            Architecture = same ? inspect!.Architecture : null
        };
    }

    internal bool TrySelectReference(out string? reference)
    {
        if (!RepositoryDigests.IsDefault)
        {
            foreach (var digest in RepositoryDigests)
                if (ImageReferenceValidator.IsValid(digest) &&
                    digest.Contains("@sha256:", StringComparison.Ordinal))
                {
                    reference = digest;
                    return true;
                }
        }
        var tagged = $"{Repository}:{Tag}";
        if (!string.IsNullOrWhiteSpace(Repository) && !string.IsNullOrWhiteSpace(Tag) &&
            !string.Equals(Tag, "<none>", StringComparison.Ordinal) &&
            ImageReferenceValidator.IsValid(tagged))
        {
            reference = tagged;
            return true;
        }
        reference = null;
        return false;
    }
}

public sealed record HumanSandboxTrialProposal(
    SandboxConfig Config, ImmutableArray<string> Argv, ConsentContent Confirmation)
{
    public string Reference => Config.Image;

    /// <summary>The fixed command that this proposal runs. Null for a proposal that was not made from one.</summary>
    public SandboxTrialProbe? Probe { get; init; }

    /// <summary>
    /// The proposals for the other fixed commands of the same trial, which the review offers beside this one. Each is whole: it
    /// shows its own command and runs that command and nothing else.
    /// </summary>
    public ImmutableArray<HumanSandboxTrialProposal> Alternatives { get; init; } = [];

    /// <summary>This proposal and its alternatives, in the order of the probes. The review confirms exactly one of them.</summary>
    public ImmutableArray<HumanSandboxTrialProposal> Choices =>
        [.. Alternatives.Prepend(this).OrderBy(choice => choice.Probe is null ? -1 : SandboxTrialProbes.All.IndexOf(choice.Probe))];

    /// <summary>
    /// Told by the review each time the person chooses a probe, also when the review is canceled afterwards, so that the next
    /// review can start with the last choice.
    /// </summary>
    public Action<SandboxTrialProbe>? OnProbeChosen { get; init; }

    /// <summary>
    /// The stopped sandbox of the last trial that the review names ("Closes first") and that a confirmed review lets go of before
    /// the trial starts. Null when no sandbox holds the slot. Every proposal of one review names the same sandbox.
    /// </summary>
    public HumanSandboxTrialSandbox? Closes { get; init; }
}
public interface IHumanSandboxTrialConfirmation
{
    Task<HumanSandboxTrialProposal?> ConfirmAsync(
        HumanSandboxTrialProposal proposal, CancellationToken token);
}
public sealed partial class HumanSandboxTrialViewModel(
    ISandboxManager manager, AgentSandboxConsent stopConsent, IUiStrings strings,
    PodWinChannelCapabilities channel, IHumanSandboxTrialConfirmation? confirmation = null,
    IHumanSandboxTrialAvailability? availability = null,
    HumanSandboxTrialMemory? memory = null, SandboxPrivileges? privileges = null) : ObservableObject
{
    public static readonly ImmutableArray<string> Command = SandboxTrialProbes.Default.Argv;
    private readonly ISandboxUserOperations? human = manager as ISandboxUserOperations;
    private readonly HumanSandboxTrialMemory launch = memory ?? new();
    private bool createDispatched;
    private bool createCommitted;
    private bool executeDispatched;

    [ObservableProperty] public partial HumanSandboxTrialImage? SelectedImage { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; private set; }
    [ObservableProperty] public partial string Status { get; private set; } =
        HumanSandboxTrialText.Initial(strings, channel.SupportsAgentSandboxes,
            manager is ISandboxUserOperations, confirmation is not null, availability);
    [ObservableProperty] public partial bool HasError { get; private set; }
    [ObservableProperty] public partial ExecResult? Result { get; private set; }
    [ObservableProperty] public partial SandboxInstance? Sandbox { get; private set; }
    public bool IsAvailable => channel.SupportsAgentSandboxes &&
        human is not null && confirmation is not null &&
        HumanSandboxTrialQualification.IsQualified(availability);
    public bool CanRun => IsAvailable && !IsBusy && !HasLiveSandbox;
    public bool CanStop => !IsBusy && Sandbox is not null &&
        Sandbox.State is not (SandboxState.Stopped or SandboxState.Destroyed);
    public bool HasResult => Result is not null;
    /// <summary>True while this trial's sandbox is observed running. A sandbox that is stopping or stopped is not.</summary>
    public bool IsSandboxRunning => Sandbox is { State: SandboxState.Running };
    private bool HasLiveSandbox => Sandbox is not null &&
        Sandbox.State is not (SandboxState.Stopped or SandboxState.Destroyed);

    public void AttachConfirmation(IHumanSandboxTrialConfirmation? value)
    {
        confirmation = value;
        if (!IsBusy && Sandbox is null && Result is null && !createDispatched)
        {
            Status = HumanSandboxTrialText.Initial(strings, channel.SupportsAgentSandboxes,
                human is not null, confirmation is not null, availability);
            HasError = false;
        }
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(CanStop));
        RunCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }
    partial void OnResultChanged(ExecResult? value) => OnPropertyChanged(nameof(HasResult));
    partial void OnSandboxChanged(SandboxInstance? value)
    {
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(CanStop));
        OnPropertyChanged(nameof(IsSandboxRunning));
        RunCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Reads the registry again and keeps what it says about this trial's sandbox. A sandbox stops by itself when its lifetime
    /// ends, and nothing tells this view model, so a person who asks for another trial must not be told that it still runs. A
    /// sandbox that the registry no longer lists is no longer this trial's. The registry read is cached: it starts nothing.
    /// </summary>
    internal async Task RefreshSandboxAsync(CancellationToken token)
    {
        if (IsBusy || Sandbox is not { } known)
            return;
        var listed = await manager.ListAsync(token);
        Sandbox = listed.FirstOrDefault(item => item.Id == known.Id);
    }

    internal void ActivateAvailability()
    {
        if (availability is not null)
            availability.Changed += OnAvailabilityChanged;
    }

    internal void DeactivateAvailability()
    {
        if (availability is not null)
            availability.Changed -= OnAvailabilityChanged;
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task RunAsync(CancellationToken token)
    {
        if (IsBusy) return;
        if (HasLiveSandbox) return;
        Reset();
        token.ThrowIfCancellationRequested();
        if (!channel.SupportsAgentSandboxes || human is null)
        {
            SetError(HumanSandboxTrialText.Unavailable(strings));
            return;
        }
        if (confirmation is null)
        {
            SetError(strings.GetString("HumanSandboxTrialConfirmationUnavailable"));
            return;
        }
        if (HumanSandboxTrialQualification.UnavailableText(strings, availability) is { } unqualified)
        {
            SetError(unqualified);
            return;
        }
        if (SelectedImage is null || !SelectedImage.TrySelectReference(out var reference))
        {
            SetError(strings.GetString("HumanSandboxTrialMissingReference"));
            return;
        }
        // An image that is not built for this PC has no trial, however the trial was started. Nothing is created or asked.
        if (HumanSandboxTrialText.ArchitectureNotice(
                strings, SelectedImage, availability?.Pc?.Architecture ?? RuntimeArchitecture.Unknown) is { } notice)
        {
            SetError(notice);
            return;
        }
        var config = new SandboxConfig(reference!, new NetworkPolicy([]), SandboxTrialProbes.CreateLimits());
        IsBusy = true;
        try
        {
            // The one sandbox slot is read before the review, so that nobody confirms a trial that can't start. The stopped
            // sandbox of the last trial is the one holder that is no refusal: the review names it, and a confirmed review lets
            // it go first.
            var (refusal, closes) = ReadSlot(await manager.ListAsync(token));
            if (refusal is not null)
            {
                SetError(refusal);
                return;
            }
            var proposal = HumanSandboxTrialText.Proposal(strings, config, launch.Selected, launch.Remember, closes,
                privileges?.ForReview() ?? SandboxPrivilegeState.Unknown);
            HumanSandboxTrialProposal? confirmed;
            try
            {
                confirmed = await confirmation.ConfirmAsync(proposal, token);
            }
            catch (SandboxCapabilityUnavailableException)
            {
                SetError(strings.GetString("HumanSandboxTrialConfirmationUnavailable"));
                return;
            }
            token.ThrowIfCancellationRequested();
            if (confirmed is null)
            {
                Status = strings.GetString("HumanSandboxTrialCanceled");
                return;
            }
            // Consent can outlast qualification; recheck the live provider before any dispatch.
            if (HumanSandboxTrialQualification.UnavailableText(strings, availability) is { } lost)
            {
                SetError(lost);
                return;
            }
            await RunConfirmedAsync(proposal, confirmed, token);
        }
        catch (OperationCanceledException)
        {
            Status = HumanSandboxTrialText.Canceled(
                strings, createDispatched, createCommitted, executeDispatched);
            throw;
        }
        catch (SandboxBusyException) { SetError(strings.GetString("HumanSandboxTrialBusy")); }
        catch (SandboxCapabilityUnavailableException ex) when (ex.IsPreStorageRefusal) {
            SetError(HumanSandboxTrialText.CapabilityRefusal(strings, ex.UnavailableReasons)); }
        catch (SandboxCapabilityUnavailableException) {
            SetDispatchedError("HumanSandboxTrialCapabilityUnavailable"); }
        catch (SandboxConsentRequiredException) {
            SetDispatchedError("HumanSandboxTrialConsentRequired"); }
        catch (SandboxOutputBudgetExhaustedException) {
            SetDispatchedError("HumanSandboxTrialOutputBudgetExhausted"); }
        catch (SandboxTokenBudgetException) {
            SetDispatchedError("HumanSandboxTrialTokenBudgetExhausted"); }
        catch (SandboxNotFoundException) {
            Sandbox = null;
            SetDispatchedError("HumanSandboxTrialNotFound"); }
        catch (SandboxTtlExpiredException) {
            if (Sandbox is { } expired)
            {
                try
                {
                    var snapshot = await manager.ListAsync(CancellationToken.None);
                    Sandbox = snapshot.FirstOrDefault(item => item.Id == expired.Id);
                }
                catch (Exception) { }
            }
            SetError(HumanSandboxTrialText.WithRetainedStorage(strings, "HumanSandboxTrialTtlExpired")); }
        catch (TimeoutException) {
            SetError(HumanSandboxTrialText.WithRetainedStorage(strings, "HumanSandboxTrialTimedOut")); }
        catch (SandboxExecutionUnconfirmedException) {
            SetError(HumanSandboxTrialText.WithRetainedStorage(strings, "HumanSandboxTrialStopUnconfirmed")); }
        catch (Exception ex)
        {
            var status = HumanSandboxTrialText.Unexpected(strings, ex);
            SetError(createDispatched
                ? status + " " + strings.GetString("HumanSandboxTrialStorageRetained")
                : status);
        }
        finally { IsBusy = false; }
    }

    internal async Task RunConfirmedAsync(
        HumanSandboxTrialProposal proposal, HumanSandboxTrialProposal confirmed,
        CancellationToken token)
    {
        // Only a proposal that PodWin made for this trial can run, and only with one of the fixed commands.
        if (!proposal.Choices.Any(choice => ReferenceEquals(choice, confirmed)) ||
            SandboxTrialProbes.Find(confirmed.Argv) is not { } probe)
            throw new InvalidOperationException("Confirm this exact human sandbox trial proposal.");
        token.ThrowIfCancellationRequested();
        var snapshot = await manager.ListAsync(token);
        token.ThrowIfCancellationRequested();
        // A holder can appear while the review is open, so the slot is read again after the confirmation. The person agreed to
        // let go of the sandbox that the review named, and of no other.
        var (held, closes) = ReadSlot(snapshot);
        if (held is not null || (closes is not null && closes.Id != proposal.Closes?.Id))
        {
            SetError(held ?? strings.GetString("HumanSandboxTrialSlotHeld"));
            return;
        }
        token.ThrowIfCancellationRequested();
        // Inventory can outlast qualification; recheck the live provider before any approval or dispatch.
        if (HumanSandboxTrialQualification.UnavailableText(strings, availability) is { } lostAfterInventory)
        {
            SetError(lostAfterInventory);
            return;
        }
        if (closes is not null && !await LetGoAsync(closes, token))
            return;
        launch.Remember(probe);
        var createApproval = SandboxUserApproval.ForCreate(confirmed.Config);
        createDispatched = true;
        Sandbox = await human!.CreateAsync(createApproval, token);
        launch.RememberSandbox(Sandbox.Id, confirmed.Config);
        createCommitted = true;
        token.ThrowIfCancellationRequested();
        var executeApproval = SandboxUserApproval.ForExecute(confirmed.Config, Sandbox.Id, confirmed.Argv);
        executeDispatched = true;
        Result = await human.ExecuteAsync(executeApproval, token);
        // A program that the image does not have, or that its engine could not start, is an answer about the image and not a
        // failure of PodWin.
        Status = HumanSandboxTrialText.Result(strings, Result, probe);
        HasError = Result.ExitCode != 0 && !SandboxTrialProbes.IsProgramUnavailable(Result);
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    public async Task StopAsync(CancellationToken token)
    {
        if (!CanStop || Sandbox is null) return;
        var id = Sandbox.Id;
        IsBusy = true;
        Status = HumanSandboxTrialText.WithRetainedStorage(
            strings, "HumanSandboxTrialStopRequested");
        try
        {
            await stopConsent.KillFromUserActionAsync(manager, id, token);
            var snapshot = await manager.ListAsync(CancellationToken.None);
            var observed = snapshot.FirstOrDefault(item => item.Id == id);
            if (observed is not null && observed.State == SandboxState.Stopped)
            {
                Sandbox = observed;
                HasError = false;
                Status = HumanSandboxTrialText.WithRetainedStorage(
                    strings, "HumanSandboxTrialStopped");
                return;
            }
            token.ThrowIfCancellationRequested();
            // Keep what was observed. A sandbox that is stopping may stay that way, and the next trial must not read it as running.
            if (observed is not null)
                Sandbox = observed;
            SetError(HumanSandboxTrialText.WithRetainedStorage(
                strings, "HumanSandboxTrialStopRequested"));
        }
        catch (OperationCanceledException) {
            SetError(HumanSandboxTrialText.WithRetainedStorage(
                strings, "HumanSandboxTrialStopCanceled"));
            throw;
        }
        catch (SandboxConsentRequiredException) {
            SetError(HumanSandboxTrialText.WithRetainedStorage(
                strings, "HumanSandboxTrialConsentRequired")); }
        catch (SandboxOutputBudgetExhaustedException) {
            SetError(HumanSandboxTrialText.WithRetainedStorage(
                strings, "HumanSandboxTrialOutputBudgetExhausted")); }
        catch (SandboxTokenBudgetException) {
            SetError(HumanSandboxTrialText.WithRetainedStorage(
                strings, "HumanSandboxTrialTokenBudgetExhausted")); }
        catch (SandboxNotFoundException) {
            Sandbox = null;
            SetError(HumanSandboxTrialText.WithRetainedStorage(
                strings, "HumanSandboxTrialNotFound")); }
        catch (Exception ex)
        {
            SetError(HumanSandboxTrialText.Unexpected(strings, ex) + " " +
                strings.GetString("HumanSandboxTrialStorageRetained"));
        }
        finally { IsBusy = false; }
    }

    // Who holds the slot: a refusal for the person, or, for the stopped sandbox of the last trial, the sandbox that the review can
    // offer to let go of first.
    private (string? Refusal, HumanSandboxTrialSandbox? Closes) ReadSlot(ImmutableArray<SandboxInstance> listed)
    {
        var trial = launch.Sandbox;
        var holder = HumanSandboxTrialSlot.HolderOf(listed, trial?.Id);
        return holder == HumanSandboxTrialSlotHolder.TrialStopped
            ? (null, trial)
            : (HumanSandboxTrialText.SlotRefusal(strings, holder), null);
    }

    // PodWin lets go of the stopped sandbox that the confirmed review named, as closing PodWin does for every sandbox. Nothing is
    // deleted and its storage stays. A sandbox that is no longer there is let go of already. If PodWin can't, the new trial does not
    // start and the text says that the old sandbox still holds the slot.
    private async Task<bool> LetGoAsync(HumanSandboxTrialSandbox closes, CancellationToken token)
    {
        try
        {
            await human!.ReleaseAsync(SandboxUserApproval.ForRelease(closes.Config, closes.Id), token);
        }
        catch (SandboxNotFoundException) { }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            SetError(HumanSandboxTrialText.ReleaseFailed(strings));
            return false;
        }
        launch.ForgetSandbox(closes.Id);
        return true;
    }

    private void Reset()
    {
        Result = null;
        Sandbox = null;
        HasError = false;
        createDispatched = createCommitted = executeDispatched = false;
    }
    private void SetDispatchedError(string key)
    {
        var status = strings.GetString(key);
        SetError(createDispatched
            ? status + " " + strings.GetString("HumanSandboxTrialStorageRetained")
            : status);
    }
    private void SetError(string value)
    {
        Status = value;
        HasError = true;
    }
}
