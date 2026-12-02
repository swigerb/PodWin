using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class VolumeContractTests
{
    private static string Fixture(bool inspect) => File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "Fixtures", inspect ? "volume-inspect.json" : "volume-list.json"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExactSessionCommandsReturnTypedSyntheticData(bool inspect)
    {
        var runner = new FakeRunner(new(0, Fixture(inspect), "nonfatal diagnostic"));
        var client = new WslcClient(runner);
        if (inspect)
        {
            var volume = await client.InspectVolumeAsync(new(4, "Dev & Test"), "synthetic-volume", CancellationToken.None);
            Assert.Equal(["--session", "Dev & Test", "volume", "inspect", "--format", "json", "synthetic-volume"], runner.Arguments!);
            Assert.Equal("synthetic-volume", volume.Name);
            Assert.Equal("local", volume.Driver);
            Assert.Equal("local", volume.Scope);
            Assert.Equal("/synthetic/volume", volume.Mountpoint);
            Assert.Equal("2026-01-01T00:00:00Z", volume.CreatedAt);
            Assert.Null(volume.Options);
            Assert.Null(volume.Status);
            Assert.Equal("synthetic", volume.Labels!["fixture"]);
            Assert.True(volume.AdditionalFields["FutureVolume"].GetBoolean());
        }
        else
        {
            var volume = Assert.Single(await client.ReadVolumesAsync(new(4, "Dev & Test"), CancellationToken.None));
            Assert.Equal(["--session", "Dev & Test", "volume", "list", "--format", "json"], runner.Arguments!);
            Assert.Equal("synthetic-volume", volume.Name);
            Assert.Equal("local", volume.Driver);
            Assert.Equal("local", volume.Scope);
            Assert.Equal("/synthetic/volume", volume.Mountpoint);
            Assert.Equal("fixture=synthetic", volume.Labels);
            Assert.All(new[] { volume.Availability, volume.Group, volume.Links, volume.Size, volume.Status },
                value => Assert.Equal("N/A", value));
            Assert.True(volume.AdditionalFields["FutureVolume"].GetBoolean());
            Assert.Equal(2, WslcJson.ParseVolumes(Fixture(false).Trim() + "\n\n" + Fixture(false)).Count);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n")]
    public async Task EmptyListIsSuccessButEmptyInspectIsFailure(string output)
    {
        var client = new WslcClient(new FakeRunner(new(0, output, "")));
        Assert.Empty(await client.ReadVolumesAsync(new(1, "test"), CancellationToken.None));
        await Assert.ThrowsAsync<FormatException>(() => client.InspectVolumeAsync(new(1, "test"), "fixture", CancellationToken.None));
    }

    [Fact]
    public void Patch5VolumeListNdjsonSupportsThePostRemoveRead()
    {
        const string output =
            """{"Availability":"N/A","Driver":"guest","Group":"N/A","Labels":"","Links":"N/A","Mountpoint":"/var/lib/docker/volumes/qual105-busy/_data","Name":"qual105-busy","Scope":"local","Size":"N/A","Status":"N/A"}""";

        var volume = Assert.Single(WslcJson.ParseVolumes(output));
        Assert.Equal("qual105-busy", volume.Name);
        Assert.Equal("guest", volume.Driver);
        Assert.Equal("/var/lib/docker/volumes/qual105-busy/_data", volume.Mountpoint);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("null")]
    [InlineData("{\"sensitive-payload\":")]
    public async Task InvalidFramingFailsWithoutPayloadInErrors(string output)
    {
        var client = new WslcClient(new FakeRunner(new(0, output, "")));
        var listError = await Assert.ThrowsAsync<FormatException>(() => client.ReadVolumesAsync(new(1, "test"), CancellationToken.None));
        var inspectError = await Assert.ThrowsAsync<FormatException>(() => client.InspectVolumeAsync(new(1, "test"), "fixture", CancellationToken.None));
        Assert.DoesNotContain("sensitive-payload", listError.ToString());
        Assert.DoesNotContain("sensitive-payload", inspectError.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RequiredFieldsRejectAbsenceNullWrongTypesAndDuplicates(bool inspect)
    {
        var fixture = Fixture(inspect);
        var row = inspect ? JsonNode.Parse(fixture)![0]!.AsObject() : JsonNode.Parse(fixture)!.AsObject();
        foreach (var field in row.Select(pair => pair.Key).Where(key =>
            key != "FutureVolume" && (!inspect || key is not ("Options" or "Labels" or "Status"))).ToArray())
        {
            foreach (var replacement in new[] { "null", "42" })
            {
                var changed = row.DeepClone().AsObject();
                changed[field] = JsonNode.Parse(replacement);
                Assert.Throws<FormatException>(() => Parse(inspect, Wrap(inspect, changed.ToJsonString())));
            }
            var missing = row.DeepClone().AsObject();
            missing.Remove(field);
            Assert.Throws<FormatException>(() => Parse(inspect, Wrap(inspect, missing.ToJsonString())));
        }
        foreach (var field in new[] { "Name", "Driver", "Scope" })
        {
            var changed = row.DeepClone().AsObject();
            changed[field] = " ";
            Assert.Throws<FormatException>(() => Parse(inspect, Wrap(inspect, changed.ToJsonString())));
        }
        Assert.Throws<FormatException>(() => Parse(inspect, fixture.Replace(
            "\"Name\":", "\"Name\":\"duplicate\", \"Name\":", StringComparison.Ordinal)));
    }

    [Fact]
    public void NdjsonListReadersStillRejectDuplicatePropertiesAfterSingleParse()
    {
        Assert.Throws<FormatException>(() => WslcJson.ParseVolumes(
            "{\"Availability\":\"N/A\",\"Driver\":\"local\",\"Group\":\"N/A\",\"Labels\":\"fixture=synthetic\",\"Links\":\"N/A\",\"Mountpoint\":\"/synthetic/volume\",\"Name\":\"synthetic-volume\",\"Name\":\"synthetic-volume\",\"Scope\":\"local\",\"Size\":\"N/A\",\"Status\":\"N/A\",\"FutureVolume\":true}\n"));
        Assert.Throws<FormatException>(() => WslcJson.ParseNetworks(
            "{\"ID\":\"synthetic-network-id\",\"ID\":\"synthetic-network-id\",\"Name\":\"synthetic-network\",\"CreatedAt\":\"2026-01-01 00:00:00 +0000 UTC\",\"Driver\":\"bridge\",\"Scope\":\"local\",\"IPv4\":\"true\",\"IPv6\":\"false\",\"Internal\":\"false\",\"Labels\":\"fixture=synthetic\",\"FutureNetwork\":true}\n"));
        Assert.Throws<FormatException>(() => WslcJson.ParseStats(
            "{\"ID\":\"synthetic-a\",\"ID\":\"synthetic-a\",\"Name\":\"fixture-a\",\"CPUPerc\":\"12.50%\",\"MemUsage\":\"1MiB / 1GiB\",\"MemPerc\":\"0.10%\",\"NetIO\":\"1kB / 2kB\",\"BlockIO\":\"0B / 3kB\",\"PIDs\":3,\"FutureStats\":true}\n"));
    }

    [Fact]
    public void InspectOptionalMapsAndResultCountAreStrict()
    {
        var row = JsonNode.Parse(Fixture(true))![0]!.AsObject();
        foreach (var field in new[] { "Options", "Labels", "Status" })
        {
            foreach (var value in new[] { "null", "{}" })
            {
                row[field] = JsonNode.Parse(value);
                _ = WslcJson.ParseVolumeInspect(Wrap(true, row.ToJsonString()));
            }
            row[field] = JsonNode.Parse("{\"key\":null}");
            Assert.Throws<FormatException>(() => WslcJson.ParseVolumeInspect(Wrap(true, row.ToJsonString())));
            row.Remove(field);
        }
        Assert.Throws<FormatException>(() => WslcJson.ParseVolumeInspect($"[{row},{row}]"));
        Assert.Throws<FormatException>(() => WslcJson.ParseVolumes(Fixture(false) + "\nmalformed"));
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(false, null)]
    [InlineData(true, "[]")]
    [InlineData(true, null)]
    public async Task NonzeroExitDiscardsEmptyOrValidPartialOutputAndRedactsDiagnostics(bool inspect, string? output)
    {
        var client = new WslcClient(new FakeRunner(new(5, output ?? Fixture(inspect), "sensitive-payload")));
        var error = await Assert.ThrowsAsync<WslcCommandException>(async () =>
        {
            if (inspect) await client.InspectVolumeAsync(new(1, "test"), "fixture", CancellationToken.None);
            else await client.ReadVolumesAsync(new(1, "test"), CancellationToken.None);
        });
        Assert.Equal(5, error.ExitCode);
        Assert.DoesNotContain("sensitive-payload", error.ToString());
    }

    [Fact]
    public async Task InvalidSessionTargetAndCancellationPreventInvocation()
    {
        var runner = new FakeRunner(new(0, Fixture(true), ""));
        var client = new WslcClient(runner);
        foreach (var session in new[] { new RuntimeSession(-1, "test"), new(1, " "), new(1, "--default") })
        {
            await Assert.ThrowsAnyAsync<ArgumentException>(() => client.ReadVolumesAsync(session, CancellationToken.None));
            await Assert.ThrowsAnyAsync<ArgumentException>(() => client.InspectVolumeAsync(session, "fixture", CancellationToken.None));
        }
        foreach (var target in new[] { "", " ", "--all" })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => client.InspectVolumeAsync(new(1, "test"), target, CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ReadVolumesAsync(new(1, "test"), canceled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.InspectVolumeAsync(new(1, "test"), "fixture", canceled.Token));
        Assert.Null(runner.Arguments);
    }

    private static string Wrap(bool inspect, string row) => inspect ? $"[{row}]" : row;
    private static object Parse(bool inspect, string output) =>
        inspect ? WslcJson.ParseVolumeInspect(output) : WslcJson.ParseVolumes(output);

    private sealed class FakeRunner(CommandResult result) : ICommandRunner
    {
        public string[]? Arguments { get; private set; }
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Arguments = arguments.ToArray();
            return Task.FromResult(result);
        }
    }
}
