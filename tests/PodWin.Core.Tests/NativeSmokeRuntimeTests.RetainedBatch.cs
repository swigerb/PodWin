using System.Diagnostics;
using System.Text.Json;
using PodWin.App;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    private static readonly Guid retainedBatchC = Guid.Parse("9a2b3c4d-1111-4222-8333-944455556666");
    private static readonly Guid retainedBatchD = Guid.Parse("b3d4e5f6-2222-4333-9444-a55566667777");
    private static readonly Guid retainedBatchE = Guid.Parse("c4d5e6f7-3333-4444-a555-b66677778888");

    [Fact]
    public void RetainedBatchFixtureListsTheSecondSetOnlyAfterBIsTriedAndNeverAcquiresG()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.RetainedSandboxStorageArgument]);
        var store = (IRetainedSandboxStore)StorageServices(runtime);
        var a = NativeSmokeRuntime.RetainedSandboxStorageA;
        var b = NativeSmokeRuntime.RetainedSandboxStorageB;
        var f = NativeSmokeRuntime.RetainedSandboxStorageF;
        var g = NativeSmokeRuntime.RetainedSandboxStorageG;
        var h = NativeSmokeRuntime.RetainedSandboxStorageH;

        Assert.Equal([retainedBatchC, a, b, retainedBatchD, retainedBatchE],
            store.Read(null, default).Select(entry => entry.SandboxId));

        // The first journey of the scenario ends with the partial removal of B: that is what lists the second set.
        var partial = store.Read(b, default).Single();
        using (var held = store.Acquire(partial))
        {
            var result = held.DeleteAndVerify();
            Assert.Equal(RetainedSandboxRemovalOutcome.Incomplete, result.Outcome);
        }
        Assert.Equal([retainedBatchC, a, b, retainedBatchD, retainedBatchE, f, g, h],
            store.Read(null, default).Select(entry => entry.SandboxId));
        Assert.All(store.Read(null, default).Where(entry => entry.SandboxId == f || entry.SandboxId == g ||
            entry.SandboxId == h), entry => Assert.Equal(RetainedSandboxStorageState.Removable, entry.State));

        // G changes after its review, so its lock is refused before anything is recorded.
        var refused = Assert.Throws<RetainedSandboxStorageRefusedException>(
            () => store.Acquire(store.Read(g, default).Single()));
        Assert.Equal(RetainedSandboxRemovalRefusal.Changed, refused.Refusal);
        Assert.Throws<InvalidOperationException>(() => runtime.RecordRetainedSandboxMutation("acquire", g));

        foreach (var (id, bytes) in new[] { (f, 2_097_152L), (h, 3_145_728L) })
        {
            using var held = store.Acquire(store.Read(id, default).Single());
            var result = held.DeleteAndVerify();
            Assert.Equal(RetainedSandboxRemovalOutcome.Removed, result.Outcome);
            Assert.Equal(bytes, result.BytesRemoved);
            Assert.Equal(0, result.BytesRemaining);
        }
        Assert.Equal([retainedBatchC, a, b, retainedBatchD, retainedBatchE, g],
            store.Read(null, default).Select(entry => entry.SandboxId));
        Assert.Equal(
            $"retained:acquire:{b:N},retained:delete:{b:N},retained:acquire:{f:N},retained:delete:{f:N}," +
            $"retained:acquire:{h:N},retained:delete:{h:N}", runtime.Trace);
    }

    [Fact]
    public async Task RetainedBatchHarnessExpectsWhatThePageShowsAndTracesForTheFakeData()
    {
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        if (!File.Exists(powershell))
            return;

        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.RetainedSandboxStorageArgument]);
        var fake = StorageServices(runtime);
        var service = new RetainedSandboxStorageService(fake, fake, new WslcClient(runtime), runtime)
        {
            DelayAsync = (_, _) => Task.CompletedTask
        };
        var listed = await service.ListAsync(default);
        foreach (var id in new[] { NativeSmokeRuntime.RetainedSandboxStorageA, NativeSmokeRuntime.RetainedSandboxStorageB })
        {
            var entry = listed.Single(item => item.SandboxId == id);
            await service.RemoveConfirmedAsync(entry, entry, null, default);
        }
        var prior = runtime.Trace;

        var gate = new StorageOperationGate();
        var confirmation = new StorageRecordingConfirmation();
        using var view = new RetainedSandboxStorageViewModel(
            service, fake, new StorageImmediateDispatcher(), LocalizationTests.English, PodWinChannelCapabilities.Direct,
            TimeProvider.System, gate);
        view.AttachConfirmation(confirmation);
        var ended = new List<Guid>();
        view.OperationEnded += id => ended.Add(id);

        var script = """
            $ErrorActionPreference = 'Stop'
            function Get-ResourceValue([string] $Name) {
                $resources = [xml](Get-Content -LiteralPath $env:PODWIN_RESW -Raw -Encoding UTF8)
                $entry = @($resources.root.data | Where-Object { $_.name -eq $Name })[0]
                if (-not $entry) { throw "Resource $Name was not found." }
                [string] $entry.value
            }
            function Get-ExpectedUiText([string] $Text) { $Text }
            $script:NativeSmokeChannel = 'Direct'
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) { throw "Harness parse failed: $($errors -join '; ')" }
            foreach ($name in 'Get-RetainedStorageFolderText', 'Get-RetainedBatchIds', 'Get-RetainedBatchExpected',
                'Get-RetainedBatchTrace') {
                $wanted = $name
                $function = $ast.Find({ param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq $wanted }, $true)
                if (-not $function) { throw "$name was not found in the harness." }
                . ([scriptblock]::Create($function.Extent.Text))
            }
            [pscustomobject]@{
                Ids = Get-RetainedBatchIds
                Expected = Get-RetainedBatchExpected
                Idle = Get-RetainedBatchTrace $env:PODWIN_PRIOR 0 $false
                Declined = Get-RetainedBatchTrace $env:PODWIN_PRIOR 4 $false
                Removed = Get-RetainedBatchTrace $env:PODWIN_PRIOR 6 $true
            } | ConvertTo-Json -Depth 8 -Compress
            """;
        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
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
        var root = document.RootElement;
        var expected = root.GetProperty("Expected");
        var letters = root.GetProperty("Ids").EnumerateObject()
            .ToDictionary(property => property.Name, property => Guid.ParseExact(property.Value.GetString()!, "N"));
        string LetterOf(Guid id) => letters.Single(pair => pair.Value == id).Key;
        string[] Letters(string name) => expected.GetProperty(name).EnumerateArray().Select(item => item.GetString()!).ToArray();
        string Text(string name) => expected.GetProperty(name).GetString()!;
        string Order(IEnumerable<RetainedSandboxStorageItemViewModel> items) =>
            string.Join(',', items.Select(item => LetterOf(item.Id)));
        RetainedSandboxStorageItemViewModel Item(string letter) => view.Items.Single(item => item.Id == letters[letter]);

        await view.RefreshAsync(default);
        Assert.Equal(Text("Order"), Order(view.Items));
        Assert.Equal(Letters("Present").Order(), view.Items.Select(item => LetterOf(item.Id)).Order());
        Assert.Equal(Letters("Selectable").Order(), view.Items.Where(item => item.CanSelect)
            .Select(item => LetterOf(item.Id)).Order());
        Assert.Equal(prior, root.GetProperty("Idle").GetString());
        Assert.Equal(prior, runtime.Trace);
        Assert.True(view.SelectAllCommand.CanExecute(null));
        Assert.False(view.ClearSelectionCommand.CanExecute(null));
        Assert.False(view.RemoveSelectedCommand.CanExecute(null));
        Assert.False(view.CancelBatchCommand.CanExecute(null));
        Assert.False(view.HasSelectionText);
        Assert.False(view.HasBatchResults);

        await Item("C").RequestSelectionAsync(true);
        Assert.False(Item("C").IsSelected);
        Assert.Equal(Text("RefusedNote"), Item("C").SelectionNote);
        Assert.False(view.HasSelectionText);

        await Item("F").RequestSelectionAsync(true);
        Assert.Equal(Text("SelectedOne"), view.SelectionText);
        Assert.Equal(["F"], view.Items.Where(item => item.IsSelected).Select(item => LetterOf(item.Id)));
        Assert.True(view.ClearSelectionCommand.CanExecute(null));
        Assert.True(view.RemoveSelectedCommand.CanExecute(null));

        await view.SelectAllAsync();
        Assert.Equal(Text("SelectedAll"), view.SelectionText);
        Assert.Equal(Letters("Batch").Order(), view.Items.Where(item => item.IsSelected)
            .Select(item => LetterOf(item.Id)).Order());
        Assert.Equal(Text("RefusedNote"), Item("C").SelectionNote);

        // The review of the declined removal is the one that the harness reads, field by field.
        confirmation.Accept = false;
        await view.RemoveSelectedAsync();
        Assert.Equal(Text("Canceled"), view.Notice);
        Assert.Equal(root.GetProperty("Declined").GetString(), runtime.Trace);
        Assert.True(view.RemoveSelectedCommand.CanExecute(null));
        Assert.Equal(Guid.Empty, ended[^1]);
        var review = Assert.Single(confirmation.Contents);
        Assert.Equal(Text("Title"), review.Title);
        Assert.Equal(Text("Primary"), review.PrimaryButton);
        Assert.Equal(Text("Close"), review.CloseButton);
        Assert.Equal(Text("Tag"), review.Consequence);
        Assert.Equal(ConsentTone.Caution, review.Tone);
        var fields = expected.GetProperty("Fields").EnumerateArray().ToArray();
        Assert.Equal(fields.Length + 1, review.Fields.Length);
        for (var index = 0; index < fields.Length; index++)
        {
            var field = review.Fields[index];
            var want = fields[index];
            var begin = string.Join("\r\n", want.GetProperty("Lines").EnumerateArray().Select(line => line.GetString())) +
                "\r\n" + want.GetProperty("DetailPrefix").GetString();
            var suffix = want.GetProperty("DetailSuffix").GetString()!;
            Assert.Equal(want.GetProperty("Label").GetString(), field.Label);
            Assert.StartsWith(begin, field.Value, StringComparison.Ordinal);
            Assert.EndsWith(suffix, field.Value, StringComparison.Ordinal);
            Assert.True(field.Value.Length > begin.Length + suffix.Length, "The last use must not be empty.");
        }
        Assert.Equal(expected.GetProperty("Total").GetProperty("Label").GetString(), review.Fields[^1].Label);
        Assert.Equal(expected.GetProperty("Total").GetProperty("Value").GetString(), review.Fields[^1].Value);

        // Confirmed: one result for each sandbox in the order of the list, then the summary, and the exact dispatch.
        await view.SelectAllAsync();
        confirmation.Accept = true;
        await view.RemoveSelectedAsync();
        Assert.Equal(root.GetProperty("Removed").GetString(), runtime.Trace);
        Assert.Equal(Text("Summary"), view.Notice);
        var results = expected.GetProperty("Results");
        Assert.Equal(string.Join(',', Letters("Batch")), string.Join(',', view.BatchResults.Select(item => LetterOf(item.Id))));
        foreach (var result in view.BatchResults)
            Assert.Equal(results.GetProperty(LetterOf(result.Id)).GetString(), result.Text);
        Assert.Equal(Text("OrderAfter"), Order(view.Items));
        Assert.Equal(Letters("SelectableAfter").Order(), view.Items.Where(item => item.CanSelect)
            .Select(item => LetterOf(item.Id)).Order());
        Assert.False(view.HasSelectionText);
        Assert.False(view.HasBatchStatus);
        Assert.False(view.RemoveSelectedCommand.CanExecute(null));
        Assert.False(view.ClearSelectionCommand.CanExecute(null));
        Assert.Equal("Retained", Item("G").StatusText);
        Assert.Equal("Partially removed", Item("B").StatusText);
        Assert.Equal(Guid.Empty, ended[^1]);
    }

    [Fact]
    public void RetainedBatchHarnessRunsAfterTheFirstJourneyAndCountsEveryCheck()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var first = FunctionBody(script, "function Assert-RetainedStorageJourney {");
        AssertOrdered(first,
        [
            "Write-Host \"PASS: retained storage finished with the exact fake dispatch and no other runtime trace: $partialTrace\"",
            "Assert-RetainedBatchJourney $partialTrace"
        ], "the end of the first retained storage journey");

        var journey = FunctionBody(script, "function Assert-RetainedBatchJourney(");
        // The tick of C, the tick of F, Select all and the check before the declined review; then Select all and the check
        // before the confirmed review. The fake records one question to WSLc for each of them, and the test above proves it.
        Assert.Equal(6, System.Text.RegularExpressions.Regex.Count(journey, @"\$checks\+\+"));
        AssertOrdered(journey,
        [
            "Select-RetainedBatchPage 'Light'",
            "Send-RetainedBatchKey \"RetainedSandboxSelect_$($ids.C)\" 0x20 'check box C'",
            "Send-RetainedBatchKey \"RetainedSandboxSelect_$($ids.F)\" 0x20 'check box F'",
            "Send-RetainedBatchKey 'AgentSandboxesRetainedSelectAll' 0x0D 'Select all'",
            "Send-RetainedBatchKey 'AgentSandboxesRetainedRemoveSelected' 0x0D 'Remove selected'",
            "Assert-RetainedBatchReview 'Light' $expected",
            "Send-Chord ([uint16[]] @()) ([uint16] 0x0D)",
            "Wait-RetainedBatchText 'AgentSandboxesRetainedNoticeText' $expected.Canceled",
            "Assert-FocusedId 'AgentSandboxesRetainedRemoveSelected'",
            "Assert-Calls 0 (Get-RetainedBatchTrace $PriorTrace $checks $false)",
            "Select-RetainedBatchPage 'Dark'",
            "Send-RetainedBatchKey 'AgentSandboxesRetainedSelectAll' 0x0D 'Select all'",
            "Send-RetainedBatchKey 'AgentSandboxesRetainedRemoveSelected' 0x0D 'Remove selected'",
            "Assert-RetainedBatchReview 'Dark' $expected",
            "$primary = Wait-ForUi { By-Id 'PrimaryButton' }",
            "Wait-RetainedBatchText 'AgentSandboxesRetainedNoticeText' $expected.Summary",
            "$trace = Get-RetainedBatchTrace $PriorTrace $checks $true",
            "Assert-Calls 0 $trace",
            "Assert-FocusedId 'AgentSandboxesRetainedRefresh'"
        ], "the retained batch journey");

        // Declining by the default must leave the trace as the check before the review made it.
        var declined = journey[journey.IndexOf("Assert-RetainedBatchReview 'Light'", StringComparison.Ordinal)..
            journey.IndexOf("Select-RetainedBatchPage 'Dark'", StringComparison.Ordinal)];
        Assert.DoesNotContain("$checks++", declined, StringComparison.Ordinal);
    }
}
