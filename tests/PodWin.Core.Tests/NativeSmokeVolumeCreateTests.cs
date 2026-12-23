using PodWin.App;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// The Volumes harness compares the trace of a Create journey with what the running app did. The same services drive the
/// same fake here, in the same order, so a wrong expectation, or a fake that is kinder than WSLc, is found without a
/// window. The fake has to answer exactly the argument lists that PodWin sends.
/// </summary>
public sealed class NativeSmokeVolumeCreateTests
{
    private static readonly RuntimeSession external = new(69, "UI smoke");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly string harness = HarnessSource.ReadSource().ReplaceLineEndings("\n")
        .Replace("$volumeRead", "volumes,containers,inspect", StringComparison.Ordinal);

    // The Delete journey ends with this many container reads, and every Create journey step goes on from there.
    private const int readsAfterDelete = 8;

    private sealed class Accept : IConnectionDialogs
    {
        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private static async Task<(NativeSmokeRuntime Fake, ConnectionService Connection, VolumesViewModel Model)> StartAsync()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        var connection = new ConnectionService(new WslcClient(fake), new Accept(), fake);
        _ = await connection.ConnectAsync(external, default);
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true, external);
        await WhileBusy(model, () => model.ReadMutationInventoryAsync(
            token => connection.ReadVolumeInventoryAsync(external, capabilities, token), capabilities, default));
        return (fake, connection, model);
    }

    // The app turns CanRefresh off for the length of every read and operation.
    private static async Task WhileBusy(VolumesViewModel model, Func<Task> operation)
    {
        model.CanRefresh = false;
        try
        {
            await operation();
        }
        finally
        {
            model.CanRefresh = true;
        }
    }

    private static Task<bool> CreateAsync(
        ConnectionService connection, VolumesViewModel model, VolumeCreateRequest request, bool confirm = true) =>
        Run(model, () => model.CreateAsync(
            request,
            (_, _) => Task.FromResult(confirm),
            (plan, consent, token) => connection.CreateVolumeAsync(plan, consent, capabilities, token),
            token => connection.ReadVolumeInventoryAsync(external, capabilities, token),
            capabilities, default));

    private static async Task<T> Run<T>(VolumesViewModel model, Func<Task<T>> operation)
    {
        model.CanRefresh = false;
        try
        {
            return await operation();
        }
        finally
        {
            model.CanRefresh = true;
        }
    }

    private static string Delta(NativeSmokeRuntime fake, ref string before)
    {
        var delta = fake.Trace[before.Length..];
        before = fake.Trace;
        return delta.TrimStart(',');
    }

    private readonly List<string> missing = [];

    private void AssertHarnessHas(string line)
    {
        if (!harness.Contains(line, StringComparison.Ordinal))
            missing.Add(line);
    }

    private static IReadOnlyList<string> Rows(VolumesViewModel model) => [.. model.Items.Select(row => row.Name)];

    [Fact]
    public async Task EveryCreateScenarioOfTheHarnessMatchesWhatTheServicesDoOnTheFake()
    {
        var (fake, connection, model) = await StartAsync();
        var trace = fake.Trace;
        var reads = readsAfterDelete;

        // Nothing is dispatched by a form, a refusal or Cancel.
        Assert.False(await CreateAsync(connection, model, new(NativeSmokeRuntime.SmokeCreateGuestName), confirm: false));
        Assert.Equal("", Delta(fake, ref trace));
        Assert.False(model.Outcome.IsOpen);

        // A guest volume: one command, one read, a new row that is selected.
        Assert.True(await CreateAsync(connection, model, new(NativeSmokeRuntime.SmokeCreateGuestName)));
        var guest = Delta(fake, ref trace);
        AssertHarnessHas($"$createdGuestTrace = \"$TraceAfterDelete,{guest}\"");
        Assert.Equal(["--session", "UI smoke", "volume", "create", "--driver", "guest", "zz-guest"],
            VolumeMutationCommandBuilder.BuildCreate(external, new("zz-guest"), capabilities));
        Assert.Equal(new(OutcomeSeverity.Success, "Volume zz-guest created", "Inventory refreshed.", false),
            model.Outcome.Current);
        Assert.Equal("zz-guest", model.SelectedVolume?.Name);
        Assert.Equal("guest", model.Items.Single(row => row.Name == "zz-guest").Driver);
        Assert.Equal("local", model.Items.Single(row => row.Name == "zz-guest").Scope);
        AssertReads(delta: guest, reads: ref reads, variable: "$createdGuestTrace");

        // A VHD volume that is smaller than the free space.
        Assert.True(await CreateAsync(connection, model, new(NativeSmokeRuntime.SmokeCreateVhdName, VolumeType.Vhd, 4)));
        var vhd = Delta(fake, ref trace);
        AssertHarnessHas($"$createdVhdTrace = \"$createdGuestTrace,{vhd}\"");
        Assert.Equal("vhd", model.Items.Single(row => row.Name == "zz-vhd").Driver);
        AssertReads(delta: vhd, reads: ref reads, variable: "$createdVhdTrace");

        // The name is taken after PodWin read the list: WSLc's error is "already exists", never "failed".
        Assert.False(await CreateAsync(connection, model, new(NativeSmokeRuntime.SmokeCreateRaceName)));
        var race = Delta(fake, ref trace);
        AssertHarnessHas($"$createdRaceTrace = \"$createdVhdTrace,{race}\"");
        Assert.Equal(new(OutcomeSeverity.Error, "Volume not created",
            "A volume named zz-race already exists. PodWin changed nothing.", false), model.Outcome.Current);
        AssertReads(delta: race, reads: ref reads, variable: "$createdRaceTrace");

        // The answer is lost. PodWin reads the list once, says what it found, and never asks again.
        Assert.False(await CreateAsync(connection, model, new(NativeSmokeRuntime.SmokeCreateUnknownName)));
        var unknown = Delta(fake, ref trace);
        AssertHarnessHas($"$createdUnknownTrace = \"$createdRaceTrace,{unknown}\"");
        Assert.Equal(1, unknown.Split(',').Count(entry => entry.StartsWith("volume-create:", StringComparison.Ordinal)));
        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown",
            "PodWin couldn't confirm whether WSLc created zz-unknown. The list doesn't show it. Inventory refreshed.", false),
            model.Outcome.Current);
        AssertReads(delta: unknown, reads: ref reads, variable: "$createdUnknownTrace");

        // The list lags: the first read leaves the new volume out, and the next read shows it.
        Assert.False(await CreateAsync(connection, model, new(NativeSmokeRuntime.SmokeCreateLagName)));
        var lag = Delta(fake, ref trace);
        AssertHarnessHas($"$createdLagTrace = \"$createdUnknownTrace,{lag}\"");
        Assert.Equal(new(OutcomeSeverity.Warning, "Volume zz-lag created. The list doesn't show it yet.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.DoesNotContain("zz-lag", Rows(model));
        AssertReads(delta: lag, reads: ref reads, variable: "$createdLagTrace");
        await Run(model, () => model.ReadMutationInventoryAsync(
            token => connection.ReadVolumeInventoryAsync(external, capabilities, token), capabilities, default));
        var lagRead = Delta(fake, ref trace);
        AssertHarnessHas($"$createdLagReadTrace = \"$createdLagTrace,{lagRead}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Volume zz-lag created", "Inventory refreshed.", false),
            model.Outcome.Current);
        Assert.Contains("zz-lag", Rows(model));
        AssertReads(delta: lagRead, reads: ref reads, variable: "$createdLagReadTrace");

        // The list read after the create fails once: the result says both, and one read settles it.
        Assert.False(await CreateAsync(connection, model, new(NativeSmokeRuntime.SmokeCreateRefreshFailsName)));
        var failedRefresh = Delta(fake, ref trace);
        AssertHarnessHas($"$createdFailedRefreshTrace = \"$createdLagReadTrace,{failedRefresh}\"");
        Assert.Contains("volumes-fail", failedRefresh.Split(','));
        Assert.Equal(new(OutcomeSeverity.Warning, "Volume zz-refresh-fails created. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        AssertReads(delta: failedRefresh, reads: ref reads, variable: "$createdFailedRefreshTrace");
        await Run(model, () => model.ReadMutationInventoryAsync(
            token => connection.ReadVolumeInventoryAsync(external, capabilities, token), capabilities, default));
        var recovered = Delta(fake, ref trace);
        AssertHarnessHas($"$createdRecoveredTrace = \"$createdFailedRefreshTrace,{recovered}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Volume zz-refresh-fails created", "Inventory refreshed.", false),
            model.Outcome.Current);
        AssertReads(delta: recovered, reads: ref reads, variable: "$createdRecoveredTrace");

        // Six commands in all were dispatched, one for every name, and none was repeated.
        Assert.Equal(6, fake.VolumeMutations);
        Assert.Equal(["zz-guest", "zz-vhd", "zz-race", "zz-unknown", "zz-lag", "zz-refresh-fails"],
            trace.Split(',').Where(entry => entry.StartsWith("volume-create:", StringComparison.Ordinal))
                .Select(entry => entry["volume-create:".Length..]));
        Assert.True(missing.Count == 0, "The Volumes harness lacks:\n" + string.Join("\n", missing));
    }

    // Each read of the volumes reads the containers once too, so the count of container reads moves with every list read.
    private void AssertReads(string delta, ref int reads, string variable)
    {
        reads += delta.Split(',').Count(entry => entry is "containers" or "containers-fail");
        AssertHarnessHas($"Assert-Calls {reads} {variable}");
    }

    [Fact]
    public async Task TheFakeAnswersOnlyTheArgumentListsThatPodWinSendsAndTellsTheStatusLikeWslc()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        var client = new WslcClient(fake);

        Assert.Equal(ResourceCreatePortStatus.Succeeded,
            await client.CreateVolumeAsync(external, new("zz-guest"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.Succeeded,
            await client.CreateVolumeAsync(external, new("zz-vhd", VolumeType.Vhd, 1), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.AlreadyExists,
            await client.CreateVolumeAsync(external, new("zz-race"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.AlreadyExists,
            await client.CreateVolumeAsync(external, new("ZZ-GUEST"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.AlreadyExists,
            await client.CreateVolumeAsync(external, new("smoke-volume-007"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.Unknown,
            await client.CreateVolumeAsync(external, new("zz-unknown"), capabilities, default));

        string[][] refused =
        [
            ["--session", "UI smoke", "volume", "create", "zz-x"],
            ["--session", "UI smoke", "volume", "create", "--driver", "bridge", "zz-x"],
            ["--session", "UI smoke", "volume", "create", "--driver", "vhd", "zz-x"],
            ["--session", "UI smoke", "volume", "create", "--driver", "vhd", "--opt", "SizeBytes=-1", "zz-x"],
            ["--session", "UI smoke", "volume", "create", "--driver", "guest", "zz-x", "zz-y"],
            ["--session", "other", "volume", "create", "--driver", "guest", "zz-x"]
        ];
        foreach (var other in refused)
            await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(other, default));
    }

    [Fact]
    public async Task OnlyTheVolumesScenarioCreatesAndOnlyItReportsWslc310()
    {
        foreach (var other in new[] { NativeSmokeRuntime.ContainerActionsArgument, NativeSmokeRuntime.ImagePruneArgument })
        {
            var fake = NativeSmokeRuntime.FromArguments([other]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(
                ["--session", "UI smoke", "volume", "create", "--driver", "guest", "zz-guest"], default));
            Assert.Contains("\"Version\":\"3.0.4\"",
                (await fake.RunAsync(["info", "--format", "json"], default)).StandardOutput, StringComparison.Ordinal);
        }

        var volumes = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        Assert.Contains("\"Version\":\"3.1.0\"",
            (await volumes.RunAsync(["info", "--format", "json"], default)).StandardOutput, StringComparison.Ordinal);
        Assert.Equal(8L << 30, volumes.VolumeFreeBytes);
    }
}
