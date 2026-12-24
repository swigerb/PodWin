using System.Globalization;
using System.Text.Json.Nodes;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerHealthPresentationTests
{
    private const string canary = "canary-health-output-secret";
    private static readonly IUiStrings english = LocalizationTests.English;
    private static string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"));

    [Theory]
    [InlineData("Up 3 minutes (healthy)", "Healthy")]
    [InlineData("Up 3 minutes (unhealthy)", "Unhealthy")]
    [InlineData("Up 12 seconds (health: starting)", "Starting")]
    public void ARowNameCarriesTheLocalizedHealthWordOnce(string status, string word)
    {
        var row = new ContainerSummary(new string('a', 64), "db", "postgres", "running", status, "");

        var name = ContainersViewModel.RowAccessibleName(row, english);

        Assert.Equal($"db, Running, {status[..status.IndexOf(" (", StringComparison.Ordinal)]}, Health: {word}, image postgres", name);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(name, word));
        Assert.DoesNotContain("(", name, StringComparison.Ordinal);
    }

    [Fact]
    public void AStaleRowNameKeepsTheStaleNoteAfterTheHealthWord()
    {
        var row = new ContainerSummary(new string('a', 64), "db", "postgres", "running", "Up 3 minutes (healthy)", "");

        Assert.Equal(
            "db, Running, Up 3 minutes, Health: Healthy, image postgres, last-known snapshot; stale",
            ContainersViewModel.RowAccessibleName(row, english, isSnapshotStale: true));
    }

    [Theory]
    [InlineData("running", "Up 3 minutes")]
    [InlineData("running", "Up 3 minutes (health: unknown)")]
    [InlineData("running", "Up (healthy) 3 minutes")]
    [InlineData("exited", "Exited (1) 3 minutes ago")]
    [InlineData("exited", "Up 3 minutes (healthy)")]
    public void ARowWithoutAHealthWordKeepsItsNameAndStatusAsTheyAre(string state, string status)
    {
        var row = new ContainerSummary(new string('a', 64), "db", "postgres", state, status, "");

        var name = ContainersViewModel.RowAccessibleName(row, english);

        Assert.DoesNotContain("Health:", name, StringComparison.Ordinal);
        Assert.Contains(status, name, StringComparison.Ordinal);
        Assert.Equal(status, ContainerHealthText.WithoutHealthWord(state, status));
    }

    [Theory]
    [InlineData("running", "Up 3 minutes (healthy)", "Up 3 minutes")]
    [InlineData("running", "Up 3 minutes (unhealthy)", "Up 3 minutes")]
    [InlineData("running", "Up 12 seconds (health: starting)", "Up 12 seconds")]
    [InlineData("running", "Up 3 minutes (healthy)  ", "Up 3 minutes")]
    public void TheListShowsTheHealthWordOnlyAsAnIconAndALocalizedWord(string state, string status, string expected) =>
        Assert.Equal(expected, ContainerHealthText.WithoutHealthWord(state, status));

    [Fact]
    public void EveryStateThatShowsAnIconHasAGlyphAToneAndAWord()
    {
        foreach (var (state, glyph, tone, word) in new[]
        {
            (ContainerHealthState.Healthy, "\uE930", PropertyRowTone.Success, "Healthy"),
            (ContainerHealthState.Unhealthy, "\uEA39", PropertyRowTone.Critical, "Unhealthy"),
            (ContainerHealthState.Starting, "\uE823", PropertyRowTone.Caution, "Starting")
        })
        {
            Assert.Equal(glyph, ContainerHealthText.Glyph(state));
            Assert.Equal(tone, ContainerHealthText.Tone(state));
            Assert.Equal(word, ContainerHealthText.Word(state, english));
            Assert.Equal("Health: " + word, ContainerHealthText.Name(state, english));
        }

        foreach (var state in new[] { ContainerHealthState.NotReported, ContainerHealthState.NoHealthCheck, ContainerHealthState.NotRunning })
        {
            Assert.Null(ContainerHealthText.Glyph(state));
            Assert.Equal(PropertyRowTone.None, ContainerHealthText.Tone(state));
        }

        Assert.Equal("No health check", ContainerHealthText.Word(ContainerHealthState.NoHealthCheck, english));
        Assert.Equal("Not running", ContainerHealthText.Word(ContainerHealthState.NotRunning, english));
        Assert.Equal("Not reported", ContainerHealthText.Word(ContainerHealthState.NotReported, english));
    }

    [Theory]
    [InlineData("healthy", 0, "Healthy", "\uE930", PropertyRowTone.Success)]
    [InlineData("unhealthy", 3, "Unhealthy", "\uEA39", PropertyRowTone.Critical)]
    [InlineData("starting", 1, "Starting", "\uE823", PropertyRowTone.Caution)]
    public async Task DetailsShowTheStateTheFailuresInARowAndTheLastCheck(
        string word, int streak, string expected, string glyph, PropertyRowTone tone)
    {
        var model = await LoadAsync(container =>
        {
            Running(container);
            SetHealth(container, word, streak, "2026-12-23T08:00:00Z");
        });

        var health = Assert.Single(model.RuntimeImageRows, row => row.Key == "Health");
        Assert.Equal("Health", health.Label);
        Assert.Equal(expected, health.Value);
        Assert.Equal(glyph, health.Glyph);
        Assert.Equal(tone, health.GlyphTone);
        var failures = Assert.Single(model.RuntimeImageRows, row => row.Key == "HealthFailures");
        Assert.Equal("Failures in a row", failures.Label);
        Assert.Equal(streak.ToString(CultureInfo.CurrentCulture), failures.Value);
        var lastCheck = Assert.Single(model.RuntimeImageRows, row => row.Key == "HealthLastCheck");
        Assert.Equal("Last health check", lastCheck.Label);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero).ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            lastCheck.Value);
        Assert.Equal("2026-12-23T08:00:00.0000000+00:00", lastCheck.ValueTooltip);
        Assert.Equal(
            ["Name", "Id", "Image", "Created", "State", "Health", "HealthFailures", "HealthLastCheck", "ExitCode", "User", "WorkingDirectory"],
            model.RuntimeImageRows.Select(row => row.Key));
    }

    [Fact]
    public async Task ARunningContainerWithoutAnyHealthCheckShowsOneRowThatSaysSo()
    {
        var model = await LoadAsync(container =>
        {
            Running(container);
            container["State"]!.AsObject().Remove("Health");
            container["Config"]!.AsObject().Remove("Healthcheck");
        });

        var health = Assert.Single(model.RuntimeImageRows, row => row.Key.StartsWith("Health", StringComparison.Ordinal));
        Assert.Equal("No health check", health.Value);
        Assert.Null(health.Glyph);
        Assert.DoesNotContain(model.RuntimeImageRows, row => row.Key is "HealthFailures" or "HealthLastCheck");
    }

    [Fact]
    public async Task ACheckWithoutAnyResultIsNotReportedAndHasNoInventedFigures()
    {
        var model = await LoadAsync(container =>
        {
            Running(container);
            container["State"]!.AsObject().Remove("Health");
            container["Config"]!["Healthcheck"] = JsonNode.Parse("""{"Test":["CMD-SHELL","true"]}""");
        });

        var health = Assert.Single(model.RuntimeImageRows, row => row.Key.StartsWith("Health", StringComparison.Ordinal));
        Assert.Equal("Not reported", health.Value);
        Assert.Null(health.Glyph);
    }

    [Fact]
    public async Task HealthWithoutAWordIsNotReportedButStillShowsWhatTheRuntimeReported()
    {
        var model = await LoadAsync(container =>
        {
            Running(container);
            SetHealth(container, "healthy", 2, "2026-12-23T08:00:00Z").Remove("Status");
        });

        Assert.Equal("Not reported", Assert.Single(model.RuntimeImageRows, row => row.Key == "Health").Value);
        Assert.Equal("2", Assert.Single(model.RuntimeImageRows, row => row.Key == "HealthFailures").Value);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero).ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            Assert.Single(model.RuntimeImageRows, row => row.Key == "HealthLastCheck").Value);
    }

    [Fact]
    public async Task AStoppedContainerNeverShowsAnEarlierResultAsItsHealth()
    {
        var model = await LoadAsync(container => SetHealth(container, "healthy", 0, "2026-12-23T08:00:00Z"));

        var health = Assert.Single(model.RuntimeImageRows, row => row.Key == "Health");
        Assert.Equal("Not running", health.Value);
        Assert.Null(health.Glyph);
        Assert.Equal(PropertyRowTone.None, health.GlyphTone);
    }

    [Fact]
    public async Task WhatAHealthCommandPrintedReachesNoRowNoTextAndNoJsonView()
    {
        var model = await LoadAsync(container =>
        {
            Running(container);
            SetHealth(container, "unhealthy", 1, "2026-12-23T08:00:00Z");
        });
        model.RevealEnvironmentValues();

        var everything = string.Join('\n',
            model.RuntimeImageRows.Concat(model.NetworkingMountRows).Select(row => row.Label + row.Value + row.ValueTooltip),
            model.Overview, model.Json, model.CopyJson(), model.Status);
        Assert.DoesNotContain(canary, everything, StringComparison.Ordinal);
        Assert.True(model.EnvironmentValuesRevealed);
    }

    [Fact]
    public async Task TheStoppedFixtureContainerReadsNotRunningAndFailsNothing()
    {
        var model = new ContainerDetailsViewModel(english, _ => Task.FromResult(Fixture));

        await model.LoadAsync(CancellationToken.None);

        Assert.True(model.HasInspect);
        Assert.Equal("Not running", Assert.Single(model.RuntimeImageRows, row => row.Key == "Health").Value);
    }

    private static async Task<ContainerDetailsViewModel> LoadAsync(Action<JsonObject> change)
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        change(array[0]!.AsObject());
        var model = new ContainerDetailsViewModel(english, _ => Task.FromResult(array.ToJsonString()));
        await model.LoadAsync(CancellationToken.None);
        Assert.True(model.HasInspect);
        return model;
    }

    private static void Running(JsonObject container)
    {
        var state = container["State"]!.AsObject();
        state["Status"] = "running";
        state["Running"] = true;
    }

    private static JsonObject SetHealth(JsonObject container, string word, int streak, string end)
    {
        var health = new JsonObject
        {
            ["Status"] = word,
            ["FailingStreak"] = streak,
            ["Log"] = new JsonArray(new JsonObject
            {
                ["Start"] = "", ["End"] = end, ["ExitCode"] = 1, ["Output"] = canary
            })
        };
        container["State"]!["Health"] = health;
        return health;
    }
}
