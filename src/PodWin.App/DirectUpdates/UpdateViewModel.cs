using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Presentation;

namespace PodWin.App.DirectUpdates;

public interface IUpdateBackend
{
    bool IsInstalled { get; }
    Task<string?> CheckAsync(CancellationToken cancellationToken);
    Task DownloadAsync(IProgress<int> progress, CancellationToken cancellationToken);
    void VerifyBeforeRestart();
    void ApplyOnExit();
}

public interface IUpdateConsent
{
    Task<bool> ConfirmDownloadAsync(string version, CancellationToken cancellationToken);
    Task<bool> ConfirmRestartAsync(string version, CancellationToken cancellationToken);

    // Refused means no dialog was shown; only Declined is a user decision. Fakes that return false stay Declined.
    async Task<ConsentOutcome> RequestDownloadAsync(string version, CancellationToken cancellationToken) =>
        await ConfirmDownloadAsync(version, cancellationToken) ? ConsentOutcome.Accepted : ConsentOutcome.Declined;

    async Task<ConsentOutcome> RequestRestartAsync(string version, CancellationToken cancellationToken) =>
        await ConfirmRestartAsync(version, cancellationToken) ? ConsentOutcome.Accepted : ConsentOutcome.Declined;

    Task ReportRestartFailedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public enum ConsentOutcome { Accepted, Declined, Refused }

public enum UpdateOpener { Download, Restart }

internal enum UpdateRestartRefusalReason { SessionBusy, NotReady }

internal sealed class UpdateRestartRefusedException(
    UpdateRestartRefusalReason reason = UpdateRestartRefusalReason.SessionBusy) : InvalidOperationException
{
    public UpdateRestartRefusalReason Reason { get; } = reason;
}

public sealed partial class UpdateViewModel(
    IUiStrings strings, IUpdateBackend backend, IUpdateConsent consent,
    Func<CancellationToken, Task> shutdownAsync, Action exit, Func<bool>? canRestart = null) : ObservableObject
{
    private bool busy;
    private UpdateOpener? declined;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyPropertyChangedFor(nameof(IsDownloadAvailable))]
    public partial string? AvailableVersion { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyPropertyChangedFor(nameof(IsDownloadAvailable))]
    public partial bool Downloaded { get; private set; }

    [ObservableProperty]
    public partial int Progress { get; private set; }

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    [ObservableProperty]
    public partial bool IsDownloading { get; private set; }

    // Raised after the command settles (busy cleared) when the user dismissed the consent dialog without accepting.
    public event Action<UpdateOpener>? ConsentDeclined;

    public bool IsInstalled => backend.IsInstalled;
    public bool IsDownloadAvailable => AvailableVersion is not null && !Downloaded;

    [ObservableProperty]
    public partial string Status { get; private set; } =
        strings.GetString(backend.IsInstalled ? "UpdatesIdle" : "UpdatesNotInstalled");

    public bool IsBusy => busy;
    private bool CanCheck => !busy && backend.IsInstalled;
    private bool CanDownload => CanCheck && AvailableVersion is not null && !Downloaded;
    private bool CanRestart => !busy && Downloaded && (canRestart?.Invoke() ?? true);

    [RelayCommand(CanExecute = nameof(CanCheck), IncludeCancelCommand = true)]
    private Task CheckAsync(CancellationToken cancellationToken) => RunAsync(async () =>
    {
        if (!backend.IsInstalled)
            throw new InvalidOperationException("Updates require an installed Direct build.");
        AvailableVersion = null;
        Downloaded = false;
        Progress = 0;
        IsChecking = true;
        try
        {
            Status = strings.GetString("UpdatesChecking");
            var version = await backend.CheckAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            AvailableVersion = version;
            Status = AvailableVersion is null ? strings.GetString("UpdatesNoNewerRelease")
                : Format("UpdatesAvailable", AvailableVersion);
        }
        finally { IsChecking = false; }
    }, cancellationToken);

    [RelayCommand(CanExecute = nameof(CanDownload), IncludeCancelCommand = true)]
    private Task DownloadAsync(CancellationToken cancellationToken) => RunAsync(async () =>
    {
        if (!backend.IsInstalled || Downloaded)
            throw new InvalidOperationException("This update cannot be downloaded.");
        var version = AvailableVersion ?? throw new InvalidOperationException("Check for updates first.");
        var outcome = await consent.RequestDownloadAsync(version, cancellationToken);
        if (outcome != ConsentOutcome.Accepted)
        {
            if (outcome == ConsentOutcome.Declined)
                declined = UpdateOpener.Download;
            return;
        }
        cancellationToken.ThrowIfCancellationRequested();
        IsDownloading = true;
        try
        {
            Status = Format("UpdatesDownloading", version);
            Progress = 0;
            using (var progress = new DownloadProgress(value => Progress = Math.Clamp(value, 0, 100)))
            {
                await backend.DownloadAsync(progress, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            Progress = 100;
            Downloaded = true;
            Status = Format("UpdatesReady", version);
        }
        finally { IsDownloading = false; }
    }, cancellationToken);

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private Task RestartAsync(CancellationToken cancellationToken) => RunAsync(async () =>
    {
        if (!Downloaded || AvailableVersion is not { } version)
            throw new InvalidOperationException("Download an update first.");
        var outcome = await consent.RequestRestartAsync(version, cancellationToken);
        if (outcome != ConsentOutcome.Accepted)
        {
            if (outcome == ConsentOutcome.Declined)
                declined = UpdateOpener.Restart;
            return;
        }
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            backend.VerifyBeforeRestart();
        }
        catch (IOException)
        {
            Downloaded = false;
            Status = strings.GetString("UpdatesVerificationFailed");
            return;
        }
        Status = strings.GetString("UpdatesPreparingRestart");
        try
        {
            await shutdownAsync(cancellationToken);
        }
        catch (UpdateRestartRefusedException)
        {
            throw;
        }
        catch
        {
            await ReportRestartFailedAndExitAsync();
            return;
        }
        if (cancellationToken.IsCancellationRequested)
        {
            await ReportRestartFailedAndExitAsync();
            return;
        }
        try
        {
            backend.ApplyOnExit();
        }
        catch
        {
            await ReportRestartFailedAndExitAsync();
            return;
        }
        exit();
    }, cancellationToken);

    private async Task ReportRestartFailedAndExitAsync()
    {
        try { await consent.ReportRestartFailedAsync(CancellationToken.None); }
        catch { }
        finally { exit(); }
    }

    public void Cancel()
    {
        CheckCommand.Cancel();
        DownloadCommand.Cancel();
        RestartCommand.Cancel();
    }

    private async Task RunAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        if (busy)
            throw new InvalidOperationException("An update operation is already in progress.");
        busy = true;
        declined = null;
        NotifyCommands();
        try { await operation(); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = strings.GetString("UpdatesCanceled");
        }
        catch (OperationCanceledException)
        {
            Status = strings.GetString("UpdatesConnectionFailed");
        }
        catch (UpdateRestartRefusedException ex)
        {
            Status = strings.GetString(ex.Reason == UpdateRestartRefusalReason.NotReady
                ? "UpdatesRestartNotReady"
                : "UpdatesRestartRefused");
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or
            UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Status = Format("UpdatesFailed", ex.HResult);
        }
        finally { busy = false; NotifyCommands(); }
        if (declined is { } opener)
        {
            declined = null;
            ConsentDeclined?.Invoke(opener);
        }
    }

    private string Format(string key, object value) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), value);

    private void NotifyCommands()
    {
        OnPropertyChanged(nameof(IsBusy));
        CheckCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
    }

    private sealed class DownloadProgress(Action<int> report) : IProgress<int>, IDisposable
    {
        private readonly SynchronizationContext? context = SynchronizationContext.Current;
        private readonly object gate = new();
        private bool active = true;

        public void Report(int value)
        {
            if (context is null)
                Deliver(value);
            else
                context.Post(_ => Deliver(value), null);
        }

        private void Deliver(int value)
        {
            lock (gate)
            {
                if (active)
                    report(value);
            }
        }

        public void Dispose()
        {
            // Close and drain in-flight writes before publishing terminal state.
            // Queued UI callbacks and callbacks retained by an old download become inert.
            lock (gate)
                active = false;
        }
    }
}
