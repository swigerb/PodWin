using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;

namespace PodWin.Core.Tests.Policy;

/// <summary>
/// The -ManagedPolicy journey needs a VM, so it can't run with the tests. These tests tie it to what the app and its fake
/// really have: the ids it looks for exist, the texts it reads exist, its numbers are the numbers of the fake, and its
/// launch argument is the one that the app reads.
/// </summary>
public sealed class ManagedPolicyHarnessTests
{
    private static readonly Lazy<string> appText = new(() => string.Join('\n',
        new[] { @"src\PodWin.App", @"src\PodWin.Presentation" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), folder), "*.*", SearchOption.AllDirectories))
            .Where(path => path.EndsWith(".xaml", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !path.Contains(@"\obj\", StringComparison.Ordinal) && !path.Contains(@"\bin\", StringComparison.Ordinal))
            .Select(File.ReadAllText)));

    // The functions of the journey, as the expanded harness has them: from the first of them to the end of the last.
    private static string Journey()
    {
        var harness = HarnessSource.ReadSource();
        var start = harness.IndexOf("function Get-ManagedPolicyLongestRegistry", StringComparison.Ordinal);
        Assert.True(start >= 0, "The harness has no -ManagedPolicy journey.");
        var last = harness.IndexOf("function Assert-ManagedPolicyJourney", start, StringComparison.Ordinal);
        Assert.True(last > start, "The journey function is missing.");
        var end = harness.IndexOf("\nfunction ", last + 10, StringComparison.Ordinal);
        return harness[start..(end < 0 ? harness.Length : end)];
    }

    private static string WithoutResourceKeys(string text) =>
        Regex.Replace(text, @"Get-ResourceValue '[A-Za-z.]+'", "Get-ResourceValue ''");

    [Fact]
    public void EveryIdTheJourneyLooksForIsInThePageOrTheViewModel()
    {
        var ids = Regex.Matches(WithoutResourceKeys(Journey()), @"'(?<id>(?:Environment|FirstRun|Navigate)[A-Za-z]*)'")
            .Select(match => match.Groups["id"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.Contains("EnvironmentManagedRefresh", ids);
        Assert.Contains("EnvironmentManagedCopyList", ids);
        Assert.Contains("EnvironmentManagedContainers", ids);
        Assert.Contains("FirstRunCheckAgain", ids);
        Assert.Contains("FirstRunSessionAction", ids);
        Assert.All(ids, id => Assert.Contains($"\"{id}\"", appText.Value, StringComparison.Ordinal));
    }

    [Fact]
    public void EveryTextTheJourneyReadsIsAnEnglishResource()
    {
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data")
            .Select(element => (string)element.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
        // A key is passed to a function or to a loop as often as it is read directly, so every quoted name counts.
        var keys = Regex.Matches(Journey(), @"'(?<key>(?:Managed|Wslc|DiscoveryNotice|FirstRunAction)[A-Za-z.]*)'")
            .Select(match => match.Groups["key"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.True(keys.Length >= 15, "The journey reads the texts of the section, the card and the notice.");
        Assert.All(keys, key => Assert.Contains(key, resources));
    }

    [Fact]
    public void TheJourneyExpectsWhatTheFakePolicyHolds()
    {
        var journey = Journey();
        var labels = Regex.Matches(journey, @"\('(?<letter>[a-d])' \* (?<count>\d+)\)")
            .Select(match => new string(match.Groups["letter"].Value[0], int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture)));
        var registryCount = int.Parse(
            Regex.Match(journey, @"ManagedPolicyRegistriesAllowedMany'\) -f (?<count>\d+)").Groups["count"].Value, CultureInfo.InvariantCulture);

        Assert.Equal(NativeSmokeManagedPolicyRegistry.LongestRegistry, string.Join('.', labels));
        Assert.Equal(253, NativeSmokeManagedPolicyRegistry.LongestRegistry.Length);
        Assert.Equal(NativeSmokeManagedPolicyRegistry.RegistryCount, registryCount);
        Assert.Contains($"'{NativeSmokeManagedPolicyRegistry.Registries[1]}'", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void TheScenarioIsSelectedLaunchedAndDispatchedByTheHarness()
    {
        var harness = HarnessSource.ReadSource();

        Assert.Contains("[switch] $ManagedPolicy,", harness, StringComparison.Ordinal);
        Assert.Contains(".PARAMETER ManagedPolicy", harness, StringComparison.Ordinal);
        Assert.Contains("'ManagedPolicy+MinimumSize' = 'ManagedPolicy'", harness, StringComparison.Ordinal);
        Assert.Contains($"if ($ManagedPolicy) {{ $startInfo.Arguments = '{NativeSmokePolicy.ManagedArgument}' }}", harness, StringComparison.Ordinal);
        Assert.Matches(@"\$phase = 'managed by your organization journey'\s+Assert-ManagedPolicyJourney\s+return", harness);
    }

    [Fact]
    public void TheDefaultEnvironmentVisitProvesThatTheSectionIsHidden()
    {
        var harness = HarnessSource.ReadSource();
        var actions = harness[harness.IndexOf("function Assert-EnvironmentActions {", StringComparison.Ordinal)..];

        Assert.Contains("(By-Id 'EnvironmentManagedRefresh') -or (By-Id 'EnvironmentManagedRows')", actions, StringComparison.Ordinal);
        Assert.Contains("Environment showed Managed by your organization although no policy is set.", actions, StringComparison.Ordinal);
    }

    [Fact]
    public void TheJourneyChecksTheCardOnBothSidesOfWslcsAnswerWithTheExactTrace()
    {
        var journey = Journey();

        // Create session first, while WSLc accepts although the policy says Blocked.
        Assert.True(
            journey.IndexOf("'FirstRunSessionAction'", StringComparison.Ordinal) <
            journey.IndexOf("'EnvironmentDiscoverButton'", StringComparison.Ordinal));
        // The refused discovery is the one that WSLc never saw: the gate is traced and the CLI call is not.
        Assert.Contains("$refusedTrace = \"$startupTrace,gate:Discover\"", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 \"$refusedTrace,gate:Discover\"", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-ButtonAbsentOrDisabled 'FirstRunSessionAction'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-FirstRunAccentAction", journey, StringComparison.Ordinal);
        Assert.Contains("'FirstRunCheckAgain'", journey, StringComparison.Ordinal);
    }
}
