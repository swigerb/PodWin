using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

// The fixed commands of the sandbox trial. They are lists of arguments in Core. No shell reads them, nothing that a person or
// an image supplies reaches them, and each one only reads a fact from the image.
public sealed class SandboxTrialProbeTests
{
    private static readonly string[] readOnlyPrograms = ["cat", "df", "id", "ls", "uname"];

    private static readonly string[] readOnlyOptions = ["-a", "-h", "-la"];

    public static TheoryData<SandboxTrialProbeId, string[]> ExactArguments => new()
    {
        { SandboxTrialProbeId.LinuxRelease, ["cat", "/etc/os-release"] },
        { SandboxTrialProbeId.KernelAndArchitecture, ["uname", "-a"] },
        { SandboxTrialProbeId.CurrentUser, ["id"] },
        { SandboxTrialProbeId.DiskSpace, ["df", "-h"] },
        { SandboxTrialProbeId.TopLevelFolders, ["ls", "-la", "/"] }
    };

    public static TheoryData<SandboxTrialProbeId> EveryProbe()
    {
        var data = new TheoryData<SandboxTrialProbeId>();
        foreach (var probe in SandboxTrialProbes.All)
            data.Add(probe.Id);
        return data;
    }

    [Theory, MemberData(nameof(ExactArguments))]
    public void EachProbeRunsExactlyItsFixedArguments(SandboxTrialProbeId id, string[] expected)
    {
        var probe = Assert.Single(SandboxTrialProbes.All, candidate => candidate.Id == id);

        Assert.Equal(expected, probe.Argv.ToArray());
        Assert.Equal(expected[0], probe.Program);
        Assert.Equal(string.Join(' ', expected), probe.Command);
        Assert.Same(probe, SandboxTrialProbes.Find(id));
        Assert.Same(probe, SandboxTrialProbes.Find([.. expected]));
        Assert.True(SandboxTrialProbes.IsFixed([.. expected]));
    }

    [Fact]
    public void TheListHasFiveDistinctProbesAndTheFirstIsTheLinuxReleaseDefault()
    {
        Assert.Equal(
            [SandboxTrialProbeId.LinuxRelease, SandboxTrialProbeId.KernelAndArchitecture, SandboxTrialProbeId.CurrentUser,
                SandboxTrialProbeId.DiskSpace, SandboxTrialProbeId.TopLevelFolders],
            SandboxTrialProbes.All.Select(probe => probe.Id).ToArray());
        Assert.InRange(SandboxTrialProbes.All.Length, 4, 6);
        Assert.Equal(SandboxTrialProbes.All.Length, SandboxTrialProbes.All.Select(probe => probe.Command).Distinct().Count());
        Assert.Same(SandboxTrialProbes.All[0], SandboxTrialProbes.Default);
        Assert.Equal(["cat", "/etc/os-release"], SandboxTrialProbes.Default.Argv.ToArray());
    }

    // No probe writes a file, installs anything or uses the network. A program or option that is not on these lists needs a
    // review, so this test fails until a person changes the lists on purpose.
    [Fact]
    public void NoProbeIsShellTextAndNoneCanWriteInstallOrReachTheNetwork()
    {
        foreach (var probe in SandboxTrialProbes.All)
        {
            Assert.Contains(probe.Program, readOnlyPrograms);
            // A plain program name that the image resolves itself: no path, no shell, no wrapper such as env.
            Assert.Matches("^[a-z]+$", probe.Program);
            foreach (var argument in probe.Argv.Skip(1))
            {
                Assert.DoesNotMatch(@"[\s;|&<>$`\\()'""*?{}~!#=]", argument);
                if (argument.StartsWith('-'))
                    Assert.Contains(argument, readOnlyOptions);
                else
                    Assert.StartsWith("/", argument, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void OnlyCoreCanMakeAProbeSoNothingOutsideItCanAddAnArgument()
    {
        Assert.Empty(typeof(SandboxTrialProbe).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.True(typeof(SandboxTrialProbe).IsSealed);
    }

    private static readonly string[][] notProbes =
    [
        [],
        ["cat"],
        ["cat", "/etc/passwd"],
        ["cat", "/etc/os-release", "/etc/shadow"],
        ["CAT", "/etc/os-release"],
        ["cat", "/etc/os-release "],
        ["sh", "-c", "cat /etc/os-release"],
        ["uname", "-a;id"],
        ["df", "-h", "/"],
        ["id", "-u"],
        ["ls", "-la"],
        ["ls", "/", "-la"]
    ];

    public static TheoryData<string[]> ArgumentListsThatAreNotAProbe()
    {
        var data = new TheoryData<string[]>();
        foreach (var argv in notProbes)
            data.Add(argv);
        return data;
    }

    [Theory, MemberData(nameof(ArgumentListsThatAreNotAProbe))]
    public void OnlyTheExactFixedListsAreProbes(string[] argv)
    {
        Assert.Null(SandboxTrialProbes.Find([.. argv]));
        Assert.False(SandboxTrialProbes.IsFixed([.. argv]));
    }

    [Fact]
    public void AnUnsetArgumentListIsNotAProbe()
    {
        Assert.Null(SandboxTrialProbes.Find(default(ImmutableArray<string>)));
        Assert.False(SandboxTrialProbes.IsFixed(default));
    }

    [Fact]
    public void EveryProbeKeepsTheLimitsOfTheTrial()
    {
        var limits = SandboxTrialProbes.CreateLimits();

        Assert.Equal(600, limits.RuntimeTtlSeconds);
        Assert.Equal(60, limits.CommandTimeoutSeconds);
        Assert.Equal(16384, limits.OutputLimitBytes);
        Assert.Equal(16384, limits.CumulativeOutputBudgetBytes);
        Assert.Null(limits.TokenBudget);
        Assert.Equal((600, 60, 16384), (SandboxTrialProbes.LifetimeSeconds, SandboxTrialProbes.CommandTimeoutSeconds,
            SandboxTrialProbes.OutputLimitBytes));
    }

    // 127 is the code that a shell gives a program that is not there. 126 is the code that the engine of WSLc records when a command
    // that runs directly can't start. Both are an answer about the image. Every other code belongs to the program itself.
    [Theory]
    [InlineData(127, true, false)]
    [InlineData(126, false, true)]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)]
    [InlineData(2, false, false)]
    [InlineData(125, false, false)]
    [InlineData(128, false, false)]
    [InlineData(255, false, false)]
    [InlineData(-1, false, false)]
    public void TheTwoExitCodesOfAProgramThatCantRunAreTheOnlyAnswersAboutTheImage(
        int exitCode, bool missing, bool couldNotStart)
    {
        var result = new ExecResult(exitCode, "", "", false);

        Assert.Equal(missing, SandboxTrialProbes.IsProgramMissing(result));
        Assert.Equal(couldNotStart, SandboxTrialProbes.CouldNotStartProgram(result));
        Assert.Equal(missing || couldNotStart, SandboxTrialProbes.IsProgramUnavailable(result));
    }

    // WSLc reports a program that can't start as a process that exited, not as a failed call. The real command runner has to
    // hand it back as a result, in an image that has no shell and in one that has. The engine answers the two differently: an
    // image without a shell runs the command directly, and the engine records 126 with its own message (Docker 25.0.3, which
    // WSLc bundles, sets 126 for every process that could not start). An image with a shell runs it through the wrapper, and
    // the shell answers 127 with its own message.
    [Theory, MemberData(nameof(EveryProbe))]
    public async Task AMissingProgramInAnImageWithoutAShellComesBackAsAnOrdinaryResultWithTheCodeOfTheEngine(
        SandboxTrialProbeId id)
    {
        var probe = SandboxTrialProbes.Find(id)!;
        var container = new MissingProgramContainer(hasShell: false, probe);

        var result = await SandboxCommandRunner.RunAsync(
            container, probe.Argv, SandboxTrialProbes.CreateLimits(), CancellationToken.None);

        Assert.Equal(SandboxTrialProbes.ProgramCouldNotStartExitCode, result.ExitCode);
        Assert.True(SandboxTrialProbes.CouldNotStartProgram(result));
        Assert.False(SandboxTrialProbes.IsProgramMissing(result));
        Assert.True(SandboxTrialProbes.IsProgramUnavailable(result));
        Assert.Contains("executable file not found", result.StandardOutput, StringComparison.Ordinal);
        // The control probe for a shell fails, so the command reaches the image as its fixed list, with nothing around it.
        Assert.Equal(probe.Argv.ToArray(), container.Calls[^1].ToArray());
    }

    [Theory, MemberData(nameof(EveryProbe))]
    public async Task AMissingProgramInAnImageWithAShellComesBackAsAnOrdinaryResultWithTheCodeOfTheShell(
        SandboxTrialProbeId id)
    {
        var probe = SandboxTrialProbes.Find(id)!;
        var container = new MissingProgramContainer(hasShell: true, probe);

        var result = await SandboxCommandRunner.RunAsync(
            container, probe.Argv, SandboxTrialProbes.CreateLimits(), CancellationToken.None);

        Assert.Equal(SandboxTrialProbes.ProgramNotFoundExitCode, result.ExitCode);
        Assert.True(SandboxTrialProbes.IsProgramMissing(result));
        Assert.False(SandboxTrialProbes.CouldNotStartProgram(result));
        Assert.True(SandboxTrialProbes.IsProgramUnavailable(result));
        Assert.Contains("not found", result.StandardError, StringComparison.Ordinal);
        // The shell of the image only passes the fixed list on: the arguments of the probe are the last ones, unchanged.
        var command = container.Calls[^1].ToArray();
        Assert.Equal("sh", command[0]);
        Assert.Equal(probe.Argv.ToArray(), command[^probe.Argv.Length..]);
    }

    private sealed class MissingProgramContainer(bool hasShell, SandboxTrialProbe probe) : ISandboxNativeContainer
    {
        public List<ImmutableArray<string>> Calls { get; } = [];
        public string Id => "missing-program";
        public bool IsRunning => true;
        public bool HasEnded => false;

        public ISandboxNativeProcess CreateProcess(ImmutableArray<string> argv)
        {
            Calls.Add(argv);
            if (argv[0] != "sh")
                return NotFound(argv[0]);
            if (!hasShell)
                return NotFound("sh");
            // The runner first asks the shell of the image whether it can track a command. Then it runs the command
            // through that shell, and the shell fails to start the program of the probe.
            return argv[3] == "podwin-command-probe"
                ? new Exiting(0, "", "")
                : new Exiting(127, "", $"podwin-command: line 29: exec: {probe.Program}: not found\n");
        }

        public void Start() => throw new NotSupportedException();
        public void Stop(SandboxNativeSignal signal, TimeSpan timeout) => throw new NotSupportedException();
        public void Delete(bool force) => throw new NotSupportedException();
        public void Dispose() { }

        // What the Docker engine of WSLc writes to the stream when it can't start a process, and the code that it ends with: its exec
        // handler records 127 and then sets 126 for every process that could not start (moby 25.0.3, daemon/exec.go).
        private static Exiting NotFound(string program) => new(SandboxTrialProbes.ProgramCouldNotStartExitCode,
            "OCI runtime exec failed: exec failed: unable to start container process: " +
            $"exec: \"{program}\": executable file not found in $PATH: unknown\r\n", "");
    }

    private sealed class Exiting(int exitCode, string output, string error) : ISandboxNativeProcess
    {
        public event Action<ReadOnlyMemory<byte>>? StandardOutput;
        public event Action<ReadOnlyMemory<byte>>? StandardError;
        public event Action<int>? Exited;

        public void Start()
        {
            if (output.Length > 0)
                StandardOutput?.Invoke(Encoding.UTF8.GetBytes(output));
            if (error.Length > 0)
                StandardError?.Invoke(Encoding.UTF8.GetBytes(error));
            Exited?.Invoke(exitCode);
        }

        public void Dispose() { }
    }
}
