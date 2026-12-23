using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerHealthTests
{
    private const string canary = "canary-health-output-secret";
    private static string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"));

    [Theory]
    [InlineData("Up 3 minutes (healthy)", ContainerHealthState.Healthy)]
    [InlineData("Up 3 minutes (unhealthy)", ContainerHealthState.Unhealthy)]
    [InlineData("Up 12 seconds (health: starting)", ContainerHealthState.Starting)]
    [InlineData("Up About an hour (healthy)", ContainerHealthState.Healthy)]
    [InlineData("Up 3 minutes (healthy)  \r\n", ContainerHealthState.Healthy)]
    public void ListStatusReadsEachWordAtTheEnd(string status, ContainerHealthState expected)
    {
        Assert.Equal(expected, ContainerHealth.FromListStatus("running", status));
        Assert.Equal(expected, ContainerHealth.FromListStatus(" Running ", status));
    }

    [Theory]
    [InlineData("Up 3 minutes")]
    [InlineData("Up")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("(healthy)")]
    [InlineData(" (healthy)")]
    public void ListStatusWithoutAWordSaysNothing(string? status) =>
        Assert.Null(ContainerHealth.FromListStatus("running", status));

    [Theory]
    [InlineData("Up (healthy) 3 minutes")]
    [InlineData("Up 3 minutes (healthy) ago")]
    [InlineData("(healthy) Up 3 minutes")]
    [InlineData("Up 3 minutes (unhealthy) (Paused)")]
    [InlineData("Up (health: starting) for 3 minutes")]
    public void ListStatusWithAWordInTheMiddleSaysNothing(string status) =>
        Assert.Null(ContainerHealth.FromListStatus("running", status));

    [Theory]
    [InlineData("Up 3 minutes (health: unknown)")]
    [InlineData("Up 3 minutes (Healthy)")]
    [InlineData("Up 3 minutes (HEALTHY)")]
    [InlineData("Up 3 minutes (health: healthy)")]
    [InlineData("Up 3 minutes (health: unhealthy)")]
    [InlineData("Up 3 minutes (starting)")]
    [InlineData("Up 3 minutes (health:starting)")]
    [InlineData("Up 3 minutes (Paused)")]
    [InlineData("Up 3 minutes (none)")]
    [InlineData("Up 3 minutes healthy")]
    [InlineData("Up 3 minutes(healthy)")]
    public void ListStatusWithAnUnknownWordSaysNothing(string status) =>
        Assert.Null(ContainerHealth.FromListStatus("running", status));

    [Theory]
    [InlineData("exited")]
    [InlineData("created")]
    [InlineData("paused")]
    [InlineData("")]
    [InlineData(null)]
    public void ListStatusOfAContainerThatIsNotRunningSaysNothing(string? state) =>
        Assert.Null(ContainerHealth.FromListStatus(state, "Up 3 minutes (healthy)"));

    [Fact]
    public async Task ARefreshReadsHealthFromTheListWithoutAnyOtherRuntimeCall()
    {
        var healthy = new string('a', 64);
        var unhealthy = new string('b', 64);
        var none = new string('c', 64);
        var runner = new RecordingRunner(
            new(0, string.Join('\n',
                $$"""{"ID":"{{healthy}}","Names":"db","Image":"postgres","State":"running","Status":"Up 3 minutes (healthy)","Ports":""}""",
                $$"""{"ID":"{{unhealthy}}","Names":"web","Image":"nginx","State":"running","Status":"Up 3 minutes (unhealthy)","Ports":""}""",
                $$"""{"ID":"{{none}}","Names":"job","Image":"alpine","State":"running","Status":"Up 3 minutes","Ports":""}"""), ""),
            new(0, "", ""));

        var inventory = await new WslcClient(runner).ReadInventoryAsync(new(4, "Dev"), CancellationToken.None);

        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal(
            [ContainerHealthState.Healthy, ContainerHealthState.Unhealthy, null],
            inventory.Containers.Select(row => ContainerHealth.FromListStatus(row.State, row.Status)));
    }

    [Theory]
    [InlineData("healthy", ContainerHealthState.Healthy)]
    [InlineData("unhealthy", ContainerHealthState.Unhealthy)]
    [InlineData("starting", ContainerHealthState.Starting)]
    public void InspectReadsEachWordOfARunningContainer(string word, ContainerHealthState expected)
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            SetHealth(container, word, 3, ("", "2026-12-23T08:00:00Z"));
        }));

        Assert.Equal(new ContainerHealthReport(
            expected, 3, new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero)), report);
    }

    [Theory]
    [InlineData("healthy")]
    [InlineData("unhealthy")]
    [InlineData("starting")]
    public void AResultOfAStoppedContainerIsNotItsCurrentHealth(string word)
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
            SetHealth(container, word, 2, ("", "2026-12-23T08:00:00Z"))));

        Assert.Equal(ContainerHealthState.NotRunning, report.State);
        Assert.Equal(2, report.FailingStreak);
        Assert.NotNull(report.LastCheck);
    }

    [Fact]
    public void ACheckThatNeverStartedIsNotRunning()
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            container["State"]!.AsObject().Remove("Health");
            container["Config"]!["Healthcheck"] = JsonNode.Parse("""{"Test":["CMD-SHELL","true"]}""");
        }));

        Assert.Equal(new ContainerHealthReport(ContainerHealthState.NotRunning), report);
    }

    [Fact]
    public void ARunningContainerWithACheckButNoResultIsNotReported()
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            container["State"]!.AsObject().Remove("Health");
            container["Config"]!["Healthcheck"] = JsonNode.Parse("""{"Test":["CMD","true"]}""");
        }));

        Assert.Equal(new ContainerHealthReport(ContainerHealthState.NotReported), report);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AContainerWithoutHealthOrHealthcheckHasNoHealthCheck(bool nullInsteadOfMissing)
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            foreach (var (parent, name) in new[] { (container["State"]!.AsObject(), "Health"), (container["Config"]!.AsObject(), "Healthcheck") })
            {
                if (nullInsteadOfMissing)
                    parent[name] = null;
                else
                    parent.Remove(name);
            }
        }));

        Assert.Equal(new ContainerHealthReport(ContainerHealthState.NoHealthCheck), report);
    }

    [Fact]
    public void ASwitchedOffCheckHasNoHealthCheck()
    {
        // The fixture's Healthcheck is {"Test": ["NONE"]}, which is what a run without a check creates.
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            container["State"]!.AsObject().Remove("Health");
        }));

        Assert.Equal(new ContainerHealthReport(ContainerHealthState.NoHealthCheck), report);
    }

    [Fact]
    public void ACheckIsNeverSwitchedOffByAnythingButTheExactNoneTest()
    {
        foreach (var test in new[] { """["none"]""", """["NONE","x"]""", "[]", "null", """["CMD","NONE"]""" })
        {
            var report = ContainerHealth.FromInspect(Inspect(container =>
            {
                Running(container);
                container["State"]!.AsObject().Remove("Health");
                container["Config"]!["Healthcheck"] = JsonNode.Parse("""{"Test":""" + test + "}");
            }));

            Assert.Equal(ContainerHealthState.NotReported, report.State);
        }
    }

    [Fact]
    public void HealthWithoutAStatusIsNotReportedButKeepsWhatItReports()
    {
        foreach (var omit in new[] { true, false })
        {
            var report = ContainerHealth.FromInspect(Inspect(container =>
            {
                Running(container);
                var health = SetHealth(container, "healthy", 4, ("", "2026-12-23T08:00:00Z"));
                if (omit)
                    health.Remove("Status");
                else
                    health["Status"] = null;
            }));

            Assert.Equal(new ContainerHealthReport(
                ContainerHealthState.NotReported, 4, new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero)), report);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("Healthy")]
    [InlineData("HEALTHY")]
    [InlineData("healthy ")]
    [InlineData("ok")]
    public void AnUnknownWordIsNotReported(string word)
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            SetHealth(container, word, 0);
        }));

        Assert.Equal(ContainerHealthState.NotReported, report.State);
    }

    [Fact]
    public void TheEnginesNoneWordMeansNoHealthCheck()
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            SetHealth(container, "none", 0, ("", "2026-12-23T08:00:00Z"));
        }));

        Assert.Equal(new ContainerHealthReport(ContainerHealthState.NoHealthCheck), report);
    }

    [Fact]
    public void TheLastCheckIsTheNewestUsableTimeWhateverTheOrder()
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            SetHealth(container, "healthy", 0,
                ("", "2026-12-23T07:00:00.123456789Z"),
                ("", "2026-12-23T09:30:00+01:00"),
                ("", "0001-01-01T00:00:00Z"),
                ("", ""),
                ("", "not a time"),
                ("", "2026-12-23T07:59:59Z"));
        }));

        Assert.Equal(new DateTimeOffset(2026, 12, 23, 8, 30, 0, TimeSpan.Zero), report.LastCheck);
    }

    [Fact]
    public void WithoutAUsableTimeThereIsNoLastCheck()
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            SetHealth(container, "healthy", 0, ("2026-12-23T08:00:00Z", ""), ("", "0001-01-01T00:00:00Z"));
        }));

        Assert.Null(report.LastCheck);
        Assert.Equal(0, report.FailingStreak);
    }

    [Fact]
    public void ANegativeFailingStreakIsNotReported()
    {
        var report = ContainerHealth.FromInspect(Inspect(container =>
        {
            Running(container);
            SetHealth(container, "unhealthy", -1);
        }));

        Assert.Equal(ContainerHealthState.Unhealthy, report.State);
        Assert.Null(report.FailingStreak);
    }

    [Fact]
    public void TheParserDropsWhatAHealthCommandPrinted()
    {
        var inspect = Inspect(container => SetHealth(container, "unhealthy", 1, ("", "2026-12-23T08:00:00Z")));
        var results = inspect.State.Health!.Log;

        Assert.All(results, result => Assert.Equal("", result.Output));
        Assert.DoesNotContain(canary, JsonSerializer.Serialize(inspect), StringComparison.Ordinal);
        Assert.DoesNotContain(canary, JsonSerializer.Serialize(ContainerHealth.FromInspect(inspect)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("wrong-type")]
    public void AHealthResultWithoutTextOutputStillFailsTheContract(string change)
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        var result = array[0]!["State"]!["Health"]!["Log"]![0]!.AsObject();
        if (change == "missing")
            result.Remove("Output");
        else
            result["Output"] = change == "null" ? null : JsonValue.Create(1.5);

        Assert.Throws<FormatException>(() => WslcJson.ParseContainerInspect(array.ToJsonString()));
    }

    [Fact]
    public void AHealthStatusThatIsNotTextStillFailsTheContract()
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        array[0]!["State"]!["Health"]!["Status"] = JsonValue.Create(1.5);

        Assert.Throws<FormatException>(() => WslcJson.ParseContainerInspect(array.ToJsonString()));
    }

    [Fact]
    public void NoJsonViewShowsWhatAHealthCommandPrinted()
    {
        var raw = JsonNode.Parse(Fixture)!.AsArray();
        SetHealth(raw[0]!.AsObject(), "unhealthy", 1, ("", "2026-12-23T08:00:00Z"));
        raw[0]!["Config"]!["Env"] = new JsonArray("TOKEN=env-secret");
        var hidden = new ContainerInspectRedactor(raw.ToJsonString());
        var revealed = hidden.RevealEnvironmentValues();

        foreach (var text in new[] { hidden.Json, hidden.CopyJson(), revealed.Json, revealed.CopyJson() })
            Assert.DoesNotContain(canary, text, StringComparison.Ordinal);
        Assert.Contains("env-secret", revealed.Json, StringComparison.Ordinal);
        Assert.DoesNotContain("env-secret", hidden.Json, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(revealed.Json);
        var log = document.RootElement[0].GetProperty("State").GetProperty("Health").GetProperty("Log");
        Assert.Equal("<redacted>", log[0].GetProperty("Output").GetString());
        Assert.Equal("unhealthy", document.RootElement[0].GetProperty("State").GetProperty("Health").GetProperty("Status").GetString());
    }

    private static ContainerInspect Inspect(Action<JsonObject> change)
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        change(array[0]!.AsObject());
        return WslcJson.ParseContainerInspect(array.ToJsonString());
    }

    private static void Running(JsonObject container)
    {
        var state = container["State"]!.AsObject();
        state["Status"] = "running";
        state["Running"] = true;
    }

    // Each result is (Start, End); every result carries the canary as the command's output.
    private static JsonObject SetHealth(
        JsonObject container, string word, int streak, params (string Start, string End)[] results)
    {
        var log = new JsonArray();
        foreach (var (start, end) in results)
            log.Add(new JsonObject
            {
                ["Start"] = start, ["End"] = end, ["ExitCode"] = 1, ["Output"] = canary
            });
        var health = new JsonObject { ["Status"] = word, ["FailingStreak"] = streak, ["Log"] = log };
        container["State"]!["Health"] = health;
        return health;
    }

    private sealed class RecordingRunner(params CommandResult[] results) : ICommandRunner
    {
        private readonly Queue<CommandResult> queue = new(results);
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            return Task.FromResult(queue.Dequeue());
        }
    }
}
