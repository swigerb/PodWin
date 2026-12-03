using System.Runtime.InteropServices;
using System.Security;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Presentation;

namespace PodWin.App.DirectStartup;

public interface IDirectStartupConfirmation
{
    Task<bool> ConfirmEnableAsync(string command, CancellationToken cancellationToken);
}

public sealed partial class StartupViewModel(
    IUiStrings strings,
    DirectStartupRegistrationFacade registration,
    IDirectStartupCommandProvider commandProvider,
    IDirectStartupConfirmation confirmation) : ObservableObject
{
    private object visit = new();
    private object? owner;
    private Task settled = Task.CompletedTask;
    private CancellationTokenSource? active;
    private bool? requested;
    private bool declined;
    private bool noticeIsFailure;

    // Raised after the operation settles (owner cleared) when the user dismissed the consent dialog without accepting.
    public event Action? ConsentDeclined;

    public string Heading => strings.GetString("LaunchAtSignInHeading");
    public string Description => strings.GetString("DirectStartupDescription");
    public string StatusTitle => strings.GetString("LaunchAtSignInStatusTitle");
    public string ToggleAccessKey => strings.GetString("DirectStartupToggleAccessKey");
    public string Status => strings.GetString(Busy ? "DirectStartupLoading" :
        State is { } state ? $"DirectStartupStatus{state}" : "DirectStartupUnknown");
    public bool HasStatus => !HasNotice || !noticeIsFailure;
    // A stale registration still runs at sign-in, so it shows as on and turning it off removes it.
    public bool IsOn => requested ?? ReportedOn;
    // Follows what Windows reports, not the pending request, so the last notification always enables a settled switch.
    public bool CanToggle => ReportedOn ? CanDisable : CanEnable;
    private bool ReportedOn => State is DirectStartupStatus.Enabled or DirectStartupStatus.Stale;
    private bool Busy => owner is not null;
    private bool CanEnable => !Busy && State is DirectStartupStatus.Disabled or DirectStartupStatus.Stale;
    private bool CanDisable => !Busy && State is DirectStartupStatus.Enabled or DirectStartupStatus.Stale;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    [NotifyPropertyChangedFor(nameof(IsOn))]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    [NotifyCanExecuteChangedFor(nameof(EnableCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableCommand))]
    public partial DirectStartupStatus? State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Notice { get; private set; }

    public bool HasNotice => Notice is not null;

    public Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (owner == visit)
            return Task.CompletedTask;
        var earlier = settled;
        return RunAsync(async token =>
        {
            // A new visit waits for an older, possibly already accepted write before reading Windows again.
            await earlier;
            return await registration.GetStatusAsync(token);
        }, null, cancellationToken);
    }

    [RelayCommand(CanExecute = nameof(CanEnable))]
    private Task EnableAsync(CancellationToken cancellationToken)
    {
        if (!CanEnable)
            throw new InvalidOperationException("The startup setting cannot be enabled in its current state.");
        return RunAsync(async token =>
        {
            string command;
            try { command = await Task.Run(commandProvider.GetCommand, token); }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or SecurityException)
            {
                return new(DirectStartupStatus.Unavailable, DirectStartupFailure.CommandUnavailable);
            }
            bool accepted;
            try { accepted = await confirmation.ConfirmEnableAsync(command, token); }
            catch (Exception ex) when (ex is InvalidOperationException or COMException)
            {
                if (!token.IsCancellationRequested)
                    throw new StartupConfirmationException(ex);
                throw new OperationCanceledException(token);
            }
            token.ThrowIfCancellationRequested();
            if (!accepted)
            {
                declined = true;
                return null;
            }
            return await registration.EnableAsync(new DirectStartupConsent(command), token);
        }, DirectStartupStatus.Enabled, cancellationToken);
    }

    [RelayCommand(CanExecute = nameof(CanDisable))]
    private Task DisableAsync(CancellationToken cancellationToken)
    {
        if (!CanDisable)
            throw new InvalidOperationException("The startup setting cannot be disabled in its current state.");
        return RunAsync(async token => await registration.DisableAsync(token),
            DirectStartupStatus.Disabled, cancellationToken);
    }

    // The switch shows the requested position while the change runs, then always settles on what Windows reports,
    // including after a declined consent.
    public async Task SetOnAsync(bool on)
    {
        var command = on ? EnableCommand : DisableCommand;
        if (on == IsOn || !command.CanExecute(null))
        {
            OnPropertyChanged(nameof(IsOn));
            return;
        }
        requested = on;
        OnPropertyChanged(nameof(IsOn));
        try { await command.ExecuteAsync(null); }
        finally
        {
            requested = null;
            OnPropertyChanged(nameof(IsOn));
        }
    }

    public void Cancel()
    {
        visit = new object();
        State = null;
        SetNotice(null, false);
        active?.Cancel();
    }

    private async Task RunAsync(
        Func<CancellationToken, Task<DirectStartupResult?>> operation,
        DirectStartupStatus? expected,
        CancellationToken cancellationToken)
    {
        var lifetime = visit;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        active = cancellation;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        settled = done.Task;
        owner = lifetime;
        declined = false;
        SetNotice(null, false);
        NotifyStatus();
        try
        {
            var result = await operation(cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (lifetime == visit && result is not null)
            {
                State = result.Status;
                if (result.Failure != DirectStartupFailure.None)
                    SetNotice(strings.GetString($"DirectStartupFailure{result.Failure}"), true);
                else if (expected is not null && result.Status != expected)
                    SetNotice(strings.GetString("LaunchAtSignInNotApplied"), false);
                else
                    SetNotice(null, false);
            }
        }
        catch (OperationCanceledException)
        {
            if (lifetime == visit)
                State = null;
        }
        catch (StartupConfirmationException)
        {
            if (lifetime == visit)
                SetNotice(strings.GetString("DirectStartupConsentFailed"), true);
        }
        finally
        {
            if (active == cancellation)
                active = null;
            if (owner == lifetime)
            {
                owner = null;
                NotifyStatus();
            }
            done.SetResult();
        }
        if (declined && lifetime == visit && !cancellation.IsCancellationRequested)
        {
            declined = false;
            ConsentDeclined?.Invoke();
        }
    }

    private void NotifyStatus()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(CanToggle));
        EnableCommand.NotifyCanExecuteChanged();
        DisableCommand.NotifyCanExecuteChanged();
    }

    private void SetNotice(string? notice, bool isFailure)
    {
        noticeIsFailure = isFailure;
        Notice = notice;
    }

    private sealed class StartupConfirmationException(Exception inner)
        : Exception("The startup confirmation could not be shown.", inner);
}
