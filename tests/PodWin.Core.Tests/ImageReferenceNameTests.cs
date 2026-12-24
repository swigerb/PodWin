using PodWin.Core;
using PodWin.Core.Policy;

namespace PodWin.Core.Tests;

// Which spellings of an image name are one name. Docker reads nginx:latest, library/nginx:latest, docker.io/library/nginx:latest
// and index.docker.io/library/nginx:latest as one name and lists the short form. The expected texts below are written out by hand
// from that rule, and nothing here calls the function that is tested to compute them.
public sealed class ImageReferenceNameTests
{
    // Typed or archived spelling, and what the list of WSLc shows for it.
    [Theory]
    [InlineData("nginx:latest", "nginx:latest")]
    [InlineData("library/nginx:latest", "nginx:latest")]
    [InlineData("docker.io/nginx:latest", "nginx:latest")]
    [InlineData("docker.io/library/nginx:latest", "nginx:latest")]
    [InlineData("index.docker.io/nginx:latest", "nginx:latest")]
    [InlineData("index.docker.io/library/nginx:latest", "nginx:latest")]
    [InlineData("example/web:v1", "example/web:v1")]
    [InlineData("docker.io/example/web:v1", "example/web:v1")]
    [InlineData("index.docker.io/example/web:v1", "example/web:v1")]
    // Docker leaves library/ in place when more than one part follows it.
    [InlineData("library/team/app:1", "library/team/app:1")]
    [InlineData("docker.io/library/team/app:1", "library/team/app:1")]
    [InlineData("index.docker.io/library/team/app:1", "library/team/app:1")]
    [InlineData("docker.io/library/library:1", "library:1")]
    // Another registry keeps its name, whatever its path looks like.
    [InlineData("quay.io/nginx:latest", "quay.io/nginx:latest")]
    [InlineData("quay.io/library/nginx:latest", "quay.io/library/nginx:latest")]
    [InlineData("ghcr.io/example/web:v1", "ghcr.io/example/web:v1")]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:10.0", "mcr.microsoft.com/dotnet/aspnet:10.0")]
    [InlineData("localhost/nginx:latest", "localhost/nginx:latest")]
    [InlineData("localhost:5000/nginx:latest", "localhost:5000/nginx:latest")]
    [InlineData("registry.example:5000/team/image:Release_1", "registry.example:5000/team/image:Release_1")]
    // The registry host is compared exactly, as Docker does: these are servers of their own.
    [InlineData("registry-1.docker.io/library/nginx:latest", "registry-1.docker.io/library/nginx:latest")]
    [InlineData("docker.io:443/library/nginx:latest", "docker.io:443/library/nginx:latest")]
    [InlineData("Docker.io/library/nginx:latest", "Docker.io/library/nginx:latest")]
    [InlineData("Example.com/app:1", "Example.com/app:1")]
    public void TheListShowsEverySpellingOfADockerHubNameInItsShortForm(string spelled, string listed) =>
        Assert.Equal(listed, ImageReferenceName.Listed(spelled));

    [Theory]
    [InlineData("nginx:latest", "nginx:latest")]
    [InlineData("library/nginx:latest", "nginx:latest")]
    [InlineData("docker.io/library/nginx:latest", "nginx:latest")]
    [InlineData("index.docker.io/library/nginx:latest", "nginx:latest")]
    [InlineData("library/team/app:1", "library/team/app:1")]
    [InlineData("quay.io/nginx:latest", "quay.io/nginx:latest")]
    [InlineData("localhost:5000/nginx:latest", "localhost:5000/nginx:latest")]
    public void WritingAListedNameAgainChangesNothing(string spelled, string listed)
    {
        Assert.Equal(listed, ImageReferenceName.Listed(ImageReferenceName.Listed(spelled)));
        Assert.Equal(ImageReferenceName.Full(spelled), ImageReferenceName.Full(listed));
    }

    // Every spelling of one name, and the same name listed as a repository and a tag the way a row of the list is written.
    [Theory]
    [InlineData("nginx:latest", "docker.io/library/nginx:latest")]
    [InlineData("example/web:v1", "docker.io/example/web:v1")]
    [InlineData("library/team/app:1", "docker.io/library/team/app:1")]
    [InlineData("quay.io/nginx:latest", "quay.io/nginx:latest")]
    [InlineData("localhost:5000/app:1", "localhost:5000/app:1")]
    [InlineData("index.docker.io/nginx:1", "docker.io/library/nginx:1")]
    [InlineData("docker.io/nginx:1", "docker.io/library/nginx:1")]
    public void TheFullFormHasTheRegistryInFrontAndLibraryForAnOfficialImage(string spelled, string full) =>
        Assert.Equal(full, ImageReferenceName.Full(spelled));

    [Theory]
    [InlineData("nginx", "latest", "nginx:latest")]
    [InlineData("docker.io/library/nginx", "latest", "nginx:latest")]
    [InlineData("example/web", "v1", "example/web:v1")]
    [InlineData("quay.io/nginx", "latest", "quay.io/nginx:latest")]
    [InlineData("localhost:5000/app", "1", "localhost:5000/app:1")]
    public void ARowOfTheListIsWrittenFromItsRepositoryAndItsTag(string repository, string tag, string listed) =>
        Assert.Equal(listed, ImageReferenceName.Listed(repository, tag));

    [Theory]
    [InlineData("<none>", "<none>")]
    [InlineData("", "")]
    [InlineData("nginx", "<none>")]
    [InlineData("<none>", "latest")]
    [InlineData("nginx", "")]
    public void ARowWithoutARepositoryOrWithoutATagHasNoNameToCompare(string repository, string tag) =>
        Assert.Null(ImageReferenceName.Listed(new ImageSummary("sha256:" + new string('a', 64), repository, tag, "1 MB")));

    [Fact]
    public void ARowThatHasANameIsWrittenTheWayTheListShowsIt() =>
        Assert.Equal("nginx:latest", ImageReferenceName.Listed(
            new ImageSummary("sha256:" + new string('a', 64), "docker.io/library/nginx", "latest", "1 MB")));

    // One name in all of its spellings, and then the names that look like it and are not it.
    [Fact]
    public void ASpellingIsTheSameNameAsEveryOtherSpellingOfItAndNeverAsADifferentName()
    {
        string[][] groups =
        [
            ["nginx:latest", "library/nginx:latest", "docker.io/nginx:latest", "docker.io/library/nginx:latest",
                "index.docker.io/nginx:latest", "index.docker.io/library/nginx:latest"],
            ["example/web:v1", "docker.io/example/web:v1", "index.docker.io/example/web:v1"],
            ["library/team/app:1", "docker.io/library/team/app:1"],
            ["quay.io/nginx:latest"],
            ["quay.io/library/nginx:latest"],
            ["registry-1.docker.io/library/nginx:latest"],
            ["docker.io:443/library/nginx:latest"],
            ["localhost/nginx:latest"],
            ["localhost:5000/nginx:latest"],
            ["team/app:1"],
            ["nginx:Latest"],
            ["nginx:1"],
            ["nginx2:latest"],
            ["web:v1"]
        ];

        for (var first = 0; first < groups.Length; first++)
            for (var second = 0; second < groups.Length; second++)
                foreach (var a in groups[first])
                    foreach (var b in groups[second])
                        Assert.Equal(
                            first == second,
                            ImageReferenceName.Listed(a) == ImageReferenceName.Listed(b));
    }

    // The list leaves docker.io out, so a path on Docker Hub whose first part looks like a registry can't be told from a name on
    // that registry. A name like that is not sent, because the name that the list shows would be another name.
    [Theory]
    [InlineData("nginx:latest", true)]
    [InlineData("docker.io/library/nginx:latest", true)]
    [InlineData("docker.io/example/web:v1", true)]
    [InlineData("library/team/app:1", true)]
    [InlineData("quay.io/nginx:latest", true)]
    [InlineData("localhost/app:1", true)]
    [InlineData("docker.io/localhost/app:1", false)]
    [InlineData("docker.io/my.company/app:1", false)]
    [InlineData("index.docker.io/localhost/app:1", false)]
    public void ANameThatTheListWouldShowAsAnotherNameIsSaid(string reference, bool listsAsItself) =>
        Assert.Equal(listsAsItself, ImageReferenceName.ListsAsItself(reference));

    [Theory]
    [InlineData("alpine", "docker.io", "library/alpine")]
    [InlineData("user/app", "docker.io", "user/app")]
    [InlineData("docker.io/alpine", "docker.io", "library/alpine")]
    [InlineData("index.docker.io/user/app", "docker.io", "user/app")]
    [InlineData("quay.io/team/app:1", "quay.io", "team/app:1")]
    [InlineData("localhost:5000/app", "localhost:5000", "app")]
    [InlineData("localhost/app", "localhost", "app")]
    [InlineData("Example.com/app", "Example.com", "app")]
    [InlineData("registry-1.docker.io/library/nginx", "registry-1.docker.io", "library/nginx")]
    public void TheServerOfAReferenceAndTheRestAreSplitTheWayDockerSplitsThem(string reference, string server, string path)
    {
        Assert.Equal((server, path), RegistryServer.Split(reference));
        Assert.Equal(server, RegistryServer.FromReference(reference));
    }
}
