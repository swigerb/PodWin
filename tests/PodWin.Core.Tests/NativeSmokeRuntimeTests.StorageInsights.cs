using System.Diagnostics;
using System.Text.Json;
using PodWin.App;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public void StorageInsightsArgumentIsOptInAndRunsAlone()
    {
        var disabled = NativeSmokeRuntime.FromArguments([]);
        var enabled = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.StorageInsightsArgument]);

        Assert.False(disabled.IsStorageInsights);
        Assert.True(enabled.IsStorageInsights);
        foreach (var modifier in new[]
                 {
                     NativeSmokeRuntime.PseudoLocaleArgument,
                     NativeSmokeRuntime.RightToLeftArgument,
                     NativeSmokeRuntime.UnknownArchitectureArgument,
                     NativeSmokeRuntime.RetainedSandboxStorageArgument
                 })
        {
            Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
                [NativeSmokeRuntime.StorageInsightsArgument, modifier]));
        }
    }

    [Fact]
    public void StorageInsightsFakeTracesEveryMeasurementAndWaitsForCancelOnTheThird()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.StorageInsightsArgument]);
        ISessionStorageMeter meter = StorageServices(runtime);

        var first = meter.MeasureSession(CancellationToken.None);
        meter.MeasureSession(CancellationToken.None);

        Assert.Equal(StorageItemKind.Session, first.Kind);
        Assert.Equal(StorageItemState.Measured, first.State);
        Assert.Equal(5_368_709_120, first.AllocatedBytes);
        Assert.Equal(1_099_511_627_776, first.MaximumBytes);
        Assert.Equal("storage:measure,storage:measure", runtime.Trace);

        using var cancel = new CancellationTokenSource();
        var third = Task.Run(() => meter.MeasureSession(cancel.Token));
        var recorded = SpinWait.SpinUntil(
            () => runtime.Trace.Split(',').Length == 3, TimeSpan.FromSeconds(10));
        Assert.True(recorded, "The third measurement did not start.");
        Assert.False(third.IsCompleted);

        cancel.Cancel();
        var failure = Assert.Throws<AggregateException>(() => third.Wait(TimeSpan.FromSeconds(5)));
        Assert.IsType<OperationCanceledException>(failure.GetBaseException());

        var fourth = meter.MeasureSession(CancellationToken.None);
        Assert.Equal(StorageItemState.Measured, fourth.State);
        Assert.Equal(4, runtime.Trace.Split(',').Length);
        Assert.All(runtime.Trace.Split(','), entry => Assert.Equal("storage:measure", entry));
    }

    [Fact]
    public void EveryOtherScenarioMeasuresNothingAndTracesNothing()
    {
        var runtime = NativeSmokeRuntime.FromArguments([]);
        ISessionStorageMeter meter = StorageServices(runtime);

        for (var index = 0; index < 4; index++)
        {
            var item = meter.MeasureSession(CancellationToken.None);
            Assert.Equal(StorageItemState.NotPresent, item.State);
            Assert.Null(item.AllocatedBytes);
        }

        Assert.Equal("", runtime.Trace);
    }

    [Fact]
    public async Task StorageInsightsHarnessExpectsWhatTheCardShowsForTheFakeData()
    {
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        if (!File.Exists(powershell))
            return;

        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.StorageInsightsArgument]);
        var fake = StorageServices(runtime);
        var sandboxes = new RetainedSandboxStorageService(
            fake, fake, new WslcClient(new StorageFakeRunner()), new StorageFakePrerequisites());
        using var view = new StorageInsightsViewModel(
            new StorageInsightsService(fake, sandboxes), LocalizationTests.English);
        await view.ActivateAsync();

        var script = """
            $ErrorActionPreference = 'Stop'
            function Get-ResourceValue([string] $Name) {
                $resources = [xml](Get-Content -LiteralPath $env:PODWIN_RESW -Raw -Encoding UTF8)
                $entry = @($resources.root.data | Where-Object { $_.name -eq $Name })[0]
                if (-not $entry) { throw "Resource $Name was not found." }
                [string] $entry.value
            }
            function Get-ExpectedUiText([string] $Text) { $Text }
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) { throw "Harness parse failed: $($errors -join '; ')" }
            foreach ($name in 'Get-StorageSandboxIds', 'Get-StorageExpectedRows', 'Get-StorageExpectedTotal') {
                $wanted = $name
                $function = $ast.Find({ param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq $wanted }, $true)
                if (-not $function) { throw "$name was not found in the harness." }
                . ([scriptblock]::Create($function.Extent.Text))
            }
            [pscustomobject]@{
                Rows = @(Get-StorageExpectedRows)
                Total = Get-StorageExpectedTotal
            } | ConvertTo-Json -Depth 5 -Compress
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
        var expected = document.RootElement.GetProperty("Rows").EnumerateArray().ToArray();
        Assert.Equal(view.Rows.Count, expected.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            var row = view.Rows[index];
            var want = expected[index];
            Assert.Equal(want.GetProperty("Suffix").GetString(), row.AutomationSuffix);
            Assert.Equal(want.GetProperty("Title").GetString(), row.Title);
            Assert.Equal(want.GetProperty("Size").GetString(), row.SizeText);
            Assert.Equal(want.GetProperty("SizeName").GetString(), row.SizeName);
            Assert.Equal(want.GetProperty("Detail").GetString(), row.Detail);
            var captionParts = want.GetProperty("Caption").ValueKind == JsonValueKind.Array
                ? want.GetProperty("Caption").EnumerateArray().Select(part => part.GetString()!).ToArray()
                : [];
            Assert.Equal(captionParts.Length > 0, row.HasCaption);
            Assert.All(captionParts, part => Assert.Contains(part, row.Caption, StringComparison.Ordinal));
        }
        Assert.Equal(document.RootElement.GetProperty("Total").GetString(), view.TotalText);
    }

    [Fact]
    public void StorageInsightsHarnessLaunchesTheFixtureAloneAndDispatchesItsJourney()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        Assert.Contains("[switch] $StorageInsights,", script, StringComparison.Ordinal);
        Assert.Contains("if ($StorageInsights -and $Maximize)", script, StringComparison.Ordinal);
        const string argument = "if ($StorageInsights) { $startInfo.Arguments = '--native-smoke-storage-insights' }";
        Assert.Contains(argument, script, StringComparison.Ordinal);
        var argumentAt = script.IndexOf(argument, StringComparison.Ordinal);
        var launch = script.IndexOf("$process = Invoke-StartupProcess $startInfo", argumentAt, StringComparison.Ordinal);
        var minimum = script.IndexOf("if ($StorageInsights) { Set-MinimumWindow }", launch, StringComparison.Ordinal);
        var dispatch = script.IndexOf("Assert-StorageInsightsJourney", minimum, StringComparison.Ordinal);
        Assert.True(argumentAt < launch && launch < minimum && minimum < dispatch,
            "The storage scenario must pick its argument, launch, shrink the window and then run its journey.");
        foreach (var option in new[] { "UnknownArchitecture", "RightToLeft", "Language" })
            Assert.Contains($"-StorageInsights -{{0}}.\" -f $option", script, StringComparison.Ordinal);
        Assert.Equal("--native-smoke-storage-insights", NativeSmokeRuntime.StorageInsightsArgument);
    }

    [Fact]
    public void StorageInsightsJourneyMeasuresOnlyAndChecksEveryStateOfTheButtons()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(script, "function Assert-StorageInsightsJourney {");
        AssertOrdered(journey,
        [
            "Select-StoragePage $theme",
            "Assert-StorageCard $theme",
            "Assert-ImageLoadTraceDelta 'storage:measure' 0 2",
            "Assert-Calls 0 \"$startupTrace,storage:measure,storage:measure\"",
            "Assert-StorageMeasureAgain",
            "Assert-Calls 0 (\"$startupTrace,\" + ((@('storage:measure') * 5) -join ','))"
        ], "the storage journey");

        var measureAgain = FunctionBody(script, "function Assert-StorageMeasureAgain {");
        AssertOrdered(measureAgain,
        [
            "-not $measure.Current.IsEnabled",
            "$cancel.Current.IsEnabled",
            "Invoke-Button 'EnvironmentStorageMeasure'",
            "Wait-ForUi { By-Id 'EnvironmentStorageProgress' }",
            "-not $measureNow.Current.IsEnabled -and $cancelNow.Current.IsEnabled",
            "Invoke-Button 'EnvironmentStorageCancel'",
            "Assert-OperationOutcome 'EnvironmentStorageOutcome' 'Warning'",
            "Assert-StorageCard 'Canceled'",
            "$measureNow.Current.IsEnabled -and -not $cancelNow.Current.IsEnabled",
            "Invoke-Button 'EnvironmentStorageMeasure'",
            "-not (By-Id 'EnvironmentStorageOutcome')",
            "Send-Chord ([uint16[]] @()) ([uint16] 0x0D)",
            "Assert-ImageLoadTraceDelta 'storage:measure' $before 3"
        ], "the measure again journey");
    }

    private static NativeSmokeSandboxServices StorageServices(NativeSmokeRuntime runtime) =>
        new(new AgentSandboxSession(), () => throw new InvalidOperationException("The storage fake never authorizes."),
            runtime);
}
