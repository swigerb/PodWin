using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public sealed record HumanSandboxTrialImage(
    string Id, string Repository, string Tag, ImmutableArray<string> RepositoryDigests)
{
    public static HumanSandboxTrialImage From(ImageSummary image, ImageInspect? inspect = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        var digests = inspect is not null && string.Equals(image.Id, inspect.Id, StringComparison.Ordinal)
            ? inspect.RepoDigests ?? [] : [];
        return new(image.Id, image.Repository, image.Tag, [.. digests]);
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
}
public interface IHumanSandboxTrialConfirmation
{
    Task<HumanSandboxTrialProposal?> ConfirmAsync(
        HumanSandboxTrialProposal proposal, CancellationToken token);
}
public sealed partial class HumanSandboxTrialViewModel(
    ISandboxManager manager, AgentSandboxConsent stopConsent, IUiStrings strings,
    PodWinChannelCapabilities channel, IHumanSandboxTrialConfirmation? confirmation = null,
    IHumanSandboxTrialAvailability? availability = null) : ObservableObject
{
    public static readonly ImmutableArray<string> Command = ["cat", "/etc/os-release"];
    private readonly ISandboxUserOperations? human = manager as ISandboxUserOperations;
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
        RunCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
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
        var config = new SandboxConfig(reference!, new NetworkPolicy([]), new SandboxLimits(
            runtimeTtlSeconds: 600, commandTimeoutSeconds: 60, outputLimitBytes: 16384,
            cumulativeOutputBudgetBytes: 16384));
        var proposal = new HumanSandboxTrialProposal(config, Command,
            HumanSandboxTrialText.Consent(strings, config, Command));
        IsBusy = true;
        try
        {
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
            var status = HumanSandboxTrialText.Unexpected(strings, ex.HResult);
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
        if (!ReferenceEquals(proposal, confirmed))
            throw new InvalidOperationException("Confirm this exact human sandbox trial proposal.");
        token.ThrowIfCancellationRequested();
        var snapshot = await manager.ListAsync(token);
        token.ThrowIfCancellationRequested();
        if (snapshot.Length != 0)
        {
            SetError(strings.GetString("HumanSandboxTrialBusy"));
            return;
        }
        token.ThrowIfCancellationRequested();
        // Inventory can outlast qualification; recheck the live provider before any approval or dispatch.
        if (HumanSandboxTrialQualification.UnavailableText(strings, availability) is { } lostAfterInventory)
        {
            SetError(lostAfterInventory);
            return;
        }
        var createApproval = SandboxUserApproval.ForCreate(proposal.Config);
        createDispatched = true;
        Sandbox = await human!.CreateAsync(createApproval, token);
        createCommitted = true;
        token.ThrowIfCancellationRequested();
        var executeApproval = SandboxUserApproval.ForExecute(proposal.Config, Sandbox.Id, proposal.Argv);
        executeDispatched = true;
        Result = await human.ExecuteAsync(executeApproval, token);
        Status = HumanSandboxTrialText.Result(strings, Result);
        HasError = Result.ExitCode != 0;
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
            SetError(HumanSandboxTrialText.Unexpected(strings, ex.HResult) + " " +
                strings.GetString("HumanSandboxTrialStorageRetained"));
        }
        finally { IsBusy = false; }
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
