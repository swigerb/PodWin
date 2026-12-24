using System.Globalization;
using System.Runtime.InteropServices;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class EnvironmentDiagnosticsTextTests
{
    [Fact]
    public void BuildEmitsOnlyAllowlistedDiagnosticFields()
    {
        var secret = "TOKEN=<secret-value>";
        var path = @"C:\" + $@"Users\{Environment.UserName}\private";
        var session = new RuntimeSession(69, $"{Environment.UserName}-{secret}-{path}");
        var environment = new RuntimeEnvironment("3.0.4", "3.0.5", [session]);
        var inventory = new Inventory(
            [new(secret, path, secret, "running", $"{secret} {path}", secret)],
            [new(secret, path, Environment.UserName, secret)],
            DateTimeOffset.UnixEpoch);
        var input = new EnvironmentDiagnosticsInput(
            "1.2.3", RuntimeChannel.Store, new Version(10, 0, 26100, 1),
            Architecture.X64, Architecture.Arm64, environment,
            [PrerequisiteFailure.Configuration], DiscoveryFailed: false,
            ConnectedSession: session, Inventory: inventory, InventoryState: ContainerInventoryState.Ready,
            Capabilities:
            [
                new(EnvironmentCapabilityAction.OwnedImagePull,
                    EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner,
                    EnvironmentCapabilityReason.RunningOwnerRequired)
            ]);

        var text = EnvironmentDiagnosticsText.Build(LocalizationTests.English, input);

        Assert.Contains("- PodWin version: 1.2.3", text);
        Assert.Contains("- Channel: Microsoft Store", text);
        Assert.Contains("- Windows version and build: 10.0.26100.1", text);
        Assert.Contains("- OS architecture: X64", text);
        Assert.Contains("- Process architecture: Arm64", text);
        Assert.Contains("- WSLc client version: 3.0.4", text);
        Assert.Contains("- Session manager version: 3.0.5", text);
        Assert.Contains("- Discovery outcome: Succeeded", text);
        Assert.Contains("- Prerequisite failures: Configuration", text);
        Assert.Contains("- Connected: Yes", text);
        Assert.Contains("- Inventory state: Ready", text);
        Assert.Contains("- Container count: 1", text);
        Assert.Contains("- Image count: 1", text);
        Assert.Contains("- Image pull in the PodWin session: Needs a confirmed running owner " +
            "(Connect to a PodWin session and confirm that it is running first.)", text);
        Assert.DoesNotContain(session.Name, text);
        Assert.DoesNotContain(session.Id.ToString(CultureInfo.InvariantCulture), text);
        Assert.DoesNotContain(path, text);
        Assert.DoesNotContain(Environment.UserName, text);
        Assert.DoesNotContain(secret, text);
    }

    [Fact]
    public void BuildRejectsNonVersionStringsAndDoesNotInventInventoryCounts()
    {
        var unsafeVersion = "TOKEN=<synthetic>;" + @"C:\" + $@"Users\{Environment.UserName}";
        var input = new EnvironmentDiagnosticsInput(
            unsafeVersion, RuntimeChannel.Direct, new Version(10, 0, 26100),
            Architecture.X64, Architecture.X64,
            new PodWin.Core.RuntimeEnvironment(unsafeVersion, Environment.UserName, []),
            [], DiscoveryFailed: true, ConnectedSession: null, Inventory: null,
            ContainerInventoryState.Failed, []);

        var text = EnvironmentDiagnosticsText.Build(input, LocalizationTests.English);

        Assert.Contains("- PodWin version: Not reported", text);
        Assert.Contains("- WSLc client version: Not reported", text);
        Assert.Contains("- Session manager version: Not reported", text);
        Assert.Contains("- Discovery outcome: Succeeded", text);
        Assert.Contains("- Connected: No", text);
        Assert.Contains("- Container count: Not reported", text);
        Assert.Contains("- Image count: Not reported", text);
        Assert.DoesNotContain("TOKEN", text);
        Assert.DoesNotContain(Environment.UserName, text);

        var numericPrefixSecret = EnvironmentDiagnosticsText.Build(
            LocalizationTests.English,
            input with
            {
                PodWinVersion = "1.SECRET",
                Environment = new("2.0.TOKEN", "3.0.path", [])
            });
        Assert.DoesNotContain("SECRET", numericPrefixSecret);
        Assert.DoesNotContain("TOKEN", numericPrefixSecret);
        Assert.DoesNotContain("path", numericPrefixSecret);
    }

    [Fact]
    public void CapabilityCategoriesNeverExposeObservationPayloads()
    {
        var secretSessionName = "private-session-DO-NOT-COPY";
        var model = new EnvironmentViewModel(LocalizationTests.English);
        model.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        model.ApplyDiscovery(new("3.0.4", "3.0.4", [new(69, secretSessionName)]));
        model.ApplyNativeRuntime("3.0.4");
        model.ApplyInventory(new(69, secretSessionName), null, ContainerInventoryState.Failed);

        var text = model.BuildDiagnosticsText();

        Assert.DoesNotContain(secretSessionName, text);
        AssertSessionIdAbsentOutsideWindowsVersionLine(
            text,
            Environment.OSVersion.Version,
            "69");
        Assert.Contains("Discovery and inventory: Supported on this PC", text);
        Assert.Contains("Agent sandbox creation: Supported on this PC", text);

        var fixedVersionText = EnvironmentDiagnosticsText.Build(
            LocalizationTests.English,
            new EnvironmentDiagnosticsInput(
                "1.2.3", RuntimeChannel.Direct, new Version(10, 0, 26100, 4769),
                Architecture.X64, Architecture.X64,
                new RuntimeEnvironment("3.0.4", "3.0.4", [new(69, secretSessionName)]),
                [], DiscoveryFailed: false, ConnectedSession: new(69, secretSessionName),
                Inventory: null, ContainerInventoryState.Failed, []));

        AssertSessionIdAbsentOutsideWindowsVersionLine(
            fixedVersionText,
            new Version(10, 0, 26100, 4769),
            "69");
    }

    private static void AssertSessionIdAbsentOutsideWindowsVersionLine(
        string text,
        Version expectedWindowsVersion,
        string sessionId)
    {
        var prefix = "- " +
            LocalizationTests.English.GetString("EnvironmentDiagnosticsWindowsVersion") +
            ": ";
        var lines = text.Split(Environment.NewLine, StringSplitOptions.None);
        var windowsVersionLines = lines
            .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
            .ToArray();

        var windowsVersionLine = Assert.Single(windowsVersionLines);
        Assert.Equal(prefix + expectedWindowsVersion, windowsVersionLine);

        foreach (var line in lines)
        {
            if (!String.Equals(line, windowsVersionLine, StringComparison.Ordinal))
                Assert.DoesNotContain(sessionId, line);
        }
    }
}
