using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

// Times the NativeSmoke build from the inside, for tools\Measure-Performance.ps1 (#399). UI Automation would add its own time
// to every value. The script names the file for the result in PODWIN_SMOKE_MEASUREMENT; without it nothing here runs. A run
// that can't finish writes the reason and no times, so it can't pass for a fast one.
internal static class NativeSmokeMeasurement
{
    internal const string PathVariable = "PODWIN_SMOKE_MEASUREMENT";
    private const string session = "UI smoke";
    private static readonly TimeSpan limit = TimeSpan.FromSeconds(60);

    internal sealed record Window(
        Func<bool> IsReady,
        Func<IReadOnlyList<RuntimeSession>> Sessions,
        Func<RuntimeSession, Task> ConnectAsync,
        Func<Inventory?> CurrentInventory,
        Action<NavigationDestination> Open,
        Func<object?> Page,
        Func<Task> RefreshAsync,
        Func<XamlRoot?> Root);

    internal static async void Start(Window window)
    {
        if (Environment.GetEnvironmentVariable(PathVariable) is not { } path || !Path.IsPathFullyQualified(path))
            return;
        Dictionary<string, object> result;
        try
        {
            using var timeout = new CancellationTokenSource(limit);
            result = await MeasureAsync(window, timeout.Token);
        }
        catch (Exception exception)
        {
            result = new() { ["error"] = exception.Message };
        }
        // The script can open the file only after this one is closed, so it never reads a part.
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(file, result);
    }

    private static async Task<Dictionary<string, object>> MeasureAsync(Window window, CancellationToken token)
    {
        // Usable: the first frame after the settings are read and the first discovery has ended.
        var usable = await FrameWhenAsync(window.IsReady, "the first usable window", token);
        using var process = Process.GetCurrentProcess();
        var start = DateTime.Now - process.StartTime - Stopwatch.GetElapsedTime(usable);

        await ConnectAsync(window, token);

        // The first visit to Images, with its rows.
        var clock = Stopwatch.GetTimestamp();
        window.Open(NavigationDestination.Images);
        var shown = await FrameWhenAsync(() => window.Page() is ImagesPage { IsLoaded: true }, "the Images page", token);
        var pageChange = Stopwatch.GetElapsedTime(clock, shown);

        window.Open(NavigationDestination.Containers);
        await FrameWhenAsync(() => window.Page() is ContainersPage { IsLoaded: true }, "the Containers page", token);
        var before = RequireLists(window);
        clock = Stopwatch.GetTimestamp();
        await window.RefreshAsync();
        var refreshed = await FrameWhenAsync(window.IsReady, "the refreshed lists", token);
        var refresh = Stopwatch.GetElapsedTime(clock, refreshed);
        // The shell shows a failed refresh as a notice and doesn't throw.
        if (ReferenceEquals(RequireLists(window), before))
            throw new InvalidOperationException("The refresh did not replace the lists.");

        return new()
        {
            ["startMilliseconds"] = start.TotalMilliseconds,
            ["pageChangeMilliseconds"] = pageChange.TotalMilliseconds,
            ["refreshMilliseconds"] = refresh.TotalMilliseconds
        };
    }

    // Shorter or outdated lists would make every time look faster than it is.
    private static Inventory RequireLists(Window window) =>
        window.CurrentInventory() is { } lists && lists.Containers.Count == NativeSmokeRuntime.LargeInventoryRows &&
        lists.Images.Count == NativeSmokeRuntime.LargeInventoryRows
            ? lists
            : throw new InvalidOperationException("PodWin does not show the current large lists.");

    // Connects the way a person does, through the consent. Its time isn't measured.
    private static async Task ConnectAsync(Window window, CancellationToken token)
    {
        var connecting = window.ConnectAsync(window.Sessions().Single(candidate => candidate.Name == session));
        Button? accept = null;
        await FrameWhenAsync(() => (accept = AcceptButton(window.Root())) is not null, "the connection consent", token);
        new ButtonAutomationPeer(accept).Invoke();
        await connecting.WaitAsync(token);
        RequireLists(window);
        await FrameWhenAsync(() => window.IsReady() && AcceptButton(window.Root()) is null, "the connected window", token);
    }

    private static Button? AcceptButton(XamlRoot? root) => root is null
        ? null
        : VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
            .Select(popup => popup.Child is null ? null : FindAcceptButton(popup.Child))
            .FirstOrDefault(button => button is { IsLoaded: true, IsEnabled: true });

    private static Button? FindAcceptButton(DependencyObject parent)
    {
        if (parent is Button { Name: "PrimaryButton" } button)
            return button;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            if (FindAcceptButton(VisualTreeHelper.GetChild(parent, index)) is { } found)
                return found;
        }
        return null;
    }

    // The time of the first frame that was drawn after the condition held.
    private static async Task<long> FrameWhenAsync(Func<bool> condition, string description, CancellationToken token)
    {
        while (true)
        {
            var holds = condition();
            var frame = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Rendered(object? sender, RenderedEventArgs args) => frame.TrySetResult(Stopwatch.GetTimestamp());
            CompositionTarget.Rendered += Rendered;
            try
            {
                var drawn = await frame.Task.WaitAsync(token);
                if (holds)
                    return drawn;
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"PodWin did not reach {description} in {limit.TotalSeconds:0} seconds.");
            }
            finally
            {
                CompositionTarget.Rendered -= Rendered;
            }
        }
    }
}
