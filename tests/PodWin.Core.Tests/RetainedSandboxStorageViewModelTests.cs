using System.Collections.Immutable;
using System.Globalization;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RetainedSandboxStorageViewModelTests
{
    private static readonly Guid id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly TimeZoneInfo zone =
        TimeZoneInfo.CreateCustomTimeZone("podwin-retained-test", new(2, 0, 0), "+02:00", "+02:00");

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 bytes")]
    [InlineData(1023, "1,023 bytes")]
    [InlineData(1024, "1.00 KB")]
    [InlineData(1536, "1.50 KB")]
    [InlineData(528384, "516 KB")]
    [InlineData(1048575, "1,023 KB")]
    [InlineData(3221225472, "3.00 GB")]
    [InlineData(3435973836, "3.19 GB")]
    [InlineData(1099511627776, "1.00 TB")]
    public void FormatSizeUsesExactTruncatingDiskUnits(long bytes, string expected) =>
        Assert.Equal(expected, RetainedSandboxStorageText.FormatSize(LocalizationTests.English, bytes));

    [Theory]
    [InlineData(RuntimeChannel.Direct, @"%LOCALAPPDATA%\PodWin.Sandboxes.Direct")]
    [InlineData(RuntimeChannel.Store, @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store")]
    public void DisplayRootMatchesTheChannelLiterals(RuntimeChannel runtimeChannel, string expected) =>
        Assert.Equal(expected, RetainedSandboxStorageText.DisplayRoot(runtimeChannel));

    [Fact]
    public async Task RowsExposeOnlyVerifiedMeasuredStorageAndNoRemovalForUnverifiableStates()
    {
        var ids = Enumerable.Range(0, 5).Select(index =>
            Guid.Parse($"00000000-0000-4000-8000-{index + 1:D12}")).ToArray();
        var entries = new[]
        {
            Entry(ids[0], RetainedSandboxStorageState.Removable, 1048576),
            Entry(ids[1], RetainedSandboxStorageState.PartiallyRemoved, 4096),
            Entry(ids[2], RetainedSandboxStorageState.InUse, 9999),
            Entry(ids[3], RetainedSandboxStorageState.Unverifiable, 9999,
                RetainedSandboxStorageIssue.Link),
            Entry(ids[4], RetainedSandboxStorageState.Unreadable, 9999, errorCode: unchecked((int)0x80070005))
        };
        using var h = CreateHarness(entries);

        await h.View.RefreshAsync(default);

        Assert.Equal(["Retained", "Partially removed", "In use", "Can't verify", "Couldn't read"],
            h.View.Items.Select(item => item.StatusText));
        Assert.True(h.View.Items[0].CanRemove);
        Assert.True(h.View.Items[1].CanRemove);
        Assert.All(h.View.Items.Skip(2), item => Assert.False(item.CanRemove));
        Assert.Equal("Disk space 1.00 MB · Last used " +
            entryTime.ToOffset(zone.BaseUtcOffset).ToString("g", CultureInfo.CurrentCulture),
            h.View.Items[0].Caption);
        Assert.Equal("Disk space 4.00 KB · Last used " +
            entryTime.ToOffset(zone.BaseUtcOffset).ToString("g", CultureInfo.CurrentCulture),
            h.View.Items[1].Caption);
        Assert.All(h.View.Items.Skip(2), item =>
            Assert.Equal("Disk space not measured", item.Caption));
        Assert.Contains("link or junction", h.View.Items[3].Detail, StringComparison.Ordinal);
        Assert.Contains("Agent Sandboxes and opt-in MCP", h.View.Items[3].Detail, StringComparison.Ordinal);
        Assert.False(h.View.Items[3].RemoveCommand.CanExecute(null));
        Assert.Equal("Verified retained data uses 1.00 MB on this PC.", h.View.SummaryText);
        Assert.True(h.View.HasSummary);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, @"%LOCALAPPDATA%\PodWin.Sandboxes.Direct")]
    [InlineData(RuntimeChannel.Store, @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store")]
    public async Task ConsentUsesFreshCheckedEntryAndExactChannelContent(
        RuntimeChannel runtimeChannel, string displayRoot)
    {
        var oldEntry = Entry(id, RetainedSandboxStorageState.Removable, 1048576);
        var freshEntry = Entry(id, RetainedSandboxStorageState.Removable, 3221225472,
            relativeFiles: ["owner-v2.json", @"storage\storage.vhdx"]);
        using var h = CreateHarness([oldEntry], runtimeChannel);
        h.Store.ExplicitEntries = [freshEntry];
        h.View.AttachConfirmation(h.Confirmation);
        h.Confirmation.Accept = false;
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);

        await h.View.RemoveAsync(item);

        Assert.Equal(1, h.Confirmation.Calls);
        var consent = Assert.IsType<ConsentContent>(h.Confirmation.Content);
        Assert.Equal($"Permanently remove retained data for sandbox {id.ToString("N")[..8]}?", consent.Title);
        Assert.Equal("Remove permanently", consent.PrimaryButton);
        Assert.Equal("Cancel", consent.CloseButton);
        Assert.Equal(ConsentTone.Caution, consent.Tone);
        Assert.Equal(
            [
                ("Sandbox ID", id.ToString("D")),
                ("Folder", displayRoot + @"\" + id.ToString("N")),
                ("Files", "owner-v2.json" + Environment.NewLine + @"storage\storage.vhdx"),
                ("Disk space", "3.00 GB (3,221,225,472 bytes)"),
                ("Last used", entryTime.ToOffset(zone.BaseUtcOffset).ToString("g", CultureInfo.CurrentCulture))
            ],
            consent.Fields.Select(field => (field.Label, field.Value)));
        Assert.Equal([true, true, true, false, false], consent.Fields.Select(field => field.Monospace));
        Assert.Contains("can't be undone", consent.Explanation, StringComparison.Ordinal);
        Assert.Contains("Agents can't request this action", consent.Explanation, StringComparison.Ordinal);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal("Removal canceled. Nothing was removed.", h.View.Notice);
    }

    [Fact]
    public async Task RowCanCopyItsFolderWithoutDispatchingRuntimeWork()
    {
        using var h = CreateHarness([Entry(id)]);
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);
        var clipboard = new RecordingClipboard();

        Assert.Equal("RetainedSandboxCopyPath_" + id.ToString("N"),
            RetainedSandboxStorageItemViewModel.CopyPathAutomationId(id));
        Assert.Equal("Copy retained sandbox folder path " + item.FolderText, item.CopyPathName);

        h.View.CopyPath(item, clipboard);
        Assert.Equal(item.FolderText, clipboard.Text);
        Assert.Equal(ClipboardWriteOptions.Private, clipboard.Options);
        Assert.Equal("Retained sandbox folder path copied.", h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Success, h.View.NoticeKind);
        Assert.Equal(1, h.Store.ReadCalls);
        Assert.Equal(0, h.Runner.Calls);
    }

    // The bar says its severity and message when it opens, and nothing when an open bar shows a new result. So a notice that
    // replaces an open one keeps the bar open, because closing it would make WinUI say that it was dismissed, and is said
    // through OpenNoticeChanged, also when the text is the same. The severity is in place before the message.
    [Fact]
    public async Task ANoticeThatReplacesAnOpenOneKeepsTheBarOpenAndIsSaidOnce()
    {
        using var h = CreateHarness([Entry(id)]);
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);
        var shown = new List<(string Notice, RetainedStorageNoticeKind Kind)>();
        h.View.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RetainedSandboxStorageViewModel.Notice))
                shown.Add((h.View.Notice, h.View.NoticeKind));
        };
        var said = new List<string>();
        h.View.OpenNoticeChanged += (_, _) => said.Add(h.View.Notice);

        h.View.CopyPath(item, new RecordingClipboard());
        Assert.Empty(said);
        h.View.ReportPathCopied(false);
        h.View.CopyPath(item, new RecordingClipboard());
        h.View.CopyPath(item, new RecordingClipboard());

        const string copied = "Retained sandbox folder path copied.";
        var failed = LocalizationTests.English.GetString("RetainedSandboxPathCopyFailed");
        Assert.Equal(
            [
                (copied, RetainedStorageNoticeKind.Success),
                (failed, RetainedStorageNoticeKind.Warning),
                (copied, RetainedStorageNoticeKind.Success)
            ],
            shown);
        Assert.Equal([failed, copied, copied], said);
    }

    [Fact]
    public async Task ClearingTheNoticeClosesTheBarWithoutSayingAnything()
    {
        using var h = CreateHarness([Entry(id)]);
        await h.View.RefreshAsync(default);
        var said = 0;
        h.View.OpenNoticeChanged += (_, _) => said++;
        h.View.CopyPath(Assert.Single(h.View.Items), new RecordingClipboard());
        Assert.True(h.View.HasNotice);

        await h.View.RefreshAsync(default);

        Assert.False(h.View.HasNotice);
        Assert.Equal(0, said);
    }

    [Fact]
    public async Task DeclineOrMissingConfirmationNeverAcquires()
    {
        using var h = CreateHarness([Entry(id)]);
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);

        await h.View.RemoveAsync(item);
        h.View.AttachConfirmation(h.Confirmation);
        h.Confirmation.Accept = false;
        await h.View.RemoveAsync(item);

        Assert.Equal(1, h.Confirmation.Calls);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal("Removal canceled. Nothing was removed.", h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Informational, h.View.NoticeKind);
    }

    [Fact]
    public async Task RefusalBeforeConfirmationShowsNoDialog()
    {
        using var h = CreateHarness([Entry(id)]);
        h.Runner.Output = EnvironmentJson(id.ToString("N"));
        h.View.AttachConfirmation(h.Confirmation);
        await h.View.RefreshAsync(default);

        await h.View.RemoveAsync(Assert.Single(h.View.Items));

        Assert.Equal(0, h.Confirmation.Calls);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.StartsWith("WSLc still lists sandbox 0f8fad5b", h.View.Notice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("declined")]
    [InlineData("refusal")]
    [InlineData("success")]
    [InlineData("refresh-failure")]
    [InlineData("exception")]
    public async Task OperationEndedFiresOnceAfterBusyClears(string outcome)
    {
        using var h = CreateHarness([Entry(id)]);
        h.View.AttachConfirmation(h.Confirmation);
        var ended = new List<(Guid Id, bool Busy, bool Working)>();
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);
        h.View.OperationEnded += endedId => ended.Add((endedId, h.View.IsBusy, item.IsWorking));
        switch (outcome)
        {
            case "declined":
                h.Confirmation.Accept = false;
                break;
            case "refusal":
                h.Runner.Output = EnvironmentJson(id.ToString("N"));
                break;
            case "success":
                h.Confirmation.Accept = true;
                break;
            case "refresh-failure":
                h.Confirmation.Accept = true;
                h.Store.Lock = new FakeRemovalLock
                {
                    DeleteAction = () => h.Store.ReadException = new IOException("synthetic post-removal read")
                };
                break;
            case "exception":
                h.Confirmation.Failure = new IOException("synthetic confirmation failure");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null);
        }

        await h.View.RemoveAsync(item);

        Assert.Equal([(id, false, false)], ended);
    }

    [Fact]
    public async Task OperationEndedIsNotRaisedForBusyReturnOrAfterDisposal()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var h = CreateHarness([Entry(id)]);
        h.Runner.Action = async token =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        await h.View.RefreshAsync(default);
        var ended = 0;
        h.View.OperationEnded += _ => ended++;
        var removal = h.View.RemoveAsync(Assert.Single(h.View.Items));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await h.View.RemoveAsync(Assert.Single(h.View.Items));
        Assert.Equal(0, ended);

        h.View.Dispose();
        await removal.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, ended);
    }

    [Fact]
    public async Task CancelDuringCheckingChangesNothingAndClearsBusyState()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var h = CreateHarness([Entry(id)]);
        h.Runner.Action = async token =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        h.View.AttachConfirmation(h.Confirmation);
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);

        var removal = h.View.RemoveAsync(item);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(item.IsCancelable);
        Assert.True(h.View.IsBusy);
        item.CancelCommand.Execute(null);
        await removal.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Removal canceled. Nothing was removed.", h.View.Notice);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.False(h.View.IsBusy);
        Assert.False(item.IsWorking);
    }

    [Fact]
    public async Task CancelBecomesUnavailableOnceRemovalStarts()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var itemLock = new FakeRemovalLock
        {
            Result = new(id, RetainedSandboxRemovalOutcome.Removed, RetainedSandboxRemovalRefusal.None,
                4096, 0, null),
            DeleteAction = () =>
            {
                entered.SetResult();
                release.Task.GetAwaiter().GetResult();
            }
        };
        using var h = CreateHarness([Entry(id)]);
        h.Store.Lock = itemLock;
        h.View.AttachConfirmation(h.Confirmation);
        h.Confirmation.Accept = true;
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);

        var removal = h.View.RemoveAsync(item);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(item.IsCancelable);
        Assert.False(item.CancelCommand.CanExecute(null));
        Assert.Equal("Removing… This can't be canceled.", item.PhaseText);
        h.View.Cancel(item);
        release.SetResult();
        await removal.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Removed 4.00 KB of retained data for sandbox 0f8fad5b. PodWin verified that its folder no longer exists.",
            h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Success, h.View.NoticeKind);
        Assert.Equal(1, itemLock.DeleteCalls);
    }

    [Fact]
    public async Task GuidEmptyIsRefusedBeforeAnyServiceReadOrDispatch()
    {
        using var h = CreateHarness([]);
        var item = new RetainedSandboxStorageItemViewModel(h.View,
            Entry(Guid.Empty, RetainedSandboxStorageState.Removable, 4096));

        await h.View.RemoveAsync(item);

        Assert.StartsWith("PodWin can't verify everything", h.View.Notice, StringComparison.Ordinal);
        Assert.Equal(0, h.Store.ReadCalls);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal(0, h.Runner.Calls);
        Assert.Equal(0, h.Confirmation.Calls);
    }

    [Fact]
    public async Task ReadFailureKeepsRowsAndShowsAnErrorNotice()
    {
        using var h = CreateHarness([Entry(id)]);
        await h.View.RefreshAsync(default);
        var row = Assert.Single(h.View.Items);
        h.Store.ReadException = new IOException("synthetic");

        await h.View.RefreshAsync(default);

        Assert.Same(row, Assert.Single(h.View.Items));
        Assert.Contains("couldn't read its sandbox storage folder", h.View.Notice, StringComparison.Ordinal);
        Assert.Equal(RetainedStorageNoticeKind.Error, h.View.NoticeKind);
    }

    [Fact]
    public async Task SuccessfulBackgroundRefreshClearsEarlierReadFailureNotice()
    {
        using var h = CreateHarness([Entry(id)]);
        h.Store.ReadException = new IOException("synthetic background read failure");
        h.View.Activate();
        await h.Dispatcher.WaitForEnqueueCountAsync(2).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(h.View.HasNotice);
        Assert.Equal(RetainedStorageNoticeKind.Error, h.View.NoticeKind);

        h.Store.ReadException = null;
        var before = h.Dispatcher.EnqueueCalls;
        h.Manager.Notify();
        await h.Dispatcher.WaitForEnqueueCountAsync(before + 2).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.View.HasNotice);
        Assert.Empty(h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.None, h.View.NoticeKind);
    }

    [Fact]
    public async Task DestroyChangedSettlesRepeatedInnerNotFoundWithoutExplicitRefresh()
    {
        using var h = CreateHarness([]);
        h.View.Activate();
        await h.Dispatcher.WaitForEnqueueCountAsync(2).WaitAsync(TimeSpan.FromSeconds(5));
        var reads = 0;
        var missing = Entry(id, RetainedSandboxStorageState.Unreadable,
            errorCode: unchecked((int)0x80070003));
        h.Store.ReadAction = _ =>
        {
            reads++;
            return reads <= 2 ? [missing] : [Entry(id)];
        };
        h.Service.DelayAsync = static (_, _) => Task.CompletedTask;

        h.Manager.Notify();
        var item = await WaitForSingleItemAsync(h.View);

        Assert.Equal(id, item.Id);
        Assert.True(item.CanRemove);
        Assert.Equal(RetainedSandboxStorageState.Removable, item.Entry.State);
        Assert.Equal(3, reads);
    }

    [Fact]
    public async Task PersistentInnerNotFoundRemainsVisibleButNeverRemovable()
    {
        using var h = CreateHarness([]);
        var reads = 0;
        var missing = Entry(id, RetainedSandboxStorageState.Unreadable,
            errorCode: unchecked((int)0x80070003));
        h.Store.ReadAction = _ =>
        {
            reads++;
            return [missing];
        };
        h.Service.DelayAsync = static (_, _) => Task.CompletedTask;

        h.View.Activate();
        var item = await WaitForSingleItemAsync(h.View);

        Assert.Equal(RetainedSandboxStorageState.Unreadable, item.Entry.State);
        Assert.False(item.CanRemove);
        Assert.False(item.RemoveCommand.CanExecute(null));
        Assert.Empty(item.Entry.Objects);
        Assert.Equal(5, reads);
    }

    [Fact]
    public async Task VerifiedRemovalKeepsSuccessNoticeWhenPostOperationRefreshFails()
    {
        using var h = CreateHarness([Entry(id)]);
        h.View.AttachConfirmation(h.Confirmation);
        h.Confirmation.Accept = true;
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);
        h.Store.Lock = new FakeRemovalLock
        {
            DeleteAction = () => h.Store.ReadException = new IOException("synthetic post-removal read")
        };

        await h.View.RemoveAsync(item);

        Assert.Equal(
            "Removed 4.00 KB of retained data for sandbox 0f8fad5b. PodWin verified that its folder no longer exists.",
            h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Success, h.View.NoticeKind);
        Assert.Same(item, Assert.Single(h.View.Items));
    }

    [Fact]
    public async Task BackgroundChangedRefreshKeepsOperationOutcomeNotice()
    {
        using var h = CreateHarness([Entry(id)]);
        h.View.AttachConfirmation(h.Confirmation);
        h.Confirmation.Accept = true;
        h.View.Activate();
        await h.Dispatcher.WaitForEnqueueCountAsync(2).WaitAsync(TimeSpan.FromSeconds(5));
        var item = Assert.Single(h.View.Items);

        await h.View.RemoveAsync(item);
        var notice = h.View.Notice;
        Assert.Equal(
            "Removed 4.00 KB of retained data for sandbox 0f8fad5b. PodWin verified that its folder no longer exists.",
            notice);
        var before = h.Dispatcher.EnqueueCalls;
        h.Manager.Notify();
        await h.Dispatcher.WaitForEnqueueCountAsync(before + 2).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(notice, h.View.Notice);
        Assert.Equal(RetainedStorageNoticeKind.Success, h.View.NoticeKind);
    }

    [Fact]
    public async Task ProgressExceptionAfterRemovingShowsIncompleteNotice()
    {
        var failure = new IOException("synthetic progress failure");
        using var h = CreateHarness([Entry(id)]);
        h.View.AttachConfirmation(h.Confirmation);
        h.Confirmation.Accept = true;
        await h.View.RefreshAsync(default);
        var item = Assert.Single(h.View.Items);
        h.Dispatcher.ThrowAfterEnqueue(h.Dispatcher.EnqueueCalls + 2, failure);

        await h.View.RemoveAsync(item);

        var expected = RetainedSandboxStorageText.Notice(LocalizationTests.English,
            new(id, RetainedSandboxRemovalOutcome.Incomplete, RetainedSandboxRemovalRefusal.None,
                0, null, failure.HResult));
        Assert.Equal(expected.Text, h.View.Notice);
        Assert.Equal(expected.Kind, h.View.NoticeKind);
        Assert.DoesNotContain("couldn't check", h.View.Notice, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Nothing was removed", h.View.Notice, StringComparison.Ordinal);
        Assert.Equal(1, h.Store.AcquireCalls);
        Assert.Equal(0, h.Store.Lock!.DeleteCalls);
    }

    [Fact]
    public void NoticeMappingIsExactAndHonest()
    {
        var strings = LocalizationTests.English;
        const int error = unchecked((int)0x80070091);
        Assert.Equal(
            ("Removal of retained data for sandbox 0f8fad5b didn't finish (0x80070091). Verified removed: 512 KB. Still in its folder: 4.00 KB. Try again, or see Troubleshooting.",
                RetainedStorageNoticeKind.Warning),
            RetainedSandboxStorageText.Notice(strings, new(id, RetainedSandboxRemovalOutcome.Incomplete,
                RetainedSandboxRemovalRefusal.None, 524288, 4096, error)));
        Assert.Equal(
            ("Removal of retained data for sandbox 0f8fad5b didn't finish (0x80070091). Verified removed: 512 KB. PodWin couldn't measure what remains. Refresh and try again, or see Troubleshooting.",
                RetainedStorageNoticeKind.Warning),
            RetainedSandboxStorageText.Notice(strings, new(id, RetainedSandboxRemovalOutcome.Incomplete,
                RetainedSandboxRemovalRefusal.None, 524288, null, error)));
        Assert.Equal(
            ("PodWin couldn't remove retained data for sandbox 0f8fad5b (0x80070005). Nothing was removed.",
                RetainedStorageNoticeKind.Error),
            RetainedSandboxStorageText.Notice(strings, new(id, RetainedSandboxRemovalOutcome.Failed,
                RetainedSandboxRemovalRefusal.None, 0, null, unchecked((int)0x80070005))));
    }

    [Fact]
    public async Task UnavailableStorageShowsNoListOrEmptyState()
    {
        using var h = CreateHarness([], available: false);

        await h.View.RefreshAsync(default);

        Assert.False(h.View.HasItems);
        Assert.False(h.View.IsEmpty);
        Assert.True(h.View.HasNotice);
        Assert.Equal(RetainedStorageNoticeKind.Informational, h.View.NoticeKind);
        Assert.Contains("unavailable on this launch", h.View.Notice, StringComparison.Ordinal);
        Assert.False(h.View.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public async Task PseudoLocaleResourcesReachRowsConsentAndNotices()
    {
        var localized = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(element => (string)element.Attribute("name")!,
                element => LocalizationTests.PseudoLocalize((string)element.Element("value")!));
        using var h = CreateHarness([Entry(id)], strings: new ResourceStrings(key => localized[key]));
        h.View.AttachConfirmation(h.Confirmation);
        h.Confirmation.Accept = false;
        await h.View.RefreshAsync(default);
        var row = Assert.Single(h.View.Items);
        Assert.Equal(localized["RetainedSandboxStatusRemovable"], row.StatusText);
        Assert.Contains(localized["RetainedSandboxCaptionSize"].Split('{')[0], row.Caption, StringComparison.Ordinal);

        await h.View.RemoveAsync(row);

        Assert.Equal(localized["RetainedSandboxResultCanceled"], h.View.Notice);
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, localized["RetainedSandboxRemoveTitle"], "0f8fad5b"),
            h.Confirmation.Content!.Title);
    }

    private static RetainedSandboxStorageEntry Entry(Guid id,
        RetainedSandboxStorageState state = RetainedSandboxStorageState.Removable, long bytes = 4096,
        RetainedSandboxStorageIssue issue = RetainedSandboxStorageIssue.None, int? errorCode = null,
        string[]? relativeFiles = null)
    {
        ImmutableArray<RetainedSandboxStorageObject> objects = state is
            RetainedSandboxStorageState.Removable or RetainedSandboxStorageState.PartiallyRemoved
            ? CreateObjects(bytes, relativeFiles)
            : [];
        return new(id, state, issue, objects, errorCode);
    }

    private static ImmutableArray<RetainedSandboxStorageObject> CreateObjects(long bytes, string[]? paths)
    {
        var files = paths ?? ["owner-v2.json"];
        var builder = ImmutableArray.CreateBuilder<RetainedSandboxStorageObject>();
        foreach (var path in files)
            builder.Add(new(path, false, 1, (ulong)builder.Count + 1,
                files.Length == 1 ? bytes : path == files[0] ? Math.Min(4096, bytes) : Math.Max(0, bytes - 4096),
                entryTime));
        if (files.Contains(@"storage\storage.vhdx", StringComparer.Ordinal) ||
            files.Contains(@"storage\swap.vhdx", StringComparer.Ordinal))
            builder.Add(new("storage", true, 0, 0, 0, entryTime));
        return builder.ToImmutable();
    }

    private static readonly DateTimeOffset entryTime = new(2026, 11, 20, 15, 30, 0, TimeSpan.Zero);

    private static Harness CreateHarness(IEnumerable<RetainedSandboxStorageEntry> entries,
        RuntimeChannel channel = RuntimeChannel.Direct, bool available = true, IUiStrings? strings = null)
    {
        var store = new FakeStore
        {
            IsAvailable = available,
            Entries = entries.ToImmutableArray()
        };
        var manager = new FakeManager();
        var runner = new FakeRunner();
        var prerequisites = new FakePrerequisites();
        var dispatcher = new ImmediateDispatcher();
        var service = new RetainedSandboxStorageService(
            store, manager, new WslcClient(runner), prerequisites);
        var language = strings ?? LocalizationTests.English;
        var view = new RetainedSandboxStorageViewModel(service, manager,
            dispatcher, language,
            channel == RuntimeChannel.Direct ? PodWinChannelCapabilities.Direct : PodWinChannelCapabilities.Store,
            new FixedTimeProvider(zone));
        return new(view, service, store, manager, runner, dispatcher);
    }

    private static async Task<RetainedSandboxStorageItemViewModel> WaitForSingleItemAsync(
        RetainedSandboxStorageViewModel view)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (view.Items.Count != 1)
            await Task.Delay(10, timeout.Token);
        return view.Items[0];
    }

    private static string EnvironmentJson(string? sessionName = null)
    {
        var sessions = sessionName is null
            ? "[]"
            : $"[{{\"ID\":17,\"Name\":\"{sessionName}\"}}]";
        return "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.4\"," +
            "\"Sessions\":" + sessions + "}}";
    }

    private sealed class Harness(
        RetainedSandboxStorageViewModel view, RetainedSandboxStorageService service,
        FakeStore store, FakeManager manager, FakeRunner runner,
        ImmediateDispatcher dispatcher)
        : IDisposable
    {
        public RetainedSandboxStorageViewModel View => view;
        public RetainedSandboxStorageService Service => service;
        public FakeStore Store => store;
        public FakeManager Manager => manager;
        public FakeRunner Runner => runner;
        public ImmediateDispatcher Dispatcher => dispatcher;
        public RecordingConfirmation Confirmation { get; } = new();
        public void Dispose() => view.Dispose();
    }

    private sealed class FakeStore : IRetainedSandboxStore
    {
        public bool IsAvailable { get; set; } = true;
        public ImmutableArray<RetainedSandboxStorageEntry> Entries { get; set; } = [];
        public ImmutableArray<RetainedSandboxStorageEntry>? ExplicitEntries { get; set; }
        public Func<Guid?, ImmutableArray<RetainedSandboxStorageEntry>>? ReadAction { get; set; }
        public Exception? ReadException { get; set; }
        public FakeRemovalLock? Lock { get; set; }
        public int ReadCalls { get; private set; }
        public int AcquireCalls { get; private set; }
        public ImmutableArray<RetainedSandboxStorageEntry> Read(Guid? sandboxId, CancellationToken token)
        {
            ReadCalls++;
            if (ReadException is not null)
                throw ReadException;
            if (ReadAction is not null)
                return ReadAction(sandboxId);
            if (sandboxId is null)
                return Entries;
            return ExplicitEntries ?? Entries.Where(entry => entry.SandboxId == sandboxId).ToImmutableArray();
        }
        public IRetainedSandboxRemovalLock Acquire(RetainedSandboxStorageEntry confirmed)
        {
            AcquireCalls++;
            return Lock ??= new FakeRemovalLock
            {
                Result = new(confirmed.SandboxId, RetainedSandboxRemovalOutcome.Removed,
                    RetainedSandboxRemovalRefusal.None, confirmed.AllocatedBytes ?? 0, 0, null)
            };
        }
    }

    private sealed class FakeRemovalLock : IRetainedSandboxRemovalLock
    {
        public RetainedSandboxRemovalResult Result { get; init; } = new(
            id, RetainedSandboxRemovalOutcome.Removed, RetainedSandboxRemovalRefusal.None, 4096, 0, null);
        public Action? DeleteAction { get; init; }
        public int DeleteCalls { get; private set; }
        public RetainedSandboxRemovalResult DeleteAndVerify()
        {
            DeleteCalls++;
            DeleteAction?.Invoke();
            return Result;
        }
        public void Dispose() { }
    }

    private sealed class FakeManager : ISandboxManager
    {
        public event EventHandler? Changed;
        public int ListCalls { get; private set; }
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            ListCalls++;
            return Task.FromResult<ImmutableArray<SandboxInstance>>([]);
        }
        public void Notify() => Changed?.Invoke(this, EventArgs.Empty);
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            throw new NotSupportedException();
        public Task KillAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public Task DestroyAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public string Output { get; set; } = EnvironmentJson();
        public Func<CancellationToken, Task>? Action { get; set; }
        public int Calls { get; private set; }
        public async Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls++;
            if (Action is not null)
                await Action(cancellationToken);
            return new(0, Output, "");
        }
    }

    private sealed class FakePrerequisites : IRuntimePrerequisites
    {
        public Task<RuntimePrerequisiteReport> CheckAsync(
            RuntimeOperation operation, CancellationToken cancellationToken) =>
            Task.FromResult(new RuntimePrerequisiteReport([]));
    }

    private sealed class RecordingConfirmation : IRetainedStorageConfirmation
    {
        public bool Accept { get; set; }
        public Exception? Failure { get; set; }
        public int Calls { get; private set; }
        public ConsentContent? Content { get; private set; }
        public Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token)
        {
            Calls++;
            Content = content;
            if (Failure is not null)
                return Task.FromException<bool>(Failure);
            return Task.FromResult(Accept);
        }
    }

    private sealed class RecordingClipboard : IClipboardTextWriter
    {
        public string? Text { get; private set; }
        public ClipboardWriteOptions Options { get; private set; }
        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Text = text;
            Options = options;
            return true;
        }
    }

    private sealed class ImmediateDispatcher : IAgentSandboxDispatcher
    {
        private readonly object sync = new();
        private TaskCompletionSource? waiter;
        private int target;
        private int invoked;
        private int completed;
        private int throwAfter;
        private Exception? failure;
        public int EnqueueCalls => Volatile.Read(ref completed);
        public void ThrowAfterEnqueue(int call, Exception exception)
        {
            throwAfter = call;
            failure = exception;
        }
        public Task WaitForEnqueueCountAsync(int count)
        {
            lock (sync)
            {
                if (completed >= count) return Task.CompletedTask;
                target = count;
                waiter = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return waiter.Task;
            }
        }
        public bool TryEnqueue(Action action)
        {
            var call = Interlocked.Increment(ref invoked);
            action();
            var count = Interlocked.Increment(ref completed);
            lock (sync)
                if (count >= target && waiter is not null)
                {
                    waiter.TrySetResult();
                    waiter = null;
                }
            if (call == throwAfter) throw failure!;
            return true;
        }
    }

    private sealed class FixedTimeProvider(TimeZoneInfo zone) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => zone;
    }
}
