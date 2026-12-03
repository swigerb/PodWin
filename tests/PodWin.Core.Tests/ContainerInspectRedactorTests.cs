using System.Xml.Linq;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerInspectRedactorTests
{
    private const string canary = "canary-inspect-secret";
    private static readonly string longCanary = new('x', 32_768);

    [Fact]
    public void RedactionTokenMatchesTheSharedPresentationResource()
    {
        var resources = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"));
        var value = Assert.Single(resources.Root!.Elements("data"),
            element => (string?)element.Attribute("name") == "SensitiveValueRedacted");

        Assert.Equal(ContainerInspectRedactor.RedactedValue, (string)value.Element("value")!);
    }

    [Fact]
    public void DefaultsToRedactedJsonAndCopyProjections()
    {
        var rawJson = """
            [{"Config":{"Env":["TOKEN=CANARY","TOKEN=second-secret","EMPTY=","FLAG","LONG=LONG_CANARY",{"nested":"CANARY"},42,null]}}]
            """
            .Replace("LONG_CANARY", longCanary, StringComparison.Ordinal)
            .Replace("CANARY", canary, StringComparison.Ordinal);
        var projection = new ContainerInspectRedactor(rawJson);

        Assert.False(projection.EnvironmentValuesRevealed);
        Assert.DoesNotContain(canary, projection.Json, StringComparison.Ordinal);
        Assert.DoesNotContain("second-secret", projection.Json, StringComparison.Ordinal);
        Assert.DoesNotContain(longCanary, projection.Json, StringComparison.Ordinal);
        Assert.DoesNotContain(canary, projection.CopyJson(), StringComparison.Ordinal);
        Assert.DoesNotContain(canary, projection.CopyEnvironmentVariable("TOKEN"), StringComparison.Ordinal);
        Assert.DoesNotContain(canary, projection.CopyAllEnvironmentVariables(), StringComparison.Ordinal);
        using var document = System.Text.Json.JsonDocument.Parse(projection.Json);
        var env = document.RootElement[0].GetProperty("Config").GetProperty("Env");
        Assert.Equal("TOKEN=<redacted>", env[0].GetString());
        Assert.Equal("TOKEN=<redacted>", env[1].GetString());
        Assert.Equal("EMPTY=<redacted>", env[2].GetString());
        Assert.Equal("FLAG", env[3].GetString());
        Assert.Equal("LONG=<redacted>", env[4].GetString());
        Assert.Equal("<redacted>", env[5].GetString());
        Assert.Equal("<redacted>", env[6].GetString());
        Assert.Equal("<redacted>", env[7].GetString());
        Assert.Equal($"TOKEN=<redacted>{Environment.NewLine}TOKEN=<redacted>", projection.CopyEnvironmentVariable("TOKEN"));
        Assert.Equal(
            $"TOKEN=<redacted>{Environment.NewLine}TOKEN=<redacted>{Environment.NewLine}" +
            $"EMPTY=<redacted>{Environment.NewLine}FLAG{Environment.NewLine}LONG=<redacted>" +
            $"{Environment.NewLine}<redacted>{Environment.NewLine}<redacted>{Environment.NewLine}<redacted>",
            projection.CopyAllEnvironmentVariables());
        Assert.DoesNotContain(canary, projection.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void JsonProjectionsAreIndentedWithoutExposingEnvironmentSecrets()
    {
        var rawJson = """[{"Config":{"Env":["TOKEN=CANARY","FLAG"]},"State":"Running"}]"""
            .Replace("CANARY", canary, StringComparison.Ordinal);
        var hidden = new ContainerInspectRedactor(rawJson);
        var revealed = hidden.RevealEnvironmentValues();

        Assert.True(hidden.Json.Split('\n').Length > 1);
        Assert.True(revealed.Json.Split('\n').Length > 1);
        Assert.DoesNotContain(canary, hidden.Json, StringComparison.Ordinal);
        Assert.Contains(canary, revealed.Json, StringComparison.Ordinal);
        Assert.Equal(hidden.CopyJson(), hidden.Json);
        Assert.Equal(revealed.CopyJson(), revealed.Json);
    }

    [Fact]
    public void RedactedJsonUsesLiteralRedactionTokenAndProjectedVariableEntries()
    {
        var projection = new ContainerInspectRedactor(
            """[{"Config":{"Env":["PATH=/secret","FLAG","=ignored","PATH=/duplicate","EMPTY="]}}]""");

        Assert.Contains("\"PATH=<redacted>\"", projection.Json, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u003C", projection.Json, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u003E", projection.Json, StringComparison.Ordinal);
        Assert.Equal(["PATH=<redacted>", "FLAG", "EMPTY=<redacted>"], projection.EnvironmentEntries);
        Assert.Equal(
            $"PATH=<redacted>{Environment.NewLine}PATH=<redacted>",
            projection.CopyEnvironmentVariable("PATH=<redacted>"));
    }

    [Fact]
    public void ExplicitRevealEnablesWholeJsonAndEnvironmentCopiesWithoutChangingOriginal()
    {
        var rawJson = """[{"Config":{"Env":["TOKEN=CANARY","TOKEN=second-secret","FLAG"]}}]"""
            .Replace("CANARY", canary, StringComparison.Ordinal);
        var hidden = new ContainerInspectRedactor(rawJson);
        var revealed = hidden.RevealEnvironmentValues();

        Assert.False(hidden.EnvironmentValuesRevealed);
        Assert.True(revealed.EnvironmentValuesRevealed);
        Assert.DoesNotContain(canary, hidden.CopyJson(), StringComparison.Ordinal);
        Assert.Contains(canary, revealed.Json, StringComparison.Ordinal);
        Assert.Contains(canary, revealed.CopyJson(), StringComparison.Ordinal);
        Assert.Equal($"TOKEN={canary}{Environment.NewLine}TOKEN=second-secret", revealed.CopyEnvironmentVariable("TOKEN"));
        Assert.Contains(canary, revealed.CopyAllEnvironmentVariables(), StringComparison.Ordinal);
        Assert.DoesNotContain(canary, revealed.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""[{"Name":"missing-config"}]""")]
    [InlineData("""[{"Config":{}}]""")]
    [InlineData("""[{"Config":{"Env":null}}]""")]
    public void MissingOrNullEnvironmentHasEmptyCopyProjections(string rawJson)
    {
        var projection = new ContainerInspectRedactor(rawJson);

        Assert.Equal(string.Empty, projection.CopyEnvironmentVariable("TOKEN"));
        Assert.Equal(string.Empty, projection.CopyAllEnvironmentVariables());
        using var expected = System.Text.Json.JsonDocument.Parse(rawJson);
        using var actual = System.Text.Json.JsonDocument.Parse(projection.CopyJson());
        Assert.True(System.Text.Json.JsonElement.DeepEquals(expected.RootElement, actual.RootElement));
    }

    [Fact]
    public void NonArrayEnvironmentIsRedactedAsOneValue()
    {
        var rawJson = """[{"Config":{"Env":"TOKEN=CANARY"}}]"""
            .Replace("CANARY", canary, StringComparison.Ordinal);
        var projection = new ContainerInspectRedactor(rawJson);

        Assert.DoesNotContain(canary, projection.Json, StringComparison.Ordinal);
        Assert.DoesNotContain(canary, projection.CopyAllEnvironmentVariables(), StringComparison.Ordinal);
        Assert.Contains(canary, projection.RevealEnvironmentValues().CopyAllEnvironmentVariables(), StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonErrorDoesNotExposePayloadFragments()
    {
        var error = Assert.Throws<FormatException>(() =>
            new ContainerInspectRedactor("{\"Config\":{\"Env\":[\"TOKEN=" + canary));

        Assert.DoesNotContain(canary, error.ToString(), StringComparison.Ordinal);
    }
}
