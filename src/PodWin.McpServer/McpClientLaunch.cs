using PodWin.Core;

namespace PodWin.McpServer;

public static class McpClientLaunch
{
    public static string CommandFor(RuntimeChannel channel) => channel switch
    {
        RuntimeChannel.Direct => "PodWin.McpServer.exe",
        RuntimeChannel.Store => StoreMcpIdentity.ExecutionAliasPath(),
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };
}

internal static class StoreMcpIdentity
{
    internal const string PackageName = "MightyB.PodWin";
    internal const string Publisher = "CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166";
    internal const string PublisherId = "d0y5j9g26c5nc";
    internal const string PackageFamilyName = PackageName + "_" + PublisherId;
    internal const string ExecutionAlias = "podwin-mcp.exe";
    /// <summary>The name of the same program for people in a terminal. MCP clients never get it.</summary>
    internal const string CommandLineAlias = "podwin.exe";

    internal static string ExecutionAliasPath()
    {
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData) || !Path.IsPathFullyQualified(localAppData))
            throw new InvalidOperationException("Local AppData path is unavailable.");
        return Path.Combine(localAppData, "Microsoft", "WindowsApps", PackageFamilyName, ExecutionAlias);
    }
}
