using System.Diagnostics;
using System.Text.Json;
using PodWin.App;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task StorageCompactionHarnessExpectsWhatTheCardShowsAndTheFakeTracesForEveryStepOfTheJourney()
    {
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        if (!File.Exists(powershell))
            return;

        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.StorageInsightsArgument]);
        var fake = StorageServices(runtime);
        var client = new WslcClient(runtime);
        var sandboxes = new RetainedSandboxStorageService(fake, fake, client, runtime)
        {
            DelayAsync = (_, _) => Task.CompletedTask
        };
        var compaction = new DiskCompactionService(
            DiskCompactionAvailability.On, sandboxes, fake, fake, client, runtime, () => false);
        var confirmation = new StorageRecordingConfirmation();
        using var view = new StorageInsightsViewModel(
            new StorageInsightsService(fake, sandboxes), LocalizationTests.English, null, null, compaction,
            PodWinChannelCapabilities.Store)
        {
            ProgressFactory = report => new StorageImmediateProgress(report)
        };
        view.AttachConfirmation(confirmation);

        // The five measurements that the journey makes before it compacts: two visits, the canceled one, and two more.
        await view.ActivateAsync().Within();
        await view.MeasureAsync().Within();
        var third = view.MeasureAsync();
        Assert.True(SpinWait.SpinUntil(() => runtime.Trace.Split(',').Length == 3, TimeSpan.FromSeconds(10)),
            "The third measurement did not start.");
        view.CancelMeasureCommand.Execute(null);
        await third.WaitAsync(TimeSpan.FromSeconds(10));
        await view.MeasureAsync().Within();
        await view.MeasureAsync().Within();
        var prior = runtime.Trace;
        Assert.Equal(5, prior.Split(',').Length);

        var script = """
            $ErrorActionPreference = 'Stop'
            [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
            function Get-ResourceValue([string] $Name) {
                $resources = [xml](Get-Content -LiteralPath $env:PODWIN_RESW -Raw -Encoding UTF8)
                $entry = @($resources.root.data | Where-Object { $_.name -eq $Name })[0]
                if (-not $entry) { throw "Resource $Name was not found." }
                [string] $entry.value
            }
            function Get-ExpectedUiText([string] $Text) { $Text }
            $script:NativeSmokeChannel = 'Store'
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) { throw "Harness parse failed: $($errors -join '; ')" }
            foreach ($name in 'Get-RetainedStorageFolderText', 'Get-StorageSandboxIds', 'Get-StorageSessionDiskText',
                'Get-StorageCompactionTrace', 'Get-StorageCompactionExpected') {
                $wanted = $name
                $function = $ast.Find({ param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq $wanted }, $true)
                if (-not $function) { throw "$name was not found in the harness." }
                . ([scriptblock]::Create($function.Extent.Text))
            }
            [pscustomobject]@{
                Expected = Get-StorageCompactionExpected
                Traces = @(0..5 | ForEach-Object { Get-StorageCompactionTrace $env:PODWIN_PRIOR $_ })
            } | ConvertTo-Json -Depth 8 -Compress
            """;
        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new System.Text.UTF8Encoding(false)
        };
        start.Environment["PODWIN_RESW"] = Path.Combine(SourceTree.Root(), @"src\PodWin.App\Strings\en-US\Resources.resw");
        start.Environment["PODWIN_HARNESS"] = HarnessSource.ExpandedSourcePath();
        start.Environment["PODWIN_PRIOR"] = prior;
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script
                 })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(timeout.Token);
        Assert.True(process.ExitCode == 0, $"Windows PowerShell failed:\n{await error}\n{await output}");

        using var document = JsonDocument.Parse((await output).Trim());
        var expected = document.RootElement.GetProperty("Expected");
        var traces = document.RootElement.GetProperty("Traces").EnumerateArray().Select(item => item.GetString()!).ToArray();
        Assert.Equal(6, traces.Length);
        var rows = view.Rows.ToDictionary(row => row.AutomationSuffix, StringComparer.Ordinal);

        void AssertBanner(string name)
        {
            var want = expected.GetProperty(name);
            Assert.True(view.Outcome.IsOpen, name);
            Assert.Equal(want.GetProperty("Severity").GetString(), view.Outcome.Severity.ToString());
            Assert.Equal(want.GetProperty("Title").GetString(), view.Outcome.Title);
            Assert.Equal(want.GetProperty("Message").GetString(), view.Outcome.Message);
        }

        void AssertReview(ConsentContent review, string name)
        {
            var want = expected.GetProperty(name);
            Assert.Equal(want.GetProperty("Title").GetString(), review.Title);
            Assert.Equal(want.GetProperty("Explanation").GetString(), review.Explanation);
            Assert.Equal(expected.GetProperty("Primary").GetString(), review.PrimaryButton);
            Assert.Equal(expected.GetProperty("Close").GetString(), review.CloseButton);
            Assert.Equal("", review.Consequence);
            var fields = want.GetProperty("Fields").EnumerateArray().ToArray();
            Assert.Equal(fields.Length, review.Fields.Length);
            for (var index = 0; index < fields.Length; index++)
            {
                Assert.Equal(fields[index].GetProperty("Label").GetString(), review.Fields[index].Label);
                if (fields[index].GetProperty("Value").ValueKind == JsonValueKind.Null)
                    Assert.False(string.IsNullOrWhiteSpace(review.Fields[index].Value));
                else
                    Assert.Equal(fields[index].GetProperty("Value").GetString(), review.Fields[index].Value);
            }
        }

        // What is offered: the session and the two sandboxes with a measured disk, each button named for its disk.
        foreach (var offered in expected.GetProperty("Offered").EnumerateObject())
        {
            Assert.True(rows[offered.Name].OffersCompaction, offered.Name);
            Assert.Equal(offered.Value.GetString(), rows[offered.Name].CompactName);
        }
        foreach (var suffix in expected.GetProperty("NotOffered").EnumerateArray())
            Assert.False(rows[suffix.GetString()!].OffersCompaction, suffix.GetString());
        Assert.Equal(traces[0], runtime.Trace);

        // 1. The review is declined by its default.
        confirmation.Accept = false;
        await view.CompactAsync(rows["Session"]).Within();
        AssertReview(Assert.Single(confirmation.Contents), "SessionReview");
        AssertBanner("Declined");
        Assert.Equal(traces[1], runtime.Trace);

        // 2. The first compaction reports 35 percent and waits; Cancel asks for it to end, and the disk is as it was.
        confirmation.Accept = true;
        var running = view.CompactAsync(rows["Session"]);
        var runningText = expected.GetProperty("Running").GetString();
        // The percentage and the text are two properties that the progress sets one after the other, so the test waits for
        // the state that it asserts and not for the first of the two.
        Assert.True(SpinWait.SpinUntil(
                () => view.CompactionPercent == 35 && view.CompactionStatus == runningText, TimeSpan.FromSeconds(10)),
            $"The compaction did not report 35 percent. The card says: {view.CompactionStatus}");
        Assert.Equal(runningText, view.CompactionStatus);
        view.CancelCompactionCommand.Execute(null);
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        AssertBanner("Canceled");
        Assert.Equal(traces[2], runtime.Trace);

        // 3. The second one gives back 1.5 GB, and the card measures the smaller disk.
        await view.CompactAsync(rows["Session"]).Within();
        AssertBanner("Freed");
        Assert.Equal(expected.GetProperty("SessionSizeAfter").GetProperty("Name").GetString(), rows["Session"].SizeName);
        Assert.Equal(expected.GetProperty("SessionSizeAfter").GetProperty("Total").GetString(), view.TotalText);
        Assert.Equal(traces[3], runtime.Trace);

        // 4. The third finds nothing to give back.
        var ids = expected.GetProperty("Offered").EnumerateObject().Select(item => item.Name).ToArray();
        await view.CompactAsync(rows[ids[1]]).Within();
        AssertReview(confirmation.Content!, "CReview");
        AssertBanner("Nothing");
        Assert.Equal(traces[4], runtime.Trace);

        // 5. The fourth finds the disk open in another program.
        await view.CompactAsync(rows[ids[2]]).Within();
        AssertReview(confirmation.Content!, "AReview");
        AssertBanner("Refused");
        Assert.Equal(traces[5], runtime.Trace);
        Assert.False(view.IsCompacting);
        Assert.Equal(5, confirmation.Calls);
    }

    [Fact]
    public async Task StorageCompactionFakeAnswersByCallNumberTracesEveryCallAndOpensNothingOutsideItsScenario()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.StorageInsightsArgument]);
        var fake = StorageServices(runtime);
        IDiskCompactionSource source = fake;
        IVirtualDiskCompactor compactor = fake;
        var sandbox = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var session = source.FindSessionDisk(CancellationToken.None).Disk!;
        var other = new DiskCompactionDisk(DiskCompactionTarget.ForSandbox(sandbox),
            source.SandboxDiskPath(sandbox)!, 1, 10, 3_221_221_376, null, sandbox.ToString("N"));
        var percents = new System.Collections.Concurrent.ConcurrentQueue<int>();

        using var cancel = new CancellationTokenSource();
        var first = compactor.CompactAsync(session, new StorageImmediateProgress(percents.Enqueue), cancel.Token);
        Assert.True(SpinWait.SpinUntil(() => percents.Contains(35), TimeSpan.FromSeconds(10)));
        Assert.False(first.IsCompleted);
        await cancel.CancelAsync();
        var canceled = await first.WaitAsync(TimeSpan.FromSeconds(10));
        var freed = await compactor.CompactAsync(session, null, CancellationToken.None);
        var nothing = await compactor.CompactAsync(other, null, CancellationToken.None);
        var refused = await compactor.CompactAsync(other, null, CancellationToken.None);

        Assert.Equal(VirtualDiskCompactionOutcome.Canceled, canceled.Outcome);
        Assert.Equal(canceled.BytesBefore, canceled.BytesAfter);
        Assert.Equal(VirtualDiskCompactionOutcome.Completed, freed.Outcome);
        Assert.Equal(session.AllocatedBytes - 1_610_612_736, freed.BytesAfter);
        Assert.Equal(VirtualDiskCompactionOutcome.Completed, nothing.Outcome);
        Assert.Equal(nothing.BytesBefore, nothing.BytesAfter);
        Assert.Equal(VirtualDiskCompactionOutcome.Refused, refused.Outcome);
        Assert.Equal(DiskCompactionRefusal.InUse, refused.Refusal);
        Assert.Equal($"compact:session,compact:session,compact:{sandbox:N},compact:{sandbox:N}", runtime.Trace);
        Assert.Equal([10, 35], percents.ToArray());
        // The next measurement reads the smaller disk, as the file would be after the call.
        Assert.Equal(session.AllocatedBytes - 1_610_612_736, ((ISessionStorageMeter)fake).MeasureSession(CancellationToken.None).AllocatedBytes);
        Assert.DoesNotContain(@"C:\", session.Path, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\", other.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryOtherScenarioHasNoSessionDiskAndNeverRecordsACompaction()
    {
        var runtime = NativeSmokeRuntime.FromArguments([]);
        var fake = StorageServices(runtime);
        IDiskCompactionSource source = fake;

        var lookup = source.FindSessionDisk(CancellationToken.None);

        Assert.Equal(DiskCompactionRefusal.NotFound, lookup.Refusal);
        Assert.Null(lookup.Disk);
        Assert.Null(source.SandboxDiskPath(Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => runtime.RecordDiskCompaction(DiskCompactionTarget.ForSession));
        Assert.Equal("", runtime.Trace);
    }

    [Fact]
    public void StorageCompactionJourneyRunsAfterTheMeasuringJourneyAndFollowsTheExactStepsOfTheFake()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(script, "function Assert-StorageInsightsJourney {");
        AssertOrdered(journey,
        [
            "Assert-StorageMeasureAgain",
            "Assert-Calls 0 (\"$startupTrace,\" + ((@('storage:measure') * 5) -join ','))",
            "Assert-StorageCompaction"
        ], "the storage journey");

        var compaction = FunctionBody(script, "function Assert-StorageCompaction {");
        AssertOrdered(compaction,
        [
            "Assert-StorageCompactionOffered $expected",
            "Send-StorageKey 'EnvironmentStorageCompact_Session' 0x0D 'Compact the session'",
            "Assert-StorageCompactionReview 'Dark' $expected.SessionReview $expected",
            "Save-DetailsScreenshot 'environment-storage-compact-review'",
            "$expected.Declined.Severity",
            "Assert-StorageCompactionRunning $expected",
            "Save-DetailsScreenshot 'environment-storage-compact-running'",
            "$expected.Canceled.Severity",
            "$expected.Freed.Severity",
            "Wait-StorageName 'EnvironmentStorageSize_Session' $expected.SessionSizeAfter.Name",
            "Save-DetailsScreenshot 'environment-storage-compact-done'",
            "Assert-StorageCompactionReview 'Dark' $expected.CReview $expected",
            "$expected.Nothing.Severity",
            "Assert-StorageCompactionReview 'Dark' $expected.AReview $expected",
            "$expected.Refused.Severity"
        ], "the compaction journey");
        // The five steps, and no more: the declined review, the canceled run, the run that frees space, nothing to free, a refusal.
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Count(compaction, @"\$step\+\+"));
    }
}
