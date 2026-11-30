using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Presentation;

namespace PodWin.App.StoreStartup;

public enum LaunchAtSignInState
{
    Unknown,
    Disabled,
    DisabledByUser,
    DisabledByPolicy,
    Enabled,
    EnabledByPolicy
}

public interface ILaunchAtSignInService
{
    Task<LaunchAtSignInState> GetStateAsync(CancellationToken cancellationToken);
    Task<LaunchAtSignInState> EnableAsync(CancellationToken cancellationToken);
    Task<LaunchAtSignInState> DisableAsync(CancellationToken cancellationToken);
}

public interface ILaunchAtSignInConsent
{
    Task<bool> ConfirmEnableAsync(CancellationToken cancellationToken);
}

public sealed class LaunchAtSignInException : Exception
{
    public LaunchAtSignInException(int hresult, Exception? innerException = null)
        : base("The Windows startup setting could not be read or changed.", innerException) =>
        HResult = hresult;
}

public sealed partial class LaunchAtSignInViewModel : ObservableObject
{
    private readonly ILaunchAtSignInService service;
    private readonly ILaunchAtSignInConsent consent;
    private readonly Dictionary<LaunchAtSignInState, string> statuses;
    private readonly string failureFormat;
    private readonly string notAppliedNotice;

    // One visit lasts from Loaded to Unloaded; work started by an earlier visit can no longer change what is shown.
    private object visit = new();
    private object? owner;
    private Task settled = Task.CompletedTask;
    private CancellationTokenSource? reading;
    private bool? requested;

    public LaunchAtSignInViewModel(
        IUiStrings strings,
        ILaunchAtSignInService service,
        ILaunchAtSignInConsent consent)
    {
        this.service = service;
        this.consent = consent;
        Heading = strings.GetString("LaunchAtSignInHeading");
        Description = strings.GetString("LaunchAtSignInDescription");
        StatusTitle = strings.GetString("LaunchAtSignInStatusTitle");
        failureFormat = strings.GetString("LaunchAtSignInFailed");
        notAppliedNotice = strings.GetString("LaunchAtSignInNotApplied");
        statuses = new()
        {
            [LaunchAtSignInState.Unknown] = strings.GetString("LaunchAtSignInStatusUnknown"),
            [LaunchAtSignInState.Disabled] = strings.GetString("LaunchAtSignInStatusDisabled"),
            [LaunchAtSignInState.DisabledByUser] = strings.GetString("LaunchAtSignInStatusDisabledByUser"),
            [LaunchAtSignInState.DisabledByPolicy] = strings.GetString("LaunchAtSignInStatusDisabledByPolicy"),
            [LaunchAtSignInState.Enabled] = strings.GetString("LaunchAtSignInStatusEnabled"),
            [LaunchAtSignInState.EnabledByPolicy] = strings.GetString("LaunchAtSignInStatusEnabledByPolicy")
        };
    }

    public string Heading { get; }
    public string Description { get; }
    public string StatusTitle { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    [NotifyPropertyChangedFor(nameof(IsOn))]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    [NotifyCanExecuteChangedFor(nameof(EnableCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableCommand))]
    public partial LaunchAtSignInState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; private set; }

    public string Status => statuses[State];
    public bool HasNotice => Notice is not null;
    public bool IsOn => requested ?? ReportedOn;
    // Follows what Windows reports, not the pending request, so the last notification always enables a settled switch.
    public bool CanToggle => ReportedOn ? CanDisable : CanEnable;
    private bool ReportedOn => State is LaunchAtSignInState.Enabled or LaunchAtSignInState.EnabledByPolicy;
    private bool Busy => owner is not null;
    private bool CanEnable => !Busy && State == LaunchAtSignInState.Disabled;
    private bool CanDisable => !Busy && State is
        LaunchAtSignInState.Enabled or
        LaunchAtSignInState.EnabledByPolicy;

    // Windows owns this setting and the user can change it elsewhere, so it is read on every visit and never assumed.
    // Leaving (Cancel) cancels the read. A read for a new visit waits until earlier work has finished, so it is never
    // dropped and never runs alongside a change.
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var lifetime = visit;
        if (owner == lifetime)
            return;
        using var read = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        reading = read;
        var earlier = settled;
        var done = Begin(lifetime);
        try
        {
            await earlier;
            read.Token.ThrowIfCancellationRequested();
            var state = await service.GetStateAsync(read.Token);
            if (IsCurrent(lifetime))
            {
                State = state;
                Notice = null;
            }
        }
        catch (OperationCanceledException)
        {
            if (IsCurrent(lifetime))
                State = LaunchAtSignInState.Unknown;
        }
        catch (LaunchAtSignInException ex)
        {
            if (IsCurrent(lifetime))
            {
                State = LaunchAtSignInState.Unknown;
                Notice = Failure(ex);
            }
        }
        finally
        {
            if (reading == read)
                reading = null;
            End(lifetime, done);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEnable))]
    private Task EnableAsync(CancellationToken cancellationToken) => RunAsync(async lifetime =>
    {
        if (State != LaunchAtSignInState.Disabled)
            throw new InvalidOperationException("Starting at sign-in can be requested only while it is off.");
        if (!await consent.ConfirmEnableAsync(cancellationToken))
            return;
        cancellationToken.ThrowIfCancellationRequested();
        var state = await service.EnableAsync(cancellationToken);
        Apply(lifetime, state, state is LaunchAtSignInState.Enabled or LaunchAtSignInState.EnabledByPolicy);
    }, cancellationToken);

    [RelayCommand(CanExecute = nameof(CanDisable))]
    private Task DisableAsync(CancellationToken cancellationToken) => RunAsync(async lifetime =>
    {
        if (!ReportedOn)
            throw new InvalidOperationException("Starting at sign-in can be turned off only while it is on.");
        var state = await service.DisableAsync(cancellationToken);
        Apply(lifetime, state, state is LaunchAtSignInState.Disabled or LaunchAtSignInState.DisabledByUser or
            LaunchAtSignInState.DisabledByPolicy);
    }, cancellationToken);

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

    // Ends the visit: its read and commands are canceled, and anything they still report is ignored. A change
    // Windows has already accepted may still finish, so an interrupted visit shows Unknown until Windows is read again.
    public void Cancel()
    {
        var interrupted = Busy;
        var read = reading;
        visit = new object();
        reading = null;
        if (interrupted)
            State = LaunchAtSignInState.Unknown;
        EnableCommand.Cancel();
        DisableCommand.Cancel();
        read?.Cancel();
    }

    private async Task RunAsync(Func<object, Task> operation, CancellationToken cancellationToken)
    {
        if (Busy)
            throw new InvalidOperationException("A startup setting operation is already in progress.");
        var lifetime = visit;
        var done = Begin(lifetime);
        Notice = null;
        try { await operation(lifetime); }
        catch (OperationCanceledException)
        {
            if (IsCurrent(lifetime))
                State = LaunchAtSignInState.Unknown;
        }
        catch (LaunchAtSignInException ex)
        {
            if (IsCurrent(lifetime))
            {
                Notice = Failure(ex);
                await ReadAfterFailureAsync(lifetime, cancellationToken);
            }
        }
        finally { End(lifetime, done); }
    }

    // A failed change may still have reached Windows, so show what Windows reports now.
    private async Task ReadAfterFailureAsync(object lifetime, CancellationToken cancellationToken)
    {
        try
        {
            var state = await service.GetStateAsync(cancellationToken);
            if (IsCurrent(lifetime))
                State = state;
        }
        catch (Exception ex) when (ex is LaunchAtSignInException or OperationCanceledException)
        {
            if (IsCurrent(lifetime))
                State = LaunchAtSignInState.Unknown;
        }
    }

    private void Apply(object lifetime, LaunchAtSignInState state, bool applied)
    {
        if (!IsCurrent(lifetime))
            return;
        State = state;
        if (!applied)
            Notice = notAppliedNotice;
    }

    private bool IsCurrent(object lifetime) => ReferenceEquals(lifetime, visit);

    private string Failure(LaunchAtSignInException exception) => string.Format(
        CultureInfo.CurrentCulture, failureFormat, exception.HResult.ToString("X8", CultureInfo.InvariantCulture));

    private TaskCompletionSource Begin(object lifetime)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        settled = done.Task;
        owner = lifetime;
        NotifyCommands();
        return done;
    }

    // Only the latest operation releases the commands, so an older one finishing cannot unlock a newer one.
    private void End(object lifetime, TaskCompletionSource done)
    {
        if (owner == lifetime)
        {
            owner = null;
            NotifyCommands();
        }
        done.SetResult();
    }

    private void NotifyCommands()
    {
        OnPropertyChanged(nameof(CanToggle));
        EnableCommand.NotifyCanExecuteChanged();
        DisableCommand.NotifyCanExecuteChanged();
    }
}
