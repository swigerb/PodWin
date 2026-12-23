using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

public sealed class ShellArgumentTests
{
    [Fact]
    public void WslcGetsTheSessionBeforeTheSubcommandAndTheFullIdBeforeTheShell()
    {
        var arguments = WslcShellArguments.Build("PodWin", ShellTestData.ContainerId, "/bin/sh");

        Assert.Equal(
            ["--session", "PodWin", "container", "exec", "--interactive", "--tty", ShellTestData.ContainerId, "/bin/sh"],
            arguments);
    }

    [Theory]
    [InlineData("my session", "/bin/sh")]
    [InlineData("quote\"d", "/bin/sh")]
    [InlineData("semi;colon", "/bin/sh;rm")]
    [InlineData("100%", "/bin/%PATH%")]
    [InlineData("日本語", "/日本/シェル")]
    [InlineData("trailing\\", "/bin/sh\\")]
    [InlineData("PodWin", "/-c")]
    [InlineData("PodWin", "/bin/sh -c id")]
    public void EveryValueStaysOneArgumentExactlyAsGiven(string session, string shell)
    {
        var arguments = WslcShellArguments.Build(session, ShellTestData.ContainerId, shell);

        Assert.Equal(8, arguments.Count);
        Assert.Equal(session, arguments[1]);
        Assert.Equal(shell, arguments[7]);
    }

    [Theory]
    [InlineData("-session", "/bin/sh")]
    [InlineData("", "/bin/sh")]
    [InlineData("PodWin", "sh")]
    [InlineData("PodWin", "")]
    [InlineData("PodWin", "/bin/sh\n")]
    public void ValuesThatBreakTheSharedRulesAreRefused(string session, string shell) =>
        Assert.Throws<ArgumentException>(() => WslcShellArguments.Build(session, ShellTestData.ContainerId, shell));

    [Theory]
    [InlineData("web1")]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    public void OnlyAFullContainerIdIsAccepted(string id) =>
        Assert.Throws<ArgumentException>(() => WslcShellArguments.Build("PodWin", id, "/bin/sh"));

    [Fact]
    public void WindowsTerminalGetsOnlyFixedWordsTheBrokerPathAndTheToken()
    {
        var token = ShellLaunchToken.Create();

        var arguments = WindowsTerminalArguments.Build(ShellTestData.BrokerAlias, token);

        Assert.Equal(
        [
            "-w", "new", "new-tab", "--title", "PodWin shell", "--suppressApplicationTitle", "--",
            ShellTestData.BrokerAlias, "--shell-broker", token.Value
        ], arguments);
    }

    [Theory]
    [InlineData(@"C:\Users\Test User\AppData\Local\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe")]
    [InlineData(@"C:\Users\Zoë 日本\AppData\Local\Microsoft\WindowsApps\x\podwin-mcp.exe")]
    [InlineData(@"\\server\share\podwin-mcp.exe")]
    public void APathWithSpacesOrUnicodeIsSafe(string path)
    {
        Assert.True(WindowsTerminalArguments.IsSafeBrokerPath(path));
        Assert.Equal(path, WindowsTerminalArguments.Build(path, ShellLaunchToken.Create())[7]);
    }

    [Theory]
    [InlineData(@"C:\Users\a;b\podwin-mcp.exe")]
    [InlineData("C:\\Users\\a\"b\\podwin-mcp.exe")]
    [InlineData(@"C:\Users\%USERNAME%\podwin-mcp.exe")]
    [InlineData(@"C:\Users\a\podwin-mcp.exe;split-pane")]
    [InlineData("C:\\Users\\a\npodwin-mcp.exe")]
    [InlineData(@"podwin-mcp.exe")]
    [InlineData(@"\podwin-mcp.exe")]
    [InlineData("")]
    [InlineData(null)]
    public void APathThatTerminalWouldSplitExpandOrResolveAgainstTheWorkingFolderIsRefused(string? path)
    {
        Assert.False(WindowsTerminalArguments.IsSafeBrokerPath(path));
        Assert.Throws<ArgumentException>(() => WindowsTerminalArguments.Build(path!, ShellLaunchToken.Create()));
    }
}
