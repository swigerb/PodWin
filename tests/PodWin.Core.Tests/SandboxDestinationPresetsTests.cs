using System.Collections.Immutable;
using System.Net;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

public sealed class SandboxDestinationPresetsTests
{
    // The hosts of every version that has existed. A new version adds a row and a row is never edited, so a person who
    // allowed version 1 can always be told what changed. Changing a list without raising its version fails here.
    // One exception, once: version 1 of Package Registries Only never shipped (the switch has always been off), and its two
    // Go hosts were taken out before any release, so its row was edited in that commit. From the first release on, a row
    // is never edited.
    private static readonly Dictionary<(string Name, int Version), string[]> history = new()
    {
        [(SandboxDestinationPresets.DenyAllName, 1)] = [],
        [(SandboxDestinationPresets.PackageRegistriesName, 1)] =
        [
            "registry.npmjs.org", "pypi.org", "files.pythonhosted.org", "api.nuget.org", "crates.io",
            "index.crates.io", "static.crates.io"
        ],
        [(SandboxDestinationPresets.GitHubDocsName, 1)] =
        [
            "github.com", "api.github.com", "codeload.github.com", "objects.githubusercontent.com",
            "raw.githubusercontent.com", "docs.github.com", "learn.microsoft.com", "docs.python.org",
            "developer.mozilla.org", "nodejs.org", "pkg.go.dev", "docs.rs"
        ]
    };

    public static TheoryData<string> BuiltNames => new()
    {
        SandboxDestinationPresets.DenyAllName,
        SandboxDestinationPresets.PackageRegistriesName,
        SandboxDestinationPresets.GitHubDocsName
    };

    [Theory]
    [MemberData(nameof(BuiltNames))]
    public void AVersionNeverChangesItsHosts(string name)
    {
        var preset = Assert.IsType<SandboxDestinationPreset>(SandboxDestinationPresets.Find(name));

        Assert.True(history.TryGetValue((preset.Name, preset.Version), out var hosts),
            "A new version needs its own row in the history.");
        Assert.Equal(hosts, preset.Hosts.ToArray());
        Assert.Equal(1, history.Keys.Count(key => key.Name == name));
    }

    [Theory]
    [MemberData(nameof(BuiltNames))]
    public void EveryHostIsAnExactCanonicalNameThatNetworkPolicyAccepts(string name)
    {
        var preset = SandboxDestinationPresets.Find(name)!;

        var policy = new NetworkPolicy(preset.Hosts);

        Assert.Equal(preset.Hosts.ToArray(), policy.AllowedHosts.ToArray());
        Assert.True(policy.AllowedHosts.Length <= NetworkPolicy.MaxAllowedHosts);
        Assert.All(policy.AllowedHosts, host =>
        {
            Assert.False(NetworkPolicy.IsWildcard(host), host);
            Assert.False(IPAddress.TryParse(host, out _), host);
            Assert.True(policy.Allows(host), host);
            Assert.False(policy.Allows("sub." + host), $"{host} must not open its subdomains.");
        });
    }

    [Fact]
    public void DenyAllIsFirstAndAllowsNothing()
    {
        Assert.Same(SandboxDestinationPresets.DenyAll, SandboxDestinationPresets.Listed[0]);
        Assert.Empty(SandboxDestinationPresets.DenyAll.Hosts);
        Assert.Empty(SandboxDestinationPresets.DenyAll.Policy.AllowedHosts);
    }

    // The Go mirror fetches an unknown module from the origin that its path names, so a program could make it send an HTTPS
    // GET with a chosen host and path to any public server. Exact-host rules cannot close that channel, so a person who
    // wants Go adds the two hosts one by one.
    [Fact]
    public void PackageRegistriesOnlyHasSevenHostsAndNoGoMirror()
    {
        var preset = SandboxDestinationPresets.PackageRegistries;

        Assert.Equal(7, preset.Hosts.Length);
        Assert.DoesNotContain(preset.Hosts, host => host.EndsWith("golang.org", StringComparison.Ordinal));
        Assert.Equal(1, preset.Version);
    }

    [Fact]
    public void GitHubDocsStaysOutOfTheListUntilTheConstantIsSwitched()
    {
        Assert.False(SandboxDestinationPresets.ShowGitHubDocs);
        Assert.Equal(
            [SandboxDestinationPresets.DenyAllName, SandboxDestinationPresets.PackageRegistriesName],
            SandboxDestinationPresets.Listed.Select(preset => preset.Name));
        Assert.Equal(
            [
                SandboxDestinationPresets.DenyAllName, SandboxDestinationPresets.PackageRegistriesName,
                SandboxDestinationPresets.GitHubDocsName
            ],
            SandboxDestinationPresets.ListedFor(true).Select(preset => preset.Name));
        Assert.Equal(
            SandboxDestinationPresets.Listed.ToArray(),
            SandboxDestinationPresets.ListedFor(SandboxDestinationPresets.ShowGitHubDocs).ToArray());
    }

    [Fact]
    public void FindKnowsEveryBuiltPresetEvenWhileItIsHiddenAndNothingElse()
    {
        Assert.Same(SandboxDestinationPresets.GitHubDocs,
            SandboxDestinationPresets.Find(SandboxDestinationPresets.GitHubDocsName));
        Assert.Null(SandboxDestinationPresets.Find("Custom"));
        Assert.Null(SandboxDestinationPresets.Find("packageregistries"));
        Assert.Null(SandboxDestinationPresets.Find(""));
        Assert.Null(SandboxDestinationPresets.Find(null));
    }

    [Theory]
    [InlineData("*.example.com")]
    [InlineData("Example.com")]
    [InlineData("example.com.")]
    [InlineData("93.184.216.34")]
    [InlineData("localhost")]
    [InlineData("a b.example")]
    public void APresetRefusesAnythingButAnExactCanonicalHostName(string host) =>
        Assert.ThrowsAny<ArgumentException>(() => new SandboxDestinationPreset("Test", 1, [host]));

    [Fact]
    public void APresetRefusesDuplicatesMoreThanSixtyFourHostsAndBadHeaders()
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new SandboxDestinationPreset("Test", 1, ["example.com", "example.com"]));
        Assert.ThrowsAny<ArgumentException>(() => new SandboxDestinationPreset(
            "Test", 1, [.. Enumerable.Range(0, 65).Select(index => $"host{index}.example.com")]));
        Assert.Equal(64, new SandboxDestinationPreset(
            "Test", 1, [.. Enumerable.Range(0, 64).Select(index => $"host{index}.example.com")]).Hosts.Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxDestinationPreset("Test", 0, []));
        Assert.Throws<ArgumentException>(() => new SandboxDestinationPreset("", 1, []));
        Assert.Throws<ArgumentException>(() => new SandboxDestinationPreset("two words", 1, []));
        Assert.Throws<ArgumentException>(() => new SandboxDestinationSelection("Pre-set", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxDestinationSelection("Test", 0));
    }

    [Fact]
    public void NoHostsIsDenyAllWhateverWasSaved()
    {
        var choice = SandboxDestinationChoice.Evaluate(
            new(SandboxDestinationPresets.PackageRegistriesName, 1), []);

        Assert.Equal(SandboxDestinationChoiceKind.DenyAll, choice.Kind);
        Assert.Equal(SandboxDestinationChoiceKind.DenyAll, SandboxDestinationChoice.Evaluate(null, default).Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("FutureList")]
    [InlineData("DenyAll")]
    public void HostsWithoutAKnownSavedPresetAreCustom(string? saved)
    {
        var choice = SandboxDestinationChoice.Evaluate(
            saved is null ? null : new SandboxDestinationSelection(saved, 1), ["pypi.org"]);

        Assert.Equal(SandboxDestinationChoiceKind.Custom, choice.Kind);
        Assert.Null(choice.Preset);
        Assert.Empty(choice.Added);
        Assert.Empty(choice.Removed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void TheSavedHostsOfAPresetInAnyOrderAreThePresetWhateverVersionWasSaved(int savedVersion)
    {
        var hosts = SandboxDestinationPresets.PackageRegistries.Hosts.Reverse().ToImmutableArray();

        var choice = SandboxDestinationChoice.Evaluate(
            new(SandboxDestinationPresets.PackageRegistriesName, savedVersion), hosts);

        Assert.Equal(SandboxDestinationChoiceKind.Preset, choice.Kind);
        Assert.Same(SandboxDestinationPresets.PackageRegistries, choice.Preset);
    }

    [Fact]
    public void AnUpdatedListIsNeverUsedUntilThePersonReviewsIt()
    {
        // The person allowed an earlier version without crates.io and with a host that this version dropped.
        var saved = SandboxDestinationPresets.PackageRegistries.Hosts
            .Where(host => !host.EndsWith("crates.io", StringComparison.Ordinal))
            .Append("old.example.com").ToImmutableArray();

        var choice = SandboxDestinationChoice.Evaluate(
            new(SandboxDestinationPresets.PackageRegistriesName, 1), saved);

        Assert.Equal(SandboxDestinationChoiceKind.PresetChanged, choice.Kind);
        Assert.Same(SandboxDestinationPresets.PackageRegistries, choice.Preset);
        Assert.Equal(["crates.io", "index.crates.io", "static.crates.io"], choice.Added.Order(StringComparer.Ordinal));
        Assert.Equal(["old.example.com"], choice.Removed.ToArray());
    }

    [Fact]
    public void TheHarnessListsTheSameRegistryHostsInTheSameOrderAsThePreset()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var function = System.Text.RegularExpressions.Regex.Match(script,
            @"function Get-SandboxRegistryHosts \{\s*@\((?<hosts>[^)]*)\)\s*\}");

        Assert.True(function.Success, "The harness does not list the registry hosts.");
        var hosts = System.Text.RegularExpressions.Regex.Matches(function.Groups["hosts"].Value, @"'([^']+)'")
            .Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(SandboxDestinationPresets.PackageRegistries.Hosts.ToArray(), hosts);
    }
}
