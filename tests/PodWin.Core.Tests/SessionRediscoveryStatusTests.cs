using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionRediscoveryStatusTests
{
    private static readonly RuntimeSession connected = new(41, "connected");

    [Fact]
    public void FailedRediscoveryStatusSurvivesConnectedInventoryProjection()
    {
        var model = new EnvironmentViewModel(LocalizationTests.English);
        model.ApplyDiscovery(new RuntimeEnvironment("3.0.4", "3.0.4", [connected]));
        model.ApplyInventory(
            connected,
            new Inventory([], [], DateTimeOffset.UnixEpoch),
            ContainerInventoryState.Ready);

        model.ApplyDiscovery(null, failed: true);
        model.ApplyInventory(
            connected,
            new Inventory([], [], DateTimeOffset.UnixEpoch),
            ContainerInventoryState.Ready);

        Assert.Equal(
            LocalizationTests.English.GetString("EnvironmentDiscoveryFailed"),
            model.StatusMessage);
        Assert.True(model.IsStatusVisible);
        Assert.Equal("Connected to connected", model.SessionState);
    }

    [Fact]
    public void SuccessfulRediscoveryClearsAConnectionMissingFromFreshInventory()
    {
        var method = Method(
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"),
            "private bool ReconcileConnectedSessionAfterDiscovery(");
        var missing = method.IndexOf(
            "connectedSession is not { } connected || environment.Sessions.Contains(connected)",
            StringComparison.Ordinal);

        Assert.True(missing >= 0);
        Assert.Contains("ClearConnection();", method[missing..], StringComparison.Ordinal);
        Assert.Contains(
            "strings.GetString(\"OwnedSessionUnavailable\")",
            method[missing..],
            StringComparison.Ordinal);
    }

    [Fact]
    public void DiscoverAsyncAppliesDiscoveredStateBeforeGuardingTheDiscoveryNotice()
    {
        var discover = Method(
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"),
            "private async Task DiscoverAsync()");

        var applyDiscovery = discover.IndexOf(
            "viewModel.EnvironmentPage.ApplyDiscovery(environment);",
            StringComparison.Ordinal);
        var applySessions = discover.IndexOf(
            "sessionFlow.ApplyDiscoveredSessions(environment.Sessions);",
            StringComparison.Ordinal);
        var reconcile = discover.IndexOf(
            "if (!ReconcileConnectedSessionAfterDiscovery(environment))",
            StringComparison.Ordinal);

        Assert.True(applyDiscovery >= 0, "DiscoverAsync does not apply the discovered environment.");
        Assert.True(applySessions > applyDiscovery,
            "DiscoverAsync does not apply discovered sessions after the environment.");
        Assert.True(reconcile > applySessions,
            "DiscoverAsync does not reconcile the connected session after applying sessions.");

        var reconcileOpen = discover.IndexOf('{', reconcile);
        Assert.True(reconcileOpen >= reconcile, "Reconcile guard block is missing.");
        var reconcileClose = MatchingBrace(discover, reconcileOpen);
        Assert.True(reconcileClose > reconcileOpen, "Reconcile guard block is unterminated.");
        var reconcileBlock = discover[reconcileOpen..(reconcileClose + 1)];

        Assert.Equal(1, Count(discover, "SetNotice("));
        Assert.Contains("SetNotice(", reconcileBlock, StringComparison.Ordinal);
        Assert.Contains("discoveryNotice: true", reconcileBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectEntryPointsRejectStalePickerSelectionAfterFailedDiscovery()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var connect = Method(source, "private async Task ConnectSessionAsync()");
        var hasTarget = Property(source, "private bool HasConnectTarget");

        Assert.Contains("if (!HasConnectTarget)", connect, StringComparison.Ordinal);
        Assert.Contains(
            "sessionFlow.SessionDiscoveryState == SessionDiscoveryState.Succeeded",
            hasTarget,
            StringComparison.Ordinal);
        Assert.Contains("SessionPicker.SelectedItem is RuntimeSession", hasTarget, StringComparison.Ordinal);
    }

    private static string Method(string source, string signature)
    {
        source = source.ReplaceLineEndings("\n");
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method not found: {signature}");
        var open = source.IndexOf('{', start);
        Assert.True(open >= 0, $"Method body not found: {signature}");
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[start..(index + 1)];
        }

        throw new InvalidOperationException($"Method body is incomplete: {signature}");
    }

    private static int MatchingBrace(string source, int open)
    {
        Assert.True(open >= 0 && open < source.Length && source[open] == '{',
            "Brace block was not found.");
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return index;
        }

        throw new InvalidOperationException("Brace block is incomplete.");
    }

    private static int Count(string source, string value)
    {
        var count = 0;
        var searchStart = 0;
        while ((searchStart = source.IndexOf(value, searchStart, StringComparison.Ordinal)) >= 0)
        {
            count++;
            searchStart += value.Length;
        }
        return count;
    }

    private static string Property(string source, string signature)
    {
        source = source.ReplaceLineEndings("\n");
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Property not found: {signature}");
        var end = source.IndexOf(';', start);
        Assert.True(end >= 0, $"Property is incomplete: {signature}");
        return source[start..(end + 1)];
    }
}
