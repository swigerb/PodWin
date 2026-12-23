using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Globalization;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public sealed partial class AgentSandboxesViewModel(
    ISandboxManager manager, AgentSandboxConsent consent, IAgentMcpController controller,
    IAgentSandboxDialogs dialogs, IAgentSandboxDispatcher dispatcher, SettingsViewModel settings,
    IUiStrings strings, PodWinChannelCapabilities channelCapabilities,
    TimeProvider? timeProvider = null, RetainedSandboxStorageViewModel? retainedStorage = null,
    SandboxDestinationsViewModel? destinations = null)
    : ObservableObject, IDisposable
{
    // TTL badges have minute granularity but derive from the deadline, so a one-second tick keeps them current.
    public static readonly TimeSpan TtlTickInterval = TimeSpan.FromSeconds(1);

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private ITimer? ttlTimer;
    private int ttlTickQueued;
    private volatile CancellationTokenSource? activation;
    private int pending;
    private int scheduled;
    private volatile bool disposed;
    private CancellationTokenSource? enabling;
    private volatile bool enablePending;
    private Task priorRequest = Task.CompletedTask;
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private long lastProjectedCreateFailureRevision;
    private bool awaitingActivationRefresh;
    private bool createFailureVisible;

    internal IUiStrings Strings => strings;
    internal DateTimeOffset Now => clock.GetUtcNow();
    internal TimeZoneInfo LocalTimeZone => clock.LocalTimeZone;
    public RetainedSandboxStorageViewModel? RetainedStorage => retainedStorage;
    public SandboxDestinationsViewModel? Destinations => destinations;
    public bool HasRetainedStorage => RetainedStorage is not null;
    public string ScopeCaption { get; } = strings.GetString("AgentSandboxesScopeCaption");
    // The qualifier stays visible in the page caption and is repeated in the scope flyout for context.
    public string PolicyQualifier { get; } = strings.GetString("AgentSandboxQualifier");

    public ObservableCollection<AgentSandboxItemViewModel> Items { get; } = [];
    [ObservableProperty]
    public partial string Notice { get; private set; } = strings.GetString("AgentSandboxesNoSnapshot");
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastAction))]
    public partial string LastAction { get; private set; } = "";
    public bool HasLastAction => !string.IsNullOrEmpty(LastAction);
    [ObservableProperty]
    public partial string LastActionTitle { get; private set; } = "";
    [ObservableProperty]
    public partial string LastActionErrorDetail { get; private set; } = "";
    public bool HasLastActionError => LastActionErrorDetail.Length > 0;

    /// <summary>
    /// The action result was already open and another one replaced it, also when the text is the same, so people who
    /// listen must hear it. Opening the result is announced by its bar itself.
    /// </summary>
    public event EventHandler? OpenResultChanged;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListVisible))]
    [NotifyPropertyChangedFor(nameof(IsNoticeVisible))]
    [NotifyPropertyChangedFor(nameof(IsNoticeCaptionVisible))]
    [NotifyPropertyChangedFor(nameof(IsStaleNoticeVisible))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    public partial bool IsEmpty { get; private set; }
    public bool IsListVisible => !IsEmpty;
    // The empty state already says "no sandboxes"; the notice stays for cached, stale, and error results.
    public bool IsNoticeVisible => !IsEmpty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(EmptyStateLinkText))]
    [NotifyPropertyChangedFor(nameof(IsEnableActionVisible))]
    [NotifyPropertyChangedFor(nameof(IsDisableActionVisible))]
    [NotifyPropertyChangedFor(nameof(IsStatusInfoVisible))]
    [NotifyPropertyChangedFor(nameof(McpBadgeText))]
    [NotifyPropertyChangedFor(nameof(McpStateTitle))]
    [NotifyPropertyChangedFor(nameof(HostStatus))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    public partial RuntimeAvailability RuntimeAvailability { get; set; }
    public string EmptyStateTitle => RuntimeAvailability != RuntimeAvailability.Available
        ? RuntimeAvailabilityText.EmptyTitle(strings, RuntimeAvailability)
        : strings.GetString("AgentSandboxesEmptyTitle");
    public string EmptyStateSubtitle => RuntimeAvailability != RuntimeAvailability.Available
        ? RuntimeAvailabilityText.EmptySubtitle(strings, RuntimeAvailability)
        : strings.GetString(McpState switch
        {
            AgentMcpState.Serving => "AgentSandboxesEmptySubtitleServing",
            AgentMcpState.Disabled => "AgentSandboxesEmptySubtitleDisabled",
            _ => "AgentSandboxesEmptySubtitle"
        });
    public string EmptyStateLinkText => RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc
        ? RuntimeAvailabilityText.GuideLink(strings, RuntimeAvailability)
        : strings.GetString("AgentSandboxesMcpSetupGuideLink");
    public string McpSetupGuideLinkText => EmptyStateLinkText;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoticeCaptionVisible))]
    [NotifyPropertyChangedFor(nameof(IsStaleNoticeVisible))]
    public partial bool IsStale { get; private set; }
    public bool IsNoticeCaptionVisible => IsNoticeVisible && !IsStale;
    public bool IsStaleNoticeVisible => IsNoticeVisible && IsStale;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(McpBadgeText))]
    public partial bool IsMcpEnabled { get; private set; }
    public string McpBadgeText => RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc
        ? strings.GetString("AgentSandboxesMcpBadgeUnavailable")
        : strings.GetString(McpState switch
    {
        AgentMcpState.Serving => "AgentSandboxesMcpBadgeOn",
        AgentMcpState.Unavailable => "AgentSandboxesMcpBadgeUnavailable",
        _ => "AgentSandboxesMcpBadgeOff"
    });
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    public partial bool IsSessionConnected { get; set; }
    public EmptyStateActionKind EmptyStateAction => RuntimeAvailability == RuntimeAvailability.Available
        ? EmptyStateActionKind.None
        : EmptyStateActionKind.Unavailable;
    public bool IsEmptyStateVisible =>
        IsEmpty && RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc;
    // A pending enable keeps the single action as Disable so the request can still be canceled.
    public bool IsEnableActionVisible => RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc &&
        channelCapabilities.SupportsMcp && !IsMcpEnabled;
    public bool IsDisableActionVisible => RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc &&
        channelCapabilities.SupportsMcp && IsMcpEnabled;
    public string EnableActionText => strings.GetString(enablePending
        ? "AgentSandboxesEnabling" : "AgentSandboxesEnableActionText");
    public string EnableActionName => strings.GetString(enablePending
        ? "AgentSandboxesEnablingName" : "AgentSandboxesEnableActionName");
    public string EnableActionAccessKey => strings.GetString("AgentSandboxesEnableAccessKey");
    [ObservableProperty]
    public partial string HostStatus { get; private set; } = strings.GetString(
        channelCapabilities.SupportsMcp
            ? "AgentSandboxesListenerDisabled"
            : "AgentSandboxesListenerUnavailable");
    [ObservableProperty]
    public partial string ClientConfiguration { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusInfoVisible))]
    [NotifyPropertyChangedFor(nameof(McpBadgeText))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    public partial AgentMcpState McpState { get; private set; } = channelCapabilities.SupportsMcp
        ? AgentMcpState.Disabled
        : AgentMcpState.Unavailable;
    // Off and Serving are communicated by the badge; the bar is only for a listener that is unavailable.
    public bool IsStatusInfoVisible =>
        RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc &&
        McpState == AgentMcpState.Unavailable;
    [ObservableProperty]
    public partial string McpStateTitle { get; private set; } = AgentMcpText.StateTitle(
        strings,
        channelCapabilities.SupportsMcp ? AgentMcpState.Disabled : AgentMcpState.Unavailable);
    [ObservableProperty]
    public partial bool HasClientConfiguration { get; private set; }
    [ObservableProperty]
    public partial string McpEndpointPreview { get; private set; } = "";
    [ObservableProperty]
    public partial bool HasMcpEndpointPreview { get; private set; }
    [ObservableProperty]
    public partial bool ShowRawClientConfiguration { get; set; }

    public void Activate()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (activation is not null)
            return;
        activation = new();
        awaitingActivationRefresh = true;
        consent.Session.CreateFailureChanged += CreateFailureChanged;
        manager.Changed += Changed;
        controller.Changed += Changed;
        // Rows kept from an earlier activation must never show a stale remaining time.
        RefreshTtl();
        ttlTimer = clock.CreateTimer(OnTtlTick, null, TtlTickInterval, TtlTickInterval);
        RetainedStorage?.Activate();
        Changed(this, EventArgs.Empty);
    }

    public void Deactivate()
    {
        if (activation is null)
            return;
        manager.Changed -= Changed;
        controller.Changed -= Changed;
        consent.Session.CreateFailureChanged -= CreateFailureChanged;
        awaitingActivationRefresh = false;
        ClearCreateFailure();
        RetainedStorage?.Deactivate();
        ttlTimer?.Dispose();
        ttlTimer = null;
        var previous = activation;
        activation = null;
        previous?.Cancel();
        previous?.Dispose();
    }

    // The timer fires on a pool thread; the badge update itself is marshalled to the dispatcher.
    private void OnTtlTick(object? state)
    {
        if (activation is null || disposed || Interlocked.CompareExchange(ref ttlTickQueued, 1, 0) != 0)
            return;
        if (!dispatcher.TryEnqueue(() =>
        {
            Interlocked.Exchange(ref ttlTickQueued, 0);
            RefreshTtl();
        }))
            Interlocked.Exchange(ref ttlTickQueued, 0);
    }

    internal void RefreshTtl()
    {
        if (activation is null || disposed)
            return;
        var now = clock.GetUtcNow();
        foreach (var item in Items)
            item.UpdateRemaining(now);
    }

    public void ReportIdCopied(bool copied) => SetLastAction(
        strings.GetString(copied ? "AgentSandboxesIdCopied" : "AgentSandboxesIdCopyFailed"));

    public void ReportContainerIdCopied(bool copied) => SetLastAction(
        strings.GetString(copied ? "AgentSandboxesContainerIdCopied" : "AgentSandboxesIdCopyFailed"));

    private void Changed(object? sender, EventArgs args)
    {
        if (activation is null || disposed)
            return;
        Interlocked.Exchange(ref pending, 1);
        Schedule();
    }

    private void Schedule()
    {
        if (Interlocked.CompareExchange(ref scheduled, 1, 0) != 0)
            return;
        if (!dispatcher.TryEnqueue(RefreshLatest))
        {
            Interlocked.Exchange(ref scheduled, 0);
            // No UI thread is available; preserve the last snapshot for the next activation.
            Interlocked.Exchange(ref pending, 1);
        }
    }

    private void CreateFailureChanged(object? sender, EventArgs args)
    {
        if (activation is null || disposed)
            return;
        dispatcher.TryEnqueue(ProjectCreateFailure);
    }

    private void ProjectCreateFailure()
    {
        if (activation is null || disposed || awaitingActivationRefresh)
            return;
        var revision = consent.Session.CreateFailureRevision;
        if (Items.Count != 0)
        {
            lastProjectedCreateFailureRevision = Math.Max(lastProjectedCreateFailureRevision, revision);
            ClearCreateFailure();
            return;
        }
        if (revision <= lastProjectedCreateFailureRevision)
            return;
        lastProjectedCreateFailureRevision = revision;
        ShowLastAction(
            strings.GetString("AgentSandboxesCreateFailed"), strings.GetString("AgentSandboxesActionTitle"),
            CreateFailureDetail(consent.Session.CreateFailureCause), isCreateFailure: true);
    }

    // A cause the user can fix comes first, then the standing fact that no sandbox was added.
    private string CreateFailureDetail(WslcSdkFailure cause) =>
        WslcSdkFailureText.MessageKey(cause) is { } key
            ? string.Concat(strings.GetString(key), " ", strings.GetString("AgentSandboxesCreateFailedDetail"))
            : strings.GetString("AgentSandboxesCreateFailedDetail");

    private async void RefreshLatest()
    {
        var current = activation;
        try
        {
            if (current is null || disposed)
                return;
            Interlocked.Exchange(ref pending, 0);
            await RefreshAsync(current.Token);
        }
        catch (OperationCanceledException) when (current is null || current.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!disposed && ReferenceEquals(current, activation))
            {
                IsStale = true;
                IsEmpty = false;
                Notice = Format("AgentSandboxesDispatchFailed", ex.HResult);
            }
        }
        finally
        {
            Interlocked.Exchange(ref scheduled, 0);
            if (Volatile.Read(ref pending) != 0 && activation is not null && !disposed)
                Schedule();
        }
    }

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken token)
    {
        await refreshGate.WaitAsync(token);
        try
        {
            var snapshot = await manager.ListAsync(token);
            token.ThrowIfCancellationRequested();
            await AgentSandboxConsent.OnDispatcherAsync(dispatcher, () =>
            {
                token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(disposed, this);
                for (var index = Items.Count - 1; index >= 0; index--)
                    if (!snapshot.Any(item => item.Id == Items[index].Id && item.ContainerId == Items[index].ContainerId))
                        Items.RemoveAt(index);
                foreach (var item in snapshot)
                {
                    var activity = manager as ISandboxActivitySource;
                    var busy = activity?.IsExecuting(item.Id);
                    var config = activity?.GetConfiguration(item.Id);
                    var outputBytesUsed = activity?.GetOutputBytesUsed(item.Id);
                    var networkStatus = activity?.GetNetworkStatus(item.Id);
                    var row = Items.SingleOrDefault(existing => existing.Id == item.Id);
                    if (row is null)
                        Items.Add(new(item, busy, config, this, outputBytesUsed, networkStatus));
                    else
                        row.Update(item, busy, config, outputBytesUsed, networkStatus);
                }
                IsStale = false;
                IsEmpty = Items.Count == 0;
                Notice = strings.GetString(Items.Count == 0 ? "AgentSandboxesEmpty" : "AgentSandboxesCached");
                awaitingActivationRefresh = false;
                ProjectCreateFailure();
                UpdateHost();
                return Task.FromResult(true);
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (!disposed)
        {
            await AgentSandboxConsent.OnDispatcherAsync(dispatcher, () =>
            {
                IsStale = true;
                IsEmpty = false;
                Notice = Format("AgentSandboxesRefreshFailed", ex.HResult);
                awaitingActivationRefresh = false;
                ProjectCreateFailure();
                UpdateHost();
                return Task.FromResult(true);
            }, token);
        }
        finally { refreshGate.Release(); }
    }

    public async Task KillAsync(Guid sandboxId, CancellationToken token)
    {
        if (Items.Any(item => item.Id == sandboxId && item.State == SandboxState.Stopping.ToString()))
        {
            SetLastAction(strings.GetString("AgentSandboxesStopAlreadyStopping"));
            return;
        }
        try
        {
            await consent.KillFromUserActionAsync(manager, sandboxId, token);
            SetLastAction(strings.GetString("AgentSandboxesStopRequested"));
        }
        catch (Exception ex)
        {
            if (ex is OperationCanceledException)
                SetLastAction(strings.GetString("AgentSandboxesStopCanceled"));
            else
                SetStopFailure(ex.HResult);
        }
        if (!token.IsCancellationRequested)
            await RefreshAsync(token);
    }

    public async Task SetMcpEnabledAsync(bool enabled, CancellationToken token)
    {
        if (!channelCapabilities.SupportsMcp)
        {
            SetLastAction(strings.GetString("AgentSandboxesListenerUnavailable"));
            return;
        }
        enabling?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        enabling = request;
        token = request.Token;
        // Requests run one at a time so an older request cannot overwrite the newest one's save or status.
        var prior = priorRequest;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        priorRequest = completion.Task;
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            enablePending = enabled;
            NotifyCommands();
            await prior.WaitAsync(token);
            await settings.LoadAsync(token);
            if (enabled)
            {
                if (!await AgentSandboxConsent.OnDispatcherAsync(dispatcher, () => dialogs.ConfirmEnableAsync(token), token))
                {
                    SetLastAction(strings.GetString("AgentSandboxesListenerNotAuthorized"));
                    return;
                }
                token.ThrowIfCancellationRequested();
                await controller.EnableAsync(() => settings.CurrentAgentSandboxes, token);
            }
            else
                await controller.DisableAsync(token);
            var current = settings.CurrentAgentSandboxes;
            await settings.SetAgentSandboxSettingsAsync(new(enabled, current.NetworkPolicy, current.Limits,
                current.CpuCount, current.MemorySizeInMB), token);
            UpdateHost();
            SetLastAction(settings.Notice ?? strings.GetString("AgentSandboxesPreferenceSaved"));
        }
        catch (Exception ex)
        {
            SetLastAction(ex is OperationCanceledException ? strings.GetString("AgentSandboxesListenerCanceled") :
                Format("AgentSandboxesListenerFailed", ex.HResult));
        }
        finally
        {
            if (ReferenceEquals(enabling, request))
            {
                enabling = null;
                enablePending = false;
            }
            try
            {
                UpdateHost();
            }
            finally
            {
                // A canceled waiter must not release its successor while the prior request is still running.
                if (prior.IsCompleted)
                    completion.TrySetResult();
                else
                    _ = prior.ContinueWith(static (_, state) => ((TaskCompletionSource)state!).TrySetResult(),
                        completion, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
            }
        }
    }

    // Enable follows this launch's listener, never the saved preference.
    private bool CanEnable() => RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc &&
        channelCapabilities.SupportsMcp && !controller.IsEnabled && !enablePending;
    // Disable can stop the listener, cancel a pending enable, or clear a saved preference; an unloaded preference is unknown.
    private bool CanDisable() => RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc &&
        channelCapabilities.SupportsMcp &&
        (controller.IsEnabled || enablePending || !settings.IsLoaded || settings.CurrentAgentSandboxes.Enabled);

    private void NotifyCommands()
    {
        EnableCommand.NotifyCanExecuteChanged();
        DisableCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsEnableActionVisible));
        OnPropertyChanged(nameof(IsDisableActionVisible));
        OnPropertyChanged(nameof(EnableActionText));
        OnPropertyChanged(nameof(EnableActionName));
    }

    [RelayCommand(CanExecute = nameof(CanEnable))]
    private Task EnableAsync(CancellationToken token) => SetMcpEnabledAsync(true, token);
    [RelayCommand(CanExecute = nameof(CanDisable))]
    private Task DisableAsync(CancellationToken token) => SetMcpEnabledAsync(false, token);

    private void UpdateHost()
    {
        IsMcpEnabled = controller.IsEnabled;
        HostStatus = RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc
            ? strings.GetString("AgentSandboxesRuntimeUnavailableMessage")
            : controller.Status;
        ClientConfiguration = controller.ClientConfiguration;
        McpState = controller.State;
        HasClientConfiguration = McpState == AgentMcpState.Serving && !string.IsNullOrEmpty(ClientConfiguration);
        UpdateClientConfigurationPreview();
        McpStateTitle = RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc
            ? strings.GetString("AgentSandboxesRuntimeUnavailableTitle")
            : AgentMcpText.StateTitle(strings, McpState);
        NotifyCommands();
    }

    partial void OnShowRawClientConfigurationChanged(bool value) => UpdateClientConfigurationPreview();

    private void UpdateClientConfigurationPreview()
    {
        McpEndpointPreview = HasClientConfiguration
            ? ShowRawClientConfiguration
                ? BuildEndpointPreview(ClientConfiguration)
                : ValidateClientConfiguration(ClientConfiguration)
                    ? ClientConfiguration
                    : ""
            : "";
        HasMcpEndpointPreview = McpEndpointPreview.Length > 0;
    }

    partial void OnRuntimeAvailabilityChanged(RuntimeAvailability value)
    {
        if (value == RuntimeAvailability.UnavailableOnThisPc)
        {
            HostStatus = strings.GetString("AgentSandboxesRuntimeUnavailableMessage");
            McpStateTitle = strings.GetString("AgentSandboxesRuntimeUnavailableTitle");
            NotifyCommands();
        }
        else if (controller is not null)
        {
            UpdateHost();
        }
    }

    private static string BuildEndpointPreview(string configuration)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(configuration);
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object
                || !root.TryGetProperty("command", out var command)
                || command.ValueKind != System.Text.Json.JsonValueKind.String)
                return "";
            var parts = new List<string> { command.GetString() ?? "" };
            if (root.TryGetProperty("args", out var args) && args.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var arg in args.EnumerateArray())
                    if (arg.ValueKind == System.Text.Json.JsonValueKind.String)
                        parts.Add(arg.GetString() ?? "");
            return string.Join(' ', parts.Where(part => part.Length > 0)).ReplaceLineEndings(" ");
        }
        catch (System.Text.Json.JsonException)
        {
            return "";
        }
    }

    private static bool ValidateClientConfiguration(string configuration)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(configuration);
            var root = document.RootElement;
            return root.ValueKind == System.Text.Json.JsonValueKind.Object &&
                root.TryGetProperty("command", out var command) &&
                command.ValueKind == System.Text.Json.JsonValueKind.String &&
                root.TryGetProperty("args", out var args) &&
                args.ValueKind == System.Text.Json.JsonValueKind.Array &&
                args.EnumerateArray().All(argument => argument.ValueKind == System.Text.Json.JsonValueKind.String);
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private void SetLastAction(string text) =>
        ShowLastAction(text, strings.GetString("AgentSandboxesActionTitle"), "");

    private void SetStopFailure(int hresult) =>
        ShowLastAction(
            strings.GetString("AgentSandboxesStopFailed"), strings.GetString("AgentSandboxesStopFailedTitle"),
            Format("AgentSandboxesStopFailedDetail", hresult));

    // The bar says its severity, title and message when it opens, so the message comes last and the bar opens with
    // everything in place. A result that replaces an open one is said through OpenResultChanged, also when the text is
    // the same, because the bar never says it again by itself.
    private void ShowLastAction(string text, string title, string detail, bool isCreateFailure = false)
    {
        var wasOpen = HasLastAction;
        createFailureVisible = isCreateFailure;
        LastActionTitle = title;
        LastActionErrorDetail = detail;
        OnPropertyChanged(nameof(HasLastActionError));
        LastAction = text;
        if (wasOpen)
            OpenResultChanged?.Invoke(this, EventArgs.Empty);
    }

    private string Format(string key, int hresult) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), hresult);

    private void ClearCreateFailure()
    {
        if (!createFailureVisible)
            return;
        createFailureVisible = false;
        LastAction = "";
        LastActionTitle = "";
        LastActionErrorDetail = "";
        OnPropertyChanged(nameof(HasLastActionError));
    }

    public void Dispose()
    {
        disposed = true;
        enabling?.Cancel();
        Deactivate();
        RetainedStorage?.Dispose();
    }
}
