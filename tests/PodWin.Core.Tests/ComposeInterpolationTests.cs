using PodWin.Compose;
using YamlDotNet.RepresentationModel;

namespace PodWin.Core.Tests;

public sealed class ComposeInterpolationTests
{
    [Theory]
    [InlineData("$VALUE", "set", "set")]
    [InlineData("${VALUE}", "set", "set")]
    [InlineData("${VALUE-default}", null, "default")]
    [InlineData("${VALUE-default}", "", "")]
    [InlineData("${VALUE:-default}", null, "default")]
    [InlineData("${VALUE:-default}", "", "default")]
    [InlineData("${VALUE:-default}", "set", "set")]
    [InlineData("${VALUE?private-message}", "", "")]
    [InlineData("${VALUE:?private-message}", "set", "set")]
    [InlineData("${VALUE:-${OTHER:-nested}}", "set", "set")]
    [InlineData("${VALUE:-$OTHER}", null, "other")]
    [InlineData("${VALUE+alternate}", "set", "alternate")]
    [InlineData("${VALUE+alternate}", "", "alternate")]
    [InlineData("${VALUE+alternate}", null, "")]
    [InlineData("${VALUE:+alternate}", "set", "alternate")]
    [InlineData("${VALUE:+alternate}", "", "")]
    [InlineData("${VALUE:+alternate}", null, "")]
    [InlineData("${VALUE-}", null, "")]
    [InlineData("$$VALUE/$${VALUE}/$5/$", null, "$VALUE/${VALUE}/$5/$")]
    [InlineData("prefix-${VALUE}-suffix", "null", "prefix-null-suffix")]
    public void ExpandsSupportedFormsWithoutRescanning(string expression, string? value, string expected)
    {
        var result = ParseValue(expression, new Dictionary<string, string?>
        {
            ["VALUE"] = value,
            ["OTHER"] = "other"
        });
        Assert.Null(result.Error);
        Assert.Equal(expected, Scalar(result.Document!.UnknownKeys["x-value"]));
        Assert.False(result.Document.IsExecutionReady);
    }

    [Theory]
    [InlineData("$VALUE", null, "UnsetVariable")]
    [InlineData("${VALUE}", null, "UnsetVariable")]
    [InlineData("${VALUE?private-message}", null, "RequiredVariable")]
    [InlineData("${VALUE:?private-message}", "", "RequiredVariable")]
    [InlineData("${VALUE", null, "InvalidInterpolation")]
    [InlineData("${}", null, "InvalidInterpolation")]
    [InlineData("${5VALUE}", null, "InvalidInterpolation")]
    [InlineData("${VALUE?$OTHER}", null, "RequiredVariable")]
    [InlineData("${VALUE/replacement}", "set", "UnsupportedInterpolation")]
    public void FailuresAreLocatedSanitizedAndNeverPartial(string expression, string? value, string code)
    {
        var result = ParseValue(expression, new Dictionary<string, string?> { ["VALUE"] = value });
        Assert.Null(result.Document);
        Assert.Equal(new ComposeDiagnostic(code, 2, 10), result.Error);
        Assert.DoesNotContain("private-message", result.Error!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ResolvesTypedAndUnknownValuesButNeverKeysOrInjectedSyntax()
    {
        const string yaml = """
            services:
              web:
                image: 'alpine:${TAG:-latest}'
                container_name: $NAME
                working_dir: "${DIRECTORY?private-message}"
                environment:
                  "$KEY": '${PAYLOAD}'
                labels:
                  - "${KEY}=literal"
            x-value: ${NULL_TEXT}
            """;
        const string payload = "${UNSET}\nservices: {injected: {image: bad}}";
        var variables = new Dictionary<string, string?>
        {
            ["NAME"] = "web", ["DIRECTORY"] = "/srv", ["KEY"] = "expanded",
            ["PAYLOAD"] = payload, ["NULL_TEXT"] = "null"
        };
        var result = ComposeParser.Parse(yaml, variables);
        Assert.Null(result.Error);
        var document = Assert.IsType<ComposeDocument>(result.Document);
        var service = Assert.Single(document.Services).Value;
        Assert.Equal("alpine:latest", service.Image);
        Assert.Equal("web", service.ContainerName);
        Assert.Equal("/srv", service.WorkingDirectory);
        var environment = Assert.IsType<YamlMappingNode>(service.UnknownKeys["environment"]);
        Assert.Equal("$KEY", Scalar(Assert.Single(environment.Children).Key));
        Assert.Equal(payload, Scalar(Assert.Single(environment.Children).Value));
        Assert.Equal(7, Assert.Single(environment.Children).Value.Start.Line);
        Assert.Equal("expanded=literal", Scalar(Assert.Single(
            Assert.IsType<YamlSequenceNode>(service.UnknownKeys["labels"]).Children)));
        Assert.Equal("null", Scalar(document.UnknownKeys["x-value"]));
        Assert.False(document.IsExecutionReady);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("123")]
    [InlineData("true")]
    public void ExpandedTypedValuesRemainText(string value)
    {
        var result = ComposeParser.Parse("services: {web: {image: $VALUE}}",
            new Dictionary<string, string?> { ["VALUE"] = value });
        Assert.Null(result.Error);
        Assert.Equal(value, result.Document!.Services["web"].Image);
    }

    [Fact]
    public void VariablesAreExplicitCaseSensitiveAndLiteralParseRemainsUnchanged()
    {
        const string yaml = "services: {web: {image: '${VALUE:?required}'}}";
        Assert.Equal("${VALUE:?required}", ComposeParser.Parse(yaml).Document!.Services["web"].Image);
        var result = ParseValue("$VALUE", new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["value"] = "not-a-match"
        });
        Assert.Equal("UnsetVariable", result.Error?.Code);
        Assert.Equal("fallback", Scalar(ParseValue("${MISSING-fallback}",
            new Dictionary<string, string?>()).Document!.UnknownKeys["x-value"]));
        Assert.Throws<ArgumentNullException>(() => ComposeParser.Parse(yaml, null!));
    }

    [Fact]
    public void ExpandedValuesHaveAnAggregateLimitAndNoPartialSuccess()
    {
        const int limit = 1_048_576;
        var variables = new Dictionary<string, string?> { ["VALUE"] = new('x', limit) };
        Assert.Null(ParseValue("$VALUE", variables).Error);
        var repeated = ParseValue("$VALUE$VALUE", variables);
        Assert.Null(repeated.Document);
        Assert.Equal(new ComposeDiagnostic("InterpolationTooLarge", 2, 10), repeated.Error);
        var aggregate = ComposeParser.Parse("services: {}\nx-a: $VALUE\nx-b: $VALUE", variables);
        Assert.Null(aggregate.Document);
        Assert.Equal(new ComposeDiagnostic("InterpolationTooLarge", 3, 6), aggregate.Error);
        variables["VALUE"] = new('x', limit + 1);
        Assert.Equal("InterpolationTooLarge", ParseValue("$VALUE", variables).Error?.Code);
    }

    [Fact]
    public void LiteralCharactersCountAgainstTheSameLimitAsExpandedValues()
    {
        const int limit = 1_048_576;
        var variables = new Dictionary<string, string?> { ["VALUE"] = new('x', limit - 1) };
        Assert.Null(ParseValue("${VALUE}", variables).Error);
        Assert.Null(ParseValue("${VALUE}y", variables).Error);
        var over = ParseValue("${VALUE}yy", variables);
        Assert.Null(over.Document);
        Assert.Equal("InterpolationTooLarge", over.Error?.Code);
    }

    [Fact]
    public void ExcessivelyNestedInterpolationFailsWithinTheExistingInputBound()
    {
        var expression = string.Concat(Enumerable.Repeat("${VALUE:-", 65)) + "x" +
            new string('}', 65);
        var result = ParseValue(expression, new Dictionary<string, string?>());
        Assert.Null(result.Document);
        Assert.Equal("InterpolationTooDeep", result.Error?.Code);
    }

    [Fact]
    public void NestedDefaultUsesInnerFallbackOnlyWhenOuterVariableIsUnset()
    {
        var result = ParseValue("${VALUE:-${OTHER:-nested}}",
            new Dictionary<string, string?> { ["VALUE"] = null });
        Assert.Null(result.Error);
        Assert.Equal("nested", Scalar(result.Document!.UnknownKeys["x-value"]));
    }

    private static ComposeParseResult ParseValue(string expression,
        IReadOnlyDictionary<string, string?> variables) =>
        ComposeParser.Parse("services: {}\nx-value: '" + expression + "'", variables);

    private static string? Scalar(YamlNode node) => Assert.IsType<YamlScalarNode>(node).Value;
}
