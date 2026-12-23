using System.Collections.Immutable;
using PodWin.Core.Catalog;

namespace PodWin.Core.Tests.Catalog;

public sealed class StarterCompatibilityTests
{
    [Fact]
    public void AnX64OnlyStarterDoesNotWorkOnArm64()
    {
        var sqlServer = ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Single(item => item.Id == "mssql-server-2022");

        Assert.Equal(ArchitectureSupport.NotSupported, StarterCompatibility.For(sqlServer, RuntimeArchitecture.Arm64));
        Assert.Equal(ArchitectureSupport.Supported, StarterCompatibility.For(sqlServer, RuntimeArchitecture.X64));
    }

    [Fact]
    public void AStarterWithBothImagesWorksOnBothAndNothingIsSaidWhenThePcIsUnknown()
    {
        var both = Item(["linux/amd64", "linux/arm64"]);

        Assert.Equal(ArchitectureSupport.Supported, StarterCompatibility.For(both, RuntimeArchitecture.X64));
        Assert.Equal(ArchitectureSupport.Supported, StarterCompatibility.For(both, RuntimeArchitecture.Arm64));
        Assert.Equal(ArchitectureSupport.Unknown, StarterCompatibility.For(both, RuntimeArchitecture.Unknown));
    }

    [Fact]
    public void AnArm64OnlyStarterDoesNotWorkOnX64()
    {
        var arm = Item(["linux/arm64"]);

        Assert.Equal(ArchitectureSupport.NotSupported, StarterCompatibility.For(arm, RuntimeArchitecture.X64));
    }

    private static StarterImageItem Item(ImmutableArray<string> architectures) =>
        new("id", "Name", "category", "docker.io", "library/x", "latest", "docker.io/library/x:latest",
            StarterTrustBadge.DockerOfficial, "Docker", "Summary.", architectures, StarterLaunchKind.Service, false,
            new StarterRunPreset("x", [], [], [], []));
}
