namespace PodWin.McpServer;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
#if PODWIN_SHELL_BROKER
        // Windows Terminal starts the broker mode through this program's alias. It is part of the packaged sidecar only.
        if (OperatingSystem.IsWindows() && PodWin.Core.Shells.ShellBrokerHost.IsBrokerInvocation(args))
            return await PodWin.Core.Shells.ShellBrokerHost.RunAsync(args).ConfigureAwait(false);
#endif
        // The alias podwin.exe starts this program for people. Everything that isn't the start of an MCP client is theirs.
        if (args.Length == 0 || args[0] != "--pipe")
            return await RunCommandLineAsync(args).ConfigureAwait(false);
        if (args.Length != 4 || args[2] != "--app-executable")
        {
            await Console.Error.WriteLineAsync("AppUnavailable: configure the endpoint from the explicitly enabled PodWin App.");
            return 2;
        }
        try
        {
            var endpoint = new AppMcpEndpoint(args[1], args[3]);
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException();
            NamedPipeMcpTransport.ValidateEndpoint(endpoint);
            await using var proxy = new AppSandboxProxy(endpoint);
            await SandboxMcpServer.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), proxy.CallAsync,
                CancellationToken.None).ConfigureAwait(false);
            return 0;
        }
        catch (McpChannelMismatchException)
        {
            await Console.Error.WriteLineAsync(
                "MCP channel mismatch: copy fresh client configuration from the enabled PodWin launch.");
            return 1;
        }
        catch (Exception)
        {
            await Console.Error.WriteLineAsync("MCP transport failed.");
            return 1;
        }
    }

    private static Task<int> RunCommandLineAsync(string[] args) => PodWin.CommandLine.PodWinCommandLine.RunAsync(
        args, Console.Out, Console.Error, FindLogFolder);

    private static string? FindLogFolder()
    {
#if !PODWIN_SHELL_BROKER
        // Tests start this program as a real process with a folder of their own. The packaged program has no such setting.
        if (AppContext.GetData("PodWin.CommandLine.LogFolder") is string folder)
            return folder;
#endif
        if (!OperatingSystem.IsWindows())
            return null;
        return PodWin.CommandLine.PodWinCommandLine.FindLogFolder(
            NamedPipeMcpTransport.CurrentChannel(), StoreMcpIdentity.PackageFamilyName);
    }
}
