using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

public sealed class ShellQualificationTests
{
    private static RuntimeCapabilityContext Context(
        string? client, string? runtime, RuntimeChannel channel = RuntimeChannel.Store) =>
        new(client, runtime, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, channel);

    [Theory]
    [InlineData("3.1.0", "3.1.0", true)]
    [InlineData("3.1.0.0", "3.1.0.0", true)]
    [InlineData("3.1.1", "3.2.0", true)]
    [InlineData("4.0.0", "10.2.7", true)]
    [InlineData("3.0.5", "3.1.0", false)]
    [InlineData("3.1.0", "3.0.5", false)]
    [InlineData("3.0.3", "3.0.3", false)]
    [InlineData(null, "3.1.0", false)]
    [InlineData("3.1.0", null, false)]
    [InlineData("3.1.0-preview", "3.1.0", false)]
    [InlineData("malformed", "3.1.0", false)]
    public void TheActionNeedsClientAndRuntimeThreeOneZeroOrLater(string? client, string? runtime, bool expected)
    {
        var context = Context(client, runtime);

        var capability = RuntimeCapabilities.Evaluate(context, RuntimeOperation.ExternalTerminal);

        Assert.Equal(expected, capability.IsAvailable);
        Assert.Equal(expected ? RuntimeRoute.Cli : RuntimeRoute.None, capability.Route);
        Assert.Equal(expected, ShellQualification.IsWslcQualified(context));
        if (expected)
            Assert.Empty(capability.UnavailableReasons);
        else
            Assert.Equal(["Open shell needs WSLc client and runtime 3.1.0 or later."], capability.UnavailableReasons);
    }

    [Fact]
    public void ANewerWslcNeverTurnsTheActionOff()
    {
        foreach (var version in new[] { "3.1.0", "3.1.1", "3.2.0", "3.10.0", "4.0.0", "10.2.7" })
            Assert.True(
                RuntimeCapabilities.Evaluate(Context(version, version), RuntimeOperation.ExternalTerminal).IsAvailable,
                version);
    }

    [Fact]
    public void TheEvaluationBeforeTheRuntimeReadChecksOnlyTheClient()
    {
        Assert.True(RuntimeCapabilities.EvaluateBeforeRuntimeRead(
            Context("3.1.0", null), RuntimeOperation.ExternalTerminal).IsAvailable);
        Assert.False(RuntimeCapabilities.Evaluate(Context("3.1.0", null), RuntimeOperation.ExternalTerminal).IsAvailable);
        Assert.False(RuntimeCapabilities.EvaluateBeforeRuntimeRead(
            Context("3.0.5", null), RuntimeOperation.ExternalTerminal).IsAvailable);
    }

    [Fact]
    public void TheCapabilityRowDoesNotDependOnTheChannel()
    {
        // Where the action is offered is the host qualification. The capability row is only the version rule.
        var direct = RuntimeCapabilities.Evaluate(Context("3.1.0", "3.1.0", RuntimeChannel.Direct), RuntimeOperation.ExternalTerminal);
        var store = RuntimeCapabilities.Evaluate(Context("3.1.0", "3.1.0", RuntimeChannel.Store), RuntimeOperation.ExternalTerminal);

        Assert.True(direct.IsAvailable);
        Assert.Equal(direct.Route, store.Route);
        Assert.Equal(direct.IsAvailable, store.IsAvailable);
        Assert.Equal(direct.UnavailableReasons, store.UnavailableReasons);
    }

    [Theory]
    [InlineData(RuntimeChannel.Store, RuntimeArchitecture.X64)]
    [InlineData(RuntimeChannel.Store, RuntimeArchitecture.Arm64)]
    [InlineData(RuntimeChannel.Direct, RuntimeArchitecture.X64)]
    [InlineData(RuntimeChannel.Unknown, RuntimeArchitecture.Unknown)]
    public void NoArchitectureIsProvenYetSoTheActionStaysHiddenInProduction(
        RuntimeChannel channel, RuntimeArchitecture architecture) =>
        Assert.False(ShellQualification.IsHostQualified(channel, architecture));

    [Theory]
    [InlineData(RuntimeChannel.Store, RuntimeArchitecture.X64, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Store, RuntimeArchitecture.Arm64, RuntimeArchitecture.Arm64, true)]
    [InlineData(RuntimeChannel.Store, RuntimeArchitecture.Arm64, RuntimeArchitecture.X64, false)]
    [InlineData(RuntimeChannel.Store, RuntimeArchitecture.X64, RuntimeArchitecture.Arm64, false)]
    [InlineData(RuntimeChannel.Direct, RuntimeArchitecture.X64, RuntimeArchitecture.X64, false)]
    [InlineData(RuntimeChannel.Unknown, RuntimeArchitecture.X64, RuntimeArchitecture.X64, false)]
    [InlineData(RuntimeChannel.Store, RuntimeArchitecture.Unknown, RuntimeArchitecture.Unknown, false)]
    public void AProvenArchitectureQualifiesOnlyItselfAndOnlyOnTheStoreChannel(
        RuntimeChannel channel, RuntimeArchitecture architecture, RuntimeArchitecture proven, bool expected) =>
        Assert.Equal(expected, ShellQualification.IsHostQualified(channel, architecture, [proven]));
}
