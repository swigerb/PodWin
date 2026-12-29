using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RetainedSandboxSelectionTests
{
    private const long gigabyte = 1_073_741_824;
    private static readonly TimeZoneInfo zone =
        TimeZoneInfo.CreateCustomTimeZone("podwin-selection-test", new(2, 0, 0), "+02:00", "+02:00");
    private static readonly DateTimeOffset used = new(2026, 11, 20, 15, 30, 0, TimeSpan.Zero);
    private static readonly Guid first = StorageEntries.Id(1);
    private static readonly Guid second = StorageEntries.Id(2);
    private static readonly Guid third = StorageEntries.Id(3);
    private static readonly Guid fourth = StorageEntries.Id(4);

    private sealed class ZoneClock : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private sealed class Harness : IDisposable
    {
        public StorageFakeStore Store { get; } = new();
        public StorageFakeManager Manager { get; } = new();
        public StorageFakeRunner Runner { get; } = new();
        public StorageImmediateDispatcher Dispatcher { get; } = new();
        public StorageRecordingConfirmation Confirmation { get; } = new() { Accept = true };
        public StorageOperationGate Gate { get; } = new();
        public RetainedSandboxStorageViewModel View { get; }
        public List<Guid> Ended { get; } = [];
        public List<Guid> SelectionEnded { get; } = [];
        public Dictionary<Guid, StorageFakeRemovalLock> Locks { get; } = [];

        public Harness(IUiStrings? strings = null)
        {
            var service = new RetainedSandboxStorageService(
                Store, Manager, new WslcClient(Runner), new StorageFakePrerequisites())
            {
                DelayAsync = (_, _) => Task.CompletedTask
            };
            View = new(service, Manager, Dispatcher, strings ?? LocalizationTests.English,
                PodWinChannelCapabilities.Store, new ZoneClock(), Gate);
            View.AttachConfirmation(Confirmation);
            View.OperationEnded += ended => Ended.Add(ended);
            View.SelectionEnded += ended => SelectionEnded.Add(ended);
            Store.AcquireAction = entry => Locks.TryGetValue(entry.SandboxId, out var held)
                ? held
                : Removing(entry);
        }

        public void Dispose() => View.Dispose();

        // A removal that finished leaves nothing behind, as on disk: the next read does not list the sandbox.
        public StorageFakeRemovalLock Removing(RetainedSandboxStorageEntry entry, Action? during = null) =>
            new(Removed(entry), () =>
            {
                during?.Invoke();
                Store.Entries = [.. Store.Entries.Where(item => item.SandboxId != entry.SandboxId)];
            });

        public async Task LoadAsync(params RetainedSandboxStorageEntry[] entries)
        {
            Store.Entries = [.. entries];
            await View.RefreshAsync(default);
        }

        public RetainedSandboxStorageItemViewModel Item(Guid id) => View.Items.Single(item => item.Id == id);

        public async Task SelectAsync(params Guid[] ids)
        {
            foreach (var id in ids)
                await Item(id).RequestSelectionAsync(true);
        }
    }

    private static RetainedSandboxRemovalResult Removed(RetainedSandboxStorageEntry entry) =>
        new(entry.SandboxId, RetainedSandboxRemovalOutcome.Removed, RetainedSandboxRemovalRefusal.None,
            entry.AllocatedBytes ?? 0, 0, null);

    private static RetainedSandboxStorageEntry Entry(Guid id, long bytes = gigabyte, bool partial = false) =>
        StorageEntries.Removable(id, bytes, used, partial);

    private static string Local(DateTimeOffset value) =>
        value.ToOffset(zone.BaseUtcOffset).ToString("g", CultureInfo.CurrentCulture);

    private static string Short(Guid id) => id.ToString("N")[..8];

    // ----- selection -----

    [Fact]
    public async Task OnlySandboxesThatCanBeRemovedOfferASelection()
    {
        using var h = new Harness();
        var inUse = StorageEntries.Id(5);
        var link = StorageEntries.Id(6);
        var unreadable = StorageEntries.Id(7);
        await h.LoadAsync(Entry(first), Entry(second, partial: true),
            StorageEntries.Other(inUse, RetainedSandboxStorageState.InUse),
            StorageEntries.Other(link, RetainedSandboxStorageState.Unverifiable, RetainedSandboxStorageIssue.Link),
            StorageEntries.Other(unreadable, RetainedSandboxStorageState.Unreadable, errorCode: unchecked((int)0x80070005)));

        Assert.True(h.Item(first).CanSelect);
        Assert.True(h.Item(second).CanSelect);
        Assert.False(h.Item(inUse).CanSelect);
        Assert.False(h.Item(link).CanSelect);
        Assert.False(h.Item(unreadable).CanSelect);
        Assert.Equal(0, h.View.SelectedCount);
        Assert.True(h.View.SelectAllCommand.CanExecute(null));
        Assert.False(h.View.ClearSelectionCommand.CanExecute(null));
        Assert.False(h.View.RemoveSelectedCommand.CanExecute(null));
        Assert.Equal($"Select retained data for sandbox {first:D}", h.Item(first).SelectName);
    }

    [Fact]
    public async Task TickingABoxRunsTheChecksFirstAndThenSelects()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        var live = h.Manager.ListCalls;

        await h.Item(first).RequestSelectionAsync(true);

        Assert.True(h.Item(first).IsSelected);
        Assert.False(h.Item(second).IsSelected);
        Assert.Equal(1, h.Runner.Calls);
        Assert.Equal(live + 1, h.Manager.ListCalls);
        Assert.Equal("1 sandbox selected.", h.View.SelectionText);
        Assert.True(h.View.RemoveSelectedCommand.CanExecute(null));
        Assert.Equal([first], h.SelectionEnded);
        Assert.False(h.View.IsBusy);
        Assert.False(h.Gate.IsBusy);
    }

    [Fact]
    public async Task ARegisteredSandboxCannotBeSelectedAndTheReasonStaysBesideIt()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        h.Runner.RegisteredSessions.Add(first.ToString("N"));
        List<string?> changes = [];
        h.Item(first).PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        await h.Item(first).RequestSelectionAsync(true);

        Assert.False(h.Item(first).IsSelected);
        Assert.Equal(RetainedSandboxStorageText.Refusal(LocalizationTests.English, first,
            RetainedSandboxRemovalRefusal.Registered, null).Text, h.Item(first).SelectionNote);
        Assert.StartsWith("WSLc still lists sandbox 00000001", h.Item(first).SelectionNote, StringComparison.Ordinal);
        Assert.True(h.Item(first).HasSelectionNote);
        // The value did not change, but the check box toggled itself: the page has to be told again.
        Assert.Contains(nameof(RetainedSandboxStorageItemViewModel.IsSelected), changes);
        Assert.Equal("", h.View.SelectionText);
        Assert.Equal([first], h.SelectionEnded);
    }

    [Fact]
    public async Task UntickingNeedsNoCheckAndClearsTheReason()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        await h.SelectAsync(first);
        var calls = h.Runner.Calls;

        await h.Item(first).RequestSelectionAsync(false);

        Assert.False(h.Item(first).IsSelected);
        Assert.Equal(calls, h.Runner.Calls);
        Assert.Equal("", h.View.SelectionText);
        Assert.False(h.View.RemoveSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task SelectAllSelectsOnlyWhatPassesAndSaysHowManyWereLeftOut()
    {
        using var h = new Harness();
        var inUse = StorageEntries.Id(5);
        var link = StorageEntries.Id(6);
        await h.LoadAsync(Entry(first), Entry(second), Entry(third, partial: true),
            StorageEntries.Other(inUse, RetainedSandboxStorageState.InUse),
            StorageEntries.Other(link, RetainedSandboxStorageState.Unverifiable, RetainedSandboxStorageIssue.Link));
        h.Runner.RegisteredSessions.Add(second.ToString("N"));

        await h.View.SelectAllAsync();

        Assert.True(h.Item(first).IsSelected);
        Assert.True(h.Item(third).IsSelected);
        Assert.False(h.Item(second).IsSelected);
        Assert.False(h.Item(inUse).IsSelected);
        Assert.False(h.Item(link).IsSelected);
        Assert.Equal("2 sandboxes selected. 3 sandboxes were left out. PodWin can't remove them now.", h.View.SelectionText);
        Assert.Equal(1, h.Runner.Calls);
        Assert.StartsWith("WSLc still lists sandbox 00000002", h.Item(second).SelectionNote, StringComparison.Ordinal);
        Assert.Equal("", h.Item(inUse).SelectionNote);
        Assert.Equal([Guid.Empty], h.SelectionEnded);
        Assert.False(h.View.IsBusy);
    }

    [Fact]
    public async Task SelectAllThatSelectsNothingStillSaysWhyAndNeverClaimsASelection()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second), StorageEntries.Other(third, RetainedSandboxStorageState.InUse));
        h.Runner.RegisteredSessions.Add(first.ToString("N"));
        h.Runner.RegisteredSessions.Add(second.ToString("N"));

        await h.View.SelectAllAsync();

        Assert.Equal(0, h.View.SelectedCount);
        Assert.Equal("No sandbox selected. 3 sandboxes were left out. PodWin can't remove them now.", h.View.SelectionText);
        Assert.False(h.View.RemoveSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task SelectAllWithASingleSandboxLeftOutUsesTheSingularSentence()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), StorageEntries.Other(second, RetainedSandboxStorageState.InUse));

        await h.View.SelectAllAsync();

        Assert.Equal("1 sandbox selected. 1 sandbox was left out. PodWin can't remove it now.", h.View.SelectionText);
    }

    [Fact]
    public async Task SelectAllIsOffWhenNothingCanBeRemoved()
    {
        using var h = new Harness();
        await h.LoadAsync(StorageEntries.Other(first, RetainedSandboxStorageState.InUse));

        Assert.False(h.View.SelectAllCommand.CanExecute(null));
        Assert.False(h.Item(first).CanSelect);
    }

    // The page binds the buttons before the first read has brought the rows, and a button keeps the answer of its command
    // until the command says that it changed. Asking the command afterwards, as most tests do, hides a button that stays off.
    [Fact]
    public async Task TheSelectAllButtonFollowsTheListThatLoadsAfterItWasBound()
    {
        using var h = new Harness();
        var button = h.View.SelectAllCommand.CanExecute(null);
        h.View.SelectAllCommand.CanExecuteChanged += (_, _) => button = h.View.SelectAllCommand.CanExecute(null);
        Assert.False(button);

        await h.LoadAsync(Entry(first), Entry(second));

        Assert.True(button);

        // Nothing is left to select after the last removable sandbox went, and the button follows that too.
        await h.LoadAsync(StorageEntries.Other(first, RetainedSandboxStorageState.InUse));

        Assert.False(button);
    }

    [Fact]
    public async Task SelectAllWhenTheCheckFailsSelectsNothingAndNamesTheFailure()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        h.Runner.Failure = new IOException("wslc", unchecked((int)0x80070005));

        await h.View.SelectAllAsync();

        Assert.Equal(0, h.View.SelectedCount);
        Assert.Equal("No sandbox selected. 2 sandboxes were left out. PodWin can't remove them now.", h.View.SelectionText);
        Assert.StartsWith("PodWin couldn't confirm with WSLc that sandbox 00000001 is gone",
            h.Item(first).SelectionNote, StringComparison.Ordinal);
        Assert.StartsWith("PodWin couldn't confirm with WSLc that sandbox 00000002 is gone",
            h.Item(second).SelectionNote, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClearSelectionClearsEverythingWithoutAnyCheck()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        var calls = h.Runner.Calls;

        h.View.ClearSelectionCommand.Execute(null);

        Assert.Equal(0, h.View.SelectedCount);
        Assert.False(h.View.HasSelection);
        Assert.Equal("", h.View.SelectionText);
        Assert.Equal(calls, h.Runner.Calls);
        Assert.False(h.View.RemoveSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task ASelectedSandboxThatIsNoLongerOfferedForRemovalIsDeselectedByTheNextRefresh()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);

        h.Store.Entries = [Entry(first), StorageEntries.Other(second, RetainedSandboxStorageState.InUse)];
        await h.View.RefreshAsync(default);

        Assert.True(h.Item(first).IsSelected);
        Assert.False(h.Item(second).IsSelected);
        Assert.Equal(1, h.View.SelectedCount);
        Assert.Equal("1 sandbox selected.", h.View.SelectionText);
    }

    [Fact]
    public async Task ARefreshDropsTheSelectionOfSandboxesThatAreGone()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);

        h.Store.Entries = [Entry(second)];
        await h.View.RefreshAsync(default);

        Assert.Equal(1, h.View.SelectedCount);
        Assert.Equal([second], h.View.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task AnOldReasonDoesNotSurviveARefresh()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        h.Runner.RegisteredSessions.Add(first.ToString("N"));
        await h.Item(first).RequestSelectionAsync(true);
        Assert.True(h.Item(first).HasSelectionNote);

        await h.View.RefreshAsync(default);

        Assert.False(h.Item(first).HasSelectionNote);
    }

    // ----- one operation at a time -----

    [Fact]
    public async Task NothingElseRunsWhileSelectAllChecks()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Runner.Action = async token =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
        };

        var running = h.View.SelectAllAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(h.View.IsBusy);
        Assert.True(h.Gate.IsBusy);
        Assert.False(h.View.RefreshCommand.CanExecute(null));
        Assert.False(h.View.SelectAllCommand.CanExecute(null));
        Assert.False(h.View.ClearSelectionCommand.CanExecute(null));
        Assert.False(h.View.RemoveSelectedCommand.CanExecute(null));
        Assert.All(h.View.Items, item =>
        {
            Assert.False(item.CanSelect);
            Assert.False(item.RemoveCommand.CanExecute(null));
            Assert.True(item.IsWorking);
        });
        await h.Item(second).RequestSelectionAsync(true).Within();
        Assert.False(h.Item(second).IsSelected);

        release.SetResult();
        await running.Within();

        Assert.False(h.View.IsBusy);
        Assert.False(h.Gate.IsBusy);
        Assert.True(h.View.RefreshCommand.CanExecute(null));
        Assert.Equal(2, h.View.SelectedCount);
    }

    [Fact]
    public async Task AnotherStorageOperationOnAnotherPageTurnsEveryCommandOffUntilItEnds()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        // The page is open: its commands follow the storage gate.
        h.View.Activate();
        await h.View.RefreshAsync(default);
        List<string> changes = [];
        h.View.RefreshCommand.CanExecuteChanged += (_, _) => changes.Add("refresh");
        h.View.SelectAllCommand.CanExecuteChanged += (_, _) => changes.Add("selectall");

        var hold = h.Gate.TryEnter();

        Assert.NotNull(hold);
        Assert.True(h.View.IsBlocked);
        Assert.False(h.View.IsBusy);
        Assert.False(h.View.RefreshCommand.CanExecute(null));
        Assert.False(h.View.SelectAllCommand.CanExecute(null));
        Assert.False(h.Item(first).CanSelect);
        Assert.False(h.Item(first).RemoveCommand.CanExecute(null));
        await h.Item(first).RequestSelectionAsync(true);
        Assert.False(h.Item(first).IsSelected);
        Assert.Equal(0, h.Runner.Calls);

        hold.Dispose();

        Assert.False(h.View.IsBlocked);
        Assert.True(h.View.RefreshCommand.CanExecute(null));
        Assert.True(h.View.SelectAllCommand.CanExecute(null));
        Assert.True(h.Item(first).CanSelect);
        Assert.Contains("refresh", changes);
        Assert.Contains("selectall", changes);
    }

    [Fact]
    public async Task ARemovalOfOneSandboxHoldsTheGateAndFreesItAgain()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new ManualResetEventSlim();
        h.Locks[first] = h.Removing(Entry(first), () =>
        {
            entered.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10));
        });
        h.Confirmation.Accept = true;

        var running = h.Item(first).RemoveCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(h.Gate.IsBusy);
        Assert.Null(h.Gate.TryEnter());

        release.Set();
        await running.Within();

        Assert.False(h.Gate.IsBusy);
        Assert.Equal([first], h.Ended);
    }

    // ----- one review, many removals -----

    [Fact]
    public async Task OneReviewListsEveryIdPathFileSizeAndLastUseWithTheTotal()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first, 3 * gigabyte), Entry(second, gigabyte), Entry(third, 512 * 1024));
        await h.SelectAsync(first, second, third);

        await h.View.RemoveSelectedAsync();

        Assert.Equal(1, h.Confirmation.Calls);
        var review = Assert.IsType<ConsentContent>(h.Confirmation.Content);
        Assert.Equal("Permanently remove retained data for 3 sandboxes?", review.Title);
        Assert.Equal(ConsentTone.Caution, review.Tone);
        Assert.Equal("Deletes files for good.", review.Consequence);
        Assert.Equal("Remove permanently", review.PrimaryButton);
        Assert.Equal("Cancel", review.CloseButton);
        Assert.Equal(4, review.Fields.Length);
        Assert.Equal(["Sandbox 00000001", "Sandbox 00000002", "Sandbox 00000003", "Total disk space"],
            review.Fields.Select(field => field.Label));
        string[] sizes = ["3.00 GB (3,221,225,472 bytes)", "1.00 GB (1,073,741,824 bytes)", "512 KB (524,288 bytes)"];
        Guid[] ids = [first, second, third];
        for (var index = 0; index < 3; index++)
        {
            Assert.True(review.Fields[index].Monospace);
            Assert.Equal(
                [ids[index].ToString("D"), $@"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\{ids[index]:N}",
                    @"owner-v2.json, storage\storage.vhdx",
                    $"Disk space {sizes[index]}. Last used {Local(used)}."],
                review.Fields[index].Value.Split(Environment.NewLine));
        }
        Assert.Equal("4.00 GB (4,295,491,584 bytes)", review.Fields[3].Value);
        Assert.Contains("only the files listed above", review.Explanation, StringComparison.Ordinal);
        Assert.Contains("Recycle Bin", review.Explanation, StringComparison.Ordinal);
        Assert.Contains("can't be undone", review.Explanation, StringComparison.Ordinal);
        Assert.Contains("checks again that it created this data, that nothing is using it, and that WSLc no longer lists the sandbox",
            review.Explanation, StringComparison.Ordinal);
        Assert.Contains("Agents can't request this action.", review.Explanation, StringComparison.Ordinal);
        Assert.Contains("you can cancel", review.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneSandboxInTheReviewUsesTheSingularTitleAndTheSameFields()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        await h.SelectAsync(first);

        await h.View.RemoveSelectedAsync();

        Assert.Equal("Permanently remove retained data for 1 sandbox?", h.Confirmation.Content!.Title);
        Assert.Equal(2, h.Confirmation.Content.Fields.Length);
    }

    [Fact]
    public async Task DecliningTheReviewRemovesNothingAndKeepsTheSelection()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        h.Confirmation.Accept = false;

        await h.View.RemoveSelectedAsync();

        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal("Removal canceled. Nothing was removed.", h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Informational, h.View.NoticeKind);
        Assert.Equal(2, h.View.SelectedCount);
        Assert.Empty(h.View.BatchResults);
        Assert.False(h.View.IsBusy);
        Assert.False(h.View.IsBatchRunning);
        Assert.False(h.Gate.IsBusy);
        Assert.Equal([Guid.Empty], h.Ended);
    }

    [Fact]
    public async Task WithoutAnAttachedReviewNothingIsRemoved()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        await h.SelectAsync(first);
        h.View.AttachConfirmation(null);

        await h.View.RemoveSelectedAsync();

        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal("Removal canceled. Nothing was removed.", h.View.Notice);
    }

    [Fact]
    public async Task EverySelectedSandboxIsCheckedAgainBeforeTheReviewAndATheOneThatChangedIsLeftOut()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second), Entry(third));
        await h.SelectAsync(first, second, third);
        h.Store.Entries = [Entry(first), StorageEntries.Other(second, RetainedSandboxStorageState.InUse), Entry(third)];

        await h.View.RemoveSelectedAsync();

        var review = h.Confirmation.Content!;
        Assert.Equal(["Sandbox 00000001", "Sandbox 00000003", "Total disk space"], review.Fields.Select(field => field.Label));
        Assert.Equal(["RetainedBatchResult_" + first.ToString("N"), "RetainedBatchResult_" + third.ToString("N")],
            h.View.BatchResults.Where(r => r.Id != second).Select(r => r.ResultAutomationId));
        var refused = Assert.Single(h.View.BatchResults, result => result.Id == second);
        Assert.Equal(RetainedSandboxStorageText.Refusal(LocalizationTests.English, second,
            RetainedSandboxRemovalRefusal.InUse, null).Text, refused.Text);
        Assert.Equal(3, h.View.BatchResults.Count);
    }

    [Fact]
    public async Task NoReviewOpensWhenEverySelectedSandboxFailsTheFreshCheck()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        h.Runner.RegisteredSessions.Add(first.ToString("N"));
        h.Runner.RegisteredSessions.Add(second.ToString("N"));

        await h.View.RemoveSelectedAsync();

        Assert.Equal(0, h.Confirmation.Calls);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal("None of the selected sandboxes can be removed now. See the results below.", h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Warning, h.View.NoticeKind);
        Assert.Equal(2, h.View.BatchResults.Count);
        Assert.All(h.View.BatchResults, result => Assert.StartsWith("WSLc still lists sandbox", result.Text, StringComparison.Ordinal));
        Assert.Equal(0, h.View.SelectedCount);
    }

    [Fact]
    public async Task SandboxesAreRemovedOneAfterTheOtherInListOrderWithAFreshCheckForEachOne()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second), Entry(third));
        await h.SelectAsync(first, second, third);
        var discoveriesBefore = h.Runner.Calls;
        var listsBefore = h.Manager.ListCalls;

        await h.View.RemoveSelectedAsync();

        Assert.Equal([first, second, third], h.Store.Acquired);
        // One question for the review, then one more right before each removal.
        Assert.Equal(discoveriesBefore + 1 + 3, h.Runner.Calls);
        Assert.True(h.Manager.ListCalls >= listsBefore + 1 + 3);
        Assert.Equal(3, h.View.BatchResults.Count);
        Assert.Equal([first, second, third], h.View.BatchResults.Select(result => result.Id));
        Assert.All(h.View.BatchResults, result => Assert.StartsWith("Removed 1.00 GB of retained data for sandbox", result.Text, StringComparison.Ordinal));
        Assert.Equal("Removed 3 sandboxes. PodWin verified 3.00 GB removed.", h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Success, h.View.NoticeKind);
    }

    [Fact]
    public async Task ASandboxThatBecameRegisteredAfterTheReviewIsRefusedAloneAndTheOthersAreRemoved()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second), Entry(third));
        await h.SelectAsync(first, second, third);
        var locks = new Dictionary<Guid, StorageFakeRemovalLock>
        {
            [first] = h.Removing(Entry(first)), [second] = h.Removing(Entry(second)), [third] = h.Removing(Entry(third))
        };
        foreach (var pair in locks) h.Locks[pair.Key] = pair.Value;
        // The review is open; WSLc registers the second sandbox before its turn.
        h.Confirmation.Action = (_, _) =>
        {
            h.Runner.RegisteredSessions.Add(second.ToString("N"));
            return Task.FromResult(true);
        };

        await h.View.RemoveSelectedAsync();

        Assert.Equal([first, second, third], h.Store.Acquired);
        Assert.Equal([1, 0, 1], [locks[first].DeleteCalls, locks[second].DeleteCalls, locks[third].DeleteCalls]);
        var lines = h.View.BatchResults.ToDictionary(result => result.Id, result => result.Text);
        Assert.StartsWith("Removed 1.00 GB", lines[first], StringComparison.Ordinal);
        Assert.StartsWith("WSLc still lists sandbox 00000002, so nothing was removed.", lines[second], StringComparison.Ordinal);
        Assert.StartsWith("Removed 1.00 GB", lines[third], StringComparison.Ordinal);
        Assert.Equal("Removed 2 of 3 sandboxes. PodWin verified 2.00 GB removed in total. The others weren't fully removed. See the results below.",
            h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Warning, h.View.NoticeKind);
    }

    [Fact]
    public async Task ASandboxWhoseFilesChangedAfterTheReviewIsRefusedAloneAndTheOthersStillGoThrough()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second), Entry(third));
        await h.SelectAsync(first, second, third);
        var locks = new Dictionary<Guid, StorageFakeRemovalLock>();
        h.Store.AcquireAction = entry => locks[entry.SandboxId] = new StorageFakeRemovalLock(Removed(entry));
        // The review is open, and the disk of the second sandbox grows before its turn. Nothing names that sandbox: the store
        // refuses it because the files that the person reviewed are not the files that it finds now.
        h.Confirmation.Action = (_, _) =>
        {
            h.Store.Entries = [Entry(first), Entry(second, 2 * gigabyte), Entry(third)];
            return Task.FromResult(true);
        };

        await h.View.RemoveSelectedAsync();

        Assert.Equal([first, second, third], h.Store.Acquired);
        Assert.Equal(1, locks[first].DeleteCalls);
        Assert.Equal(1, locks[third].DeleteCalls);
        Assert.False(locks.ContainsKey(second));
        Assert.Equal(RetainedSandboxStorageText.Refusal(LocalizationTests.English, second,
            RetainedSandboxRemovalRefusal.Changed, null).Text, h.View.BatchResults.Single(result => result.Id == second).Text);
        Assert.Contains("changed after PodWin measured it", h.View.BatchResults.Single(result => result.Id == second).Text,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task MixedResultsAreListedPerSandboxAndTheSummaryIsHonest()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first, 3 * gigabyte), Entry(second, 528_384), Entry(third), Entry(fourth));
        await h.SelectAsync(first, second, third, fourth);
        h.Locks[first] = h.Removing(Entry(first, 3 * gigabyte));
        h.Locks[second] = new StorageFakeRemovalLock(new(second, RetainedSandboxRemovalOutcome.Incomplete,
            RetainedSandboxRemovalRefusal.None, 524_288, 4_096, unchecked((int)0x80070091)));
        h.Store.AcquireAction = entry =>
            entry.SandboxId == third ? throw new IOException("denied", unchecked((int)0x80070005))
            : entry.SandboxId == fourth ? throw new RetainedSandboxStorageRefusedException(RetainedSandboxRemovalRefusal.Changed)
            : h.Locks[entry.SandboxId];

        await h.View.RemoveSelectedAsync();

        var lines = h.View.BatchResults.ToDictionary(result => result.Id);
        Assert.Equal(4, lines.Count);
        Assert.Equal("Removed 3.00 GB of retained data for sandbox 00000001. PodWin verified that its folder no longer exists.",
            lines[first].Text);
        Assert.Equal(RetainedStorageNoticeKind.Success, lines[first].Kind);
        Assert.Equal("Removal of retained data for sandbox 00000002 didn't finish (0x80070091). Verified removed: 512 KB. Still in its folder: 4.00 KB. Try again, or see Troubleshooting.",
            lines[second].Text);
        Assert.Equal(RetainedStorageNoticeKind.Warning, lines[second].Kind);
        Assert.Equal("PodWin couldn't remove retained data for sandbox 00000003 (0x80070005). Nothing was removed.", lines[third].Text);
        Assert.Equal(RetainedStorageNoticeKind.Error, lines[third].Kind);
        Assert.Contains("changed after PodWin measured it", lines[fourth].Text, StringComparison.Ordinal);
        Assert.Equal("Removed 1 of 4 sandboxes. PodWin verified 3.00 GB removed in total. The others weren't fully removed. See the results below.",
            h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Warning, h.View.NoticeKind);
        // The one that finished is gone, the others are still listed, and nobody stays selected after the attempt.
        Assert.DoesNotContain(h.View.Items, item => item.Id == first);
        Assert.Equal(0, h.View.SelectedCount);
    }

    [Fact]
    public async Task ASingleSandboxThatWasOnlyPartlyRemovedGetsThePartialSummary()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first, 528_384));
        await h.SelectAsync(first);
        h.Locks[first] = new StorageFakeRemovalLock(new(first, RetainedSandboxRemovalOutcome.Incomplete,
            RetainedSandboxRemovalRefusal.None, 524_288, 4_096, unchecked((int)0x80070091)));

        await h.View.RemoveSelectedAsync();

        Assert.Equal("No sandbox was fully removed. PodWin verified 512 KB removed. See the results below.", h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Warning, h.View.NoticeKind);
    }

    [Fact]
    public async Task WhenNothingWasRemovedTheSummarySaysSo()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        h.Store.AcquireAction = _ => throw new IOException("denied", unchecked((int)0x80070005));

        await h.View.RemoveSelectedAsync();

        Assert.Equal("Nothing was removed. See the results below.", h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Warning, h.View.NoticeKind);
        Assert.Equal(2, h.View.BatchResults.Count);
        Assert.Equal(2, h.View.Items.Count);
    }

    [Fact]
    public async Task ASingleRemovedSandboxGetsTheSingularSuccessSummary()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first, 2 * gigabyte));
        await h.SelectAsync(first);

        await h.View.RemoveSelectedAsync();

        Assert.Equal("Removed 1 sandbox. PodWin verified 2.00 GB removed.", h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Success, h.View.NoticeKind);
        Assert.Empty(h.View.Items);
        Assert.True(h.View.IsEmpty);
    }

    [Fact]
    public async Task CancelBetweenSandboxesStopsAfterTheCurrentOneAndSkipsTheRest()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second), Entry(third));
        await h.SelectAsync(first, second, third);
        var deleting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new ManualResetEventSlim();
        h.Locks[first] = h.Removing(Entry(first), () =>
        {
            deleting.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10));
        });

        var running = h.View.RemoveSelectedAsync();
        await deleting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(h.View.CancelBatchCommand.CanExecute(null));
        Assert.Equal("Removing sandbox 1 of 3.", h.View.BatchStatus);

        h.View.CancelBatchCommand.Execute(null);
        Assert.Equal("Stopping after the sandbox that is being removed…", h.View.BatchStatus);
        Assert.False(h.View.CancelBatchCommand.CanExecute(null));
        release.Set();
        await running.Within();

        Assert.Equal([first], h.Store.Acquired);
        Assert.StartsWith("Removed 1.00 GB", h.View.BatchResults.Single(result => result.Id == first).Text, StringComparison.Ordinal);
        Assert.Equal($"Sandbox {Short(second)} wasn't removed because you canceled.", h.View.BatchResults.Single(result => result.Id == second).Text);
        Assert.Equal($"Sandbox {Short(third)} wasn't removed because you canceled.", h.View.BatchResults.Single(result => result.Id == third).Text);
        Assert.Equal("Removed 1 of 3 sandboxes. PodWin verified 1.00 GB removed in total. The others weren't fully removed. See the results below.",
            h.View.Notice);
        // The two that were never tried stay in the list and stay selected, so Remove selected can go on later.
        Assert.Equal([second, third], h.View.Items.Select(item => item.Id));
        Assert.Equal(2, h.View.SelectedCount);
        Assert.False(h.View.IsBatchRunning);
        Assert.Equal("", h.View.BatchStatus);
    }

    [Fact]
    public async Task CancelWhileTheSelectedSandboxesAreBeingCheckedEndsEverythingBeforeTheReview()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Runner.Action = async token =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var running = h.View.RemoveSelectedAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Checking the selected sandboxes…", h.View.BatchStatus);
        Assert.True(h.View.CancelBatchCommand.CanExecute(null));

        h.View.CancelBatchCommand.Execute(null);
        await running.Within();

        Assert.Equal(0, h.Confirmation.Calls);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal("Removal canceled. Nothing was removed.", h.View.Notice);
        Assert.False(h.View.IsBusy);
        Assert.False(h.View.IsBatchRunning);
        Assert.False(h.Gate.IsBusy);
        Assert.Equal(2, h.View.SelectedCount);
    }

    [Fact]
    public async Task CancelWhileASandboxIsStillBeingCheckedEndsThatOneAndSkipsTheRest()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var discoveries = 0;
        var before = h.Runner.Calls;
        // The first question belongs to the review; the second is the check right before the first removal.
        h.Runner.Action = async token =>
        {
            if (Interlocked.Increment(ref discoveries) < 2)
                return;
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var running = h.View.RemoveSelectedAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(h.Item(first).IsCancelable);

        h.View.CancelBatchCommand.Execute(null);
        await running.Within();

        Assert.Equal(before + 2, h.Runner.Calls);
        Assert.All(h.Locks.Values, held => Assert.Equal(0, held.DeleteCalls));
        Assert.Equal(2, h.View.BatchResults.Count);
        Assert.All(h.View.BatchResults, result => Assert.EndsWith("wasn't removed because you canceled.", result.Text, StringComparison.Ordinal));
        Assert.Equal("Nothing was removed. See the results below.", h.View.Notice);
    }

    [Fact]
    public async Task EveryControlIsOffWhileSandboxesAreRemovedExceptCancel()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        var deleting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new ManualResetEventSlim();
        h.Locks[first] = h.Removing(Entry(first), () =>
        {
            deleting.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10));
        });

        var running = h.View.RemoveSelectedAsync();
        await deleting.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(h.View.IsBatchRunning);
        Assert.True(h.View.IsBusy);
        Assert.True(h.Gate.IsBusy);
        Assert.False(h.View.RefreshCommand.CanExecute(null));
        Assert.False(h.View.SelectAllCommand.CanExecute(null));
        Assert.False(h.View.ClearSelectionCommand.CanExecute(null));
        Assert.False(h.View.RemoveSelectedCommand.CanExecute(null));
        Assert.True(h.View.CancelBatchCommand.CanExecute(null));
        Assert.All(h.View.Items, item =>
        {
            Assert.False(item.CanSelect);
            Assert.False(item.RemoveCommand.CanExecute(null));
        });
        Assert.Equal("Removing… This can't be canceled.", h.Item(first).Detail);
        await h.View.RemoveSelectedAsync().Within();
        Assert.Equal(1, h.Confirmation.Calls);

        release.Set();
        await running.Within();

        Assert.False(h.View.CancelBatchCommand.CanExecute(null));
        Assert.True(h.View.RefreshCommand.CanExecute(null));
        Assert.Equal([Guid.Empty], h.Ended);
    }

    [Fact]
    public async Task TheResultsStayUntilTheNextOperationOrAnExplicitRefresh()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first);
        await h.View.RemoveSelectedAsync();
        // The sandbox that was not ticked is never acquired, so nothing can remove it.
        Assert.Equal([first], h.Store.Acquired);
        Assert.Single(h.View.BatchResults);
        Assert.True(h.View.HasBatchResults);

        // A refresh that nobody asked for leaves the result alone.
        h.Manager.Notify();
        Assert.Single(h.View.BatchResults);

        await h.View.RefreshAsync(default);
        Assert.Empty(h.View.BatchResults);
        Assert.False(h.View.HasBatchResults);

        await h.SelectAsync(second);
        await h.View.RemoveSelectedAsync();
        Assert.Single(h.View.BatchResults);
        Assert.Equal(second, h.View.BatchResults[0].Id);
    }

    [Fact]
    public async Task ASecondRemovalDoesNotStartWhileOneRunsAndNoSecondReviewOpens()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        var reviewing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Confirmation.Action = (_, _) =>
        {
            reviewing.TrySetResult();
            return answer.Task;
        };

        var running = h.View.RemoveSelectedAsync();
        await reviewing.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(h.View.CancelBatchCommand.CanExecute(null));
        await h.View.RemoveSelectedAsync().Within();
        Assert.Equal(1, h.Confirmation.Calls);

        answer.SetResult(false);
        await running.Within();
        Assert.Equal(1, h.Confirmation.Calls);
    }

    [Fact]
    public async Task AFailingReviewShowsAnErrorRemovesNothingAndFreesEverything()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        await h.SelectAsync(first);
        h.Confirmation.Failure = new InvalidOperationException("no window", null);

        await h.View.RemoveSelectedAsync();

        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.StartsWith("Removing the selected sandboxes stopped with an error (0x", h.View.Notice, StringComparison.Ordinal);
        Assert.Equal(RetainedStorageNoticeKind.Error, h.View.NoticeKind);
        Assert.False(h.View.IsBusy);
        Assert.False(h.Gate.IsBusy);
        Assert.False(h.View.IsBatchRunning);
        Assert.True(h.View.SelectAllCommand.CanExecute(null));
    }

    [Fact]
    public async Task DisposingWhileSandboxesAreRemovedReleasesTheGateAndDoesNotThrow()
    {
        var h = new Harness();
        await h.LoadAsync(Entry(first), Entry(second));
        await h.SelectAsync(first, second);
        var deleting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new ManualResetEventSlim();
        h.Locks[first] = h.Removing(Entry(first), () =>
        {
            deleting.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10));
        });

        var running = h.View.RemoveSelectedAsync();
        await deleting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        h.Dispose();
        Assert.False(h.Gate.IsBusy);
        release.Set();
        await running.Within();

        Assert.Equal([first], h.Store.Acquired);
        Assert.False(h.Gate.IsBusy);
    }

    [Fact]
    public void OnlyTheRemovalOfOneSandboxEverDeletesAndTheBatchCallsItOnce()
    {
        var root = SourceTree.Root();
        var selection = SourceTree.ReadCode(@"src\PodWin.Presentation\RetainedSandboxStorageViewModel.Selection.cs");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(selection, @"\.RemoveConfirmedAsync\("));
        Assert.DoesNotContain("Directory.Delete", selection, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Delete", selection, StringComparison.Ordinal);
        // Where a store deletes is named here, so that a second place that deletes retained data can't slip in.
        string[] mentions = [.. Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal) && !file.Contains(@"\bin\", StringComparison.Ordinal))
            .Where(file => SourceTree.StripCommentsAndLiterals(File.ReadAllText(file)).Contains("DeleteAndVerify", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(root, file))
            .Order(StringComparer.Ordinal)];
        Assert.Equal(
        [
            @"src\PodWin.App\AgentSandboxes\PrivateSessionStorage.RetainedSandboxes.cs",
            @"src\PodWin.App\NativeSmokeSandboxServices.cs",
            @"src\PodWin.Core\RetainedSandboxStorage.cs"
        ], mentions);
    }

    [Fact]
    public void NoMcpToolCanReachTheStorageOperations()
    {
        var root = SourceTree.Root();
        // The MCP code sees only the core contracts: no presentation, no app, no view model that could start a removal. The
        // command line for people is the one other library, and it hides what it references itself.
        var references = System.Xml.Linq.XDocument
            .Load(Path.Combine(root, "src", "PodWin.McpServer", "PodWin.McpServer.csproj"))
            .Descendants("ProjectReference").Select(element => (string)element.Attribute("Include")!).ToArray();
        Assert.Equal([@"..\PodWin.Core\PodWin.Core.csproj", @"..\PodWin.CommandLine\PodWin.CommandLine.csproj"], references);
        Assert.DoesNotContain(
            typeof(PodWin.McpServer.SandboxMcpTools).Assembly.GetReferencedAssemblies(), reference => reference.Name == "PodWin.Presentation");
        string[] forbidden =
        [
            "RetainedSandboxStorage", "StorageInsights", "StorageOperationGate", "SessionFolderSizeReader",
            "RemoveConfirmedAsync", "CheckRemovalsAsync", "VirtualDiskCompact"
        ];
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src", "PodWin.McpServer"), "*.cs", SearchOption.AllDirectories)
                     .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal) && !file.Contains(@"\bin\", StringComparison.Ordinal)))
        {
            var code = File.ReadAllText(file);
            foreach (var name in forbidden)
                Assert.DoesNotContain(name, code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task EveryNewTextSurvivesPseudoLocalizationWithItsPlaceholders()
    {
        var resources = LocalizationTests.resources;
        var pseudo = new Dictionary<string, string>(resources.ToDictionary(
            pair => pair.Key, pair => LocalizationTests.PseudoLocalize(pair.Value)));
        using var h = new Harness(new ResourceStrings(key => pseudo[key]));
        await h.LoadAsync(Entry(first), Entry(second));
        h.Runner.RegisteredSessions.Add(second.ToString("N"));

        await h.View.SelectAllAsync();
        var selection = h.View.SelectionText;
        await h.View.RemoveSelectedAsync();

        Assert.Contains("[", selection, StringComparison.Ordinal);
        Assert.NotEmpty(h.Confirmation.Content!.Title);
        Assert.Contains("[", h.Confirmation.Content.Title, StringComparison.Ordinal);
        Assert.Contains("[", h.View.Notice, StringComparison.Ordinal);
        Assert.NotEmpty(h.View.BatchResults);
        Assert.All(h.View.BatchResults, result => Assert.DoesNotContain("{", result.Text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChangingTheSelectionRaisesCommandAndTextNotificationsForThePage()
    {
        using var h = new Harness();
        await h.LoadAsync(Entry(first));
        List<string?> changes = [];
        ((INotifyPropertyChanged)h.View).PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        var commandChanges = 0;
        h.View.RemoveSelectedCommand.CanExecuteChanged += (_, _) => commandChanges++;

        await h.Item(first).RequestSelectionAsync(true);

        Assert.Contains(nameof(RetainedSandboxStorageViewModel.SelectionText), changes);
        Assert.Contains(nameof(RetainedSandboxStorageViewModel.HasSelection), changes);
        Assert.Contains(nameof(RetainedSandboxStorageViewModel.SelectedCount), changes);
        Assert.True(commandChanges > 0);
    }
}
