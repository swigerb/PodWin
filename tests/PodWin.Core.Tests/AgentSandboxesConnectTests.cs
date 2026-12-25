using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Connecting an AI client in one step: what each copy action puts on the clipboard, how long it works, and the one
// sentence that each stop or erase action carries wherever the action appears.
public sealed class AgentSandboxesConnectTests
{
    private const string command =
        @"C:\Users\Jane Doe\AppData\Local\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe";
    private const string appExecutable =
        @"C:\Program Files\WindowsApps\MightyB.PodWin_2.0.1.0_x64__d0y5j9g26c5nc\PodWin.exe";
    private const string lifetime = "It works until you turn off MCP or close PodWin.";
    private const string tagKill = "Stops now. Keeps data.";
    private const string tagDestroy = "Deletes the container. Keeps its disk.";
    private const string tagRemove = "Deletes files for good.";

    private static IUiStrings English => LocalizationTests.English;
    private static readonly XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData(McpClientFormat.Json, "Copied the JSON configuration. " + lifetime)]
    [InlineData(McpClientFormat.RawCommand,
        "Copied the raw command. " + lifetime +
        " It runs in Command Prompt as it is. In PowerShell, type & and a space before it.")]
    [InlineData(McpClientFormat.GitHubCopilot,
        "Copied the GitHub Copilot configuration. " + lifetime +
        @" Add it to %USERPROFILE%\.copilot\mcp-config.json. If that file already lists other servers, add only the podwin entry to them.")]
    [InlineData(McpClientFormat.VisualStudioCode,
        "Copied the Visual Studio Code configuration. " + lifetime +
        @" Add it to %USERPROFILE%\.copilot\mcp-config.json. If that file already lists other servers, add only the podwin entry to them.")]
    [InlineData(McpClientFormat.ClaudeDesktop,
        "Copied the Claude Desktop configuration. " + lifetime +
        @" Add it to %APPDATA%\Claude\claude_desktop_config.json. If that file already lists other servers, add only the podwin entry to them.")]
    public async Task EachCopyPutsExactlyItsPreviewOnThePrivateClipboardAndNamesItsFormat(
        McpClientFormat format, string expectedMessage)
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out _);
        await EnableAsync(view);
        var clipboard = new RecordingClipboard();

        var message = view.CopyClientConfiguration(format, clipboard);

        var expected = McpClientConfigurations.Build(format, command, controller.Arguments);
        Assert.Equal(expectedMessage, message);
        Assert.Equal(expected, clipboard.Text);
        Assert.Equal(1, clipboard.Writes);
        Assert.Equal(ClipboardWriteOptions.Private, clipboard.Options);
        Assert.Equal(format, view.PreviewFormat);
        Assert.Equal(expected, view.McpEndpointPreview);
        Assert.Contains(controller.PipeName, clipboard.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EachPresetIsValidJsonForItsClientWithTheCurrentPipeNameAndPaths()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out _);
        await EnableAsync(view);
        var clipboard = new RecordingClipboard();

        foreach (var (format, hasType) in new[]
        {
            (McpClientFormat.GitHubCopilot, true), (McpClientFormat.VisualStudioCode, true),
            (McpClientFormat.ClaudeDesktop, false)
        })
        {
            view.CopyClientConfiguration(format, clipboard);
            using var document = JsonDocument.Parse(clipboard.Text!);
            var server = Assert.Single(document.RootElement.GetProperty("mcpServers").EnumerateObject());
            Assert.Equal("podwin", server.Name);
            Assert.Equal(hasType, server.Value.TryGetProperty("type", out _));
            Assert.Equal(command, server.Value.GetProperty("command").GetString());
            Assert.Equal(["--pipe", controller.PipeName, "--app-executable", appExecutable],
                server.Value.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()));
        }
    }

    [Fact]
    public async Task ACopyWhileMcpIsOffCopiesNothingAndChangesNothing()
    {
        await using var h = new SandboxUiHarness();
        var before = h.Store.Settings;
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out _);
        await ActivateAsync(view);
        var clipboard = new RecordingClipboard();

        var message = view.CopyClientConfiguration(McpClientFormat.ClaudeDesktop, clipboard);

        Assert.Equal("Turn on MCP to copy a configuration. A copied configuration works only while MCP is on.", message);
        Assert.Equal(0, clipboard.Writes);
        Assert.Equal(0, controller.Enables);
        Assert.False(h.Session.IsEnabled);
        Assert.Equal(0, h.Dialogs.EnablePrompts);
        Assert.Same(before, h.Store.Settings);
        Assert.Equal("", view.McpEndpointPreview);
    }

    [Fact]
    public async Task ACopyWhileMcpIsOnNeverTurnsAnythingOnOrSavesAnything()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out _);
        await EnableAsync(view);
        var saved = h.Store.Settings;
        var enables = controller.Enables;
        var prompts = h.Dialogs.EnablePrompts;

        foreach (var format in Enum.GetValues<McpClientFormat>())
            view.CopyClientConfiguration(format, new RecordingClipboard());

        Assert.Equal(enables, controller.Enables);
        Assert.Equal(prompts, h.Dialogs.EnablePrompts);
        Assert.Same(saved, h.Store.Settings);
        Assert.True(h.Session.IsEnabled);
    }

    [Fact]
    public async Task AnUnavailableClipboardSaysSoAndNothingLooksCopied()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out _);
        await EnableAsync(view);
        var clipboard = new RecordingClipboard { Succeeds = false };

        foreach (var format in Enum.GetValues<McpClientFormat>())
        {
            var message = view.CopyClientConfiguration(format, clipboard);
            Assert.Equal("The clipboard is unavailable. Nothing was copied.", message);
        }

        Assert.Equal(0, clipboard.Writes);
        Assert.Null(clipboard.Text);
    }

    [Fact]
    public async Task ACommandThatNoShellCanQuoteIsNotCopiedAsARawCommand()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session) { Command = "podwin-mcp.exe", AppExecutable = "C:\\bad\npath\\PodWin.exe" };
        using var view = Build(h, controller, out _);
        await EnableAsync(view);
        var clipboard = new RecordingClipboard();

        var message = view.CopyClientConfiguration(McpClientFormat.RawCommand, clipboard);

        Assert.Equal("This command can't be written as one line, so nothing was copied. Copy the JSON configuration instead.", message);
        Assert.Equal(0, clipboard.Writes);

        view.CopyClientConfiguration(McpClientFormat.Json, clipboard);
        Assert.Equal(McpClientConfigurations.Build(McpClientFormat.Json, "podwin-mcp.exe", controller.Arguments), clipboard.Text);
    }

    [Fact]
    public async Task ARawCommandNamesTheShellThatRunsIt()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out _);
        await EnableAsync(view);
        var clipboard = new RecordingClipboard();

        // A "$" can't be double-quoted for PowerShell; a "%" can't be quoted for Command Prompt.
        Assert.Equal("Copied the raw command. " + lifetime + " It runs in Command Prompt only. PowerShell reads a character in it differently.",
            await CopyRawAsync(controller, view, clipboard, @"C:\Tools\a$b\podwin-mcp.exe", @"C:\PodWin\PodWin.exe"));
        Assert.Equal("Copied the raw command. " + lifetime + " It runs in PowerShell only. Command Prompt can't quote a character in it.",
            await CopyRawAsync(controller, view, clipboard, "podwin-mcp.exe", @"C:\Program Files\100% PodWin\PodWin.exe"));
        Assert.Equal("Copied the raw command. " + lifetime,
            await CopyRawAsync(controller, view, clipboard, "podwin-mcp.exe", @"C:\PodWin\PodWin.exe"));
    }

    private static async Task<string> CopyRawAsync(LaunchController controller, AgentSandboxesViewModel view,
        RecordingClipboard clipboard, string newCommand, string newAppExecutable)
    {
        controller.Command = newCommand;
        controller.AppExecutable = newAppExecutable;
        controller.Reissue();
        await view.RefreshAsync(CancellationToken.None);
        return view.CopyClientConfiguration(McpClientFormat.RawCommand, clipboard);
    }

    [Fact]
    public async Task ThePreviewFollowsTheLastChosenFormat()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out _);
        await EnableAsync(view);

        Assert.Equal(McpClientFormat.Json, view.PreviewFormat);
        Assert.Equal("Preview of the JSON configuration.", view.McpPreviewCaption);

        view.CopyClientConfiguration(McpClientFormat.GitHubCopilot, new RecordingClipboard());
        Assert.Equal(@"Preview of the GitHub Copilot configuration. It belongs in %USERPROFILE%\.copilot\mcp-config.json.",
            view.McpPreviewCaption);
        Assert.StartsWith("{\r\n  \"mcpServers\"", view.McpEndpointPreview, StringComparison.Ordinal);

        view.CopyClientConfiguration(McpClientFormat.RawCommand, new RecordingClipboard());
        Assert.StartsWith("Preview of the raw command.", view.McpPreviewCaption, StringComparison.Ordinal);
        Assert.StartsWith("\"" + command + "\" --pipe ", view.McpEndpointPreview, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', view.McpEndpointPreview);
    }

    [Fact]
    public async Task CopilotHomeMovesTheNamedFileForGitHubCopilotAndVisualStudioCodeOnly()
    {
        var asked = new List<string>();
        await using var h = new SandboxUiHarness();
        using var view = Build(h, new LaunchController(h.Session), out _, name =>
        {
            asked.Add(name);
            return name == "COPILOT_HOME" ? @"D:\Copilot Home" : null;
        });
        await EnableAsync(view);
        const string file = @"D:\Copilot Home\mcp-config.json";

        foreach (var (format, client) in new[]
            { (McpClientFormat.GitHubCopilot, "GitHub Copilot"), (McpClientFormat.VisualStudioCode, "Visual Studio Code") })
        {
            var message = view.CopyClientConfiguration(format, new RecordingClipboard());
            Assert.EndsWith(
                $" Add it to {file}. If that file already lists other servers, add only the podwin entry to them.",
                message, StringComparison.Ordinal);
            Assert.Equal($"Preview of the {client} configuration. It belongs in {file}.", view.McpPreviewCaption);
        }
        Assert.Contains($"It belongs in {file}.", view.CopyForGitHubCopilotHelp, StringComparison.Ordinal);
        Assert.Contains($"It belongs in {file}.", view.CopyForVisualStudioCodeHelp, StringComparison.Ordinal);

        var claude = view.CopyClientConfiguration(McpClientFormat.ClaudeDesktop, new RecordingClipboard());
        Assert.Contains(@" Add it to %APPDATA%\Claude\claude_desktop_config.json.", claude, StringComparison.Ordinal);
        Assert.DoesNotContain("Copilot Home", view.CopyForClaudeDesktopHelp, StringComparison.Ordinal);
        Assert.Equal("COPILOT_HOME", Assert.Single(asked.Distinct()));
    }

    // A value that is not a full path is shown as the variable. The folder of this process is not the folder of the client,
    // so nothing here resolves it.
    [Fact]
    public async Task ACopilotHomeThatIsNotAFullPathIsShownAsTheVariableAndNeverResolved()
    {
        await using var h = new SandboxUiHarness();
        using var view = Build(h, new LaunchController(h.Session), out _,
            name => name == "COPILOT_HOME" ? ".copilot-alt" : null);
        await EnableAsync(view);
        const string file = @"%COPILOT_HOME%\mcp-config.json";

        foreach (var (format, client) in new[]
            { (McpClientFormat.GitHubCopilot, "GitHub Copilot"), (McpClientFormat.VisualStudioCode, "Visual Studio Code") })
        {
            var message = view.CopyClientConfiguration(format, new RecordingClipboard());
            Assert.EndsWith(
                $" Add it to {file}. If that file already lists other servers, add only the podwin entry to them.",
                message, StringComparison.Ordinal);
            Assert.Equal($"Preview of the {client} configuration. It belongs in {file}.", view.McpPreviewCaption);
        }
        Assert.Contains($"It belongs in {file}.", view.CopyForGitHubCopilotHelp, StringComparison.Ordinal);
        Assert.Contains($"It belongs in {file}.", view.CopyForVisualStudioCodeHelp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAnInjectedFunctionTheMessageNamesTheFileThatThisProcessEnvironmentSelects()
    {
        var before = Environment.GetEnvironmentVariable("COPILOT_HOME");
        Environment.SetEnvironmentVariable("COPILOT_HOME", @"D:\From The Process\");
        try
        {
            await using var h = new SandboxUiHarness();
            var settings = new SettingsViewModel(h.Store, English);
            using var view = new AgentSandboxesViewModel(h.Manager, h.Consent, new LaunchController(h.Session), h.Dialogs,
                h.Dispatcher, settings, English, PodWinChannelCapabilities.Direct);
            await EnableAsync(view);

            var message = view.CopyClientConfiguration(McpClientFormat.GitHubCopilot, new RecordingClipboard());

            Assert.Contains(@" Add it to D:\From The Process\mcp-config.json.", message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COPILOT_HOME", before);
        }
    }

    [Fact]
    public async Task TheCopyButtonsAreOffWhileMcpIsOffAndSayWhyAndOnAfterwards()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out _);
        await ActivateAsync(view);

        Assert.True(view.IsClientCopyVisible);
        Assert.False(view.CanCopyClientConfiguration);
        const string off = "Turn on MCP to copy a configuration. A copied configuration works only while MCP is on.";
        Assert.Equal(off, view.ClientCopyNote);
        Assert.EndsWith(off, view.CopyJsonHelp, StringComparison.Ordinal);
        Assert.EndsWith(off, view.CopyRawHelp, StringComparison.Ordinal);
        Assert.EndsWith(off, view.CopyForHelp, StringComparison.Ordinal);
        Assert.EndsWith(off, view.CopyForClaudeDesktopHelp, StringComparison.Ordinal);

        await EnableAsync(view);

        Assert.True(view.CanCopyClientConfiguration);
        Assert.Equal("Valid until you turn off MCP or close PodWin.", view.ClientCopyNote);
        Assert.Equal("Copies the server entry as JSON: the command and its arguments. Valid until you turn off MCP or close PodWin.",
            view.CopyJsonHelp);
        Assert.Equal(
            @"Copies the complete Claude Desktop configuration. It belongs in %APPDATA%\Claude\claude_desktop_config.json. Valid until you turn off MCP or close PodWin.",
            view.CopyForClaudeDesktopHelp);
        Assert.Equal("Copy for GitHub Copilot", view.CopyForGitHubCopilotName);
        Assert.Equal("GitHub Copilot", AgentSandboxesViewModel.GitHubCopilotName);
        Assert.Equal("Visual Studio Code", AgentSandboxesViewModel.VisualStudioCodeName);
        Assert.Equal("Claude Desktop", AgentSandboxesViewModel.ClaudeDesktopName);
    }

    [Fact]
    public async Task TheCopyButtonsSayWhenMcpIsUnavailableAndHideWhereTheRuntimeIsNotThere()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session) { Failed = true };
        using var view = Build(h, controller, out _);
        await ActivateAsync(view);

        Assert.False(view.CanCopyClientConfiguration);
        Assert.Equal("MCP is unavailable, so there is no configuration to copy.", view.ClientCopyNote);

        view.RuntimeAvailability = RuntimeAvailability.UnavailableOnThisPc;
        Assert.False(view.IsClientCopyVisible);
        view.RuntimeAvailability = RuntimeAvailability.Available;
        Assert.True(view.IsClientCopyVisible);
    }

    [Fact]
    public async Task ThePageSaysWhatAnyProgramWithTheConfigurationCanDo()
    {
        await using var h = new SandboxUiHarness();
        using var view = Build(h, new LaunchController(h.Session), out _);

        Assert.Equal(
            "Any program that has this configuration can ask for sandboxes while MCP is on. " +
            "Creating a sandbox, running a command in it and destroying it still need your approval. Listing sandboxes doesn't.",
            view.ClientAccessNote);
    }

    [Fact]
    public async Task TheNoticeAppearsOnceWhenPodWinStartsWithMcpOffAfterItWasOn()
    {
        await using var h = new SandboxUiHarness();
        h.Store.Settings = new(Appearance.Dark, null, new(true, new NetworkPolicy([]), new SandboxLimits(), 2, 2048));
        using var view = Build(h, new LaunchController(h.Session), out var settings);
        await settings.LoadAsync(CancellationToken.None);

        view.Activate();
        await view.RefreshAsync(CancellationToken.None);

        Assert.True(view.IsEarlierConfigurationsVisible);
        Assert.Equal("Earlier configurations no longer work", view.EarlierConfigurationsTitle);
        Assert.Equal(
            "MCP was on in an earlier launch of PodWin and is off now. Each time MCP starts, PodWin issues a new connection, so a configuration you copied before doesn't work. Turn on MCP, then copy a new one.",
            view.EarlierConfigurationsMessage);
        Assert.Equal(
            "Earlier configurations no longer work. MCP was on in an earlier launch of PodWin and is off now. Each time MCP starts, PodWin issues a new connection, so a configuration you copied before doesn't work. Turn on MCP, then copy a new one.",
            view.EarlierConfigurationsName);

        view.Deactivate();
        view.Activate();
        await view.RefreshAsync(CancellationToken.None);

        Assert.False(view.IsEarlierConfigurationsVisible);
    }

    [Fact]
    public async Task NoNoticeAppearsAtStartWhenPodWinStartsWithMcpOffAndItWasOff()
    {
        await using var h = new SandboxUiHarness();
        using var view = Build(h, new LaunchController(h.Session), out var settings);
        await settings.LoadAsync(CancellationToken.None);

        view.Activate();
        await view.RefreshAsync(CancellationToken.None);

        Assert.False(view.IsEarlierConfigurationsVisible);
    }

    // Turning MCP off saves that MCP is off, so the next start can't tell that a configuration was copied. Nothing new is
    // saved for that. Turning MCP on says it instead, as long as nothing was copied in this launch.
    [Fact]
    public async Task TurningMcpOnSaysThatAConfigurationFromAnEarlierLaunchNoLongerWorksUntilOneIsCopied()
    {
        await using var h = new SandboxUiHarness();
        h.Store.Settings = new(Appearance.Dark, null, new(false, new NetworkPolicy([]), new SandboxLimits(), 2, 2048));
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out var settings);
        await settings.LoadAsync(CancellationToken.None);
        view.Activate();
        await view.RefreshAsync(CancellationToken.None);
        Assert.False(view.IsEarlierConfigurationsVisible);
        const string message =
            "If you copied a configuration in an earlier launch, it no longer works. Copy a new one and replace the old one in your client.";

        await view.SetMcpEnabledAsync(true, CancellationToken.None);
        await view.RefreshAsync(CancellationToken.None);

        Assert.True(view.IsEarlierConfigurationsVisible);
        Assert.Equal(message, view.EarlierConfigurationsMessage);
        Assert.Equal("Earlier configurations no longer work. " + message, view.EarlierConfigurationsName);

        // A copy that fails copied nothing, so the notice stays.
        view.CopyClientConfiguration(McpClientFormat.Json, new RecordingClipboard { Succeeds = false });
        Assert.True(view.IsEarlierConfigurationsVisible);

        // Turning MCP off and on again, still with nothing copied, says the same.
        await view.SetMcpEnabledAsync(false, CancellationToken.None);
        Assert.False(view.IsEarlierConfigurationsVisible);
        await view.SetMcpEnabledAsync(true, CancellationToken.None);
        await view.RefreshAsync(CancellationToken.None);
        Assert.True(view.IsEarlierConfigurationsVisible);
        Assert.Equal(message, view.EarlierConfigurationsMessage);
    }

    [Fact]
    public async Task TurningMcpOnAgainAfterACopySaysThatEarlierConfigurationsOfThisLaunchNoLongerWorkEither()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out var settings);
        await settings.LoadAsync(CancellationToken.None);
        view.Activate();
        await EnableAsync(view);
        var firstPipe = controller.PipeName;
        view.CopyClientConfiguration(McpClientFormat.Json, new RecordingClipboard());
        Assert.False(view.IsEarlierConfigurationsVisible);
        await view.SetMcpEnabledAsync(false, CancellationToken.None);
        Assert.False(view.IsEarlierConfigurationsVisible);

        await EnableAsync(view);

        Assert.NotEqual(firstPipe, controller.PipeName);
        Assert.True(view.IsEarlierConfigurationsVisible);
        Assert.Equal(
            "MCP is on again with a new connection. A configuration you copied before doesn't work. Copy a new one and replace the old one in your client.",
            view.EarlierConfigurationsMessage);
        Assert.Equal(
            "Earlier configurations no longer work. MCP is on again with a new connection. A configuration you copied before doesn't work. Copy a new one and replace the old one in your client.",
            view.EarlierConfigurationsName);

        view.CopyClientConfiguration(McpClientFormat.Json, new RecordingClipboard());
        Assert.False(view.IsEarlierConfigurationsVisible);

        await view.SetMcpEnabledAsync(false, CancellationToken.None);
        await EnableAsync(view);
        Assert.True(view.IsEarlierConfigurationsVisible);
        await view.SetMcpEnabledAsync(false, CancellationToken.None);
        Assert.False(view.IsEarlierConfigurationsVisible);
    }

    // One event, one voice: the notice says that earlier configurations no longer work, once, and its bar speaks when it opens.
    // The result line says only that the preference was saved, so a screen reader doesn't read the sentence twice.
    [Fact]
    public async Task TheNoticeSaysThatEarlierConfigurationsNoLongerWorkAndTheResultLineDoesNotRepeatIt()
    {
        await using var h = new SandboxUiHarness();
        using var view = Build(h, new LaunchController(h.Session), out var settings);
        await settings.LoadAsync(CancellationToken.None);
        view.Activate();
        const string saved = "Preference saved. Only this launch's UI action controls the listener.";

        await view.SetMcpEnabledAsync(true, CancellationToken.None);

        Assert.Equal(saved, view.LastAction);
        Assert.True(view.IsEarlierConfigurationsVisible);
        Assert.Equal(
            "If you copied a configuration in an earlier launch, it no longer works. Copy a new one and replace the old one in your client.",
            view.EarlierConfigurationsMessage);
        Assert.DoesNotContain(view.EarlierConfigurationsMessage, view.LastAction, StringComparison.Ordinal);

        // Turning MCP off says nothing about it. After a copy, turning MCP on again opens the notice with the sentence for this
        // launch, and the result line still says only that the preference was saved.
        view.CopyClientConfiguration(McpClientFormat.Json, new RecordingClipboard());
        await view.SetMcpEnabledAsync(false, CancellationToken.None);
        Assert.Equal(saved, view.LastAction);
        await view.SetMcpEnabledAsync(true, CancellationToken.None);
        Assert.Equal(saved, view.LastAction);
        Assert.True(view.IsEarlierConfigurationsVisible);
        Assert.Equal(
            "MCP is on again with a new connection. A configuration you copied before doesn't work. Copy a new one and replace the old one in your client.",
            view.EarlierConfigurationsMessage);
        Assert.DoesNotContain(view.EarlierConfigurationsMessage, view.LastAction, StringComparison.Ordinal);
    }

    // A notice that is already open when MCP turns on says something else: the one from the start of the launch gives way to
    // the one for a configuration from an earlier launch. A bar says nothing for a message that changes while it is open, so the
    // page says it through the shared voice, and the view model tells it. A notice that opens, closes or stays the same is no
    // such change: its bar says it when it opens.
    [Fact]
    public async Task ANoticeThatIsOpenWhenMcpTurnsOnSaysItsNewMessageOnceAndOneThatOpensDoesNot()
    {
        await using var h = new SandboxUiHarness();
        h.Store.Settings = new(Appearance.Dark, null, new(true, new NetworkPolicy([]), new SandboxLimits(), 2, 2048));
        using var view = Build(h, new LaunchController(h.Session), out var settings);
        await settings.LoadAsync(CancellationToken.None);
        var said = new List<string>();
        view.OpenEarlierConfigurationsChanged += (_, _) => said.Add(view.EarlierConfigurationsMessage);
        view.Activate();
        await view.RefreshAsync(CancellationToken.None);
        Assert.True(view.IsEarlierConfigurationsVisible);
        var atStart = view.EarlierConfigurationsMessage;
        Assert.Empty(said);

        await view.SetMcpEnabledAsync(true, CancellationToken.None);
        await view.RefreshAsync(CancellationToken.None);

        Assert.True(view.IsEarlierConfigurationsVisible);
        Assert.NotEqual(atStart, view.EarlierConfigurationsMessage);
        Assert.Equal([view.EarlierConfigurationsMessage], said);

        // Turning MCP off closes it, and turning it on opens it again: its bar says it, and the event does not.
        await view.SetMcpEnabledAsync(false, CancellationToken.None);
        Assert.False(view.IsEarlierConfigurationsVisible);
        await view.SetMcpEnabledAsync(true, CancellationToken.None);
        await view.RefreshAsync(CancellationToken.None);
        Assert.True(view.IsEarlierConfigurationsVisible);
        Assert.Single(said);
    }

    // Both bars say that they opened under the same id, and a screen reader keeps only the newest of them. The result of the
    // request that turns MCP on therefore opens first, and the notice after it, so that the result does not replace the
    // notice before it is read. That holds for a notice that opens and for one that is open and says something new.
    [Theory]
    [InlineData(false, "notice opens")]
    [InlineData(true, "notice says its new message")]
    public async Task TheNoticeOpensOrSaysItsNewMessageAfterTheResultOfTheRequestThatTurnsMcpOn(bool openAtStart, string notice)
    {
        await using var h = new SandboxUiHarness();
        h.Store.Settings = new(Appearance.Dark, null, new(openAtStart, new NetworkPolicy([]), new SandboxLimits(), 2, 2048));
        using var view = Build(h, new LaunchController(h.Session), out var settings);
        await settings.LoadAsync(CancellationToken.None);
        view.Activate();
        await view.RefreshAsync(CancellationToken.None);
        Assert.Equal(openAtStart, view.IsEarlierConfigurationsVisible);
        var order = new List<string>();
        view.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(AgentSandboxesViewModel.HasLastAction) && view.HasLastAction)
                order.Add("result opens");
            if (args.PropertyName == nameof(AgentSandboxesViewModel.IsEarlierConfigurationsVisible) &&
                view.IsEarlierConfigurationsVisible)
                order.Add("notice opens");
        };
        view.OpenEarlierConfigurationsChanged += (_, _) => order.Add("notice says its new message");

        await view.SetMcpEnabledAsync(true, CancellationToken.None);

        Assert.Equal(["result opens", notice], order);
        Assert.True(view.IsEarlierConfigurationsVisible);
    }

    // The name is a bound property. It is raised together with the message, or a screen reader would read the name that
    // belonged to the last cause.
    [Fact]
    public async Task TheNoticeNameIsRaisedWhenTheNoticeStartsToSaySomethingNew()
    {
        await using var h = new SandboxUiHarness();
        using var view = Build(h, new LaunchController(h.Session), out var settings);
        await settings.LoadAsync(CancellationToken.None);
        view.Activate();
        var raised = new List<string?>();
        view.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        await view.SetMcpEnabledAsync(true, CancellationToken.None);

        Assert.Contains(nameof(AgentSandboxesViewModel.EarlierConfigurationsMessage), raised);
        Assert.Contains(nameof(AgentSandboxesViewModel.EarlierConfigurationsName), raised);
    }

    [Fact]
    public async Task ADeclinedEnableSaysNothingAboutEarlierConfigurations()
    {
        await using var h = new SandboxUiHarness();
        h.Dialogs.Accept = false;
        using var view = Build(h, new LaunchController(h.Session), out var settings);
        await settings.LoadAsync(CancellationToken.None);
        view.Activate();

        await view.SetMcpEnabledAsync(true, CancellationToken.None);

        Assert.Equal("Listener enablement was not authorized.", view.LastAction);
        Assert.False(view.IsEarlierConfigurationsVisible);
    }

    [Fact]
    public async Task ADismissedNoticeStaysDismissedAndOnlyTheFactThatMcpWasOnIsSaved()
    {
        await using var h = new SandboxUiHarness();
        var controller = new LaunchController(h.Session);
        using var view = Build(h, controller, out var settings);
        await settings.LoadAsync(CancellationToken.None);
        view.Activate();
        await EnableAsync(view);
        await view.SetMcpEnabledAsync(false, CancellationToken.None);
        await EnableAsync(view);
        Assert.True(view.IsEarlierConfigurationsVisible);

        view.IsEarlierConfigurationsVisible = false;
        await view.RefreshAsync(CancellationToken.None);

        Assert.False(view.IsEarlierConfigurationsVisible);
        var saved = h.Store.Settings.ToString();
        Assert.True(h.Store.Settings.AgentSandboxes!.Enabled);
        Assert.DoesNotContain(controller.PipeName, saved, StringComparison.Ordinal);
        Assert.DoesNotContain("PodWin.AgentMcp", saved, StringComparison.Ordinal);
        Assert.DoesNotContain(appExecutable, saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EachActionCarriesItsTagInEveryPlaceItAppears()
    {
        await using var h = new SandboxUiHarness();
        using var view = Build(h, new LaunchController(h.Session), out _);
        var instance = new SandboxInstance(Guid.NewGuid(), "cached-only", SandboxState.Running,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(30), null);
        var running = new AgentSandboxItemViewModel(instance, null, null, view);
        var stopping = new AgentSandboxItemViewModel(
            instance with { State = SandboxState.Stopping }, null, null, view);

        Assert.Equal(tagKill, running.KillTag);
        Assert.Equal(tagKill + " PodWin doesn't ask you to confirm.", running.KillHelp);
        Assert.Equal(tagKill + " A stop was already requested for this sandbox, so Kill Switch is off.", stopping.KillHelp);
        Assert.Equal("Kill Switch: " + tagKill, view.ScopeCaption);
        Assert.Equal("Kill Switch: " + tagKill + " PodWin doesn't ask you to confirm.", view.ScopeKillLine);
        Assert.StartsWith("Destroy: " + tagDestroy + " ", view.ScopeDestroyLine, StringComparison.Ordinal);
        Assert.StartsWith("Remove retained data: " + tagRemove + " ", view.ScopeRemoveLine, StringComparison.Ordinal);

        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        string Consequence(SandboxOperation operation) => AgentMcpText.Operation(
            English, operation, config, id, "c1", [], RuntimeChannel.Store).Consequence;
        Assert.Equal(tagDestroy, Consequence(SandboxOperation.Destroy));
        Assert.Equal(tagKill, Consequence(SandboxOperation.Kill));
        Assert.Equal("", Consequence(SandboxOperation.Create));
        Assert.Equal("", Consequence(SandboxOperation.Execute));
        Assert.Equal("", AgentMcpText.Enable(English).Consequence);
    }

    [Fact]
    public void TheRetainedDataTagIsInTheCardTheHelpTextAndTheDialog()
    {
        var entry = new RetainedSandboxStorageEntry(
            Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"), RetainedSandboxStorageState.Removable,
            RetainedSandboxStorageIssue.None, [], null);
        var consent = RetainedSandboxStorageText.Consent(English, PodWinChannelCapabilities.Direct, entry);

        Assert.Equal(tagRemove, consent.Consequence);
        Assert.Equal(tagRemove, English.GetString("RetainedSandboxRemoveTag"));
        Assert.Equal(tagRemove + " PodWin asks you to confirm first. Agents can't request this.",
            string.Format(System.Globalization.CultureInfo.CurrentCulture, English.GetString("RetainedSandboxRemoveHelp"), tagRemove));
    }

    [Fact]
    public void TheGuideAndTheIntegrationPageSayWhatNeedsApprovalAndWhatAListShows()
    {
        static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var guide = OneLine(SourceTree.Read(@"docs\user-guide.rst"));
        var integration = OneLine(SourceTree.Read(@"docs\mcp-integration.rst"));
        // The fields of one listed sandbox as the tool's schema names them, and the words that both texts use for each.
        var words = new Dictionary<string, string>
        {
            ["sandbox_id"] = "ID", ["container_id"] = "container ID", ["state"] = "state", ["created_at"] = "created",
            ["expires_at"] = "expires", ["tokens_used"] = "token count"
        };
        var schema = SandboxToolSchemas.CreateTools().Single(tool => tool.Name == "list_sandboxes").OutputSchema!.Value;
        var fields = schema.GetProperty("properties").GetProperty("sandboxes").GetProperty("items")
            .GetProperty("properties").EnumerateObject().Select(property => property.Name);
        Assert.Equal(words.Keys.Order(StringComparer.Ordinal), fields.Order(StringComparer.Ordinal));

        foreach (var text in new[] { guide, integration })
        {
            Assert.Contains("Creating a sandbox, running a command in it and destroying it still need your approval",
                text, StringComparison.Ordinal);
            Assert.DoesNotContain("Every request still needs your approval", text, StringComparison.Ordinal);
            // The sentence about a list names every field, and ends by saying that nothing else is shown.
            var start = text.IndexOf("Listing sandboxes doesn't", StringComparison.Ordinal);
            var end = text.IndexOf("and nothing else", start < 0 ? 0 : start, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, "The text doesn't say what a list shows.");
            Assert.All(words.Values, word => Assert.Contains(word, text[start..end], StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryLanguageSaysInThreeSentencesWhoCanAskWhatNeedsApprovalAndThatListingDoesNot(string locale)
    {
        // The note that promised approval for every request had two sentences.
        Assert.Equal(3, Regex.Count(Read(locale)["McpCopyAccessNote"], @"[.。]"));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryLanguageEndsTheNoticeTitleWithOnePeriodBeforeItsMessageInTheAccessibleName(string locale)
    {
        var resources = Read(locale);
        var title = resources["McpEarlierConfigurationsTitle"];
        var name = string.Format(System.Globalization.CultureInfo.InvariantCulture, resources["McpEarlierConfigurationsName"],
            title, "MESSAGE");

        // The title is a phrase with no end mark of its own, so the period of the name is the only one. Japanese has its own.
        Assert.DoesNotMatch(@"[.!?…。！？]$", title);
        Assert.Equal(title + (locale == "ja-JP" ? "。" : ". ") + "MESSAGE", name);
    }

    [Fact]
    public void TheIntegrationPageSettlesTheTypeNameAndNamesTheCopilotHomeFile()
    {
        static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var integration = OneLine(SourceTree.Read(@"docs\mcp-integration.rst"));
        var guide = OneLine(SourceTree.Read(@"docs\user-guide.rst"));

        // GitHub's CLI command reference settles it: type accepts "local" or "stdio".
        Assert.Contains("https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-command-reference>`_",
            integration, StringComparison.Ordinal);
        Assert.Contains("settles the type name: ``type`` accepts ``\"local\"`` or ``\"stdio\"``", integration,
            StringComparison.Ordinal);
        Assert.DoesNotContain("while its text calls", integration, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(integration, Regex.Escape(
            @"``%COPILOT_HOME%\mcp-config.json`` when ``COPILOT_HOME`` is set")));
        Assert.Contains("``$COPILOT_HOME/mcp-config.json``", integration, StringComparison.Ordinal);
        Assert.Contains("It never opens, checks or writes it.", integration, StringComparison.Ordinal);
        Assert.Contains("when ``COPILOT_HOME`` is set in PodWin's own environment to a full path", integration,
            StringComparison.Ordinal);
        Assert.Contains("PodWin can't tell which folder it means, so it names ``%COPILOT_HOME%\\mcp-config.json`` instead.",
            integration, StringComparison.Ordinal);
        Assert.Contains("``COPILOT_HOME`` names when that variable is set", guide, StringComparison.Ordinal);
        Assert.Contains("If the variable doesn't hold a full path, PodWin shows ``%COPILOT_HOME%\\mcp-config.json`` instead.",
            guide, StringComparison.Ordinal);
    }

    [Fact]
    public void TheGuideLimitsSayThatAConfigurationWorksForOneLaunchAtMostAndThatPodWinNeverWritesIntoOtherApps()
    {
        var guide = SourceTree.Read(@"docs\user-guide.rst").ReplaceLineEndings("\n");
        var start = guide.IndexOf("\nLimits\n------\n", StringComparison.Ordinal);
        var end = guide.IndexOf("\nSource and related guides\n", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "The guide has no Limits section.");
        var limits = string.Join(' ', guide[start..end].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        Assert.Contains("A copied MCP configuration works for one launch at most: it stops when you turn off MCP or close PodWin.",
            limits, StringComparison.Ordinal);
        Assert.Contains("PodWin never writes into another app's files.", limits, StringComparison.Ordinal);
    }

    // The guide and the integration page are for people who connect a client. How the page speaks to a screen reader is for
    // contributors, in docs\accessibility.rst.
    [Theory]
    [InlineData("user-guide.rst")]
    [InlineData("mcp-integration.rst")]
    public void TheGuideAndTheIntegrationPageLeaveLiveRegionsToTheAccessibilityPage(string file)
    {
        static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        Assert.DoesNotContain("live region", OneLine(SourceTree.Read(Path.Combine("docs", file))),
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sets no live region", OneLine(SourceTree.Read(@"docs\accessibility.rst")), StringComparison.Ordinal);
    }

    // A paragraph that starts right after a list item belongs to that item, or the docs fail to build.
    [Theory]
    [InlineData("user-guide.rst")]
    [InlineData("mcp-integration.rst")]
    [InlineData("accessibility.rst")]
    public void NoParagraphStartsDirectlyAfterAListItem(string file)
    {
        var lines = SourceTree.Read(Path.Combine("docs", file)).ReplaceLineEndings("\n").Split('\n');
        var swallowed = new List<string>();
        var inItem = false;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Length == 0)
            {
                inItem = false;
                continue;
            }
            var isBullet = Regex.IsMatch(line, @"^\s*[*+-] ");
            if (inItem && line[0] != ' ' && !isBullet && !Regex.IsMatch(line, @"^(\d+\. |#\. |\.\. |[-=~^]{3})"))
                swallowed.Add($"{file}:{index + 1} '{line}'");
            if (isBullet)
                inItem = true;
            else if (line[0] != ' ')
                inItem = false;
        }

        Assert.True(swallowed.Count == 0, "A paragraph starts right after a list item: " + string.Join("; ", swallowed));
    }

    [Fact]
    public void TheGuideAndTheIntegrationPageSayEachTagWordForWord()
    {
        static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var guide = OneLine(SourceTree.Read(@"docs\user-guide.rst"));
        var integration = OneLine(SourceTree.Read(@"docs\mcp-integration.rst"));

        foreach (var key in new[] { "AgentSandboxKillTag", "AgentSandboxDestroyTag", "RetainedSandboxRemoveTag" })
        {
            Assert.Contains(English.GetString(key), guide, StringComparison.Ordinal);
            Assert.Contains(English.GetString(key), integration, StringComparison.Ordinal);
        }
        Assert.Contains("until you turn off MCP or close PodWin", guide, StringComparison.Ordinal);
        Assert.Contains("until you turn off MCP or close PodWin", integration, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryLanguageHasTheThreeTagsAndBuildsEveryTagTextFromThem(string locale)
    {
        var resources = Read(locale);
        string[] tags = ["AgentSandboxKillTag", "AgentSandboxDestroyTag", "RetainedSandboxRemoveTag"];
        Assert.All(tags, key => Assert.False(string.IsNullOrWhiteSpace(resources[key]), key));
        Assert.Equal(3, tags.Select(key => resources[key]).Distinct().Count());
        string F(string key, string tag) => string.Format(System.Globalization.CultureInfo.CurrentCulture, resources[key], tag);

        // The static twin of the bound help text must say what the bound text says.
        Assert.Equal(F("AgentSandboxKillHelp", resources["AgentSandboxKillTag"]),
            resources["AgentSandboxKill.AutomationProperties.HelpText"]);
        Assert.Equal(F("RetainedSandboxRemoveHelp", resources["RetainedSandboxRemoveTag"]),
            resources["RetainedSandboxRemove.AutomationProperties.HelpText"]);
        Assert.StartsWith(resources["AgentSandboxKillTag"], F("AgentSandboxKillRetryHelp", resources["AgentSandboxKillTag"]), StringComparison.Ordinal);
        Assert.Contains(resources["AgentSandboxKillTag"], F("AgentSandboxesScopeCaption", resources["AgentSandboxKillTag"]), StringComparison.Ordinal);
        Assert.Contains(resources["AgentSandboxKillTag"], F("AgentSandboxesScopeKillLine", resources["AgentSandboxKillTag"]), StringComparison.Ordinal);
        Assert.Contains(resources["AgentSandboxDestroyTag"], F("AgentSandboxesScopeDestroyLine", resources["AgentSandboxDestroyTag"]), StringComparison.Ordinal);
        Assert.Contains(resources["RetainedSandboxRemoveTag"], F("AgentSandboxesScopeRemoveLine", resources["RetainedSandboxRemoveTag"]), StringComparison.Ordinal);
        // The tag is a whole sentence of its own, never spelled out again in the words around it.
        foreach (var key in new[] { "AgentSandboxKillHelp", "AgentSandboxKillRetryHelp", "RetainedSandboxRemoveHelp",
                     "AgentSandboxesScopeCaption", "AgentSandboxesScopeKillLine", "AgentSandboxesScopeDestroyLine",
                     "AgentSandboxesScopeRemoveLine" })
            Assert.Contains("{0}", resources[key], StringComparison.Ordinal);
    }

    [Fact]
    public void TheCardsAndTheDialogsShowTheTagAsVisibleTextNextToTheAction()
    {
        var page = LoadPage("AgentSandboxesPage.xaml");
        var kill = Assert.Single(page.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("Command") == "{x:Bind KillCommand}");
        var killTag = Assert.Single(page.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute("Text") == "{x:Bind KillTag}");
        Assert.Equal("{x:Bind presentation:AgentSandboxItemViewModel.KillTagAutomationId(Id)}",
            (string?)killTag.Attribute("AutomationProperties.AutomationId"));
        Assert.Same(kill.Ancestors(ui + "Grid").First(), killTag.Parent);
        Assert.Equal("{x:Bind KillHelp, Mode=OneWay}", (string?)kill.Attribute("AutomationProperties.HelpText"));

        var remove = Assert.Single(page.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("Command") == "{x:Bind RemoveCommand}");
        var removeTag = Assert.Single(page.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute("Text") == "{x:Bind RemoveTag}");
        Assert.Equal("{x:Bind CanRemove, Mode=OneWay}", (string?)removeTag.Attribute("Visibility"));
        Assert.Equal("{x:Bind RemoveHelp}", (string?)remove.Attribute("AutomationProperties.HelpText"));
        Assert.Equal("{x:Bind RemoveHelp}", (string?)remove.Attribute("ToolTipService.ToolTip"));
        Assert.NotNull(removeTag.Attribute("AutomationProperties.AutomationId"));

        var layout = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ConsentLayoutView.xaml"));
        var consequence = Assert.Single(layout.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute(xaml + "Name") == "ConsequenceText");
        Assert.Equal("ConsentConsequence", (string?)consequence.Attribute("AutomationProperties.AutomationId"));
    }

    // Which dialogs show the tag line and what the primary button says are decided by ConsentConsequence, which has no WinUI
    // type. FakeConsentDialog hands it the button the way the dialog does. The VM scenarios -AgentOperationConsent and
    // -RetainedStorage check that UI Automation shows the description on the real button.
    [Fact]
    public void OnlyAnActionWithATagShowsTheTagLineAndCarriesItOnTheDialogAndThePrimaryButton()
    {
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        ConsentContent Operation(SandboxOperation operation) => AgentMcpText.Operation(
            English, operation, config, id, "c1", [], RuntimeChannel.Store);
        var retained = RetainedSandboxStorageText.Consent(English, PodWinChannelCapabilities.Direct,
            new RetainedSandboxStorageEntry(
                id, RetainedSandboxStorageState.Removable, RetainedSandboxStorageIssue.None, [], null));

        // Requests without a tag show no empty line, and the dialog neither looks for a button nor writes a description.
        foreach (var content in new[]
            { Operation(SandboxOperation.Create), Operation(SandboxOperation.Execute), AgentMcpText.Enable(English) })
        {
            Assert.False(ConsentConsequence.ShowsLine(content));
            Assert.Equal("", ConsentConsequence.DialogDescription(content));
            var dialog = new FakeConsentDialog { Primary = new FakeDialogButton() };
            Assert.False(dialog.Describe(content));
            Assert.Empty(dialog.Asked);
            Assert.Equal(0, dialog.Writes);
        }

        // An action with a tag shows it, and the dialog and the primary button carry it. Cancel is never asked for.
        foreach (var (content, tag) in new[]
            { (Operation(SandboxOperation.Destroy), tagDestroy), (Operation(SandboxOperation.Kill), tagKill), (retained, tagRemove) })
        {
            Assert.True(ConsentConsequence.ShowsLine(content));
            Assert.Equal(tag, ConsentConsequence.DialogDescription(content));
            var dialog = new FakeConsentDialog { Primary = new FakeDialogButton() };
            Assert.True(dialog.Describe(content));
            Assert.Equal(["PrimaryButton"], dialog.Asked);
            Assert.Equal(tag, dialog.Primary.HelpText);
        }
    }

    // WinUI names the template part of the primary button of a content dialog "PrimaryButton". The harness finds it by that name.
    [Fact]
    public void ThePrimaryButtonIsAskedForByTheExactNameThatWinUiGivesItsTemplatePart() =>
        Assert.Equal("PrimaryButton", ConsentConsequence.PrimaryButton);

    // The Destroy consent of -AgentOperationConsent showed its tag but had no description on its primary button, so the
    // description cannot depend on the button being there at one moment.
    [Fact]
    public void AButtonThatTheTemplateCreatesLaterOrAgainOrThatLosesItsDescriptionIsDescribedAgain()
    {
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);
        var destroy = AgentMcpText.Operation(
            English, SandboxOperation.Destroy, config, Guid.NewGuid(), "c1", [], RuntimeChannel.Store);
        var dialog = new FakeConsentDialog();

        Assert.False(dialog.Describe(destroy));

        var first = dialog.Primary = new FakeDialogButton();
        Assert.True(dialog.Describe(destroy));
        Assert.Equal(tagDestroy, first.HelpText);

        Assert.False(dialog.Describe(destroy));
        Assert.Equal(1, dialog.Writes);

        var second = dialog.Primary = new FakeDialogButton();
        Assert.True(dialog.Describe(destroy));
        Assert.Equal(tagDestroy, second.HelpText);

        second.HelpText = "";
        Assert.True(dialog.Describe(destroy));
        Assert.Equal(tagDestroy, second.HelpText);
        Assert.Equal(3, dialog.Writes);
    }

    // The dialog code describes the button when the dialog opens and after every layout pass until it closes. That UI
    // Automation then shows the description is checked in the VM.
    [Fact]
    public void TheDialogDescribesItsPrimaryButtonWhenItOpensAndAfterEveryLayoutPassUntilItCloses()
    {
        Assert.Contains("ConsentConsequence.ShowsLine(content)",
            SourceTree.Read(@"src\PodWin.App\ConsentLayoutView.xaml.cs"), StringComparison.Ordinal);
        var presenter = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs").ReplaceLineEndings("\n");
        var confirm = presenter[presenter.IndexOf("public static async Task<bool> ConfirmAsync(", StringComparison.Ordinal)..];
        Assert.True(
            confirm.IndexOf("ConsentDescription.Attach(dialog, content);", StringComparison.Ordinal) is var attach and > 0 &&
            attach < confirm.IndexOf("prepare?.Invoke(dialog);", StringComparison.Ordinal),
            "ConfirmAsync attaches the description before the caller's preparation and the show.");

        var start = presenter.IndexOf("private sealed class ConsentDescription", StringComparison.Ordinal);
        var description = presenter[start..presenter.IndexOf("private sealed class InitialCloseFocus", start, StringComparison.Ordinal)];
        Assert.Contains("AutomationProperties.SetHelpText(dialog, ConsentConsequence.DialogDescription(content));", description, StringComparison.Ordinal);
        Assert.Contains("ConsentConsequence.DescribePrimaryButton(", description, StringComparison.Ordinal);
        foreach (var handler in new[] { "Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args) => Describe();",
                     "Dialog_LayoutUpdated(object? sender, object args) => Describe();" })
            Assert.Contains(handler, description, StringComparison.Ordinal);
        foreach (var subscription in new[] { "dialog.Opened += Dialog_Opened;", "dialog.LayoutUpdated += Dialog_LayoutUpdated;",
                     "dialog.Closed += Dialog_Closed;", "dialog.Opened -= Dialog_Opened;",
                     "dialog.LayoutUpdated -= Dialog_LayoutUpdated;", "dialog.Closed -= Dialog_Closed;" })
            Assert.Contains(subscription, description, StringComparison.Ordinal);
    }

    private sealed class FakeDialogButton
    {
        public string HelpText { get; set; } = "";
    }

    // Hands ConsentConsequence the primary button that the dialog has right now, the way ConsentDescription does.
    private sealed class FakeConsentDialog
    {
        public FakeDialogButton? Primary { get; set; }
        public List<string> Asked { get; } = [];
        public int Writes { get; private set; }

        public bool Describe(ConsentContent content) => ConsentConsequence.DescribePrimaryButton(
            content,
            name =>
            {
                Asked.Add(name);
                return name == "PrimaryButton" ? Primary : null;
            },
            button => button.HelpText,
            (button, text) =>
            {
                button.HelpText = text;
                Writes++;
            });
    }

    [Fact]
    public void TheConnectionCardOffersTheThreeCopyActionsWithoutALiteralWordAndWithoutATogglePreview()
    {
        var page = LoadPage("AgentSandboxesPage.xaml");
        XElement ById(string id) => Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == id);

        var row = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "ClientCopyActions");
        foreach (var id in new[] { "AgentMcpCopyJson", "AgentMcpCopyRaw", "AgentMcpCopyFor" })
        {
            var element = ById(id);
            Assert.Same(row, element.Parent);
            Assert.Equal("{x:Bind ViewModel.CanCopyClientConfiguration, Mode=OneWay}", (string?)element.Attribute("IsEnabled"));
            Assert.NotNull(element.Attribute("AutomationProperties.HelpText"));
            Assert.Equal((string?)element.Attribute("AutomationProperties.HelpText"),
                (string?)element.Attribute("ToolTipService.ToolTip"));
        }

        Assert.Equal("DropDownButton", ById("AgentMcpCopyFor").Name.LocalName);
        var items = ById("AgentMcpCopyFor").Descendants(ui + "MenuFlyoutItem").ToArray();
        Assert.Equal(
            ["AgentMcpCopyForGitHubCopilot", "AgentMcpCopyForVisualStudioCode", "AgentMcpCopyForClaudeDesktop"],
            items.Select(item => (string?)item.Attribute("AutomationProperties.AutomationId")));
        Assert.All(items, item =>
        {
            Assert.StartsWith("{x:Bind presentation:AgentSandboxesViewModel.", (string?)item.Attribute("Text"), StringComparison.Ordinal);
            Assert.StartsWith("{x:Bind ViewModel.", (string?)item.Attribute("AutomationProperties.Name"), StringComparison.Ordinal);
        });
        Assert.Equal("{x:Bind ViewModel.ClientCopyNote, Mode=OneWay}", (string?)ById("AgentMcpCopyNote").Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.ClientAccessNote}", (string?)ById("AgentMcpAccessNote").Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.McpPreviewCaption, Mode=OneWay}", (string?)ById("AgentMcpPreviewCaption").Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.IsEarlierConfigurationsVisible, Mode=TwoWay}",
            (string?)ById("AgentMcpEarlierConfigurations").Attribute("IsOpen"));
        Assert.Equal("True", (string?)ById("AgentMcpEarlierConfigurations").Attribute("IsClosable"));
        // One event, one voice: the bar of the notice says its sentence when it opens, once (the page prepares it with the
        // shared voice, see LiveRegionContractTests), so it sets no live region, and the result line never repeats it. What a
        // screen reader says when the notice has focus follows the message that changes.
        Assert.Equal("EarlierConfigurationsNotice",
            (string?)ById("AgentMcpEarlierConfigurations").Attribute(xaml + "Name"));
        Assert.Null(ById("AgentMcpEarlierConfigurations").Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("{x:Bind ViewModel.EarlierConfigurationsName, Mode=OneWay}",
            (string?)ById("AgentMcpEarlierConfigurations").Attribute("AutomationProperties.Name"));
        Assert.Equal("Polite", (string?)ById("AgentSandboxesLastAction").Attribute("AutomationProperties.LiveSetting"));

        var code = SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml.cs");
        Assert.Contains("ViewModel.CopyClientConfiguration(format, WindowsClipboardWriter.Instance)", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.CopyClientConfiguration(format, NativeSmokeRuntime.Instance)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.ClientConfiguration,", code, StringComparison.Ordinal);
        Assert.DoesNotContain("() => ViewModel.ClientConfiguration", code, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Read(string locale) => XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
        .Root!.Elements("data")
        .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

    private static XDocument LoadPage(string fileName)
    {
        using var stream = typeof(AgentSandboxesConnectTests).Assembly
            .GetManifestResourceStream($"PodWin.UiSource.{fileName}")
            ?? throw new InvalidOperationException($"Missing embedded source: {fileName}");
        return XDocument.Load(stream);
    }

    private static AgentSandboxesViewModel Build(
        SandboxUiHarness h, IAgentMcpController controller, out SettingsViewModel settings,
        Func<string, string?>? environment = null)
    {
        settings = new(h.Store, English);
        return new(h.Manager, h.Consent, controller, h.Dialogs, h.Dispatcher, settings, English,
            PodWinChannelCapabilities.Direct)
        {
            // No test reads the environment of the PC that runs it.
            EnvironmentVariable = environment ?? (static _ => null)
        };
    }

    private static async Task ActivateAsync(AgentSandboxesViewModel view)
    {
        view.Activate();
        await view.RefreshAsync(CancellationToken.None);
    }

    private static async Task EnableAsync(AgentSandboxesViewModel view)
    {
        await ActivateAsync(view);
        await view.SetMcpEnabledAsync(true, CancellationToken.None);
        await view.RefreshAsync(CancellationToken.None);
    }

    private sealed class RecordingClipboard : IClipboardTextWriter
    {
        public bool Succeeds { get; init; } = true;
        public string? Text { get; private set; }
        public int Writes { get; private set; }
        public ClipboardWriteOptions? Options { get; private set; }

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            if (!Succeeds)
                return false;
            Text = text;
            Options = options;
            Writes++;
            return true;
        }
    }

    // Each start of MCP issues a new pipe name, as the real listener does.
    private sealed class LaunchController(AgentSandboxSession session) : IAgentMcpController
    {
        private int generation;
        public event EventHandler? Changed;
        public string Command { get; set; } = AgentSandboxesConnectTests.command;
        public string AppExecutable { get; set; } = AgentSandboxesConnectTests.appExecutable;
        public bool Failed { get; init; }
        public int Enables { get; private set; }
        public string PipeName => $"PodWin.AgentMcp.Store.0f1e2d.4242.{generation:D8}";
        public string[] Arguments => ["--pipe", PipeName, "--app-executable", AppExecutable];
        public bool IsEnabled => session.IsEnabled;
        public string Status => IsEnabled ? "Serving" : "Disabled";
        public AgentMcpState State => Failed ? AgentMcpState.Unavailable : IsEnabled ? AgentMcpState.Serving : AgentMcpState.Disabled;
        public string ClientConfiguration => IsEnabled ?
            McpClientConfigurations.Build(McpClientFormat.Json, Command, Arguments) : "";

        public Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Enables++;
            Reissue();
            session.SetEnabled(true);
            Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task DisableAsync(CancellationToken token)
        {
            session.SetEnabled(false);
            Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public void Reissue()
        {
            generation++;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
