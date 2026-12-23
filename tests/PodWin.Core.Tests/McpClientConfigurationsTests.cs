using System.Collections.Immutable;
using System.Text.Json;

namespace PodWin.Core.Tests;

public sealed class McpClientConfigurationsTests
{
    private const string storeCommand =
        @"C:\Users\jane\AppData\Local\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe";
    private const string pipe = "PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c";
    private const string appExecutable =
        @"C:\Program Files\WindowsApps\MightyB.PodWin_2.0.0.0_x64__d0y5j9g26c5nc\PodWin.exe";

    private static string[] Arguments(string app = appExecutable, string pipeName = pipe) =>
        ["--pipe", pipeName, "--app-executable", app];

    public static TheoryData<McpClientFormat, string> ExactTexts => new()
    {
        {
            McpClientFormat.Json,
            """
            {
              "command": "C:\\Users\\jane\\AppData\\Local\\Microsoft\\WindowsApps\\MightyB.PodWin_d0y5j9g26c5nc\\podwin-mcp.exe",
              "args": [
                "--pipe",
                "PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
                "--app-executable",
                "C:\\Program Files\\WindowsApps\\MightyB.PodWin_2.0.0.0_x64__d0y5j9g26c5nc\\PodWin.exe"
              ]
            }
            """
        },
        {
            McpClientFormat.RawCommand,
            @"C:\Users\jane\AppData\Local\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe " +
            @"--pipe PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c --app-executable " +
            "\"C:\\Program Files\\WindowsApps\\MightyB.PodWin_2.0.0.0_x64__d0y5j9g26c5nc\\PodWin.exe\""
        },
        {
            McpClientFormat.GitHubCopilot,
            """
            {
              "mcpServers": {
                "podwin": {
                  "type": "stdio",
                  "command": "C:\\Users\\jane\\AppData\\Local\\Microsoft\\WindowsApps\\MightyB.PodWin_d0y5j9g26c5nc\\podwin-mcp.exe",
                  "args": [
                    "--pipe",
                    "PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
                    "--app-executable",
                    "C:\\Program Files\\WindowsApps\\MightyB.PodWin_2.0.0.0_x64__d0y5j9g26c5nc\\PodWin.exe"
                  ],
                  "tools": ["*"]
                }
              }
            }
            """
        },
        {
            McpClientFormat.VisualStudioCode,
            """
            {
              "mcpServers": {
                "podwin": {
                  "type": "stdio",
                  "command": "C:\\Users\\jane\\AppData\\Local\\Microsoft\\WindowsApps\\MightyB.PodWin_d0y5j9g26c5nc\\podwin-mcp.exe",
                  "args": [
                    "--pipe",
                    "PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
                    "--app-executable",
                    "C:\\Program Files\\WindowsApps\\MightyB.PodWin_2.0.0.0_x64__d0y5j9g26c5nc\\PodWin.exe"
                  ],
                  "tools": ["*"]
                }
              }
            }
            """
        },
        {
            McpClientFormat.ClaudeDesktop,
            """
            {
              "mcpServers": {
                "podwin": {
                  "command": "C:\\Users\\jane\\AppData\\Local\\Microsoft\\WindowsApps\\MightyB.PodWin_d0y5j9g26c5nc\\podwin-mcp.exe",
                  "args": [
                    "--pipe",
                    "PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
                    "--app-executable",
                    "C:\\Program Files\\WindowsApps\\MightyB.PodWin_2.0.0.0_x64__d0y5j9g26c5nc\\PodWin.exe"
                  ]
                }
              }
            }
            """
        }
    };

    [Theory]
    [MemberData(nameof(ExactTexts))]
    public void EachFormatBuildsExactlyThisText(McpClientFormat format, string expected) =>
        Assert.Equal(expected.ReplaceLineEndings("\r\n"),
            McpClientConfigurations.Build(format, storeCommand, Arguments()));

    [Fact]
    public void TheDirectLaunchKeepsItsBareSidecarName()
    {
        var text = McpClientConfigurations.Build(
            McpClientFormat.Json, "PodWin.McpServer.exe", Arguments(@"C:\PodWin\PodWin.exe", "PodWin.AgentMcp.Direct.a.1.b"));

        Assert.Equal(
            """
            {
              "command": "PodWin.McpServer.exe",
              "args": [
                "--pipe",
                "PodWin.AgentMcp.Direct.a.1.b",
                "--app-executable",
                "C:\\PodWin\\PodWin.exe"
              ]
            }
            """.ReplaceLineEndings("\r\n"), text);
    }

    // Spaces, &, an apostrophe, parentheses, %, curly quotes, Unicode and a double quote in the path.
    public static TheoryData<string> AwkwardPaths => new()
    {
        @"C:\Program Files\PodWin\PodWin.exe",
        @"C:\Users\Zoë Müller\AppData\Local\PodWin.exe",
        @"C:\Users\山田 太郎\PodWin.exe",
        @"C:\Tom & Jerry\it's (1)\PodWin.exe",
        @"C:\100% done\PodWin.exe",
        @"C:\pre%USERNAME%post\PodWin.exe",
        "C:\\O\u2019Brien\\\u201Csmart\u201D\\PodWin.exe",
        @"C:\dollar$sign\back`tick\PodWin.exe",
        "C:\\PodWin \"Preview\".exe",
        "C:\\emoji \U0001F600\\PodWin.exe"
    };

    [Theory]
    [MemberData(nameof(AwkwardPaths))]
    public void EveryJsonFormatParsesBackToTheIssuedCommandAndArguments(string path)
    {
        var command = path;
        string[] arguments = Arguments(path);
        foreach (var format in new[]
            {
                McpClientFormat.Json, McpClientFormat.GitHubCopilot, McpClientFormat.VisualStudioCode,
                McpClientFormat.ClaudeDesktop
            })
        {
            using var document = JsonDocument.Parse(McpClientConfigurations.Build(format, command, arguments));
            var server = McpClientConfigurations.IsPreset(format)
                ? Assert.Single(Assert.Single(document.RootElement.EnumerateObject(), p => p.Name == "mcpServers")
                    .Value.EnumerateObject()).Value
                : document.RootElement;
            Assert.Equal(command, server.GetProperty("command").GetString());
            Assert.Equal(arguments, server.GetProperty("args").EnumerateArray().Select(item => item.GetString()));
        }
    }

    [Fact]
    public void EveryPresetHoldsOnlyThePodwinEntryWithTheFieldsItsClientDocuments()
    {
        foreach (var (format, keys) in new (McpClientFormat, string[])[]
            {
                (McpClientFormat.GitHubCopilot, ["type", "command", "args", "tools"]),
                (McpClientFormat.VisualStudioCode, ["type", "command", "args", "tools"]),
                (McpClientFormat.ClaudeDesktop, ["command", "args"])
            })
        {
            using var document = JsonDocument.Parse(McpClientConfigurations.Build(format, storeCommand, Arguments()));
            var root = Assert.Single(document.RootElement.EnumerateObject());
            Assert.Equal("mcpServers", root.Name);
            var entry = Assert.Single(root.Value.EnumerateObject());
            Assert.Equal(McpClientConfigurations.ServerName, entry.Name);
            Assert.Equal(keys, entry.Value.EnumerateObject().Select(property => property.Name));
            if (keys.Contains("type"))
            {
                Assert.Equal("stdio", entry.Value.GetProperty("type").GetString());
                Assert.Equal(["*"], entry.Value.GetProperty("tools").EnumerateArray().Select(item => item.GetString()));
            }
        }
    }

    [Fact]
    public void JsonKeepsNonAsciiTextReadableAndTheCopyCarriesNothingElse()
    {
        var text = McpClientConfigurations.Build(
            McpClientFormat.Json, @"C:\Users\山田\Zoë's\podwin-mcp.exe", Arguments());

        Assert.Contains(@"C:\\Users\\山田\\Zoë's\\podwin-mcp.exe", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", text, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(text);
        Assert.Equal(["command", "args"], document.RootElement.EnumerateObject().Select(property => property.Name));
    }

    public static TheoryData<string, string[], string, McpCommandShell, bool> RawCommands => new()
    {
        // Plain tokens need no quotes, so both shells run it as typed.
        {
            @"C:\Users\jane\AppData\Local\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe",
            ["--pipe", pipe, "--app-executable", @"C:\PodWin\PodWin.exe"],
            @"C:\Users\jane\AppData\Local\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe " +
            @"--pipe PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c --app-executable C:\PodWin\PodWin.exe",
            McpCommandShell.Both, false
        },
        // Unicode letters need no quotes either.
        {
            @"C:\Users\山田\Zoë\podwin-mcp.exe", ["--pipe", pipe],
            @"C:\Users\山田\Zoë\podwin-mcp.exe --pipe PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
            McpCommandShell.Both, false
        },
        // A double-quoted argument works in both shells.
        {
            "podwin-mcp.exe", ["--app-executable", @"C:\Program Files\WindowsApps\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\Program Files\\WindowsApps\\PodWin.exe\"",
            McpCommandShell.Both, false
        },
        {
            "podwin-mcp.exe", ["--app-executable", @"C:\Tom & Jerry\it's (1)\Zoë 山田\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\Tom & Jerry\\it's (1)\\Zoë 山田\\PodWin.exe\"",
            McpCommandShell.Both, false
        },
        {
            "podwin-mcp.exe", ["--app-executable", "C:\\O\u2019Brien\\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\O\u2019Brien\\PodWin.exe\"",
            McpCommandShell.Both, false
        },
        // A space next to the mark would force quotes anyway, so each mark also stands alone in a path.
        {
            "podwin-mcp.exe", ["--app-executable", @"C:\O'Brien\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\O'Brien\\PodWin.exe\"",
            McpCommandShell.Both, false
        },
        {
            "podwin-mcp.exe", ["--app-executable", @"C:\Tom&Jerry\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\Tom&Jerry\\PodWin.exe\"",
            McpCommandShell.Both, false
        },
        {
            "podwin-mcp.exe", ["--app-executable", @"C:\a(1)\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\a(1)\\PodWin.exe\"",
            McpCommandShell.Both, false
        },
        {
            @"C:\Tom&Jerry\podwin-mcp.exe", ["--pipe", pipe],
            "\"C:\\Tom&Jerry\\podwin-mcp.exe\" --pipe PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
            McpCommandShell.Cmd, true
        },
        // A quoted program path runs in cmd. PowerShell needs & in front of it.
        {
            @"C:\Users\Jane Doe\podwin-mcp.exe", ["--pipe", pipe],
            "\"C:\\Users\\Jane Doe\\podwin-mcp.exe\" --pipe PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
            McpCommandShell.Cmd, true
        },
        {
            @"C:\Tom & Jerry\podwin-mcp.exe", ["--app-executable", @"C:\Program Files\PodWin.exe"],
            "\"C:\\Tom & Jerry\\podwin-mcp.exe\" --app-executable \"C:\\Program Files\\PodWin.exe\"",
            McpCommandShell.Cmd, true
        },
        // % can't be quoted for cmd, so the command is written for PowerShell.
        {
            "podwin-mcp.exe", ["--app-executable", @"C:\100% done\PodWin.exe"],
            @"podwin-mcp.exe --app-executable 'C:\100% done\PodWin.exe'",
            McpCommandShell.PowerShell, false
        },
        {
            @"C:\pre%USERNAME%post\podwin-mcp.exe", ["--pipe", pipe],
            @"& 'C:\pre%USERNAME%post\podwin-mcp.exe' --pipe PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
            McpCommandShell.PowerShell, false
        },
        // PowerShell reads curly single quotes as quote marks, so each one is doubled.
        {
            @"C:\it's 100%\podwin-mcp.exe", ["--app-executable", "C:\\O\u2019Brien\\PodWin.exe"],
            "& 'C:\\it''s 100%\\podwin-mcp.exe' --app-executable 'C:\\O\u2019\u2019Brien\\PodWin.exe'",
            McpCommandShell.PowerShell, false
        },
        // $, the backtick and curly double quotes can't be double-quoted for PowerShell. cmd takes them.
        {
            "podwin-mcp.exe", ["--app-executable", @"C:\dollar$sign\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\dollar$sign\\PodWin.exe\"",
            McpCommandShell.Cmd, false
        },
        {
            @"C:\back`tick\podwin-mcp.exe", ["--pipe", pipe],
            "\"C:\\back`tick\\podwin-mcp.exe\" --pipe PodWin.AgentMcp.Store.0f1e2d.4242.9a8b7c",
            McpCommandShell.Cmd, false
        },
        {
            "podwin-mcp.exe", ["--app-executable", "C:\\\u201Csmart\u201D\\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\\u201Csmart\u201D\\PodWin.exe\"",
            McpCommandShell.Cmd, false
        },
        {
            "podwin-mcp.exe", ["--app-executable", "C:\\low\u201Eq\\PodWin.exe"],
            "podwin-mcp.exe --app-executable \"C:\\low\u201Eq\\PodWin.exe\"",
            McpCommandShell.Cmd, false
        },
        // A path with both kinds can only be written for PowerShell, in single quotes.
        {
            "podwin-mcp.exe", ["--app-executable", @"C:\100%\dollar$sign\PodWin.exe"],
            @"podwin-mcp.exe --app-executable 'C:\100%\dollar$sign\PodWin.exe'",
            McpCommandShell.PowerShell, false
        }
    };

    [Theory]
    [MemberData(nameof(RawCommands))]
    public void ARawCommandIsQuotedForTheShellsThatCanRunIt(
        string command, string[] arguments, string expected, McpCommandShell shell, bool needsCallOperator)
    {
        var raw = McpClientConfigurations.BuildRawCommand(command, arguments);

        Assert.Equal(expected, raw.Text);
        Assert.Equal(shell, raw.Shell);
        Assert.Equal(needsCallOperator, raw.PowerShellNeedsCallOperator);
        Assert.Equal(expected, McpClientConfigurations.Build(McpClientFormat.RawCommand, command, arguments));
    }

    // A space next to a mark would force the quotes by itself, so each mark that a shell reads also stands alone.
    public static TheoryData<string, McpCommandShell> MarksInsideDoubleQuotes => new()
    {
        { "&", McpCommandShell.Both },
        { "'", McpCommandShell.Both },
        { "(", McpCommandShell.Both },
        { ")", McpCommandShell.Both },
        { "^", McpCommandShell.Both },
        { "|", McpCommandShell.Both },
        { "<", McpCommandShell.Both },
        { ">", McpCommandShell.Both },
        { ";", McpCommandShell.Both },
        { ",", McpCommandShell.Both },
        // PowerShell reads these as an expansion, an escape or a double quote, even inside double quotes.
        { "$", McpCommandShell.Cmd },
        { "`", McpCommandShell.Cmd },
        { "\u201C", McpCommandShell.Cmd },
        { "\u201D", McpCommandShell.Cmd },
        { "\u201E", McpCommandShell.Cmd }
    };

    [Theory]
    [MemberData(nameof(MarksInsideDoubleQuotes))]
    public void AMarkThatAShellReadsIsDoubleQuotedWhenItStandsAlone(string mark, McpCommandShell shell)
    {
        var raw = McpClientConfigurations.BuildRawCommand(
            "podwin-mcp.exe", ["--app-executable", $@"C:\a{mark}b\PodWin.exe"]);

        Assert.Equal($"podwin-mcp.exe --app-executable \"C:\\a{mark}b\\PodWin.exe\"", raw.Text);
        Assert.Equal(shell, raw.Shell);
        Assert.False(raw.PowerShellNeedsCallOperator);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("\"")]
    public void AMarkThatCmdCannotQuoteMakesTheCommandPowerShellOnlyWhenItStandsAlone(string mark)
    {
        var raw = McpClientConfigurations.BuildRawCommand(
            "podwin-mcp.exe", ["--app-executable", $@"C:\a{mark}b\PodWin.exe"]);

        Assert.Equal($@"podwin-mcp.exe --app-executable 'C:\a{mark}b\PodWin.exe'", raw.Text);
        Assert.Equal(McpCommandShell.PowerShell, raw.Shell);
        Assert.False(raw.PowerShellNeedsCallOperator);
    }

    // A "%" in the path puts every mark into single quotes, where PowerShell reads each kind of single quote.
    [Theory]
    [InlineData("'")]
    [InlineData("\u2018")]
    [InlineData("\u2019")]
    [InlineData("\u201A")]
    [InlineData("\u201B")]
    public void EachKindOfSingleQuoteIsDoubledInsideTheSingleQuotesOfAPowerShellCommand(string mark)
    {
        var raw = McpClientConfigurations.BuildRawCommand(
            "podwin-mcp.exe", ["--app-executable", $@"C:\100%\a{mark}b\PodWin.exe"]);

        Assert.Equal($@"podwin-mcp.exe --app-executable 'C:\100%\a{mark}{mark}b\PodWin.exe'", raw.Text);
        Assert.Equal(McpCommandShell.PowerShell, raw.Shell);
    }

    [Theory]
    [InlineData("")]
    [InlineData("line\nbreak")]
    [InlineData("tab\tstop")]
    public void ARawCommandRefusesATokenThatNoShellCanHoldAsOneWord(string token)
    {
        Assert.Throws<ArgumentException>(() => McpClientConfigurations.BuildRawCommand(
            "podwin-mcp.exe", ["--app-executable", token]));
        Assert.Throws<ArgumentException>(() => McpClientConfigurations.BuildRawCommand(
            token.Length == 0 ? " " : token, []));
    }

    [Fact]
    public void ThePresetsNameTheirClientAndTheFileTheyBelongIn()
    {
        Assert.Equal(
            ["GitHub Copilot", "Visual Studio Code", "Claude Desktop"],
            new[] { McpClientFormat.GitHubCopilot, McpClientFormat.VisualStudioCode, McpClientFormat.ClaudeDesktop }
                .Select(McpClientConfigurations.DisplayName));
        Assert.Equal(@"%USERPROFILE%\.copilot\mcp-config.json",
            McpClientConfigurations.ConfigurationFile(McpClientFormat.GitHubCopilot));
        Assert.Equal(McpClientConfigurations.ConfigurationFile(McpClientFormat.GitHubCopilot),
            McpClientConfigurations.ConfigurationFile(McpClientFormat.VisualStudioCode));
        Assert.Equal(@"%APPDATA%\Claude\claude_desktop_config.json",
            McpClientConfigurations.ConfigurationFile(McpClientFormat.ClaudeDesktop));
        Assert.Throws<ArgumentOutOfRangeException>(() => McpClientConfigurations.DisplayName(McpClientFormat.Json));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            McpClientConfigurations.ConfigurationFile(McpClientFormat.RawCommand));
        Assert.All(
            new[] { McpClientFormat.Json, McpClientFormat.RawCommand },
            format => Assert.False(McpClientConfigurations.IsPreset(format)));
    }

    // COPILOT_HOME replaces ~/.copilot for GitHub Copilot and for Visual Studio Code's Copilot harness. It never moves the
    // file of another client, and an empty value counts as not set. One pair of quotes and the spaces around the value are
    // not part of the path.
    [Theory]
    [InlineData(@"D:\Tools\Copilot Home", @"D:\Tools\Copilot Home\mcp-config.json")]
    [InlineData(@"D:\Tools\Copilot Home\", @"D:\Tools\Copilot Home\mcp-config.json")]
    [InlineData(@"""D:\Tools\Copilot Home""", @"D:\Tools\Copilot Home\mcp-config.json")]
    [InlineData(@"  ""D:\Tools\Copilot Home\""  ", @"D:\Tools\Copilot Home\mcp-config.json")]
    [InlineData(@"  D:\Tools\Copilot Home  ", @"D:\Tools\Copilot Home\mcp-config.json")]
    [InlineData(@"C:\", @"C:\mcp-config.json")]
    [InlineData(@"\\server\share\copilot", @"\\server\share\copilot\mcp-config.json")]
    [InlineData(@"\\server\share\", @"\\server\share\mcp-config.json")]
    [InlineData(@"C:\Users\山田\.copilot-test", @"C:\Users\山田\.copilot-test\mcp-config.json")]
    [InlineData("", @"%USERPROFILE%\.copilot\mcp-config.json")]
    [InlineData("  ", @"%USERPROFILE%\.copilot\mcp-config.json")]
    [InlineData(null, @"%USERPROFILE%\.copilot\mcp-config.json")]
    public void CopilotHomeMovesTheFileOfGitHubCopilotAndVisualStudioCodeAndNoOtherClient(
        string? copilotHome, string expected)
    {
        Assert.Equal(expected, McpClientConfigurations.ConfigurationFile(McpClientFormat.GitHubCopilot, copilotHome));
        Assert.Equal(expected, McpClientConfigurations.ConfigurationFile(McpClientFormat.VisualStudioCode, copilotHome));
        Assert.Equal(@"%APPDATA%\Claude\claude_desktop_config.json",
            McpClientConfigurations.ConfigurationFile(McpClientFormat.ClaudeDesktop, copilotHome));
    }

    // Only a full path names a folder. These values mean the current folder of the client, a folder of the current drive,
    // or nothing at all, and nothing here knows which, so the text names the variable and never resolves the value.
    [Theory]
    [InlineData(".copilot-alt")]
    [InlineData(@"..\copilot")]
    [InlineData("copilot")]
    [InlineData("C:")]
    [InlineData("C:copilot")]
    [InlineData(@"\Tools\Copilot")]
    [InlineData(@"~\.copilot")]
    [InlineData(@"%USERPROFILE%\.copilot-alt")]
    [InlineData(@"""D:\Tools")]
    [InlineData(@"D:\Tools""")]
    [InlineData(@"D:\Too""ls")]
    [InlineData(@"D:\<folder>")]
    [InlineData(@"D:\Tools|Copilot")]
    [InlineData("D:\\Tools\nCopilot")]
    [InlineData(@"""""D:\Tools""""")]
    [InlineData(@"""""")]
    [InlineData(@"\\")]
    [InlineData("//")]
    public void ACopilotHomeThatIsNotAFullPathIsShownAsTheVariableAndNoOtherClientChanges(string copilotHome)
    {
        const string variable = @"%COPILOT_HOME%\mcp-config.json";

        Assert.Equal(variable, McpClientConfigurations.ConfigurationFile(McpClientFormat.GitHubCopilot, copilotHome));
        Assert.Equal(variable, McpClientConfigurations.ConfigurationFile(McpClientFormat.VisualStudioCode, copilotHome));
        Assert.Equal(@"%APPDATA%\Claude\claude_desktop_config.json",
            McpClientConfigurations.ConfigurationFile(McpClientFormat.ClaudeDesktop, copilotHome));
    }

    [Fact]
    public void TheIssuedJsonParsesBackAndOtherShapesAreRefused()
    {
        var json = McpClientConfigurations.Build(McpClientFormat.Json, storeCommand, Arguments());

        Assert.True(McpClientConfigurations.TryParseLaunch(json, out var command, out var arguments));
        Assert.Equal(storeCommand, command);
        Assert.Equal(Arguments(), arguments);
        foreach (var refused in new[]
            {
                null, "", "   ", "{not json", "[]", "{}", """{"command":"x"}""", """{"args":["a"]}""",
                """{"command":"","args":[]}""", """{"command":1,"args":[]}""", """{"command":"x","args":"a"}""",
                """{"command":"x","args":["a",2]}"""
            })
        {
            Assert.False(McpClientConfigurations.TryParseLaunch(refused, out command, out arguments), refused);
            Assert.Null(command);
            Assert.Equal(ImmutableArray<string>.Empty, arguments);
        }
    }

    [Fact]
    public void ACommandWithoutArgumentsStillBuildsValidJson()
    {
        foreach (var format in new[]
            {
                McpClientFormat.Json, McpClientFormat.GitHubCopilot, McpClientFormat.VisualStudioCode,
                McpClientFormat.ClaudeDesktop
            })
        {
            using var document = JsonDocument.Parse(McpClientConfigurations.Build(format, "podwin-mcp.exe", []));
            Assert.Contains("\"args\": []", McpClientConfigurations.Build(format, "podwin-mcp.exe", []),
                StringComparison.Ordinal);
        }
    }
}
