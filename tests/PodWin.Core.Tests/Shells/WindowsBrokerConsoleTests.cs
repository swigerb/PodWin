using System.Reflection;
using System.Runtime.Versioning;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// The broker's window shares its console with wslc. Nothing here starts wslc, wsl or Windows Terminal, and nothing sends
// a real Ctrl+C.
[SupportedOSPlatform("windows")]
public sealed class WindowsBrokerConsoleTests
{
    public static TheoryData<ConsoleSpecialKey> Interrupts() => new()
    {
        ConsoleSpecialKey.ControlC,
        ConsoleSpecialKey.ControlBreak
    };

    [Theory]
    [MemberData(nameof(Interrupts))]
    public void CtrlCAndCtrlBreakDoNotEndTheBrokerBecauseTheyAreForTheShell(ConsoleSpecialKey key)
    {
        var arguments = InterruptArguments(key);

        WindowsBrokerConsole.IgnoreInterrupt(sender: null, arguments);

        // Cancel true means that the runtime does not end the process. wslc, in the same console, gets its own copy.
        Assert.True(arguments.Cancel);
    }

    // The runtime makes these arguments itself, so a test makes one through reflection.
    private static ConsoleCancelEventArgs InterruptArguments(ConsoleSpecialKey key) =>
        (ConsoleCancelEventArgs)Activator.CreateInstance(
            typeof(ConsoleCancelEventArgs),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            args: [key],
            culture: null)!;
}
