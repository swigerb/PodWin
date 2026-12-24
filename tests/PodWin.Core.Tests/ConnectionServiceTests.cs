using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ConnectionServiceTests
{
    private static readonly RuntimeSession session = new(4, "private-session");
    private static readonly RuntimeSession replacement = new(5, "replacement");
    private const string discovery =
        """{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":4,"Name":"private-session"}]}}""";
    private const string switchDiscovery =
        """{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":4,"Name":"private-session"},{"ID":5,"Name":"replacement"}]}}""";
    private static readonly ContainerSummary container = new("full-id", "web", "image", "running", "Up", "");

    [Fact]
    public async Task ContainerStartDispatchesExactlyOneStartAndNoRestart()
    {
        var runner = new FakeRunner(discovery);
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), new FakeRuntimePrerequisites());
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        var context = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        var id = new string('a', 64);

        var result = await service.MutateContainerAsync(
            session, ContainerMutationAction.Start, id, default, context, default);

        Assert.Equal(ContainerLifecycleItemStatus.Succeeded, result);
        Assert.Equal(
            [
                ["info", "--format", "json"],
                ["--session", session.Name, "container", "start", id]
            ],
            runner.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InventoryChecksPrerequisitesAfterConsentAndFailsClosed(bool accepted)
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites
        {
            Report = new([new(PrerequisiteFailure.PlatformMissing)])
        };
        var service = new ConnectionService(new(runner),
            new FakeDialogs((_, _) => Task.FromResult(accepted)), prerequisites);
        if (accepted)
        {
            await Assert.ThrowsAsync<RuntimePrerequisiteException>(() => service.ConnectAsync(session, default));
            Assert.Equal(RuntimeOperation.Inventory, Assert.Single(prerequisites.Calls));
        }
        else
        {
            Assert.Null(await service.ConnectAsync(session, default));
            Assert.Empty(prerequisites.Calls);
        }
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConsentCompletesBeforeAnyRuntimeRead(bool accepted)
    {
        var consent = new TaskCompletionSource<bool>();
        var dialogs = new FakeDialogs((selected, _) =>
        {
            Assert.Same(session, selected);
            return consent.Task;
        });
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var pending = new ConnectionService(new(runner), dialogs, prerequisites).ConnectAsync(session, CancellationToken.None);
        Assert.False(pending.IsCompleted);
        Assert.Empty(runner.Calls);
        Assert.Empty(prerequisites.Calls);

        consent.SetResult(accepted);
        var snapshot = await pending;

        Assert.Equal(1, dialogs.Calls);
        if (!accepted)
        {
            Assert.Null(snapshot);
            Assert.Empty(runner.Calls);
            Assert.Empty(prerequisites.Calls);
            return;
        }
        Assert.NotNull(snapshot);
        Assert.Empty(snapshot.Containers);
        Assert.Empty(snapshot.Images);
        Assert.Equal(3, runner.Calls.Count);
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"], runner.Calls[1]);
        Assert.Equal(["--session", session.Name, "image", "list", "--all", "--no-trunc", "--format", "json"], runner.Calls[2]);
        Assert.Equal(RuntimeOperation.Inventory, Assert.Single(prerequisites.Calls));
    }

    [Fact]
    public async Task AcceptedSwitchInvalidatesThePreviousConnectionBeforePrerequisites()
    {
        var switching = false;
        ConnectionService service = null!;
        var prerequisites = new ObservingPrerequisites(async operation =>
        {
            if (switching)
            {
                Assert.Equal(RuntimeOperation.Inventory, operation);
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => service.RefreshAsync(session, default));
            }
        });
        var runner = new FakeRunner(switchDiscovery);
        var dialogs = new FakeDialogs((_, _) => Task.FromResult(true));
        service = new ConnectionService(new(runner), dialogs, prerequisites);

        Assert.NotNull(await service.ConnectAsync(session, default));
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        switching = true;

        Assert.NotNull(await service.ConnectAsync(replacement, default));

        Assert.Equal(2, dialogs.Calls);
        Assert.Equal(RuntimeOperation.Inventory, Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", replacement.Name], runner.Calls[1].Take(2));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RefreshAsync(session, default));
    }

    [Fact]
    public async Task DeclinedSwitchKeepsThePreviousConnectionWithoutRuntimeReads()
    {
        var consentCount = 0;
        var runner = new FakeRunner(switchDiscovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var dialogs = new FakeDialogs((_, _) =>
            Task.FromResult(consentCount++ == 0));
        var service = new ConnectionService(new(runner), dialogs, prerequisites);
        Assert.NotNull(await service.ConnectAsync(session, default));
        runner.Calls.Clear();
        prerequisites.Calls.Clear();

        Assert.Null(await service.ConnectAsync(replacement, default));

        Assert.Empty(runner.Calls);
        Assert.Empty(prerequisites.Calls);
        Assert.Equal(2, dialogs.Calls);
        Assert.NotNull(await service.RefreshAsync(session, default));
        Assert.Equal(3, runner.Calls.Count);
        Assert.Equal(RuntimeOperation.Inventory, Assert.Single(prerequisites.Calls));
    }

    public static TheoryData<RuntimeOperation, PrerequisiteFailure> BlockedReads
    {
        get
        {
            var cases = new TheoryData<RuntimeOperation, PrerequisiteFailure>();
            foreach (var operation in new[] { RuntimeOperation.Inventory, RuntimeOperation.Logs })
                foreach (var failure in Enum.GetValues<PrerequisiteFailure>())
                    cases.Add(operation, failure);
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(BlockedReads))]
    public async Task ConnectedReadsRecheckPrerequisitesBeforeDiscoveryAndCanRetry(
        RuntimeOperation operation, PrerequisiteFailure failure)
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var dialogs = new FakeDialogs((_, _) => Task.FromResult(true));
        var service = new ConnectionService(new(runner), dialogs, prerequisites);
        Assert.NotNull(await service.ConnectAsync(session, default));
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        prerequisites.Report = new([new(failure)]);

        var error = await Assert.ThrowsAsync<RuntimePrerequisiteException>(() => ReadAsync(service, session, operation));

        Assert.Same(prerequisites.Report, error.Report);
        Assert.Empty(runner.Calls);
        Assert.Equal(operation, Assert.Single(prerequisites.Calls));
        prerequisites.Report = new([]);
        await ReadAsync(service, session, operation);
        Assert.Equal(1, dialogs.Calls);
        Assert.Equal([operation, operation], prerequisites.Calls);
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        if (operation == RuntimeOperation.Logs)
        {
            Assert.Equal(2, runner.Calls.Count);
            Assert.Equal(["--session", session.Name, "container", "logs", "--tail", "200", "--timestamps", container.Id],
                runner.Calls[1]);
        }
        else
        {
            Assert.Equal(3, runner.Calls.Count);
            Assert.Equal(["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
                runner.Calls[1]);
            Assert.Equal(["--session", session.Name, "image", "list", "--all", "--no-trunc", "--format", "json"],
                runner.Calls[2]);
        }
    }

    [Theory]
    [InlineData(RuntimeOperation.Inventory)]
    [InlineData(RuntimeOperation.Logs)]
    public async Task ConnectedReadsRequireExactConsentedSessionAndRevalidateIdentity(RuntimeOperation operation)
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync(service, session, operation));
        Assert.Empty(prerequisites.Calls);
        Assert.Empty(runner.Calls);
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReadAsync(service, session with { Id = 5 }, operation));
        Assert.Empty(prerequisites.Calls);
        Assert.Empty(runner.Calls);

        runner.Environment = discovery.Replace("\"ID\":4", "\"ID\":5", StringComparison.Ordinal);
        await Assert.ThrowsAsync<IOException>(() => ReadAsync(service, session, operation));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));

        service.Disconnect();
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync(service, session, operation));
        Assert.Empty(prerequisites.Calls);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task InspectUsesTheExactConnectedSessionAndContainerIdentity()
    {
        var inspect = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"));
        var runner = new FakeRunner(discovery) { InspectOutput = inspect };
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        var target = new ContainerSummary("synthetic-container", "web", "image", "running", "Up", "");

        var result = await service.ReadInspectJsonAsync(session, target, default);

        Assert.Equal(inspect, result);
        Assert.Equal(RuntimeOperation.Inspect, Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", session.Name, "container", "inspect", "--format", "json", target.Id], runner.Calls[1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ReadInspectJsonAsync(session with { Id = 5 }, target, default));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            service.ReadInspectJsonAsync(session, target with { Id = "--all" }, default));
        Assert.Equal(3, runner.Calls.Count);
        Assert.Equal(["info", "--format", "json"], runner.Calls[2]);
    }

    [Fact]
    public async Task InspectByFullIdReadsOnlyThatContainerOfTheExactConnectedSession()
    {
        var inspect = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"));
        var runner = new FakeRunner(discovery) { InspectOutput = inspect };
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();

        var result = await service.ReadInspectJsonAsync(session, "synthetic-container", default);

        Assert.Equal(inspect, result);
        Assert.Equal(RuntimeOperation.Inspect, Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(
            ["--session", session.Name, "container", "inspect", "--format", "json", "synthetic-container"], runner.Calls[1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ReadInspectJsonAsync(session with { Id = 5 }, "synthetic-container", default));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => service.ReadInspectJsonAsync(session, "--all", default));
        Assert.Equal(3, runner.Calls.Count);
    }

    [Fact]
    public async Task TheGenerationChangesWithEveryConnectAndDisconnectAndNeverReturnsToAnOldValue()
    {
        var service = new ConnectionService(
            new(new FakeRunner(discovery)), new FakeDialogs((_, _) => Task.FromResult(true)), new FakeRuntimePrerequisites());
        var start = service.Generation;

        await service.ConnectAsync(session, default);
        var connected = service.Generation;
        service.Disconnect();
        var disconnected = service.Generation;
        await service.ConnectAsync(session, default);
        var reconnected = service.Generation;

        Assert.True(connected > start && disconnected > connected && reconnected > disconnected);
    }

    [Fact]
    public async Task RemoveImagesChecksTheImageRemovePrerequisiteGate()
    {
        var imageId =
            "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        var runner = new FakeRunner(discovery)
        {
            ImageListOutput =
                $$"""{"ID":"{{imageId}}","Repository":"<none>","Tag":"<none>","Size":"1 MB"}"""
        };
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner),
            new FakeDialogs((_, _) => Task.FromResult(true)),
            prerequisites);
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        var inventory = new Inventory(
            [],
            [new(imageId, "<none>", "<none>", "1 MB")],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreateRemovePlan(
            inventory, [inventory.Images[0].Id]);
        var capabilities = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        await service.RemoveImagesAsync(session, plan, capabilities, default);

        Assert.Equal(RuntimeOperation.ImageRemove, Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", session.Name, "image", "remove", inventory.Images[0].Id, "--no-prune"],
            runner.Calls[3]);
    }

    [Fact]
    public async Task RemoveImagesForwardsCallerCancellationToClientAndRunner()
    {
        var imageId =
            "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        var runner = new FakeRunner(discovery)
        {
            ImageListOutput =
                $$"""{"ID":"{{imageId}}","Repository":"<none>","Tag":"<none>","Size":"1 MB"}"""
        };
        var service = new ConnectionService(
            new(runner),
            new FakeDialogs((_, _) => Task.FromResult(true)),
            new FakeRuntimePrerequisites());
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        runner.ReceivedTokens.Clear();
        var inventory = new Inventory(
            [],
            [new(imageId, "<none>", "<none>", "1 MB")],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [imageId]);
        using var cancellation = new CancellationTokenSource();
        var callerToken = cancellation.Token;
        var capabilities = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        await service.RemoveImagesAsync(session, plan, capabilities, callerToken);

        var removeCallIndex = runner.Calls.FindIndex(call =>
            call.Contains("remove", StringComparer.Ordinal));
        Assert.True(removeCallIndex >= 0);
        Assert.Equal(callerToken, runner.ReceivedTokens[removeCallIndex]);
    }

    [Fact]
    public async Task PreCanceledRemoveImagesNeverDispatches()
    {
        var imageId =
            "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        var runner = new FakeRunner(discovery);
        var service = new ConnectionService(
            new(runner),
            new FakeDialogs((_, _) => Task.FromResult(true)),
            new FakeRuntimePrerequisites());
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        var inventory = new Inventory(
            [],
            [new(imageId, "<none>", "<none>", "1 MB")],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [imageId]);
        var capabilities = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.RemoveImagesAsync(session, plan, capabilities, cancellation.Token));

        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task InspectRediscoversExactSessionBeforeDispatchAndRejectsReplacement()
    {
        var inspect = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Fixtures", "container-inspect-3.0.5-26300.json"));
        var runner = new FakeRunner(discovery) { InspectOutput = inspect };
        var service = new ConnectionService(new(runner), new FakeDialogs((_, _) => Task.FromResult(true)),
            new FakeRuntimePrerequisites());
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        var target = new ContainerSummary(
            "dd33caa20186d24694124111f51d37f9954d965a3954635d6572bc5678d63286",
            "web", "image", "running", "Up", "");

        Assert.Equal(inspect, await service.ReadInspectJsonAsync(session, target, default));
        Assert.Collection(runner.Calls,
            call => Assert.Equal(["info", "--format", "json"], call),
            call => Assert.Equal(
                ["--session", session.Name, "container", "inspect", "--format", "json", target.Id], call));

        runner.Calls.Clear();
        runner.Environment = discovery.Replace("\"ID\":4", "\"ID\":5", StringComparison.Ordinal);

        await Assert.ThrowsAsync<IOException>(() =>
            service.ReadInspectJsonAsync(session, target, default));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
    }

    [Fact]
    public async Task InspectPrerequisiteFailureNeverDispatchesTheCliRead()
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(new(runner), new FakeDialogs((_, _) => Task.FromResult(true)),
            prerequisites);
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        prerequisites.Report = new([new(PrerequisiteFailure.Configuration)]);

        await Assert.ThrowsAsync<RuntimePrerequisiteException>(() =>
            service.ReadInspectJsonAsync(session, container, default));

        Assert.Equal(RuntimeOperation.Inspect, Assert.Single(prerequisites.Calls));
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisconnectDuringDiscoveryPreventsInspectEvenAfterSameSessionReconnect(bool reconnect)
    {
        var runner = new FakeRunner(discovery);
        var service = new ConnectionService(new(runner), new FakeDialogs((_, _) => Task.FromResult(true)),
            new FakeRuntimePrerequisites());
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        var pendingDiscovery = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.PendingDiscovery = pendingDiscovery;

        var inspect = service.ReadInspectJsonAsync(session, container, default);
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));

        service.Disconnect();
        if (reconnect)
        {
            runner.PendingDiscovery = null;
            await service.ConnectAsync(session, default);
        }

        pendingDiscovery.SetResult(new(0, discovery, ""));

        await Assert.ThrowsAsync<InvalidOperationException>(() => inspect);
        Assert.DoesNotContain(runner.Calls, arguments => arguments.Contains("inspect", StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(RuntimeOperation.Inventory)]
    [InlineData(RuntimeOperation.Logs)]
    public async Task ConnectedReadFailuresNeverReturnEmptySuccess(RuntimeOperation operation)
    {
        var runner = new FakeRunner(discovery);
        var service = new ConnectionService(new(runner), new FakeDialogs((_, _) => Task.FromResult(true)),
            new FakeRuntimePrerequisites());
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        runner.FailInventory = true;

        var error = await Assert.ThrowsAsync<WslcCommandException>(() => ReadAsync(service, session, operation));

        Assert.Equal(1, error.ExitCode);
        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", session.Name], runner.Calls[1].Take(2));
    }

    private static Task ReadAsync(ConnectionService service, RuntimeSession target, RuntimeOperation operation) =>
        operation == RuntimeOperation.Logs
            ? service.ReadLogsAsync(target, container, default)
            : service.RefreshAsync(target, default);

    [Theory]
    [InlineData("3.0.3", 5, "private-session")]
    [InlineData("3.0.3", 4, "replacement")]
    [InlineData("3.0.2", 4, "private-session")]
    public async Task ChangedSessionOrUnsupportedRuntimeBlocksInventory(string version, int id, string name)
    {
        var changed = $$$"""{"Client":{"Version":"{{{version}}}"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":{{{id}}},"Name":"{{{name}}}"}]}}""";
        var runner = new FakeRunner(changed);
        var service = new ConnectionService(new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), new FakeRuntimePrerequisites());

        await Assert.ThrowsAsync<IOException>(() => service.ConnectAsync(session, CancellationToken.None));

        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationNeverBecomesConnectionEvenIfDialogAccepts(bool cancelBeforeDialog)
    {
        using var cancellation = new CancellationTokenSource();
        var runner = new FakeRunner(discovery);
        var dialogs = new FakeDialogs((_, token) =>
        {
            Assert.Equal(cancellation.Token, token);
            cancellation.Cancel();
            return Task.FromResult(true);
        });
        if (cancelBeforeDialog)
            cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ConnectionService(new(runner), dialogs, new FakeRuntimePrerequisites()).ConnectAsync(session, cancellation.Token));

        Assert.Equal(cancelBeforeDialog ? 0 : 1, dialogs.Calls);
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DialogOrInventoryFailurePropagatesInsteadOfReturningEmptySuccess(bool dialogFails)
    {
        var runner = new FakeRunner(discovery) { FailInventory = true };
        var dialogs = new FakeDialogs((_, _) => dialogFails
            ? Task.FromException<bool>(new IOException("Dialog unavailable."))
            : Task.FromResult(true));

        await Assert.ThrowsAnyAsync<IOException>(() =>
            new ConnectionService(new(runner), dialogs, new FakeRuntimePrerequisites()).ConnectAsync(session, CancellationToken.None));

        Assert.Equal(1, dialogs.Calls);
        Assert.Equal(dialogFails ? 0 : 2, runner.Calls.Count);
    }

    [Fact]
    public async Task VolumeReadsRequireAConnectionAndTheInventoryOrInspectGate()
    {
        var runner = new FakeRunner(discovery)
        {
            InspectOutput = File.ReadAllText(Path.Combine(
                AppContext.BaseDirectory, "Fixtures", "volume-inspect.json"))
        };
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        var volume = new VolumeSummary
        {
            Availability = "N/A", Driver = "local", Group = "N/A", Labels = "",
            Links = "N/A", Mountpoint = "/data", Name = "synthetic-volume",
            Scope = "local", Size = "N/A", Status = "N/A"
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ReadVolumesAsync(session, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ReadVolumeInspectAsync(session, volume, default));
        Assert.Empty(prerequisites.Calls);
        Assert.Empty(runner.Calls);

        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();

        Assert.Empty(await service.ReadVolumesAsync(session, default));
        Assert.Equal(RuntimeOperation.Inventory, Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", session.Name, "volume", "list", "--format", "json"],
            runner.Calls[1]);

        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        var inspected = await service.ReadVolumeInspectAsync(session, volume, default);
        Assert.Equal(volume.Name, inspected.Name);
        Assert.Equal(RuntimeOperation.Inspect, Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", session.Name, "volume", "inspect", "--format", "json", volume.Name],
            runner.Calls[1]);
    }

    [Theory]
    [InlineData(RuntimeOperation.Inventory)]
    [InlineData(RuntimeOperation.Inspect)]
    public async Task BlockedVolumeReadNeverReachesDiscoveryOrVolumeCommands(RuntimeOperation operation)
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        prerequisites.Report = new([new(PrerequisiteFailure.Configuration)]);
        var volume = new VolumeSummary
        {
            Availability = "N/A", Driver = "local", Group = "N/A", Labels = "",
            Links = "N/A", Mountpoint = "/data", Name = "synthetic-volume",
            Scope = "local", Size = "N/A", Status = "N/A"
        };

        await Assert.ThrowsAsync<RuntimePrerequisiteException>(() =>
            operation == RuntimeOperation.Inventory
                ? service.ReadVolumesAsync(session, default)
                : service.ReadVolumeInspectAsync(session, volume, default));

        Assert.Equal(operation, Assert.Single(prerequisites.Calls));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task VolumeRemoveRejectsRecreatedSameNameSessionBeforeAnyMutationReadOrRemoval()
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        var context = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        var volume = new VolumeSummary
        {
            Availability = "N/A", Driver = "local", Group = "N/A", Labels = "",
            Links = "N/A", Mountpoint = "/data", Name = "data", Scope = "local",
            Size = "1 GB", Status = "N/A"
        };
        var inventory = new VolumeInventory(
            session, [new(volume, 0)], DateTimeOffset.UtcNow, null);
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, [volume.Name], context);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        runner.Environment = discovery.Replace("\"ID\":4", "\"ID\":5", StringComparison.Ordinal);

        var stopped = await Assert.ThrowsAsync<CommandNotStartedException>(() => service.RemoveVolumeAsync(
            plan, new(session, [volume.Name]), context, default));

        Assert.Equal(CommandNotStartedReason.Session, stopped.Reason);
        Assert.Equal(RuntimeOperation.VolumeRemove, Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
        Assert.DoesNotContain(runner.Calls, call =>
            call.Contains("remove", StringComparer.Ordinal));
    }

    [Fact]
    public async Task NetworkRemoveRejectsRecreatedSameNameSessionBeforeAnyMutationReadOrRemoval()
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        var context = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        var id = new string('a', 64);
        var inspect = new NetworkInspect
        {
            Id = id, Name = "data", Created = "", Driver = "bridge", Scope = "local",
            EnableIPv4 = true, EnableIPv6 = false, Internal = false, Attachable = false,
            Ingress = false, ConfigOnly = false, ConfigFrom = new() { Network = "" },
            IPAM = new() { Driver = "default", Options = [] }, Options = [], Labels = [],
            Containers = [], Status = JsonSerializer.SerializeToElement(new { })
        };
        var plan = NetworkMutationPlanner.CreateRemovePlan(
            new(session, [new(inspect, 0)]), id, context);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        runner.Environment = discovery.Replace("\"ID\":4", "\"ID\":5", StringComparison.Ordinal);

        var stopped = await Assert.ThrowsAsync<CommandNotStartedException>(() => service.RemoveNetworkAsync(
            plan, new(session, id), context, default));

        Assert.Equal(CommandNotStartedReason.Session, stopped.Reason);
        Assert.Equal(RuntimeOperation.NetworkRemove, Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
        Assert.DoesNotContain(runner.Calls, call =>
            call.Contains("remove", StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(ContainerMutationAction.Start)]
    [InlineData(ContainerMutationAction.Stop)]
    [InlineData(ContainerMutationAction.Restart)]
    [InlineData(ContainerMutationAction.Delete)]
    public async Task ContainerMutationRejectsRecreatedSameNameSessionBeforeDispatch(
        ContainerMutationAction action)
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        var context = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        var id = new string('a', 64);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        runner.Environment = discovery.Replace("\"ID\":4", "\"ID\":5", StringComparison.Ordinal);

        await Assert.ThrowsAsync<IOException>(() => service.MutateContainerAsync(
            session, action, id, new(true, true), context, default));

        Assert.Equal(
            RuntimeOperation.ContainerCreateStartStopDelete,
            Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
        Assert.DoesNotContain(runner.Calls, call =>
            call.Contains("start", StringComparer.Ordinal));
        Assert.DoesNotContain(runner.Calls, call =>
            call.Contains("stop", StringComparer.Ordinal));
        Assert.DoesNotContain(runner.Calls, call =>
            call.Contains("restart", StringComparer.Ordinal));
        Assert.DoesNotContain(runner.Calls, call =>
            call.Contains("rm", StringComparer.Ordinal));
    }

    // ---- a change that a check stops before its command ----

    private static readonly RuntimeCapabilityContext creating = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static readonly string[] changeNames =
        ["create volume", "create network", "connect", "disconnect", "delete volume", "delete network"];

    public static TheoryData<string> Changes
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var change in changeNames)
                data.Add(change);
            return data;
        }
    }

    public static TheoryData<string, CommandNotStartedReason> FailedChecks
    {
        get
        {
            var data = new TheoryData<string, CommandNotStartedReason>();
            foreach (var change in changeNames)
                foreach (var reason in new[]
                         { CommandNotStartedReason.Requirements, CommandNotStartedReason.Session, CommandNotStartedReason.Unchecked })
                    data.Add(change, reason);
            return data;
        }
    }

    // One of the six changes of the session, with real plans. Only the checks before the command matter to these tests.
    private static Task RunChange(ConnectionService service, string change, CancellationToken cancellationToken = default)
    {
        var networkId = new string('a', 64);
        var containerId = new string('1', 64);
        var network = new NetworkMutationInventoryItem(new NetworkInspect
        {
            Id = networkId, Name = "data", Created = "", Driver = "bridge", Scope = "local", EnableIPv4 = true,
            EnableIPv6 = false, Internal = false, Attachable = false, Ingress = false, ConfigOnly = false,
            ConfigFrom = new() { Network = "" }, IPAM = new() { Driver = "default", Options = [] },
            Options = [], Labels = [], Containers = [], Status = JsonSerializer.SerializeToElement(new { })
        }, 0);
        NetworkMutationInventory Networks(string joined) =>
            new(session, [network], [new(containerId, "web", "running", "bridge", [joined], [])]);
        switch (change)
        {
            case "create volume":
                var volume = VolumeMutationPlanner.PlanCreate(
                    new(session, [], DateTimeOffset.UtcNow, null), new("data"), creating);
                return service.CreateVolumeAsync(volume, new(volume.Session, volume.Request), creating, cancellationToken);
            case "create network":
                var created = NetworkMutationPlanner.PlanCreate(new(session, []), new("data"), creating);
                return service.CreateNetworkAsync(created, new(created.Session, created.Request), creating, cancellationToken);
            case "connect":
                var connect = NetworkAttachmentPlanner.Plan(
                    Networks("bridge"), new(NetworkAttachmentAction.Connect, networkId, containerId), creating);
                return service.ConnectNetworkAsync(connect, new(connect.Session, connect.Request), creating, cancellationToken);
            case "delete volume":
                var existing = new VolumeSummary
                {
                    Availability = "N/A", Driver = "local", Group = "N/A", Labels = "", Links = "N/A",
                    Mountpoint = "/data", Name = "data", Scope = "local", Size = "1 GB", Status = "N/A"
                };
                var removeVolume = VolumeMutationPlanner.CreateRemovePlan(
                    new(session, [new(existing, 0)], DateTimeOffset.UtcNow, null), [existing.Name], creating);
                return service.RemoveVolumeAsync(
                    removeVolume, new(removeVolume.Session, [existing.Name]), creating, cancellationToken);
            case "delete network":
                var removeNetwork = NetworkMutationPlanner.CreateRemovePlan(new(session, [network]), networkId, creating);
                return service.RemoveNetworkAsync(
                    removeNetwork, new(removeNetwork.Session, networkId), creating, cancellationToken);
            default:
                var disconnect = NetworkAttachmentPlanner.Plan(
                    Networks("data"), new(NetworkAttachmentAction.Disconnect, networkId, containerId), creating);
                return service.DisconnectNetworkAsync(
                    disconnect, new(disconnect.Session, disconnect.Request), creating, cancellationToken);
        }
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task AChangeWhoseConnectionWentAwayStopsBeforeAnyCheckOrCommandAndSaysWhy(string change)
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        service.Disconnect();
        runner.Calls.Clear();
        prerequisites.Calls.Clear();

        var stopped = await Assert.ThrowsAsync<CommandNotStartedException>(() => RunChange(service, change));

        Assert.Equal(CommandNotStartedReason.Connection, stopped.Reason);
        Assert.Empty(runner.Calls);
        Assert.Empty(prerequisites.Calls);
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task AChangeChecksTheGateOfItsRouteAndTheSessionBeforeAnyCommand(string change)
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();

        // What the fake answers after the checks doesn't matter here; a stop in the checks is the only thing to rule out.
        var failure = await Record.ExceptionAsync(() => RunChange(service, change));

        Assert.IsNotType<CommandNotStartedException>(failure);
        Assert.Equal(change is "create volume" or "delete volume" ? RuntimeOperation.VolumeRemove : RuntimeOperation.NetworkRemove,
            Assert.Single(prerequisites.Calls));
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
    }

    [Theory]
    [MemberData(nameof(FailedChecks))]
    public async Task AChangeWhoseChecksFailStopsBeforeAnyCommandAndNamesWhy(string change, CommandNotStartedReason reason)
    {
        var runner = new FakeRunner(discovery);
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(
            new(runner), new FakeDialogs((_, _) => Task.FromResult(true)), prerequisites);
        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        switch (reason)
        {
            case CommandNotStartedReason.Requirements:
                prerequisites.Report = new([new(PrerequisiteFailure.Configuration)]);
                break;
            case CommandNotStartedReason.Session:
                runner.Environment = discovery.Replace("\"ID\":4", "\"ID\":5", StringComparison.Ordinal);
                break;
            default:
                runner.Environment = "not json";
                break;
        }

        var stopped = await Assert.ThrowsAsync<CommandNotStartedException>(() => RunChange(service, change));

        Assert.Equal(reason, stopped.Reason);
        // Only the question to the runtime ran. A command of the change would be another call.
        Assert.All(runner.Calls, call => Assert.Equal(["info", "--format", "json"], call));
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task ACanceledChangeIsACancelAndNeverAStopThatRanNoCommand(string change)
    {
        var service = new ConnectionService(
            new(new FakeRunner(discovery)), new FakeDialogs((_, _) => Task.FromResult(true)), new FakeRuntimePrerequisites());
        await service.ConnectAsync(session, default);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunChange(service, change, canceled.Token));
    }

    private sealed class FakeDialogs(Func<RuntimeSession, CancellationToken, Task<bool>> confirm) : IConnectionDialogs
    {
        public int Calls { get; private set; }
        public Task<bool> ConfirmConnectionAsync(RuntimeSession selected, CancellationToken token)
        {
            Calls++;
            return confirm(selected, token);
        }
    }

    private sealed class FakeRunner(string environment) : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public List<CancellationToken> ReceivedTokens { get; } = [];
        public bool FailInventory { get; set; }
        public string InspectOutput { get; set; } = "";
        public string ImageListOutput { get; set; } = "";
        public string Environment { get; set; } = environment;
        public TaskCompletionSource<CommandResult>? PendingDiscovery { get; set; }
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            Calls.Add(arguments.ToArray());
            ReceivedTokens.Add(token);
            return arguments[0] == "info" && PendingDiscovery is not null ? PendingDiscovery.Task
                : Task.FromResult(arguments[0] == "info" ? new CommandResult(0, Environment, "")
                : arguments is [_, _, "image", "list", ..] ? new CommandResult(0, ImageListOutput, "")
                : arguments.Contains("inspect", StringComparer.Ordinal) ? new CommandResult(0, InspectOutput, "")
                : new CommandResult(FailInventory ? 1 : 0, "", "Inventory unavailable."));
        }
    }

    private sealed class ObservingPrerequisites(Func<RuntimeOperation, Task> before) : IRuntimePrerequisites
    {
        public List<RuntimeOperation> Calls { get; } = [];

        public async Task<RuntimePrerequisiteReport> CheckAsync(
            RuntimeOperation operation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await before(operation);
            Calls.Add(operation);
            return new([]);
        }
    }
}
