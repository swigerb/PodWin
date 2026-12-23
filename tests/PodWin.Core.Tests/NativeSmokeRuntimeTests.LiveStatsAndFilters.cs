using System.Globalization;
using PodWin.App;
using PodWin.Core;

namespace PodWin.Core.Tests;

// Fakes and harness steps that #342 adds for live resource usage, pausable session events and log filters.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task StdoutOnlyLogSourceSendsOneStdoutLineAndNoStderr()
    {
        var fake = new NativeSmokeRuntime();
        var source = fake.CreateLogSource(new ContainerLogOptions(Since: NativeSmokeRuntime.StdoutOnlyLogSince));
        using var cancellation = new CancellationTokenSource();
        await using var chunks = source.ReadAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);

        Assert.True(await chunks.MoveNextAsync());
        Assert.Equal(LogOutput.StandardOutput, chunks.Current.Stream);
        Assert.Equal(NativeSmokeRuntime.SmokeLogStdout,
            System.Text.Encoding.UTF8.GetString(chunks.Current.Bytes.Span).TrimEnd());
        // A stderr line would arrive at once. The next step is the wait before the stream ends.
        var next = chunks.MoveNextAsync().AsTask();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
    }

    [Fact]
    public void ContainerDetailsHarnessFiltersLogStreamsAndProvesTheTerminalStyleHint()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var details = FunctionBody(source, "function Assert-ContainerDetails {");
        var filters = FunctionBody(source, "function Assert-LogStreamFilters(");
        var toggle = FunctionBody(source, "function Switch-LogToggle(");
        var english = LocalizationTests.English;
        string ToggleName(string label) => string.Format(
            CultureInfo.InvariantCulture, english.GetString("ContainerLogsStreamToggleName"), label);

        // Assistive technology toggles through the pattern, which raises no Click.
        Assert.Contains("[System.Windows.Automation.TogglePattern]::Pattern", toggle, StringComparison.Ordinal);
        Assert.DoesNotContain("InvokePattern", toggle, StringComparison.Ordinal);
        // The names and counts that the harness expects are the ones the resources give.
        foreach (var expected in new[]
                 {
                     ToggleName(english.GetString("ContainerLogsStdoutLabel")),
                     ToggleName(english.GetString("ContainerLogsStderrLabel")),
                     english.GetString("ContainerLogsCopyFilteredName"),
                     english.GetString("ContainerLogsSaveFilteredName"),
                     english.GetString("ContainerLogsCopyFilteredText"),
                     english.GetString("ContainerLogsSaveFilteredText"),
                     english.GetString("ContainerLogsMatchCountOne"),
                     "2 matches"
                 })
            Assert.Contains($"'{expected}'", filters + details, StringComparison.Ordinal);
        Assert.Contains("the last stream toggle staying on", filters, StringComparison.Ordinal);
        Assert.Contains($"'{english.GetString("ContainerLogsFilterEmptyStderr")}'", details, StringComparison.Ordinal);
        // The filters run after the search count, and nothing reaches the fake runtime before or after them.
        Assert.Matches(@"Assert-Calls 2 \$trace\s+Assert-LogStreamFilters \$opening\s+Assert-Calls 2 \$trace", details);
        // The terminal-style stream is a second Follow, so the expected trace grows by one read.
        string since = NativeSmokeRuntime.StdoutOnlyLogSince.ToString(
            "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        Assert.Contains($"SetValue('{since}')", details, StringComparison.Ordinal);
        Assert.Matches(
            @"SetValue\('" + since + @"'\)[\s\S]*?\$trace \+= ',gate:Logs,info,logs:follow'\s+Assert-Calls 2 \$trace",
            details);
    }
}
