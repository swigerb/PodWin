using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    private const string sandboxDestination = "registry.npmjs.org";

    [Fact]
    public void SandboxDestinationsArgumentIsOptInAndRunsAlone()
    {
        var disabled = NativeSmokeRuntime.FromArguments([]);
        var enabled = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.SandboxDestinationsArgument]);

        Assert.False(disabled.IsSandboxDestinations);
        Assert.True(enabled.IsSandboxDestinations);
        foreach (var modifier in new[]
                 {
                     NativeSmokeRuntime.PseudoLocaleArgument,
                     NativeSmokeRuntime.RightToLeftArgument,
                     NativeSmokeRuntime.UnknownArchitectureArgument
                 })
        {
            Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
                [NativeSmokeRuntime.SandboxDestinationsArgument, modifier]));
        }
    }

    [Fact]
    public async Task SandboxDestinationsUsesTheFakeStoreAndTracesOnlyConfirmedChanges()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.SandboxDestinationsArgument]);
        var current = AgentSandboxSettings.DisabledDefaults;
        var added = new AgentSandboxSettings(
            current.Enabled, new NetworkPolicy([sandboxDestination]), current.Limits,
            current.CpuCount, current.MemorySizeInMB);

        await runtime.SaveAsync(new AppSettings(AgentSandboxes: added), CancellationToken.None);
        var loaded = await runtime.LoadAsync(CancellationToken.None);
        Assert.Collection(loaded.Settings.AgentSandboxes!.NetworkPolicy.AllowedHosts,
            entry => Assert.Equal(sandboxDestination, entry));
        Assert.Contains($"destinations:confirmed:{sandboxDestination}", runtime.Trace.Split(','));

        await runtime.SaveAsync(new AppSettings(AgentSandboxes: current), CancellationToken.None);
        loaded = await runtime.LoadAsync(CancellationToken.None);
        Assert.Empty(loaded.Settings.AgentSandboxes!.NetworkPolicy.AllowedHosts);
        Assert.Contains($"destinations:removed:{sandboxDestination}", runtime.Trace.Split(','));

        var dark = NativeSmokeRuntime.FromArguments([]);
        await dark.SaveAsync(new AppSettings(AgentSandboxes: added), CancellationToken.None);
        Assert.DoesNotContain("destinations:", dark.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionBoundaryCannotExposeSandboxDestinationsFromTheSmokeArgument()
    {
        var project = XDocument.Parse(
            SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj"));
        var productionRemovals = project
            .Descendants("Compile")
            .Where(element =>
                (string?)element.Attribute("Remove") == "NativeSmokeRuntime.cs")
            .ToArray();
        var removal = Assert.Single(productionRemovals);
        Assert.Equal("'$(Configuration)' != 'NativeSmoke'", (string?)removal.Parent!.Attribute("Condition"));
        Assert.False(SandboxEgressFeature.IsEnabled);

        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        var registration = "if (!SandboxEgressFeature.IsEnabled && " +
            "NativeSmokeRuntime.Instance.IsSandboxDestinations)\n" +
            "        {\n            services.AddSingleton<SandboxDestinationsViewModel>();\n        }";
        var registrationAt = services.IndexOf(registration, StringComparison.Ordinal);
        Assert.True(registrationAt >= 0, "The smoke-only destination registration was not found.");
        var smokeBranch = services.LastIndexOf("#if !PODWIN_UI_SMOKE", registrationAt, StringComparison.Ordinal);
        var branchElse = services.IndexOf("#else", smokeBranch, StringComparison.Ordinal);
        var branchEnd = services.IndexOf("#endif", branchElse, StringComparison.Ordinal);
        Assert.True(smokeBranch >= 0 && branchElse > smokeBranch && registrationAt > branchElse &&
            registrationAt < branchEnd, "The destination override escaped the NativeSmoke branch.");

        var productionServices = SourceTree.Read(
            @"src\PodWin.App\AppServices.Sandboxes.cs").ReplaceLineEndings("\n");
        Assert.Equal(1, Regex.Count(productionServices,
            @"services\.AddSingleton<SandboxDestinationsViewModel>\(\);",
            RegexOptions.CultureInvariant));
        Assert.Matches(@"if \(SandboxEgressFeature\.IsEnabled\)\s*\{\s*" +
            @"services\.AddSingleton<SandboxDestinationsViewModel>\(\);", productionServices);
        var page = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs");
        Assert.Contains(
            "DestinationCardVisibility = Destinations is null ? Visibility.Collapsed : Visibility.Visible;",
            page, StringComparison.Ordinal);
    }

    [Fact]
    public void SandboxDestinationsHarnessDispatchesConfirmationVisibilityRemovalAndTrace()
    {
        var startup = HarnessSource.ExpandedSourcePath();
        var script = File.ReadAllText(startup).ReplaceLineEndings("\n");
        Assert.Contains("[switch] $SandboxDestinations,", script, StringComparison.Ordinal);
        Assert.Contains(
            "if ($SandboxDestinations) { $startInfo.Arguments = '--native-smoke-sandbox-destinations' }",
            script, StringComparison.Ordinal);
        var argument = script.IndexOf(
            "if ($SandboxDestinations) { $startInfo.Arguments = '--native-smoke-sandbox-destinations' }",
            StringComparison.Ordinal);
        var launch = script.IndexOf("$process = Invoke-StartupProcess $startInfo",
            argument, StringComparison.Ordinal);
        var dispatch = script.IndexOf("Assert-SandboxDestinationsJourney", launch, StringComparison.Ordinal);
        Assert.True(argument < launch && launch < dispatch);

        var journey = FunctionBody(script, "function Assert-SandboxDestinationsJourney {");
        var ordered = new[]
        {
            "Set-UiValue 'SettingsSandboxDestinationInput' $entry",
            "Invoke-Button 'SettingsSandboxDestinationAdd'",
            "Visible-Name $title",
            "Invoke-Button 'PrimaryButton'",
            "SettingsSandboxDestinationsList",
            "destinations:confirmed:$entry",
            "Invoke-Button $removeId",
            "destinations:removed:$entry",
        };
        var cursor = 0;
        foreach (var expected in ordered)
        {
            var found = journey.IndexOf(expected, cursor, StringComparison.Ordinal);
            Assert.True(found >= 0, $"The destinations journey is missing or misorders: {expected}");
            cursor = found + expected.Length;
        }
        Assert.Contains("registry.npmjs.org", journey, StringComparison.Ordinal);
        Assert.Contains("Get-SandboxDestinationsTrace", journey, StringComparison.Ordinal);
    }
}
