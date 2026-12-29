using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Writes the last moves of the focus in a form or on a page into the trace of its reveal, so that a failure of the interface
/// test says what took the focus (#436). It only reads: no rule of the app is built on these events (see ScrollReveal).
/// </summary>
internal static class NativeSmokeFocusMoves
{
    internal static void Record(UIElement root, RevealTrace trace) =>
        root.GettingFocus += (_, args) => trace.Move(
            Id(args.OldFocusedElement),
            Id(args.NewFocusedElement),
            FormattableString.Invariant($"{args.FocusState},{args.Direction},{args.InputDevice},{(IsAskedByApp() ? "App" : "Other")}"));

    // The event is raised inside the call that moves the focus. So a method of the app below this class on the stack asked for the
    // move. Without one, WinUI or UI Automation did.
    private static bool IsAskedByApp() =>
        new StackTrace().GetFrames().Any(frame =>
            frame.GetMethod()?.DeclaringType is { Namespace: { } space } type &&
            space.StartsWith("PodWin.App", StringComparison.Ordinal) &&
            type != typeof(NativeSmokeFocusMoves) && type.DeclaringType != typeof(NativeSmokeFocusMoves) &&
            type != typeof(Program) && type.DeclaringType != typeof(Program));

    private static string Id(DependencyObject? element) =>
        element is null ? "none"
            : AutomationProperties.GetAutomationId(element) is { Length: > 0 } id ? id
            : element is FrameworkElement { Name: { Length: > 0 } name } ? name : "-";
}
