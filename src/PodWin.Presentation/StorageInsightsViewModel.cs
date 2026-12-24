using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The Storage card of the Environment page: what the PodWin session and each retained sandbox use on disk. Opening the
/// page measures, and <b>Measure again</b> measures anew. Measuring reads file sizes only, off the UI thread, and can be
/// canceled. A read that fails never turns into an empty list or a zero: the earlier sizes stay, with the reason.
/// </summary>
public sealed partial class StorageInsightsViewModel : ObservableObject, IDisposable
{
    private readonly StorageInsightsService service;
    private readonly IUiStrings strings;
    private readonly TimeProvider clock;
    private readonly StorageOperationGate gate;
    private readonly DiskCompactionService? compaction;
    private readonly PodWinChannelCapabilities channel;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? measuring;
    private bool canceledByPerson;
    private bool measureWhenFree;
    private BannerOrigin bannerOrigin;
    private volatile bool disposed;

    public StorageInsightsViewModel(
        StorageInsightsService service, IUiStrings strings, TimeProvider? timeProvider = null,
        StorageOperationGate? operationGate = null, DiskCompactionService? diskCompaction = null,
        PodWinChannelCapabilities? channelCapabilities = null)
    {
        this.service = service;
        this.strings = strings;
        clock = timeProvider ?? TimeProvider.System;
        gate = operationGate ?? new();
        compaction = diskCompaction;
        channel = channelCapabilities ?? PodWinChannelCapabilities.Store;
        gate.Changed += GateChanged;
        Outcome = new(strings);
    }

    /// <summary>The page's one result banner. It shows a failed or canceled measurement, and what a compaction did.</summary>
    public OutcomeBannerViewModel Outcome { get; }

    public ObservableCollection<StorageRowViewModel> Rows { get; } = [];

    /// <summary>The newest measurement that succeeded, or null before the first one.</summary>
    public StorageSnapshot? Snapshot { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MeasureCommand), nameof(CancelMeasureCommand))]
    public partial bool IsMeasuring { get; private set; }

    [ObservableProperty]
    public partial bool HasMeasurement { get; private set; }

    [ObservableProperty]
    public partial string MeasuredText { get; private set; } = "";

    [ObservableProperty]
    public partial string TotalText { get; private set; } = "";

    /// <summary>Says that no retained sandbox exists, or that the sandbox folder is unavailable. Empty when the list speaks.</summary>
    [ObservableProperty]
    public partial string SandboxNote { get; private set; } = "";

    public bool HasSandboxNote => SandboxNote.Length > 0;
    public bool ShowsNotMeasured => !HasMeasurement;
    public string NotMeasuredText => strings.GetString("StorageNotMeasuredYet");
    public string MeasuringText => strings.GetString("StorageMeasuring");

    /// <summary>Nothing else may read or change storage while one operation runs, on this page or on another one.</summary>
    public bool IsBusy => gate.IsBusy;

    /// <summary>Another storage operation runs, so Measure again is off, and the card says why.</summary>
    public bool IsWaitingForOther => gate.IsBusy && !IsMeasuring && !IsCompacting;
    public string WaitingText => strings.GetString("StorageBusyElsewhere");

    partial void OnIsMeasuringChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsWaitingForOther));
    }
    partial void OnHasMeasurementChanged(bool value) => OnPropertyChanged(nameof(ShowsNotMeasured));
    partial void OnSandboxNoteChanged(string value) => OnPropertyChanged(nameof(HasSandboxNote));

    private void GateChanged(object? sender, EventArgs args)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsWaitingForOther));
        MeasureCommand.NotifyCanExecuteChanged();
        CancelMeasureCommand.NotifyCanExecuteChanged();
        foreach (var row in Rows)
            row.NotifyCompaction();
        // A card that opened while another operation ran has measured nothing yet, so it measures once the gate is free.
        if (measureWhenFree && !gate.IsBusy && !disposed)
        {
            measureWhenFree = false;
            _ = MeasureAsync();
        }
    }

    /// <summary>Opening the page measures. The read starts nothing and opens no virtual disk.</summary>
    public Task ActivateAsync()
    {
        if (disposed || IsMeasuring)
            return Task.CompletedTask;
        if (gate.IsBusy)
        {
            measureWhenFree = true;
            return Task.CompletedTask;
        }
        return MeasureAsync();
    }

    /// <summary>Leaving the page ends a read that is still running, without a word.</summary>
    public void Deactivate()
    {
        measureWhenFree = false;
        canceledByPerson = false;
        CancelCurrent();
    }

    private bool CanMeasure() => !IsBusy && !disposed;

    [RelayCommand(CanExecute = nameof(CanMeasure))]
    public async Task MeasureAsync()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsBusy)
            return;
        using var hold = gate.TryEnter();
        if (hold is null)
            return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        measuring = request;
        canceledByPerson = false;
        IsMeasuring = true;
        try
        {
            Apply(await service.MeasureAsync(request.Token));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (canceledByPerson && !disposed)
                ShowBanner(OperationResult.Canceled, "StorageMeasureCanceledTitle",
                    strings.GetString(HasMeasurement ? "StorageMeasureCanceledStale" : "StorageMeasureCanceledNone"),
                    BannerOrigin.Measure);
        }
        catch (Exception ex) when (!disposed)
        {
            ShowBanner(OperationResult.Failed, "StorageReadFailedTitle",
                string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    strings.GetString(HasMeasurement ? "StorageReadFailedStale" : "StorageReadFailedNone"), ex.HResult),
                BannerOrigin.Measure);
        }
        finally
        {
            measuring = null;
            if (!disposed)
                IsMeasuring = false;
        }
    }

    private bool CanCancelMeasure() => IsMeasuring;

    [RelayCommand(CanExecute = nameof(CanCancelMeasure))]
    public void CancelMeasure()
    {
        canceledByPerson = true;
        CancelCurrent();
    }

    private void CancelCurrent()
    {
        try { measuring?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void Apply(StorageSnapshot result)
    {
        Snapshot = result;
        var items = result.Items.ToArray();
        var wanted = items.Select(StorageRowViewModel.KeyOf).ToHashSet(StringComparer.Ordinal);
        for (var index = Rows.Count - 1; index >= 0; index--)
            if (!wanted.Contains(Rows[index].Key))
                Rows.RemoveAt(index);
        for (var index = 0; index < items.Length; index++)
        {
            var key = StorageRowViewModel.KeyOf(items[index]);
            var row = Rows.FirstOrDefault(candidate => candidate.Key == key);
            if (row is null)
                Rows.Insert(index, row = new(strings, clock, items[index], this));
            row.Update(items[index]);
            var current = Rows.IndexOf(row);
            if (current != index)
                Rows.Move(current, index);
        }
        HasMeasurement = true;
        MeasuredText = StorageInsightsText.Measured(strings, result.MeasuredAt, clock.LocalTimeZone);
        TotalText = StorageInsightsText.Total(strings, result);
        SandboxNote = !result.SandboxStorageAvailable
            ? strings.GetString("StorageSandboxStorageUnavailable")
            : result.Sandboxes.IsDefaultOrEmpty ? strings.GetString("StorageSandboxesNone") : "";
        if (bannerOrigin == BannerOrigin.Measure)
        {
            Outcome.Dismiss();
            bannerOrigin = BannerOrigin.None;
        }
    }

    // Nothing in the session changes, so the result never asks for an inventory read: it speaks for itself.
    private void ShowBanner(OperationResult result, string titleKey, string detail, BannerOrigin origin)
    {
        bannerOrigin = origin;
        Outcome.Show(new(result, strings.GetString(titleKey), detail, NothingChanged: true), null);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        gate.Changed -= GateChanged;
        CancelCurrent();
        lifetime.Cancel();
        lifetime.Dispose();
    }

    private enum BannerOrigin { None, Measure, Compaction }
}

/// <summary>One line of the Storage card: the PodWin session, or one retained sandbox.</summary>
public sealed partial class StorageRowViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly TimeProvider clock;
    private readonly StorageInsightsViewModel? parent;

    internal StorageRowViewModel(
        IUiStrings strings, TimeProvider clock, StorageItem item, StorageInsightsViewModel? parent = null)
    {
        this.strings = strings;
        this.clock = clock;
        this.parent = parent;
        Key = KeyOf(item);
        Kind = item.Kind;
        Update(item);
    }

    public string Key { get; }
    public StorageItemKind Kind { get; }
    public StorageItem Item { get; private set; } = null!;

    /// <summary>Session for the PodWin session, the compact sandbox ID for a sandbox. It ends every automation ID of the row.</summary>
    public string AutomationSuffix => Kind == StorageItemKind.Session ? "Session" : Key;

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string SizeText { get; private set; } = "";

    [ObservableProperty]
    public partial string SizeName { get; private set; } = "";

    [ObservableProperty]
    public partial string Caption { get; private set; } = "";

    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    public bool HasCaption => Caption.Length > 0;
    public bool HasDetail => Detail.Length > 0;

    /// <summary>False when the size is unknown, so the page shows it in the unknown style and not as a measured value.</summary>
    public bool IsSizeKnown => Item.HasSize || Item.State == StorageItemState.NotPresent;
    public bool IsSizeUnknown => !IsSizeKnown;

    partial void OnCaptionChanged(string value) => OnPropertyChanged(nameof(HasCaption));
    partial void OnDetailChanged(string value) => OnPropertyChanged(nameof(HasDetail));

    internal static string KeyOf(StorageItem item) =>
        item.Kind == StorageItemKind.Session ? "session" : (item.SandboxId ?? Guid.Empty).ToString("N");

    internal void Update(StorageItem item)
    {
        Item = item;
        Title = StorageInsightsText.Title(strings, item);
        SizeText = StorageInsightsText.Size(strings, item);
        SizeName = StorageInsightsText.SizeName(strings, item);
        Caption = StorageInsightsText.Caption(strings, item, clock.LocalTimeZone);
        Detail = StorageInsightsText.Detail(strings, item);
        OnPropertyChanged(nameof(IsSizeKnown));
        OnPropertyChanged(nameof(IsSizeUnknown));
        NotifyCompaction();
    }

    /// <summary>
    /// Compaction is offered for a disk that was measured, never for a sandbox that was partly removed, and only on a PC
    /// where compaction has been proven. The checks run when the person asks, and they can still refuse.
    /// </summary>
    public bool OffersCompaction => parent is { CompactionIsOn: true } && Item.HasSize && !Item.IsPartial &&
        Item.AllocatedBytes > 0 && (Kind == StorageItemKind.Session || Item.SandboxId is not null);

    public DiskCompactionTarget CompactionTarget => Kind == StorageItemKind.Session
        ? DiskCompactionTarget.ForSession
        : DiskCompactionTarget.ForSandbox(Item.SandboxId ?? Guid.Empty);

    /// <summary>The accessible name of the button, which says which disk it compacts.</summary>
    public string CompactName => DiskCompactionText.Name(strings, CompactionTarget);

    private bool CanCompact() => OffersCompaction && parent is { IsBusy: false };

    [RelayCommand(CanExecute = nameof(CanCompact))]
    public Task CompactAsync() => parent is null ? Task.CompletedTask : parent.CompactAsync(this);

    internal void NotifyCompaction()
    {
        OnPropertyChanged(nameof(OffersCompaction));
        OnPropertyChanged(nameof(CompactName));
        CompactCommand.NotifyCanExecuteChanged();
    }

    public static string TitleAutomationId(string suffix) => "EnvironmentStorageTitle_" + suffix;
    public static string SizeAutomationId(string suffix) => "EnvironmentStorageSize_" + suffix;
    public static string CaptionAutomationId(string suffix) => "EnvironmentStorageCaption_" + suffix;
    public static string DetailAutomationId(string suffix) => "EnvironmentStorageDetail_" + suffix;
    public static string CompactAutomationId(string suffix) => "EnvironmentStorageCompact_" + suffix;
}
