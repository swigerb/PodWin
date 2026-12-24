using System.Collections.Immutable;
using PodWin.Core.Catalog;

namespace PodWin.Core.Tests.Catalog;

// The starters that are marked sandboxFriendly, found by the reference of an image, and what a starter shows for the trial. The
// Images list and the starters list use this one rule.
public sealed class SandboxTrialStartersTests
{
    private const string catalogPath = @"src\PodWin.App\Assets\Catalog\safe-starters.json";

    // The real catalog of the package, read from its file.
    private static SafeStartersCatalog Shipped()
    {
        var result = SafeStartersCatalogLoader.Load(File.ReadAllBytes(Path.Combine(SourceTree.Root(), catalogPath)));
        Assert.True(result.IsLoaded, result.Refusal?.Reason.ToString());
        return result.Catalog!;
    }

    [Fact]
    public void EveryShippedStarterIsFoundByItsPullReferenceExactlyWhenItIsMarkedSandboxFriendly()
    {
        var catalog = Shipped();
        var starters = new SandboxTrialStarters(catalog);

        Assert.Contains(catalog.Items, item => item.SandboxFriendly);
        Assert.Contains(catalog.Items, item => !item.SandboxFriendly);
        foreach (var item in catalog.Items)
        {
            var found = starters.Find(item.PullReference);
            if (item.SandboxFriendly)
                Assert.Same(item, found);
            else
                Assert.Null(found);
            Assert.Equal(item.SandboxFriendly, starters.IsSandboxFriendly(item.PullReference));
        }
    }

    // WSLc lists an image the way Docker names it: no docker.io, and no library/ for an official image.
    [Theory]
    [InlineData("alpine:latest", "alpine-latest")]
    [InlineData("alpine", "alpine-latest")]
    [InlineData("library/alpine:latest", "alpine-latest")]
    [InlineData("docker.io/library/alpine:latest", "alpine-latest")]
    [InlineData("index.docker.io/library/alpine:latest", "alpine-latest")]
    [InlineData("ubuntu:24.04", "ubuntu-24-04")]
    [InlineData("python:3.13-slim", "python-3-13")]
    [InlineData("mcr.microsoft.com/dotnet/sdk:10.0", "dotnet-sdk-10")]
    [InlineData("quay.io/fedora/fedora:latest", "fedora-latest")]
    public void AnImageIsFoundWhicheverWayItsReferenceIsWritten(string reference, string expectedId)
    {
        var starters = new SandboxTrialStarters(Shipped());

        Assert.Equal(expectedId, starters.Find(reference)?.Id);
    }

    [Theory]
    [InlineData("nginx:alpine")]
    [InlineData("postgres:17-alpine")]
    [InlineData("alpine:3.20")]
    [InlineData("alpine:edge")]
    [InlineData("ubuntu")]
    [InlineData("ubuntu:latest")]
    [InlineData("dotnet/sdk:10.0")]
    [InlineData("example.com/alpine:latest")]
    [InlineData("quay.io/library/alpine:latest")]
    [InlineData("alpine@sha256:0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("docker.io/library/alpine:latest@sha256:0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("Alpine:latest")]
    [InlineData("alpine:")]
    [InlineData("")]
    [InlineData("<none>:<none>")]
    [InlineData(" alpine:latest")]
    [InlineData(null)]
    public void ARelatedOrMalformedReferenceIsNotAStarterImage(string? reference)
    {
        var starters = new SandboxTrialStarters(Shipped());

        Assert.Null(starters.Find(reference));
        Assert.False(starters.IsSandboxFriendly(reference));
    }

    [Fact]
    public void AStarterThatIsNotMarkedIsNeverFoundEvenWhenItsReferenceIsWrittenShort()
    {
        var starters = new SandboxTrialStarters(Shipped());

        Assert.Null(starters.Find("nginx:alpine"));
        Assert.Null(starters.Find("docker.io/library/nginx:alpine"));
        Assert.Null(starters.Find("mcr.microsoft.com/dotnet/aspnet:10.0"));
        Assert.Null(SandboxTrialStarters.Empty.Find("alpine:latest"));
    }

    [Theory]
    [InlineData(true, true, RuntimeArchitecture.X64, SandboxTrialOffer.Offered)]
    [InlineData(true, true, RuntimeArchitecture.Arm64, SandboxTrialOffer.ArchitectureNotice)]
    [InlineData(true, false, RuntimeArchitecture.X64, SandboxTrialOffer.NotOffered)]
    [InlineData(true, false, RuntimeArchitecture.Arm64, SandboxTrialOffer.NotOffered)]
    [InlineData(false, true, RuntimeArchitecture.X64, SandboxTrialOffer.NotOffered)]
    [InlineData(false, true, RuntimeArchitecture.Arm64, SandboxTrialOffer.NotOffered)]
    // A PC whose processor is not known has nothing to compare, so the link is shown and the trial's own check decides.
    [InlineData(true, true, RuntimeArchitecture.Unknown, SandboxTrialOffer.Offered)]
    public void AStarterOffersTheTrialOnceItsImageIsThereAndRunsOnThisPc(
        bool sandboxFriendly, bool imageIsPresent, RuntimeArchitecture host, SandboxTrialOffer expected)
    {
        // An image for x64 only, as the SQL Server starter is.
        var starter = Starter(sandboxFriendly, ["linux/amd64"]);

        Assert.Equal(expected, SandboxTrialStarters.OfferFor(starter, imageIsPresent, host));
    }

    [Fact]
    public void AStarterForBothProcessorsOffersTheTrialOnBoth()
    {
        var starter = Starter(sandboxFriendly: true, ["linux/amd64", "linux/arm64"]);

        Assert.Equal(SandboxTrialOffer.Offered, SandboxTrialStarters.OfferFor(starter, true, RuntimeArchitecture.X64));
        Assert.Equal(SandboxTrialOffer.Offered, SandboxTrialStarters.OfferFor(starter, true, RuntimeArchitecture.Arm64));
    }

    [Fact]
    public void EveryShippedSandboxFriendlyStarterHasAnImageForBothProcessorsSoTheNoticeIsNeverNeededToday()
    {
        // If a starter ever gets one processor only, this test says so and the notice and its text are what people see.
        var starters = new SandboxTrialStarters(Shipped());

        foreach (var item in Shipped().Items.Where(item => item.SandboxFriendly))
        {
            Assert.Equal(SandboxTrialOffer.Offered, SandboxTrialStarters.OfferFor(item, true, RuntimeArchitecture.X64));
            Assert.Equal(SandboxTrialOffer.Offered, SandboxTrialStarters.OfferFor(item, true, RuntimeArchitecture.Arm64));
            Assert.NotNull(starters.Find(item.PullReference));
        }
    }

    private static StarterImageItem Starter(bool sandboxFriendly, string[] architectures) => new(
        "example", "Example", "category", "docker.io", "library/example", "latest", "docker.io/library/example:latest",
        StarterTrustBadge.DockerOfficial, "Docker", "An example.", [.. architectures], StarterLaunchKind.Shell, sandboxFriendly,
        new("example", [], [], [], []));
}
