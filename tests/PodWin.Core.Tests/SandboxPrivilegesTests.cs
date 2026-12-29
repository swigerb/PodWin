using System.Collections.Immutable;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SandboxPrivilegesTests
{
    [Theory]
    [InlineData("3.1.0", SandboxPrivilegeState.Removed)]
    [InlineData("3.1.0.0", SandboxPrivilegeState.Removed)]
    [InlineData("4.0.0", SandboxPrivilegeState.Removed)]
    [InlineData("3.0.5", SandboxPrivilegeState.Kept)]
    [InlineData("3.0.3", SandboxPrivilegeState.Kept)]
    [InlineData(null, SandboxPrivilegeState.Unknown)]
    [InlineData("", SandboxPrivilegeState.Unknown)]
    [InlineData("invalid", SandboxPrivilegeState.Unknown)]
    public void AReviewSaysWhatTheInstalledRuntimeCanDo(string? version, SandboxPrivilegeState expected)
    {
        Assert.Equal(expected, new SandboxPrivileges(() => version).ForReview());
        Assert.Equal(expected == SandboxPrivilegeState.Removed, RuntimeCapabilities.CanRemoveSandboxPrivileges(version));
    }

    // Older versions still run sandboxes. Only the review says that the privileges stay.
    [Fact]
    public void AnOlderRuntimeStillRunsASandbox()
    {
        var context = new RuntimeCapabilityContext(
            "3.0.5", "3.0.5", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);
        Assert.True(RuntimeCapabilities.EvaluateSandbox(context, RuntimeOperation.CreateStartEnvironment).IsAvailable);

        var privileges = new SandboxPrivileges(() => "3.0.5");
        Assert.Empty(Reasons(privileges, "3.0.5"));
        privileges.ForReview();
        Assert.Empty(Reasons(privileges, "3.0.5"));
    }

    private static IReadOnlyList<string> Reasons(SandboxPrivileges privileges, string runtime) => privileges.Evaluate(
        new("3.0.5", runtime, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store),
        RuntimeOperation.CreateStartEnvironment).UnavailableReasons;

    [Fact]
    public void ASandboxThatWasReviewedWithoutPrivilegesIsNeverCreatedWithThem()
    {
        string? observed = "3.1.0";
        var privileges = new SandboxPrivileges(() => observed);
        Assert.Equal(SandboxPrivilegeState.Removed, privileges.ForReview());
        Assert.Empty(Reasons(privileges, "3.1.0"));
        Assert.Equal([SandboxPrivileges.ChangedAfterReviewReason], Reasons(privileges, "3.0.5"));

        // An unknown version promises nothing, so it takes no promise back.
        observed = null;
        privileges.ForReview();
        Assert.NotEmpty(Reasons(privileges, "3.0.5"));

        // The next review with the older version says that the privileges stay.
        observed = "3.0.5";
        Assert.Equal(SandboxPrivilegeState.Kept, privileges.ForReview());
        Assert.Empty(Reasons(privileges, "3.0.5"));
    }

    [Theory]
    [InlineData(SandboxPrivilegeState.Removed, "All removed")]
    [InlineData(SandboxPrivilegeState.Kept, "Not removed. This needs WSLc 3.1.0 or later.")]
    [InlineData(SandboxPrivilegeState.Unknown,
        "Removed only with WSLc 3.1.0 or later. PodWin doesn't know the version on this PC yet.")]
    public void BothReviewsNameTheStateAndOtherAgentDialogsDoNot(SandboxPrivilegeState state, string text)
    {
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy([]), new SandboxLimits());
        var expected = new ConsentField("Linux privileges (capabilities)", text);
        ImmutableArray<ConsentField> Agent(SandboxOperation operation) => AgentMcpText.Operation(
            LocalizationTests.English, operation, config, Guid.NewGuid(), "container", ["id"],
            RuntimeChannel.Store, privileges: state).Fields;

        Assert.Contains(expected, HumanSandboxTrialText.Consent(
            LocalizationTests.English, config, ["id"], privileges: state).Fields);
        Assert.Contains(expected, Agent(SandboxOperation.Create));
        Assert.DoesNotContain(Agent(SandboxOperation.Execute), field => field.Label == expected.Label);
        Assert.DoesNotContain(Agent(SandboxOperation.Destroy), field => field.Label == expected.Label);
    }

    // The app can't be built in this test project, so its source is read: the version is checked before storage is allocated and
    // again at creation, and the same reading decides what the container gets.
    [Fact]
    public void TheOwnerRefusesABrokenPromiseAndUsesTheVersionThatItChecked()
    {
        var owner = SourceTree.Read(@"src\PodWin.App\AgentSandboxes\SdkSandboxOwner.cs");
        Assert.Contains("privileges.Evaluate,", owner, StringComparison.Ordinal);
        Assert.Contains("var installedRuntimeVersion = PreflightAfterStorage();", owner, StringComparison.Ordinal);
        Assert.Contains("RuntimeCapabilities.CanRemoveSandboxPrivileges(installedRuntimeVersion)", owner, StringComparison.Ordinal);
        foreach (var file in new[] { "AppServices.cs", "AppServices.Sandboxes.cs" })
            Assert.Contains("Privileges = provider.GetRequiredService<SandboxPrivileges>()",
                SourceTree.Read(@"src\PodWin.App\" + file), StringComparison.Ordinal);
    }
}
