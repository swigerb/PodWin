using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;
using static PodWin.Core.Tests.RunFormFixtures;

namespace PodWin.Core.Tests;

public sealed class ContainerRunFormValuesTests
{
    private const string marker = "S3cr3t-Marker-9f2c";

    private static ContainerRunViewModel Create(RunFormServices? services = null, string version = "3.1.1") =>
        RunFormFixtures.Create(services, version);

    private static RunFormServices Services(FakePorts? ports = null) => new()
    {
        Ports = ports ?? new FakePorts([]),
        Folders = new FakeFolders(_ => RunFolderProblem.None),
        CurrentVolumeNames = () => ["pgdata", "cache"]
    };

    private static RunFormValues Full() => new()
    {
        Name = "web",
        Arguments = ["sh", "-c", "echo hi"],
        Ports = [new("8080", "80"), new("9090", "90"), new("9091", "91")],
        WorkingDirectory = "/srv",
        Restart = OrdinaryRestartPolicy.Always,
        Environment =
        [
            new("MODE", new RunSecretText("dev")),
            new("DB_PASSWORD", new RunSecretText(marker), Hidden: true)
        ],
        Mounts =
        [
            new(OrdinaryRunMountKind.WindowsFolder, @"C:\Data", "/data", true),
            new(OrdinaryRunMountKind.Volume, "pgdata", "/var/lib/data", false)
        ]
    };

    // ---- Apply and GetValues -------------------------------------------------------------------------------------------

    [Fact]
    public void ApplyFillsTheWholeFormAndGetValuesReadsItBackAsItWas()
    {
        var model = Create(Services());
        var values = Full();

        var result = model.Apply(values);

        Assert.True(result.Applied);
        Assert.Equal("web", model.Name);
        Assert.Equal("sh\n-c\necho hi", model.ArgumentsText);
        Assert.True(model.PublishPort);
        Assert.Equal(8080, model.HostPort);
        Assert.Equal(80, model.ContainerPort);
        Assert.Equal([(9090, 90), (9091, 91)], model.MorePorts.Select(row => (row.HostPort, row.ContainerPort)));
        Assert.Equal("/srv", model.WorkingDirectory);
        Assert.Equal(OrdinaryRestartPolicy.Always, model.Restart);
        Assert.Equal(["MODE", "DB_PASSWORD"], model.EnvironmentValues.Select(row => row.Name));
        Assert.Equal([false, true], model.EnvironmentValues.Select(row => row.IsHidden));
        Assert.All(model.EnvironmentValues, row => Assert.False(row.IsRevealed));
        Assert.Equal([true, false], model.Mounts.Select(row => row.ReadOnly));
        Assert.True(model.IsMorePortsExpanded && model.IsEnvironmentExpanded && model.IsMountsExpanded && model.IsAdvancedExpanded);
        Assert.True(model.IsRunEnabled);

        var back = model.GetValues();
        Assert.Equal(values.Name, back.Name);
        Assert.Equal(values.Arguments.ToArray(), back.Arguments.ToArray());
        Assert.Equal(values.Ports.ToArray(), back.Ports.ToArray());
        Assert.Equal(values.WorkingDirectory, back.WorkingDirectory);
        Assert.Equal(values.Restart, back.Restart);
        Assert.Equal(["MODE", "DB_PASSWORD"], back.Environment.Select(variable => variable.Name));
        Assert.Equal(["dev", marker], back.Environment.Select(variable => variable.Value!.Reveal()));
        Assert.Equal(values.Mounts.ToArray(), back.Mounts.ToArray());
    }

    [Fact]
    public void ApplyReplacesWhatWasInTheFormAndAFormWithoutAPortGivesNoPorts()
    {
        var model = Create(Services());
        model.Apply(Full());

        model.Apply(new RunFormValues { Name = "plain" });

        Assert.Equal("plain", model.Name);
        Assert.False(model.PublishPort);
        Assert.Empty(model.MorePorts);
        Assert.Empty(model.EnvironmentValues);
        Assert.Empty(model.Mounts);
        Assert.Equal("", model.WorkingDirectory);
        Assert.Equal(OrdinaryRestartPolicy.No, model.Restart);
        Assert.Empty(model.GetValues().Ports);
        Assert.True(model.IsRunEnabled);
    }

    [Fact]
    public void ApplyShowsAProblemWithWhatItFilledInAtOnceAndNamesAMissingValueInTheHint()
    {
        var model = Create(Services(new FakePorts([8080])));

        model.Apply(new RunFormValues
        {
            Name = "web",
            Ports = [new("8080", "80")],
            Environment = [new("POSTGRES_PASSWORD", null, Hidden: true, Required: true)]
        });

        Assert.Equal(T("ContainerRunErrorPortHostPortInUse"), model.Messages.HostPort);
        Assert.Equal("", model.EnvironmentValues[0].ValueMessage);
        Assert.False(model.IsRunEnabled);

        // The hint names one problem at a time. Once the port is fine, it names the value that PodWin never makes up.
        model.HostPort = 8081;

        Assert.Contains(T("ContainerRunErrorEnvironmentValueRequired", "POSTGRES_PASSWORD"), model.ReviewHint, StringComparison.Ordinal);
        Assert.False(model.IsRunEnabled);
    }

    [Fact]
    public void APortThatIsNotANumberIsShownAsEmptyWithItsMessageAndNeverMadeUp()
    {
        var model = Create(Services());

        model.Apply(new RunFormValues { Name = "web", Ports = [new("abc", "80")] });

        Assert.Null(model.HostPort);
        Assert.Equal(80, model.ContainerPort);
        Assert.Equal(T("ContainerRunErrorPortHostPortOutOfRange"), model.Messages.HostPort);
        Assert.False(model.IsRunEnabled);
    }

    [Fact]
    public void ApplyRefusesWhatTheFormCannotShowAndLeavesTheFormAsItWas()
    {
        var model = Create(Services());
        model.Name = "keep";
        model.AddEnvironment()!.Name = "KEEP";

        var lineBreak = model.Apply(new RunFormValues { Name = "x", Arguments = ["a\nb"] });

        Assert.False(lineBreak.Applied);
        Assert.Equal(T("ContainerRunApplyArgumentLineBreak"), lineBreak.Problem);
        Assert.Equal("keep", model.Name);
        Assert.Equal("KEEP", model.EnvironmentValues[0].Name);

        Assert.False(model.Apply(new RunFormValues { Ports = [.. Enumerable.Range(1, 11).Select(n => new RunFormPort(n.ToString(CultureInfo.InvariantCulture), "80"))] }).Applied);
        Assert.False(model.Apply(new RunFormValues { Environment = [.. Enumerable.Range(0, 51).Select(n => new RunFormEnvironmentValue("V" + n))] }).Applied);
        Assert.False(model.Apply(new RunFormValues { Mounts = [.. Enumerable.Range(0, 11).Select(n => new RunFormMount(OrdinaryRunMountKind.Volume, "v" + n, "/m" + n, false))] }).Applied);
        Assert.Equal(T("ContainerRunApplyTooMany"), model.Apply(new RunFormValues { Ports = [.. Enumerable.Repeat(new RunFormPort("1", "1"), 11)] }).Problem);
        Assert.Equal("keep", model.Name);
    }

    [Fact]
    public void AnArgumentThatIsEmptyIsShownAsABlankLineWithItsMessageAndNotDropped()
    {
        var model = Create(Services());

        model.Apply(new RunFormValues { Name = "web", Arguments = ["sh", "", "-c"] });

        Assert.Equal("sh\n\n-c", model.ArgumentsText);
        Assert.False(model.IsRunEnabled);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, LocalizationTests.English.GetString("ContainerRunErrorCommandArgumentEmpty"), 2),
            model.Messages.Arguments);
    }

    // ---- presets -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task AnExistingPresetWithATrailingMountSlashLoadsAndReviewsItsNormalizedTarget()
    {
        var folder = Directory.CreateTempSubdirectory("podwin-presets-mount-");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, JsonRunPresetStore.FileName),
                """{"SchemaVersion":1,"Presets":[{"Name":"web","Values":{"Name":"web","WorkingDirectory":"","Mounts":[{"Kind":"Volume","Source":"cache","ContainerPath":"/data/","ReadOnly":false}]}}]}""");
            using var catalog = new RunPresetCatalog(new JsonRunPresetStore(folder.FullName, new FakeHiddenValueProtector()));
            var model = Create(new RunFormServices { Presets = catalog, CurrentVolumeNames = () => ["cache"] });
            await model.LoadPresetsAsync();

            model.SelectedPreset = "web";
            var result = model.ApplySelectedPreset();
            Assert.True(result.Applied, result.Problem);
            Assert.Equal("/data", Assert.Single(model.Mounts).ContainerPath);
            Assert.Equal("/data", Assert.Single(model.Plan!.Mounts).ContainerPath);
            Assert.Equal("Volume “cache” → /data (read-write)",
                model.ReviewContent!.Fields.Single(field => field.Label == "Folders and volumes").Value);
            Assert.Equal("/data", Assert.Single(model.GetValues().Mounts).ContainerPath);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task APresetIsSavedWithoutItsHiddenValuesUnlessThePersonAsksAndTheChoiceStartsUncheckedEachTime()
    {
        var store = new MemoryPresetStore();
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog, Folders = new FakeFolders(_ => RunFolderProblem.None), CurrentVolumeNames = () => ["pgdata", "cache"] });
        model.Apply(Full());
        await model.LoadPresetsAsync();

        Assert.False(model.IncludeHiddenValues);
        model.PresetName = "web";
        await model.SavePresetAsync();

        Assert.False(Assert.Single(store.Saved).IncludesHiddenValues);
        Assert.Equal(T("ContainerRunPresetSaved", "web"), model.PresetMessage);
        Assert.Equal(["web"], model.PresetNames);
        Assert.Equal("web", model.SelectedPreset);

        model.PresetName = "web with secrets";
        model.IncludeHiddenValues = true;
        await model.SavePresetAsync();

        Assert.Equal([false, true], store.Saved.Select(preset => preset.IncludesHiddenValues));
        Assert.False(model.IncludeHiddenValues);
    }

    [Fact]
    public async Task ApplyingAPresetThatWasSavedWithoutItsHiddenValueInTheSameFormAsksForTheValueAgain()
    {
        // A review found it: the list in memory kept the hidden value that the file left out, so after Save and then Apply in
        // the same form the old value was back, was not marked as needed, and Review stayed on.
        var store = new MemoryPresetStore();
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog, Folders = new FakeFolders(_ => RunFolderProblem.None), CurrentVolumeNames = () => ["pgdata", "cache"] });
        await model.LoadPresetsAsync();
        model.Apply(Full());
        model.PresetName = "db";
        Assert.False(model.IncludeHiddenValues);
        await model.SavePresetAsync();
        model.EnvironmentValues[1].Value = "typed-after-saving";
        model.SelectedPreset = "db";

        var result = model.ApplySelectedPreset();

        Assert.True(result.Applied);
        var password = model.EnvironmentValues[1];
        Assert.Equal("DB_PASSWORD", password.Name);
        Assert.Equal("", password.Value);
        Assert.True(password.Required);
        Assert.Equal("", model.GetValues().Environment[1].Value!.Reveal());
        Assert.Null(model.Plan);
        Assert.False(model.IsRunEnabled);
        Assert.Contains(T("ContainerRunErrorEnvironmentValueRequired", "DB_PASSWORD"), model.ReviewHint, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, model.ReviewHint, StringComparison.Ordinal);

        password.Value = "entered-again";

        Assert.NotNull(model.Plan);
        Assert.True(model.IsRunEnabled);
    }

    [Fact]
    public async Task ApplyingAPresetThatWasSavedWithItsHiddenValueBringsThatValueBackBecauseThePersonAskedForIt()
    {
        var store = new MemoryPresetStore();
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog, Folders = new FakeFolders(_ => RunFolderProblem.None), CurrentVolumeNames = () => ["pgdata", "cache"] });
        await model.LoadPresetsAsync();
        model.Apply(Full());
        model.PresetName = "db";
        model.IncludeHiddenValues = true;
        await model.SavePresetAsync();
        model.EnvironmentValues[1].Value = "typed-after-saving";
        model.SelectedPreset = "db";

        model.ApplySelectedPreset();

        Assert.Equal(marker, model.EnvironmentValues[1].Value);
        Assert.False(model.EnvironmentValues[1].Required);
        Assert.NotNull(model.Plan);
    }

    [Fact]
    public async Task ReplacingAPresetInTheSameFormKeepsTheHiddenValueOutAsWell()
    {
        var store = new MemoryPresetStore();
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog, Folders = new FakeFolders(_ => RunFolderProblem.None), CurrentVolumeNames = () => ["pgdata", "cache"] });
        await model.LoadPresetsAsync();
        model.Apply(Full());
        model.PresetName = "db";
        await model.SavePresetAsync();

        await model.SavePresetAsync();
        await model.ConfirmPresetPromptAsync();

        Assert.Null(catalog.Find("db")!.Values.Environment[1].Value);
        Assert.Null(Assert.Single(store.Saved).Values.Environment[1].Value);
    }

    [Fact]
    public async Task ReplacingAndDeletingAPresetAskFirstAndCancelChangesNothing()
    {
        var store = new MemoryPresetStore();
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog });
        await model.LoadPresetsAsync();
        model.Name = "one";
        model.PresetName = "web";
        await model.SavePresetAsync();
        model.Name = "two";

        await model.SavePresetAsync();

        Assert.True(model.HasPresetPrompt);
        Assert.Equal(T("ContainerRunPresetPromptReplace", "web"), model.PresetPromptText);
        Assert.Equal(T("ContainerRunPresetPromptReplaceButton"), model.PresetPromptConfirmText);
        Assert.Equal("one", store.Saved[0].Values.Name);
        model.CancelPresetPrompt();
        Assert.False(model.HasPresetPrompt);
        Assert.Equal("one", store.Saved[0].Values.Name);

        await model.SavePresetAsync();
        await model.ConfirmPresetPromptAsync();

        Assert.False(model.HasPresetPrompt);
        Assert.Equal("two", Assert.Single(store.Saved).Values.Name);
        Assert.Equal(T("ContainerRunPresetReplaced", "web"), model.PresetMessage);

        model.SelectedPreset = "web";
        model.AskToDeletePreset();
        Assert.Equal(T("ContainerRunPresetPromptDelete", "web"), model.PresetPromptText);
        model.CancelPresetPrompt();
        Assert.Single(store.Saved);
        model.AskToDeletePreset();
        await model.ConfirmPresetPromptAsync();

        Assert.Empty(store.Saved);
        Assert.Empty(model.PresetNames);
        Assert.Null(model.SelectedPreset);
        Assert.Equal(T("ContainerRunPresetDeleted", "web"), model.PresetMessage);
    }

    [Fact]
    public async Task APresetIsRenamedUnderTheNameRulesAndNeverOverAnotherOne()
    {
        var store = new MemoryPresetStore();
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog });
        await model.LoadPresetsAsync();
        foreach (var name in new[] { "web", "db" })
        {
            model.PresetName = name;
            await model.SavePresetAsync();
        }

        model.SelectedPreset = "web";
        model.PresetName = "DB";
        await model.RenamePresetAsync();
        Assert.Equal(T("ContainerRunPresetNameTaken"), model.PresetMessage);
        Assert.Equal(["web", "db"], store.Saved.Select(preset => preset.Name));

        model.PresetName = new string('x', 65);
        await model.RenamePresetAsync();
        Assert.Equal(T("ContainerRunPresetNameInvalid"), model.PresetMessage);

        model.PresetName = "site";
        await model.RenamePresetAsync();
        Assert.Equal(T("ContainerRunPresetRenamed", "site"), model.PresetMessage);
        Assert.Equal(["site", "db"], store.Saved.Select(preset => preset.Name));
        Assert.Equal("site", model.SelectedPreset);

        model.PresetName = "  ";
        await model.SavePresetAsync();
        Assert.Equal(T("ContainerRunPresetNameInvalid"), model.PresetMessage);
    }

    [Fact]
    public async Task ApplyingAPresetNamesEachSavedValueThatWindowsCanNotDecryptAndAsksForItAgain()
    {
        var store = new MemoryPresetStore
        {
            Loaded = new([new RunPreset("db", new RunFormValues
            {
                Name = "db",
                Environment = [new("MODE", new RunSecretText("dev")), new("DB_PASSWORD", null, Hidden: true), new("API_KEY", null, Hidden: true)]
            }, IncludesHiddenValues: true)
            {
                UnreadableHiddenValues = System.Collections.Immutable.ImmutableSortedDictionary<int, string>.Empty.Add(1, "AAAA").Add(2, "BBBB")
            }])
        };
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog });
        await model.LoadPresetsAsync();
        model.SelectedPreset = "db";

        Assert.True(model.ApplySelectedPreset().Applied);

        Assert.Equal(
            T("ContainerRunPresetApplied", "db") + " " + T("ContainerRunPresetUndecryptable", "DB_PASSWORD, API_KEY"),
            model.PresetMessage);
        Assert.Equal("dev", model.EnvironmentValues[0].Value);
        Assert.True(model.EnvironmentValues[1].Required);
        Assert.True(model.EnvironmentValues[2].Required);
        Assert.Contains(T("ContainerRunErrorEnvironmentValueRequired", "DB_PASSWORD"), model.ReviewHint, StringComparison.Ordinal);
    }

    // Saving the form again before the value is entered must not turn "missing" into a saved empty value.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AValueThatWasNotEnteredAgainIsStillAskedForAfterThePresetIsReplaced(bool stillHidden)
    {
        var folder = Directory.CreateTempSubdirectory("podwin-presets-");
        try
        {
            using (var first = new RunPresetCatalog(new JsonRunPresetStore(folder.FullName, new FakeHiddenValueProtector(user: 1))))
            {
                await first.LoadAsync(CancellationToken.None);
                Assert.Equal(RunPresetResult.Saved, await first.SaveAsync("db", new RunFormValues
                {
                    Name = "db",
                    Environment = [new("DB_PASSWORD", new RunSecretText("synthetic"), Hidden: true), new("EMPTY", new RunSecretText(""), Hidden: true)]
                }, includeHiddenValues: true, replace: false, CancellationToken.None));
            }

            for (var pass = 0; pass < 2; pass++)
            {
                using var catalog = new RunPresetCatalog(new JsonRunPresetStore(folder.FullName, new FakeHiddenValueProtector(user: 2)));
                var model = Create(new RunFormServices { Presets = catalog });
                await model.LoadPresetsAsync();
                model.SelectedPreset = "db";
                Assert.True(model.ApplySelectedPreset().Applied);
                Assert.True(model.EnvironmentValues[0].Required);
                Assert.Contains(T("ContainerRunErrorEnvironmentValueRequired", "DB_PASSWORD"), model.ReviewHint, StringComparison.Ordinal);

                model.EnvironmentValues[0].IsHidden = stillHidden;
                Assert.Equal(RunPresetResult.Replaced, await catalog.SaveAsync(
                    "db", model.GetValues(), includeHiddenValues: true, replace: true, CancellationToken.None));
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ApplyingAPresetFillsInTheFormRunsNothingAndAsksAgainForAHiddenValueThatWasLeftOut()
    {
        var store = new MemoryPresetStore
        {
            Loaded = new([new RunPreset("db", new RunFormValues
            {
                Name = "db",
                Environment = [new("DB_PASSWORD", null, Hidden: true), new("MODE", new RunSecretText("dev"))]
            })])
        };
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog });
        await model.LoadPresetsAsync();
        model.SelectedPreset = "db";

        var result = model.ApplySelectedPreset();

        Assert.True(result.Applied);
        Assert.Equal(T("ContainerRunPresetApplied", "db"), model.PresetMessage);
        Assert.Equal("db", model.Name);
        Assert.True(model.EnvironmentValues[0].Required);
        Assert.Null(model.Plan);
        Assert.Contains(T("ContainerRunErrorEnvironmentValueRequired", "DB_PASSWORD"), model.ReviewHint, StringComparison.Ordinal);
        Assert.False(model.IsReviewConfirmed);

        model.EnvironmentValues[0].Value = "typed";

        Assert.NotNull(model.Plan);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task ADamagedOrNewerFileIsReportedAndOnlyAStartedNewListChangesIt()
    {
        var store = new MemoryPresetStore { Loaded = new([], RunPresetLoadNotice.UnsupportedSchema, CanSave: false) };
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog });

        await model.LoadPresetsAsync();

        Assert.Equal(T("ContainerRunPresetNoticeNewer"), model.PresetNotice);
        Assert.True(model.HasPresetNotice);
        Assert.False(model.CanSavePreset);
        Assert.True(model.CanStartNewPresetList);
        Assert.Equal(T("ContainerRunGroupHeaderAttention", T("ContainerRunGroupPresets")), model.PresetsHeader);
        model.PresetName = "web";
        await model.SavePresetAsync();
        Assert.Equal(T("ContainerRunPresetUnavailable"), model.PresetMessage);
        Assert.Empty(store.Saved);

        await model.StartNewPresetListAsync();

        Assert.Equal(T("ContainerRunPresetStartedNew"), model.PresetMessage);
        Assert.False(model.HasPresetNotice);
        Assert.True(model.CanSavePreset);
        Assert.Equal(T("ContainerRunGroupPresets"), model.PresetsHeader);
    }

    [Fact]
    public async Task AFileThatCannotBeReadRightNowIsReportedWithoutOfferingToReplaceIt()
    {
        var store = new MemoryPresetStore { Loaded = new([], RunPresetLoadNotice.Unreadable, CanSave: false) };
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog });

        await model.LoadPresetsAsync();

        Assert.Equal(T("ContainerRunPresetNoticeUnreadable"), model.PresetNotice);
        Assert.False(model.CanStartNewPresetList);
    }

    [Fact]
    public async Task ChoosingAPresetPutsItsNameInTheNameBoxAndAFormWithoutPresetsHasNoGroup()
    {
        var store = new MemoryPresetStore { Loaded = new([new RunPreset("db", new RunFormValues())]) };
        using var catalog = new RunPresetCatalog(store);
        var model = Create(new RunFormServices { Presets = catalog });
        await model.LoadPresetsAsync();

        model.SelectedPreset = "db";

        Assert.Equal("db", model.PresetName);
        Assert.True(model.CanApplyPreset && model.CanRenamePreset && model.CanDeletePreset);
        Assert.Equal(T("ContainerRunGroupHeaderCount", T("ContainerRunGroupPresets"), 1), model.PresetsHeader);
        Assert.True(model.ArePresetsAvailable);
        Assert.False(Create().ArePresetsAvailable);
        Assert.False(Create().ApplySelectedPreset().Applied);
    }

    // ---- the review ----------------------------------------------------------------------------------------------------

    [Fact]
    public void TheReviewOfAPlainRunHasOnlyTheFieldsItAlwaysHad()
    {
        var model = Create();
        model.Name = "demo";

        var review = model.ReviewContent!;

        Assert.Equal(
            ["Session", "Image", "Image ID", "Name", "Arguments", "Network", "Published port"],
            review.Fields.Select(field => field.Label));
        Assert.Equal(T("ContainerRunConsentExplanation"), review.Explanation);
    }

    [Fact]
    public void TheReviewOfAFullRunShowsEverythingThatTheRunWillDo()
    {
        var model = Create(Services());
        model.Apply(Full());

        var review = model.ReviewContent!;
        string Value(string label) => review.Fields.Single(field => field.Label == label).Value;

        Assert.Equal(
            ["Session", "Image", "Image ID", "Name", "Arguments", "Network", "Published ports", "Working directory",
                "Environment values", "Folders and volumes", "Restart policy"],
            review.Fields.Select(field => field.Label));
        Assert.Equal(
            ["127.0.0.1:8080 → 80/tcp", "127.0.0.1:9090 → 90/tcp", "127.0.0.1:9091 → 91/tcp"],
            Value("Published ports").Split(Environment.NewLine));
        Assert.Equal("/srv", Value("Working directory"));
        Assert.Equal(["MODE=dev", "DB_PASSWORD: hidden"], Value("Environment values").Split(Environment.NewLine));
        Assert.Equal(
            [@"C:\Data → /data (read-only)", "Volume “pgdata” → /var/lib/data (read-write)"],
            Value("Folders and volumes").Split(Environment.NewLine));
        Assert.Equal("Always", Value("Restart policy"));
        foreach (var key in new[] { "ContainerRunReviewWarnFolderRead", "ContainerRunReviewRestartNote", "ContainerRunReviewCliRoute" })
            Assert.Contains(T(key), review.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(T("ContainerRunReviewWarnFolderWrite"), review.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, string.Join('\n', review.Fields.Select(field => field.Value)) + review.Explanation + review.Title,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheCommandLineRouteIsNamedInTheReviewOnlyWhenARestartPolicyChoosesIt()
    {
        var model = Create(Services());
        model.Apply(Full() with { Restart = OrdinaryRestartPolicy.No });

        Assert.DoesNotContain(T("ContainerRunReviewCliRoute"), model.ReviewContent!.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(T("ContainerRunReviewRestartNote"), model.ReviewContent.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(model.ReviewContent.Fields, field => field.Label == "Restart policy");
    }

    // ---- secrets ---------------------------------------------------------------------------------------------------------

    // Every text that the form can produce. The value that a person typed lives only in the box that it was typed in.
    private static IEnumerable<(string Surface, string Text)> Surfaces(ContainerRunViewModel model)
    {
        foreach (var property in typeof(ContainerRunViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length != 0)
                continue;
            if (property.PropertyType == typeof(string))
                yield return ("view model " + property.Name, (string?)property.GetValue(model) ?? "");
        }

        yield return ("view model", model.ToString() ?? "");
        yield return ("hint", model.ReviewHint);
        yield return ("heard", string.Join('\n', model.CurrentMessages));
        yield return ("messages", model.Messages.ToString() + string.Join('\n', model.Messages.ToLines()));
        foreach (var message in model.Messages.Rows)
            yield return ("row message", message.ToString() + message.Text + message.Line);
        foreach (var error in model.Errors)
            yield return ("error", error + error.Message + error.Field + error.Subject);
        yield return ("validation", model.Validation.ToString());
        yield return ("preview", model.Validation.Preview + string.Join('\n', model.Validation.Preview.CliArguments ?? []));
        yield return ("values", model.GetValues().ToString() + JsonSerializer.Serialize(model.GetValues()));
        if (model.Plan is { } plan)
        {
            yield return ("plan", plan + JsonSerializer.Serialize(plan));
            foreach (var variable in plan.Environment)
                yield return ("plan value", variable.ToString());
        }

        if (model.ReviewContent is { } review)
            yield return ("review", review.ToString() + review.Title + review.Explanation +
                string.Join('\n', review.Fields.Select(field => field.Label + field.Value)));

        foreach (var row in model.EnvironmentValues)
        {
            yield return ("environment row", row.ToString() ?? "");
            foreach (var property in typeof(RunEnvironmentRow).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (property.PropertyType == typeof(string) && property.Name != nameof(RunEnvironmentRow.Value))
                    yield return ("environment row " + property.Name, (string?)property.GetValue(row) ?? "");
        }
    }

    private static void AssertNowhere(ContainerRunViewModel model)
    {
        foreach (var (surface, text) in Surfaces(model))
            Assert.False(text.Contains(marker, StringComparison.Ordinal), $"The hidden value showed up in {surface}.");
    }

    [Fact]
    public void AHiddenValueIsNowhereButTheBoxItWasTypedInNotEvenWhenTheFormRefusesIt()
    {
        var model = Create(Services());
        model.Name = "demo";
        var row = model.AddEnvironment()!;
        row.Name = "DB_PASSWORD";
        row.Value = marker;
        Assert.NotNull(model.Plan);
        AssertNowhere(model);

        // The failure paths: a bad name, a value that can't be sent, a name used twice, a line break on the command line route.
        row.Name = "1 BAD";
        Assert.Null(model.Plan);
        AssertNowhere(model);

        row.Name = "DB_PASSWORD";
        row.Value = marker + "\0";
        Assert.Contains(T("ContainerRunErrorEnvironmentValueInvalid"), model.ReviewHint, StringComparison.Ordinal);
        AssertNowhere(model);

        row.Value = marker;
        var second = model.AddEnvironment()!;
        second.Name = "DB_PASSWORD";
        second.Value = marker;
        Assert.Null(model.Plan);
        AssertNowhere(model);

        model.RemoveEnvironment(second);
        row.Value = marker + "\nsecond line";
        model.RestartIndex = (int)OrdinaryRestartPolicy.Always;
        Assert.Contains(T("ContainerRunErrorEnvironmentValueLineBreak"), model.ReviewHint, StringComparison.Ordinal);
        AssertNowhere(model);

        row.Value = marker;
        var plan = model.Plan;
        Assert.NotNull(plan);
        Assert.Equal(OrdinaryRunRoute.Cli, plan.Route);
        AssertNowhere(model);
    }

    [Fact]
    public void AValueThatIsNotHiddenIsShownInTheReviewAsThePersonLeftItAndARevealedOneIsStillHiddenInIt()
    {
        var model = Create(Services());
        model.Name = "demo";
        var row = model.AddEnvironment()!;
        row.Name = "API_TOKEN";
        row.Value = marker;
        row.IsRevealed = true;

        var value = model.ReviewContent!.Fields.Single(field => field.Label == "Environment values").Value;

        Assert.Equal("API_TOKEN: hidden", value);
        row.IsHidden = false;
        Assert.Equal("API_TOKEN=" + marker, model.ReviewContent!.Fields.Single(field => field.Label == "Environment values").Value);
    }

    // ---- messages and paths -----------------------------------------------------------------------------------------------

    [Fact]
    public void TheMessagesOfAFormListEveryFieldInTheOrderOfTheForm()
    {
        var messages = new RunFormMessages("general", "name", "arguments", "host", "container", "directory", "restart")
        {
            Rows = [new("Environment", 0, "Name", "row text", "row line")]
        };

        Assert.Equal(["general", "name", "arguments", "host", "container", "row line", "directory", "restart"], messages.ToLines());
        Assert.Equal("general", messages.First);
        Assert.Equal("row text", messages.RowText("Environment", 0, "Name"));
        Assert.Equal("", messages.RowText("Environment", 1, "Name"));
        Assert.Equal(messages, messages with { Rows = [new("Environment", 0, "Name", "row text", "row line")] });
        Assert.NotEqual(messages, messages with { Rows = [] });
    }

    [Theory]
    [InlineData("Ports[0].HostPort", "MainPort.HostPort")]
    [InlineData("Ports[0]", "MainPort")]
    [InlineData("Ports[1].HostPort", "MorePorts[0].HostPort")]
    [InlineData("Ports[3].ContainerPort", "MorePorts[2].ContainerPort")]
    [InlineData("Environment[1].Name", "Environment[1].Name")]
    [InlineData("Ports", "Ports")]
    [InlineData("Name", "Name")]
    public void APortErrorOfThePolicyMovesToTheFirstPortOrToTheRowOfItsPort(string field, string expected) =>
        Assert.Equal(expected, RunFieldPath.PortToForm(new RunConfigurationError(field, "m")).Field);

    [Theory]
    [InlineData("MorePorts[2].ContainerPort", "MorePorts", 2, "ContainerPort")]
    [InlineData("MorePorts[0].HostPort", "MorePorts", 0, "HostPort")]
    [InlineData("MorePorts[0].Protocol", "MorePorts", 0, "HostPort")]
    [InlineData("Environment[1].Name", "Environment", 1, "Name")]
    [InlineData("Environment[1].Value", "Environment", 1, "Value")]
    [InlineData("Environment[1].License", "Environment", 1, "License")]
    [InlineData("Environment[4]", "Environment", 4, "Name")]
    [InlineData("Mounts[0].Source", "Mounts", 0, "Source")]
    [InlineData("Mounts[3].Target", "Mounts", 3, "Target")]
    [InlineData("Mounts[3].Kind", "Mounts", 3, "Source")]
    public void TheFieldOfARowErrorNamesItsGroupItsRowAndItsPart(string field, string group, int index, string part) =>
        Assert.Equal((group, index, part), RunFieldPath.RowOf(field));

    [Theory]
    [InlineData("MainPort.HostPort")]
    [InlineData("Environment")]
    [InlineData("Environment[x].Name")]
    [InlineData("Environment[1000].Name")]
    [InlineData("Mounts[1].Source.Extra")]
    [InlineData("Ports[0].HostPort")]
    [InlineData("")]
    public void AFieldThatIsNotARowBelongsToNoRow(string field) => Assert.Null(RunFieldPath.RowOf(field));

    [Fact]
    public void ErrorsOfRowsAreShownInTheOrderOfTheFormOnceEachAndNameTheirRow()
    {
        var messages = RunFieldErrorText.ByField(LocalizationTests.English,
        [
            new("Mounts[0].Target", "m", RunConfigurationErrorCode.MountTargetInvalid) { Index = 0 },
            new("Environment[1].Value", "m", RunConfigurationErrorCode.EnvironmentValueRequired) { Index = 1, Subject = "TOKEN" },
            new("Environment[0].Name", "m", RunConfigurationErrorCode.EnvironmentNameRequired) { Index = 0 },
            new("Environment[0].Name", "m", RunConfigurationErrorCode.EnvironmentNameRequired) { Index = 0 },
            new("MorePorts[0].HostPort", "m", RunConfigurationErrorCode.PortHostPortInUse),
            new("WorkingDirectory", "m", RunConfigurationErrorCode.WorkingDirectoryInvalid)
        ]);

        Assert.Equal(
            [("MorePorts", 0, "HostPort"), ("Environment", 0, "Name"), ("Environment", 1, "Value"), ("Mounts", 0, "Target")],
            messages.Rows.Select(row => (row.Group, row.Index, row.Part)));
        Assert.Equal(T("ContainerRunRowMessage", T("ContainerRunRowLabelEnvironment", 2), T("ContainerRunErrorEnvironmentValueRequired", "TOKEN")),
            messages.Rows[2].Line);
        Assert.Equal(T("ContainerRunErrorWorkingDirectoryInvalid"), messages.WorkingDirectory);
        Assert.Equal("", messages.General);
    }

    [Fact]
    public void RowIdsAreStableAcrossCultures()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
            Assert.Equal("ContainerRunEnvValue12", RunRowIds.Of("EnvValue", 12));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
