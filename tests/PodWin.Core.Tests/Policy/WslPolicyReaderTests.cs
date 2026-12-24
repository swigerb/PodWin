using System.Security;
using PodWin.Core.Policy;

namespace PodWin.Core.Tests.Policy;

/// <summary>A registry that holds what a test puts in it. It never touches the real registry.</summary>
internal sealed class FakePolicyRegistry : IWslPolicyRegistry
{
    private readonly Dictionary<string, object> keys = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Reads { get; } = [];

    public FakePolicyRegistry Key(string subKey, params PolicyRegistryValue[] values)
    {
        keys[subKey] = values;
        return this;
    }

    public FakePolicyRegistry Fails(string subKey, Exception exception)
    {
        keys[subKey] = exception;
        return this;
    }

    public IReadOnlyList<PolicyRegistryValue>? ReadKey(string subKey)
    {
        Reads.Add(subKey);
        return keys.TryGetValue(subKey, out var entry)
            ? entry is Exception exception ? throw exception : (PolicyRegistryValue[])entry
            : null;
    }

    public static PolicyRegistryValue DWord(string name, uint value) => new(name, PolicyValueKind.DWord, value);
    public static PolicyRegistryValue Text(string name, string value) => new(name, PolicyValueKind.Text, Text: value);
    public static PolicyRegistryValue Expandable(string name, string value) => new(name, PolicyValueKind.ExpandableText, Text: value);
    public static PolicyRegistryValue Other(string name) => new(name, PolicyValueKind.Other);
}

public sealed class WslPolicyReaderTests
{
    private const string allowlistKey = WslPolicyReader.RegistryAllowlistKeyName;

    [Fact]
    public void NothingSetReadsAsNotConfigured()
    {
        var snapshot = Read(new FakePolicyRegistry());

        Assert.Equal(new WslPolicyValue(WslPolicyState.NotConfigured), snapshot.Containers);
        Assert.Equal(new WslPolicyValue(WslPolicyState.NotConfigured), snapshot.PrivilegedContainers);
        Assert.Equal(RegistryAllowlistState.NotConfigured, snapshot.Registries.State);
    }

    [Theory]
    [InlineData(1u, WslPolicyState.Allowed)]
    [InlineData(0u, WslPolicyState.Blocked)]
    public void OneAllowsAndZeroBlocksEachPolicyOnItsOwn(uint value, WslPolicyState expected)
    {
        var containers = Read(new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", value)));
        var privileged = Read(new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainerPrivileged", value)));

        Assert.Equal(expected, containers.Containers.State);
        Assert.Equal(WslPolicyState.NotConfigured, containers.PrivilegedContainers.State);
        Assert.Equal(expected, privileged.PrivilegedContainers.State);
        Assert.Equal(WslPolicyState.NotConfigured, privileged.Containers.State);
    }

    [Fact]
    public void ValueNamesIgnoreLetterCase()
    {
        var snapshot = Read(new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("allowwslcontainer", 0)));

        Assert.Equal(WslPolicyState.Blocked, snapshot.Containers.State);
    }

    [Theory]
    [InlineData(PolicyValueKind.Text)]
    [InlineData(PolicyValueKind.ExpandableText)]
    [InlineData(PolicyValueKind.Other)]
    public void AValueThatIsNotADWordIsCouldNotReadAndNeverAllowedOrNotConfigured(PolicyValueKind kind)
    {
        var value = new PolicyRegistryValue("AllowWSLContainer", kind, 1, "1");

        var snapshot = Read(new FakePolicyRegistry().Key("", value));

        Assert.Equal(new WslPolicyValue(WslPolicyState.CouldNotRead, WslPolicyReadFailure.WrongType), snapshot.Containers);
    }

    [Theory]
    [InlineData(2u)]
    [InlineData(7u)]
    [InlineData(uint.MaxValue)]
    public void ADWordOtherThanZeroOrOneIsCouldNotRead(uint value)
    {
        var snapshot = Read(new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainerPrivileged", value)));

        Assert.Equal(new WslPolicyValue(WslPolicyState.CouldNotRead, WslPolicyReadFailure.InvalidValue), snapshot.PrivilegedContainers);
    }

    [Fact]
    public void AFailureToReadIsCouldNotReadForTheKeyThatFailedOnly()
    {
        var denied = Read(new FakePolicyRegistry()
            .Fails("", new UnauthorizedAccessException())
            .Key(allowlistKey, FakePolicyRegistry.Text("AllowedRegistry1", "docker.io")));
        var broken = Read(new FakePolicyRegistry()
            .Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0))
            .Fails(allowlistKey, new IOException()));

        Assert.Equal(new WslPolicyValue(WslPolicyState.CouldNotRead, WslPolicyReadFailure.AccessDenied), denied.Containers);
        Assert.Equal(new WslPolicyValue(WslPolicyState.CouldNotRead, WslPolicyReadFailure.AccessDenied), denied.PrivilegedContainers);
        Assert.Equal(RegistryAllowlistState.Configured, denied.Registries.State);
        Assert.Equal(WslPolicyState.Blocked, broken.Containers.State);
        Assert.Equal(RegistryAllowlist.CouldNotRead(WslPolicyReadFailure.Failed), broken.Registries);
    }

    [Fact]
    public void SecurityDenialIsAccessDeniedToo()
    {
        var snapshot = Read(new FakePolicyRegistry().Fails(allowlistKey, new SecurityException()));

        Assert.Equal(RegistryAllowlist.CouldNotRead(WslPolicyReadFailure.AccessDenied), snapshot.Registries);
    }

    [Fact]
    public void AnAllowlistWithNoValuesOrOnlyEmptyOnesRestrictsNothing()
    {
        var missing = Read(new FakePolicyRegistry());
        var empty = Read(new FakePolicyRegistry().Key(allowlistKey));
        var blank = Read(new FakePolicyRegistry().Key(allowlistKey,
            FakePolicyRegistry.Text("AllowedRegistry1", ""), FakePolicyRegistry.Text("AllowedRegistry2", "")));

        Assert.All(new[] { missing, empty, blank }, snapshot => Assert.Equal(RegistryAllowlistState.NotConfigured, snapshot.Registries.State));
    }

    [Fact]
    public void EveryStringValueIsAnEntryWhateverItIsCalledAndOtherKindsAreIgnored()
    {
        var values = Enumerable.Range(1, 30).Select(number => FakePolicyRegistry.Text($"AllowedRegistry{number}", $"registry{number}.example.test"))
            .Concat([
                FakePolicyRegistry.Text("Other", "named-differently.example.test"),
                FakePolicyRegistry.Expandable("Expandable", "expandable.example.test"),
                FakePolicyRegistry.DWord("AllowedRegistryNumber", 1),
                FakePolicyRegistry.Other("AllowedRegistryBinary")])
            .ToArray();

        var allowlist = Read(new FakePolicyRegistry().Key(allowlistKey, values)).Registries;

        Assert.Equal(RegistryAllowlistState.Configured, allowlist.State);
        Assert.Equal(32, allowlist.Entries.Length);
        Assert.Contains(allowlist.Entries, entry => entry.Value == "named-differently.example.test");
        Assert.Contains(allowlist.Entries, entry => entry.Value == "expandable.example.test" && !entry.NeedsExpansion);
        // The entries are sorted by value name, so the order does not depend on the registry.
        Assert.Equal("registry1.example.test", allowlist.Entries[0].Value);
        Assert.Equal("registry10.example.test", allowlist.Entries[1].Value);
        Assert.Equal("registry2.example.test", allowlist.Entries[11].Value);
    }

    [Fact]
    public void ReadingAsksOnlyForThePolicyKeyAndTheAllowlistKey()
    {
        var registry = new FakePolicyRegistry();

        Read(registry);

        Assert.Equal(["", allowlistKey], registry.Reads);
    }

    [Fact]
    public void TheDiagnosticFormOfTheAllowlistNeverNamesARegistry()
    {
        var snapshot = Read(new FakePolicyRegistry().Key(allowlistKey, FakePolicyRegistry.Text("AllowedRegistry1", "private.example.test")));

        Assert.DoesNotContain("private.example.test", snapshot.ToString(), StringComparison.Ordinal);
    }

    internal static WslPolicySnapshot Read(FakePolicyRegistry registry) => new WslPolicyReader(registry).Read();
}
