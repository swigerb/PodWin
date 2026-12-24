using System.Globalization;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class StorageInsightsViewModelTests
{
    private static readonly TimeZoneInfo zone =
        TimeZoneInfo.CreateCustomTimeZone("podwin-storage-test", new(2, 0, 0), "+02:00", "+02:00");
    private static readonly DateTimeOffset measuredAt = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

    private sealed class Harness : IDisposable
    {
        public StorageFakeMeter Meter { get; } = new();
        public StorageFakeStore Store { get; } = new();
        public StorageFakeManager Manager { get; } = new();
        public StorageFakeRunner Runner { get; } = new();
        public StorageOperationGate Gate { get; } = new();
        public StorageInsightsViewModel View { get; }

        public Harness(IUiStrings? strings = null)
        {
            var sandboxes = new RetainedSandboxStorageService(
                Store, Manager, new WslcClient(Runner), new StorageFakePrerequisites());
            View = new(new StorageInsightsService(Meter, sandboxes, new ZoneClock(measuredAt)),
                strings ?? LocalizationTests.English, new ZoneClock(measuredAt), Gate);
        }

        public void Dispose() => View.Dispose();
    }

    private sealed class ZoneClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private static string Local(DateTimeOffset value) =>
        value.ToOffset(zone.BaseUtcOffset).ToString("g", CultureInfo.CurrentCulture);

    [Fact]
    public async Task OpeningThePageMeasuresAndShowsTheSessionEachSandboxTheTotalAndTheTime()
    {
        using var h = new Harness();
        h.Meter.Item = StorageFakeMeter.Measured(5_368_709_120);
        h.Store.Entries =
        [
            StorageEntries.Removable(StorageEntries.Id(1), 3_221_225_472, new DateTimeOffset(2026, 11, 20, 15, 30, 0, TimeSpan.Zero)),
            StorageEntries.Removable(StorageEntries.Id(2), 1_048_576)
        ];

        await h.View.ActivateAsync();

        Assert.Equal(["PodWin session", "Sandbox 00000001", "Sandbox 00000002"], h.View.Rows.Select(row => row.Title));
        Assert.Equal(["5.00 GB", "3.00 GB", "1.00 MB"], h.View.Rows.Select(row => row.SizeText));
        Assert.Equal("Total 8.00 GB", h.View.TotalText);
        Assert.Equal("Measured " + Local(measuredAt), h.View.MeasuredText);
        Assert.True(h.View.HasMeasurement);
        Assert.False(h.View.ShowsNotMeasured);
        Assert.False(h.View.IsMeasuring);
        Assert.False(h.View.Outcome.IsOpen);
        Assert.Equal("Last used " + Local(new DateTimeOffset(2026, 11, 20, 15, 30, 0, TimeSpan.Zero)),
            h.View.Rows[1].Caption);
        Assert.Equal("session", h.View.Rows[0].Key);
        Assert.Equal("Session", h.View.Rows[0].AutomationSuffix);
        Assert.Equal(StorageEntries.Id(1).ToString("N"), h.View.Rows[1].AutomationSuffix);
        Assert.Equal("EnvironmentStorageSize_Session", StorageRowViewModel.SizeAutomationId(h.View.Rows[0].AutomationSuffix));
    }

    [Fact]
    public async Task ReadingStartsNothingAndTheCardNeverAsksWslc()
    {
        using var h = new Harness();
        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1))];

        await h.View.ActivateAsync();
        await h.View.MeasureAsync();

        Assert.Equal(0, h.Runner.Calls);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal(2, h.Meter.Calls);
    }

    [Fact]
    public async Task MeasureAgainIsOffWhileAReadRunsAndAnotherOpenDoesNotStartASecondRead()
    {
        using var h = new Harness();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Meter.Action = _ =>
        {
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            return StorageFakeMeter.Measured(10);
        };
        var changes = 0;
        h.View.MeasureCommand.CanExecuteChanged += (_, _) => changes++;

        Assert.True(h.View.MeasureCommand.CanExecute(null));
        Assert.False(h.View.CancelMeasureCommand.CanExecute(null));
        var read = h.View.ActivateAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(h.View.IsMeasuring);
        Assert.True(h.View.IsBusy);
        Assert.False(h.View.MeasureCommand.CanExecute(null));
        Assert.True(h.View.CancelMeasureCommand.CanExecute(null));
        await h.View.ActivateAsync();
        await h.View.MeasureAsync();
        Assert.Equal(1, h.Meter.Calls);

        release.SetResult();
        await read.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.View.IsMeasuring);
        Assert.True(h.View.MeasureCommand.CanExecute(null));
        Assert.False(h.View.CancelMeasureCommand.CanExecute(null));
        Assert.True(changes >= 2);
        Assert.Equal(1, h.Meter.Calls);
    }

    [Fact]
    public async Task AnotherStorageOperationTurnsMeasureAgainOffAndTheCardSaysWhy()
    {
        using var h = new Harness();
        await h.View.ActivateAsync();
        Assert.False(h.View.IsWaitingForOther);
        List<string?> changes = [];
        h.View.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        var hold = h.Gate.TryEnter();

        Assert.NotNull(hold);
        Assert.True(h.View.IsBusy);
        Assert.True(h.View.IsWaitingForOther);
        Assert.False(h.View.MeasureCommand.CanExecute(null));
        Assert.Equal("Another storage operation is running. Measure again is off until it ends.", h.View.WaitingText);
        Assert.Contains(nameof(StorageInsightsViewModel.IsWaitingForOther), changes);
        await h.View.MeasureAsync();
        Assert.Equal(1, h.Meter.Calls);

        hold.Dispose();

        Assert.False(h.View.IsBusy);
        Assert.False(h.View.IsWaitingForOther);
        Assert.True(h.View.MeasureCommand.CanExecute(null));
    }

    [Fact]
    public async Task ACardThatOpenedWhileAnotherOperationRanMeasuresOnceTheGateIsFreeAndNeverLoops()
    {
        using var h = new Harness();
        var hold = h.Gate.TryEnter();

        await h.View.ActivateAsync();
        Assert.Equal(0, h.Meter.Calls);
        Assert.False(h.View.HasMeasurement);

        hold!.Dispose();
        // The state that the person sees, not the call that the meter counted: the measurement ends after that call.
        await StorageTestWait.UntilAsync(
            () => !h.View.IsMeasuring && h.View.HasMeasurement && !h.Gate.IsBusy, "the card measured once and freed the gate");

        Assert.Equal(1, h.Meter.Calls);
        Assert.True(h.View.HasMeasurement);
        Assert.False(h.Gate.IsBusy);
        await Task.Delay(200);
        Assert.Equal(1, h.Meter.Calls);
    }

    [Fact]
    public async Task LeavingTheCardWhileItWaitsForAnotherOperationCancelsTheLaterMeasurement()
    {
        using var h = new Harness();
        var hold = h.Gate.TryEnter();
        await h.View.ActivateAsync();

        h.View.Deactivate();
        hold!.Dispose();
        await Task.Delay(300);

        Assert.Equal(0, h.Meter.Calls);
    }

    [Fact]
    public async Task AMeasurementHoldsTheGateSoNoRemovalCanStartOnAnotherPage()
    {
        using var h = new Harness();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Meter.Action = _ =>
        {
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            return StorageFakeMeter.Measured(10);
        };

        var read = h.View.ActivateAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(h.Gate.IsBusy);
        Assert.Null(h.Gate.TryEnter());
        Assert.False(h.View.IsWaitingForOther);

        release.SetResult();
        await read.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.Gate.IsBusy);
    }

    [Fact]
    public async Task CancelingARunningReadSaysSoAndKeepsTheEarlierSizes()
    {
        using var h = new Harness();
        await h.View.ActivateAsync();
        var earlier = h.View.MeasuredText;
        var rows = h.View.Rows.ToArray();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Meter.Action = token =>
        {
            entered.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return StorageFakeMeter.Measured(1);
        };

        var read = h.View.MeasureAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        h.View.CancelMeasureCommand.Execute(null);
        await read.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.View.IsMeasuring);
        Assert.True(h.View.Outcome.IsOpen);
        Assert.Equal("Measuring canceled", h.View.Outcome.Title);
        Assert.Equal("Nothing was changed. The sizes below are from the earlier measurement.", h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Warning, h.View.Outcome.Severity);
        Assert.False(h.View.Outcome.OffersRefresh);
        Assert.Equal(earlier, h.View.MeasuredText);
        Assert.Equal(rows, h.View.Rows);
        Assert.True(h.View.MeasureCommand.CanExecute(null));
    }

    [Fact]
    public async Task LeavingThePageEndsARunningReadWithoutAWord()
    {
        using var h = new Harness();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Meter.Action = token =>
        {
            entered.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return StorageFakeMeter.Measured(1);
        };

        var read = h.View.ActivateAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        h.View.Deactivate();
        await read.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.View.IsMeasuring);
        Assert.False(h.View.Outcome.IsOpen);
        Assert.False(h.View.HasMeasurement);
        Assert.Empty(h.View.Rows);
    }

    [Fact]
    public async Task AFailedReadKeepsTheEarlierSizesAndShowsTheReasonNotAnEmptyList()
    {
        using var h = new Harness();
        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1), 4096)];
        await h.View.ActivateAsync();
        var rows = h.View.Rows.ToArray();
        h.Store.ReadException = new IOException("synthetic", unchecked((int)0x80070005));

        await h.View.MeasureAsync();

        Assert.True(h.View.HasMeasurement);
        Assert.Equal(rows, h.View.Rows);
        Assert.Equal("Storage couldn't be measured", h.View.Outcome.Title);
        Assert.Equal("PodWin couldn't read its storage folders (0x80070005). Nothing was changed. The sizes below are from the earlier measurement.",
            h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Error, h.View.Outcome.Severity);
        Assert.False(h.View.IsMeasuring);

        h.Store.ReadException = null;
        await h.View.MeasureAsync();

        Assert.False(h.View.Outcome.IsOpen);
    }

    [Fact]
    public async Task AFailedFirstReadShowsNotMeasuredAndNeverAnEmptyList()
    {
        using var h = new Harness();
        h.Store.ReadException = new IOException("synthetic", unchecked((int)0x80070003));

        await h.View.ActivateAsync();

        Assert.False(h.View.HasMeasurement);
        Assert.True(h.View.ShowsNotMeasured);
        Assert.Equal("Not measured yet.", h.View.NotMeasuredText);
        Assert.Empty(h.View.Rows);
        Assert.Equal("", h.View.TotalText);
        Assert.Equal("PodWin couldn't read its storage folders (0x80070003). Nothing was changed.", h.View.Outcome.Message);
        Assert.True(h.View.MeasureCommand.CanExecute(null));
    }

    [Fact]
    public async Task AnItemThatCannotBeReadShowsItsReasonAndNeverZero()
    {
        using var h = new Harness();
        h.Meter.Item = StorageItem.Failed(StorageItemKind.Session, null, StorageItemState.Unreadable,
            errorCode: unchecked((int)0x80070005));
        h.Store.Entries =
        [
            StorageEntries.Other(StorageEntries.Id(1), RetainedSandboxStorageState.Unverifiable, RetainedSandboxStorageIssue.Link),
            StorageEntries.Other(StorageEntries.Id(2), RetainedSandboxStorageState.InUse),
            StorageEntries.Other(StorageEntries.Id(3), RetainedSandboxStorageState.Unreadable, errorCode: unchecked((int)0x80070057))
        ];

        await h.View.ActivateAsync();

        Assert.All(h.View.Rows, row =>
        {
            Assert.Equal("Not measured", row.SizeText);
            Assert.NotEqual("0 bytes", row.SizeText);
            Assert.False(row.IsSizeKnown);
            Assert.True(row.HasDetail);
        });
        // The service lists what is in use first, then what can't be verified, then what couldn't be read.
        Assert.Equal("PodWin couldn't read this folder (0x80070005).", h.View.Rows[0].Detail);
        Assert.Equal("PodWin session: size not measured", h.View.Rows[0].SizeName);
        Assert.Equal("Another program has this data open, so PodWin can't read its size.", h.View.Rows[1].Detail);
        Assert.Equal("This folder contains a link. PodWin never follows links, so it didn't measure it.", h.View.Rows[2].Detail);
        Assert.Equal("PodWin couldn't read this folder (0x80070057).", h.View.Rows[3].Detail);
        Assert.Equal("At least 0 bytes in total. 4 items couldn't be measured.", h.View.TotalText);
    }

    [Theory]
    [InlineData(RetainedSandboxStorageIssue.Link, "StorageReasonLink")]
    [InlineData(RetainedSandboxStorageIssue.Permissions, "StorageReasonPermissions")]
    [InlineData(RetainedSandboxStorageIssue.UnexpectedContent, "StorageReasonUnexpectedContent")]
    [InlineData(RetainedSandboxStorageIssue.OwnershipRecord, "StorageReasonOwnershipRecord")]
    [InlineData(RetainedSandboxStorageIssue.DiskIdentity, "StorageReasonDiskIdentity")]
    public void EveryReasonAnItemCannotBeVerifiedHasItsOwnSentence(RetainedSandboxStorageIssue issue, string key) =>
        Assert.Equal(LocalizationTests.English.GetString(key),
            StorageInsightsText.Detail(LocalizationTests.English,
                StorageItem.Failed(StorageItemKind.Sandbox, StorageEntries.Id(1), StorageItemState.Unverifiable, issue)));

    [Fact]
    public void SizesAreReadOutWithTheirUnitAndTheItemTheyBelongTo()
    {
        var english = LocalizationTests.English;
        var sandbox = new StorageItem(StorageItemKind.Sandbox, StorageEntries.Id(7), StorageItemState.Measured,
            RetainedSandboxStorageIssue.None, 3_221_225_472, null, null, null);
        var session = StorageFakeMeter.Measured(528_384);

        Assert.Equal("Sandbox 00000007: 3.00 GB on disk", StorageInsightsText.SizeName(english, sandbox));
        Assert.Equal("PodWin session: 516 KB on disk", StorageInsightsText.SizeName(english, session));
        Assert.Equal("3.00 GB", StorageInsightsText.Size(english, sandbox));
        Assert.Equal("0 bytes", StorageInsightsText.Size(english,
            StorageItem.Failed(StorageItemKind.Session, null, StorageItemState.NotPresent)));
        Assert.Equal("No PodWin session is stored on this PC.", StorageInsightsText.Detail(english,
            StorageItem.Failed(StorageItemKind.Session, null, StorageItemState.NotPresent)));
    }

    [Fact]
    public void TheTotalSaysAtLeastWhenSomethingCouldNotBeReadAndCountsEachItemOnce()
    {
        var english = LocalizationTests.English;
        var one = new StorageSnapshot(measuredAt, StorageFakeMeter.Measured(4096),
            [StorageItem.Failed(StorageItemKind.Sandbox, StorageEntries.Id(1), StorageItemState.InUse)]);
        var none = new StorageSnapshot(measuredAt, StorageFakeMeter.Measured(4096), []);
        var missing = new StorageSnapshot(measuredAt,
            StorageItem.Failed(StorageItemKind.Session, null, StorageItemState.NotPresent), []);

        Assert.Equal("At least 4.00 KB in total. 1 item couldn't be measured.", StorageInsightsText.Total(english, one));
        Assert.Equal("Total 4.00 KB", StorageInsightsText.Total(english, none));
        Assert.Equal("Total 0 bytes", StorageInsightsText.Total(english, missing));
    }

    [Fact]
    public async Task TheLargestSizeShowsOnlyWhenPodWinKnowsItFromTheSessionsOwnSettings()
    {
        using var h = new Harness();
        h.Meter.Item = StorageFakeMeter.Measured(1_073_741_824, maximum: 1_099_511_627_776);

        await h.View.ActivateAsync();

        Assert.Equal("Largest size 1.00 TB", h.View.Rows[0].Caption.Split(" · ")[^1]);
        Assert.Contains("Last used ", h.View.Rows[0].Caption, StringComparison.Ordinal);

        h.Meter.Item = StorageFakeMeter.Measured(1_073_741_824);
        await h.View.MeasureAsync();

        Assert.DoesNotContain("Largest size", h.View.Rows[0].Caption, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASandboxFolderThatIsUnavailableIsSaidAndNoRetainedSandboxIsSaidToo()
    {
        using var h = new Harness();
        await h.View.ActivateAsync();
        Assert.Equal("No retained sandbox data on this PC.", h.View.SandboxNote);
        Assert.True(h.View.HasSandboxNote);

        h.Store.IsAvailable = false;
        await h.View.MeasureAsync();
        Assert.Equal("PodWin's sandbox storage folder is unavailable on this launch, so retained sandboxes can't be listed.",
            h.View.SandboxNote);

        h.Store.IsAvailable = true;
        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1))];
        await h.View.MeasureAsync();
        Assert.Equal("", h.View.SandboxNote);
        Assert.False(h.View.HasSandboxNote);
    }

    [Fact]
    public async Task RowsKeepTheirInstanceAndTheirOrderAcrossMeasurementsAndGoneSandboxesDisappear()
    {
        using var h = new Harness();
        h.Store.Entries =
        [
            StorageEntries.Removable(StorageEntries.Id(1), 9_000, StorageEntries.Used.AddDays(2)),
            StorageEntries.Removable(StorageEntries.Id(2), 5_000, StorageEntries.Used.AddDays(1))
        ];
        await h.View.ActivateAsync();
        var session = h.View.Rows[0];
        var first = h.View.Rows[1];

        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1), 12_288, StorageEntries.Used.AddDays(2))];
        await h.View.MeasureAsync();

        Assert.Same(session, h.View.Rows[0]);
        Assert.Same(first, h.View.Rows[1]);
        Assert.Equal(2, h.View.Rows.Count);
        Assert.Equal("12.0 KB", first.SizeText);
    }

    [Fact]
    public async Task DisposingDuringAReadStopsItAndLeavesNoLaterChange()
    {
        var h = new Harness();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Meter.Action = token =>
        {
            entered.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return StorageFakeMeter.Measured(1);
        };
        var read = h.View.ActivateAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        h.Dispose();
        await read.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.View.Outcome.IsOpen);
        Assert.Empty(h.View.Rows);
        Assert.False(h.View.MeasureCommand.CanExecute(null));
        await h.View.ActivateAsync();
        Assert.Equal(1, h.Meter.Calls);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => h.View.MeasureAsync());
    }

    [Fact]
    public async Task EveryWordComesFromTheResourcesSoPseudoLocalizedTextReachesTheCard()
    {
        var localized = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(element => (string)element.Attribute("name")!,
                element => LocalizationTests.PseudoLocalize((string)element.Element("value")!));
        using var h = new Harness(new ResourceStrings(key => localized[key]));
        h.Meter.Item = StorageItem.Failed(StorageItemKind.Session, null, StorageItemState.InUse);
        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1))];

        await h.View.ActivateAsync();

        Assert.Equal(localized["StorageSessionTitle"], h.View.Rows[0].Title);
        Assert.Equal(localized["StorageSizeUnknown"], h.View.Rows[0].SizeText);
        Assert.Equal(localized["StorageReasonInUse"], h.View.Rows[0].Detail);
        Assert.StartsWith(localized["StorageTotalAtLeast"].Split('{')[0], h.View.TotalText, StringComparison.Ordinal);
        Assert.Equal(localized["StorageNotMeasuredYet"], h.View.NotMeasuredText);

        h.Store.ReadException = new IOException("synthetic");
        await h.View.MeasureAsync();
        Assert.Equal(localized["StorageReadFailedTitle"], h.View.Outcome.Title);
    }
}
