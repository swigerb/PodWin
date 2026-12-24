using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;

namespace PodWin.Core.Shells;

/// <summary>
/// Starts <c>wslc.exe</c> from the WSL folder under Program Files, in the console of the broker: nothing is redirected,
/// no new console is made, and no window is hidden. The location comes from the known-folder API. No environment variable
/// and no path from the pipe decides which program starts.
/// </summary>
public sealed class WslcProcessLauncher(IShellEnvironment environment) : IShellProcessLauncher
{
    public IShellProcess Start(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var programFiles = environment.ProgramFilesFolder;
        if (string.IsNullOrEmpty(programFiles))
            throw new ShellProcessStartException("The Program Files folder is unknown.");
        var info = new ProcessStartInfo(Path.Combine(programFiles, "WSL", "wslc.exe")) { UseShellExecute = false };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        try
        {
            return new ProcessHandle(Process.Start(info) ?? throw new ShellProcessStartException("wslc did not start."));
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            throw new ShellProcessStartException("wslc could not be started.", exception);
        }
    }

    private sealed class ProcessHandle(Process process) : IShellProcess
    {
        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode;
        }

        public void Dispose() => process.Dispose();
    }
}

/// <summary>
/// The broker's window. It writes with <c>WriteConsoleW</c>, so text in any language shows right without changing the
/// console's code page, which <c>wslc</c> shares. It never reads while <c>wslc</c> runs.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsBrokerConsole : IShellBrokerConsole
{
    public bool IsInteractive => !Console.IsInputRedirected;

    public void WriteLine(string text)
    {
        var handle = ShellNative.GetStdHandle(ShellNative.StandardOutputHandle);
        var line = text + "\r\n";
        if (IsConsole(handle) && ShellNative.WriteConsoleW(handle, line, (uint)line.Length, out _, IntPtr.Zero))
            return;
        Console.Out.Write(line);
    }

    public async Task WaitForEnterAsync(CancellationToken cancellationToken) =>
        await Console.In.ReadLineAsync(cancellationToken).ConfigureAwait(false);

    public IDisposable GuardChildConsole() => new ChildConsoleGuard();

    private static bool IsConsole(IntPtr handle) =>
        handle != IntPtr.Zero && handle != -1 && ShellNative.GetConsoleMode(handle, out _);

    /// <summary>
    /// Ctrl+C and Ctrl+Break go to every program of the console, and <c>wslc</c> is one of them. The broker handles them
    /// and does not end, so that they reach the shell.
    /// </summary>
    internal static void IgnoreInterrupt(object? sender, ConsoleCancelEventArgs e) => e.Cancel = true;

    /// <summary>
    /// While <c>wslc</c> runs, a Ctrl+C or Ctrl+Break that Windows sends to every program of the console does not end the
    /// broker. The managed handler is not inherited. <c>SetConsoleCtrlHandler(NULL, TRUE)</c> would be, and it would stop
    /// the signal reaching <c>wslc</c>. The broker does not set <c>TreatControlCAsInput</c>, which would change the input
    /// mode that <c>wslc</c> shares.
    /// </summary>
    private sealed class ChildConsoleGuard : IDisposable
    {
        private readonly (IntPtr Handle, uint Mode)[] savedModes;

        public ChildConsoleGuard()
        {
            var saved = new List<(IntPtr Handle, uint Mode)>();
            foreach (var standardHandle in new[] { ShellNative.StandardInputHandle, ShellNative.StandardOutputHandle })
            {
                var handle = ShellNative.GetStdHandle(standardHandle);
                if (IsConsole(handle) && ShellNative.GetConsoleMode(handle, out var mode))
                    saved.Add((handle, mode));
            }
            savedModes = [.. saved];
            Console.CancelKeyPress += IgnoreInterrupt;
        }

        public void Dispose()
        {
            Console.CancelKeyPress -= IgnoreInterrupt;
            // A child that was killed cannot put the console back by itself.
            foreach (var (handle, mode) in savedModes)
                ShellNative.SetConsoleMode(handle, mode);
        }
    }
}
