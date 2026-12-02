using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class VolumeMutationTests
{
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.0.3", "3.0.3", "3.0.3", 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeCapabilityContext unavailable = capable with { ClientVersion = "2.9.9" };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void RemoveReferenceCountBoundaryIsFailClosed(int count)
    {
        var plan = VolumeMutationPlanner.CreateRemovePlan(Inventory(("data", count)), ["data"], capable);

        Assert.Equal(count == 0, plan.IsExecutable);
        Assert.Equal(new VolumeMutationPreviewItem("data", count), Assert.Single(plan.Preview));
        if (count == 0)
            Assert.Empty(plan.BlockedReasons);
        else
        {
            var block = Assert.Single(plan.BlockedReasons);
            Assert.Equal(VolumeMutationBlockCode.InUse, block.Code);
            Assert.Equal("data", block.VolumeName);
        }
    }

    [Fact]
    public void ExecutablePlansPreserveKindSessionAndOrderedPreview()
    {
        var inventory = Inventory(("z", 0), ("A", 0), ("a", 0));
        var remove = VolumeMutationPlanner.CreateRemovePlan(inventory, ["z"], capable);
        Assert.True(remove.IsExecutable);
        Assert.Equal(VolumeMutationKind.Remove, remove.Kind);
        Assert.Equal(session, remove.Session);
        Assert.Equal(new VolumeMutationPreviewItem("z", 0), Assert.Single(remove.Preview));
        Assert.Empty(remove.BlockedReasons);

        var prune = VolumeMutationPlanner.CreatePrunePreview(inventory, capable);
        Assert.True(prune.IsExecutable);
        Assert.Equal(VolumeMutationKind.Prune, prune.Kind);
        Assert.Equal(session, prune.Session);
        Assert.Equal(
            [new VolumeMutationPreviewItem("A", 0), new("a", 0), new("z", 0)],
            prune.Preview);
        Assert.Empty(prune.BlockedReasons);
    }

    [Fact]
    public void RemoveKeepsCaseVariantNamesDistinctAndExact()
    {
        var plan = VolumeMutationPlanner.CreateRemovePlan(
            Inventory(("z", 0), ("A", 0), ("a", 0)), ["A", "a"], capable);

        Assert.True(plan.IsExecutable);
        Assert.Equal(["A", "a"], plan.Preview.Select(item => item.Name));
    }

    [Fact]
    public void PlannerCapabilityGateBlocksRemoveAndPruneWithDistinctReasons()
    {
        var inventory = Inventory(("free", 0));
        var remove = VolumeMutationPlanner.CreateRemovePlan(inventory, ["free"], unavailable);
        var prune = VolumeMutationPlanner.CreatePrunePreview(inventory, unavailable);

        foreach (var plan in new[] { remove, prune })
        {
            Assert.False(plan.IsExecutable);
            var block = Assert.Single(plan.BlockedReasons);
            Assert.Equal(VolumeMutationBlockCode.CapabilityUnavailable, block.Code);
            Assert.False(string.IsNullOrWhiteSpace(block.Message));
            Assert.Equal(plan.BlockedReasons.Count,
                plan.BlockedReasons.Select(reason => reason.Message).Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(new VolumeMutationPreviewItem("free", 0), Assert.Single(plan.Preview));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("-f")]
    [InlineData("--all")]
    [InlineData("-")]
    [InlineData("a\nb")]
    [InlineData("a\0b")]
    public void BuilderRejectsUnsafeVolumeNameDirectly(string name) =>
        Assert.ThrowsAny<ArgumentException>(() => VolumeMutationCommandBuilder.BuildRemove(session, name, capable));

    [Theory]
    [InlineData(7, "")]
    [InlineData(7, " ")]
    [InlineData(7, "-session")]
    [InlineData(7, "a\nb")]
    [InlineData(-1, "valid")]
    public void BuilderRejectsInvalidSessionDirectly(int id, string name) =>
        Assert.ThrowsAny<ArgumentException>(() =>
            VolumeMutationCommandBuilder.BuildRemove(new RuntimeSession(id, name), "data", capable));

    [Fact]
    public void BuilderPreservesSpecialSessionNameAsOneArgument()
    {
        var special = new RuntimeSession(7, "Dev \"quoted\" & Test");
        var arguments = VolumeMutationCommandBuilder.BuildRemove(special, "data", capable);
        Assert.Equal(5, arguments.Count);
        Assert.Equal("--session", arguments[0]);
        Assert.Equal(special.Name, arguments[1]);
        Assert.Equal("volume", arguments[2]);
        Assert.Equal("remove", arguments[3]);
        Assert.Equal("data", arguments[4]);
    }

    [Theory]
    [InlineData("session")]
    [InlineData("negative")]
    [InlineData("duplicate")]
    [InlineData("empty")]
    public void PlannerRejectsInvalidInventoryOrEmptySelection(string scenario)
    {
        var inventory = scenario switch
        {
            "session" => Inventory(("data", 0)) with { Session = new RuntimeSession(-1, "invalid") },
            "negative" => Inventory(("data", -1)),
            "duplicate" => Inventory(("data", 0), ("data", 0)),
            _ => Inventory(("data", 0))
        };
        if (scenario == "empty")
            Assert.Throws<ArgumentException>(() => VolumeMutationPlanner.CreateRemovePlan(inventory, [], capable));
        else
        {
            Assert.Throws<ArgumentException>(() =>
                VolumeMutationPlanner.CreateRemovePlan(inventory, ["data"], capable));
            Assert.Throws<ArgumentException>(() => VolumeMutationPlanner.CreatePrunePreview(inventory, capable));
        }
    }

    [Fact]
    public void EmptyPrunePreviewIsNotExecutable()
    {
        Assert.False(VolumeMutationPlanner.CreatePrunePreview(Inventory(), capable).IsExecutable);
        Assert.False(VolumeMutationPlanner.CreatePrunePreview(Inventory(("used", 1)), capable).IsExecutable);
    }

    [Fact]
    public void RuntimeArchitectureDocumentsVolumeExecutorStatusAndSessionLimit()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "docs", "runtime-architecture.rst")))
            directory = directory.Parent;

        var repositoryRoot = directory ?? throw new DirectoryNotFoundException(
            "Could not locate docs/runtime-architecture.rst.");
        var document = File.ReadAllText(Path.Combine(repositoryRoot.FullName, "docs", "runtime-architecture.rst"));
        var normalizedDocument = string.Join(
            " ", document.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        Assert.Contains("Volume removal and prune execution (Core only)", normalizedDocument, StringComparison.Ordinal);
        Assert.Contains("same-name session recreation cannot be distinguished",
            normalizedDocument, StringComparison.Ordinal);
    }

    [Fact]
    public void PruneRejectsIncompleteUsageEvenWhenCountsAreKnown()
    {
        var inventory = Inventory(("free", 0)) with { UsageUnavailableReason = "incomplete" };
        var plan = VolumeMutationPlanner.CreatePrunePreview(inventory, capable);
        Assert.False(plan.IsExecutable);
        Assert.Equal(VolumeMutationKind.Prune, plan.Kind);
        Assert.Equal(session, plan.Session);
        Assert.Empty(plan.Preview);
        Assert.Equal(VolumeMutationBlockCode.UsageUnavailable, Assert.Single(plan.BlockedReasons).Code);
    }

    [Fact]
    public void RemovePreviewBlocksVolumesReferencedByStoppedContainers()
    {
        var plan = VolumeMutationPlanner.CreateRemovePlan(Inventory(("used", 2)), ["used"], capable);

        Assert.False(plan.IsExecutable);
        Assert.Equal(session, plan.Session);
        var block = Assert.Single(plan.BlockedReasons);
        Assert.Equal(VolumeMutationBlockCode.InUse, block.Code);
        Assert.Equal("used", block.VolumeName);
        Assert.Contains("2", block.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RemovePreviewBlocksUnknownOrUnavailableUsage()
    {
        var unknown = VolumeMutationPlanner.CreateRemovePlan(Inventory(("unknown", null)), ["unknown"], capable);
        Assert.False(unknown.IsExecutable);
        Assert.Equal(VolumeMutationBlockCode.UsageUnknown, Assert.Single(unknown.BlockedReasons).Code);

        var unavailable = VolumeMutationPlanner.CreateRemovePlan(
            Inventory(("free", 0)) with { UsageUnavailableReason = "" }, ["free"], capable);
        Assert.False(unavailable.IsExecutable);
        Assert.Equal(VolumeMutationBlockCode.UsageUnavailable, Assert.Single(unavailable.BlockedReasons).Code);
    }

    [Fact]
    public void PrunePreviewIncludesOnlyZeroReferenceVolumesAndFailsClosedOnUnknownUsage()
    {
        var plan = VolumeMutationPlanner.CreatePrunePreview(
            Inventory(("used", 1), ("free-b", 0), ("free-a", 0)), capable);
        Assert.Equal(["free-a", "free-b"], plan.Preview.Select(item => item.Name));
        Assert.All(plan.Preview, item => Assert.Equal(0, item.ReferencingContainerCount));

        var unknown = VolumeMutationPlanner.CreatePrunePreview(
            Inventory(("free", 0), ("unknown", null)), capable);
        Assert.Equal(session, unknown.Session);
        Assert.Empty(unknown.Preview);
        Assert.Equal(VolumeMutationBlockCode.UsageUnknown, Assert.Single(unknown.BlockedReasons).Code);
    }

    [Fact]
    public void RemoveNamesMustBeExactUniqueAndSafe()
    {
        var inventory = Inventory(("alpha", 0), ("beta", 0));
        Assert.Throws<ArgumentException>(() =>
            VolumeMutationPlanner.CreateRemovePlan(inventory, [""], capable));
        Assert.Throws<ArgumentException>(() =>
            VolumeMutationPlanner.CreateRemovePlan(inventory, [" "], capable));
        Assert.Throws<ArgumentException>(() =>
            VolumeMutationPlanner.CreateRemovePlan(inventory, ["--force"], capable));
        Assert.Throws<ArgumentException>(() =>
            VolumeMutationPlanner.CreateRemovePlan(inventory, ["alpha", "alpha"], capable));
        Assert.Throws<ArgumentException>(() =>
            VolumeMutationPlanner.CreateRemovePlan(inventory, ["missing"], capable));
    }

    [Fact]
    public void CommandBuilderUsesPinnedExactSessionSyntaxAndCapabilityGate()
    {
        Assert.Equal(
            ["--session", "Dev & Test", "volume", "remove", "db-data"],
            VolumeMutationCommandBuilder.BuildRemove(session, "db-data", capable));
        Assert.Throws<NotSupportedException>(() =>
            VolumeMutationCommandBuilder.BuildRemove(session, "db-data", unavailable));
    }

    [Fact]
    public void Patch5QualifiedBuildReachesPlannerAndBuilderWithoutForce()
    {
        var context = capable with
        {
            ClientVersion = "3.0.5", WindowsBuild = 26200, Channel = RuntimeChannel.Store
        };
        var plan = VolumeMutationPlanner.CreateRemovePlan(Inventory(("db-data", 0)), ["db-data"], context);

        Assert.True(plan.IsExecutable);
        Assert.Equal(
            ["--session", "Dev & Test", "volume", "remove", "db-data"],
            VolumeMutationCommandBuilder.BuildRemove(session, "db-data", context));
    }

    [Fact]
    public void Patch5UnreviewedBuildBlocksPlannerAndBuilder()
    {
        var context = capable with { ClientVersion = "3.0.5", WindowsBuild = 22631 };
        var plan = VolumeMutationPlanner.CreateRemovePlan(Inventory(("db-data", 0)), ["db-data"], context);
        const string reason =
            "WSLc 3.0.5 volume removal is unverified on this OS build; only builds 26100, 26200 and 26300 have reviewed evidence.";

        Assert.False(plan.IsExecutable);
        Assert.Contains(plan.BlockedReasons, block => block.Message == reason);
        var error = Assert.Throws<NotSupportedException>(() =>
            VolumeMutationCommandBuilder.BuildRemove(session, "db-data", context));
        Assert.Equal(reason, error.Message);
    }

    private static VolumeInventory Inventory(params (string Name, int? References)[] entries) =>
        new(session, entries.Select(entry => new VolumeInventoryItem(new VolumeSummary
        {
            Availability = "available",
            Driver = "local",
            Group = "",
            Labels = "",
            Links = "",
            Mountpoint = "",
            Name = entry.Name,
            Scope = "local",
            Size = "",
            Status = ""
        }, entry.References)).ToArray(), DateTimeOffset.UtcNow, null);
}
