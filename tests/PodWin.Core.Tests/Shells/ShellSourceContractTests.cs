using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// Source guards for the shell launch (#338). They read the sources and never run them.
public sealed class ShellSourceContractTests
{
    private const string shellsFolder = @"src\PodWin.Core\Shells";
    private const string launcherPath = @"src\PodWin.Core\Shells\WindowsTerminalLauncher.cs";

    // The pure data types of the shell launch. Presentation and the interface-test build may use these and nothing
    // else from PodWin.Core.Shells: every other type touches Windows or belongs to the broker.
    internal static readonly string[] PureShellTypes =
    [
        "ShellLaunchState", "ShellLaunchReason", "ShellLaunchResult", "ShellLaunchRequest", "IShellLaunchGuard",
        "IShellLaunchLog", "NullShellLaunchLog", "ShellBrokerTexts", "ShellInput", "ShellLimits", "ShellQualification"
    ];

    private static readonly string[] pureShellFiles =
    [
        "ShellLaunch.cs", "ShellInput.cs", "ShellMessages.cs", "ShellLimits.cs", "ShellQualification.cs"
    ];

    internal static readonly Regex SmokeForbidden = new(
        @"\b(" + string.Join("|", typeof(ShellInput).Assembly.GetTypes()
            .Where(type => type.Namespace == "PodWin.Core.Shells" && !type.IsNested && !PureShellTypes.Contains(type.Name))
            .Select(type => Regex.Escape(type.Name))
            .Order(StringComparer.Ordinal)) + @")\b",
        RegexOptions.CultureInvariant);

    [Fact]
    public void OnlyTheLauncherNamesTheTerminalProgramOrItsPackage()
    {
        string[] launcher = [launcherPath];

        Assert.Equal(launcher, ShellSourceScan.FilesWhere("src", text => text.Contains("wt.exe", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(
            launcher, ShellSourceScan.FilesWhere("src", text => text.Contains("Microsoft.WindowsTerminal", StringComparison.Ordinal)));
        Assert.Equal(
            launcher,
            ShellSourceScan.FilesWhere("src", text => Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(text), @"\b(TerminalAlias|TerminalPackageFamily)\b")));
    }

    [Fact]
    public void TheTerminalArgumentBuilderTakesOnlyThePathAndTheToken()
    {
        var builders = typeof(WindowsTerminalArguments).GetMethods(
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        var build = Assert.Single(builders, method => method.Name == "Build");

        Assert.Equal([typeof(string), typeof(ShellLaunchToken)], build.GetParameters().Select(parameter => parameter.ParameterType));
    }

    [Fact]
    public void OnlyTheLauncherCallsTheTerminalArgumentBuilder() =>
        Assert.Equal(
            [launcherPath],
            ShellSourceScan.FilesWhere("src", text => text.Contains("WindowsTerminalArguments.Build(", StringComparison.Ordinal)));

    [Fact]
    public void TheLauncherGivesTheTerminalArgumentBuilderOnlyThePathAndTheToken() =>
        Assert.Equal(
            ["brokerPath", "token"],
            ShellSourceScan.InvocationArguments(SourceTree.ReadCode(launcherPath), "WindowsTerminalArguments.Build").Select(Compact));

    [Fact]
    public void OnlyTheTerminalArgumentBuilderHoldsTheTerminalWords() =>
        Assert.Equal(
            [@"src\PodWin.Core\Shells\WindowsTerminalArguments.cs"],
            ShellSourceScan.FilesWhere("src", text => text.Contains("new-tab", StringComparison.Ordinal) ||
                text.Contains("--suppressApplicationTitle", StringComparison.Ordinal)));

    [Fact]
    public void TheLauncherFillsTheArgumentListAndNeverBuildsACommandString()
    {
        var launcher = SourceTree.ReadCode(launcherPath);
        var starter = Compact(launcher[launcher.IndexOf("class ProcessStarter", StringComparison.Ordinal)..]);

        Assert.Contains("newProcessStartInfo(fileName){UseShellExecute=false}", starter, StringComparison.Ordinal);
        Assert.Contains("foreach(varargumentinarguments)info.ArgumentList.Add(argument);", starter, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.Arguments\s*=|\bArguments\s*=\s", launcher);
        Assert.DoesNotMatch(@"UseShellExecute\s*=\s*true|\bcmd\b|powershell|\bpwsh\b|Verb\s*=", launcher);
    }

    [Fact]
    public void TheBrokerGetsItsWslcArgumentsFromTheSharedFunctionAndNothingElse()
    {
        var session = SourceTree.ReadCode(shellsFolder + @"\ShellBrokerSession.cs");

        Assert.Single(Regex.Matches(session, @"launcher\.Start\("));
        Assert.Equal(["arguments"], ShellSourceScan.InvocationArguments(session, "launcher.Start").Select(Compact));
        Assert.Equal(
            ["start.SessionName", "start.ContainerId", "start.ShellPath"],
            ShellSourceScan.InvocationArguments(session, "WslcShellArguments.Build").Select(Compact));
    }

    [Fact]
    public void NoEnvironmentVariableOrPathDecidesWhichProgramStarts()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), shellsFolder), "*.cs"))
        {
            var code = SourceTree.StripCommentsAndLiterals(File.ReadAllText(file));
            Assert.DoesNotMatch(
                @"GetEnvironmentVariables?|ExpandEnvironmentVariables|EnvironmentVariables|\.Environment\s*\[|\bSearchPathW?\b|FindExecutable",
                code);
        }

        // wslc is always the one in the WSL folder under Program Files, from the known-folder API.
        var ports = Compact(SourceTree.Read(shellsFolder + @"\WindowsBrokerPorts.cs"));
        Assert.Contains("environment.ProgramFilesFolder", ports, StringComparison.Ordinal);
        Assert.Contains(
            "newProcessStartInfo(Path.Combine(programFiles,\"WSL\",\"wslc.exe\")){UseShellExecute=false}", ports, StringComparison.Ordinal);
    }

    [Fact]
    public void NoPathToAProgramTravelsOverThePipe()
    {
        Assert.Equal(["ContainerId", "SessionName", "ShellPath", "Texts"], Properties(typeof(ShellStartMessage)));
        Assert.Equal(["Banner", "EarlyExit", "PressEnter", "ShellNotFound", "StartFailed"], Properties(typeof(ShellBrokerTexts)));
        Assert.Equal(["PressEnter", "Text"], Properties(typeof(ShellDeclinedMessage)));
        Assert.Equal(["Token"], Properties(typeof(ShellBrokerHello)));
        Assert.Equal(["ElapsedMilliseconds", "ExitCode"], Properties(typeof(ShellEndedMessage)));
        Assert.Empty(Properties(typeof(ShellStartedMessage)));
        Assert.Empty(Properties(typeof(ShellStartFailedMessage)));

        // The only input of the process seam is a list of arguments. The program is fixed in the implementation.
        var start = Assert.Single(typeof(IShellProcessLauncher).GetMethods());
        Assert.Equal([typeof(IReadOnlyList<string>)], start.GetParameters().Select(parameter => parameter.ParameterType));
    }

    [Fact]
    public void TheShellPipeAcceptsOnlyTheFirstInstanceOfItsName()
    {
        var source = SourceTree.ReadCode(shellsFolder + @"\ShellPipe.cs");

        Assert.Contains("fileFlagFirstPipeInstance=0x00080000;", Compact(source), StringComparison.Ordinal);
        var arguments = CreatePipeArguments(source);
        Assert.Contains("fileFlagFirstPipeInstance", arguments[1], StringComparison.Ordinal);
        Assert.Equal("1", arguments[3]);
    }

    [Fact]
    public void TheShellPipeRefusesRemoteClients()
    {
        var source = SourceTree.ReadCode(shellsFolder + @"\ShellPipe.cs");

        Assert.Contains("pipeRejectRemoteClients=0x00000008;", Compact(source), StringComparison.Ordinal);
        Assert.Equal("pipeRejectRemoteClients", CreatePipeArguments(source)[2]);
    }

    [Fact]
    public void TheShellPipeHandleIsNotInheritable() =>
        Assert.Contains(
            "InheritHandle=0}", Compact(SourceTree.ReadCode(shellsFolder + @"\ShellPipe.cs")), StringComparison.Ordinal);

    private static string[] CreatePipeArguments(string source) =>
        [.. ShellSourceScan.InvocationArguments(source, "ShellNative.CreateNamedPipeW").Select(Compact)];

    [Fact]
    public void TheBrokerWindowNeverChangesTheModesItSharesWithWslc()
    {
        var ports = SourceTree.ReadCode(shellsFolder + @"\WindowsBrokerPorts.cs");

        Assert.Contains("Console.CancelKeyPress+=IgnoreInterrupt;", Compact(ports), StringComparison.Ordinal);
        Assert.DoesNotMatch(
            @"SetConsoleCtrlHandler|TreatControlCAsInput|OutputEncoding|InputEncoding|SetConsoleOutputCP|SetConsoleCP|AllocConsole|FreeConsole|AttachConsole",
            ports);
        Assert.DoesNotMatch(@"CreateNoWindow|RedirectStandard|CREATE_NEW_CONSOLE", ports);
    }

    [Fact]
    public void TheLaunchLogsStatesAndReasonsAndNeverWritesNames()
    {
        foreach (var file in new[] { "ShellLaunchCoordinator.cs", "ShellBrokerSession.cs" })
        {
            var code = SourceTree.ReadCode(Path.Combine(shellsFolder, file));
            Assert.DoesNotMatch(@"\bILogger|Console\.|Debug\.|Trace\.|EventLog|File\.Write|Logger", code);
        }

        var coordinator = SourceTree.ReadCode(shellsFolder + @"\ShellLaunchCoordinator.cs");
        Assert.Equal(["state", "reason"], ShellSourceScan.InvocationArguments(coordinator, "launchLog.Record").Select(Compact));
    }

    [Fact]
    public void PodWinLearnsHowWslcEndedOnlyOverThePipeAndNeverFromTheExitCodeOfAProcess()
    {
        // The broker ends with 0 after a shell, so the exit code of its process says nothing. PodWin starts Windows Terminal
        // and lets it go, and it asks a peer only whether it still runs.
        Assert.DoesNotMatch(
            @"\bExitCode\b|WaitForExit|\.Wait\(|WaitForSingleObject|GetExitCodeProcess", SourceTree.ReadCode(launcherPath));

        var inspector = Compact(SourceTree.ReadCode(shellsFolder + @"\WindowsShellPeerInspector.cs"));
        Assert.Single(Regex.Matches(inspector, "GetExitCodeProcess"));
        Assert.Contains(
            "ShellNative.GetExitCodeProcess(handle,outvarexitCode)&&exitCode==ShellNative.StillActive;", inspector,
            StringComparison.Ordinal);

        var coordinator = SourceTree.ReadCode(shellsFolder + @"\ShellLaunchCoordinator.cs");
        Assert.DoesNotMatch(@"GetExitCodeProcess|WaitForExit", coordinator);
        // The only exit code that it reads is the one in the report of the broker.
        var exitCodes = Regex.Matches(coordinator, @"\w+\.ExitCode\b").Select(match => match.Value).Distinct();
        Assert.Equal(["ended.ExitCode"], exitCodes);
    }

    [Fact]
    public void TheBytesOfATokenComeOnlyFromTheSecureRandomGenerator()
    {
        var token = SourceTree.ReadCode(shellsFolder + @"\ShellLaunchToken.cs");

        Assert.Single(Regex.Matches(token, @"RandomNumberGenerator\.GetBytes\("));
        // No clock, counter, GUID or seeded generator may take part: each of them can be guessed.
        Assert.DoesNotMatch(
            @"DateTime|Stopwatch|TickCount|TimeProvider|GetTimestamp|\bTicks\b|\bRandom\b|\bGuid\b|Interlocked|Environment\.", token);
    }

    [Fact]
    public void TheProgramOfAProcessIsReadFromItsHandleAndNeverFromItsModules()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), shellsFolder), "*.cs"))
        {
            // Process.MainModule reads the memory of the other process, which that process can change.
            var code = SourceTree.StripCommentsAndLiterals(File.ReadAllText(file));
            Assert.DoesNotMatch(@"MainModule|ProcessModule|\.Modules\b|GetProcessById|GetProcessesByName|GetProcesses\b", code);
        }

        var inspector = Compact(SourceTree.ReadCode(shellsFolder + @"\WindowsShellPeerInspector.cs"));
        Assert.Contains("ShellNative.QueryFullProcessImageNameW(handle,", inspector, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePipeClientDoesNotAllowTheServerToActAsTheBroker()
    {
        var source = Compact(SourceTree.ReadCode(shellsFolder + @"\ShellPipe.cs"));

        Assert.Contains("PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"TokenImpersonationLevel\.(Impersonation|Delegation|Identification|None)", source);
    }

    [Theory]
    [InlineData("Opened", "Shell opened for {name}.", "Windows Terminal")]
    [InlineData("ElevationDiffers", "does not say which side is elevated", "Nothing was sent")]
    [InlineData("Declined", "couldn't confirm within 15 seconds", "Nothing was sent")]
    [InlineData("Cancelled", "before the request was sent", "Nothing was started")]
    [InlineData("Abandoned", "after the request was sent", "may have started")]
    public void TheCommentOfAStateSaysWhatPodWinCanAndCannotTellFromIt(string state, string first, string second)
    {
        var source = SourceTree.Read(shellsFolder + @"\ShellLaunch.cs");
        var match = Regex.Match(source, @"((?:^[ \t]*///.*\r?\n)+)[ \t]*" + state + @"\b", RegexOptions.Multiline);

        Assert.True(match.Success, $"{state} has no XML comment.");
        var comment = Regex.Replace(match.Groups[1].Value, @"\s*///\s*", " ");
        Assert.Contains(first, comment, StringComparison.Ordinal);
        Assert.Contains(second, comment, StringComparison.Ordinal);
    }

    [Fact]
    public void CodeThatTheSmokeBuildsCompileUsesOnlyThePureShellTypes()
    {
        var (removed, included) = SmokeRemovedPatterns();
        var offenders = new List<string>();
        foreach (var relative in ShellSourceScan.FilesRelative(@"src\PodWin.App"))
        {
            var inApp = relative[@"src\PodWin.App\".Length..];
            if (removed.Any(pattern => Matches(pattern, inApp)) && !included.Any(pattern => Matches(pattern, inApp)))
                continue;
            var text = File.ReadAllText(Path.Combine(SourceTree.Root(), relative));
            if (SmokeForbidden.IsMatch(SmokeVisible(text)))
                offenders.Add(relative);
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void PresentationUsesOnlyThePureShellTypes() =>
        Assert.Empty(ShellSourceScan.FilesWhere(@"src\PodWin.Presentation", text => SmokeForbidden.IsMatch(text)));

    [Fact]
    public void ThePureShellTypesExistAndTouchNoWindowsApi()
    {
        var existing = typeof(ShellInput).Assembly.GetTypes()
            .Where(type => type.Namespace == "PodWin.Core.Shells")
            .Select(type => type.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(PureShellTypes, name => Assert.Contains(name, existing));
        foreach (var file in pureShellFiles)
            Assert.DoesNotMatch(
                @"DllImport|LibraryImport|SupportedOSPlatform|ProcessStartInfo|NamedPipe|Process\.Start|\bShellNative\b",
                SourceTree.ReadCode(shellsFolder + @"\" + file));
    }

    [Theory]
    [InlineData("#if PODWIN_UI_SMOKE\nvar c = WindowsShellLaunch.CreateCoordinator();\n#endif", true)]
    [InlineData("#if !PODWIN_UI_SMOKE\nvar c = WindowsShellLaunch.CreateCoordinator();\n#endif", false)]
    [InlineData("#if !PODWIN_UI_SMOKE\nvar c = 1;\n#else\nvar c = new WindowsTerminalLauncher(e);\n#endif", true)]
    [InlineData("#if !PODWIN_UI_SMOKE\nvar c = new WindowsTerminalLauncher(e);\n#else\nvar c = 1;\n#endif", false)]
    [InlineData("#if PODWIN_DIRECT && !PODWIN_UI_SMOKE\nvar c = new WindowsShellPeerInspector();\n#endif", false)]
    [InlineData("#if PODWIN_UI_SMOKE || PODWIN_DIRECT\nvar c = new WindowsShellPeerInspector();\n#endif", true)]
    [InlineData("#if X\n#elif PODWIN_UI_SMOKE\nvar c = new ShellPipeException();\n#endif", true)]
    [InlineData("#if PODWIN_STORE\n#elif PODWIN_DIRECT\n#else\nvar c = new ShellPipeException();\n#endif", false)]
    [InlineData("var c = new ShellLaunchCoordinator();", true)]
    [InlineData("var c = new ShellBrokerLocator(e);", true)]
    [InlineData("var c = ShellLaunchState.Opened; var d = new ShellLaunchRequest(a, b, c, d, e);", false)]
    [InlineData("using PodWin.Core.Shells;\nvar t = new ShellBrokerTexts(a, b, c, d, e);", false)]
    public void TheSmokeScannerSeesWhatTheSmokeCompilerSees(string source, bool visibleInSmoke) =>
        Assert.Equal(visibleInSmoke, SmokeForbidden.IsMatch(SmokeVisible(source)));

    // The Store and the Direct smoke builds each see their own branches.
    private static string SmokeVisible(string text) => string.Concat(
        SourcePreprocessor.Visible(text, ["PODWIN_UI_SMOKE", "PODWIN_STORE"]),
        SourcePreprocessor.Visible(text, ["PODWIN_UI_SMOKE", "PODWIN_DIRECT"]));

    private static string[] Properties(Type type) =>
    [
        .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
    ];

    private static string Compact(string value) => Regex.Replace(value, @"\s+", string.Empty);

    // The files that the NativeSmoke configuration takes out of the compile, and the ones it puts back.
    private static (List<string> Removed, List<string> Included) SmokeRemovedPatterns()
    {
        var project = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj")).Root!;
        var items = project.Elements("ItemGroup")
            .Where(group => (string?)group.Attribute("Condition") == "'$(Configuration)' == 'NativeSmoke'")
            .SelectMany(group => group.Elements("Compile"))
            .ToArray();
        List<string> Patterns(string attribute) =>
        [
            .. items.Select(item => (string?)item.Attribute(attribute))
                .OfType<string>()
                .SelectMany(value => value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        ];
        return (Patterns("Remove"), Patterns("Include"));
    }

    private static bool Matches(string pattern, string relativePath)
    {
        var expression = "^" + Regex.Escape(pattern.Replace('/', '\\'))
            .Replace(@"\*\*\\", @"(?:.*\\)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", @"[^\\]*", StringComparison.Ordinal) + "$";
        return Regex.IsMatch(relativePath, expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}

internal static class ShellSourceScan
{
    public static IEnumerable<string> FilesRelative(string folder) =>
        Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), folder), "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(SourceTree.Root(), path))
            .Where(path => !path.Contains(@"\obj\", StringComparison.Ordinal) && !path.Contains(@"\bin\", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    public static string[] FilesWhere(string folder, Func<string, bool> predicate) =>
        [.. FilesRelative(folder).Where(path => predicate(File.ReadAllText(Path.Combine(SourceTree.Root(), path))))];

    public static string[] InvocationArguments(string source, string invocation)
    {
        var matches = Regex.Matches(source, $@"\b{Regex.Escape(invocation)}\s*\(", RegexOptions.CultureInvariant);
        Assert.Single(matches);
        var open = source.IndexOf('(', matches[0].Index);
        var depth = 0;
        var start = open + 1;
        var arguments = new List<string>();
        for (var index = open; index < source.Length; index++)
        {
            switch (source[index])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    if (--depth == 0)
                    {
                        arguments.Add(source[start..index].Trim());
                        return [.. arguments];
                    }
                    break;
                case ',' when depth == 1:
                    arguments.Add(source[start..index].Trim());
                    start = index + 1;
                    break;
            }
        }
        throw new InvalidOperationException($"Unterminated invocation: {invocation}");
    }
}

/// <summary>Keeps the text of the branches that the compiler keeps for a set of defined symbols.</summary>
internal static class SourcePreprocessor
{
    public static string Visible(string source, string[] defined)
    {
        var output = new StringBuilder();
        var branches = new Stack<(bool Parent, bool Taken)>();
        var active = true;
        foreach (var line in source.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("#if ", StringComparison.Ordinal))
            {
                var holds = Evaluate(trimmed[4..], defined);
                branches.Push((active, holds));
                active = active && holds;
            }
            else if (trimmed.StartsWith("#elif ", StringComparison.Ordinal) && branches.Count > 0)
            {
                var (parent, taken) = branches.Pop();
                var holds = !taken && Evaluate(trimmed[6..], defined);
                active = parent && holds;
                branches.Push((parent, taken || holds));
            }
            else if (trimmed.StartsWith("#else", StringComparison.Ordinal) && branches.Count > 0)
            {
                var (parent, taken) = branches.Pop();
                active = parent && !taken;
                branches.Push((parent, true));
            }
            else if (trimmed.StartsWith("#endif", StringComparison.Ordinal) && branches.Count > 0)
            {
                active = branches.Pop().Parent;
            }
            else if (active)
            {
                output.Append(line).Append('\n');
            }
        }
        return output.ToString();
    }

    // Symbols, !, && and || with parentheses: the forms the App uses.
    private static bool Evaluate(string expression, string[] defined)
    {
        var tokens = Regex.Matches(expression, @"[A-Za-z_][A-Za-z0-9_]*|&&|\|\||!|\(|\)").Select(match => match.Value).ToArray();
        var position = 0;
        return Or();

        bool Or()
        {
            var value = And();
            while (position < tokens.Length && tokens[position] == "||")
            {
                position++;
                value |= And();
            }
            return value;
        }

        bool And()
        {
            var value = Not();
            while (position < tokens.Length && tokens[position] == "&&")
            {
                position++;
                value &= Not();
            }
            return value;
        }

        bool Not()
        {
            if (tokens[position] == "!")
            {
                position++;
                return !Not();
            }
            if (tokens[position] == "(")
            {
                position++;
                var inner = Or();
                position++;
                return inner;
            }
            return defined.Contains(tokens[position++], StringComparer.Ordinal);
        }
    }
}
