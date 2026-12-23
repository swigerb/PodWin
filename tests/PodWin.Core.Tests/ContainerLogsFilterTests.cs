using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The stdout and stderr toggles change only the view. The buffer, the search and the export rules stay as they were.
public sealed class ContainerLogsFilterTests
{
    private static readonly TimeSpan deadline = TimeSpan.FromSeconds(30);
    private const LogOutput stdout = LogOutput.StandardOutput;
    private const LogOutput stderr = LogOutput.StandardError;

    [Fact]
    public async Task EachStreamCanBeHiddenAndShownAgainInTheOrderTheLinesArrived()
    {
        await using var model = await CompletedModel(
            (stdout, "one"), (stderr, "two"), (stdout, "three"), (stderr, "four"));
        Assert.True(model.ShowStdout && model.ShowStderr);
        Assert.False(model.IsFiltered);
        Assert.Equal(["one", "two", "three", "four"], Texts(model));

        model.ShowStdout = false;
        Assert.True(model.IsFiltered);
        Assert.Equal(["two", "four"], Texts(model));
        Assert.All(model.Lines, line => Assert.Equal(stderr, line.Line.Stream));
        Assert.Equal(4, model.BufferedLineCount);

        model.ShowStdout = true;
        model.ShowStderr = false;
        Assert.Equal(["one", "three"], Texts(model));
        Assert.All(model.Lines, line => Assert.Equal(stdout, line.Line.Stream));

        model.ShowStderr = true;
        Assert.False(model.IsFiltered);
        Assert.Equal(["one", "two", "three", "four"], Texts(model));
    }

    [Fact]
    public async Task TheLastShownStreamStaysOnAndTellsABoundToggleToReturnToOn()
    {
        await using var model = await CompletedModel((stdout, "a"), (stderr, "b"));
        model.ShowStdout = false;
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.ShowStderr = false;

        Assert.True(model.ShowStderr);
        Assert.False(model.ShowStdout);
        Assert.Equal(["b"], Texts(model));
        Assert.Equal([nameof(model.ShowStderr)], changed);

        model.ShowStdout = true;
        model.ShowStderr = false;
        Assert.True(model.ShowStdout);
        Assert.False(model.ShowStderr);
        Assert.Equal(["a"], Texts(model));
    }

    [Fact]
    public async Task SearchCountsAndMarksOnlyTheLinesThatAreShown()
    {
        await using var model = await CompletedModel(
            (stdout, "needle out"), (stderr, "needle err"), (stdout, "plain out"));
        model.Search = "needle";
        Assert.Equal(2, model.MatchCount);

        model.ShowStdout = false;
        Assert.Equal(1, model.MatchCount);
        var shown = Assert.Single(model.Lines);
        Assert.Equal(stderr, shown.Line.Stream);
        Assert.Equal(new LogMatch(0, 6), Assert.Single(shown.Matches));

        model.ShowStdout = true;
        model.ShowStderr = false;
        Assert.Equal(1, model.MatchCount);
        Assert.Equal(stdout, Assert.Single(model.Lines, line => line.Matches.Count > 0).Line.Stream);

        // "err" occurs only in a line that is hidden now.
        model.Search = "err";
        Assert.Equal(0, model.MatchCount);
        model.ShowStderr = true;
        Assert.Equal(1, model.MatchCount);
    }

    [Fact]
    public async Task CopyAndSaveUseTheShownLinesWithTheirStreamLabels()
    {
        await using var model = await CompletedModel((stdout, "one"), (stderr, "two"), (stdout, "three"));
        string both = string.Join(Environment.NewLine, "[stdout] one", "[stderr] two", "[stdout] three");
        Assert.Equal(both, model.BuildCopyText(true));
        Assert.Equal(both, model.BuildSaveText(true));

        model.ShowStdout = false;
        Assert.Equal("[stderr] two", model.BuildCopyText(true));
        Assert.Equal("[stderr] two", model.BuildSaveText(true));

        model.ShowStdout = true;
        model.ShowStderr = false;
        string onlyStdout = string.Join(Environment.NewLine, "[stdout] one", "[stdout] three");
        Assert.Equal(onlyStdout, model.BuildCopyText(true));
        Assert.Equal(onlyStdout, model.BuildSaveText(true));
        Assert.Throws<InvalidOperationException>(() => model.BuildCopyText(false));
    }

    [Fact]
    public async Task ExportIsRefusedWhileTheFilterHidesEveryLine()
    {
        await using var model = await CompletedModel((stdout, "only stdout"));
        model.ShowStdout = false;

        Assert.False(model.HasLines);
        Assert.Equal(0, model.LineCount);
        Assert.Equal(1, model.BufferedLineCount);
        Assert.Throws<InvalidOperationException>(() => model.BuildCopyText(true));
        Assert.Throws<InvalidOperationException>(() => model.BuildSaveText(true));

        model.ShowStdout = true;
        Assert.Equal("[stdout] only stdout", model.BuildCopyText(true));
    }

    [Fact]
    public async Task TheFilterNeverChangesTheBufferOrTheCountsOfLostLines()
    {
        var lines = Enumerable.Range(0, 2000 + 5)
            .Select(index => (index % 2 == 0 ? stdout : stderr, $"line {index}")).ToArray();
        await using var model = await CompletedModel(lines);
        Assert.Equal(2000, model.BufferedLineCount);
        Assert.Equal(5, model.DroppedLines);

        model.ShowStderr = false;

        Assert.Equal(2000, model.BufferedLineCount);
        Assert.Equal(5, model.DroppedLines);
        Assert.True(model.IsBufferLimited);
        // The buffer holds lines 5 to 2004, and the even ones are stdout.
        Assert.Equal(1000, model.LineCount);
    }

    [Fact]
    public async Task StderrAloneSaysSoWhenEverythingArrivedAsStdout()
    {
        var english = LocalizationTests.English;
        await using var model = await CompletedModel((stdout, "a"), (stdout, "b"));
        Assert.False(model.ShowsTerminalHint);
        Assert.Equal("", model.FilterNote(english));

        model.ShowStdout = false;

        Assert.True(model.FilterHidesAllLines);
        Assert.True(model.ShowsTerminalHint);
        Assert.Equal(english.GetString("ContainerLogsFilterEmptyStderr"), model.FilterNote(english));
        Assert.Contains("TTY", model.FilterNote(english), StringComparison.Ordinal);

        model.ShowStdout = true;
        Assert.False(model.ShowsTerminalHint);
        Assert.Equal("", model.FilterNote(english));
    }

    [Fact]
    public async Task StdoutAloneNamesTheEmptyViewWithoutTheTerminalHint()
    {
        var english = LocalizationTests.English;
        await using var model = await CompletedModel((stderr, "only stderr"));

        model.ShowStderr = false;

        Assert.True(model.FilterHidesAllLines);
        Assert.False(model.ShowsTerminalHint);
        Assert.Equal(english.GetString("ContainerLogsFilterEmptyStdout"), model.FilterNote(english));
        Assert.DoesNotContain("TTY", model.FilterNote(english), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFilterWithNothingBufferedHidesNothingAndSaysNothing()
    {
        await using var model = new ContainerLogsViewModel(_ => new ScriptedSource());

        model.ShowStdout = false;

        Assert.True(model.IsFiltered);
        Assert.Equal(0, model.BufferedLineCount);
        Assert.False(model.FilterHidesAllLines);
        Assert.False(model.ShowsTerminalHint);
        Assert.Equal("", model.FilterNote(LocalizationTests.English));
    }

    [Fact]
    public async Task TheViewChangesOnlyWhenTheShownLinesChange()
    {
        await using var model = await CompletedModel((stderr, "only stderr"));
        var shown = model.Lines;
        var changes = 0;
        model.PropertyChanged += (_, args) => changes += args.PropertyName == nameof(model.Lines) ? 1 : 0;

        // No stdout line exists, so hiding stdout shows the same lines.
        model.ShowStdout = false;
        Assert.Same(shown, model.Lines);
        Assert.Equal(0, changes);

        model.ShowStderr = true;
        model.ShowStdout = true;
        Assert.Equal(0, changes);

        model.ShowStderr = false;
        Assert.Equal(1, changes);
        Assert.Empty(model.Lines);
    }

    [Fact]
    public async Task LinesThatArriveWhileFollowingAreFilteredAtOnceAndSearchedByTheSameRules()
    {
        var source = new TwoPhaseSource(
            [(stdout, "first out"), (stderr, "first err")], [(stdout, "second out"), (stderr, "second err")]);
        await using var model = new ContainerLogsViewModel(_ => source);
        await model.StartAsync();
        await source.FirstDelivered.Task.WaitAsync(deadline);
        model.Refresh();
        model.ShowStdout = false;
        model.Search = "second";
        Assert.Equal(["first err"], Texts(model));
        Assert.Equal(0, model.MatchCount);

        source.Release.SetResult();
        await source.SecondDelivered.Task.WaitAsync(deadline);
        model.Refresh();

        Assert.Equal(ContainerLogsState.Reading, model.State);
        Assert.Equal(["first err", "second err"], Texts(model));
        Assert.Equal(4, model.BufferedLineCount);
        Assert.Equal(1, model.MatchCount);
        await model.StopAsync();
        Assert.Equal(["first err", "second err"], Texts(model));
    }

    [Fact]
    public async Task AFollowThatStartsAgainKeepsTheFilterAndStartsFromAnEmptyBuffer()
    {
        var sources = new Queue<ScriptedSource>(
            [new((stdout, "old out"), (stderr, "old err")), new((stdout, "new out"), (stderr, "new err"))]);
        await using var model = new ContainerLogsViewModel(_ => sources.Dequeue());
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        model.ShowStdout = false;
        Assert.Equal(["old err"], Texts(model));
        await model.StopAsync();

        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();

        Assert.False(model.ShowStdout);
        Assert.Equal(["new err"], Texts(model));
        Assert.Equal(2, model.BufferedLineCount);
    }

    [Fact]
    public void TheLogsViewPutsTheTogglesBetweenSearchAndOptionsAndLetsTheViewModelDecide()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var xaml = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainerLogsView.xaml"));
        var code = SourceTree.Read(@"src\PodWin.App\ContainerLogsView.xaml.cs");
        XElement ById(string id) => Assert.Single(xaml.Descendants(),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") == id);
        var stdoutToggle = ById("ContainerLogsStdoutToggle");
        var stderrToggle = ById("ContainerLogsStderrToggle");
        var search = ById("ContainerLogsSearch");
        var options = Assert.Single(xaml.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "OptionsExpander");

        Assert.Equal("ToggleButton", stdoutToggle.Name.LocalName);
        Assert.Equal("ToggleButton", stderrToggle.Name.LocalName);
        Assert.Equal("WrapRow", stdoutToggle.Parent!.Name.LocalName);
        Assert.Same(stdoutToggle.Parent, stderrToggle.Parent);
        Assert.DoesNotContain(stdoutToggle.Ancestors(), element => element == options);
        // Reading order: search, the toggles, then Options.
        var order = xaml.Descendants().ToList();
        Assert.True(order.IndexOf(search) < order.IndexOf(stdoutToggle));
        Assert.True(order.IndexOf(stdoutToggle) < order.IndexOf(stderrToggle));
        Assert.True(order.IndexOf(stderrToggle) < order.IndexOf(options));
        // The toggles show the view model's decision; they do not own it. Checked and Unchecked also fire when
        // assistive technology uses the toggle pattern, which raises no Click.
        Assert.Equal("{x:Bind ViewModel.ShowStdout, Mode=OneWay}", (string?)stdoutToggle.Attribute("IsChecked"));
        Assert.Equal("{x:Bind ViewModel.ShowStderr, Mode=OneWay}", (string?)stderrToggle.Attribute("IsChecked"));
        Assert.Equal("StdoutToggle_Changed", (string?)stdoutToggle.Attribute("Checked"));
        Assert.Equal("StdoutToggle_Changed", (string?)stdoutToggle.Attribute("Unchecked"));
        Assert.Equal("StderrToggle_Changed", (string?)stderrToggle.Attribute("Checked"));
        Assert.Equal("StderrToggle_Changed", (string?)stderrToggle.Attribute("Unchecked"));
        Assert.Null(stdoutToggle.Attribute("Click"));
        Assert.Null(stderrToggle.Attribute("Click"));
        Assert.Contains("ViewModel.ShowStdout = StdoutToggle.IsChecked == true;", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.ShowStderr = StderrToggle.IsChecked == true;", code, StringComparison.Ordinal);
        Assert.Contains("StdoutToggle.IsChecked = ViewModel.ShowStdout;", code, StringComparison.Ordinal);
        Assert.Contains("StderrToggle.IsChecked = ViewModel.ShowStderr;", code, StringComparison.Ordinal);
        // The explanation of an empty view is a live region that holds no changing numbers.
        var note = ById("ContainerLogsFilterNote");
        Assert.Equal("Polite", (string?)note.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("{x:Bind FilterNoteText, Mode=OneWay}", (string?)note.Attribute("Text"));
        Assert.Equal("{x:Bind FilterNoteVisibility, Mode=OneWay}", (string?)note.Attribute("Visibility"));
    }

    [Fact]
    public void CopyAndSaveNameTheFilterWhileOneIsOnAndGoBackWhenItIsOff()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ContainerLogsView.xaml.cs").Replace("\r\n", "\n");
        int start = code.IndexOf("private void UpdateExportLabels()", StringComparison.Ordinal);
        Assert.True(start > 0);
        string body = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];

        Assert.Contains("var filtered = ViewModel.IsFiltered;", body, StringComparison.Ordinal);
        Assert.Contains(
            "CopyLabel.Text = filtered ? strings.GetString(\"ContainerLogsCopyFilteredText\") : copyLabelText;", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "SaveLabel.Text = filtered ? strings.GetString(\"ContainerLogsSaveFilteredText\") : saveLabelText;", body,
            StringComparison.Ordinal);
        Assert.Contains("\"ContainerLogsCopyFilteredName\"", body, StringComparison.Ordinal);
        Assert.Contains("\"ContainerLogsSaveFilteredName\"", body, StringComparison.Ordinal);
        Assert.Contains(": copyButtonName", body, StringComparison.Ordinal);
        Assert.Contains(": saveButtonName", body, StringComparison.Ordinal);
        // The labels are read from the x:Uid resources before anything changes them.
        Assert.Contains("copyLabelText = CopyLabel.Text;", code, StringComparison.Ordinal);
        Assert.Contains("saveLabelText = SaveLabel.Text;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryLanguageNamesEachToggleWithItsVisibleLabelAndLabelsTheFilteredActions(string locale)
    {
        var values = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
        foreach (var label in new[] { values["ContainerLogsStdoutLabel"], values["ContainerLogsStderrLabel"] })
        {
            var name = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                values["ContainerLogsStreamToggleName"], label);
            Assert.Contains(label, name, StringComparison.OrdinalIgnoreCase);
        }

        // Each filtered label differs from the plain one, and the accessible name keeps what people see.
        foreach (var (plain, filtered, name) in new[]
                 {
                     ("ContainerLogsCopyLabel.Text", "ContainerLogsCopyFilteredText", "ContainerLogsCopyFilteredName"),
                     ("ContainerLogsSaveLabel.Text", "ContainerLogsSaveFilteredText", "ContainerLogsSaveFilteredName")
                 })
        {
            Assert.NotEqual(values[plain], values[filtered]);
            Assert.Contains(values[filtered], values[name], StringComparison.OrdinalIgnoreCase);
        }
        Assert.NotEmpty(values["ContainerLogsStreamLastNote"]);
        Assert.Contains(values["ContainerLogsStderrLabel"], values["ContainerLogsFilterEmptyStderr"],
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("TTY", values["ContainerLogsFilterEmptyStderr"], StringComparison.Ordinal);
        Assert.DoesNotContain("{", values["ContainerLogsFilterEmptyStderr"], StringComparison.Ordinal);
        Assert.DoesNotContain("{", values["ContainerLogsFilterEmptyStdout"], StringComparison.Ordinal);
    }

    private static async Task<ContainerLogsViewModel> CompletedModel(params (LogOutput Stream, string Text)[] lines)
    {
        var model = new ContainerLogsViewModel(_ => new ScriptedSource(lines));
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        return model;
    }

    private static string[] Texts(ContainerLogsViewModel model) => [.. model.Lines.Select(line => line.Line.Text)];

    // Every line is its own chunk, so the buffer keeps the order in which they were given.
    private sealed class ScriptedSource(params (LogOutput Stream, string Text)[] lines) : IContainerLogSource
    {
        public async IAsyncEnumerable<LogChunk> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var (stream, text) in lines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new(stream, Encoding.UTF8.GetBytes(text + "\n"));
            }
            await Task.CompletedTask;
        }
    }

    private sealed class TwoPhaseSource(
        (LogOutput Stream, string Text)[] first, (LogOutput Stream, string Text)[] second) : IContainerLogSource
    {
        public TaskCompletionSource FirstDelivered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondDelivered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async IAsyncEnumerable<LogChunk> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var (stream, text) in first)
                yield return new(stream, Encoding.UTF8.GetBytes(text + "\n"));
            FirstDelivered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            foreach (var (stream, text) in second)
                yield return new(stream, Encoding.UTF8.GetBytes(text + "\n"));
            SecondDelivered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
