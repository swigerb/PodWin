using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class TelemetryContractTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
    private static string Event => Fixture("events.json").Split('\n')[0].TrimEnd('\r');

    [Fact]
    public void StatsAreFiniteDisplaySamplesNotRawCounters()
    {
        var samples = WslcJson.ParseStats(Fixture("stats-samples.json"));
        Assert.Equal(2, samples.Count);
        Assert.Equal(("synthetic-a", "fixture-a", "12.50%", "1MiB / 1GiB", "0.10%", "1kB / 2kB", "0B / 3kB", 3UL),
            (samples[0].ID, samples[0].Name, samples[0].CPUPerc, samples[0].MemUsage,
             samples[0].MemPerc, samples[0].NetIO, samples[0].BlockIO, samples[0].PIDs));
        Assert.True(samples[0].AdditionalFields["FutureStats"].GetBoolean());
        Assert.Equal(0UL, samples[1].PIDs);
        Assert.Empty(WslcJson.ParseStats(""));
        Assert.Throws<FormatException>(() => WslcJson.ParseStats(Fixture("stats-samples.json") + "\nmalformed"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RequiredFieldsRejectAbsenceNullWrongTypesAndDuplicates(bool events)
    {
        var json = events ? Event : Fixture("stats-samples.json").Split('\n')[0];
        var row = JsonNode.Parse(json)!.AsObject();
        foreach (var field in row.Select(pair => pair.Key).Where(key => !key.StartsWith("Future", StringComparison.Ordinal) &&
            key is not ("status" or "id" or "from")).ToArray())
        {
            foreach (var replacement in new[] { "null", "false" })
            {
                var changed = row.DeepClone().AsObject();
                changed[field] = JsonNode.Parse(replacement);
                Assert.Throws<FormatException>(() => Parse(events, changed.ToJsonString()));
            }
            var missing = row.DeepClone().AsObject();
            missing.Remove(field);
            Assert.Throws<FormatException>(() => Parse(events, missing.ToJsonString()));
        }
        Assert.Throws<FormatException>(() => Parse(events, json.Replace(
            events ? "\"Type\":" : "\"ID\":", events ? "\"Type\":\"duplicate\",\"Type\":" : "\"ID\":\"duplicate\",\"ID\":")));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"ID\":null,\"Attributes\":{}}")]
    [InlineData("{\"ID\":\"a\",\"Attributes\":{\"key\":null}}")]
    [InlineData("{\"ID\":\"a\",\"Attributes\":{\"key\":42}}")]
    [InlineData("{\"ID\":\"a\",\"Attributes\":{},\"ID\":\"b\"}")]
    public void ActorContractIsStrict(string actor)
    {
        var row = JsonNode.Parse(Event)!.AsObject();
        row["Actor"] = JsonNode.Parse(actor);
        Assert.Throws<FormatException>(() => WslcJson.ParseEvent(row.ToJsonString()));
    }

    [Fact]
    public async Task EventTypesPrecisionExtensionsAndFramingSurviveStreaming()
    {
        var values = await Read(Fixture("events.json").TrimEnd().Replace("\n", "\r\n"), 0);
        Assert.Equal(["container", "image", "network", "volume", "future-kind"], values.Select(value => value.Type));
        var first = values[0];
        Assert.Equal(("start", "local", 1762214400L, 1762214400000000001L),
            (first.Action, first.Scope, first.Time, first.TimeNano));
        Assert.Equal("synthetic-a", first.Actor.ID);
        Assert.Equal("synthetic-image", first.Actor.Attributes["image"]);
        Assert.True(first.AdditionalFields["FutureEvent"].GetBoolean());
        Assert.True(first.Actor.AdditionalFields["FutureActor"].GetBoolean());
        Assert.Equal("start", first.AdditionalFields["status"].GetString());
        Assert.Equal("", values[4].Actor.ID);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"sensitive-payload\":")]
    [InlineData("{\"Actor\":null}")]
    public async Task MalformedRecordsProduceDiagnosticsWithoutPayload(string json)
    {
        using var reader = new StringReader(Event + "\n" + json);
        var items = await ReadAll(WslcJsonLineStreamReader.ReadEventsAsync(reader, Task.FromResult(0)));
        Assert.NotNull(items[0].Value);
        var diagnostic = Assert.IsType<WslcJsonLineDiagnostic>(items[1].Diagnostic);
        Assert.Equal(WslcJsonLineDiagnosticKind.MalformedRecord, diagnostic.Kind);
        Assert.DoesNotContain("sensitive-payload", diagnostic.ToString());
    }

    [Fact]
    public async Task EventStreamsAreBoundedByTheTotalByteLimit()
    {
        using var reader = new StringReader(string.Concat(Enumerable.Repeat(Event + "\n", 40)));
        var options = new WslcJsonLineReaderOptions { MaxTotalBytes = 1024 };
        var failure = await Assert.ThrowsAsync<WslcJsonLineStreamException>(async () =>
        {
            await foreach (var _ in WslcJsonLineStreamReader.ReadEventsAsync(reader, Task.FromResult(0), options, CancellationToken.None)) { }
        });
        Assert.Equal(WslcJsonLineStreamFailureKind.TotalBytesExceeded, failure.Kind);
    }

    private static object Parse(bool events, string json) =>
        events ? WslcJson.ParseEvent(json) : WslcJson.ParseStats(json);
    private static async Task<List<RuntimeEvent>> Read(string output, int exitCode)
    {
        using var reader = new StringReader(output);
        List<RuntimeEvent> values = [];
        await foreach (var item in WslcJsonLineStreamReader.ReadEventsAsync(reader, Task.FromResult(exitCode)))
        {
            if (item.Value is not null)
                values.Add(item.Value);
        }
        return values;
    }
    private static async Task<List<WslcJsonLineStreamItem<T>>> ReadAll<T>(
        IAsyncEnumerable<WslcJsonLineStreamItem<T>> stream) where T : class
    {
        List<WslcJsonLineStreamItem<T>> items = [];
        await foreach (var item in stream)
            items.Add(item);
        return items;
    }
}
