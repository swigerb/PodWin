using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class VolumeInventoryTests
{
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext context = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public async Task CountsStoppedReadOnlyAndRepeatedMountsOncePerContainer(RuntimeChannel channel)
    {
        var runner = new ScriptedRunner(
            Success(Volumes("data", "unreferenced")), Success(Containers("running", "stopped")),
            Success(Batch(
                Inspect("running", ("volume", "data"), ("volume", "data")),
                Inspect("stopped", ("volume", "data"), ("bind", "unreferenced"), ("tmpfs", "")))));
        var result = await new WslcClient(runner).ReadVolumeInventoryAsync(
            session, context with { Channel = channel }, CancellationToken.None);

        Assert.Equal(session, result.Session);
        Assert.Null(result.UsageUnavailableReason);
        Assert.Equal(2, result.Items.Single(item => item.Volume.Name == "data").ReferencingContainerCount);
        Assert.Equal(0, result.Items.Single(item => item.Volume.Name == "unreferenced").ReferencingContainerCount);
        Assert.Equal(
        [
            "--session|Dev & Test|volume|list|--format|json",
            "--session|Dev & Test|container|list|--all|--no-trunc|--format|json",
            "--session|Dev & Test|container|inspect|--format|json|running|stopped"
        ], runner.Calls.Select(call => string.Join('|', call)));
    }

    [Theory]
    [InlineData("data")]
    [InlineData("")]
    public async Task SuccessfulEmptyContainerInventoryMeansNoReferencesObserved(string volume)
    {
        var runner = new ScriptedRunner(Success(volume == "" ? "" : Volumes(volume)), Success(""));
        var result = await new WslcClient(runner).ReadVolumeInventoryAsync(session, context, CancellationToken.None);
        Assert.Null(result.UsageUnavailableReason);
        Assert.All(result.Items, item => Assert.Equal(0, item.ReferencingContainerCount));
        Assert.Equal(volume == "" ? 0 : 1, result.Items.Count);
        Assert.Equal(2, runner.Calls.Count);
    }

    [Theory]
    [InlineData("volume", "missing")]
    [InlineData("volume", "")]
    [InlineData("volume", "DATA")]
    [InlineData("future-mount", "data")]
    [InlineData("", "data")]
    public async Task UnresolvedMountMakesEveryCountUnknown(string type, string name)
    {
        var runner = new ScriptedRunner(Success(Volumes("data", "other")), Success(Containers("stopped")),
            Success(Inspect("stopped", ("volume", "data"), (type, name))));
        var result = await new WslcClient(runner).ReadVolumeInventoryAsync(session, context, CancellationToken.None);
        Assert.NotNull(result.UsageUnavailableReason);
        Assert.Equal(2, result.Items.Count);
        Assert.All(result.Items, item => Assert.Null(item.ReferencingContainerCount));
    }

    [Theory]
    [InlineData("Driver", "nfs")]
    [InlineData("Scope", "global")]
    public async Task UnreviewedDriverOrScopeDoesNotImplyUnused(string field, string value)
    {
        var row = JsonNode.Parse(Volumes("data"))!;
        row[field] = value;
        var runner = new ScriptedRunner(Success(row.ToJsonString()), Success(""));
        var result = await new WslcClient(runner).ReadVolumeInventoryAsync(session, context, CancellationToken.None);
        Assert.NotNull(result.UsageUnavailableReason);
        Assert.Null(Assert.Single(result.Items).ReferencingContainerCount);
    }

    // WSLc 3.1.0 lists its own volumes as guest or vhd, so a volume that PodWin created must not hide every count.
    [Theory]
    [InlineData("local")]
    [InlineData("guest")]
    [InlineData("vhd")]
    public async Task VolumesThatWslcCreatesKeepTheirUsageCounts(string driver)
    {
        var row = JsonNode.Parse(Volumes("data"))!;
        row["Driver"] = driver;
        var runner = new ScriptedRunner(Success(row.ToJsonString()), Success(Containers("web")),
            Success(Inspect("web", ("volume", "data"))));
        var result = await new WslcClient(runner).ReadVolumeInventoryAsync(session, context, CancellationToken.None);
        Assert.Null(result.UsageUnavailableReason);
        Assert.Equal(1, Assert.Single(result.Items).ReferencingContainerCount);
    }

    [Fact]
    public async Task VolumeListFailureRejectsInventoryAndRedactsOutput()
    {
        var commands = SuccessfulRead();
        commands[0] = new(5, commands[0].StandardOutput, "sensitive-payload");
        var runner = new ScriptedRunner(commands);
        var error = await Assert.ThrowsAsync<WslcCommandException>(() =>
            new WslcClient(runner).ReadVolumeInventoryAsync(session, context, CancellationToken.None));
        Assert.Equal(5, error.ExitCode);
        Assert.DoesNotContain("sensitive-payload", error.ToString());
        Assert.Single(runner.Calls);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ContainerUsageFailureKeepsVolumesAndMarksEveryCountUnknown(int failingCall)
    {
        var commands = SuccessfulRead();
        commands[failingCall] = new(5, commands[failingCall].StandardOutput, "sensitive-payload");
        var runner = new ScriptedRunner(commands);
        var result = await new WslcClient(runner).ReadVolumeInventoryAsync(
            session, context, CancellationToken.None);

        Assert.NotNull(result.UsageUnavailableReason);
        Assert.All(result.Items, item => Assert.Null(item.ReferencingContainerCount));
        Assert.Equal(failingCall + 1, runner.Calls.Count);
    }

    [Fact]
    public async Task MalformedVolumeListRejectsInventoryAndRedactsPayload()
    {
        var commands = SuccessfulRead();
        commands[0] = Success("{\"sensitive-payload\":");
        var runner = new ScriptedRunner(commands);
        var error = await Assert.ThrowsAsync<FormatException>(() =>
            new WslcClient(runner).ReadVolumeInventoryAsync(session, context, CancellationToken.None));
        Assert.DoesNotContain("sensitive-payload", error.ToString());
        Assert.Single(runner.Calls);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task MalformedContainerUsageKeepsVolumesAndMarksEveryCountUnknown(int failingCall)
    {
        var commands = SuccessfulRead();
        commands[failingCall] = Success("{\"sensitive-payload\":");
        var runner = new ScriptedRunner(commands);
        var result = await new WslcClient(runner).ReadVolumeInventoryAsync(
            session, context, CancellationToken.None);

        Assert.NotNull(result.UsageUnavailableReason);
        Assert.All(result.Items, item => Assert.Null(item.ReferencingContainerCount));
        Assert.Equal(failingCall + 1, runner.Calls.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CancellationAtEveryBoundaryReturnsNoPartialInventory(int canceledAfter)
    {
        using var canceled = new CancellationTokenSource();
        var runner = new ScriptedRunner(SuccessfulRead())
        {
            AfterCall = count => { if (count == canceledAfter + 1) canceled.Cancel(); }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new WslcClient(runner).ReadVolumeInventoryAsync(session, context, canceled.Token));
        Assert.Equal(canceledAfter + 1, runner.Calls.Count);
    }

    [Fact]
    public async Task InvalidVolumeIdentitiesAndMismatchedVolumeInspectAreNeverAccepted()
    {
        foreach (var commands in new[]
        {
            new[] { Success(Volumes("data", "data")) },
            new[] { Success(Volumes("--all")) }
        })
            await Assert.ThrowsAsync<FormatException>(() => new WslcClient(new ScriptedRunner(commands))
                .ReadVolumeInventoryAsync(session, context, CancellationToken.None));

        await Assert.ThrowsAsync<FormatException>(() => new WslcClient(new ScriptedRunner(
            Success(File.ReadAllText(Fixture("volume-inspect")))))
            .InspectVolumeAsync(session, "different", CancellationToken.None));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AmbiguousContainerUsageKeepsVolumesAndMarksUsageUnknown(
        bool duplicateContainers, bool mismatchedInspect)
    {
        var containers = duplicateContainers
            ? Containers("same", "same")
            : mismatchedInspect ? Containers("expected") : Containers("--all");
        var commands = mismatchedInspect
            ? new[] { Success(Volumes("data")), Success(containers), Success(Inspect("different")) }
            : new[] { Success(Volumes("data")), Success(containers) };

        var result = await new WslcClient(new ScriptedRunner(commands)).ReadVolumeInventoryAsync(
            session, context, CancellationToken.None);

        Assert.NotNull(result.UsageUnavailableReason);
        Assert.Null(Assert.Single(result.Items).ReferencingContainerCount);
    }

    [Fact]
    public async Task UnsupportedContextInvalidSessionAndPreCancellationNeverInvokeRunner()
    {
        var runner = new ScriptedRunner();
        var client = new WslcClient(runner);
        foreach (var invalid in new[]
        {
            context with { ClientVersion = "3.0.2" }, context with { WindowsBuild = 22000 },
            context with { Architecture = RuntimeArchitecture.Unknown }, context with { Channel = RuntimeChannel.Unknown }
        })
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                client.ReadVolumeInventoryAsync(session, invalid, CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            client.ReadVolumeInventoryAsync(new(-1, "test"), context, CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.ReadVolumeInventoryAsync(session, context, canceled.Token));
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(60)]
    public async Task RemovingKVolumesLaunchesDoNotScaleWithContainerCount(int containerCount)
    {
        string[] names = ["v1", "v2", "v3"];
        var ids = Enumerable.Range(0, containerCount).Select(index => $"c{index:D2}").ToArray();
        var runner = new BatchInspectFakes.InspectRunner
        {
            Override = argv => (argv[2], argv[3]) switch
            {
                ("volume", "list") => Success(Volumes(names)),
                ("volume", "remove") => Success(""),
                ("container", "list") => Success(Containers(ids)),
                _ => null
            }
        };
        var client = new WslcClient(runner);
        var capable = new RuntimeCapabilityContext(
            "3.0.3", "3.0.3", WslcSdk.PackageVersion, 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        var plan = VolumeMutationPlanner.CreateRemovePlan(
            await client.ReadVolumeInventoryAsync(session, capable, CancellationToken.None), names, capable);
        runner.Calls.Clear();

        var result = await new VolumeMutationService(client).ExecuteAsync(
            plan, new VolumeMutationConsent(plan.Session, plan.Preview.Select(item => item.Name)), capable,
            CancellationToken.None);

        var batches = (containerCount + 31) / 32;
        Assert.Equal(names, result.Items.Select(item => item.VolumeName));
        Assert.All(result.Items, item => Assert.Equal(VolumeMutationItemStatus.Succeeded, item.Status));
        Assert.Equal(names.Length * (2 + batches) + names.Length, runner.Calls.Count);
        var inspects = runner.Calls.Where(call => call[2] == "container" && call[3] == "inspect").ToArray();
        Assert.Equal(names.Length * batches, inspects.Length);
        Assert.DoesNotContain(inspects, call => call.Length == 7);
        Assert.All(inspects.Chunk(batches), read => Assert.Equal(ids, read.SelectMany(call => call[6..])));
    }

    private static CommandResult[] SuccessfulRead() =>
        [Success(Volumes("data")), Success(Containers("one", "two")),
         Success(Batch(Inspect("one", ("volume", "data")), Inspect("two")))];

    private static string Batch(params string[] singleInspects)
    {
        JsonArray array = [];
        foreach (var single in singleInspects)
            array.Add(JsonNode.Parse(single)!.AsArray()[0]!.DeepClone());
        return array.ToJsonString();
    }

    private static CommandResult Success(string output) => new(0, output, "");
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json");
    private static string Volumes(params string[] names) => string.Join('\n', names.Select(name =>
    {
        var row = JsonNode.Parse(File.ReadAllText(Fixture("volume-list")))!;
        row["Name"] = name;
        return row.ToJsonString();
    }));
    private static string Containers(params string[] ids) => string.Join('\n', ids.Select(id =>
        JsonSerializer.Serialize(new
        {
            ID = id, Names = id, Image = "fixture",
            State = id == "running" ? "running" : "exited", Status = "", Ports = ""
        })));
    private static string Inspect(string id, params (string Type, string Name)[] mounts)
    {
        var result = JsonNode.Parse(File.ReadAllText(Fixture("container-inspect")))!;
        result[0]!["Id"] = id;
        result[0]!["State"]!["Running"] = id == "running";
        result[0]!["State"]!["Status"] = id == "running" ? "running" : "exited";
        result[0]!["Mounts"] = JsonSerializer.SerializeToNode(mounts.Select(mount => new
        {
            mount.Type, mount.Name, Source = "/synthetic", Destination = "/fixture", ReadWrite = false
        }));
        return result.ToJsonString();
    }

    private sealed class ScriptedRunner(params CommandResult[] results) : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public Action<int>? AfterCall { get; init; }
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(arguments.ToArray());
            var result = results[Calls.Count - 1];
            AfterCall?.Invoke(Calls.Count);
            return Task.FromResult(result);
        }
    }
}
