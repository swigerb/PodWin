using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerMutationViewModelTests
{
    private static readonly RuntimeSession session = new(51, "Dev exact");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly string containerId =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void StartConsentNamesExactTargetAndSessionWithNoFlags()
    {
        var row = Row(state: "exited");

        var prompt = ContainerMutationConsentText.Start(LocalizationTests.English, session, row);

        Assert.Equal("Start container web?", prompt.Content.Title);
        Assert.Equal(["web", containerId[..12], session.Name],
            prompt.Content.Fields.Select(field => field.Value));
        Assert.Contains("without recreating", prompt.Content.Explanation, StringComparison.OrdinalIgnoreCase);
        Assert.False(prompt.ShowForce);
        Assert.False(prompt.ShowRemoveVolumes);
        Assert.Equal("Cancel", prompt.Content.CloseButton);
    }

    [Fact]
    public void DeleteConsentNamesTargetSessionAndRunningStateWithOptionalFlagsOffByDefault()
    {
        var row = Row(state: "running");

        var prompt = ContainerMutationConsentText.Remove(LocalizationTests.English, session, row);

        Assert.Equal("Delete container web?", prompt.Content.Title);
        Assert.Equal(["web", containerId[..12], session.Name, "Yes"],
            prompt.Content.Fields.Select(field => field.Value));
        Assert.Contains("cannot be undone", prompt.Content.Explanation, StringComparison.OrdinalIgnoreCase);
        Assert.True(prompt.ShowForce);
        Assert.True(prompt.ShowRemoveVolumes);
        Assert.Equal(default, new ContainerMutationOptions());
    }

    [Theory]
    [InlineData("managed")]
    [InlineData("unknown-architecture")]
    [InlineData("capability")]
    [InlineData("disconnected")]
    public void AvailabilityExplainsEveryProtectedGatingReason(string gate)
    {
        var model = BuildModel();
        if (gate == "managed")
            model.SetManagedContainerIds([containerId]);
        else if (gate == "unknown-architecture")
            model.SetMutationContext(session, session, capable with { Architecture = RuntimeArchitecture.Unknown });
        else if (gate == "capability")
            model.SetMutationContext(session, session, capable with
            {
                ClientVersion = "3.0.2",
                InstalledRuntimeVersion = "3.0.2"
            });
        else
            model.SetMutationContext(null, session, capable);
        var row = Assert.Single(model.Items);

        Assert.False(model.CanMutate(row, ContainerMutationAction.Delete));
        Assert.NotEmpty(model.MutationUnavailableReason(row, ContainerMutationAction.Delete));
        if (gate == "managed")
            Assert.Contains("Agent Sandboxes", model.MutationUnavailableReason(row, ContainerMutationAction.Delete));
        if (gate == "unknown-architecture")
            Assert.Contains("processor architecture", model.MutationUnavailableReason(row, ContainerMutationAction.Delete));
        if (gate == "capability")
            Assert.Contains("Installed", model.MutationUnavailableReason(row, ContainerMutationAction.Delete));
    }

    [Theory]
    [InlineData(26300)]
    [InlineData(28000)]
    [InlineData(28100)]
    public void Arm64ContainersAreStoppedAndDeletedLikeX64(int build)
    {
        var model = BuildModel();
        var arm64 = capable with { Architecture = RuntimeArchitecture.Arm64, WindowsBuild = build };
        model.SetMutationContext(session, session, arm64);
        var row = Assert.Single(model.Items);

        Assert.True(model.CanMutate(row, ContainerMutationAction.Stop));
        Assert.True(model.CanMutate(row, ContainerMutationAction.Delete));
        Assert.Equal(string.Empty, model.MutationUnavailableReason(row, ContainerMutationAction.Delete));
        var x64 = BuildModel();
        x64.SetMutationContext(session, session, capable with { WindowsBuild = build });
        Assert.Equal(
            x64.MutationUnavailableReasonText(Assert.Single(x64.Items)), model.MutationUnavailableReasonText(row));
    }

    [Theory]
    [InlineData("disconnected", "Connect to the same session that supplied this container inventory.")]
    [InlineData("managed", "Managed in Agent Sandboxes. Use Agent Sandboxes to stop or remove this container.")]
    [InlineData("identity", "The container needs a unique full ID from a current inventory.")]
    public void MutationUnavailableReasonTextReturnsExactDistinctReason(
        string gate,
        string expectedReason)
    {
        var model = new ContainersViewModel(LocalizationTests.English)
        {
            CanRefresh = true
        };
        var row = gate == "identity"
            ? new ContainerSummary("short", "web", "example:latest", "running", "Up", "")
            : Row();
        model.Apply([row], DateTimeOffset.UtcNow);

        if (gate == "disconnected")
            model.SetMutationContext(null, session, capable);
        else if (gate == "managed")
            model.SetManagedContainerIds([containerId]);
        else
            model.SetMutationContext(session, session, capable);

        Assert.Equal(expectedReason, model.MutationUnavailableReasonText(row));
    }

    [Fact]
    public void MutationUnavailableReasonTextIsEmptyForAnExitedContainerWithStartAndDeleteAvailable()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);
        row = new ContainerSummary(
            row.Id, row.Name, row.Image, "exited", row.Status, row.Ports);
        model.Apply([row], DateTimeOffset.UtcNow);

        var reason = model.MutationUnavailableReasonText(row);

        Assert.True(model.CanMutate(row, ContainerMutationAction.Start));
        Assert.True(model.CanMutate(row, ContainerMutationAction.Delete));
        Assert.Equal(string.Empty, reason);
    }

    [Fact]
    public void MutationUnavailableReasonTextIsEmptyWhenAnyLifecycleActionIsAvailable()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);

        Assert.True(model.CanMutate(row, ContainerMutationAction.Stop));
        Assert.True(model.CanMutate(row, ContainerMutationAction.Restart));
        Assert.True(model.CanMutate(row, ContainerMutationAction.Delete));
        Assert.Equal(string.Empty, model.MutationUnavailableReasonText(row));
    }

    [Fact]
    public async Task CancelDoesNotExecuteOrReadAfterConsent()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);
        var executed = 0;
        var reads = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Delete,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(null),
            (_, _, _, _, _, _) =>
            {
                executed++;
                return Task.FromResult(ContainerLifecycleItemStatus.Succeeded);
            },
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory());
            },
            default);

        Assert.False(result);
        Assert.Equal(0, executed);
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task SuccessfulDeletePublishesTheRefreshedFullInventory()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);
        var refreshed = new Inventory(
            [],
            [new ImageSummary("sha256:image", "example:latest", "latest", "1 MB")],
            DateTimeOffset.UtcNow);
        Inventory? published = null;
        var publications = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Delete,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Succeeded),
            _ => Task.FromResult(refreshed),
            default,
            inventory =>
            {
                publications++;
                published = inventory;
            });

        Assert.True(result);
        Assert.Same(refreshed, published);
        Assert.Equal(1, publications);
        Assert.Empty(model.Items);
        var footer = ShellFooterText.Compose(
            new("Connected", "Connected", SessionStatusTone.Success, "", SessionStatusPrimaryAction.None),
            published,
            model.InventoryState,
            LocalizationTests.English);
        Assert.Contains("0 containers", footer, StringComparison.Ordinal);
        Assert.Contains("1 image", footer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshFailureDoesNotPublishAnInventory()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);
        var publications = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Delete,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Succeeded),
            _ => Task.FromException<Inventory>(new IOException("refresh failed")),
            default,
            _ => publications++);

        Assert.False(result);
        Assert.Equal(0, publications);
    }

    [Fact]
    public async Task SessionChangeDuringRefreshDoesNotPublishAnInventory()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);
        var publications = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Delete,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Succeeded),
            _ =>
            {
                model.SetMutationContext(new(52, "Other"), session, capable);
                return Task.FromResult(Inventory());
            },
            default,
            _ => publications++);

        Assert.False(result);
        Assert.Equal(0, publications);
    }

    [Fact]
    public async Task StartCancelDoesNotExecuteOrReadAfterConsent()
    {
        var model = BuildStoppedModel();
        var row = Assert.Single(model.Items);
        var mutations = new List<ContainerMutationAction>();
        var reads = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Start,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(null),
            (_, action, _, _, _, _) =>
            {
                mutations.Add(action);
                return Task.FromResult(ContainerLifecycleItemStatus.Succeeded);
            },
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory());
            },
            default);

        Assert.False(result);
        Assert.Empty(mutations);
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task StartAcceptDispatchesOneStartAndNoRestartThenRefreshes()
    {
        var model = BuildStoppedModel();
        var row = Assert.Single(model.Items);
        var mutations = new List<ContainerMutationAction>();
        var reads = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Start,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (observedSession, action, id, options, context, _) =>
            {
                Assert.Equal(session, observedSession);
                Assert.Equal(containerId, id);
                Assert.Equal(default, options);
                Assert.Equal(capable, context);
                mutations.Add(action);
                return Task.FromResult(ContainerLifecycleItemStatus.Succeeded);
            },
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory());
            },
            default);

        Assert.True(result);
        Assert.Equal([ContainerMutationAction.Start], mutations);
        Assert.DoesNotContain(ContainerMutationAction.Restart, mutations);
        Assert.Equal(1, reads);
        Assert.Equal(new(OutcomeSeverity.Success, "Container started", "Inventory refreshed.", false), model.Outcome.Current);
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("target")]
    [InlineData("managed")]
    public async Task StartRevalidatesSnapshotTargetAndManagedStatusAfterConsent(string change)
    {
        var model = BuildStoppedModel();
        var row = Assert.Single(model.Items);
        var dispatched = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Start,
            (_, _) =>
            {
                if (change == "stale")
                    model.Apply([Row(state: "exited") with { Id = new string('b', 64) }], DateTimeOffset.UtcNow);
                else if (change == "target")
                    model.Apply([Row(state: "running")], DateTimeOffset.UtcNow);
                else
                    model.SetManagedContainerIds([containerId]);
                return Task.FromResult<ContainerMutationOptions?>(new(false, false));
            },
            (_, _, _, _, _, _) =>
            {
                dispatched++;
                return Task.FromResult(ContainerLifecycleItemStatus.Succeeded);
            },
            _ => Task.FromResult(Inventory()),
            default);

        Assert.False(result);
        Assert.Equal(0, dispatched);
        if (change == "managed")
            Assert.Contains("Agent Sandboxes", model.ContainerActionStatus, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ContainerLifecycleItemStatus.Failed, "exited", false, "Container not started")]
    [InlineData(ContainerLifecycleItemStatus.Unknown, "running", false, "Result unknown")]
    [InlineData(ContainerLifecycleItemStatus.Succeeded, "running", true, "Container started")]
    [InlineData(ContainerLifecycleItemStatus.Succeeded, "exited", false, "Container exited after it started")]
    public async Task StartDistinguishesDispatchAndObservedOutcomes(
        ContainerLifecycleItemStatus dispatch,
        string observedState,
        bool success,
        string expectedTitle)
    {
        var model = BuildStoppedModel();
        var row = Assert.Single(model.Items);

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Start,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(dispatch),
            _ => Task.FromResult(new Inventory(
                [Row(state: observedState)], [], DateTimeOffset.UtcNow)),
            default);

        Assert.Equal(success, result);
        Assert.Equal(expectedTitle, model.Outcome.Title);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicated")]
    public async Task SuccessfulStartRequiresExactlyOneRefreshedTarget(string inventory)
    {
        var model = BuildStoppedModel();
        var row = Assert.Single(model.Items);
        var refreshedRows = inventory == "missing"
            ? []
            : new[] { Row(state: "running"), Row(state: "running") };

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Start,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Succeeded),
            _ => Task.FromResult(new Inventory(
                refreshedRows, [], DateTimeOffset.UtcNow)),
            default);

        Assert.False(result);
        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown",
            "PodWin couldn't confirm what happened to web. Check the list before you continue. Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Theory]
    [InlineData(ContainerMutationAction.Start, "exited")]
    [InlineData(ContainerMutationAction.Stop, "running")]
    public async Task FailedDispatchRemainsFailedWhenRefreshAlsoFails(
        ContainerMutationAction action, string state)
    {
        var model = BuildModel(state);
        var row = Assert.Single(model.Items);

        var result = await model.MutateAsync(
            row, action,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Failed),
            _ => Task.FromException<Inventory>(new IOException("refresh failed")),
            default);

        Assert.False(result);
        Assert.Equal(OutcomeSeverity.Error, model.Outcome.Severity);
        Assert.Equal(action == ContainerMutationAction.Start ? "Container not started" : "Container not stopped", model.Outcome.Title);
        Assert.Contains("Inventory refresh failed. Refresh inventory", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStartWithoutAReadIsCheckedByTheNextRead()
    {
        var model = BuildStoppedModel();
        var row = Assert.Single(model.Items);

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Start,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Succeeded),
            _ => Task.FromException<Inventory>(new IOException("refresh failed")),
            default);

        Assert.False(result);
        Assert.Equal(new(OutcomeSeverity.Warning, "Container started. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.False(model.IsStaleNoticeVisible);

        // WSLc accepted the start, but the container had already exited when the list could be read.
        model.Apply([Row(state: "exited")], DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(new(OutcomeSeverity.Warning, "Container exited after it started",
            "PodWin didn't restart or remove it. Inventory refreshed.", false), model.Outcome.Current);
    }

    [Theory]
    [InlineData("running")]
    [InlineData("")]
    [InlineData("paused")]
    [InlineData("created")]
    public void StartIsAvailableOnlyForPositivelyStoppedContainers(string state)
    {
        var model = BuildModel(state);

        var row = Assert.Single(model.Items);

        Assert.False(model.CanMutate(row, ContainerMutationAction.Start));
        Assert.Contains("not positively stopped",
            model.MutationUnavailableReason(row, ContainerMutationAction.Start),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SessionChangeDuringConsentRefusesMutationWithoutDispatch()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);
        var executed = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Restart,
            (_, _) =>
            {
                model.SetMutationContext(new(52, "Other"), session, capable);
                return Task.FromResult<ContainerMutationOptions?>(new(false, false));
            },
            (_, _, _, _, _, _) =>
            {
                executed++;
                return Task.FromResult(ContainerLifecycleItemStatus.Succeeded);
            },
            _ => Task.FromResult(Inventory()),
            default);

        Assert.False(result);
        Assert.Equal(0, executed);
        Assert.Contains("same session", model.ContainerActionStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DeleteForwardsExplicitOptionsAndReReadsInventory()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);
        model.CanRefresh = false;
        ContainerMutationOptions observed = default;
        var reads = 0;

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Delete,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(true, true)),
            (_, action, id, options, capabilities, _) =>
            {
                Assert.Equal(ContainerMutationAction.Delete, action);
                Assert.Equal(containerId, id);
                Assert.Equal(capable, capabilities);
                observed = options;
                return Task.FromResult(ContainerLifecycleItemStatus.Succeeded);
            },
            _ =>
            {
                reads++;
                return Task.FromResult(new Inventory([], [], DateTimeOffset.UtcNow));
            },
            default);

        Assert.True(result);
        Assert.Equal(new(true, true), observed);
        Assert.Equal(1, reads);
        Assert.Empty(model.Items);
        Assert.Equal("Container deleted", model.Outcome.Title);
    }

    [Fact]
    public async Task FailedRefreshNeverTurnsMutationOrInventoryIntoEmptySuccess()
    {
        var model = BuildModel();
        var row = Assert.Single(model.Items);

        var result = await model.MutateAsync(
            row, ContainerMutationAction.Stop,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => throw new IOException("private runtime output"),
            _ => throw new IOException("private refresh output"),
            default);

        Assert.False(result);
        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.Single(model.InventoryItems!);
        Assert.Equal(ContainerInventoryState.Stale, model.InventoryState);
        Assert.DoesNotContain("private", model.Outcome.Message, StringComparison.Ordinal);
    }

    private static ContainersViewModel BuildStoppedModel() => BuildModel("exited");

    private static ContainersViewModel BuildModel(string state = "running")
    {
        var model = new ContainersViewModel(LocalizationTests.English)
        {
            CanRefresh = true
        };
        model.Apply([Row(state)], DateTimeOffset.UtcNow);
        model.SetMutationContext(session, session, capable);
        return model;
    }

    private static ContainerSummary Row(string state = "running") =>
        new(containerId, "web", "example:latest", state, "Up", "");

    private static Inventory Inventory() =>
        new([Row()], [], DateTimeOffset.UtcNow);
}
