using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ImageInspectTests
{
    private static string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "image-inspect.json"));

    [Fact]
    public async Task ImageInspectUsesExactSessionAndReturnsTypedDataWithExtensions()
    {
        var runner = new FakeRunner(new(0, Fixture, ""));
        var image = await new WslcClient(runner).InspectImageAsync(new(4, "Dev & Test"), "fixture:tag", CancellationToken.None);
        Assert.Equal(["--session", "Dev & Test", "image", "inspect", "--format", "json", "fixture:tag"], runner.Arguments!);
        Assert.Equal("sha256:synthetic-image", image.Id);
        Assert.Equal(4096, image.Size);
        Assert.Equal(["example.invalid/podwin/synthetic:fixture"], image.RepoTags!);
        Assert.Null(image.RepoDigests);
        Assert.Equal("synthetic", image.Metadata!["fixture"]);
        Assert.Equal(["fixture"], image.Config!.Cmd!);
        Assert.Equal(["FIXTURE=REDACTED"], image.Config.Env!);
        Assert.Equal("layers", image.RootFS!.Type);
        Assert.Empty(image.RootFS.Layers!);
        Assert.True(image.Config.AdditionalFields["FutureConfig"].GetBoolean());
        Assert.Equal(1, image.RootFS.AdditionalFields["FutureRoot"].GetInt32());
        Assert.Equal(2, image.AdditionalFields["FutureImage"].GetProperty("revision").GetInt32());
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    [InlineData("[{\"Id\":\"sensitive-payload\"")]
    public async Task InvalidFramingAndMissingTargetsFailWithoutPayloadInErrors(string output)
    {
        var runner = new FakeRunner(new(0, output, ""));
        var error = await Assert.ThrowsAsync<FormatException>(() =>
            new WslcClient(runner).InspectImageAsync(new(1, "test"), "fixture", CancellationToken.None));
        Assert.DoesNotContain("sensitive-payload", error.ToString());
    }

    [Theory]
    [InlineData("Id", null)]
    [InlineData("Id", "null")]
    [InlineData("Id", "\" \"")]
    [InlineData("Size", "\"4096\"")]
    [InlineData("Size", "-1")]
    [InlineData("Size", "1.5")]
    [InlineData("Size", "9223372036854775808")]
    [InlineData("Config", "[]")]
    [InlineData("Config", "{\"StopSignal\":\"\",\"User\":\"\",\"WorkingDir\":\"\",\"Env\":[null]}")]
    [InlineData("Config", "{\"StopSignal\":\"\",\"User\":\"\",\"WorkingDir\":\"\",\"Volumes\":{\"/fixture\":null}}")]
    [InlineData("RootFS", "{\"Type\":false}")]
    [InlineData("RepoTags", "[null]")]
    [InlineData("Metadata", "{\"key\":null}")]
    public void SchemaDriftIsRejected(string field, string? replacement)
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        if (replacement is null)
            array[0]!.AsObject().Remove(field);
        else
            array[0]![field] = JsonNode.Parse(replacement);
        Assert.Throws<FormatException>(() => WslcJson.ParseImageInspect(array.ToJsonString()));
    }

    [Fact]
    public void DuplicateFieldsAndMultipleResultsAreRejectedButOptionalFieldsMayBeAbsent()
    {
        Assert.Throws<FormatException>(() => WslcJson.ParseImageInspect(Fixture.Replace(
            "\"Size\": 4096", "\"Size\": 4096, \"Size\": 1", StringComparison.Ordinal)));
        var array = JsonNode.Parse(Fixture)!.AsArray();
        array.Add(array[0]!.DeepClone());
        Assert.Throws<FormatException>(() => WslcJson.ParseImageInspect(array.ToJsonString()));
        array.RemoveAt(1);
        foreach (var field in new[] { "RepoTags", "RepoDigests", "Metadata", "Config", "RootFS" })
            array[0]!.AsObject().Remove(field);
        Assert.Null(WslcJson.ParseImageInspect(array.ToJsonString()).Config);
    }

    [Fact]
    public async Task InvalidSessionAndCancellationPreventInvocation()
    {
        var runner = new FakeRunner(new(0, Fixture, ""));
        var client = new WslcClient(runner);
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            client.InspectImageAsync(new(1, "--default"), "fixture", CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.InspectImageAsync(new(1, "test"), "fixture", canceled.Token));
        Assert.Null(runner.Arguments);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("--all")]
    public async Task InvalidTargetNeverInvokesRunner(string target)
    {
        var runner = new FakeRunner(new(0, Fixture, ""));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            new WslcClient(runner).InspectImageAsync(new(1, "test"), target, CancellationToken.None));
        Assert.Null(runner.Arguments);
    }

    [Theory]
    [InlineData(1, "[]")]
    [InlineData(5, null)]
    public async Task NonzeroExitRejectsEvenValidPartialOutputAndRedactsStderr(int exitCode, string? output)
    {
        var runner = new FakeRunner(new(exitCode, output ?? Fixture, "sensitive-payload"));
        var error = await Assert.ThrowsAsync<WslcCommandException>(() =>
            new WslcClient(runner).InspectImageAsync(new(1, "test"), "fixture", CancellationToken.None));
        Assert.Equal(exitCode, error.ExitCode);
        Assert.DoesNotContain("sensitive-payload", error.ToString());
    }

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
