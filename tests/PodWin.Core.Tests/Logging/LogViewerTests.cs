using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using PodWin.Presentation;
using PodWin.Presentation.Logging;
using Serilog.Events;

namespace PodWin.Core.Tests.Logging;

public sealed class LogViewerTests : IDisposable
{
    private const string canary = "canary-51c8-never-show";
    private const string wslcWords = "Error response from daemon: bind source path does not exist: C:\\work\\data\\podwin-qual";
    private static readonly PodWinLogHost host = new("9.8.7", "X64", 26300);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "podwin-viewer-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private static CancellationToken Token => CancellationToken.None;

    private static LogViewerViewModel Viewer(ILogFiles files, RecentLogEvents? recent = null, LogEntryKey? target = null) =>
        new(new(files, recent), LocalizationTests.English, target, TimeZoneInfo.Utc);

    private LogViewerViewModel FolderViewer(LogEntryKey? target = null) => Viewer(new LogFolder(directory), target: target);

    private static string Line(
        int second, string level = "Information", string template = LogTemplates.Started, string properties = "", string rendered = "") =>
        $$$"""{"Timestamp":"2026-12-27T10:00:{{{second:00}}}.0000000Z","Level":"{{{level}}}","MessageTemplate":"{{{template}}}","RenderedMessage":"{{{rendered}}}","Properties":{"ProcessId":7,"Sequence":{{{second}}}{{{properties}}}}}""";

    private void Write(string name, params string[] lines)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory, name), lines);
    }

    [Fact]
    public async Task WhatTheLogWroteComesBackNewestFirstFromTheFile()
    {
        using (var log = PodWinLog.Create(directory, host))
        {
            log.Operations.Started();
            log.Operations.RunRequested(OrdinaryRunRoute.Sdk, "docker.io/team/token-service:1.2", "web");
            Assert.Throws<InvalidOperationException>(() =>
                log.Operations.Watch(WslcSdkWork.PullImage, () => throw new InvalidOperationException(wslcWords)));

            // The writer still has the file open.
            var viewer = FolderViewer();
            await viewer.LoadAsync(Token);

            Assert.Equal(3, viewer.Entries.Count);
            Assert.False(viewer.HasWarning, viewer.Warning);
            Assert.False(viewer.ShowsEmpty);
            Assert.Equal("Run requested. Route=Sdk Image=docker.io/team/token-service:1.2 Container=web.", viewer.Entries[1].Message);
            Assert.Equal(("Run", "Information"), (viewer.Entries[1].Source, viewer.Entries[1].Level));
            Assert.Equal("PodWin started.", viewer.Entries[2].Message);
            var failure = viewer.Entries[0];
            Assert.Equal(("WSLc", "Error", true), (failure.Source, failure.Level, failure.IsError));
            Assert.Equal(wslcWords, failure.Entry.WslcMessage);
            Assert.Equal(WslcSdkWork.PullImage, failure.Entry.Work);
            Assert.StartsWith("System.InvalidOperationException (0x80131509): " + wslcWords + "\n   ", failure.Entry.Exception);
        }
    }

    [Fact]
    public async Task MemoryAndFileGiveEachEventOnce()
    {
        using var log = PodWinLog.Create(directory, host);
        log.Operations.Started();
        log.Operations.Mirror(DiagnosticEvent.DiscoveryFailed, unchecked((int)0x80004005));

        var viewer = Viewer(new LogFolder(directory), log.Recent);
        await viewer.LoadAsync(Token);

        Assert.Equal(2, viewer.Entries.Count);
        Assert.Equal(viewer.Entries.Select(row => row.Entry.Key).Distinct().Count(), viewer.Entries.Count);
    }

    [Fact]
    public async Task AnEmptyLogSaysThatItIsEmptyAndNothingElse()
    {
        foreach (var make in new Action[] { () => { }, () => Write("podwin-20261227.log") })
        {
            make();
            var viewer = FolderViewer();
            await viewer.LoadAsync(Token);

            Assert.True(viewer.ShowsEmpty);
            Assert.Equal(Text("LogEmpty"), viewer.EmptyMessage);
            Assert.False(viewer.HasWarning);
            Assert.False(viewer.CanExport);
        }

        // Looking at the log makes no folder either.
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task ALogThatCannotBeReadNeverLooksLikeNoErrors()
    {
        var folder = Viewer(new Files { ListFails = true });
        await folder.LoadAsync(Token);
        Assert.Contains(Text("LogWarningFolder"), folder.Warning);
        Assert.Equal(Text("LogEmptyUnreadable"), folder.EmptyMessage);

        var file = Viewer(new Files { ["podwin-20261227.log"] = null });
        await file.LoadAsync(Token);
        Assert.Equal(Filled(Text("LogWarningFiles"), 1), file.Warning);
        Assert.Equal(Text("LogEmptyUnreadable"), file.EmptyMessage);

        var damaged = Viewer(new Files { ["podwin-20261227.log"] = "damaged\n[]\n{\"Level\":\"Error\"}\nnull\n" });
        await damaged.LoadAsync(Token);
        Assert.Equal(Filled(Text("LogWarningLines"), 4), damaged.Warning);
        Assert.Equal(Text("LogEmptyUnreadable"), damaged.EmptyMessage);

        using var log = PodWinLog.Create(null, host);
        log.Operations.Started();
        var noFile = Viewer(new Files(), log.Recent);
        await noFile.LoadAsync(Token);
        Assert.Equal(Text("LogWarningNoFile"), noFile.Warning);
        Assert.Single(noFile.Entries);

        var noFolder = Viewer(new LogFolder(null), log.Recent);
        await noFolder.LoadAsync(Token);
        Assert.Equal(Text("LogWarningFolder"), noFolder.Warning);
        Assert.Single(noFolder.Entries);
    }

    [Fact]
    public async Task ADamagedLineLeavesTheOthersAndTheLineThatIsBeingWrittenIsNoDamage()
    {
        var viewer = Viewer(new Files
        {
            ["podwin-20261226.log"] = Line(1) + "\n" + "{\"Timestamp\":\"2026" + "\n" + Line(2) + "\n",
            ["podwin-20261227.log"] = Line(3) + "\n" + Line(4)[..40]
        });
        await viewer.LoadAsync(Token);

        Assert.Equal([3L, 2L, 1L], viewer.Entries.Select(row => row.Entry.Key.Sequence));
        Assert.Equal(Filled(Text("LogWarningLines"), 1), viewer.Warning);
        Assert.Equal("3 of 3 entries", viewer.Summary);
        Assert.StartsWith($"{viewer.Summary}\r\n{viewer.Warning}\r\n", await viewer.ExportTextAsync(Token), StringComparison.Ordinal);
    }

    // A crash or a full disk cuts off a line for good. Only the newest file can have one that is still being written.
    [Fact]
    public async Task ACutOffLineInAnOlderFileIsDamageAndNeverAnEmptyLog()
    {
        var viewer = Viewer(new Files
        {
            ["podwin-20261226.log"] = Line(1)[..40],
            ["podwin-20261227.log"] = ""
        });
        await viewer.LoadAsync(Token);

        Assert.Equal(Filled(Text("LogWarningLines"), 1), viewer.Warning);
        Assert.Equal(Text("LogEmptyUnreadable"), viewer.EmptyMessage);
    }

    [Fact]
    public async Task ARefreshDuringAReadingDoesNotSayThatTheLogWasReadAgain()
    {
        using var release = new ManualResetEventSlim();
        var viewer = Viewer(new Files { ["podwin-20261227.log"] = Line(1) + "\n", Listing = release.Wait });
        var loading = viewer.LoadAsync(Token);
        await viewer.RefreshAsync(Token);
        Assert.True(viewer.IsReading);
        Assert.Equal("", viewer.Status);

        release.Set();
        await loading;
        Assert.Single(viewer.Entries);
    }

    [Fact]
    public async Task RotatedFilesAreReadTogetherInTheOrderOfTime()
    {
        Write("podwin-20261227.log", Line(2), Line(3));
        Write("podwin-20261227_001.log", Line(4), Line(5));
        Write("podwin-20261226.log", Line(1));
        Write("diagnostics.log", Line(9));

        var viewer = FolderViewer();
        await viewer.LoadAsync(Token);

        Assert.Equal([5L, 4L, 3L, 2L, 1L], viewer.Entries.Select(row => row.Entry.Key.Sequence));
    }

    [Fact]
    public async Task AVeryLongLogShowsTheNewestEntriesAndSaysSo()
    {
        var lines = new StringBuilder();
        for (var number = 0; number < LogReader.MaxEntries + 10; number++)
            lines.Append(Line(1).Replace("\"Sequence\":1", $"\"Sequence\":{number}", StringComparison.Ordinal)).Append('\n');
        var viewer = Viewer(new Files { ["podwin-20261227.log"] = lines.ToString(), ["podwin-20261226.log"] = Line(2) });
        await viewer.LoadAsync(Token);

        Assert.Equal(LogReader.MaxEntries, viewer.Entries.Count);
        Assert.Equal(LogReader.MaxEntries + 9, viewer.Entries[0].Entry.Key.Sequence);
        Assert.Equal(Filled(Text("LogSummaryNewest"), LogReader.MaxEntries, LogReader.MaxEntries),
            viewer.Summary);
    }

    [Fact]
    public async Task TheLevelAndTheSearchNarrowTheListAndAnEmptyResultIsNotAnEmptyLog()
    {
        var viewer = Viewer(new Files
        {
            ["podwin-20261227.log"] = string.Join('\n',
                Line(1), Line(2, "Warning", LogTemplates.MirroredWithoutCode, ",\"Operation\":\"ShellNotFound\""),
                Line(3, "Error", LogTemplates.UnobservedTask, ",\"Exception\":{\"Type\":\"System.IO.IOException\",\"HResult\":\"0x80131620\",\"Message\":\"needle\"}"),
                Line(4, "Fatal", LogTemplates.Unhandled, ",\"Operation\":\"UiCrash\""),
                Line(5, "Debug", LogTemplates.CommandCanceled, ",\"Area\":\"Container\",\"Verb\":\"List\",\"ElapsedMs\":3"))
        });
        await viewer.LoadAsync(Token);

        foreach (var (level, expected) in new (LogLevelFilter, long[])[]
                 {
                     (LogLevelFilter.Errors, [4, 3]), (LogLevelFilter.Warnings, [2]), (LogLevelFilter.Information, [1]),
                     (LogLevelFilter.Details, [5]), (LogLevelFilter.All, [5, 4, 3, 2, 1])
                 })
        {
            viewer.Level = level;
            Assert.Equal(expected, viewer.Entries.Select(row => row.Entry.Key.Sequence));
        }

        viewer.SearchText = " NEEDLE ";
        Assert.Equal(3, Assert.Single(viewer.Entries).Entry.Key.Sequence);
        Assert.Equal("1 of 5 entries", viewer.Summary);
        viewer.SearchText = "container list";
        Assert.Equal(5, Assert.Single(viewer.Entries).Entry.Key.Sequence);
        viewer.SearchText = "nothing has this";
        Assert.Equal(Text("LogEmptyFilter"), viewer.EmptyMessage);
        Assert.True(viewer.ShowsEmpty);
        Assert.False(viewer.CanExport);
    }

    [Fact]
    public async Task AFailedRunLinksToItsStepWithTheWordsOfWslcAndWithoutPrivateValues()
    {
        using var log = PodWinLog.Create(directory, host);
        Assert.Null(log.LastRunFailure());
        await RunAsync(log, $"{wslcWords}. env API_KEY={canary} arg --token {canary}-arg password={canary}");
        log.Operations.Mirror(DiagnosticEvent.ContainerRunCreateFailed, -1);
        var key = log.LastRunFailure();

        var viewer = FolderViewer(key);
        await viewer.LoadAsync(Token);

        Assert.False(viewer.IsTargetMissing);
        Assert.Equal(key, viewer.Selected!.Entry.Key);
        var fields = viewer.SelectedFields.ToDictionary(field => field.Id, field => field.Value);
        Assert.Equal(Text("LogStepCreate"), fields["LogEntryStep"]);
        Assert.StartsWith(wslcWords, fields["LogEntryWslc"]);
        Assert.Equal(Text("LogCauseWslcRefused"), fields["LogEntryCause"]);
        Assert.Equal(Text("LogNextWslcWords"), fields["LogEntryNext"]);
        Assert.Equal(Filled(Text("LogCodeUnknown"), "0x8000FFFF"), fields["LogEntryCode"]);

        var clipboard = new Clipboard();
        viewer.CopyDetails(clipboard);
        Assert.Equal(Text("LogCopied"), viewer.Status);
        Assert.Contains(wslcWords, clipboard.Text);
        var everything = string.Join('\n', viewer.Entries.Select(row => LogViewerViewModel.RowAccessibleName(row, LocalizationTests.English))
            .Concat(fields.Values).Append(clipboard.Text).Append(await viewer.ExportTextAsync(Token)));
        Assert.DoesNotContain(canary, everything);
    }

    [Fact]
    public async Task ARunThatWorkedAndARunBeforeItAreNotTheFailure()
    {
        using var log = PodWinLog.Create(null, host);
        await RunAsync(log, wslcWords);
        log.Operations.RunRequested(OrdinaryRunRoute.Sdk, "alpine:latest", "next");
        Assert.Null(log.LastRunFailure());

        // Without a step that failed, the result is what there is to show.
        log.Operations.RunFinished(new(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.StalePlan, null, null, null));
        var viewer = Viewer(new Files(), log.Recent, log.LastRunFailure());
        await viewer.LoadAsync(Token);
        var fields = viewer.SelectedFields.ToDictionary(field => field.Id, field => field.Value);
        Assert.Equal(Text("LogCauseStale"), fields["LogEntryCause"]);
        Assert.Equal(Text("LogNextReview"), fields["LogEntryNext"]);
        Assert.False(fields.ContainsKey("LogEntryCode"));
    }

    [Fact]
    public async Task AnEntryThatIsGoneIsSaidAndTheListIsThere()
    {
        Write("podwin-20261227.log", Line(1));
        var viewer = FolderViewer(new(DateTimeOffset.UnixEpoch, 7, 1));
        await viewer.LoadAsync(Token);

        Assert.True(viewer.IsTargetMissing);
        Assert.False(viewer.HasSelection);
        Assert.Single(viewer.Entries);
    }

    [Fact]
    public async Task ALineThatSomebodyChangedShowsNothingPrivateAnywhere()
    {
        var viewer = Viewer(new Files
        {
            ["podwin-20261227.log"] = string.Join('\n',
                Line(1, "Error", "Made up {Text}", rendered: $"password={canary} from C:\\\\Users\\\\{canary}\\\\file"),
                Line(2, "Error", LogTemplates.SdkOperationFailed,
                    $",\"Work\":\"{canary}\",\"HResult\":\"{canary}\",\"WslcMessage\":\"token: {canary}\"", $"token {canary}"),
                Line(3, "Error", LogTemplates.UnobservedTask,
                    $",\"Exception\":{{\"Type\":\"password={canary}\",\"Message\":\"secret={canary}\",\"Stack\":[\"password={canary}\",5]," +
                    $"\"Inner\":{{\"Type\":\"A.B\",\"Message\":\"pwd: {canary}\"}}}}"),
                Line(4, "Information", LogTemplates.RunRequested, $",\"Route\":\"Sdk\",\"Image\":\"a b {canary}\",\"Container\":[\"{canary}\"]"))
        });
        await viewer.LoadAsync(Token);
        Assert.Equal(4, viewer.Entries.Count);

        foreach (var row in viewer.Entries)
        {
            viewer.Open(row);
            var clipboard = new Clipboard();
            viewer.CopyDetails(clipboard);
            Assert.DoesNotContain(canary, string.Join('\n', viewer.SelectedFields.Select(field => field.Value)) +
                LogViewerViewModel.RowAccessibleName(row, LocalizationTests.English) + clipboard.Text);
        }

        Assert.DoesNotContain(canary, await viewer.ExportTextAsync(Token));
    }

    [Fact]
    public async Task ExportWritesTheEntriesOfTheListAndSaysWhatHappened()
    {
        Directory.CreateDirectory(directory);
        var viewer = Viewer(new Files { ["podwin-20261227.log"] = Line(1) + "\n" + Line(2, "Error", LogTemplates.UnobservedTask) });
        await viewer.LoadAsync(Token);
        viewer.Level = LogLevelFilter.Errors;
        var path = Path.Combine(directory, "export.txt");
        await viewer.ExportAsync(path, Token);

        var text = await File.ReadAllTextAsync(path, Token);
        Assert.Contains(LogTemplates.UnobservedTask, text);
        Assert.DoesNotContain(LogTemplates.Started, text);
        Assert.Equal("Entries exported: 1.", viewer.Status);

        await viewer.ExportAsync(Path.Combine(directory, "no-folder", "export.txt"), Token);
        Assert.Equal(Text("LogExportFailed"), viewer.Status);
        Assert.Equal("podwin-log-20261227-090503", LogViewerViewModel.ExportFileName(new(2026, 12, 27, 9, 5, 3)));
    }

    [Fact]
    public async Task ACopyThatWindowsRefusesIsSaid()
    {
        var viewer = Viewer(new Files { ["podwin-20261227.log"] = Line(1) });
        await viewer.LoadAsync(Token);
        viewer.Open(viewer.Entries[0]);
        viewer.CopyDetails(new Clipboard { Refuses = true });
        Assert.Equal(Text("LogCopyFailed"), viewer.Status);
    }

    [Fact]
    public async Task RefreshReadsTheFilesAgainAndKeepsTheOpenEntry()
    {
        var files = new Files { ["podwin-20261227.log"] = Line(1) };
        var viewer = Viewer(files);
        await viewer.LoadAsync(Token);
        viewer.Open(viewer.Entries[0]);
        files["podwin-20261227.log"] += "\n" + Line(2);
        await viewer.RefreshAsync(Token);

        Assert.Equal(2, viewer.Entries.Count);
        Assert.True(viewer.HasSelection);
        Assert.Equal(Text("LogRefreshed"), viewer.Status);
        viewer.CloseEntry();
        Assert.False(viewer.HasSelection);
        Assert.Equal("", viewer.Status);
    }

    [Theory]
    [InlineData("0x8004060C", "WslcFailureContainersBlocked", null)]
    [InlineData("0x80004005", "LogCauseWslcRefused", "LogNextWslcWords")]
    public async Task AKnownCodeHasItsCauseAndAnUnknownOneIsCalledUnknown(string code, string cause, string? next)
    {
        var viewer = Viewer(new Files
        {
            ["podwin-20261227.log"] = Line(1, "Error", LogTemplates.SdkOperationFailed,
                $",\"Work\":\"StartSession\",\"HResult\":\"{code}\",\"WslcMessage\":\"refused\"")
        });
        await viewer.LoadAsync(Token);
        viewer.Open(viewer.Entries[0]);
        var fields = viewer.SelectedFields.ToDictionary(field => field.Id, field => field.Value);
        Assert.Equal(Text(cause), fields["LogEntryCause"]);
        Assert.Equal(next is null ? null : Text(next), fields.GetValueOrDefault("LogEntryNext"));
        Assert.Equal(Filled(Text(next is null ? "LogCodeKnown" : "LogCodeUnknown"), code),
            fields["LogEntryCode"]);
    }

    // Every step, level, source and cause has its text, so no entry can fail to open.
    [Fact]
    public async Task EveryKindOfEntryHasTexts()
    {
        var lines = Enum.GetNames<RunLogStage>().Select(stage => $",\"Stage\":\"{stage}\"")
            .Concat(Enum.GetNames<WslcSdkWork>().Select(work => $",\"Work\":\"{work}\""))
            .Concat(Enum.GetNames<OrdinaryContainerRunFailure>().Select(failure => $",\"Failure\":\"{failure}\""))
            .SelectMany(field => LogTemplates.All.Append(LogTemplates.Unlisted).Select(template => (field, template)))
            .Select((item, number) => Line(1, "Error", item.template, item.field)
                .Replace("\"Sequence\":1", $"\"Sequence\":{number}", StringComparison.Ordinal)).ToArray();
        var viewer = Viewer(new Files { ["podwin-20261227.log"] = string.Join('\n', lines) });
        await viewer.LoadAsync(Token);

        Assert.Equal(lines.Length, viewer.Entries.Count);
        foreach (var row in viewer.Entries)
        {
            viewer.Open(row);
            Assert.All(viewer.SelectedFields, field => Assert.False(string.IsNullOrWhiteSpace(field.Value)));
            Assert.Contains(viewer.SelectedFields, field => field.Id == "LogEntryCause");
        }
    }

    [Fact]
    public void TheBadgeCountsNewErrorsUntilThePersonLooks()
    {
        using var log = PodWinLog.Create(null, host);
        log.Operations.Unhandled(DiagnosticEvent.UiCrash, null);
        var posted = new List<Action>();
        using (var badge = new NewLogErrors(log.Recent, LocalizationTests.English, posted.Add))
        {
            Assert.Equal((1, true), (badge.Count, badge.HasNew));
            Assert.Equal(Text("LogsButtonOneNewName"), badge.AccessibleName);
            badge.Seen();
            Assert.Equal((0, false), (badge.Count, badge.HasNew));
            Assert.Equal(Text("LogsButtonName"), badge.AccessibleName);

            log.Operations.Started();
            log.Operations.UnobservedTask(new InvalidOperationException());
            log.Operations.UnobservedTask(new InvalidOperationException());
            Assert.Equal(0, badge.Count);
            Assert.Equal(2, posted.Count);
            posted.ForEach(action => action());
            Assert.Equal(Filled(Text("LogsButtonNewName"), 2), badge.AccessibleName);
        }

        log.Operations.UnobservedTask(new InvalidOperationException());
        Assert.Equal(2, posted.Count);
        using var withoutLog = new NewLogErrors(null, LocalizationTests.English, posted.Add);
        Assert.False(withoutLog.HasNew);
    }

    private static string Filled(string format, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, format, values);

    private static string Text(string key) => LocalizationTests.English.GetString(key);

    private static async Task RunAsync(PodWinLog log, string wslcMessage)
    {
        var digest = new string('a', 64);
        var plan = new OrdinaryContainerRunPlan(new RuntimeSession(7, "owned"), "docker.io/library/alpine:latest", "sha256:" + digest,
            "podwin-qual", ["--token", canary + "-arg"], ImmutableArray<OrdinaryRunPort>.Empty, OrdinaryRunRoute.Sdk,
            environment: [new("API_KEY", new RunSecretText(canary), true)]);
        log.Operations.RunRequested(plan.Route, plan.ImageReference, plan.Name);
        var result = await OrdinaryContainerRunExecutor.RunAsync(plan, OrdinaryRunQualification.Qualified,
            () => RunLogging.Observe(new RefusingSession(plan.ImageReference, digest, wslcMessage), plan, log.Operations), TimeProvider.System, Token);
        Assert.Equal(OrdinaryContainerRunOutcome.CreateFailed, result.Outcome);
        log.Operations.RunFinished(result);
    }

    // Files in memory. A file without text can't be opened.
    private sealed class Files : Dictionary<string, string?>, ILogFiles
    {
        public bool ListFails { get; init; }

        public Action? Listing { get; init; }

        public IReadOnlyList<string> List()
        {
            Listing?.Invoke();
            return ListFails ? throw new UnauthorizedAccessException() : [.. Keys];
        }

        public Stream OpenRead(string name) => this[name] is { } text
            ? new MemoryStream(Encoding.UTF8.GetBytes(text))
            : throw new IOException();
    }

    private sealed class Clipboard : IClipboardTextWriter
    {
        public bool Refuses { get; init; }
        public string Text { get; private set; } = "";

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Assert.Equal(ClipboardWriteOptions.Private, options);
            Text = text;
            return !Refuses;
        }
    }

    private sealed class RefusingSession(string image, string digest, string wslcMessage) : IOrdinaryRunNativeSession
    {
        public bool IsCapabilityAvailable() => true;
        public IReadOnlyList<OrdinaryNativeImage> ListImages() => [new(image, digest)];
        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec) => throw new OrdinaryRunNativeException(
            OrdinaryContainerRunFailure.Unclassified, unchecked((int)0x8000FFFF), new InvalidOperationException(wslcMessage));
    }
}
