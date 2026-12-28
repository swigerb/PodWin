using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The presets file, on a throwaway folder under the temp directory. Nothing here touches WSLc, WSL or anything outside it.
public sealed class RunPresetStoreTests : IDisposable
{
    private const string secret = "pw-marker-9e4a1c27-never-print";
    private readonly string root = Path.Combine(Path.GetTempPath(), "podwin-presets-" + Guid.NewGuid().ToString("N"));
    private string PresetFile => Path.Combine(root, "run-presets.json");

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task AMissingFileIsAnEmptyListThatCanBeSaved()
    {
        var result = await Store().LoadAsync(default);

        Assert.Empty(result.Presets);
        Assert.Equal(RunPresetLoadNotice.None, result.Notice);
        Assert.True(result.CanSave);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task ASaveWritesTheSchemaVersionAndTheFileReadsBackWithEveryField()
    {
        var preset = Full("Postgres dev");

        await Store().SaveAsync([preset], default);
        var loaded = await Store().LoadAsync(default);

        using var document = JsonDocument.Parse(File.ReadAllBytes(PresetFile));
        Assert.Equal(2, document.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.Equal(JsonRunPresetStore.CurrentSchemaVersion, 2);
        Assert.True(loaded.CanSave);
        AssertSame(preset, Assert.Single(loaded.Presets), expectHiddenValue: false);
    }

    [Fact]
    public async Task AHiddenValueIsLeftOutByDefaultAndSavedOnlyWhenTheSeparateChoiceIsMade()
    {
        var values = Values() with
        {
            Environment =
            [
                new("POSTGRES_USER", new("app"), false),
                new("POSTGRES_PASSWORD", new(secret), true),
                new("EMPTY_HIDDEN", null, true)
            ]
        };

        await Store().SaveAsync([new("without", values)], default);
        var without = File.ReadAllText(PresetFile);
        var loadedWithout = Assert.Single((await Store().LoadAsync(default)).Presets);
        await Store().SaveAsync([new("with", values, IncludesHiddenValues: true)], default);
        var with = File.ReadAllText(PresetFile);
        var loadedWith = Assert.Single((await Store().LoadAsync(default)).Presets);

        Assert.DoesNotContain(secret, without, StringComparison.Ordinal);
        Assert.Contains("POSTGRES_PASSWORD", without, StringComparison.Ordinal);
        Assert.Contains("\"app\"", without, StringComparison.Ordinal);
        AssertNoReadableForm(with);
        Assert.Contains("EncryptedValue", with, StringComparison.Ordinal);
        Assert.False(loadedWithout.IncludesHiddenValues);
        Assert.Null(loadedWithout.Values.Environment[1].Value);
        Assert.True(loadedWith.IncludesHiddenValues);
        Assert.Equal(secret, loadedWith.Values.Environment[1].Value!.Reveal());
        Assert.Null(loadedWith.Values.Environment[2].Value);
    }

    [Fact]
    public async Task ARequiredValueAndALicenseBelongToAStarterAndAreNotSaved()
    {
        var values = Values() with
        {
            Environment = [new("ACCEPT_EULA", new("Y"), false, Required: true, License: new("Contoso EULA", "https://example.test/eula"), LicenseAccepted: true)]
        };

        await Store().SaveAsync([new("starter", values)], default);

        var text = File.ReadAllText(PresetFile);
        Assert.DoesNotContain("Contoso", text, StringComparison.Ordinal);
        Assert.DoesNotContain("example.test", text, StringComparison.Ordinal);
        var loaded = Assert.Single((await Store().LoadAsync(default)).Presets).Values.Environment[0];
        Assert.False(loaded.Required);
        Assert.Null(loaded.License);
        Assert.False(loaded.LicenseAccepted);
    }

    [Fact]
    public async Task ASaveReplacesTheFileInOneStepAndLeavesNoStagingFile()
    {
        await Store().SaveAsync([Full("one")], default);
        var before = File.ReadAllBytes(PresetFile);

        await Store().SaveAsync([Full("one"), Full("two")], default);

        Assert.NotEqual(before, File.ReadAllBytes(PresetFile));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        Assert.Equal(["one", "two"], (await Store().LoadAsync(default)).Presets.Select(preset => preset.Name));
    }

    [Fact]
    public async Task AFailedReplaceLeavesTheOldFileWholeAndNoStagingFile()
    {
        await Store().SaveAsync([Full("one")], default);
        var before = File.ReadAllBytes(PresetFile);

        // A reader that allows reading but not replacing makes the replace fail with a sharing violation, after its retries.
        using (new FileStream(PresetFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAsync<IOException>(() => Store().SaveAsync([Full("one"), Full("two")], default));

        Assert.Equal(before, File.ReadAllBytes(PresetFile));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        Assert.Equal(["one"], (await Store().LoadAsync(default)).Presets.Select(preset => preset.Name));
    }

    [Fact]
    public async Task ACanceledSaveWritesNothing()
    {
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store().SaveAsync([Full("one")], canceled.Token));

        Assert.False(File.Exists(PresetFile));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    public static TheoryData<string> DamagedFiles() => new()
    {
        "{",
        "",
        "[]",
        "null",
        "{}",
        """{"SchemaVersion":"1","Presets":[]}""",
        """{"SchemaVersion":0,"Presets":[]}""",
        """{"SchemaVersion":-1,"Presets":[]}""",
        """{"SchemaVersion":1,"Presets":[null]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a"}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"","Values":{}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":" padded ","Values":{}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"control\u0007","Values":{}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"lone\ud800surrogate","Values":{}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a","Values":{}},{"Name":"A","Values":{}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a","Values":{"Restart":"never"}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a","Values":{"Mounts":[{"Kind":"Tmpfs","Source":"","ContainerPath":"/t"}]}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a","Values":{"Mounts":[null]}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a","Values":{"Ports":[null]}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a","Values":{"Environment":[{"Name":null}]}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a","Values":{"Name":null}}]}""",
        """{"SchemaVersion":1,"Presets":[{"Name":"a","Values":{"Environment":[{"Name":"A","EncryptedValue":"AA==","Hidden":true}]}}]}""",
        """{"SchemaVersion":2,"Presets":[{"Name":"a","Values":{"Environment":[{"Name":"A","Value":"plain","Hidden":true}]}}]}""",
        """{"SchemaVersion":2,"Presets":[{"Name":"a","Values":{"Environment":[{"Name":"A","EncryptedValue":"AA==","Hidden":false}]}}]}"""
    };

    [Theory]
    [MemberData(nameof(DamagedFiles))]
    public async Task ADamagedFileIsReportedKeptAndNeverOverwritten(string content)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(PresetFile, content);

        var result = await Store().LoadAsync(default);

        Assert.Equal(RunPresetLoadNotice.Invalid, result.Notice);
        Assert.False(result.CanSave);
        Assert.Empty(result.Presets);
        await Assert.ThrowsAsync<IOException>(() => Store().SaveAsync([Full("new")], default));
        Assert.Equal(content, File.ReadAllText(PresetFile));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Fact]
    public async Task EveryLimitOfTheFileMakesItDamagedWhenExceeded()
    {
        Directory.CreateDirectory(root);
        var tooMany = Enumerable.Range(0, 51).Select(index => new { Name = "p" + index, Values = new { } });
        var cases = new[]
        {
            JsonSerializer.Serialize(new { SchemaVersion = 1, Presets = tooMany }),
            Preset(new { Name = new string('n', 65), Values = new { } }),
            Preset(new { Name = "a", Values = new { Name = new string('x', RunPresetLimits.MaximumTextLength + 1) } }),
            Preset(new { Name = "a", Values = new { Arguments = Enumerable.Repeat("x", RunPresetLimits.MaximumArguments + 1) } }),
            Preset(new { Name = "a", Values = new { Ports = Enumerable.Repeat(new { HostPort = "1", ContainerPort = "1" }, 11) } }),
            Preset(new { Name = "a", Values = new { Environment = Enumerable.Repeat(new { Name = "A", Value = "1", Hidden = false }, 51) } }),
            Preset(new { Name = "a", Values = new { Mounts = Enumerable.Repeat(new { Kind = "Volume", Source = "v", ContainerPath = "/v", ReadOnly = false }, 11) } }),
            Preset(new { Name = "a", Values = new { Environment = new[] { new { Name = "A", Value = new string('v', RunInputRules.MaximumEnvironmentValueLength + 1), Hidden = false } } } })
        };

        foreach (var content in cases)
        {
            File.WriteAllText(PresetFile, content);

            Assert.Equal(RunPresetLoadNotice.Invalid, (await Store().LoadAsync(default)).Notice);
        }

        static string Preset(object preset) => JsonSerializer.Serialize(new { SchemaVersion = 1, Presets = new[] { preset } });
    }

    [Fact]
    public async Task AFileAtTheLimitsLoads()
    {
        Directory.CreateDirectory(root);
        var presets = Enumerable.Range(0, 50).Select(index => Full("p" + index) with
        {
            Name = new string((char)('a' + index % 26), 1) + index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)
        });
        await Store().SaveAsync([.. presets], default);

        var result = await Store().LoadAsync(default);

        Assert.Equal(50, result.Presets.Length);
        Assert.True(result.CanSave);
    }

    [Fact]
    public async Task ANewerFileIsReportedKeptAndNeverOverwritten()
    {
        Directory.CreateDirectory(root);
        const string content = """{"SchemaVersion":3,"Presets":[{"Name":"future","Something":"new"}]}""";
        File.WriteAllText(PresetFile, content);

        var result = await Store().LoadAsync(default);

        Assert.Equal(RunPresetLoadNotice.UnsupportedSchema, result.Notice);
        Assert.False(result.CanSave);
        Assert.Empty(result.Presets);
        await Assert.ThrowsAsync<IOException>(() => Store().SaveAsync([Full("new")], default));
        Assert.Equal(content, File.ReadAllText(PresetFile));
    }

    [Fact]
    public async Task AFileThatIsTooLargeIsDamagedAndNeverRead()
    {
        Directory.CreateDirectory(root);
        await using (var stream = new FileStream(PresetFile, FileMode.Create))
            stream.SetLength(RunPresetLimits.MaximumFileBytes + 1);

        var result = await Store().LoadAsync(default);

        Assert.Equal(RunPresetLoadNotice.Invalid, result.Notice);
        Assert.False(result.CanSave);
    }

    [Fact]
    public async Task AFileThatCanNotBeReadNowIsReportedAndKept()
    {
        await Store().SaveAsync([Full("one")], default);
        var before = File.ReadAllBytes(PresetFile);

        RunPresetLoadResult result;
        await using (new FileStream(PresetFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            result = await Store().LoadAsync(default);

        Assert.Equal(RunPresetLoadNotice.Unreadable, result.Notice);
        Assert.False(result.CanSave);
        Assert.Equal(before, File.ReadAllBytes(PresetFile));
    }

    [Fact]
    public async Task StartingANewListSetsADamagedFileAsideWithItsContentAndThenSavesAreAllowed()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(PresetFile, "{ damaged");

        await Store().StartNewAsync(default);
        await Store().SaveAsync([Full("fresh")], default);

        var kept = Assert.Single(Directory.GetFiles(root, "run-presets.json.kept-*"));
        Assert.Equal("{ damaged", File.ReadAllText(kept));
        Assert.Equal(["fresh"], (await Store().LoadAsync(default)).Presets.Select(preset => preset.Name));
    }

    [Fact]
    public async Task StartingANewListLeavesAFileThatPodWinReadsAlone()
    {
        await Store().SaveAsync([Full("one")], default);
        var before = File.ReadAllBytes(PresetFile);

        await Store().StartNewAsync(default);

        Assert.Equal(before, File.ReadAllBytes(PresetFile));
        Assert.Empty(Directory.GetFiles(root, "*.kept-*"));
    }

    [Fact]
    public async Task APresetThatTheFileCouldNotReadBackIsRefusedAtSaveNotAtTheNextStart()
    {
        var toolong = Full("a") with { Values = Values() with { WorkingDirectory = new string('/', RunPresetLimits.MaximumTextLength + 1) } };

        await Assert.ThrowsAsync<RunPresetsTooLargeException>(() => Store().SaveAsync([toolong], default));

        Assert.False(File.Exists(PresetFile));
    }

    [Fact]
    public async Task AListThatIsTooLargeForTheFileIsRefusedAndNothingIsWritten()
    {
        var big = Enumerable.Range(0, 50).Select(index => new RunPreset("p" + index, Values() with
        {
            Environment = [.. Enumerable.Range(0, 6).Select(item => new RunFormEnvironmentValue("V" + item, new(new string('x', RunInputRules.MaximumEnvironmentValueLength)), false))]
        })).ToImmutableArray();

        await Assert.ThrowsAsync<RunPresetsTooLargeException>(() => Store().SaveAsync(big, default));

        Assert.False(File.Exists(PresetFile));
    }

    [Fact]
    public async Task ABadListIsAProgrammingErrorAndNeverWritten()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Store().SaveAsync(default, default));
        await Assert.ThrowsAsync<ArgumentException>(() => Store().SaveAsync([Full("a"), Full("A")], default));
        await Assert.ThrowsAsync<ArgumentException>(() => Store().SaveAsync([Full(" a")], default));
        await Assert.ThrowsAsync<ArgumentException>(() => Store().SaveAsync([Full("")], default));
        await Assert.ThrowsAsync<ArgumentException>(
            () => Store().SaveAsync([.. Enumerable.Range(0, 51).Select(index => Full("p" + index))], default));

        Assert.False(File.Exists(PresetFile));
    }

    [Fact]
    public async Task TheMarkerIsNotInAPresetThatLeavesHiddenValuesOutOrInItsTextForms()
    {
        var preset = new RunPreset("marker", Values() with { Environment = [new("TOKEN", new(secret), true), new("MODE", new("plain"), false)] });

        await Store().SaveAsync([preset], default);

        Assert.DoesNotContain(secret, File.ReadAllText(PresetFile), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, preset.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, preset.Values.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, preset.Values.Environment[0].ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, JsonSerializer.Serialize(preset), StringComparison.Ordinal);
    }

    private const string oldFile =
        """{"SchemaVersion":1,"Presets":[{"Name":"old","IncludesHiddenValues":true,"Values":{"Name":"","WorkingDirectory":"","Environment":[{"Name":"USER","Value":"app","Hidden":false},{"Name":"TOKEN","Value":"pw-marker-9e4a1c27-never-print","Hidden":true}]}}]}""";

    [Fact]
    public async Task AnOldFileWithPlainTextIsReadAndTheNextSaveEncryptsIt()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(PresetFile, oldFile);

        var loaded = await Store().LoadAsync(default);
        Assert.Equal(oldFile, File.ReadAllText(PresetFile));
        await Store().SaveAsync(loaded.Presets, default);

        Assert.Equal(secret, Assert.Single(loaded.Presets).Values.Environment[1].Value!.Reveal());
        AssertNoReadableForm(File.ReadAllText(PresetFile));
        Assert.Equal(secret, Assert.Single((await Store().LoadAsync(default)).Presets).Values.Environment[1].Value!.Reveal());
    }

    [Fact]
    public async Task AValueFromAnotherUserLeavesTheRestAloneAndSurvivesASaveUntilItsOwnerReadsItAgain()
    {
        await Store(new FakeHiddenValueProtector(1)).SaveAsync([WithSecret("shared")], default);

        var other = await Store(new FakeHiddenValueProtector(2)).LoadAsync(default);

        var preset = Assert.Single(other.Presets);
        Assert.True(other.CanSave);
        Assert.Equal("app", preset.Values.Environment[0].Value!.Reveal());
        Assert.Null(preset.Values.Environment[1].Value);
        Assert.Equal([1], preset.UnreadableHiddenValues.Keys);
        await Store(new FakeHiddenValueProtector(2)).SaveAsync([preset with { Name = "renamed" }, Full("more")], default);
        var back = await Store(new FakeHiddenValueProtector(1)).LoadAsync(default);
        Assert.Equal(secret, back.Presets[0].Values.Environment[1].Value!.Reveal());
        Assert.Empty(back.Presets[0].UnreadableHiddenValues);
    }

    [Theory]
    [InlineData("not base64!")]
    [InlineData("")]
    [InlineData("AAAA")]
    public async Task ADamagedEncryptedValueIsOnlyThatValueAndNeverAnEmptyOne(string damaged)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(PresetFile, JsonSerializer.Serialize(new
        {
            SchemaVersion = 2,
            Presets = new[]
            {
                new { Name = "a", IncludesHiddenValues = true, Values = new { Name = "kept", WorkingDirectory = "", Environment = new[] { new { Name = "TOKEN", EncryptedValue = damaged, Hidden = true } } } }
            }
        }));

        var result = await Store().LoadAsync(default);

        var preset = Assert.Single(result.Presets);
        Assert.Equal(RunPresetLoadNotice.None, result.Notice);
        Assert.Equal("kept", preset.Values.Name);
        Assert.Null(preset.Values.Environment[0].Value);
        Assert.Equal([0], preset.UnreadableHiddenValues.Keys);
    }

    [Fact]
    public async Task AValueThatCanNotBeEncryptedIsNotSavedAndTheOldFileAndTheErrorDoNotShowIt()
    {
        await Store().SaveAsync([Full("one")], default);
        var before = File.ReadAllBytes(PresetFile);

        var failure = await Assert.ThrowsAsync<IOException>(
            () => Store(new FakeHiddenValueProtector { FailToProtect = true }).SaveAsync([WithSecret("two")], default));

        Assert.DoesNotContain(secret, failure.ToString(), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(PresetFile));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Fact]
    public async Task AHiddenValueBeyondTheLimitsOrNotWellFormedIsRefusedBeforeItIsEncrypted()
    {
        foreach (var bad in new[] { new string('v', RunInputRules.MaximumEnvironmentValueLength + 1), "lone\ud800surrogate" })
            await Assert.ThrowsAsync<RunPresetsTooLargeException>(() => Store().SaveAsync([WithSecret("a", bad)], default));

        Assert.False(File.Exists(PresetFile));
    }

    [Fact]
    public async Task AnEmptyHiddenValueThatWasSavedComesBackEmptyAndIsNotUnreadable()
    {
        await Store().SaveAsync([WithSecret("a", "")], default);

        var preset = Assert.Single((await Store().LoadAsync(default)).Presets);

        Assert.Equal("", preset.Values.Environment[1].Value!.Reveal());
        Assert.Empty(preset.UnreadableHiddenValues);
    }

    // The real Windows data protection, which exists only there. It writes nothing outside the throwaway folder.
    [Fact]
    public async Task WindowsEncryptsAndDecryptsForThisUserAndRefusesDamagedData()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var windows = new WindowsHiddenValueProtector();

        await Store(windows).SaveAsync([WithSecret("real"), WithSecret("empty", "")], default);
        var loaded = (await Store(windows).LoadAsync(default)).Presets;

        AssertNoReadableForm(File.ReadAllText(PresetFile));
        Assert.Equal(secret, loaded[0].Values.Environment[1].Value!.Reveal());
        Assert.Equal("", loaded[1].Values.Environment[1].Value!.Reveal());
        var encrypted = windows.Protect(Encoding.UTF8.GetBytes(secret));
        encrypted[^1] ^= 1;
        Assert.Null(windows.Unprotect(encrypted));
        Assert.Null(windows.Unprotect([]));
    }

    private static void AssertNoReadableForm(string file)
    {
        Assert.DoesNotContain(secret, file, StringComparison.OrdinalIgnoreCase);
        foreach (var bytes in new[] { Encoding.UTF8.GetBytes(secret), Encoding.Unicode.GetBytes(secret) })
        {
            Assert.DoesNotContain(Convert.ToBase64String(bytes).TrimEnd('='), file, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToHexString(bytes), file, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static RunPreset WithSecret(string name, string value = secret) => new(
        name, Values() with { Environment = [new("USER", new("app"), false), new("TOKEN", new(value), true)] }, IncludesHiddenValues: true);

    private JsonRunPresetStore Store(IHiddenValueProtector? protector = null) => new(root, protector ?? new FakeHiddenValueProtector());

    private static RunFormValues Values() => new()
    {
        Name = "pg",
        Arguments = ["-c", "max_connections=200"],
        Ports = [new("5432", "5432"), new("8080", "80")],
        WorkingDirectory = "/srv",
        Restart = OrdinaryRestartPolicy.UnlessStopped,
        Environment = [new("POSTGRES_USER", new("app"), false), new("POSTGRES_PASSWORD", null, true)],
        Mounts =
        [
            new(OrdinaryRunMountKind.WindowsFolder, @"C:\Projects\data", "/data", true),
            new(OrdinaryRunMountKind.Volume, "pgdata", "/var/lib/postgresql/data", false)
        ]
    };

    private static RunPreset Full(string name) => new(name, Values());

    private static void AssertSame(RunPreset expected, RunPreset actual, bool expectHiddenValue)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.IncludesHiddenValues, actual.IncludesHiddenValues);
        Assert.Equal(expected.Values.Name, actual.Values.Name);
        Assert.Equal(expected.Values.Arguments.ToArray(), actual.Values.Arguments.ToArray());
        Assert.Equal(expected.Values.Ports.ToArray(), actual.Values.Ports.ToArray());
        Assert.Equal(expected.Values.WorkingDirectory, actual.Values.WorkingDirectory);
        Assert.Equal(expected.Values.Restart, actual.Values.Restart);
        Assert.Equal(expected.Values.Mounts.ToArray(), actual.Values.Mounts.ToArray());
        Assert.Equal(
            expected.Values.Environment.Select(item => (item.Name, item.Hidden, item.Value?.Reveal())),
            actual.Values.Environment.Select(item => (item.Name, item.Hidden, item.Value?.Reveal())));
        Assert.True(expectHiddenValue || actual.Values.Environment.All(item => !item.Hidden || item.Value is null));
    }
}
