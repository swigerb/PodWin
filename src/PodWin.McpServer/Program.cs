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
        if (args.Length != 4 || args[0] != "--pipe" || args[2] != "--app-executable")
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
}
