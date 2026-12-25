using System.Collections.Immutable;
using System.Text;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

public sealed class SandboxCommandRunnerTests
{
    [Fact]
    public async Task ExecPassesEnvironmentOnlyWhenActive()
    {
        var parameter = typeof(SandboxCommandRunner).GetMethod(
            nameof(SandboxCommandRunner.RunAsync))!.GetParameters()
            .Single(value => value.Name == "environment");

        Assert.Equal(typeof(ImmutableDictionary<string, string>), parameter.ParameterType);
        Assert.True(parameter.HasDefaultValue);
        Assert.Null(parameter.DefaultValue);
        var process = new FakeProcess { OnStart = value => value.RaiseExit(0) };
        var container = new FakeContainer(process);
        var argv = ImmutableArray.Create("echo", "ok");

        await SandboxCommandRunner.RunAsync(
            container, argv, new SandboxLimits(), CancellationToken.None);
        Assert.Empty(container.EnvironmentCalls);

        ImmutableDictionary<string, string> environment =
            ImmutableDictionary<string, string>.Empty.Add(
                "HTTPS_PROXY", "http://127.0.0.1:4242");
        await SandboxCommandRunner.RunAsync(
            container, argv, new SandboxLimits(), CancellationToken.None,
            environment: environment);
        Assert.Same(environment, Assert.Single(container.EnvironmentCalls));
    }

    [Fact]
    public async Task ReturnsExitCodeAndBothStreams()
    {
        var process = new FakeProcess();
        process.OnStart = p =>
        {
            p.RaiseOut("out");
            p.RaiseErr("err");
            p.RaiseExit(3);
        };
        var container = new FakeContainer(process);

        var result = await SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), CancellationToken.None);

        Assert.Equal(3, result.ExitCode);
        Assert.Equal("out", result.StandardOutput);
        Assert.Equal("err", result.StandardError);
        Assert.False(result.OutputTruncated);
        Assert.Equal(new ExecStreamAccounting(3, 3, 0, 0, 3), result.StandardOutputAccounting);
        Assert.Equal(new ExecStreamAccounting(3, 3, 0, 0, 3), result.StandardErrorAccounting);
    }

    [Fact]
    public async Task HandlesExitRaisedSynchronouslyInsideStart()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process);

        var result = await SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("", result.StandardOutput);
        Assert.Equal("", result.StandardError);
        Assert.False(result.OutputTruncated);
    }

    [Fact]
    public async Task FlagsTruncationWhenEitherStreamExceedsTheBudget()
    {
        var process = new FakeProcess();
        process.OnStart = p =>
        {
            p.RaiseOut("abcdefgh");
            p.RaiseErr("x");
            p.RaiseExit(0);
        };
        var container = new FakeContainer(process);

        var result = await SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(outputLimitBytes: 4), CancellationToken.None);

        Assert.Equal("abc", result.StandardOutput);
        Assert.Equal("x", result.StandardError);
        Assert.True(result.OutputTruncated);
    }

    [Fact]
    public async Task RunnerCapsCombinedOutputNotPerStream()
    {
        // With the default 65536-byte budget, stdout gets 49152 bytes and stderr 16384 bytes.
        var process = new FakeProcess();
        process.OnStart = p =>
        {
            p.RaiseOut(new string('o', 70000));
            p.RaiseErr(new string('e', 70000));
            p.RaiseExit(0);
        };
        var container = new FakeContainer(process);

        var result = await SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), CancellationToken.None);

        Assert.Equal(49152, result.StandardOutputAccounting!.DeliveredBytes);
        Assert.Equal(36843, result.StandardOutputAccounting!.HeadBytes);
        Assert.Equal(12281, result.StandardOutputAccounting!.TailBytes);
        Assert.Equal(16384, result.StandardErrorAccounting!.DeliveredBytes);
        Assert.Equal(12267, result.StandardErrorAccounting!.HeadBytes);
        Assert.Equal(4089, result.StandardErrorAccounting!.TailBytes);
        Assert.True(result.StandardOutputAccounting!.DeliveredBytes + result.StandardErrorAccounting!.DeliveredBytes <= 65536);
        Assert.True(result.OutputTruncated);
    }

    [Fact]
    public async Task PassesArgvVerbatimThroughTheLifecycleWrapper()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process);
        var argv = ImmutableArray.Create("echo", "a b;c", "$(x)");

        await SandboxCommandRunner.RunAsync(container, argv, new SandboxLimits(), CancellationToken.None);

        var commandArgv = container.ArgvCalls[1];
        Assert.Equal(argv.ToArray(), commandArgv[^argv.Length..].ToArray());
    }

    [Fact]
    public async Task FirstCommandProbesAndLaterCommandsReuseTheCachedMode()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process) { ProbeExitCode = 10 };

        await SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("first"), new SandboxLimits(), CancellationToken.None);

        Assert.Equal(2, container.CreateProcessCalls);
        Assert.Equal(1, container.ProbeExecCalls);

        await SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("second"), new SandboxLimits(), CancellationToken.None);

        Assert.Equal(3, container.CreateProcessCalls);
        Assert.Equal(1, container.ProbeExecCalls);
    }

    [Fact]
    public async Task RecreatedContainerStartsWithAnIndependentProbeCache()
    {
        var firstProcess = new FakeProcess();
        firstProcess.OnStart = p => p.RaiseExit(0);
        var first = new FakeContainer(firstProcess) { Id = "recreated-container" };
        var secondProcess = new FakeProcess();
        secondProcess.OnStart = p => p.RaiseExit(0);
        var second = new FakeContainer(secondProcess) { Id = "recreated-container" };

        await SandboxCommandRunner.RunAsync(
            first, ImmutableArray.Create("first"), new SandboxLimits(), CancellationToken.None);
        await SandboxCommandRunner.RunAsync(
            second, ImmutableArray.Create("second"), new SandboxLimits(), CancellationToken.None);

        Assert.Equal(1, first.ProbeExecCalls);
        Assert.Equal(1, second.ProbeExecCalls);
        Assert.Equal(2, first.CreateProcessCalls);
        Assert.Equal(2, second.CreateProcessCalls);
    }

    [Fact]
    public async Task ContainerRestartInvalidatesTheCachedProbeMode()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process)
        {
            Id = "container-lifetime-1",
            ProbeExitCode = 10,
        };

        await SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("before-restart"), new SandboxLimits(),
            CancellationToken.None);

        container.Id = "container-lifetime-2";
        container.ProbeExitCode = 0;
        await SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("after-restart"), new SandboxLimits(),
            CancellationToken.None);

        Assert.Equal(2, container.ProbeExecCalls);
        Assert.Equal(4, container.CreateProcessCalls);
        Assert.Equal(
            ["sh", "-c", ExpectedPidOnlyOuterScript, "podwin-command-outer",
                SandboxCommandPlan.WrapperScript, container.ArgvCalls[^1][5],
                "after-restart"],
            container.ArgvCalls[^1].ToArray());
    }

    [Fact]
    public async Task ConcurrentFirstCommandsShareOneProbe()
    {
        var process = new FakeProcess();
        var probeStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProbe = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var container = new FakeContainer(process)
        {
            ProbeExitCode = 10,
            ProbeGate = releaseProbe.Task,
            OnProbeExec = () => probeStarted.TrySetResult(true),
            CommandProcessFactory = () =>
            {
                var command = new FakeProcess();
                command.OnStart = p => p.RaiseExit(0);
                return command;
            },
        };

        var first = SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("first"), new SandboxLimits(),
            CancellationToken.None);
        await probeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("second"), new SandboxLimits(),
            CancellationToken.None);
        int probesWhileBlocked = container.ProbeExecCalls;
        releaseProbe.TrySetResult(true);
        await Task.WhenAll(first, second);

        Assert.Equal(1, probesWhileBlocked);
        Assert.Equal(1, container.ProbeExecCalls);
        Assert.Equal(3, container.CreateProcessCalls);
    }

    [Fact]
    public async Task FailedProbeIsNotCached()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process) { ProbeExitCode = 126 };

        await SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("unwrapped"), new SandboxLimits(),
            CancellationToken.None);

        container.ProbeExitCode = 10;
        await SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("wrapped-once"), new SandboxLimits(),
            CancellationToken.None);
        await SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("wrapped-twice"), new SandboxLimits(),
            CancellationToken.None);

        Assert.Equal(2, container.ProbeExecCalls);
        Assert.Equal(5, container.CreateProcessCalls);
        Assert.Equal(
            ["sh", "-c", ExpectedForegroundOuterScript, "podwin-command-outer",
                SandboxCommandPlan.WrapperScript, container.ArgvCalls[3][5],
                "wrapped-once"],
            container.ArgvCalls[3].ToArray());
    }

    [Theory]
    [InlineData(0, 137)]
    [InlineData(0, 139)]
    [InlineData(10, 137)]
    [InlineData(10, 139)]
    public async Task WrapperCleansUpInsideTheExecAndPreservesSignalStatus(
        int probeExitCode, int exitCode)
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(exitCode);
        var container = new FakeContainer(process) { ProbeExitCode = probeExitCode };

        var result = await SandboxCommandRunner.RunAsync(
            container, ImmutableArray.Create("command"), new SandboxLimits(),
            CancellationToken.None);

        Assert.Equal(exitCode, result.ExitCode);
        Assert.Equal(2, container.CreateProcessCalls);
        var script = container.ArgvCalls[^1][2];
        Assert.Contains("status=$?\nrm -f -- \"$pid_file\"", script, StringComparison.Ordinal);
        Assert.True(
            script.IndexOf("status=$?", StringComparison.Ordinal) <
            script.IndexOf("rm -f --", StringComparison.Ordinal));
        Assert.True(
            script.IndexOf("rm -f --", StringComparison.Ordinal) <
            script.IndexOf("exit \"$status\"", StringComparison.Ordinal));
    }

    [Fact]
    public void ProcessGroupWrapperShiftsTwoAndExecsUserArgvPositionally()
    {
        var plan = new SandboxCommandPlan("0123456789abcdef0123456789abcdef");
        var argv = ImmutableArray.Create("missing-command", "two words", "$VALUE");

        var wrapped = plan.BuildWrapperArgv(argv, SandboxCommandWrapperMode.ProcessGroup);

        Assert.Equal(
            ["sh", "-c", ExpectedForegroundOuterScript, "podwin-command-outer",
                SandboxCommandPlan.WrapperScript, plan.PidFile],
            wrapped[..^argv.Length].ToArray());
        Assert.Equal(argv.ToArray(), wrapped[^argv.Length..].ToArray());
        Assert.Contains(
            "inner_script=$1\npid_file=$2\nshift 2",
            SandboxCommandPlan.OuterScript,
            StringComparison.Ordinal);
        Assert.Contains(
            "pid_file=$1\ngrouped=$2\nshift 2\ncase \"$grouped\" in",
            SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.Contains(
            "setsid sh -c \"$inner_script\" podwin-command \"$pid_file\" 1 \"$@\"",
            SandboxCommandPlan.OuterScript,
            StringComparison.Ordinal);
        Assert.Contains("record_pid \"$$\" || :\nexec \"$@\"",
            SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingCommandExit127SurfacesWithoutRemapping()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(127);
        var container = new FakeContainer(process) { ProbeExitCode = 10 };
        var argv = ImmutableArray.Create("missing-podwin-command");

        var result = await SandboxCommandRunner.RunAsync(
            container, argv, new SandboxLimits(), CancellationToken.None);

        Assert.Equal(127, result.ExitCode);
        Assert.Equal(argv.ToArray(), container.ArgvCalls[1][^argv.Length..].ToArray());
    }

    [Fact]
    public async Task NoShebangScriptArgvReachesExecWithoutAddingAnInterpreter()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process) { ProbeExitCode = 10 };
        var argv = ImmutableArray.Create("./script-without-shebang", "one", "two");

        var result = await SandboxCommandRunner.RunAsync(
            container, argv, new SandboxLimits(), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(argv.ToArray(), container.ArgvCalls[1][^argv.Length..].ToArray());
        Assert.Contains("shift 2\ncase \"$grouped\" in",
            SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.Contains("record_pid \"$$\" || :\nexec \"$@\"",
            SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("exec --", SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsInvalidArgvBeforeAnyNativeCall()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process);
        var limits = new SandboxLimits();
        var emptyFirst = new[] { "" };
        var nullLater = new string[] { "cmd", null! };

        Assert.Throws<ArgumentException>(() => SandboxCommandRunner.RunAsync(container, default, limits, CancellationToken.None).GetAwaiter().GetResult());
        Assert.Throws<ArgumentException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray<string>.Empty, limits, CancellationToken.None).GetAwaiter().GetResult());
        Assert.Throws<ArgumentException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray.Create(new string[] { null! }), limits, CancellationToken.None).GetAwaiter().GetResult());
        Assert.Throws<ArgumentException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray.Create(emptyFirst), limits, CancellationToken.None).GetAwaiter().GetResult());
        Assert.Throws<ArgumentException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray.Create(nullLater), limits, CancellationToken.None).GetAwaiter().GetResult());

        Assert.Equal(0, container.CreateProcessCalls);
    }

    [Fact]
    public void DoesNotCreateAProcessWhenAlreadyCanceled()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), cts.Token).GetAwaiter().GetResult());

        Assert.Equal(0, container.CreateProcessCalls);
    }

    [Fact]
    public async Task CancellationKillsOnceAndWaitsForExitBeforeThrowing()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process)
        {
            OnKillExec = _killProcess =>
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(30);
                    process.RaiseExit(137);
                });
            }
        };
        using var cts = new CancellationTokenSource();
        process.OnStart = _ => cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), cts.Token));

        Assert.Equal(1, container.KillExecCalls);
        Assert.True(process.ExitRaised);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public async Task RelayPidKillUsesTheCommandControlRecord(
        int probeExit)
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process)
        {
            ProbeExitCode = probeExit
        };

        int exit = await SandboxCommandRunner.StopPidInContainerAsync(
            container, 4242, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, exit);
        Assert.Equal(1, container.RecordExecCalls);
        Assert.Equal(1, container.KillExecCalls);
        Assert.Equal("4242", container.RecordArgv[^2]);
        Assert.Equal("0", container.RecordArgv[^1]);
        Assert.Contains(
            SandboxCommandPlan.ControlDirectory, container.RecordArgv[4]);
        Assert.Single(container.ArgvCalls, argv =>
            argv.Length > 2 &&
            string.Equals(
                argv[2], SandboxCommandPlan.CleanupScript,
                StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("probe")]
    [InlineData("record")]
    [InlineData("kill")]
    public async Task HungControlStepIsUnconfirmedAndDisposedQuickly(string step)
    {
        var cleanupProcess = new FakeProcess
        {
            OnStart = p => p.RaiseExit(0)
        };
        var container = new FakeContainer(cleanupProcess)
        {
            HungControlStep = step
        };
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        SandboxExecutionUnconfirmedException exception =
            await Assert.ThrowsAsync<SandboxExecutionUnconfirmedException>(
                () => SandboxCommandRunner
                    .StopPidInContainerAsync(
                        container,
                        4242,
                        CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(5)));
        stopwatch.Stop();

        Assert.Contains("stop", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"Hung {step} step took {stopwatch.Elapsed.TotalMilliseconds} ms.");
        FakeProcess hung = step switch
        {
            "probe" => container.ProbeProcess!,
            "record" => container.RecordProcess!,
            "kill" => container.KillProcess!,
            _ => throw new ArgumentOutOfRangeException(nameof(step))
        };
        Assert.True(
            hung.Disposed,
            $"Hung {step} process handle was not disposed.");
    }

    [Fact]
    public async Task HungCleanupIsBoundedAndKeepsTheKillResult()
    {
        var cleanupProcess = new FakeProcess();
        var container = new FakeContainer(cleanupProcess)
        {
            KillExitCode = 37
        };
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        int exit = -1;
        try
        {
            exit = await SandboxCommandRunner
                .StopPidInContainerAsync(
                    container,
                    4242,
                    CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            Assert.Fail(
                "Hung cleanup was not bounded by the production cleanup timeout.");
        }
        stopwatch.Stop();

        Assert.Equal(37, exit);
        // Fixed 3.5 s ceiling separates the 2 s cleanup budget from a widened 4 s budget.
        var elapsedCeiling = TimeSpan.FromSeconds(3.5);
        Assert.True(
            stopwatch.Elapsed < elapsedCeiling,
            $"Hung cleanup took {stopwatch.Elapsed.TotalMilliseconds} ms.");
        Assert.Single(
            container.ArgvCalls,
            argv => argv.Length > 2 &&
                string.Equals(
                    argv[2],
                    SandboxCommandPlan.CleanupScript,
                    StringComparison.Ordinal));
        Assert.Equal(1, cleanupProcess.StartCalls);
        Assert.True(
            cleanupProcess.Disposed,
            "Hung cleanup process handle was not disposed.");
    }

    [Fact]
    public async Task ThrowsUnconfirmedWhenTheKillProducesNoExit()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process);
        using var cts = new CancellationTokenSource();
        process.OnStart = _ => cts.Cancel();

        await Assert.ThrowsAsync<SandboxExecutionUnconfirmedException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), cts.Token, killConfirmation: TimeSpan.FromMilliseconds(50)));

        Assert.Equal(1, container.KillExecCalls);
        Assert.True(process.Disposed);
    }

    [Fact]
    public async Task KillFailureStillReportsUnconfirmedAndNeverLeaksTheMessage()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process)
        {
            OnKillExec = _ => throw new InvalidOperationException("secret-detail")
        };
        using var cts = new CancellationTokenSource();
        process.OnStart = _ => cts.Cancel();

        var ex = await Assert.ThrowsAsync<SandboxExecutionUnconfirmedException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), cts.Token, killConfirmation: TimeSpan.FromMilliseconds(50)));

        Assert.DoesNotContain("secret-detail", ex.Message);
    }

    [Fact]
    public async Task ExitThatWinsTheRaceIsNotKilled()
    {
        var process = new FakeProcess();
        using var cts = new CancellationTokenSource();
        process.OnStart = p =>
        {
            p.RaiseExit(5);
            cts.Cancel();
        };
        var container = new FakeContainer(process);

        var result = await SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), cts.Token);

        Assert.Equal(5, result.ExitCode);
        Assert.Equal(0, container.KillExecCalls);
    }

    [Fact]
    public async Task StartFailurePropagatesAndDisposes()
    {
        var process = new FakeProcess();
        process.OnStart = _ => throw new InvalidOperationException("start failed");
        var container = new FakeContainer(process);

        await Assert.ThrowsAsync<InvalidOperationException>(() => SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), CancellationToken.None));

        Assert.True(process.Disposed);
        Assert.Equal(0, container.KillExecCalls);
    }

    [Fact]
    public async Task DisposesTheProcessAndIgnoresLateEvents()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process);

        await SandboxCommandRunner.RunAsync(container, ImmutableArray.Create("cmd"), new SandboxLimits(), CancellationToken.None);

        Assert.True(process.Disposed);
        process.RaiseOut("late");
        process.RaiseExit(9);
    }

    [Fact]
    public void WrapperPreservesEveryArgumentWithoutShellInterpolation()
    {
        var plan = new SandboxCommandPlan("0123456789abcdef0123456789abcdef");
        var argv = ImmutableArray.Create(
            "custom-exec",
            "two words",
            "\"quoted\"",
            "$HOME; echo compromised",
            "$(touch injected)",
            "single'quote");

        var wrapped = plan.BuildWrapperArgv(argv, SandboxCommandWrapperMode.ProcessGroup);

        Assert.Equal(
            ["sh", "-c", ExpectedForegroundOuterScript, "podwin-command-outer",
                SandboxCommandPlan.WrapperScript, plan.PidFile],
            wrapped[..^argv.Length].ToArray());
        Assert.Equal(argv.ToArray(), wrapped[^argv.Length..].ToArray());
        foreach (var argument in argv)
            Assert.DoesNotContain(SandboxCommandPlan.WrapperScript, argument, StringComparison.Ordinal);
        Assert.Contains("exec \"$@\"", SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.DoesNotContain("exec --", SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', SandboxCommandPlan.WrapperScript);
    }

    [Fact]
    public void BuildWrapperArgvUsesTheInnerWrapperForPidOnlyMode()
    {
        var plan = new SandboxCommandPlan("0123456789abcdef0123456789abcdef");
        var argv = ImmutableArray.Create("sh", "-c", "sleep 60 & wait");

        var wrapped = plan.BuildWrapperArgv(argv, SandboxCommandWrapperMode.PidOnly);

        Assert.Equal(
            ["sh", "-c", ExpectedPidOnlyOuterScript, "podwin-command-outer",
                SandboxCommandPlan.WrapperScript, plan.PidFile],
            wrapped[..^argv.Length].ToArray());
        Assert.Equal(argv.ToArray(), wrapped[^argv.Length..].ToArray());
    }

    [Fact]
    public void MapsSupportedProbeExitCodesToWrapperModes()
    {
        Assert.Equal(
            SandboxCommandWrapperMode.PidOnly,
            SandboxCommandPlan.ModeFromProbeExitCode(0));
        Assert.Equal(
            SandboxCommandWrapperMode.ProcessGroup,
            SandboxCommandPlan.ModeFromProbeExitCode(10));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(42)]
    public void MapsUnknownProbeExitCodesToUnavailable(int exitCode)
    {
        Assert.Equal(
            SandboxCommandWrapperMode.Unavailable,
            SandboxCommandPlan.ModeFromProbeExitCode(exitCode));
    }

    [Fact]
    public void WrapperScriptsUseOneForegroundSetsidMode()
    {
        Assert.Equal(ExpectedForegroundOuterScript, SandboxCommandPlan.OuterScript);
        Assert.Contains("case \"$grouped\" in\n" +
            "    0|1) ;;",
            SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.Contains(
            "IFS= read -r stat_line < \"/proc/$tracked_pid/stat\"",
            SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.Contains("printf '%s %s %s\\n' \"$tracked_pid\"",
            SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.Contains("record_pid \"$$\" || :", SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.Contains("exec \"$@\"", SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("setsid", SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.Contains(
            "setsid sh -c \"$inner_script\" podwin-command \"$pid_file\" 1 \"$@\"",
            SandboxCommandPlan.OuterScript, StringComparison.Ordinal);
        Assert.Contains("status=$?\nrm -f -- \"$pid_file\"",
            SandboxCommandPlan.OuterScript,
            StringComparison.Ordinal);
        Assert.Contains("exit \"$status\"", SandboxCommandPlan.OuterScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain('&', SandboxCommandPlan.OuterScript);
        Assert.DoesNotContain("-w", SandboxCommandPlan.OuterScript,
            StringComparison.Ordinal);
    }

    [Fact]
    public void KillScriptUsesTheProcessGroupOnlyInGroupedMode()
    {
        const string groupedPath =
            "if [ \"$grouped\" -eq 1 ]\n" +
            "then\n" +
            "    [ \"$process_group\" = \"$pid\" ] || exit 78\n" +
            "    kill -9 \"-$pid\" 2>/dev/null || kill -9 \"$pid\"\n" +
            "else\n" +
            "    kill -9 \"$pid\"\n" +
            "fi";

        Assert.Contains("0|1) ;;",
            SandboxCommandPlan.KillScript, StringComparison.Ordinal);
        Assert.Contains(groupedPath, SandboxCommandPlan.KillScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("-eq 2", SandboxCommandPlan.KillScript,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ProbeScriptRequiresForegroundSetsidAndFailsClosed()
    {
        Assert.Contains(
            "setsid sh -c '\n" +
            "        IFS= read -r stat_line < \"/proc/$$/stat\" || exit 1\n" +
            "        stat_rest=${stat_line##*) }\n" +
            "        set -f\n" +
            "        IFS=\" \"\n" +
            "        set -- $stat_rest\n" +
            "        [ \"$#\" -ge 3 ] || exit 1\n" +
            "        [ \"$3\" = \"$$\" ] || exit 1\n" +
            "        exit 42\n" +
            "    ' >/dev/null 2>/dev/null\n" +
            "    probe_status=$?\n" +
            "    if [ \"$probe_status\" -eq 42 ]\n" +
            "    then\n" +
            "        exit 10\n" +
            "    fi",
            SandboxCommandPlan.ProbeScript, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?<!&)&(?!&)", SandboxCommandPlan.ProbeScript);
        Assert.DoesNotContain("setsid -w", SandboxCommandPlan.ProbeScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("wait", SandboxCommandPlan.ProbeScript,
            StringComparison.Ordinal);
        Assert.EndsWith("fi\nexit 0", SandboxCommandPlan.ProbeScript,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ShellScriptsUseDashCompatibleExecAndKillOptions()
    {
        Assert.DoesNotContain("exec --", SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.DoesNotContain("kill -9 --", SandboxCommandPlan.KillScript, StringComparison.Ordinal);
        Assert.DoesNotContain("kill --", SandboxCommandPlan.KillScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("pkill", SandboxCommandPlan.KillScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("/bin/kill", SandboxCommandPlan.KillScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("bash", SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("bash", SandboxCommandPlan.ProbeScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("bash", SandboxCommandPlan.KillScript,
            StringComparison.Ordinal);
        Assert.Contains("exec \"$@\"", SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.Contains("kill -9 \"-$pid\"", SandboxCommandPlan.KillScript, StringComparison.Ordinal);
        Assert.DoesNotContain("setsid -w", SandboxCommandPlan.ProbeScript, StringComparison.Ordinal);
        Assert.DoesNotContain("setsid -w", SandboxCommandPlan.OuterScript, StringComparison.Ordinal);
        Assert.DoesNotContain("exit 11", SandboxCommandPlan.ProbeScript, StringComparison.Ordinal);
        Assert.DoesNotContain("setsid --", SandboxCommandPlan.ProbeScript, StringComparison.Ordinal);
        Assert.Contains("set -- $stat_rest", SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.Contains("set -- $stat_rest", SandboxCommandPlan.KillScript, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', SandboxCommandPlan.ProbeScript);
        Assert.DoesNotContain('\r', SandboxCommandPlan.WrapperScript);
        Assert.DoesNotContain('\r', SandboxCommandPlan.KillScript);
        Assert.DoesNotContain('\r', SandboxCommandPlan.OuterScript);
        Assert.DoesNotContain('\r', SandboxCommandPlan.PidOnlyOuterScript);
    }

    [Fact]
    public void KillScriptRejectsPidZeroAndOneBeforeReadingProc()
    {
        const string guard =
            "case \"$pid\" in\n" +
            "    ''|*[!0-9]*) exit 72 ;;\n" +
            "esac\n" +
            "[ \"$pid\" -gt 1 ] || exit 79\n" +
            "case \"$start_time\" in";

        Assert.Contains(guard, SandboxCommandPlan.KillScript, StringComparison.Ordinal);
    }

    [Fact]
    public void KillScriptUsesABoundedSleepingPidFilePoll()
    {
        Assert.Contains("[ \"$attempt\" -lt 5 ]", SandboxCommandPlan.KillScript,
            StringComparison.Ordinal);
        Assert.Contains("sleep 0.2 2>/dev/null || sleep 1",
            SandboxCommandPlan.KillScript, StringComparison.Ordinal);
        Assert.DoesNotContain("100000", SandboxCommandPlan.KillScript,
            StringComparison.Ordinal);
    }

    [Fact]
    public void WrapperScopesRestrictedUmaskToThePidFileWrite()
    {
        const string write =
            "(\n" +
            "        umask 077\n" +
            "        set -C\n" +
            "        printf '%s %s %s\\n' \"$tracked_pid\" \"$start_time\" \"$grouped\" > \"$temporary_file\"\n" +
            "    ) || return 1";

        Assert.Contains(write, SandboxCommandPlan.WrapperScript, StringComparison.Ordinal);
        Assert.Equal(
            1,
            SandboxCommandPlan.WrapperScript.Split(
                "umask 077", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void ProbeRefusesSymlinkedOrUnownedControlDirectory()
    {
        const string guard =
            "[ -d \"$control_directory\" ] &&\n" +
            "[ ! -L \"$control_directory\" ] &&\n" +
            "[ -O \"$control_directory\" ] || exit 72\n" +
            "chmod 700 \"$control_directory\"";

        Assert.Contains(guard, SandboxCommandPlan.ProbeScript, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "mkdir -p \"$control_directory\" >/dev/null 2>/dev/null || exit 71\n" +
            "chmod 700",
            SandboxCommandPlan.ProbeScript, StringComparison.Ordinal);
    }

    [Fact]
    public void WrapperExecutesTheCommandWhenPidRecordingFails()
    {
        Assert.Contains(
            "record_pid \"$$\" || :\nexec \"$@\"",
            SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.DoesNotContain("record_pid || exit", SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
        Assert.Contains(
            "case \"$grouped\" in\n" +
            "    0|1) ;;\n" +
            "    *) exit 70 ;;\n" +
            "esac",
            SandboxCommandPlan.WrapperScript,
            StringComparison.Ordinal);
    }

    [Fact]
    public void EachCommandGetsItsOwnPidFile()
    {
        var first = SandboxCommandPlan.Create();
        var second = SandboxCommandPlan.Create();

        Assert.NotEqual(first.CommandId, second.CommandId);
        Assert.NotEqual(first.PidFile, second.PidFile);
        Assert.StartsWith($"{SandboxCommandPlan.ControlDirectory}/", first.PidFile,
            StringComparison.Ordinal);
        Assert.EndsWith(".pid", first.PidFile, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessGroupCancellationUsesTheRecordedPidFileFromAFreshExec()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process) { ProbeExitCode = 10 };
        using var cts = new CancellationTokenSource();
        process.OnStart = _ => cts.Cancel();
        container.OnKillExec = _ => process.RaiseExit(137);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SandboxCommandRunner.RunAsync(
                container, ImmutableArray.Create("sleep", "600"), new SandboxLimits(), cts.Token));

        var command = container.ArgvCalls[1];
        var kill = Assert.Single(container.ArgvCalls, argv =>
            argv.Length > 2 && string.Equals(
                argv[2], SandboxCommandPlan.KillScript, StringComparison.Ordinal));
        Assert.Equal("600", command[^1]);
        Assert.Equal(
            ["sh", "-c", ExpectedForegroundOuterScript, "podwin-command-outer",
                SandboxCommandPlan.WrapperScript, command[5], "sleep", "600"],
            command.ToArray());
        Assert.Equal(command[5], kill[4]);
        Assert.Equal(3, container.CreateProcessCalls);
        Assert.Contains("kill -9 \"-$pid\"", SandboxCommandPlan.KillScript, StringComparison.Ordinal);
        Assert.Contains("kill -9 \"$pid\"", SandboxCommandPlan.KillScript, StringComparison.Ordinal);
        Assert.Contains("\"$start_time\" = \"$1\"", SandboxCommandPlan.KillScript, StringComparison.Ordinal);
        Assert.Equal(1, container.KillExecCalls);
    }

    [Fact]
    public async Task PidOnlyCancellationFlowsThroughProbeWrapperAndKill()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process);
        using var cts = new CancellationTokenSource();
        process.OnStart = _ => cts.Cancel();
        container.OnKillExec = _ => process.RaiseExit(137);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SandboxCommandRunner.RunAsync(
                container, ImmutableArray.Create("sleep", "600"), new SandboxLimits(),
                cts.Token));

        var probe = container.ArgvCalls[0];
        var command = container.ArgvCalls[1];
        var kill = Assert.Single(container.ArgvCalls, argv =>
            argv.Length > 2 && string.Equals(
                argv[2], SandboxCommandPlan.KillScript, StringComparison.Ordinal));
        Assert.Equal(
            new SandboxCommandPlan(
                "0123456789abcdef0123456789abcdef").ProbeArgv.ToArray(),
            probe.ToArray());
        Assert.Equal(
            ["sh", "-c", ExpectedPidOnlyOuterScript, "podwin-command-outer",
                SandboxCommandPlan.WrapperScript, command[5], "sleep", "600"],
            command.ToArray());
        Assert.Equal(command[5], kill[4]);
        Assert.Equal(3, container.CreateProcessCalls);
        Assert.Equal(1, container.KillExecCalls);
    }

    [Fact]
    public async Task MissingShellFallsBackToTheOriginalArgv()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process) { ProbeExitCode = 126 };
        var argv = ImmutableArray.Create("binary", "a b", "$()");

        var result = await SandboxCommandRunner.RunAsync(
            container, argv, new SandboxLimits(), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(argv, container.ArgvCalls[1]);
        Assert.Equal(2, container.CreateProcessCalls);
        Assert.Equal(0, container.KillExecCalls);
    }

    [Fact]
    public async Task LeadingDashExecutableFallsBackToRawArgv()
    {
        var process = new FakeProcess();
        process.OnStart = p => p.RaiseExit(0);
        var container = new FakeContainer(process);
        var argv = ImmutableArray.Create("-custom-exec", "argument");

        var result = await SandboxCommandRunner.RunAsync(
            container, argv, new SandboxLimits(), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(argv.ToArray(), Assert.Single(container.ArgvCalls).ToArray());
        Assert.Equal(1, container.CreateProcessCalls);
        Assert.Equal(0, container.KillExecCalls);
    }

    [Fact]
    public async Task LeadingDashCancellationReportsUnconfirmedWithoutAWrapper()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process);
        using var cts = new CancellationTokenSource();
        process.OnStart = _ => cts.Cancel();

        await Assert.ThrowsAsync<SandboxExecutionUnconfirmedException>(() =>
            SandboxCommandRunner.RunAsync(
                container, ImmutableArray.Create("-custom-exec"), new SandboxLimits(), cts.Token,
                killConfirmation: TimeSpan.FromMilliseconds(50)));

        Assert.Equal(["-custom-exec"], Assert.Single(container.ArgvCalls).ToArray());
        Assert.Equal(0, container.KillExecCalls);
        Assert.True(process.Disposed);
    }

    [Fact]
    public async Task MissingShellCancellationReportsUnconfirmedWithoutAnInContainerKill()
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process) { ProbeExitCode = 127 };
        using var cts = new CancellationTokenSource();
        process.OnStart = _ => cts.Cancel();

        await Assert.ThrowsAsync<SandboxExecutionUnconfirmedException>(() =>
            SandboxCommandRunner.RunAsync(
                container, ImmutableArray.Create("sleep", "600"), new SandboxLimits(), cts.Token,
                killConfirmation: TimeSpan.FromMilliseconds(50)));

        Assert.Equal(2, container.CreateProcessCalls);
        Assert.Equal(0, container.KillExecCalls);
        Assert.True(process.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelOrTimeoutReportsUnconfirmedWhenInContainerKillFails(bool cancelAfterDelay)
    {
        var process = new FakeProcess();
        var container = new FakeContainer(process) { ProbeExitCode = 10, KillExitCode = 1 };
        using var cts = new CancellationTokenSource();
        process.OnStart = _ =>
        {
            if (cancelAfterDelay)
                cts.CancelAfter(TimeSpan.FromMilliseconds(5));
            else
                cts.Cancel();
        };

        var ex = await Assert.ThrowsAsync<SandboxExecutionUnconfirmedException>(() =>
            SandboxCommandRunner.RunAsync(
                container, ImmutableArray.Create("sleep", "600"), new SandboxLimits(), cts.Token,
                killConfirmation: TimeSpan.FromMilliseconds(50)));

        Assert.Equal(
            "The tracked sandbox command process could not be confirmed stopped.",
            ex.Message);
        Assert.Equal(1, container.KillExecCalls);
        Assert.True(process.Disposed);
    }

    private sealed class FakeProcess : ISandboxNativeProcess
    {
        public int StartCalls { get; private set; }
        public bool Disposed { get; private set; }
        public bool ExitRaised { get; private set; }
        public Action<FakeProcess>? OnStart { get; set; }

        public event Action<ReadOnlyMemory<byte>>? StandardOutput;
        public event Action<ReadOnlyMemory<byte>>? StandardError;
        public event Action<int>? Exited;

        public void Start()
        {
            StartCalls++;
            OnStart?.Invoke(this);
        }

        public void Dispose() => Disposed = true;

        public void RaiseOut(string text) => StandardOutput?.Invoke(Encoding.UTF8.GetBytes(text));
        public void RaiseErr(string text) => StandardError?.Invoke(Encoding.UTF8.GetBytes(text));
        public void RaiseExit(int code)
        {
            ExitRaised = true;
            Exited?.Invoke(code);
        }
    }

    private sealed class FakeContainer : ISandboxNativeContainer
    {
        private readonly FakeProcess process;
        private int createProcessCalls;
        private int probeExecCalls;
        private int killExecCalls;
        public int CreateProcessCalls => Volatile.Read(ref createProcessCalls);
        public int ProbeExecCalls => Volatile.Read(ref probeExecCalls);
        public int ProbeExitCode { get; set; }
        public int KillExitCode { get; set; }
        public int KillExecCalls => Volatile.Read(ref killExecCalls);
        public int RecordExecCalls { get; private set; }
        public ImmutableArray<string> RecordArgv { get; private set; }
        public List<ImmutableArray<string>> ArgvCalls { get; } = [];
        public List<ImmutableDictionary<string, string>> EnvironmentCalls { get; } = [];
        public Action<FakeProcess>? OnKillExec { get; set; }
        public string? HungControlStep { get; set; }
        public FakeProcess? ProbeProcess { get; private set; }
        public FakeProcess? RecordProcess { get; private set; }
        public FakeProcess? KillProcess { get; private set; }
        public Action? OnProbeExec { get; set; }
        public Task? ProbeGate { get; set; }
        public Func<FakeProcess>? CommandProcessFactory { get; set; }

        public FakeContainer(FakeProcess process) => this.process = process;

        public string Id { get; set; } = "fake";
        public bool IsRunning => false;
        public bool HasEnded => false;

        public ISandboxNativeProcess CreateProcess(ImmutableArray<string> argv)
        {
            Interlocked.Increment(ref createProcessCalls);
            lock (ArgvCalls)
                ArgvCalls.Add(argv);
            if (argv.Length > 2 && string.Equals(
                argv[2], SandboxCommandPlan.ProbeScript, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref probeExecCalls);
                var probe = new FakeProcess();
                ProbeProcess = probe;
                probe.OnStart = p =>
                {
                    if (string.Equals(
                            HungControlStep,
                            "probe",
                            StringComparison.Ordinal))
                        return;
                    OnProbeExec?.Invoke();
                    if (ProbeGate is { } gate)
                    {
                        int exitCode = ProbeExitCode;
                        _ = CompleteProbeAsync(p, gate, exitCode);
                    }
                    else
                        p.RaiseExit(ProbeExitCode);
                };
                return probe;
            }
            if (argv.Length > 2 && string.Equals(
                argv[2], SandboxCommandPlan.RecordPidScript, StringComparison.Ordinal))
            {
                RecordExecCalls++;
                RecordArgv = argv;
                var record = new FakeProcess();
                RecordProcess = record;
                record.OnStart = value =>
                {
                    if (!string.Equals(
                            HungControlStep,
                            "record",
                            StringComparison.Ordinal))
                        value.RaiseExit(0);
                };
                return record;
            }
            if (argv.Length > 2 && string.Equals(
                argv[2], SandboxCommandPlan.KillScript, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref killExecCalls);
                var kill = new FakeProcess();
                KillProcess = kill;
                kill.OnStart = p =>
                {
                    OnKillExec?.Invoke(p);
                    if (!p.ExitRaised &&
                        !string.Equals(
                            HungControlStep,
                            "kill",
                            StringComparison.Ordinal))
                        p.RaiseExit(KillExitCode);
                };
                return kill;
            }
            return CommandProcessFactory?.Invoke() ?? process;
        }

        public ISandboxNativeProcess CreateProcess(
            ImmutableArray<string> argv,
            ImmutableDictionary<string, string> environment)
        {
            EnvironmentCalls.Add(environment);
            return CreateProcess(argv);
        }

        public void Start() => throw new NotSupportedException();
        public void Stop(SandboxNativeSignal signal, TimeSpan timeout) => throw new NotSupportedException();
        public void Delete(bool force) => throw new NotSupportedException();
        public void Dispose() { }

        private static async Task CompleteProbeAsync(
            FakeProcess process, Task gate, int exitCode)
        {
            await gate;
            process.RaiseExit(exitCode);
        }
    }

    private static string ExpectedForegroundOuterScript { get; } = """
        inner_script=$1
        pid_file=$2
        shift 2
        setsid sh -c "$inner_script" podwin-command "$pid_file" 1 "$@"
        status=$?
        rm -f -- "$pid_file" "$pid_file".tmp-*
        exit "$status"
        """.ReplaceLineEndings("\n");

    private static string ExpectedPidOnlyOuterScript { get; } = """
        inner_script=$1
        pid_file=$2
        shift 2
        sh -c "$inner_script" podwin-command "$pid_file" 0 "$@"
        status=$?
        rm -f -- "$pid_file" "$pid_file".tmp-*
        exit "$status"
        """.ReplaceLineEndings("\n");
}
