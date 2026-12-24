using System.Text.Json;
using System.Text.RegularExpressions;
using PodWin.Core.Catalog;

namespace PodWin.Core.Tests.Catalog;

public sealed class ShippedSafeStartersCatalogTests
{
    private const string catalogPath = @"src\PodWin.App\Assets\Catalog\safe-starters.json";

    private static readonly string[] goTexts =
        ["golang-1-27", "Go 1.27 (Alpine)", "1.27-alpine", "Official Go 1.27 compiler and toolchain on Alpine Linux."];

    // A reference names a pre-release when one of its parts, between the separators of a reference, is a marker such as rc,
    // rc1, beta, preview or ea, or a number with a marker attached, such as 28rc1, 0a3, 0b2 or 19beta1.
    private static readonly Regex preRelease = new(
        @"(?:^|[-._/:])(?:(?:preview|alpha|beta|nightly|rc|ea|snapshot|canary)[0-9]*|[0-9]+(?:alpha|beta|rc|a|b)[0-9]*)(?=$|[-._/:])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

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

        // The image exits unless the user name and the password are both set.
        var mongo = items["mongo-8"].RunPreset.Environment.ToDictionary(variable => variable.Name);
        Assert.True(mongo["MONGO_INITDB_ROOT_USERNAME"].Required);
        Assert.True(mongo["MONGO_INITDB_ROOT_PASSWORD"].Required);
        Assert.True(mongo["MONGO_INITDB_ROOT_PASSWORD"].IsSecret);
        Assert.Equal("", mongo["MONGO_INITDB_ROOT_PASSWORD"].DefaultValue);

        // RabbitMQ gives an unset user the name guest and an unset password the password guest, and its loopback rule
        // restricts only the user named guest. With a blank password, dev would sign in as dev/guest from any container.
        var rabbit = items["rabbitmq-4"].RunPreset.Environment.ToDictionary(variable => variable.Name);
        Assert.True(rabbit["RABBITMQ_DEFAULT_USER"].Required);
        Assert.True(rabbit["RABBITMQ_DEFAULT_PASS"].Required);
        Assert.True(rabbit["RABBITMQ_DEFAULT_PASS"].IsSecret);
        Assert.Equal("", rabbit["RABBITMQ_DEFAULT_PASS"].DefaultValue);

        // PodWin must not accept the SQL Server license for the person.
        var license = items["mssql-server-2022"].RunPreset.Environment.Single(variable => variable.Name == "ACCEPT_EULA");
        Assert.Equal("", license.DefaultValue);
        Assert.True(license.Required);
        Assert.StartsWith("https://", license.LicenseUrl, StringComparison.Ordinal);
        Assert.Equal("Y", license.AcceptedValue);

        // Left out: powershell:latest is a 2024 preview image without a Linux ARM64 build (the .NET SDK image has
        // PowerShell), haproxy exits without a configuration file, and traefik starts an unauthenticated dashboard.
        Assert.DoesNotContain("powershell-linux", items.Keys);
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

    // A secret that may stay blank leaves the answer to the image, and an image can answer with a known login (RabbitMQ
    // answers guest). The other starters refuse to start, or create no account, when their secret is blank.
    [Fact]
    public void NoShippedSecretMayStayBlank()
    {
        var optional = Shipped().Catalog!.Items
            .SelectMany(item => item.RunPreset.Environment.Where(variable => variable.IsSecret && !variable.Required)
                .Select(variable => $"{item.Id}: {variable.Name}"))
            .ToArray();

        Assert.Empty(optional);
    }

    // Azurite always serves Microsoft's public development account. A blank value does not create it and the emulator needs
    // it, so the summary tells the person what it means before the pull.
    [Fact]
    public void TheAzuriteSummaryNamesItsPublicAccountAndWhatThatMeans()
    {
        var summary = Shipped().Catalog!.Items.Single(item => item.Id == "azurite").Summary;

        Assert.Contains("public development account", summary, StringComparison.Ordinal);
        Assert.Contains("read and change its data", summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("docker.io/library/golang:1.28rc1-alpine")]
    [InlineData("docker.io/library/python:3.15.0rc1-slim")]
    [InlineData("docker.io/library/python:3.15.0a3")]
    [InlineData("docker.io/library/python:3.15.0b2")]
    [InlineData("docker.io/library/postgres:19beta1-alpine")]
    [InlineData("docker.io/library/eclipse-temurin:27-ea-jre")]
    [InlineData("docker.io/library/node:24.0.0-rc.1")]
    [InlineData("docker.io/library/redis:8.0-RC1")]
    [InlineData("docker.io/library/golang:1.28-beta2")]
    [InlineData("mcr.microsoft.com/dotnet/sdk:11.0-preview")]
    [InlineData("mcr.microsoft.com/dotnet/aspnet:10.0.0-alpha.1.25001.2")]
    [InlineData("mcr.microsoft.com/dotnet/nightly/sdk:10.0")]
    public void ThePreReleaseCheckFindsTheCommonFormsOfTags(string reference) =>
        Assert.Matches(preRelease, reference);

    [Theory]
    [InlineData("docker.io/library/golang:1.27-alpine")]
    [InlineData("docker.io/library/rabbitmq:4-management-alpine")]
    [InlineData("docker.io/library/postgres:17-alpine")]
    [InlineData("docker.io/library/postgres:16.4-alpine3.20")]
    [InlineData("docker.io/library/python:3.13-slim")]
    [InlineData("docker.io/library/eclipse-temurin:21-jre-alpine")]
    [InlineData("docker.io/library/busybox:1.36.1-musl")]
    [InlineData("docker.io/library/debian:trixie-slim")]
    [InlineData("docker.io/library/ubuntu:24.04")]
    [InlineData("mcr.microsoft.com/mssql/server:2022-latest")]
    [InlineData("mcr.microsoft.com/devcontainers/base:ubuntu")]
    [InlineData("quay.io/keycloak/keycloak:latest")]
    public void ThePreReleaseCheckLeavesOrdinaryTagsAlone(string reference) =>
        Assert.DoesNotMatch(preRelease, reference);

    // Reads the names of the reference only. A floating tag such as latest can still point to an old preview, which only
    // a look at the image shows.
    [Fact]
    public void NoShippedStarterNamesAPreReleaseInItsReference()
    {
        var offenders = Shipped().Catalog!.Items
            .Where(item => preRelease.IsMatch(item.PullReference))
            .Select(item => item.PullReference)
            .ToArray();

        Assert.Empty(offenders);
    }

    internal static CatalogLoadResult Shipped() =>
        SafeStartersCatalogLoader.Load(File.ReadAllBytes(Path.Combine(SourceTree.Root(), catalogPath)));
}
