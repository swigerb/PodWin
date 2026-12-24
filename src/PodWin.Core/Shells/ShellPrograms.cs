namespace PodWin.Core.Shells;

/// <summary>The names of the programs of a shell launch. A contract test keeps them equal to the package manifest.</summary>
public static class ShellPrograms
{
    /// <summary>PodWin's own program, which the broker expects at the other end of the pipe.</summary>
    public const string AppImage = "PodWin.exe";

    /// <summary>
    /// The broker is a mode of the MCP program: MakeAppx accepts only one <c>windows.appExecutionAlias</c> extension per
    /// application, so the package has no separate broker program.
    /// </summary>
    public const string BrokerImage = "PodWin.McpServer.exe";

    public const string BrokerAlias = "podwin-mcp.exe";

    /// <summary>The first argument that selects the broker mode of the MCP program.</summary>
    public const string BrokerModeArgument = "--shell-broker";
}
