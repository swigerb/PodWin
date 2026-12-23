using PodWin.Core.Policy;

namespace PodWin.Core.Tests.Policy;

public sealed class RegistryAllowlistMatchingTests
{
    private const string allowlistKey = WslPolicyReader.RegistryAllowlistKeyName;

    [Theory]
    [InlineData("alpine", "docker.io")]
    [InlineData("alpine:latest", "docker.io")]
    [InlineData("library/alpine", "docker.io")]
    [InlineData("myuser/app:1", "docker.io")]
    [InlineData("docker.io/library/alpine", "docker.io")]
    [InlineData("index.docker.io/library/alpine", "docker.io")]
    [InlineData("registry-1.docker.io/library/alpine", "registry-1.docker.io")]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:10.0", "mcr.microsoft.com")]
    [InlineData("quay.io/fedora/fedora:latest", "quay.io")]
    [InlineData("localhost/app", "localhost")]
    [InlineData("localhost:5000/app", "localhost:5000")]
    [InlineData("registry.example.com:5000/team/app:1", "registry.example.com:5000")]
    [InlineData("Registry/app", "Registry")]
    public void AReferenceIsOnTheServerThatWslNamesForIt(string reference, string server) =>
        Assert.Equal(server, RegistryServer.FromReference(reference));

    [Fact]
    public void WithoutAnAllowlistEveryServerIsAllowed()
    {
        var snapshot = Snapshot();

        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("docker.io"));
        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("ghcr.io"));
    }

    [Fact]
    public void AnAllowlistAllowsEqualServersIgnoringLetterCaseAndBlocksTheRest()
    {
        var snapshot = Snapshot("mcr.microsoft.com", "Docker.IO");

        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("mcr.microsoft.com"));
        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("docker.io"));
        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("DOCKER.IO"));
        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("MCR.Microsoft.COM"));
        Assert.Equal(RegistryAccess.Blocked, snapshot.EvaluateRegistry("ghcr.io"));
        Assert.Equal(RegistryAccess.Blocked, snapshot.EvaluateRegistry("quay.io"));
    }

    [Fact]
    public void ThePortIsPartOfTheServer()
    {
        Assert.Equal(RegistryAccess.Blocked, Snapshot("registry.example.com").EvaluateRegistry("registry.example.com:5000"));
        Assert.Equal(RegistryAccess.Blocked, Snapshot("registry.example.com:5000").EvaluateRegistry("registry.example.com"));
        Assert.Equal(RegistryAccess.Allowed, Snapshot("registry.example.com:5000").EvaluateRegistry("REGISTRY.example.com:5000"));
        Assert.Equal(RegistryAccess.Blocked, Snapshot("registry.example.com:5000").EvaluateRegistry("registry.example.com:5001"));
    }

    // WSL names index.docker.io as docker.io in a reference, and rewrites nothing else, not even an allowlist entry.
    [Theory]
    [InlineData("docker.io", "alpine", RegistryAccess.Allowed)]
    [InlineData("docker.io", "index.docker.io/library/alpine", RegistryAccess.Allowed)]
    [InlineData("docker.io", "registry-1.docker.io/library/alpine", RegistryAccess.Blocked)]
    [InlineData("index.docker.io", "alpine", RegistryAccess.Blocked)]
    [InlineData("index.docker.io", "index.docker.io/library/alpine", RegistryAccess.Blocked)]
    [InlineData("registry-1.docker.io", "registry-1.docker.io/library/alpine", RegistryAccess.Allowed)]
    [InlineData("registry-1.docker.io", "alpine", RegistryAccess.Blocked)]
    public void TheDockerHubNamesAreHandledAsWslHandlesThem(string entry, string reference, RegistryAccess expected) =>
        Assert.Equal(expected, Snapshot(entry).EvaluateRegistry(RegistryServer.FromReference(reference)));

    [Fact]
    public void WhenThePolicyCannotBeReadWslcDecides()
    {
        var snapshot = new WslPolicyReader(new FakePolicyRegistry().Fails(allowlistKey, new UnauthorizedAccessException())).Read();

        Assert.Equal(RegistryAccess.Unknown, snapshot.EvaluateRegistry("docker.io"));
    }

    [Fact]
    public void AnEntryThatNeedsTheEnvironmentOfWslMakesTheAnswerUnknownUnlessAnotherEntryMatches()
    {
        var registry = new FakePolicyRegistry().Key(allowlistKey,
            FakePolicyRegistry.Text("AllowedRegistry1", "mcr.microsoft.com"),
            FakePolicyRegistry.Expandable("AllowedRegistry2", "%PRIVATE_REGISTRY%"));
        var snapshot = new WslPolicyReader(registry).Read();

        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("mcr.microsoft.com"));
        Assert.Equal(RegistryAccess.Unknown, snapshot.EvaluateRegistry("docker.io"));
    }

    [Fact]
    public void AnEntryThatNeedsTheEnvironmentOfWslIsNeverComparedAsItIsWritten()
    {
        var registry = new FakePolicyRegistry().Key(allowlistKey, FakePolicyRegistry.Expandable("AllowedRegistry1", "%PRIVATE_REGISTRY%"));
        var snapshot = new WslPolicyReader(registry).Read();

        Assert.Equal(RegistryAccess.Unknown, snapshot.EvaluateRegistry("%PRIVATE_REGISTRY%"));
    }

    [Fact]
    public void AnExpandableEntryWithoutPercentSignsIsAnOrdinaryEntry()
    {
        var registry = new FakePolicyRegistry().Key(allowlistKey, FakePolicyRegistry.Expandable("AllowedRegistry1", "docker.io"));
        var snapshot = new WslPolicyReader(registry).Read();

        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("docker.io"));
        Assert.Equal(RegistryAccess.Blocked, snapshot.EvaluateRegistry("quay.io"));
    }

    // WSL reads each value as a C string, so it stops at the first NUL (ReadOptionalString resizes the text to wcsnlen).
    // .NET keeps what follows a NUL, which made quay.io followed by a NUL an entry that matches nothing.
    [Theory]
    [InlineData("quay.io\0")]
    [InlineData("quay.io\0\0")]
    [InlineData("quay.io\0evil.example.test")]
    public void AnEntryEndsAtItsFirstNulAsWslReadsIt(string value)
    {
        var snapshot = Snapshot(value);

        Assert.Equal<string>(["quay.io"], snapshot.Registries.Entries.Select(entry => entry.Value));
        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("quay.io"));
        Assert.Equal(RegistryAccess.Blocked, snapshot.EvaluateRegistry("evil.example.test"));
        Assert.Equal(RegistryAccess.Blocked, snapshot.EvaluateRegistry("docker.io"));
    }

    // A value of only NUL characters, or one that starts with a NUL, is empty for WSL. WSL skips it, so it restricts
    // nothing, where a value of one NUL used to block every registry.
    [Theory]
    [InlineData("\0")]
    [InlineData("\0\0")]
    [InlineData("\0quay.io")]
    public void AValueThatIsEmptyUpToItsFirstNulIsSkippedSoItRestrictsNothing(string value)
    {
        var alone = Snapshot(value);
        var withEntry = Snapshot(value, "mcr.microsoft.com");

        Assert.Equal(RegistryAllowlistState.NotConfigured, alone.Registries.State);
        Assert.Equal(RegistryAccess.Allowed, alone.EvaluateRegistry("quay.io"));
        Assert.Equal<string>(["mcr.microsoft.com"], withEntry.Registries.Entries.Select(entry => entry.Value));
        Assert.Equal(RegistryAccess.Blocked, withEntry.EvaluateRegistry("quay.io"));
    }

    [Fact]
    public void ThePercentSignsOfAnExpandableValueAreJudgedAfterTheCutAtTheFirstNul()
    {
        var registry = new FakePolicyRegistry().Key(allowlistKey,
            FakePolicyRegistry.Expandable("AllowedRegistry1", "docker.io\0%PRIVATE_REGISTRY%"),
            FakePolicyRegistry.Expandable("AllowedRegistry2", "%PRIVATE_REGISTRY%\0quay.io"));
        var snapshot = new WslPolicyReader(registry).Read();

        Assert.Equal<bool>([false, true], snapshot.Registries.Entries.Select(entry => entry.NeedsExpansion));
        Assert.Equal(RegistryAccess.Allowed, snapshot.EvaluateRegistry("docker.io"));
        Assert.Equal(RegistryAccess.Unknown, snapshot.EvaluateRegistry("quay.io"));
    }

    [Fact]
    public void ABlankServerIsRefused() =>
        Assert.Throws<ArgumentException>(() => Snapshot().EvaluateRegistry(""));

    private static WslPolicySnapshot Snapshot(params string[] entries)
    {
        var registry = new FakePolicyRegistry();
        if (entries.Length > 0)
            registry.Key(allowlistKey, [.. entries.Select((entry, index) => FakePolicyRegistry.Text($"AllowedRegistry{index + 1}", entry))]);
        return new WslPolicyReader(registry).Read();
    }
}
