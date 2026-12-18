using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class WorkflowHardeningContractTests
{
    public static TheoryData<string> WorkflowFiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in WorkflowText.Files)
            data.Add(file);
        return data;
    }

    [Fact]
    public void AllNineWorkflowsAreLinked() =>
        Assert.Equal(
            ["artifact-retention.yml", "build-and-test.yml", "release.yml",
             "squad-heartbeat.yml", "squad-issue-assign.yml", "squad-triage.yml",
             "store-publish.yml", "sync-squad-labels.yml", "wack.yml"],
            WorkflowText.Files);

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void EveryUsesIsFullShaPinned(string file) => AssertEveryUsesPinned(file, WorkflowText.Load(file));

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void NoWorkflowGrantsWriteAllPermissions(string file)
        => Assert.DoesNotMatch(@"(?m)^\s*permissions:\s*write-all\b", WorkflowText.Load(file));

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void EveryWorkflowDeclaresPermissionsAndConcurrency(string file)
    {
        var text = WorkflowText.Load(file);
        Assert.Matches(@"(?m)^permissions:\s", text);
        Assert.Matches(@"(?m)^concurrency:\s*$", text);
    }

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void PublicWorkflowsNeverSelectSelfHostedRunnersOrPrivilegedPrTriggers(string file)
    {
        var text = WorkflowText.Load(file);
        Assert.DoesNotContain("self-hosted", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PODWIN_CI_RUNNER", text, StringComparison.Ordinal);
        Assert.DoesNotContain("pull_request_target:", text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void RunStepsDoNotInterpolateEventPayloadDirectly(string file)
    {
        var text = WorkflowText.Load(file);
        foreach (var run in RunBlocks(text))
            Assert.DoesNotContain("${{ github.event.", run, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeValidationUsesDocumentedNativeHostedRunners()
    {
        var text = WorkflowText.Load("build-and-test.yml");
        Assert.Contains("runner: windows-latest", text, StringComparison.Ordinal);
        Assert.Contains("runner: windows-11-vs2026-arm", text, StringComparison.Ordinal);
        Assert.Contains("Test-HostedStartup.ps1", text, StringComparison.Ordinal);
        Assert.Contains("PROCESSOR_ARCHITECTURE", text, StringComparison.Ordinal);
    }

    [Fact]
    public void HostedForegroundIntruderScriptRequiresGitHubHostedEnvironment()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "$env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:GITHUB_ACTIONS -ne 'true'",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Write-IntruderLog 'Skipped=not a GitHub-hosted runner'",
            script,
            StringComparison.Ordinal);
    }

    [Fact]
    public void HostedForegroundIntruderScriptRejectsAWeakenedHostedGuard()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        var mutated = script.Replace(
            "$env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:GITHUB_ACTIONS -ne 'true'",
            "$false",
            StringComparison.Ordinal);
        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertHostedForegroundGuard(mutated));
    }

    [Fact]
    public void HostedForegroundIntruderScriptStopsOnlyByProcessId()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "Stop-Process -Id $Process.Id -Force",
            script,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Stop-Process -Name", script, StringComparison.Ordinal);
    }

    [Fact]
    public void HostedForegroundIntruderScriptRejectsStoppingByName()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        var mutated = script.Replace(
            "Stop-Process -Id $Process.Id -Force",
            "Stop-Process -Name $Process.ProcessName -Force",
            StringComparison.Ordinal);
        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertHostedForegroundStopUsesId(mutated));
    }

    [Fact]
    public void HostedForegroundIntruderScriptTargetsExplicitAllowlistAndLogsRealProcessName()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "Get-Process -Name 'WWAHost','SearchHost','StartMenuExperienceHost' -ErrorAction SilentlyContinue",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$Process.ProcessName -ceq 'WWAHost' -or\n            $Process.ProcessName -ceq 'SearchHost' -or\n            $Process.ProcessName -ceq 'StartMenuExperienceHost'",
            script,
            StringComparison.Ordinal);
        Assert.Contains("$processName = $process.ProcessName", script, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "HostedForegroundIntruder; Process=WWAHost; Pid=",
            script,
            StringComparison.Ordinal);
    }

    [Fact]
    public void FocusOwnerDetailsIncludeProcessNamePidAndTitle()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "Get-Process -Id $otherPid -ErrorAction SilentlyContinue",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Process=other; OtherProcess=$otherProcessName; OtherPid=$otherPid; OtherTitle=$otherTitle",
            script,
            StringComparison.Ordinal);
        Assert.Contains("$otherProcessName = 'unknown'", script, StringComparison.Ordinal);
        Assert.Contains("$otherTitle = 'none'", script, StringComparison.Ordinal);
    }

    [Fact]
    public void FocusOwnerDetailsRejectMutantThatDropsNameAndPid()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var mutated = script.Replace(
            "return \"Process=other; OtherProcess=$otherProcessName; OtherPid=$otherPid; OtherTitle=$otherTitle\"",
            "return 'Process=other'",
            StringComparison.Ordinal);
        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertFocusOwnerDetails(mutated));
    }

    [Fact]
    public void StopFailureRecheckIncludesAliveStatus()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "Get-Process -Id $processId -ErrorAction SilentlyContinue",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "StopRecheck; Pid=$processId; Alive=$alive",
            script,
            StringComparison.Ordinal);
    }

    [Fact]
    public void StopFailureRecheckRejectsMutantThatDropsIt()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        var mutated = script.Replace(
            "            try {\n" +
            "                $recheckProcess = Get-Process -Id $processId -ErrorAction SilentlyContinue\n" +
            "                $alive = if ($null -ne $recheckProcess) { 'True' } else { 'False' }\n" +
            "                Write-IntruderLog \"StopRecheck; Pid=$processId; Alive=$alive\"\n" +
            "            }\n" +
            "            catch {\n" +
            "                Write-IntruderLog \"StopRecheck; Pid=$processId; Alive=Unknown\"\n" +
            "            }\n",
            "",
            StringComparison.Ordinal);
        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertStopFailureRecheck(mutated));
    }

    [Fact]
    public void StopFailureRecheckRejectsMutantThatMisreportsAliveProcess()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        var mutated = script.Replace(
            "$alive = if ($null -ne $recheckProcess) { 'True' } else { 'False' }",
            "$alive = 'False'",
            StringComparison.Ordinal);
        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertStopFailureRecheck(mutated));
    }

    [Fact]
    public void HostedForegroundIntruderScriptTimestampsEveryLogLine()
    {
        var script = SourceTree.Read(@"tools\Stop-HostedForegroundIntruders.ps1")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "'yyyy-MM-ddTHH:mm:ss.fffZ',\n        [Globalization.CultureInfo]::InvariantCulture",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Write-Output \"HostedForegroundIntruder; Utc=$utc; $Message\"",
            script,
            StringComparison.Ordinal);
        Assert.Single(Regex.Matches(script, "HostedForegroundIntruder;", RegexOptions.None));
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepSkipsOutsideGitHubHostedRunners()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: false,
            """
            & $args[0] -Once `
                -ProcessSource { throw 'ProcessSource must not run outside GitHub-hosted runners.' } `
                -StopAction { throw 'StopAction must not run outside GitHub-hosted runners.' }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        AssertIntruderLog(
            result.Output,
            "Skipped=not a GitHub-hosted runner");
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepStopsWwaHostByIdAndLogsIt()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: true,
            """
            & $args[0] -Once `
                -ProcessSource { [pscustomobject]@{
                    Id = 7101
                    ProcessName = 'WWAHost'
                    MainWindowHandle = 1
                    MainWindowTitle = 'Hosted foreground window'
                } } `
                -StopAction {
                    param($Process)
                    Write-Output "StoppedId=$($Process.Id)"
                }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        AssertIntruderLog(
            result.Output,
            "Process=WWAHost; Pid=7101; MainWindow=Present; Title=Hosted foreground window");
        Assert.Contains("StoppedId=7101", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepStopsSearchHostByIdAndLogsIt()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: true,
            """
            & $args[0] -Once `
                -ProcessSource { [pscustomobject]@{
                    Id = 7121
                    ProcessName = 'SearchHost'
                    MainWindowHandle = 0
                    MainWindowTitle = 'Search foreground window'
                } } `
                -StopAction {
                    param($Process)
                    Write-Output "StoppedId=$($Process.Id)"
                }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        AssertIntruderLog(
            result.Output,
            "Process=SearchHost; Pid=7121; MainWindow=None; Title=Search foreground window");
        Assert.Contains("StoppedId=7121", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepStopsStartMenuExperienceHostByIdAndLogsIt()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: true,
            """
            & $args[0] -Once `
                -ProcessSource { [pscustomobject]@{
                    Id = 7131
                    ProcessName = 'StartMenuExperienceHost'
                    MainWindowHandle = 0
                    MainWindowTitle = 'Start menu'
                } } `
                -StopAction {
                    param($Process)
                    Write-Output "StoppedId=$($Process.Id)"
                }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        AssertIntruderLog(
            result.Output,
            "Process=StartMenuExperienceHost; Pid=7131; MainWindow=None; Title=Start menu");
        Assert.Contains("StoppedId=7131", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepStopsWwaHostWithoutMainWindow()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: true,
            """
            & $args[0] -Once `
                -ProcessSource { [pscustomobject]@{
                    Id = 7151
                    ProcessName = 'WWAHost'
                    MainWindowHandle = 0
                    MainWindowTitle = 'Windowless CoreWindow'
                } } `
                -StopAction {
                    param($Process)
                    Write-Output "StoppedId=$($Process.Id)"
                }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        AssertIntruderLog(
            result.Output,
            "Process=WWAHost; Pid=7151; MainWindow=None; Title=Windowless CoreWindow");
        Assert.Contains("StoppedId=7151", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepContinuesAfterStopFailure()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: true,
            """
            function Get-Process {
                [CmdletBinding()]
                param([int] $Id)
                $null
            }
            & $args[0] -Once `
                -ProcessSource {
                    [pscustomobject]@{
                        Id = 7201
                        ProcessName = 'WWAHost'
                        MainWindowHandle = 1
                        MainWindowTitle = 'Exited process'
                    }
                    [pscustomobject]@{
                        Id = 7202
                        ProcessName = 'WWAHost'
                        MainWindowHandle = 2
                        MainWindowTitle = 'Still open'
                    }
                } `
                -StopAction {
                    param($Process)
                    if ($Process.Id -eq 7201) { throw 'Cannot find a process with the process identifier 7201.' }
                    Write-Output "StoppedId=$($Process.Id)"
                }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        AssertIntruderLog(
            result.Output,
            "StopFailed; Pid=7201; Reason=RuntimeException");
        AssertIntruderLog(
            result.Output,
            "StopRecheck; Pid=7201; Alive=False");
        Assert.Contains("StoppedId=7202", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepRechecksStillAliveProcessAfterStopFailure()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: true,
            """
            function Get-Process {
                [CmdletBinding()]
                param([int] $Id)
                [pscustomobject]@{
                    Id = $Id
                    ProcessName = 'WWAHost'
                }
            }
            & $args[0] -Once `
                -ProcessSource {
                    [pscustomobject]@{
                        Id = 7211
                        ProcessName = 'WWAHost'
                        MainWindowHandle = 1
                        MainWindowTitle = 'Stubborn process'
                    }
                    [pscustomobject]@{
                        Id = 7212
                        ProcessName = 'WWAHost'
                        MainWindowHandle = 2
                        MainWindowTitle = 'Next process'
                    }
                } `
                -StopAction {
                    param($Process)
                    if ($Process.Id -eq 7211) { throw 'Cannot find a process with the process identifier 7211.' }
                    Write-Output "StoppedId=$($Process.Id)"
                }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        AssertIntruderLog(
            result.Output,
            "StopFailed; Pid=7211; Reason=RuntimeException");
        AssertIntruderLog(
            result.Output,
            "StopRecheck; Pid=7211; Alive=True");
        Assert.DoesNotContain(
            "StopRecheck; Pid=7211; Alive=False",
            result.Output,
            StringComparison.Ordinal);
        Assert.Contains("StoppedId=7212", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepReportsUnknownRecheckAfterStopFailure()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: true,
            """
            function Get-Process {
                [CmdletBinding()]
                param([int] $Id)
                throw 'Synthetic Get-Process failure'
            }
            & $args[0] -Once `
                -ProcessSource {
                    [pscustomobject]@{
                        Id = 7221
                        ProcessName = 'WWAHost'
                        MainWindowHandle = 1
                        MainWindowTitle = 'Unknown process'
                    }
                    [pscustomobject]@{
                        Id = 7222
                        ProcessName = 'WWAHost'
                        MainWindowHandle = 2
                        MainWindowTitle = 'Next process'
                    }
                } `
                -StopAction {
                    param($Process)
                    if ($Process.Id -eq 7221) { throw 'Cannot find a process with the process identifier 7221.' }
                    Write-Output "StoppedId=$($Process.Id)"
                }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        AssertIntruderLog(
            result.Output,
            "StopRecheck; Pid=7221; Alive=Unknown");
        Assert.Contains("StoppedId=7222", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedForegroundIntruderSweepNeverStopsProcessesOutsideTheAllowlist()
    {
        PowerShellResult result = await RunHostedForegroundSweepAsync(
            hosted: true,
            """
            & $args[0] -Once `
                -ProcessSource {
                    @('searchhost', 'SearchHostX', 'startmenuexperiencehost', 'StartMenuExperienceHostX', 'explorer', 'pwsh') |
                        ForEach-Object -Begin { $id = 7301 } -Process {
                            [pscustomobject]@{
                                Id = $id++
                                ProcessName = $_
                                MainWindowHandle = 1
                                MainWindowTitle = 'Not an intruder'
                            }
                        }
                } `
                -StopAction {
                    param($Process)
                    throw "Unexpected stop for $($Process.ProcessName) $($Process.Id)"
                }
            """);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.DoesNotContain("; Process=", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("StopFailed", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeRunsHostedForegroundIntruderSweeps()
        => AssertNativeSmokeRunsHostedForegroundIntruderSweeps(
            WorkflowText.Load("build-and-test.yml"));

    [Fact]
    public void NativeSmokeRejectsMissingHostedForegroundIntruderSweeps()
    {
        var workflow = WorkflowText.Load("build-and-test.yml");
        var mutated = workflow.Replace(
            "& .\\tools\\Stop-HostedForegroundIntruders.ps1 -Once",
            "& Write-Output 'intruder sweep removed'",
            StringComparison.Ordinal);
        Assert.NotEqual(workflow, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertNativeSmokeRunsHostedForegroundIntruderSweeps(mutated));
    }

    [Fact]
    public void StorePublisherPinsCliReleaseVersion()
        => AssertStorePublisherPinsCliReleaseVersion(WorkflowText.Load("store-publish.yml"));

    [Theory]
    [InlineData("missing")]
    [InlineData("latest")]
    public void StorePublisherCliPinRejectsUnsafeVersion(string mutation)
    {
        var text = WorkflowText.Load("store-publish.yml");
        var setup = Assert.Single(
            WorkflowText.Steps(text),
            step => step.Contains("microsoft/microsoft-store-apppublisher@", StringComparison.Ordinal));
        var mutatedSetup = mutation switch
        {
            "missing" => Regex.Replace(setup, @"(?m)^ +version:[^\n]*\n", ""),
            "latest" => Regex.Replace(setup, @"(?m)^( +version: *)\S+", "${1}latest"),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        Assert.NotEqual(setup, mutatedSetup);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertStorePublisherPinsCliReleaseVersion(text.Replace(setup, mutatedSetup)));
    }

    [Fact]
    public void StorePublisherRequiresDraftDiscardConfirmation()
    {
        var text = WorkflowText.Load("store-publish.yml");
        var input = Regex.Match(
            text,
            @"(?m)^      confirm_no_staged_draft_edits:\n(?<body>(?:        .*(?:\n|$))+)");
        Assert.True(input.Success, "store-publish.yml must require a no-staged-draft confirmation input.");
        Assert.Contains("required: true", input.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("type: boolean", input.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("default: false", input.Groups["body"].Value, StringComparison.Ordinal);
        var guard = Assert.Single(
            WorkflowText.Steps(text),
            step => step.Contains("- name: Confirm no staged draft edits", StringComparison.Ordinal));
        Assert.Contains(
            "CONFIRM_NO_STAGED_DRAFT_EDITS: ${{ inputs.confirm_no_staged_draft_edits }}",
            guard);
        Assert.Contains("if ($env:CONFIRM_NO_STAGED_DRAFT_EDITS -ne 'true')", guard);
        Assert.True(
            text.IndexOf("- name: Confirm no staged draft edits", StringComparison.Ordinal)
                < text.IndexOf("- name: Create Partner Center draft", StringComparison.Ordinal),
            "The staged-draft guard must run before the Partner Center draft is created.");
    }

    [Fact]
    public void PinCheckRejectsAFloatingTag()
    {
        var mutated = WorkflowText.Load("build-and-test.yml")
            .Replace("actions/upload-artifact@ea165f8d65b6e75b540449e92b4886f43607fa02", "actions/upload-artifact@v4");
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertEveryUsesPinned("build-and-test.yml", mutated));
    }

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void EveryCheckoutDisablesCredentialPersistence(string file)
        => AssertCheckoutsDisablePersistence(file, WorkflowText.Load(file));

    [Theory]
    [InlineData("build-and-test.yml")]
    [InlineData("squad-triage.yml")]
    public void CredentialCheckRejectsAPersistingCheckout(string file)
    {
        var text = WorkflowText.Load(file);
        var mutated = text.Replace("persist-credentials: false", "persist-credentials: true");
        Assert.NotEqual(text, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCheckoutsDisablePersistence(file, mutated));
    }

    internal static void AssertCheckoutsDisablePersistence(string file, string text)
    {
        var checkouts = WorkflowText.CheckoutSteps(text);
        Assert.NotEmpty(checkouts);
        foreach (var step in checkouts)
            Assert.True(step.Contains("persist-credentials: false", StringComparison.Ordinal),
                $"{file} has a checkout that persists credentials.");
    }

    internal static void AssertEveryUsesPinned(string file, string text)
    {
        var references = WorkflowText.UsesReferences(text);
        Assert.NotEmpty(references);
        foreach (var reference in references)
            Assert.True(WorkflowText.IsPinned(reference), $"{file} uses an unpinned action reference: {reference}");
    }

    private static void AssertHostedForegroundGuard(string script)
    {
        Assert.Contains(
            "$env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:GITHUB_ACTIONS -ne 'true'",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Write-IntruderLog 'Skipped=not a GitHub-hosted runner'",
            script,
            StringComparison.Ordinal);
    }

    private static void AssertHostedForegroundStopUsesId(string script)
    {
        Assert.Contains(
            "Stop-Process -Id $Process.Id -Force",
            script,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Stop-Process -Name", script, StringComparison.Ordinal);
    }

    private static void AssertIntruderLog(string output, string fields)
        => Assert.Matches(
            $@"(?m)^HostedForegroundIntruder; Utc=\d{{4}}-\d{{2}}-\d{{2}}T\d{{2}}:\d{{2}}:\d{{2}}\.\d{{3}}Z; {Regex.Escape(fields)}\r?$",
            output);

    private static void AssertFocusOwnerDetails(string script)
    {
        Assert.Contains(
            "Get-Process -Id $otherPid -ErrorAction SilentlyContinue",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Process=other; OtherProcess=$otherProcessName; OtherPid=$otherPid; OtherTitle=$otherTitle",
            script,
            StringComparison.Ordinal);
    }

    private static void AssertStopFailureRecheck(string script)
    {
        Assert.Contains(
            "Get-Process -Id $processId -ErrorAction SilentlyContinue",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$alive = if ($null -ne $recheckProcess) { 'True' } else { 'False' }",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "StopRecheck; Pid=$processId; Alive=$alive",
            script,
            StringComparison.Ordinal);
    }

    private static void AssertNativeSmokeRunsHostedForegroundIntruderSweeps(string workflow)
    {
        var smoke = Assert.Single(
            WorkflowText.Steps(workflow),
            step => step.Contains(
                "- name: Smoke native navigation themes consent prerequisites and failure",
                StringComparison.Ordinal));
        Assert.Contains(
            "Start-Job -ScriptBlock",
            smoke,
            StringComparison.Ordinal);
        Assert.Contains(
            ".\\tools\\Stop-HostedForegroundIntruders.ps1",
            smoke,
            StringComparison.Ordinal);
        Assert.Contains(
            "& $ScriptPath -WatchSeconds 1200",
            smoke,
            StringComparison.Ordinal);
        Assert.Contains("finally {", smoke, StringComparison.Ordinal);
        Assert.Contains(
            "Receive-Job -Job $intruderWatcher -Wait -AutoRemoveJob",
            smoke,
            StringComparison.Ordinal);
        var loop = smoke.IndexOf("foreach ($scenario in $scenarios)", StringComparison.Ordinal);
        var scenario = smoke.IndexOf(
            "& .\\tools\\Stop-HostedForegroundIntruders.ps1 -Once",
            loop,
            StringComparison.Ordinal);
        Assert.True(loop > 0 && scenario > loop,
            "The native smoke must sweep hosted foreground intruders immediately before every scenario.");
        var launch = smoke.IndexOf("& powershell.exe @arguments", scenario, StringComparison.Ordinal);
        Assert.True(launch > scenario,
            "The native smoke must launch each scenario after its hosted foreground intruder sweep.");
        var combinedStepText = Assert.Single(
            WorkflowText.Steps(workflow),
            step => step.Contains("- name: Smoke native combined NativeSmoke scenarios", StringComparison.Ordinal));
        var headerEnd = combinedStepText.IndexOf("        run:", StringComparison.Ordinal);
        Assert.True(headerEnd >= 0);
        Assert.Contains("        if: ${{ !cancelled() }}", combinedStepText[..headerEnd], StringComparison.Ordinal);
        Assert.DoesNotContain("continue-on-error:", combinedStepText[..headerEnd], StringComparison.Ordinal);
        var combinedLoop = combinedStepText.IndexOf(
            "foreach ($scenario in $combinedScenarios)",
            StringComparison.Ordinal);
        var combinedSweep = combinedStepText.IndexOf(
            "& .\\tools\\Stop-HostedForegroundIntruders.ps1 -Once",
            combinedLoop,
            StringComparison.Ordinal);
        var combinedLaunch = combinedStepText.IndexOf(
            "& powershell.exe @arguments",
            combinedLoop,
            StringComparison.Ordinal);
        var combinedAppend = combinedStepText.IndexOf(
            "$scenarioResults += [pscustomobject]@{",
            combinedLoop,
            StringComparison.Ordinal);
        Assert.True(combinedLoop >= 0 && combinedSweep >= 0 &&
            combinedSweep > combinedLoop && combinedLaunch > combinedSweep && combinedAppend > combinedLaunch,
            "The native smoke must sweep, launch and append each combined scenario in order.");
    }

    private static async Task<PowerShellResult> RunHostedForegroundSweepAsync(bool hosted, string command)
    {
        string script = Path.Combine(
            SourceTree.Root(), "tools", "Stop-HostedForegroundIntruders.ps1");
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in new[]
                 {
                     "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
                     command.Replace(
                         "$args[0]",
                         "'" + script.Replace("'", "''", StringComparison.Ordinal) + "'",
                         StringComparison.Ordinal)
                 })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Remove("RUNNER_ENVIRONMENT");
        start.Environment.Remove("GITHUB_ACTIONS");
        if (hosted)
        {
            start.Environment["RUNNER_ENVIRONMENT"] = "github-hosted";
            start.Environment["GITHUB_ACTIONS"] = "true";
        }

        using Process process = Process.Start(start) ??
            throw new InvalidOperationException("pwsh did not start.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw;
        }

        string output = await stdout;
        string error = await stderr;
        return new PowerShellResult(process.ExitCode, output + error, error);
    }

    private sealed record PowerShellResult(int ExitCode, string Output, string Error);

    private static void AssertStorePublisherPinsCliReleaseVersion(string text)
    {
        var setup = Assert.Single(
            WorkflowText.Steps(text),
            step => step.Contains("microsoft/microsoft-store-apppublisher@", StringComparison.Ordinal));
        var version = Regex.Match(
            setup,
            @"(?m)^ +version: *(?<value>'?[^'\s#]+'?) *(?:#[^\n]*)?$");
        Assert.True(version.Success, "Microsoft Store Developer CLI setup must declare an exact version.");
        var value = version.Groups["value"].Value.Trim('\'', '"');
        Assert.NotEqual("latest", value);
        Assert.Matches(@"^v\d+\.\d+\.\d+$", value);
    }

    [Fact]
    public void PullRequestBuildsCannotSaveTheNuGetCache() => AssertCacheIsolation(WorkflowText.Load("build-and-test.yml"));

    [Fact]
    public void PullRequestRestoreJobsUseAnIsolatedPrimaryNuGetFolder()
        => AssertPullRequestNuGetIsolation(WorkflowText.Load("build-and-test.yml"));

    [Theory]
    [InlineData("build")]
    [InlineData("store")]
    public void PullRequestNuGetIsolationRejectsASharedPrimaryFolder(string jobName)
    {
        var text = WorkflowText.Load("build-and-test.yml");
        var job = BuildJobs(text)[jobName];
        var setting = Regex.Match(
            job,
            @"(?m)^      NUGET_PACKAGES:.*$").Value;
        Assert.NotEmpty(setting);

        var mutated = text.Replace(
            job,
            job.Replace(setting, @"      NUGET_PACKAGES: ~\.nuget\packages", StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.NotEqual(text, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertPullRequestNuGetIsolation(mutated));
    }

    [Fact]
    public void EveryBuildJobDisablesMsBuildNodeReuse()
        => AssertMsBuildNodeReuseDisabled(WorkflowText.Load("build-and-test.yml"));

    [Theory]
    [InlineData("build")]
    [InlineData("store")]
    [InlineData("store-bundle")]
    public void MsBuildNodeReuseCheckRejectsAJobWithoutIt(string jobName)
    {
        var text = WorkflowText.Load("build-and-test.yml");
        var job = BuildJobs(text)[jobName];
        var setting = Regex.Match(
            job,
            @"(?m)^      MSBUILDDISABLENODEREUSE:[^\n]*(?:\n|$)").Value;
        Assert.NotEmpty(setting);

        var mutated = text.Replace(
            job,
            job.Replace(setting, string.Empty, StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.NotEqual(text, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertMsBuildNodeReuseDisabled(mutated));
    }

    [Theory]
    [InlineData("combined")]
    [InlineData("unconditional-save")]
    [InlineData("save-on-pr")]
    public void CacheIsolationRejectsRegressions(string mutation)
    {
        var text = WorkflowText.Load("build-and-test.yml");
        var mutated = mutation switch
        {
            "combined" => text.Replace("actions/cache/restore@", "actions/cache@"),
            "unconditional-save" => text.Replace("if: github.event_name != 'pull_request' && steps.nuget_cache.outputs.cache-hit != 'true'\n", ""),
            "save-on-pr" => text.Replace("github.event_name != 'pull_request' &&", "github.event_name == 'pull_request' ||"),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        Assert.NotEqual(text, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCacheIsolation(mutated));
    }

    private static void AssertCacheIsolation(string text)
    {
        Assert.DoesNotMatch(@"uses:\s*actions/cache@", text);
        Assert.Contains("uses: actions/cache/restore@", text);
        var save = Assert.Single(WorkflowText.Steps(text), step => step.Contains("actions/cache/save@", StringComparison.Ordinal));
        Assert.Contains("if: github.event_name != 'pull_request'", save);
        foreach (var cacheStep in WorkflowText.Steps(text).Where(
                     step => step.Contains("actions/cache/restore@", StringComparison.Ordinal)
                         || step.Contains("actions/cache/save@", StringComparison.Ordinal)))
            Assert.Contains(
                @"path: ${{ env.NUGET_PACKAGES || '~\.nuget\packages' }}",
                cacheStep);
    }

    private static void AssertPullRequestNuGetIsolation(string text)
    {
        var restoreJobs = BuildJobs(text)
            .Where(pair => pair.Value.Contains("dotnet restore", StringComparison.Ordinal)
                || pair.Value.Contains("dotnet tool restore", StringComparison.Ordinal))
            .Where(pair => pair.Key != "native-smoke")
            .ToArray();
        Assert.Equal(["build", "store"], restoreJobs.Select(pair => pair.Key));

        foreach (var pair in restoreJobs)
        {
            var setting = Regex.Match(
                pair.Value,
                @"(?m)^      NUGET_PACKAGES:[^\n]*(?:\n|$)").Value;
            Assert.NotEmpty(setting);
            Assert.Contains("github.event_name == 'pull_request'", setting, StringComparison.Ordinal);
            Assert.Contains("github.workspace", setting, StringComparison.Ordinal);
            Assert.Contains(@"\..\..\_temp\", setting, StringComparison.Ordinal);
            Assert.Contains("|| ''", setting, StringComparison.Ordinal);
            Assert.DoesNotContain(
                @"~\.nuget\packages",
                setting,
                StringComparison.Ordinal);
            Assert.Contains(
                "NUGET_FALLBACK_PACKAGES=$fallback",
                pair.Value,
                StringComparison.Ordinal);
        }
    }

    private static void AssertMsBuildNodeReuseDisabled(string text)
    {
        var jobs = BuildJobs(text);
        Assert.NotEmpty(jobs);
        foreach (var pair in jobs)
            Assert.Contains(
                "MSBUILDDISABLENODEREUSE: 1",
                JobEnvironment(pair.Value),
                StringComparison.Ordinal);
    }

    private static string JobEnvironment(string job)
    {
        var environment = Regex.Match(
            job,
            @"(?m)^    env:\n(?<body>(?:^      [^\n]*(?:\n|$))+)");
        Assert.True(environment.Success, "Build jobs must declare a job-level environment.");
        return environment.Groups["body"].Value;
    }

    private static List<string> RunBlocks(string workflow)
    {
        var lines = workflow.Replace("\r\n", "\n").Split('\n');
        var runs = new List<string>();
        for (var index = 0; index < lines.Length; index++)
        {
            var match = Regex.Match(lines[index], @"^(?<indent>\s*)run:\s*(?<value>.*)$");
            if (!match.Success)
                continue;
            var value = match.Groups["value"].Value.Trim();
            if (!value.StartsWith('|') && !value.StartsWith('>'))
            {
                runs.Add(value);
                continue;
            }

            var bodyIndent = match.Groups["indent"].Value.Length;
            var body = lines.Skip(index + 1)
                .TakeWhile(line => line.Length == 0 || line.TakeWhile(char.IsWhiteSpace).Count() > bodyIndent)
                .ToArray();
            runs.Add(string.Join("\n", body));
        }
        return runs;
    }

    private static Dictionary<string, string> BuildJobs(string text)
    {
        var jobsSection = Regex.Match(text, @"(?ms)^jobs:\n(?<body>.*)\z");
        Assert.True(jobsSection.Success, "build-and-test.yml must declare jobs.");
        var body = jobsSection.Groups["body"].Value;
        var starts = Regex.Matches(body, @"(?m)^  (?<name>[A-Za-z0-9_-]+):[^\S\n]*\n");
        Assert.NotEmpty(starts);

        var jobs = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < starts.Count; index++)
        {
            var start = starts[index];
            var end = index + 1 < starts.Count ? starts[index + 1].Index : body.Length;
            jobs.Add(start.Groups["name"].Value, body.Substring(start.Index, end - start.Index));
        }

        return jobs;
    }
}
