using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PodWin.CommandLine;
using PodWin.Core.Tests.Shells;
using PodWin.McpServer;
using PodWin.Presentation.Logging;

namespace PodWin.Core.Tests;

public sealed class CommandLineTests : IDisposable
{
    private const string canary = "canary-7f21-never-show";
    private const string wslcWords = "Error response from daemon: no such image";
    private readonly string directory = Path.Combine(Path.GetTempPath(), "podwin-cli-test-" + Guid.NewGuid().ToString("N"));

    public CommandLineTests() => Directory.CreateDirectory(directory);

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private string Logs => Path.Combine(directory, "logs");

    private sealed record Result(int ExitCode, string Output, string Error)
    {
        public JsonElement Json => JsonElement.Parse(Output);
    }

    private static string Line(int second, string level = "Information", string template = LogTemplates.Started, string properties = "") =>
        $$$"""{"Timestamp":"2026-12-28T10:00:{{{second:00}}}.0000000Z","Level":"{{{level}}}","MessageTemplate":"{{{template}}}","RenderedMessage":"{{{canary}}}","Properties":{"ProcessId":7,"Sequence":{{{second}}}{{{properties}}}}}""";

    private static string Refusal(int second) => Line(second, "Error", LogTemplates.CommandRefused,
        $@",""Area"":""Image"",""Verb"":""Remove"",""ExitCode"":125,""WslcMessage"":""{wslcWords} password={canary}"",""Unknown"":""{canary}""");

    private void Write(params string[] lines)
    {
        Directory.CreateDirectory(Logs);
        File.WriteAllLines(Path.Combine(Logs, "podwin-20261228.log"), lines);
    }

    private async Task<Result> RunAsync(params string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await PodWinCommandLine.RunAsync(arguments, output, error, () => Logs);
        return new(exitCode, output.ToString(), error.ToString());
    }

    // The real program, as a process of its own. The test gives it the runtime of the tests and the folder of the log.
    private async Task<Result> RunProcessAsync(params string[] arguments)
    {
        var tests = Path.Combine(AppContext.BaseDirectory, "PodWin.Core.Tests");
        var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            await File.ReadAllTextAsync(tests + ".runtimeconfig.json"))!["runtimeOptions"];
        var runtimeConfig = Path.Combine(directory, "test.runtimeconfig.json");
        await File.WriteAllTextAsync(runtimeConfig, JsonSerializer.Serialize(new
        {
            runtimeOptions = new
            {
                framework = config.GetProperty("framework"),
                configProperties = new Dictionary<string, string> { ["PodWin.CommandLine.LogFolder"] = Logs }
            }
        }));
        var start = new ProcessStartInfo(Environment.ProcessPath is { } host &&
            Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? host : "dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in (string[])
                 ["exec", "--runtimeconfig", runtimeConfig, "--depsfile", tests + ".deps.json", typeof(McpClientLaunch).Assembly.Location, .. arguments])
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return new(process.ExitCode, await output, await error);
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public async Task TheRealProgramKeepsResultsAndMessagesApartAndEndsWithTheCodeOfEachCase()
    {
        var help = await RunProcessAsync("help");
        Assert.Equal((0, ""), (help.ExitCode, help.Error));
        Assert.Contains("podwin diagnostics latest", help.Output, StringComparison.Ordinal);

        var version = await RunProcessAsync("--version");
        Assert.Equal((0, $"PodWin {PodWinCommandLine.ProductVersion}", ""), (version.ExitCode, version.Output.Trim(), version.Error));

        var none = await RunProcessAsync("diagnostics", "list", "--json");
        Assert.Equal((0, 0, ""), (none.ExitCode, none.Json.GetProperty("entries").GetArrayLength(), none.Error));

        Write(Line(1), "{ damaged", Refusal(2));
        var damaged = await RunProcessAsync("diagnostics", "latest", "--errors", "--json");
        Assert.Equal(0, damaged.ExitCode);
        Assert.False(damaged.Json.GetProperty("complete").GetBoolean());
        Assert.Equal(125, damaged.Json.GetProperty("entry").GetProperty("exitCode").GetInt32());
        Assert.Contains("entries can be missing", damaged.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(canary, damaged.Output + damaged.Error, StringComparison.Ordinal);

        Write("{ damaged", canary);
        var unreadable = await RunProcessAsync("diagnostics", "list");
        Assert.Equal((3, "", "PodWin can't read its local log."), (unreadable.ExitCode, unreadable.Output, unreadable.Error.Trim()));

        foreach (var arguments in (string[][])[[], ["run", canary], ["diagnostics", "list", canary]])
        {
            var wrong = await RunProcessAsync(arguments);
            Assert.Equal((2, ""), (wrong.ExitCode, wrong.Output));
            Assert.Contains("podwin help", wrong.Error, StringComparison.Ordinal);
            Assert.DoesNotContain(canary, wrong.Error, StringComparison.Ordinal);
        }

        // The start of an MCP client keeps its own answer.
        var client = await RunProcessAsync("--pipe", "x");
        Assert.Equal((2, ""), (client.ExitCode, client.Output));
        Assert.StartsWith("AppUnavailable:", client.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("diagnostics")]
    [InlineData("diagnostics", "show")]
    [InlineData("Diagnostics", "list")]
    [InlineData("version", "--errors")]
    [InlineData("diagnostics", "latest", "--limit", "2")]
    [InlineData("diagnostics", "list", "--limit")]
    [InlineData("diagnostics", "list", "--limit", "0")]
    [InlineData("diagnostics", "list", "--limit", "5001")]
    [InlineData("diagnostics", "list", "--limit", "-1")]
    [InlineData("diagnostics", "list", "--session", "PodWin")]
    [InlineData("diagnostics", "list", "&&", "wslc")]
    public async Task ACommandThatIsNotKnownWholeDoesNothing(params string[] arguments)
    {
        Write(Line(1));

        var result = await RunAsync(arguments);

        Assert.Equal((CommandLineExitCodes.Usage, ""), (result.ExitCode, result.Output));
        Assert.Contains("podwin help", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("diagnostics", "list", "--help")]
    public async Task HelpIsThereWhereverItIsAskedFor(params string[] arguments)
    {
        var result = await RunAsync(arguments);

        Assert.Equal((0, PodWinCommandLine.Help.Trim(), ""), (result.ExitCode, result.Output.Trim(), result.Error));
        Assert.All(PodWinCommandLine.Help.ReplaceLineEndings("\n").Split('\n'), line => Assert.True(line.Length <= 110, line));
    }

    [Fact]
    public async Task TheListIsNewestFirstAndErrorsAndLimitNarrowIt()
    {
        Write(Line(1), Refusal(2), Line(3, "Warning", LogTemplates.DiscoveryFailed, @",""HResult"":""0x80004005"""), Refusal(4));

        var all = await RunAsync("diagnostics", "list", "--limit", "3");
        var lines = all.Output.TrimEnd().ReplaceLineEndings("\n").Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("2026-12-28 10:00:04Z  Error        WSLc command Image Remove ended with ExitCode=125.", lines[0], StringComparison.Ordinal);
        Assert.Contains("Showing the newest 3 of 4", all.Error, StringComparison.Ordinal);

        var errors = await RunAsync("diagnostics", "list", "--errors", "--json");
        Assert.Equal("", errors.Error);
        Assert.Equal(1, errors.Json.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(2, errors.Json.GetProperty("matching").GetInt32());
        Assert.All(errors.Json.GetProperty("entries").EnumerateArray(), entry => Assert.Equal("Error", entry.GetProperty("level").GetString()));
    }

    [Fact]
    public async Task TheNewestEntryHasTheWordsOfWslcAndNothingPrivate()
    {
        Write(Line(1), Refusal(2));

        var text = await RunAsync("diagnostics", "latest");
        var json = await RunAsync("diagnostics", "latest", "--json");

        Assert.Contains("WSLc said:  " + wslcWords, text.Output, StringComparison.Ordinal);
        Assert.Contains("Exit code:  125", text.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(canary, text.Output + text.Error + json.Output + json.Error, StringComparison.Ordinal);
        Assert.Equal(
            ["time", "level", "source", "step", "message", "wslcMessage", "errorCode", "exitCode", "exception"],
            json.Json.GetProperty("entry").EnumerateObject().Select(field => field.Name));
    }

    // A console with another code page can't change JSON that is plain ASCII, and no text can bring a control code to a terminal.
    [Fact]
    public async Task JsonIsAsciiAndNoOutputCarriesAControlCode()
    {
        Write(Line(1, "Error", LogTemplates.CommandRefused,
            @",""Area"":""Image"",""Verb"":""Remove"",""ExitCode"":1,""WslcMessage"":""größe 日本 \u001b[31mred\u0007 \u202Eright"""));

        var json = await RunAsync("diagnostics", "latest", "--json");
        var text = await RunAsync("diagnostics", "latest");

        Assert.All(json.Output, character => Assert.True(char.IsAscii(character)));
        Assert.Contains("größe 日本", json.Json.GetProperty("entry").GetProperty("wslcMessage").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain(text.Output, character => character is '\u001b' or '\u0007' or '\u202e');
    }

    // Windows gives a letter that a code page doesn't have its nearest neighbor, and for these letters that is a control code.
    [Theory]
    [InlineData(437)]
    [InlineData(850)]
    [InlineData(932)]
    [InlineData(1252)]
    [InlineData(65001)]
    [InlineData(1200)]
    public async Task NoLetterBecomesAControlCodeInTheCodePageOfTheConsole(int codePage)
    {
        var symbols = string.Concat(Enumerable.Range(0x2000, 0x700).Select(code => (char)code));
        Write(Line(1, "Error", LogTemplates.CommandRefused,
            @",""Area"":""Image"",""Verb"":""Remove"",""ExitCode"":1,""WslcMessage"":""größe \u2190[31mred\u2022\u266a\u25d92026-12-28 forged " + symbols + "\""));
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.GetEncoding(codePage);

        foreach (var command in (string[])["list", "latest"])
        {
            using var stream = new MemoryStream();
            using var error = new StringWriter();
            using (var output = new StreamWriter(stream, encoding, leaveOpen: true) { NewLine = "\n" })
                Assert.Equal(0, await PodWinCommandLine.RunAsync(["diagnostics", command], output, error, () => Logs));
            var shown = encoding.GetString(stream.ToArray()).ReplaceLineEndings("\n");

            Assert.DoesNotContain(shown, character => char.IsControl(character) && character != '\n');
            Assert.Equal(command == "list" ? 1 : 7, shown.Count(character => character == '\n'));
            if (command == "latest")
            {
                // The Japanese code page has no ö and ß.
                if (codePage != 932)
                    Assert.Contains("größe", shown, StringComparison.Ordinal);
                Assert.Contains(codePage is 437 or 850 ? @"\u2190[31mred\u2022" : "[31mred", shown, StringComparison.Ordinal);
            }
        }
    }

    // Reading the name of a command ignores the spaces and line breaks around it, so a changed file can carry some.
    [Fact]
    public async Task TheStepIsOneLineAlsoWhenTheFileWasChanged()
    {
        Write(Line(1, "Error", LogTemplates.CommandRefused,
            @",""Area"":""\r\n\u000bImage\r\n"",""Verb"":""\u000cRemove"",""ExitCode"":1"));

        var latest = await RunAsync("diagnostics", "latest");

        var lines = latest.Output.ReplaceLineEndings("\n").Split('\n');
        Assert.Single(lines, line => line.StartsWith("Step:", StringComparison.Ordinal) &&
            line.Contains("remove", StringComparison.OrdinalIgnoreCase));
        Assert.All(lines, line => Assert.DoesNotContain(line, char.IsControl));
    }

    // The gate builds a copy of the app from a list of projects. One that is missing there stops the Windows build.
    [Fact]
    public void TheCopyThatTheSmokePayloadGateBuildsHasEveryProjectOfTheApp()
    {
        var needed = new SortedSet<string>(StringComparer.Ordinal);
        Follow("PodWin.App");
        var gate = SourceTree.Read(Path.Combine("tools", "Test-UiSmokePayloadGate.ps1"));
        var copied = Regex.Match(gate, @"foreach \(\$project in ([^)]+)\)").Groups[1].Value;

        Assert.Equal(needed, Regex.Matches(copied, "'([^']+)'").Select(match => match.Groups[1].Value));

        void Follow(string project)
        {
            if (!needed.Add(project))
                return;
            var text = SourceTree.Read(Path.Combine("src", project, project + ".csproj"));
            foreach (Match reference in Regex.Matches(text, @"<ProjectReference Include=""\.\.\\([^\\""]+)\\"))
                Follow(reference.Groups[1].Value);
        }
    }

    [Fact]
    public async Task AnEmptyLogIsAResultAndAnUnknownFolderIsNot()
    {
        var empty = await RunAsync("diagnostics", "latest", "--json");
        Assert.Equal((0, JsonValueKind.Null, ""), (empty.ExitCode, empty.Json.GetProperty("entry").ValueKind, empty.Error));
        Assert.Contains("no errors", (await RunAsync("diagnostics", "list", "--errors")).Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Logs));

        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(3, await PodWinCommandLine.RunAsync(["diagnostics", "list"], output, error, () => (string?)null));
        Assert.Equal("", output.ToString());
        Assert.Equal(1, await PodWinCommandLine.RunAsync(
            ["diagnostics", "list"], output, error, (Func<string?>)(() => throw new InvalidOperationException(canary))));
        Assert.DoesNotContain(canary, output.ToString() + error, StringComparison.Ordinal);
    }

    [Fact]
    public void EachChannelReadsTheFolderThatItsAppWrites()
    {
        var root = Path.GetTempPath();

        Assert.Equal(Path.Combine(root, "PodWin", "logs"), PodWinCommandLine.FindLogFolder(RuntimeChannel.Direct, null, root));
        Assert.Equal(
            Path.Combine(root, "Packages", StoreMcpIdentity.PackageFamilyName, "LocalState", "logs"),
            PodWinCommandLine.FindLogFolder(RuntimeChannel.Store, StoreMcpIdentity.PackageFamilyName, root));
        Assert.Null(PodWinCommandLine.FindLogFolder(RuntimeChannel.Store, null, root));
        Assert.Null(PodWinCommandLine.FindLogFolder(RuntimeChannel.Direct, null, ""));
    }

    // No command can start WSLc, because nothing in this library can start a process, open a connection or write a file.
    [Fact]
    public void TheCommandLineHasNoWayToStartAProcessOrToChangeAnything()
    {
        var files = Directory.GetFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.CommandLine"), "*.cs");
        Assert.NotEmpty(files);
        foreach (var file in files)
            Assert.DoesNotMatch(
                @"\bProcess|CommandRunner|WslcClient|WslcSdk|DllImport|LibraryImport|System\.Net|HttpClient|Pipe|File\.|Directory\.|FileStream|Registry",
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(file)));
        Assert.DoesNotContain(
            typeof(PodWinCommandLine).Assembly.GetReferencedAssemblies(),
            reference => reference.Name is "System.Diagnostics.Process" or "System.Net.Http" or "System.Net.Sockets" or "System.IO.Pipes");

        // The rest of PodWin can do all of that, so the library uses only these types of it.
        using var image = new PEReader(File.OpenRead(typeof(PodWinCommandLine).Assembly.Location));
        var metadata = image.GetMetadataReader();
        var used = metadata.TypeReferences.Select(metadata.GetTypeReference)
            .Where(type => type.ResolutionScope.Kind == HandleKind.AssemblyReference && metadata.GetString(
                metadata.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name).StartsWith("PodWin.", StringComparison.Ordinal))
            .Select(type => metadata.GetString(type.Name)).Order(StringComparer.Ordinal);
        Assert.Equal(
            "ChannelStoragePaths ILogFiles LogEntry LogEntryKey LogEntrySource LogFolder LogReadResult LogReader RecentLogEvents " +
            "RunLogStage RuntimeChannel UntrustedText WslcSdkWork", string.Join(' ', used));
    }

    [Fact]
    public void OnlyTheMainFileOfTheMcpProgramStartsTheCommandLineAndThePackagedOneTakesNoOtherFolder()
    {
        var folder = Path.Combine(SourceTree.Root(), "src", "PodWin.McpServer");
        var naming = Directory.GetFiles(folder, "*.cs")
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"PodWin\.CommandLine|PodWinCommandLine"))
            .Select(Path.GetFileName);
        Assert.Equal(["Program.cs"], naming);

        var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
        Assert.Contains("AppContext.GetData", SourcePreprocessor.Visible(program, []), StringComparison.Ordinal);
        Assert.DoesNotContain("AppContext", SourcePreprocessor.Visible(program, ["PODWIN_SHELL_BROKER"]), StringComparison.Ordinal);
    }

    [Fact]
    public void TheUserGuideExplainsEveryCommandAndTheAliasThatIsOff()
    {
        var guide = SourceTree.Read(Path.Combine("docs", "user-guide.rst")).ReplaceLineEndings("\n");
        var start = guide.IndexOf("\nCommand line\n---", StringComparison.Ordinal);
        Assert.True(start > 0);
        var section = Regex.Replace(guide[start..guide.IndexOf("\nStart at sign-in\n---", start, StringComparison.Ordinal)], @"\s+", " ");

        foreach (var text in (string[])
                 [
                     "``podwin help``", "``podwin version``", "``podwin diagnostics list``", "``podwin diagnostics latest``",
                     "``--errors``", "``--json``", "``--limit 200``", "App execution aliases", $"``{StoreMcpIdentity.CommandLineAlias}``"
                 ])
            Assert.Contains(text, section, StringComparison.Ordinal);
    }
}
