using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.Core.Catalog;

namespace PodWin.Core.Tests.Catalog;

public sealed class SafeStartersCatalogLoaderTests
{
    private const string baseCatalog = """
        {
          "schemaVersion": "1.0",
          "catalogRevision": "2026-12-23",
          "categories": [ { "id": "tools", "labelKey": "CatalogCategory_Tools", "defaultLabel": "Tools" } ],
          "items": [
            {
              "id": "svc",
              "displayName": "Service",
              "categoryId": "tools",
              "registry": "docker.io",
              "repository": "library/svc",
              "defaultTag": "1-alpine",
              "pullReference": "docker.io/library/svc:1-alpine",
              "trustBadge": "docker-official",
              "publisher": "Docker",
              "summary": "A service.",
              "architectures": ["linux/amd64", "linux/arm64"],
              "launchKind": "service",
              "sandboxFriendly": false,
              "runPreset": {
                "defaultContainerName": "svc-box",
                "args": ["--serve"],
                "ports": [
                  { "containerPort": 80, "suggestedHostPort": 8080, "protocol": "tcp", "browserScheme": "http", "label": "HTTP" },
                  { "containerPort": 5432, "suggestedHostPort": 5432, "protocol": "tcp", "label": "Database" }
                ],
                "environment": [
                  { "name": "PASSWORD", "defaultValue": "", "required": true, "isSecret": true, "description": "The password." },
                  { "name": "MODE", "defaultValue": "dev", "required": false, "isSecret": false, "description": "The mode." },
                  { "name": "ACCEPT_LICENSE", "defaultValue": "", "required": true, "isSecret": false, "description": "Accepts the license.", "licenseUrl": "https://example.test/license", "acceptedValue": "Y" }
                ],
                "mounts": [ { "containerPath": "/data", "purpose": "Data" } ]
              }
            },
            {
              "id": "box",
              "displayName": "Box",
              "categoryId": "tools",
              "registry": "mcr.microsoft.com",
              "repository": "tools/box",
              "defaultTag": "latest",
              "pullReference": "mcr.microsoft.com/tools/box:latest",
              "trustBadge": "microsoft-official",
              "publisher": "Microsoft",
              "summary": "A box.",
              "architectures": ["linux/amd64"],
              "launchKind": "shell",
              "sandboxFriendly": true,
              "runPreset": { "defaultContainerName": "box", "args": [], "ports": [], "environment": [], "mounts": [] }
            }
          ]
        }
        """;

    // Each case changes the base catalog in one way. SchemaRejects says whether the JSON schema also refuses it; the
    // others are rules that a schema cannot express.
    public static IEnumerable<object[]> BrokenCatalogs() => new (string Name, Func<string, string> Change, CatalogRefusalReason Reason, bool SchemaRejects)[]
    {
        ("unknown root member", Edit(root => root["extra"] = 1), CatalogRefusalReason.Malformed, true),
        ("unknown item member", Edit(root => Item(root)["extra"] = "x"), CatalogRefusalReason.Malformed, true),
        ("unknown preset member", Edit(root => Preset(root)["extra"] = 1), CatalogRefusalReason.Malformed, true),
        ("missing publisher", Edit(root => Item(root).Remove("publisher")), CatalogRefusalReason.Malformed, true),
        ("missing launch kind", Edit(root => Item(root).Remove("launchKind")), CatalogRefusalReason.Malformed, true),
        ("missing args", Edit(root => Preset(root).Remove("args")), CatalogRefusalReason.Malformed, true),
        ("missing port label", Edit(root => Port(root, 0).Remove("label")), CatalogRefusalReason.Malformed, true),
        ("null summary", Edit(root => Item(root)["summary"] = null), CatalogRefusalReason.Malformed, true),
        ("null args", Edit(root => Preset(root)["args"] = null), CatalogRefusalReason.Malformed, true),
        ("null environment description", Edit(root => Variable(root, 1)["description"] = null), CatalogRefusalReason.Malformed, true),
        ("text for a flag", Edit(root => Item(root)["sandboxFriendly"] = "yes"), CatalogRefusalReason.Malformed, true),
        ("text for a writable folder", Edit(root => Preset(root)["mounts"]![0]!["writable"] = "yes"), CatalogRefusalReason.Malformed, true),
        ("text for a port", Edit(root => Port(root, 0)["containerPort"] = "80"), CatalogRefusalReason.Malformed, true),
        ("launch kind in another letter case", Edit(root => Item(root)["launchKind"] = "Service"), CatalogRefusalReason.Malformed, true),
        ("launch kind as a number", Edit(root => Item(root)["launchKind"] = 1), CatalogRefusalReason.Malformed, true),
        ("unknown launch kind", Edit(root => Item(root)["launchKind"] = "daemon"), CatalogRefusalReason.Malformed, true),
        ("retired Quay.io badge", Edit(root => Item(root)["trustBadge"] = "quay-official"), CatalogRefusalReason.Malformed, true),
        ("repeated member", json => json.Replace("\"id\": \"svc\"", "\"id\": \"svc\", \"id\": \"svc\"", StringComparison.Ordinal), CatalogRefusalReason.Malformed, false),
        ("not JSON", _ => "not json", CatalogRefusalReason.Malformed, false),
        ("empty document", _ => "", CatalogRefusalReason.Malformed, false),
        ("null document", _ => "null", CatalogRefusalReason.Malformed, true),
        ("array document", _ => "[]", CatalogRefusalReason.Malformed, true),
        ("future schema version", Edit(root => root["schemaVersion"] = "2.0"), CatalogRefusalReason.UnsupportedSchemaVersion, true),
        ("revision in another shape", Edit(root => root["catalogRevision"] = "22-12-2026"), CatalogRefusalReason.InvalidRevision, true),
        ("revision that is not a date", Edit(root => root["catalogRevision"] = "2026-13-40"), CatalogRefusalReason.InvalidRevision, false),
        ("no categories", Edit(root => root["categories"] = new JsonArray()), CatalogRefusalReason.NoCategories, true),
        ("no items", Edit(root => root["items"] = new JsonArray()), CatalogRefusalReason.NoItems, true),
        ("category id in capitals", Edit(root => root["categories"]![0]!["id"] = "Tools"), CatalogRefusalReason.InvalidCategory, true),
        ("repeated category", Edit(root => root["categories"]!.AsArray().Add(root["categories"]![0]!.DeepClone())), CatalogRefusalReason.DuplicateCategory, false),
        ("repeated item id", Edit(root => Item(root, 1)["id"] = "svc"), CatalogRefusalReason.DuplicateItemId, false),
        ("item id in capitals", Edit(root => Item(root)["id"] = "Svc"), CatalogRefusalReason.InvalidItem, true),
        ("display name too long", Edit(root => Item(root)["displayName"] = new string('n', 65)), CatalogRefusalReason.InvalidItem, true),
        ("blank summary", Edit(root => Item(root)["summary"] = "  "), CatalogRefusalReason.InvalidItem, false),
        ("summary too long", Edit(root => Item(root)["summary"] = new string('s', 141)), CatalogRefusalReason.InvalidItem, true),
        ("empty publisher", Edit(root => Item(root)["publisher"] = ""), CatalogRefusalReason.InvalidItem, true),
        ("container name in capitals", Edit(root => Preset(root)["defaultContainerName"] = "Svc_Box"), CatalogRefusalReason.InvalidItem, true),
        ("unknown category", Edit(root => Item(root)["categoryId"] = "other"), CatalogRefusalReason.UnknownCategory, false),
        ("unsupported registry", Edit(root => Item(root)["registry"] = "ghcr.io"), CatalogRefusalReason.UnsupportedRegistry, true),
        ("tag that starts with a dash", Edit(root => Item(root)["defaultTag"] = "-x"), CatalogRefusalReason.InvalidReference, true),
        ("repository in capitals", Edit(root => Item(root)["repository"] = "Library/Svc"), CatalogRefusalReason.InvalidReference, true),
        ("reference longer than the pull validator allows", Edit(root =>
        {
            var repository = "library/" + new string('a', 520);
            Item(root)["repository"] = repository;
            Item(root)["pullReference"] = $"docker.io/{repository}:1-alpine";
        }), CatalogRefusalReason.InvalidReference, false),
        ("pull reference that is not registry, repository and tag", Edit(root => Item(root)["pullReference"] = "docker.io/library/svc:2"), CatalogRefusalReason.ReferenceMismatch, false),
        ("Microsoft badge outside Microsoft Artifact Registry", Edit(root => Item(root)["trustBadge"] = "microsoft-official"), CatalogRefusalReason.TrustBadgeMismatch, false),
        ("Docker Official badge outside library", Edit(root =>
        {
            Item(root)["repository"] = "svc/svc";
            Item(root)["pullReference"] = "docker.io/svc/svc:1-alpine";
        }), CatalogRefusalReason.TrustBadgeMismatch, false),
        ("Docker Official badge on Quay.io", Edit(root =>
        {
            Item(root)["registry"] = "quay.io";
            Item(root)["pullReference"] = "quay.io/library/svc:1-alpine";
        }), CatalogRefusalReason.TrustBadgeMismatch, false),
        ("Docker-sponsored badge under library", Edit(root => Item(root)["trustBadge"] = "docker-sponsored"), CatalogRefusalReason.TrustBadgeMismatch, false),
        ("no architecture", Edit(root => Item(root)["architectures"] = new JsonArray()), CatalogRefusalReason.InvalidArchitectures, true),
        ("repeated architecture", Edit(root => Item(root)["architectures"] = new JsonArray("linux/amd64", "linux/amd64")), CatalogRefusalReason.InvalidArchitectures, true),
        ("unknown architecture", Edit(root => Item(root)["architectures"] = new JsonArray("linux/riscv64")), CatalogRefusalReason.InvalidArchitectures, true),
        ("empty argument", Edit(root => Preset(root)["args"] = new JsonArray("--serve", "")), CatalogRefusalReason.BlankArgument, true),
        ("argument of spaces", Edit(root => Preset(root)["args"] = new JsonArray(" ")), CatalogRefusalReason.BlankArgument, false),
        ("container port 0", Edit(root => Port(root, 0)["containerPort"] = 0), CatalogRefusalReason.InvalidPort, true),
        ("container port 65536", Edit(root => Port(root, 0)["containerPort"] = 65536), CatalogRefusalReason.InvalidPort, true),
        ("host port below 1024", Edit(root => Port(root, 0)["suggestedHostPort"] = 80), CatalogRefusalReason.InvalidPort, true),
        ("UDP port", Edit(root => Port(root, 0)["protocol"] = "udp"), CatalogRefusalReason.InvalidPort, true),
        ("browser scheme ftp", Edit(root => Port(root, 0)["browserScheme"] = "ftp"), CatalogRefusalReason.InvalidPort, true),
        ("repeated container port", Edit(root => Port(root, 1)["containerPort"] = 80), CatalogRefusalReason.DuplicatePort, false),
        ("repeated host port", Edit(root => Port(root, 1)["suggestedHostPort"] = 8080), CatalogRefusalReason.DuplicatePort, false),
        ("secret with a default", Edit(root => Variable(root, 0)["defaultValue"] = "hunter2"), CatalogRefusalReason.SecretHasDefault, true),
        ("variable name in lower case", Edit(root => Variable(root, 1)["name"] = "mode"), CatalogRefusalReason.InvalidEnvironment, true),
        ("repeated variable name", Edit(root => Variable(root, 1)["name"] = "PASSWORD"), CatalogRefusalReason.InvalidEnvironment, false),
        ("empty variable description", Edit(root => Variable(root, 1)["description"] = ""), CatalogRefusalReason.InvalidEnvironment, true),
        ("license over HTTP", Edit(root => Variable(root, 2)["licenseUrl"] = "http://example.test/license"), CatalogRefusalReason.LicenseUrlNotHttps, true),
        ("license address with credentials", Edit(root => Variable(root, 2)["licenseUrl"] = "https://user:secret@example.test/license"), CatalogRefusalReason.LicenseUrlNotHttps, true),
        ("license without an accepted value", Edit(root => Variable(root, 2).Remove("acceptedValue")), CatalogRefusalReason.LicenseIncomplete, true),
        ("accepted value without a license", Edit(root => Variable(root, 2).Remove("licenseUrl")), CatalogRefusalReason.LicenseIncomplete, true),
        ("license accepted by default", Edit(root => Variable(root, 2)["defaultValue"] = "Y"), CatalogRefusalReason.LicenseAcceptedByDefault, true),
        ("mount without a leading slash", Edit(root => Preset(root)["mounts"]![0]!["containerPath"] = "data"), CatalogRefusalReason.InvalidMount, true),
        ("empty mount purpose", Edit(root => Preset(root)["mounts"]![0]!["purpose"] = ""), CatalogRefusalReason.InvalidMount, true),
        ("right-to-left override in the display name", Edit(root => Item(root)["displayName"] = "Service\u202e"), CatalogRefusalReason.HiddenCharacters, false),
        ("line break and bell in the summary", Edit(root => Item(root)["summary"] = "A service.\n\u0007"), CatalogRefusalReason.HiddenCharacters, false),
        ("zero-width space in the publisher", Edit(root => Item(root)["publisher"] = "Docker\u200b"), CatalogRefusalReason.HiddenCharacters, false),
        ("NUL in an argument", Edit(root => Preset(root)["args"] = new JsonArray("--serve", "--name=a\0b")), CatalogRefusalReason.HiddenCharacters, false),
        ("blank category label", Edit(root => root["categories"]![0]!["defaultLabel"] = "  "), CatalogRefusalReason.InvalidCategory, false),
        ("label key without the catalog prefix", Edit(root => root["categories"]![0]!["labelKey"] = "Tools"), CatalogRefusalReason.InvalidCategory, true),
        ("label key with nothing after the prefix", Edit(root => root["categories"]![0]!["labelKey"] = "CatalogCategory_"), CatalogRefusalReason.InvalidCategory, true),
        ("label key with a space", Edit(root => root["categories"]![0]!["labelKey"] = "CatalogCategory_Dev Tools"), CatalogRefusalReason.InvalidCategory, true),
        ("label key with a dot", Edit(root => root["categories"]![0]!["labelKey"] = "CatalogCategory_Tools.Text"), CatalogRefusalReason.InvalidCategory, true),
        ("label key longer than 48 characters after the prefix", Edit(root => root["categories"]![0]!["labelKey"] = "CatalogCategory_" + new string('K', 49)), CatalogRefusalReason.InvalidCategory, true)
    }.Select(row => new object[] { row.Name, row.Change, row.Reason, row.SchemaRejects });

    [Fact]
    public void ACatalogThatBreaksNoRuleLoadsWithEveryOptionalMemberLeftOut()
    {
        var result = Load(baseCatalog);

        var catalog = Assert.IsType<SafeStartersCatalog>(result.Catalog);
        Assert.Null(result.Refusal);
        Assert.Equal(StarterLaunchKind.Shell, catalog.Items[1].LaunchKind);
        Assert.Equal(StarterTrustBadge.MicrosoftOfficial, catalog.Items[1].TrustBadge);
        Assert.Null(catalog.Items[0].RunPreset.Ports[1].BrowserScheme);
        Assert.Null(catalog.Items[0].RunPreset.Environment[1].LicenseUrl);
        Assert.Equal("Y", catalog.Items[0].RunPreset.Environment[2].AcceptedValue);
    }

    [Fact]
    public void TheFixtureAlsoPassesTheSchema()
    {
        Assert.Empty(MiniJsonSchema.Validate(Schema(), JsonElement.Parse(baseCatalog)));
    }

    [Theory]
    [MemberData(nameof(BrokenCatalogs))]
    public void ABrokenCatalogIsRefusedWithItsReasonAndTheSchemaAgrees(
        string name, Func<string, string> change, CatalogRefusalReason reason, bool schemaRejects)
    {
        var json = change(baseCatalog);

        var result = Load(json);

        Assert.True(result.Refusal?.Reason == reason, $"{name}: {result.Refusal?.Reason.ToString() ?? "loaded"}");
        Assert.Null(result.Catalog);
        if (JsonValidity(json) is { } document)
            Assert.True(schemaRejects == MiniJsonSchema.Validate(Schema(), document).Count > 0, $"{name}: schema");
    }

    [Fact]
    public void OneBrokenItemRefusesTheWholeCatalogAndNamesTheItem()
    {
        var json = Edit(root => Preset(root, 1)["defaultContainerName"] = "Not Valid")(baseCatalog);

        var result = Load(json);

        Assert.False(result.IsLoaded);
        Assert.Null(result.Catalog);
        Assert.Equal(new CatalogRefusal(CatalogRefusalReason.InvalidItem, "box"), result.Refusal);
    }

    // Every string of the fixture, in document order, so that no string field is left without a case of its own.
    public static IEnumerable<object[]> StringFields() =>
        StringLeaves(JsonNode.Parse(baseCatalog)!).Select((leaf, index) => new object[] { index, leaf.GetPath() });

    [Theory]
    [MemberData(nameof(StringFields))]
    public void AHiddenCharacterAtTheEndOfAnyStringRefusesTheCatalogAndNamesTheItem(int index, string path)
    {
        var root = JsonNode.Parse(baseCatalog)!;
        var leaf = StringLeaves(root).ElementAt(index);
        leaf.ReplaceWith(leaf.GetValue<string>() + "\u202e");

        var result = Load(root.ToJsonString());

        // A fixed choice fails in the serializer before any text is read.
        var fixedChoice = path.EndsWith(".trustBadge", StringComparison.Ordinal) || path.EndsWith(".launchKind", StringComparison.Ordinal);
        string? item = fixedChoice ? null
            : path.StartsWith("$.items[0]", StringComparison.Ordinal) ? "svc"
            : path.StartsWith("$.items[1]", StringComparison.Ordinal) ? "box"
            : null;
        if (!fixedChoice && item is not null && path.EndsWith(".id", StringComparison.Ordinal))
            item += @"\u202e";
        Assert.Equal(
            new CatalogRefusal(fixedChoice ? CatalogRefusalReason.Malformed : CatalogRefusalReason.HiddenCharacters, item),
            result.Refusal);
        Assert.Null(result.Catalog);
    }

    [Theory]
    [InlineData(0x0000)] // NUL, a control character
    [InlineData(0x0007)] // bell
    [InlineData(0x0009)] // tab
    [InlineData(0x000A)] // line feed
    [InlineData(0x000D)] // carriage return
    [InlineData(0x007F)] // delete
    [InlineData(0x0085)] // next line
    [InlineData(0x00AD)] // soft hyphen, a format character
    [InlineData(0x061C)] // Arabic letter mark
    [InlineData(0x200B)] // zero-width space
    [InlineData(0x200D)] // zero-width joiner
    [InlineData(0x200E)] // left-to-right mark
    [InlineData(0x202E)] // right-to-left override
    [InlineData(0x2060)] // word joiner
    [InlineData(0x2066)] // left-to-right isolate
    [InlineData(0xFEFF)] // byte order mark
    [InlineData(0xE0001)] // language tag, outside the Basic Multilingual Plane
    [InlineData(0x2028)] // line separator
    [InlineData(0x2029)] // paragraph separator
    public void EveryCharacterOfTheHiddenCategoriesIsRefusedInTheMiddleOfAText(int codePoint)
    {
        var json = Edit(root => Item(root)["summary"] = "A serv" + char.ConvertFromUtf32(codePoint) + "ice.")(baseCatalog);

        var result = Load(json);

        Assert.Equal(CatalogRefusalReason.HiddenCharacters, result.Refusal?.Reason);
        Assert.Equal("svc", result.Refusal?.ItemId);
    }

    [Fact]
    public void NamesInOtherScriptsAndPlainSpacesStayValid()
    {
        var json = Edit(root =>
        {
            root["categories"]![0]!["defaultLabel"] = "Базы данных";
            Item(root)["displayName"] = "ベース　画像";
            Item(root)["publisher"] = "شركة المطورين";
            Item(root)["summary"] = "שירות מסד נתונים, 数据库服务, डेटाबेस सेवा, 𠮷野家, e\u0301, 🚀, a\u00a0b.";
            Preset(root)["args"] = new JsonArray("--serve", "--名前=値");
            Variable(root, 1)["defaultValue"] = "режим";
            Variable(root, 1)["description"] = "Режим работы.";
            Port(root, 0)["label"] = "ポート";
            Preset(root)["mounts"]![0]!["purpose"] = "Données";
        })(baseCatalog);

        var catalog = Load(json).Catalog;

        Assert.NotNull(catalog);
        Assert.Equal("Базы данных", catalog.Categories[0].DefaultLabel);
        Assert.Equal("ベース　画像", catalog.Items[0].DisplayName);
        Assert.Equal("شركة المطورين", catalog.Items[0].Publisher);
        Assert.Equal("שירות מסד נתונים, 数据库服务, डेटाबेस सेवा, 𠮷野家, e\u0301, 🚀, a\u00a0b.", catalog.Items[0].Summary);
        Assert.Equal<string>(["--serve", "--名前=値"], catalog.Items[0].RunPreset.Args);
    }

    [Fact]
    public void ARefusalShowsTheIdentifierOfABrokenItemAsShortText()
    {
        var result = Load(Edit(root => Item(root)["id"] = new string('A', 5000))(baseCatalog));

        Assert.Equal(new CatalogRefusal(CatalogRefusalReason.InvalidItem, new string('A', 64)), result.Refusal);
    }

    [Fact]
    public void ADocumentLargerThanTheLimitIsRefusedBeforeItIsRead()
    {
        var result = SafeStartersCatalogLoader.Load(new byte[SafeStartersCatalogLoader.MaximumBytes + 1]);

        Assert.Equal(CatalogRefusalReason.TooLarge, result.Refusal?.Reason);
    }

    [Fact]
    public async Task AFileLoadsOrIsRefusedAsUnreadable()
    {
        var directory = Path.Combine(Path.GetTempPath(), "catalog-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "catalog.json");
            await File.WriteAllTextAsync(path, baseCatalog);

            var loaded = await SafeStartersCatalogLoader.LoadFileAsync(path, CancellationToken.None);
            var missing = await SafeStartersCatalogLoader.LoadFileAsync(Path.Combine(directory, "none.json"), CancellationToken.None);

            Assert.True(loaded.IsLoaded);
            Assert.Equal(CatalogRefusalReason.Unreadable, missing.Refusal?.Reason);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    internal static CatalogLoadResult Load(string json) => SafeStartersCatalogLoader.Load(Encoding.UTF8.GetBytes(json));

    internal static JsonElement Schema() =>
        JsonElement.Parse(SourceTree.Read(@"src\PodWin.App\Assets\Catalog\safe-starters.schema.json"));

    private static JsonElement? JsonValidity(string json)
    {
        try
        {
            return JsonElement.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Func<string, string> Edit(Action<JsonNode> change) => json =>
    {
        var root = JsonNode.Parse(json)!;
        change(root);
        return root.ToJsonString();
    };

    private static JsonObject Item(JsonNode root, int index = 0) => root["items"]![index]!.AsObject();

    private static IEnumerable<JsonValue> StringLeaves(JsonNode? node)
    {
        switch (node)
        {
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                yield return value;
                break;
            case JsonObject members:
                foreach (var child in members.Select(member => member.Value).ToArray())
                    foreach (var leaf in StringLeaves(child))
                        yield return leaf;
                break;
            case JsonArray elements:
                foreach (var child in elements.ToArray())
                    foreach (var leaf in StringLeaves(child))
                        yield return leaf;
                break;
        }
    }

    private static JsonObject Preset(JsonNode root, int item = 0) => Item(root, item)["runPreset"]!.AsObject();

    private static JsonObject Port(JsonNode root, int index) => Preset(root)["ports"]![index]!.AsObject();

    private static JsonObject Variable(JsonNode root, int index) => Preset(root)["environment"]![index]!.AsObject();
}
