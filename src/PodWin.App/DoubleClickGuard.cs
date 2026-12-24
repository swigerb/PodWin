using System.Runtime.InteropServices;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// The hold that a dialog with steps puts on its first button after each change of step, for the double-click time that this
/// PC's Windows has: what the person set, at most one second.
/// </summary>
internal static class DoubleClickGuard
{
    internal static StepGuard Create() =>
        StepGuard.ForDoubleClickTime(TimeProvider.System, GetDoubleClickTime());

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDoubleClickTime();
}
