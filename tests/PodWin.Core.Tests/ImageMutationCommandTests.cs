using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ImageMutationCommandTests
{
    private const string imageId =
        "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuilderUsesExactSessionAndFullIdWithForceOnlyWhenConfirmed(bool force)
    {
        var arguments = ImageMutationCommandBuilder.BuildRemove(
            session, imageId, force, capable);

        var expected = new List<string>
            { "--session", session.Name, "image", "remove", imageId, "--no-prune" };
        if (force)
            expected.Add("--force");
        Assert.Equal(expected, arguments);
        Assert.Equal(force ? 1 : 0, arguments.Count(argument => argument == "--force"));
    }

    [Theory]
    [InlineData("aaaaaaaaaaaa")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("--all")]
    [InlineData("-f")]
    [InlineData("")]
    [InlineData("example/web:stable")]
    public void BuilderRejectsAnythingOtherThanOneExactFullImageId(string invalidImageId)
    {
        Assert.Throws<ArgumentException>(() =>
            ImageMutationCommandBuilder.BuildRemove(
                session, invalidImageId, false, capable));
    }

    [Theory]
    [InlineData("-x")]
    [InlineData(" ")]
    [InlineData("line\nbreak")]
    public void BuilderRejectsUnsafeSessionNames(string sessionName)
    {
        var invalidSession = session with { Name = sessionName };

        Assert.Throws<ArgumentException>(() =>
            ImageMutationCommandBuilder.BuildRemove(
                invalidSession, imageId, false, capable));
    }

    [Theory]
    [InlineData("3.0.3", 26300, RuntimeArchitecture.X64, true)]
    [InlineData("3.0.4", 22621, RuntimeArchitecture.X64, true)]
    [InlineData("3.0.5", 26300, RuntimeArchitecture.X64, true)]
    [InlineData("3.1.0", 26300, RuntimeArchitecture.X64, true)]
    [InlineData(null, 26300, RuntimeArchitecture.X64, false)]
    [InlineData("3.0.4", 22620, RuntimeArchitecture.X64, false)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.Arm64, true)]
    [InlineData("3.0.4", 28000, RuntimeArchitecture.Arm64, true)]
    [InlineData("3.0.4", 28100, RuntimeArchitecture.X64, true)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.Unknown, false)]
    public void BuilderReportsTheReviewedCapabilityReasons(
        string? version, int build, RuntimeArchitecture architecture, bool available)
    {
        var context = capable with
        {
            ClientVersion = version, WindowsBuild = build, Architecture = architecture
        };

        if (available)
            Assert.NotEmpty(ImageMutationCommandBuilder.BuildRemove(
                session, imageId, false, context));
        else
            Assert.NotEmpty(Assert.Throws<NotSupportedException>(() =>
                ImageMutationCommandBuilder.BuildRemove(
                    session, imageId, false, context)).Message);
    }

    [Theory]
    [InlineData(0, "Deleted: sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n",
        "", ImageMutationItemStatus.Succeeded, null)]
    [InlineData(1, "", "No such image: missing", ImageMutationItemStatus.Failed, "ImageNotFound")]
    [InlineData(7, "", "unexpected engine failure", ImageMutationItemStatus.Unknown, "UnknownRuntimeOutcome")]
    [InlineData(0, "", "", ImageMutationItemStatus.Unknown, "UnknownRuntimeOutcome")]
    [InlineData(0, "Deleted: sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\n",
        "", ImageMutationItemStatus.Unknown, "UnknownRuntimeOutcome")]
    [InlineData(0, "Deleted: sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n",
        "warning", ImageMutationItemStatus.Unknown, "UnknownRuntimeOutcome")]
    public async Task CliPortRequiresAnUnambiguousConfirmationOfTheExactId(
        int exitCode,
        string output,
        string error,
        ImageMutationItemStatus status,
        string? errorCode)
    {
        var runner = new FakeRunner(new(exitCode, output, error));

        var result = await new WslcImageMutationPort(runner, session, capable)
            .RemoveImageAsync(imageId, false, CancellationToken.None);

        Assert.Equal(status, result.Status);
        Assert.Equal(errorCode, result.ErrorCode);
        Assert.Equal(["--session", session.Name, "image", "remove", imageId, "--no-prune"],
            Assert.Single(runner.Arguments));
    }

    [Fact]
    public async Task CliPortRefusesAnInUseImageWithoutForce()
    {
        var runner = new FakeRunner(new(1, "", "image is being used by running container"));

        await Assert.ThrowsAsync<ImageMutationInUseException>(() =>
            new WslcImageMutationPort(runner, session, capable)
                .RemoveImageAsync(imageId, false, CancellationToken.None));
        Assert.DoesNotContain("--force", Assert.Single(runner.Arguments));
    }

    [Theory]
    [InlineData("image is referenced in multiple repositories", "ImageReferencedMultipleTimes")]
    [InlineData("session Dev & Test not found", "SessionNotFound")]
    [InlineData("image session-cache not found", "ImageNotFound")]
    [InlineData("runtime conflict deleting image", "ImageRemovalConflict")]
    public async Task CliPortLabelsRuntimeFailureReasonsPrecisely(string error, string expectedCode)
    {
        var result = await new WslcImageMutationPort(
                new FakeRunner(new(1, "", error)), session, capable)
            .RemoveImageAsync(imageId, false, CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Failed, result.Status);
        Assert.Equal(expectedCode, result.ErrorCode);
    }

    [Fact]
    public async Task CliPortCarriesExplicitForceOptIn()
    {
        var runner = new FakeRunner(new(0, $"Deleted: {imageId}\n", ""));

        var result = await new WslcImageMutationPort(runner, session, capable)
            .RemoveImageAsync(imageId, true, CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Succeeded, result.Status);
        var arguments = Assert.Single(runner.Arguments);
        Assert.Equal("--force", arguments[^1]);
    }

    [Fact]
    public async Task CliPortNeverTagsThroughTheCommandLineAndSaysThatNothingWasSent()
    {
        var runner = new FakeRunner(new(0, "", ""));

        var result = await new WslcImageMutationPort(runner, session, capable)
            .TagImageAsync(imageId, "example/web:local", CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Failed, result.Status);
        Assert.Equal(ImageTagNotSentReasons.NoOwner, result.ErrorCode);
        Assert.Empty(runner.Arguments);
    }

    [Fact]
    public void TagPlannerKeepsAnExplicitDigestDestinationGuard()
    {
        var source = SourceTree.Read(@"src\PodWin.Core\ImageMutationPlanner.cs");
        Assert.Contains("targetReference.Contains('@')", source, StringComparison.Ordinal);
        Assert.Contains("Tag destinations cannot contain a digest.", source, StringComparison.Ordinal);
    }

    private sealed class FakeRunner(CommandResult result) : ICommandRunner
    {
        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Arguments.Add(arguments.ToArray());
            return Task.FromResult(result);
        }
    }
}
