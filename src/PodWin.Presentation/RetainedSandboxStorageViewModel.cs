using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public interface IRetainedStorageConfirmation
{
    Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token);
}
public enum RetainedStorageNoticeKind { None, Informational, Success, Warning, Error }

public sealed partial class RetainedSandboxStorageViewModel(
    RetainedSandboxStorageService service, ISandboxManager manager, IAgentSandboxDispatcher dispatcher,
    IUiStrings strings, PodWinChannelCapabilities channel, TimeProvider? timeProvider = null,
    StorageOperationGate? operationGate = null)
    : ObservableObject, IDisposable
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly StorageOperationGate gate = operationGate ?? new();
    private readonly CancellationTokenSource lifetime = new();
    private volatile CancellationTokenSource? activation;
    private CancellationTokenSource? operation;
    private IDisposable? gateHold;
    private RetainedSandboxStorageItemViewModel? operationItem;
    private NoticeOrigin noticeOrigin;
    private IRetainedStorageConfirmation? confirmation;
    private int pending, scheduled;
    private volatile bool disposed;

    public event Action<Guid>? OperationEnded;

    /// <summary>
    /// The notice was already open and another one replaced it, also when the text is the same, so people who listen
    /// must hear it. Opening the notice is announced by its bar itself.
    /// </summary>
    public event EventHandler? OpenNoticeChanged;
    public ObservableCollection<RetainedSandboxStorageItemViewModel> Items { get; } = [];
    [ObservableProperty] public partial bool IsAvailable { get; private set; } = service.IsAvailable;
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial bool IsBusy { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; private set; } = "";
    [ObservableProperty] public partial RetainedStorageNoticeKind NoticeKind { get; private set; }
    [ObservableProperty] public partial string SummaryText { get; private set; } = "";
    [ObservableProperty] public partial bool HasSummary { get; private set; }
    public bool HasItems => IsAvailable && Items.Count > 0;
    public bool HasNotice => Notice.Length > 0;
    /// <summary>True while this list or another storage operation, on any page, runs. Every command waits for it.</summary>
    public bool IsBlocked => IsBusy || gate.IsBusy;
    public string EmptyTitle { get; } = strings.GetString("AgentSandboxesRetainedEmptyTitle");
    public string EmptySubtitle { get; } = strings.GetString("AgentSandboxesRetainedEmptySubtitle");
    internal IUiStrings Strings => strings;
    internal PodWinChannelCapabilities Channel => channel;
    internal TimeZoneInfo LocalTimeZone => clock.LocalTimeZone;

    public void AttachConfirmation(IRetainedStorageConfirmation? value) => confirmation = value;
    public void Activate()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (activation is not null) return;
        activation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        manager.Changed += Changed;
        gate.Changed += GateChanged;
        Changed(this, EventArgs.Empty);
    }
    public void Deactivate()
    {
        var current = activation;
        if (current is null) return;
        activation = null; manager.Changed -= Changed; gate.Changed -= GateChanged;
        current.Cancel(); current.Dispose();
    }
    // Another page started or ended a storage operation: this list's commands follow it.
    private void GateChanged(object? sender, EventArgs args) => NotifyBlockedChanged();
    private void NotifyBlockedChanged()
    {
        OnPropertyChanged(nameof(IsBlocked));
        RefreshCommand.NotifyCanExecuteChanged();
        foreach (var item in Items) item.NotifyCommands();
        NotifySelectionCommands();
    }
    private void Changed(object? sender, EventArgs args)
    {
        if (activation is null || disposed) return;
        Interlocked.Exchange(ref pending, 1);
        Schedule();
    }
    private void Schedule()
    {
        if (Interlocked.CompareExchange(ref scheduled, 1, 0) != 0) return;
        if (dispatcher.TryEnqueue(RefreshLatest)) return;
        Interlocked.Exchange(ref scheduled, 0); Interlocked.Exchange(ref pending, 1);
    }
    private async void RefreshLatest()
    {
        var current = activation;
        try
        {
            if (current is null || disposed) return;
            Interlocked.Exchange(ref pending, 0);
            await RefreshCoreAsync(false, current.Token);
        }
        catch (OperationCanceledException) when (current?.IsCancellationRequested == true) { }
        finally
        {
            Interlocked.Exchange(ref scheduled, 0);
            if (Volatile.Read(ref pending) != 0 && activation is not null && !disposed) Schedule();
        }
    }
    private bool CanRefresh() => IsAvailable && !IsBlocked;
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public Task RefreshAsync(CancellationToken token) => RefreshCoreAsync(true, token);
    private async Task RefreshCoreAsync(bool clearNotice, CancellationToken token)
    {
        if (!IsAvailable)
        {
            if (clearNotice || !HasNotice)
                SetNotice(strings.GetString("AgentSandboxesRetainedUnavailable"),
                    RetainedStorageNoticeKind.Informational, NoticeOrigin.RefreshUnavailable);
            Items.Clear(); UpdateCollectionState(); return;
        }
        try
        {
            var snapshot = await service.ListAsync(token);
            token.ThrowIfCancellationRequested();
            await AgentSandboxConsent.OnDispatcherAsync(dispatcher, () =>
            {
                token.ThrowIfCancellationRequested(); ObjectDisposedException.ThrowIf(disposed, this);
                ReplaceItems(snapshot);
                if (clearNotice) ClearBatchResults();
                if (clearNotice || noticeOrigin == NoticeOrigin.RefreshReadFailure)
                    SetNotice("", RetainedStorageNoticeKind.None, NoticeOrigin.None);
                UpdateCollectionState(); return Task.FromResult(true);
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (!disposed)
        {
            await AgentSandboxConsent.OnDispatcherAsync(dispatcher, () =>
            {
                IsEmpty = false; OnPropertyChanged(nameof(HasItems));
                if (clearNotice || !HasNotice)
                    SetNotice(Format("AgentSandboxesRetainedReadFailed", ex.HResult),
                        RetainedStorageNoticeKind.Error, NoticeOrigin.RefreshReadFailure);
                return Task.FromResult(true);
            }, token);
        }
    }
    private void ReplaceItems(ImmutableArray<RetainedSandboxStorageEntry> entries)
    {
        var existing = Items.ToDictionary(item => item.Id);
        for (var index = Items.Count - 1; index >= 0; index--)
            if (!entries.Any(entry => entry.SandboxId == Items[index].Id)) Items.RemoveAt(index);
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (!existing.TryGetValue(entry.SandboxId, out var item)) Items.Insert(index, item = new(this, entry));
            item.Update(entry);
            var current = Items.IndexOf(item);
            if (current != index) Items.Move(current, index);
        }
    }
    private void UpdateCollectionState()
    {
        IsEmpty = IsAvailable && Items.Count == 0;
        OnPropertyChanged(nameof(HasItems));
        // The page binds the buttons before the first read, and a button keeps the answer of its command until the command
        // says that it changed. Select all follows what the list holds, so it is told whenever the list was read.
        NotifySelectionCommands();
        var measured = Items.Where(item => item.Entry.State is
            RetainedSandboxStorageState.Removable or RetainedSandboxStorageState.PartiallyRemoved &&
            item.Entry.AllocatedBytes.HasValue).ToArray();
        HasSummary = measured.Length > 0;
        SummaryText = HasSummary ? Format("AgentSandboxesRetainedSummary",
            RetainedSandboxStorageText.FormatSize(strings, measured.Sum(item => item.Entry.AllocatedBytes!.Value))) : "";
    }
    internal async Task RemoveAsync(RetainedSandboxStorageItemViewModel item)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsBlocked) return;
        if (item.Id == Guid.Empty)
        {
            SetNotice(RetainedSandboxStorageText.Refusal(strings, item.Id,
                RetainedSandboxRemovalRefusal.Unverifiable, null), NoticeOrigin.Operation); return;
        }
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operation = request; operationItem = item;
        var removing = false;
        SetBusy(true); item.SetPhase(RetainedSandboxRemovalPhase.Checking);
        try
        {
            var check = await service.CheckRemovalAsync(item.Id, request.Token);
            if (check.Refusal != RetainedSandboxRemovalRefusal.None || check.Entry is null)
            {
                SetNotice(RetainedSandboxStorageText.Refusal(strings, item.Id, check.Refusal, check.ErrorCode),
                    NoticeOrigin.Operation); return;
            }
            if (confirmation is null || !await confirmation.ConfirmAsync(
                RetainedSandboxStorageText.Consent(strings, channel, check.Entry, clock), request.Token))
            {
                SetNotice(strings.GetString("RetainedSandboxResultCanceled"),
                    RetainedStorageNoticeKind.Informational, NoticeOrigin.Operation);
                return;
            }
            var progress = new InlineProgress(phase =>
            {
                if (phase == RetainedSandboxRemovalPhase.Removing) Volatile.Write(ref removing, true);
                dispatcher.TryEnqueue(() => item.SetPhase(phase));
            });
            SetNotice(RetainedSandboxStorageText.Notice(strings,
                await service.RemoveConfirmedAsync(check.Entry, check.Entry, progress, request.Token)),
                NoticeOrigin.Operation);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!disposed) SetNotice(strings.GetString("RetainedSandboxResultCanceled"),
                RetainedStorageNoticeKind.Informational, NoticeOrigin.Operation);
        }
        catch (Exception ex) when (!disposed)
        {
            SetNotice(removing
                ? RetainedSandboxStorageText.Notice(strings, new(item.Id, RetainedSandboxRemovalOutcome.Incomplete,
                    RetainedSandboxRemovalRefusal.None, 0, null, ex.HResult))
                : (Format("RetainedSandboxCheckFailed", item.ShortIdText, ex.HResult),
                    RetainedStorageNoticeKind.Error), NoticeOrigin.Operation);
        }
        finally
        {
            try
            {
                if (!disposed)
                {
                    try { await RefreshCoreAsync(false, lifetime.Token); }
                    catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                }
            }
            finally
            {
                if (ReferenceEquals(operation, request)) { operation = null; operationItem = null; }
                if (!disposed)
                {
                    item.SetPhase(null); SetBusy(false);
                    OperationEnded?.Invoke(item.Id);
                }
            }
        }
    }
    internal void Cancel(RetainedSandboxStorageItemViewModel item)
    {
        if (ReferenceEquals(operationItem, item) && item.IsCancelable) operation?.Cancel();
    }
    public void CopyPath(RetainedSandboxStorageItemViewModel item, IClipboardTextWriter clipboard) =>
        ReportPathCopied(ClipboardCopy.TryCopy(clipboard, () => item.FolderText, ClipboardWriteOptions.Private));
    public void ReportPathCopied(bool copied) =>
        SetNotice(strings.GetString(copied ? "RetainedSandboxPathCopied" : "RetainedSandboxPathCopyFailed"),
            copied ? RetainedStorageNoticeKind.Success : RetainedStorageNoticeKind.Warning,
            NoticeOrigin.Operation);
    private void SetBusy(bool value)
    {
        if (value) gateHold ??= gate.TryEnter();
        else { gateHold?.Dispose(); gateHold = null; }
        IsBusy = value; OnPropertyChanged(nameof(IsBlocked)); RefreshCommand.NotifyCanExecuteChanged();
        foreach (var item in Items) item.NotifyCommands();
        NotifySelectionCommands();
    }
    private void SetNotice((string Text, RetainedStorageNoticeKind Kind) value, NoticeOrigin origin) =>
        SetNotice(value.Text, value.Kind, origin);
    private void SetNotice(string text, RetainedStorageNoticeKind kind, NoticeOrigin origin)
    {
        // The bar says its severity and message when it opens, so the severity comes first. A notice that replaces an
        // open one keeps the bar open and is said through OpenNoticeChanged, also when the text is the same, because the
        // bar never says it again by itself.
        var replaced = HasNotice && text.Length > 0;
        noticeOrigin = origin;
        NoticeKind = kind;
        Notice = text;
        if (replaced)
            OpenNoticeChanged?.Invoke(this, EventArgs.Empty);
    }
    private string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; operation?.Cancel(); lifetime.Cancel(); Deactivate(); lifetime.Dispose();
        gateHold?.Dispose(); gateHold = null;
    }
    private sealed class InlineProgress(Action<RetainedSandboxRemovalPhase> report) : IProgress<RetainedSandboxRemovalPhase>
    {
        public void Report(RetainedSandboxRemovalPhase value) => report(value);
    }
    private enum NoticeOrigin { None, RefreshUnavailable, RefreshReadFailure, Operation }
}

public sealed partial class RetainedSandboxStorageItemViewModel : ObservableObject
{
    private readonly RetainedSandboxStorageViewModel parent;
    internal RetainedSandboxStorageEntry Entry { get; private set; } = null!;
    public RetainedSandboxStorageItemViewModel(RetainedSandboxStorageViewModel parent, RetainedSandboxStorageEntry entry)
        { this.parent = parent; Update(entry); }
    public Guid Id { get; private set; }
    public string IdText => Id.ToString("D");
    public string ShortIdText => AgentSandboxItemViewModel.ShortId(Id);
    public string IdName => Format("AgentSandboxIdName", IdText);
    public string FolderText => RetainedSandboxStorageText.Folder(Channel.Channel, Id);
    public string FolderName => Format("RetainedSandboxFolderName", FolderText);
    public string StatusName => Format("RetainedSandboxStatusName", StatusText);
    public string RemoveName => Format("RetainedSandboxRemoveName", IdText);
    // The tag is the one visible sentence about what removal does; the help text repeats it so that it is read with the action.
    public string RemoveTag => Strings.GetString("RetainedSandboxRemoveTag");
    public string RemoveHelp => Format("RetainedSandboxRemoveHelp", RemoveTag);
    public string CancelName => Format("RetainedSandboxCancelName", IdText);
    public string CopyPathName => Format("RetainedSandboxCopyPathName", FolderText);
    [ObservableProperty] public partial string StatusText { get; private set; } = "";
    [ObservableProperty] public partial string Caption { get; private set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Detail)), NotifyPropertyChangedFor(nameof(HasDetail))]
    public partial string BaseDetail { get; private set; } = "";
    [ObservableProperty] public partial bool CanRemove { get; private set; }
    [ObservableProperty] public partial RetainedSandboxRemovalPhase? Phase { get; private set; }
    public string Detail => IsWorking ? PhaseText : BaseDetail;
    public bool HasDetail => Detail.Length > 0;
    public bool IsWorking => Phase.HasValue;
    public bool IsCancelable => Phase == RetainedSandboxRemovalPhase.Checking;
    public string PhaseText => Phase switch
    {
        RetainedSandboxRemovalPhase.Checking => Strings.GetString("RetainedSandboxPhaseChecking"),
        RetainedSandboxRemovalPhase.Removing => Strings.GetString("RetainedSandboxPhaseRemoving"),
        _ => ""
    };
    internal IUiStrings Strings => parent.Strings;
    internal PodWinChannelCapabilities Channel => parent.Channel;
    internal void Update(RetainedSandboxStorageEntry entry)
    {
        Entry = entry; Id = entry.SandboxId;
        StatusText = RetainedSandboxStorageText.Status(Strings, entry.State);
        Caption = RetainedSandboxStorageText.Caption(Strings, entry, parent.LocalTimeZone);
        BaseDetail = RetainedSandboxStorageText.Detail(Strings, entry);
        CanRemove = entry.State is RetainedSandboxStorageState.Removable or RetainedSandboxStorageState.PartiallyRemoved;
        ReconcileSelection();
        OnPropertyChanged(nameof(IdText)); OnPropertyChanged(nameof(ShortIdText)); OnPropertyChanged(nameof(FolderText));
        OnPropertyChanged(nameof(StatusName)); OnPropertyChanged(nameof(IdName)); OnPropertyChanged(nameof(FolderName));
        NotifyCommands();
    }
    internal void SetPhase(RetainedSandboxRemovalPhase? phase)
    {
        Phase = phase; OnPropertyChanged(nameof(Detail)); OnPropertyChanged(nameof(HasDetail));
        OnPropertyChanged(nameof(IsWorking)); OnPropertyChanged(nameof(IsCancelable)); OnPropertyChanged(nameof(PhaseText));
        NotifyCommands();
    }
    internal void NotifyCommands()
    {
        RemoveCommand.NotifyCanExecuteChanged(); CancelCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanSelect));
    }
    private bool CanExecuteRemove() => CanRemove && !parent.IsBlocked;
    private bool CanExecuteCancel() => IsCancelable;
    [RelayCommand(CanExecute = nameof(CanExecuteRemove))]
    private Task RemoveAsync() => parent.RemoveAsync(this);
    [RelayCommand(CanExecute = nameof(CanExecuteCancel))]
    private void Cancel() => parent.Cancel(this);
    private string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Strings.GetString(key), values);
    public static string StatusAutomationId(Guid id) => "RetainedSandboxStatus_" + id.ToString("N");
    public static string RemoveAutomationId(Guid id) => "RetainedSandboxRemove_" + id.ToString("N");
    public static string RemoveTagAutomationId(Guid id) => "RetainedSandboxRemoveTag_" + id.ToString("N");
    public static string CancelAutomationId(Guid id) => "RetainedSandboxCancel_" + id.ToString("N");
    public static string CopyPathAutomationId(Guid id) => "RetainedSandboxCopyPath_" + id.ToString("N");
    public static string FolderAutomationId(Guid id) => "RetainedSandboxFolder_" + id.ToString("N");
    public static string DetailAutomationId(Guid id) => "RetainedSandboxDetail_" + id.ToString("N");
}
