using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core.Shells;
using PodWin.McpServer;

namespace PodWin.Core.Tests.Shells;

// The broker is a mode of the packaged MCP program (#338). These tests pin how that mode reaches the package, and that
// no other build and no other MCP code contains it.
public sealed class ShellBrokerModeContractTests
{
    [Fact]
    public void TheNamesInTheCodeAreTheNamesInThePackageManifest()
    {
        XNamespace uap3 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
        XNamespace desktop = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";
        var manifest = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Contracts", "Package.appxmanifest")).Root!;
        var extension = Assert.Single(
            manifest.Descendants(uap3 + "Extension"), element => (string?)element.Attribute("Category") == "windows.appExecutionAlias");

        Assert.Equal(ShellPrograms.BrokerImage, (string?)extension.Attribute("Executable"));
        Assert.Equal(
            [ShellPrograms.BrokerAlias, StoreMcpIdentity.CommandLineAlias],
            extension.Descendants(desktop + "ExecutionAlias").Select(alias => (string?)alias.Attribute("Alias")));
        Assert.Equal(StoreMcpIdentity.ExecutionAlias, ShellPrograms.BrokerAlias);
        Assert.Equal("PodWin.exe", ShellPrograms.AppImage);
    }

    [Fact]
    public void OnlyTheMainFileOfTheMcpProgramMentionsTheShellCode()
    {
        var mentioning = ShellSourceScan.FilesWhere(
            @"src\PodWin.McpServer", text => Regex.IsMatch(text, @"PodWin\.Core\.Shells|\bShell[A-Z]\w+|WindowsShell"));

        Assert.Equal([@"src\PodWin.McpServer\Program.cs"], mentioning);
    }

    [Fact]
    public void TheBrokerEntryIsCompiledOnlyWithTheSidecarFlag()
    {
        var program = SourceTree.Read(@"src\PodWin.McpServer\Program.cs");

        Assert.DoesNotMatch(@"Shells|ShellBroker", SourcePreprocessor.Visible(program, []));
        Assert.Contains(
            "ShellBrokerHost.IsBrokerInvocation(args)",
            SourcePreprocessor.Visible(program, ["PODWIN_SHELL_BROKER"]), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSidecarFlagIsDefinedOnlyForThePackagedSidecar()
    {
        var project = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.McpServer\PodWin.McpServer.csproj")).Root!;
        var define = Assert.Single(
            project.Descendants("DefineConstants"),
            element => element.Value.Contains("PODWIN_SHELL_BROKER", StringComparison.Ordinal));

        Assert.Equal("'$(PublishMcpSidecar)' == 'true'", (string?)define.Parent!.Attribute("Condition"));
    }

    [Fact]
    public void TheMcpAssemblyOfABuildWithoutTheSidecarFlagHasNoBrokerInIt()
    {
        var bytes = File.ReadAllBytes(typeof(McpClientLaunch).Assembly.Location);

        Assert.False(Contains(bytes, "ShellBrokerHost"u8), "The broker entry belongs to the packaged sidecar only.");
        Assert.False(Contains(bytes, "PodWin.Core.Shells"u8));
        Assert.False(Contains(bytes, Encoding.Unicode.GetBytes("--shell-broker")));
    }

    private static bool Contains(byte[] haystack, ReadOnlySpan<byte> needle) => haystack.AsSpan().IndexOf(needle) >= 0;
}
