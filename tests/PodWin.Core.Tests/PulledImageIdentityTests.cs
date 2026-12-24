using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class PulledImageIdentityTests
{
    private static string Id(char digit) => "sha256:" + new string(digit, 64);

    private static ImageSummary Row(string repository, string tag, char digit = 'a') => new(Id(digit), repository, tag, "1 MB");

    [Theory]
    [InlineData("docker.io/library/nginx:alpine", "nginx", "alpine")]
    [InlineData("docker.io/library/nginx:alpine", "docker.io/library/nginx", "alpine")]
    [InlineData("docker.io/library/nginx:alpine", "docker.io/nginx", "alpine")]
    [InlineData("docker.io/library/nginx:alpine", "library/nginx", "alpine")]
    [InlineData("docker.io/valkey/valkey:8-alpine", "valkey/valkey", "8-alpine")]
    [InlineData("docker.io/valkey/valkey:8-alpine", "docker.io/valkey/valkey", "8-alpine")]
    [InlineData("mcr.microsoft.com/dotnet/aspire-dashboard:latest", "mcr.microsoft.com/dotnet/aspire-dashboard", "latest")]
    [InlineData("quay.io/prometheus/prometheus:latest", "quay.io/prometheus/prometheus", "latest")]
    [InlineData("nginx:alpine", "docker.io/library/nginx", "alpine")]
    [InlineData("index.docker.io/library/nginx:alpine", "nginx", "alpine")]
    [InlineData("docker.io/library/nginx", "nginx", "latest")]
    [InlineData("localhost:5000/app:1", "localhost:5000/app", "1")]
    public void TheRowOfTheSameImageIsFoundWhicheverWayDockerWritesItsName(string pulled, string repository, string tag)
    {
        var row = Row(repository, tag);

        var match = PulledImageIdentity.Find(pulled, [Row("other/web", "1", 'b'), row, Row("nginx", "stable", 'c')]);

        Assert.Same(row, match.Image);
        Assert.Equal(PulledImageProblem.None, match.Problem);
        Assert.True(match.IsIdentified);
    }

    [Theory]
    [InlineData("docker.io/library/nginx:alpine", "example.com/nginx", "alpine")]
    [InlineData("docker.io/library/nginx:alpine", "quay.io/nginx", "alpine")]
    [InlineData("docker.io/library/nginx:alpine", "someone/nginx", "alpine")]
    [InlineData("docker.io/library/nginx:alpine", "nginx", "latest")]
    [InlineData("docker.io/library/nginx:alpine", "nginx", "Alpine")]
    [InlineData("docker.io/library/nginx:alpine", "nginx-extra", "alpine")]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:10.0", "dotnet/aspnet", "10.0")]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:10.0", "mcr.microsoft.com/dotnet/aspnet", "10")]
    [InlineData("quay.io/prometheus/prometheus:latest", "docker.io/prometheus/prometheus", "latest")]
    [InlineData("localhost:5000/app:1", "localhost:5001/app", "1")]
    public void ARowOfAnotherRegistryRepositoryOrTagIsNeverTaken(string pulled, string repository, string tag)
    {
        var match = PulledImageIdentity.Find(pulled, [Row(repository, tag)]);

        Assert.Null(match.Image);
        Assert.Equal(PulledImageProblem.NoRow, match.Problem);
        Assert.False(match.IsIdentified);
    }

    [Fact]
    public void AnEmptyListAndAListWithOnlyDanglingRowsHaveNoRow()
    {
        Assert.Equal(PulledImageProblem.NoRow, PulledImageIdentity.Find("docker.io/library/nginx:alpine", []).Problem);
        Assert.Equal(
            PulledImageProblem.NoRow,
            PulledImageIdentity.Find("docker.io/library/nginx:alpine", [Row("<none>", "<none>"), Row("", ""), Row("nginx", "<none>")]).Problem);
    }

    [Fact]
    public void TwoRowsThatLookTheSameAreNotGuessedBetween()
    {
        var match = PulledImageIdentity.Find(
            "docker.io/library/nginx:alpine", [Row("nginx", "alpine", 'a'), Row("docker.io/library/nginx", "alpine", 'b')]);

        Assert.Null(match.Image);
        Assert.Equal(PulledImageProblem.MoreThanOneRow, match.Problem);
    }

    [Fact]
    public void TheSameImageListedTwiceIsStillTwoRows()
    {
        var match = PulledImageIdentity.Find(
            "docker.io/library/nginx:alpine", [Row("nginx", "alpine"), Row("nginx", "alpine")]);

        Assert.Equal(PulledImageProblem.MoreThanOneRow, match.Problem);
    }

    [Theory]
    [InlineData("sha256:abc")]
    [InlineData("abcdef123456")]
    [InlineData("sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("")]
    public void AnIdThatIsNotAFullDigestCannotPinTheImage(string id)
    {
        var match = PulledImageIdentity.Find("docker.io/library/nginx:alpine", [new ImageSummary(id, "nginx", "alpine", "1 MB")]);

        Assert.Null(match.Image);
        Assert.Equal(PulledImageProblem.IdNotFullDigest, match.Problem);
    }

    [Theory]
    [InlineData("docker.io/library/nginx@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("docker.io/library/nginx:alpine@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("")]
    [InlineData(":alpine")]
    [InlineData("nginx:")]
    public void AReferenceWithADigestOrWithoutARepositoryOrTagIsNotSupported(string reference)
    {
        var match = PulledImageIdentity.Find(reference, [Row("nginx", "alpine")]);

        Assert.Null(match.Image);
        Assert.Equal(PulledImageProblem.ReferenceNotSupported, match.Problem);
    }

    [Theory]
    [InlineData("nginx:alpine", "docker.io/library/nginx:alpine")]
    [InlineData("nginx", "docker.io/library/nginx:latest")]
    [InlineData("valkey/valkey:8", "docker.io/valkey/valkey:8")]
    [InlineData("quay.io/prometheus/prometheus:v3", "quay.io/prometheus/prometheus:v3")]
    [InlineData("localhost/app:1", "localhost/app:1")]
    [InlineData("localhost:5000/app", "localhost:5000/app:latest")]
    [InlineData("index.docker.io/nginx:1", "docker.io/library/nginx:1")]
    public void TheCanonicalFormIsTheOneThatDockerWrites(string reference, string expected) =>
        Assert.Equal(expected, PulledImageIdentity.Canonical(reference));

    // The catalog's own references are what the flow looks for after a pull, so each one has to have a canonical form.
    [Fact]
    public void EveryShippedStarterReferenceHasACanonicalFormThatItsOwnRowMatches()
    {
        var catalog = Catalog.ShippedSafeStartersCatalogTests.Shipped().Catalog!;

        foreach (var item in catalog.Items)
        {
            Assert.NotNull(PulledImageIdentity.Canonical(item.PullReference));
            var familiar = item.Registry == "docker.io" ? item.Repository.Replace("library/", "", StringComparison.Ordinal) : $"{item.Registry}/{item.Repository}";
            Assert.True(
                PulledImageIdentity.Find(item.PullReference, [Row(familiar, item.DefaultTag)]).IsIdentified,
                item.PullReference);
            Assert.True(
                PulledImageIdentity.Find(item.PullReference, [Row($"{item.Registry}/{item.Repository}", item.DefaultTag)]).IsIdentified,
                item.PullReference);
        }
    }
}
