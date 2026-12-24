using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

public sealed class ShellLaunchDiagnosticsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "shell-diagnostics-" + Guid.NewGuid().ToString("N"));

    private string LogPath => Path.Combine(directory, "diagnostics.log");

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private static bool IsStillRunning(ShellLaunchState state) => state is ShellLaunchState.Pending or ShellLaunchState.Running;

    [Fact]
    public void EveryStateThatEndedOrOpenedHasItsOwnEventAndTheTwoThatAreStillRunningHaveNone()
    {
        var events = new List<DiagnosticEvent>();
        foreach (var state in Enum.GetValues<ShellLaunchState>())
        {
            var logged = ShellLaunchDiagnostics.EventFor(state);
            if (IsStillRunning(state))
            {
                Assert.Null(logged);
                continue;
            }
            Assert.NotNull(logged);
            Assert.True(Enum.IsDefined(logged.Value));
            events.Add(logged.Value);
        }

        Assert.Equal(events.Count, events.Distinct().Count());
        Assert.All(events, logged => Assert.StartsWith("Shell", logged.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public void AStateIsWrittenAsItsEventAndTheNumberOfItsReasonAndNothingElse()
    {
        using var diagnostics = new LocalDiagnostics(directory);
        var log = new ShellLaunchDiagnostics(diagnostics);

        log.Record(ShellLaunchState.Refused, ShellLaunchReason.ImageDiffers);
        log.Record(ShellLaunchState.Opened, ShellLaunchReason.None);
        log.Record(ShellLaunchState.Pending, ShellLaunchReason.None);
        log.Record(ShellLaunchState.Running, ShellLaunchReason.None);

        var lines = File.ReadAllLines(LogPath);
        Assert.Equal(2, lines.Length);
        Assert.Matches(@"^\S+ ShellRefused HResult=" + (int)ShellLaunchReason.ImageDiffers + "$", lines[0]);
        Assert.Matches(@"^\S+ ShellOpened HResult=none$", lines[1]);
    }

    [Fact]
    public void EveryLineOfEveryStateAndReasonHoldsOnlyAFixedNameAndANumber()
    {
        using var diagnostics = new LocalDiagnostics(directory);
        var log = new ShellLaunchDiagnostics(diagnostics);

        foreach (var state in Enum.GetValues<ShellLaunchState>())
            foreach (var reason in Enum.GetValues<ShellLaunchReason>())
                log.Record(state, reason);

        var lines = File.ReadAllLines(LogPath);
        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.Matches(@"^\S+ Shell[A-Za-z]+ HResult=(none|\d+)$", line));
    }

    [Fact]
    public void TheLogTakesAStateAndAReasonAndNoTextThatCouldCarryAName()
    {
        var method = Assert.Single(typeof(IShellLaunchLog).GetMethods());

        Assert.Equal([typeof(ShellLaunchState), typeof(ShellLaunchReason)], method.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.DoesNotContain(
            typeof(ShellLaunchDiagnostics).GetMethods(),
            candidate => candidate.IsPublic && !candidate.IsStatic && candidate.DeclaringType == typeof(ShellLaunchDiagnostics) &&
                candidate.GetParameters().Any(parameter => parameter.ParameterType == typeof(string)));
    }

    [Fact]
    public void ALogThatCannotWriteNeverFailsALaunch()
    {
        using var diagnostics = new LocalDiagnostics(null);

        var thrown = Record.Exception(() => new ShellLaunchDiagnostics(diagnostics).Record(ShellLaunchState.Ended, ShellLaunchReason.None));

        Assert.Null(thrown);
    }
}
