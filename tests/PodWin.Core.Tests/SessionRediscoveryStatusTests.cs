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
