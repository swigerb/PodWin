using PodWin.Compose;
using YamlDotNet.RepresentationModel;

namespace PodWin.Core.Tests;

public sealed class ComposeParserTests
{
    [Fact]
    public void CommonServicesHaveTypedFieldsAndRetainUnsupportedNodes()
    {
        var result = ComposeParser.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "compose-services.yaml")));
        Assert.Null(result.Error);
        var document = Assert.IsType<ComposeDocument>(result.Document);
        Assert.False(document.IsExecutionReady);
        Assert.Equal(2, document.Services.Count);
        var web = document.Services["web"];
        Assert.Equal("nginx:stable", web.Image);
        Assert.Equal("sample-web", web.ContainerName);
        Assert.Equal("/srv", web.WorkingDirectory);
        Assert.Equal("postgres:17", document.Services["db"].Image);
        Assert.Null(document.Services["db"].ContainerName);
        var ports = Assert.IsType<YamlSequenceNode>(web.UnknownKeys["ports"]);
        Assert.Equal("8080:80", Assert.IsType<YamlScalarNode>(Assert.Single(ports)).Value);
        var environment = Assert.IsType<YamlMappingNode>(web.UnknownKeys["environment"]);
        Assert.Equal("${VALUE:-example}", Assert.IsType<YamlScalarNode>(
            Assert.Single(environment.Children).Value).Value);
        Assert.Equal(9, Assert.Single(environment.Children).Key.Start.Line);
        Assert.Equal("sample", Assert.IsType<YamlScalarNode>(document.UnknownKeys["name"]).Value);
        Assert.IsType<YamlMappingNode>(document.UnknownKeys["volumes"]);
        Assert.IsType<YamlSequenceNode>(document.Services["db"].UnknownKeys["volumes"]);
    }

    [Fact]
    public void CommonCommandAndContainerFieldsAreTypedWithoutDroppingUnsupportedFields()
    {
        var result = ComposeParser.Parse("""
            services: {web: {image: nginx, user: '1000:1000', hostname: web,
              domainname: example.test, restart: unless-stopped,
              command: '/bin/sh -c echo', entrypoint: [sh, -c],
              ports: ['8080:80'], x-note: retained}}
            x-extension: retained
            networks: {}
            """);
        Assert.Null(result.Error);
        var document = Assert.IsType<ComposeDocument>(result.Document);
        var web = document.Services["web"];
        Assert.Equal("1000:1000", web.User);
        Assert.Equal("web", web.Hostname);
        Assert.Equal("example.test", web.DomainName);
        Assert.Equal("unless-stopped", web.RestartPolicy);
        Assert.Equal("/bin/sh -c echo", web.Command!.StringValue);
        Assert.Null(web.Command.Values);
        Assert.Collection(web.Entrypoint!.Values!,
            value => Assert.Equal("sh", value),
            value => Assert.Equal("-c", value));
        Assert.Null(web.Entrypoint.StringValue);
        Assert.Contains("ports", web.UnknownKeys.Keys);
        Assert.Contains("x-note", web.UnknownKeys.Keys);
        Assert.Contains("x-extension", document.UnknownKeys.Keys);
        Assert.Equal(new[]
        {
            new ComposeDiagnostic("UnsupportedKey", 4, 3) { Source = "compose.yaml" },
            new ComposeDiagnostic("UnsupportedKey", 6, 1) { Source = "compose.yaml" }
        }, document.Diagnostics);
    }

    [Fact]
    public void AnchorsAliasesAndMergeKeysResolveBeforeInterpolation()
    {
        const string yaml = """
            x-defaults: &defaults {image: "app:${TAG:-latest}", user: app}
            services:
              web: {<<: *defaults, image: "web:${TAG:-latest}"}
              worker: *defaults
              batch: {<<: [*defaults, {user: ignored, hostname: batch}]}
            """;
        var result = ComposeParser.Parse(yaml,
            new Dictionary<string, string?> { ["TAG"] = "v2" });
        Assert.Null(result.Error);
        var services = result.Document!.Services;
        Assert.Equal("web:v2", services["web"].Image);
        Assert.Equal("app:v2", services["worker"].Image);
        Assert.Equal("app", services["batch"].User);
        Assert.Equal("batch", services["batch"].Hostname);
    }

    [Theory]
    [InlineData("services: []", "ExpectedMapping", 1, 11)]
    [InlineData("services:\n  web: []", "ExpectedMapping", 2, 8)]
    [InlineData("services:\n  web:\n    image: []", "ExpectedNonemptyText", 3, 12)]
    [InlineData("services:\n  web:\n    image: null", "ExpectedNonemptyText", 3, 12)]
    [InlineData("services:\n  web:\n    image: ''", "ExpectedNonemptyText", 3, 12)]
    [InlineData("[]", "ExpectedMapping", 1, 1)]
    [InlineData("name: sample", "MissingServices", 1, 1)]
    [InlineData("services: {}\n---\nservices: {}", "ExpectedSingleDocument", 3, 1)]
    [InlineData("services:\n  web:\n:\n...\nservices: private-value", "ExpectedSingleDocument", 5, 1)]
    [InlineData("services: {}\nservices: {}", "InvalidYaml", 2, 1)]
    [InlineData("services:\n  web:\n    image: private-value\n    ports: ]", "InvalidYaml", 4, 12)]
    public void ShapeErrorsHavePreciseLocations(string yaml, string code, long line, long column)
    {
        var result = ComposeParser.Parse(yaml);
        Assert.Null(result.Document);
        Assert.Equal(new ComposeDiagnostic(code, line, column), result.Error);
    }

    [Theory]
    [InlineData("services: {}\nservices: {}")]
    [InlineData("services: {web: {}, web: {}}")]
    [InlineData("services: {web: {image: a, image: b}}")]
    [InlineData("services: {web: {x-extra: {a: 1, a: 2}}}")]
    [InlineData("services: {web: {image: [}")]
    public void InvalidYamlNeverReturnsAnEmptySuccessOrRawInput(string yaml)
    {
        var result = ComposeParser.Parse(yaml);
        Assert.Null(result.Document);
        var error = Assert.IsType<ComposeDiagnostic>(result.Error);
        Assert.Equal("InvalidYaml", error.Code);
        Assert.True(error.Line >= 1);
        Assert.True(error.Column >= 1);
        Assert.DoesNotContain(yaml, error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("...\nservices: {}", 1, 1)]
    [InlineData("...\n", 1, 1)]
    [InlineData("...\nservices: {web: {image: private-value}}", 1, 1)]
    [InlineData("# private-value\n...\nservices: {}", 2, 1)]
    [InlineData("# private-value\r\n...\r\nservices: {}", 2, 1)]
    [InlineData("...\n...\n# private-value", 1, 1)]
    [InlineData("...\n---\nservices: {web: {image: private-value}}", 1, 1)]
    [InlineData("services: {web: {image: private-value}\n", 2, 1)]
    [InlineData("services:\n  web: [private-value\n", 3, 1)]
    [InlineData("services: {}\n{\nservices: private-value", 3, 1)]
    [InlineData(":\n[\nprivate-value", 3, 1)]
    [InlineData("services: {}*private-value", 2, 1)]
    public void MalformedDocumentFramingAndCollectionsHaveSanitizedLocations(
        string yaml, long line, long column)
    {
        var result = ComposeParser.Parse(yaml);
        Assert.Null(result.Document);
        var error = Assert.IsType<ComposeDiagnostic>(result.Error);
        Assert.Equal(new ComposeDiagnostic("InvalidYaml", line, column), error);
        Assert.DoesNotContain("private-value", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\0services: {}", 1, 1)]
    [InlineData("services: {}\0", 1, 13)]
    [InlineData("services: {}\0# private-value", 1, 13)]
    [InlineData("# \U0001F680\0", 1, 5)]
    [InlineData("# private-value\r\nservices: {}\0", 2, 13)]
    [InlineData("# private-value\rservices: {}\0", 2, 13)]
    [InlineData("# private-value\nservices: {}\0", 2, 13)]
    [InlineData("# private-value\u0085services: {}\0", 2, 13)]
    [InlineData("# private-value\u2028services: {}\0", 2, 13)]
    [InlineData("# private-value\u2029services: {}\0", 2, 13)]
    public void ForbiddenYamlCharactersHaveSanitizedLocations(string yaml, long line, long column)
    {
        var result = ComposeParser.Parse(yaml);
        Assert.Null(result.Document);
        Assert.Equal(new ComposeDiagnostic("InvalidYamlCharacter", line, column), result.Error);
    }

    [Fact]
    public void YamlCharacterRangesRejectControlsAndUnpairedSurrogatesButPreserveUnicode()
    {
        foreach (var value in Enumerable.Range(0, 0xA0).Where(value =>
                     value is not (9 or 10 or 13 or >= 0x20 and <= 0x7E or 0x85))
                     .Concat([0xD800, 0xDBFF, 0xDC00, 0xDFFF, 0xFFFE, 0xFFFF]))
            ForbiddenYamlCharactersHaveSanitizedLocations("services: {} # private-value" + (char)value, 1, 29);
        const string text = "\t\u007E\u0085\u00A0\u2028\u2029\uD7FF\uE000\uFEFF\uFFFD\U00010000\U0001F680\U0010FFFF";
        var result = ComposeParser.Parse("services: {web: {image: '" + text + "'}}");
        Assert.Null(result.Error);
        // NEL is a YAML line break; other allowed scalars remain unchanged.
        Assert.Equal(text.Replace('\u0085', ' '), result.Document!.Services["web"].Image);
    }

    // GHSA-r5w3-c3gf-w53h: hashing a self-referencing key ended the process before YamlDotNet 18.1.2.
    [Theory]
    [InlineData("services: {}\n? &loop [*loop]\n: private-value", 2, 3)]
    [InlineData("services: {web: {? &loop {*loop : a} : private-value}}", 1, 20)]
    public void SelfReferencingMappingKeysReturnADiagnostic(string yaml, long line, long column)
    {
        var result = ComposeParser.Parse(yaml);
        Assert.Null(result.Document);
        Assert.Equal(new ComposeDiagnostic("ExpectedNonemptyText", line, column), result.Error);
    }

    [Theory]
    [InlineData("services: {web: {image: !!str alpine}}", "UnsupportedYamlTag")]
    [InlineData("services: {web: {<<: *missing}}", "InvalidYaml")]
    [InlineData("services: {web: &web {<<: *web}}", "YamlAliasCycle")]
    [InlineData("services: {web: {<<: [image, {}]}}", "ExpectedMergeMapping")]
    public void UnsupportedOrInvalidYamlSemanticsHaveExplicitErrors(string yaml, string code) =>
        Assert.Equal(code, ComposeParser.Parse(yaml).Error?.Code);

    [Theory]
    [InlineData("services: {}")]
    [InlineData("---\nservices: {}\n...")]
    [InlineData("services: {}\n...\n...\n")]
    public void EmptyServicesAreDistinctFromFailureAndInterpolationRemainsLiteral(string yaml)
    {
        var empty = ComposeParser.Parse(yaml);
        Assert.Null(empty.Error);
        Assert.Empty(Assert.IsType<ComposeDocument>(empty.Document).Services);
        Assert.Null(ComposeParser.Parse("").Document);
        var document = ComposeParser.Parse("services: {web: {image: '${IMAGE:?required}'}}").Document!;
        Assert.Equal("${IMAGE:?required}", document.Services["web"].Image);
        Assert.False(document.IsExecutionReady);
    }

    [Fact]
    public void InputAndNestingLimitsFailWithoutPartialDocuments()
    {
        var oversized = ComposeParser.Parse(new string(' ', 1_048_577));
        Assert.Null(oversized.Document);
        Assert.Equal(new ComposeDiagnostic("InputTooLarge", 1, 1), oversized.Error);
        var nested = ComposeParser.Parse("services: {}\nx-extra: " +
            new string('[', 64) + "value" + new string(']', 64));
        Assert.Null(nested.Document);
        Assert.Equal("NestingTooDeep", nested.Error?.Code);
    }
}
