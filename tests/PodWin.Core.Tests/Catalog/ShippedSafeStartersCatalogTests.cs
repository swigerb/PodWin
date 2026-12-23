using System.Text.Json;
using PodWin.Core.Catalog;

namespace PodWin.Core.Tests.Catalog;

public sealed class ShippedSafeStartersCatalogTests
{
    private const string catalogPath = @"src\PodWin.App\Assets\Catalog\safe-starters.json";

    private static readonly string[] goTexts =
        ["golang-1-27", "Go 1.27 (Alpine)", "1.27-alpine", "Official Go 1.27 compiler and toolchain on Alpine Linux."];

    [Fact]
    public void TheShippedCatalogMatchesItsSchema()
    {
        using var catalog = JsonDocument.Parse(SourceTree.Read(catalogPath));

        var errors = MiniJsonSchema.Validate(SafeStartersCatalogLoaderTests.Schema(), catalog.RootElement);

        Assert.Empty(errors);
    }

    [Fact]
    public void TheShippedCatalogPassesEveryRuleOfTheLoader()
    {
        var result = Shipped();

        Assert.True(result.IsLoaded, result.Refusal?.ToString());
    }

    [Fact]
    public void EveryCorrectionFromTheIssueIsApplied()
    {
        var json = SourceTree.Read(catalogPath);
        var items = Shipped().Catalog!.Items.ToDictionary(item => item.Id);

        // docker.io/library/valkey does not exist; the image is Docker-sponsored open source.
        var valkey = items["valkey-8"];
        Assert.Equal(("docker.io", "valkey/valkey", "docker.io/valkey/valkey:8-alpine", StarterTrustBadge.DockerSponsored),
            (valkey.Registry, valkey.Repository, valkey.PullReference, valkey.TrustBadge));

        // powershell:latest has no ARM64 image.
        Assert.Equal<string>(["linux/amd64"], items["powershell-linux"].Architectures);

        // The image exits unless the user name and the password are both set.
        var mongo = items["mongo-8"].RunPreset.Environment.ToDictionary(variable => variable.Name);
        Assert.True(mongo["MONGO_INITDB_ROOT_USERNAME"].Required);
        Assert.True(mongo["MONGO_INITDB_ROOT_PASSWORD"].Required);
        Assert.True(mongo["MONGO_INITDB_ROOT_PASSWORD"].IsSecret);
        Assert.Equal("", mongo["MONGO_INITDB_ROOT_PASSWORD"].DefaultValue);

        // PodWin must not accept the SQL Server license for the person.
        var license = items["mssql-server-2022"].RunPreset.Environment.Single(variable => variable.Name == "ACCEPT_EULA");
        Assert.Equal("", license.DefaultValue);
        Assert.True(license.Required);
        Assert.StartsWith("https://", license.LicenseUrl, StringComparison.Ordinal);
        Assert.Equal("Y", license.AcceptedValue);

        // These two are left out: haproxy exits without a configuration file; traefik starts an unauthenticated dashboard.
        Assert.DoesNotContain("haproxy-alpine", items.Keys);
        Assert.DoesNotContain("traefik-v3", items.Keys);

        // The Go and Debian entries moved to maintained versions, with identifier, name, tag and text together.
        Assert.All(goTexts, text => Assert.Contains(text, json, StringComparison.Ordinal));
        Assert.Equal("1.27-alpine", items["golang-1-27"].DefaultTag);
        Assert.Equal("trixie-slim", items["debian-trixie-slim"].DefaultTag);
        Assert.Equal("Debian Trixie (Slim)", items["debian-trixie-slim"].DisplayName);
        Assert.DoesNotContain("1.24", json, StringComparison.Ordinal);
        Assert.DoesNotContain("bookworm", json, StringComparison.Ordinal);

        // Quay.io documents no endorsement program, so its entries name the publisher.
        Assert.All(items.Values.Where(item => item.Registry == "quay.io"),
            item => Assert.Equal(StarterTrustBadge.Publisher, item.TrustBadge));
    }

    internal static CatalogLoadResult Shipped() =>
        SafeStartersCatalogLoader.Load(File.ReadAllBytes(Path.Combine(SourceTree.Root(), catalogPath)));
}
