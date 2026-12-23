using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;

namespace PodWin.Core.Shells;

/// <summary>
/// The entry of the broker mode: <c>PodWin.McpServer.exe --shell-broker &lt;token&gt;</c>. The broker is a mode of the MCP program,
/// because MakeAppx accepts only one app execution alias per application. Started without a valid argument, it prints one
/// plain sentence and ends with a nonzero exit code. It has no other mode.
/// </summary>
public static class ShellBrokerHost
{
    public const string ModeArgument = ShellPrograms.BrokerModeArgument;

    public const string UsageSentence = "Open a shell from PodWin, because only PodWin starts this program.";

    public static bool IsBrokerInvocation(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments.Count > 0 && string.Equals(arguments[0], ModeArgument, StringComparison.Ordinal);
    }

    public static bool TryParse(IReadOnlyList<string> arguments, [NotNullWhen(true)] out ShellLaunchToken? token)
    {
        token = null;
        return IsBrokerInvocation(arguments) && arguments.Count == 2 && ShellLaunchToken.TryParse(arguments[1], out token);
    }

    [SupportedOSPlatform("windows")]
    public static Task<int> RunAsync(IReadOnlyList<string> arguments) =>
        RunAsync(arguments, Console.Error, token =>
        {
            var environment = new WindowsShellEnvironment();
            var session = new ShellBrokerSession(
                new WindowsShellPipeClient(), new WindowsShellPeerInspector(),
                new WslcProcessLauncher(environment), new WindowsBrokerConsole());
            return session.RunAsync(token, CancellationToken.None);
        });

    internal static async Task<int> RunAsync(
        IReadOnlyList<string> arguments, TextWriter error, Func<ShellLaunchToken, Task<int>> run)
    {
        if (!TryParse(arguments, out var token))
        {
            await error.WriteLineAsync(UsageSentence).ConfigureAwait(false);
            return ShellBrokerExitCodes.Usage;
        }
        try
        {
            return await run(token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A broken window shows one sentence, not a stack trace.
            await error.WriteLineAsync(ShellBrokerSession.NotStartedSentence).ConfigureAwait(false);
            return ShellBrokerExitCodes.Unexpected;
        }
    }
}
