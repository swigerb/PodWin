using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Core.Tests.Catalog;
using PodWin.Presentation;
using static PodWin.Core.Tests.RunFormFixtures;

namespace PodWin.Core.Tests;

public sealed class ContainerRunStarterFormTests
{
    private const string marker = "S3cr3t-Marker-9f2c";

    private static StarterImageItem Item(string id) =>
        ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Single(item => item.Id == id);

    private static RunFormServices Services(params int[] inUse) => new()
    {
        Ports = new FakePorts(inUse),
        Folders = new FakeFolders(path => path.StartsWith(@"C:\Bad", StringComparison.Ordinal) ? RunFolderProblem.Missing : RunFolderProblem.None),
        CurrentVolumeNames = () => []
    };

    private static ContainerRunViewModel Filled(string id, RunFormServices? services = null, params string[] taken)
    {
        var model = Create(services ?? Services());
        var result = model.ApplyStarter(Item(id), taken);
        Assert.True(result.Applied, result.Problem);
        return model;
    }

    [Fact]
    public void AStarterWithNothingRequiredFillsAFormThatCanBeReviewedAtOnce()
    {
        var model = Filled("nginx-alpine");

        Assert.Equal("nginx-web", model.Name);
        Assert.True(model.PublishPort);
        Assert.Equal((8080, 80), (model.HostPort, model.ContainerPort));
        Assert.Equal("", model.ArgumentsText);
        Assert.True(model.IsRunEnabled);
        Assert.Equal("", model.ReviewHint);
        Assert.Equal([new OrdinaryRunPort("127.0.0.1", 8080, 80)], model.Plan!.Ports.ToArray());
        Assert.Equal("nginx-alpine", model.Starter!.Id);
        Assert.True(model.IsStarterLaunch);
    }

    [Fact]
    public void ThePlanOfAStarterRunsTheImageThatTheFormWasMadeFor()
    {
        var model = Filled("nginx-alpine");

        Assert.Equal(ImageId, model.Plan!.ImageId);
        Assert.Equal(model.FullImageId, model.Plan.ImageId);
        Assert.Equal(model.ImageReference, model.Plan.ImageReference);
    }

    [Fact]
    public void TheArgumentsOfTheStarterAreOnePerLine()
    {
        Assert.Equal("start-dev", Filled("keycloak").ArgumentsText);
    }

    [Fact]
    public void AnOptionalFolderIsAnEmptyRowThatIsMarkedAndDoesNotKeepReviewOff()
    {
        var model = Filled("nginx-alpine");

        var row = Assert.Single(model.Mounts);
        Assert.True(row.IsOptional);
        Assert.True(row.IsFolder);
        Assert.Equal("", row.Source);
        Assert.Equal("/usr/share/nginx/html", row.ContainerPath);
        Assert.True(row.ReadOnly);
        // The words of the starter are on a line of their own, and the sentence of the app does not hold them.
        Assert.Equal("Static site files", row.Purpose);
        Assert.Equal("This folder is optional. Leave it empty to share nothing.", row.OptionalNote);
        Assert.DoesNotContain(row.Purpose, row.OptionalNote, StringComparison.Ordinal);
        Assert.Equal("", row.SourceMessage);
        Assert.True(model.IsRunEnabled);
        Assert.Empty(model.Plan!.Mounts);
        Assert.True(model.IsMountsExpanded);
    }

    [Fact]
    public void AnOptionalFolderThatIsNotChosenIsNotInTheReview()
    {
        var content = Filled("nginx-alpine").ReviewContent!;

        Assert.DoesNotContain(content.Fields, field => field.Label == T("ContainerRunFieldMounts"));
    }

    [Fact]
    public void AnOptionalFolderThatThePersonChoosesIsCheckedAndSharedLikeAnyOther()
    {
        var model = Filled("nginx-alpine");

        model.Mounts[0].Source = @"C:\Site";

        var mount = Assert.Single(model.Plan!.Mounts);
        Assert.Equal((OrdinaryRunMountKind.WindowsFolder, @"C:\Site", "/usr/share/nginx/html", true), (mount.Kind, mount.Source, mount.ContainerPath, mount.ReadOnly));
        Assert.Contains(model.ReviewContent!.Fields, field => field.Label == T("ContainerRunFieldMounts"));

        model.Mounts[0].Source = @"C:\Bad";

        Assert.False(model.IsRunEnabled);
        Assert.Equal(T("ContainerRunErrorMountFolderMissing"), model.Mounts[0].SourceMessage);

        model.Mounts[0].Source = "";

        Assert.True(model.IsRunEnabled);
        Assert.Empty(model.Plan!.Mounts);
    }

    [Fact]
    public void AStarterMountWithOneTrailingSlashIsNormalizedBeforeItIsShownOrUsed()
    {
        var starter = Item("nginx-alpine");
        var preset = starter.RunPreset;
        var mount = Assert.Single(preset.Mounts);
        starter = starter with { RunPreset = preset with { Mounts = [mount with { ContainerPath = mount.ContainerPath + "/" }] } };
        var model = Create(Services());

        Assert.True(model.ApplyStarter(starter, []).Applied);
        Assert.Equal("/usr/share/nginx/html", Assert.Single(model.Mounts).ContainerPath);
        model.Mounts[0].Source = @"C:\Site";
        Assert.Equal("/usr/share/nginx/html", Assert.Single(model.Plan!.Mounts).ContainerPath);
        Assert.Equal(@"C:\Site → /usr/share/nginx/html (read-only)",
            model.ReviewContent!.Fields.Single(field => field.Label == "Folders and volumes").Value);
    }

    [Fact]
    public void AMessageOfARowThatFollowsAnUnusedOptionalRowLandsOnItsOwnRow()
    {
        var model = Filled("nginx-alpine");
        var added = model.AddFolder()!;
        added.Source = @"C:\Bad";
        added.ContainerPath = "/data";

        Assert.Equal(2, model.Mounts.Count);
        Assert.Equal("", model.Mounts[0].SourceMessage);
        Assert.Equal(T("ContainerRunErrorMountFolderMissing"), model.Mounts[1].SourceMessage);
        Assert.Equal(1, Assert.Single(model.Messages.Rows, row => row.Group == RunFormGroups.Mounts).Index);
    }

    [Fact]
    public void AMountThatCollidesWithTheOptionalFoldersPathIsStillFoundBecauseThePolicySeesOnlyTheUsedMounts()
    {
        var model = Filled("nginx-alpine");
        model.Mounts[0].Source = @"C:\Site";
        var added = model.AddFolder()!;
        added.Source = @"C:\Other";
        added.ContainerPath = "/usr/share/nginx/html";

        Assert.False(model.IsRunEnabled);
        Assert.Equal(T("ContainerRunErrorMountTargetDuplicate"), model.Mounts[1].TargetMessage);
    }

    [Fact]
    public void ThePresetValuesOfAFormLeaveOutAnOptionalFolderThatNothingFilledIn()
    {
        var model = Filled("nginx-alpine");

        Assert.Empty(model.GetValues().Mounts);

        model.Mounts[0].Source = @"C:\Site";

        var mount = Assert.Single(model.GetValues().Mounts);
        Assert.Equal(new RunFormMount(OrdinaryRunMountKind.WindowsFolder, @"C:\Site", "/usr/share/nginx/html", true, true, "Static site files"), mount);
    }

    [Fact]
    public void APortInUseIsReplacedAndTheNoteSaysWhichPortPodWinChose()
    {
        var model = Filled("nginx-alpine", Services(8080));

        Assert.Equal((8081, 80), (model.HostPort, model.ContainerPort));
        Assert.Equal("Port 8080 is in use. PodWin chose 8081.", model.HostPortNote);
        Assert.Equal(["Port 8080 is in use. PodWin chose 8081."], model.StarterNotes);
        Assert.Equal("", model.Messages.HostPort);
        Assert.True(model.IsRunEnabled);
        Assert.Equal(8081, model.Plan!.Port!.HostPort);
    }

    [Fact]
    public void TheNoteGoesAsSoonAsThePersonTypesAnotherPortAndComesBackWithTheChosenOne()
    {
        var model = Filled("nginx-alpine", Services(8080));
        var changes = new List<string>();
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName ?? "");

        model.HostPort = 9000;

        Assert.Equal("", model.HostPortNote);
        Assert.Empty(model.StarterNotes);
        Assert.Contains(nameof(ContainerRunViewModel.HostPortNote), changes);

        model.HostPort = 8081;

        Assert.Equal("Port 8080 is in use. PodWin chose 8081.", model.HostPortNote);
    }

    [Fact]
    public void APortThatWindowsReservesIsMovedAndTheNoteSaysThatWindowsDoesNotLetPodWinUseIt()
    {
        var model = Filled("nginx-alpine", new RunFormServices
        {
            Ports = new FakePorts([], port => port == 8080 ? HostPortState.Reserved : HostPortState.Free)
        });

        Assert.Equal(8081, model.HostPort);
        Assert.Equal("Windows doesn't let PodWin use port 8080. PodWin chose 8081.", model.HostPortNote);
    }

    [Fact]
    public void WhenTwentyPortsAreInUseTheSuggestionStaysAndTheFormSaysThatItIsTaken()
    {
        var model = Filled("nginx-alpine", Services([.. Enumerable.Range(8080, 21)]));

        Assert.Equal(8080, model.HostPort);
        Assert.Equal("", model.HostPortNote);
        Assert.Equal(T("ContainerRunErrorPortHostPortInUse"), model.Messages.HostPort);
        Assert.False(model.IsRunEnabled);
        Assert.Equal(T("ContainerRunErrorPortHostPortInUse"), model.ReviewHint);
    }

    [Fact]
    public void APortListThatCouldNotBeReadLeavesTheSuggestionAndTheFormSaysThatItCannotTell()
    {
        var model = Filled("nginx-alpine", new RunFormServices { Ports = new FakePorts(null) });

        Assert.Equal(8080, model.HostPort);
        Assert.Equal("", model.HostPortNote);
        Assert.Equal(T("ContainerRunPortsUnknown"), model.PortsNote);
    }

    [Fact]
    public void EachMovedPortOfAStarterWithSeveralPortsGetsItsOwnNote()
    {
        var model = Filled("rabbitmq-4", Services(15672, 5672));
        model.EnvironmentValues[1].Value = marker;

        Assert.Equal((15673, 15672), (model.HostPort, model.ContainerPort));
        var row = Assert.Single(model.MorePorts);
        Assert.Equal((5673, 5672), (row.HostPort, row.ContainerPort));
        Assert.Equal("Port 15672 is in use. PodWin chose 15673.", model.HostPortNote);
        Assert.Equal("Port 5672 is in use. PodWin chose 5673.", row.HostPortNote);
        Assert.Equal(["Port 15672 is in use. PodWin chose 15673.", "Port 5672 is in use. PodWin chose 5673."], model.StarterNotes);

        row.HostPort = 5700;

        Assert.Equal("", row.HostPortNote);
        Assert.Equal(["Port 15672 is in use. PodWin chose 15673."], model.StarterNotes);
    }

    [Fact]
    public void ANameThatIsTakenGetsANumber()
    {
        var model = Filled("nginx-alpine", null, "nginx-web", "nginx-web-2");

        Assert.Equal("nginx-web-3", model.Name);
        Assert.True(model.IsRunEnabled);
    }

    [Fact]
    public void ARequiredPasswordIsEmptyHiddenNamedBesideItsFieldAndInTheLineThatSaysWhyReviewIsOff()
    {
        var model = Filled("postgres-17");

        var password = model.EnvironmentValues.Single(row => row.Name == "POSTGRES_PASSWORD");
        Assert.Equal("", password.Value);
        Assert.True(password.IsHidden);
        Assert.True(password.Required);
        Assert.Equal("Required", password.ValuePlaceholder);
        Assert.Equal("Superuser password for the postgres role.", password.Description);
        Assert.False(model.IsRunEnabled);
        Assert.Contains(T("ContainerRunErrorEnvironmentValueRequired", "POSTGRES_PASSWORD"), model.ReviewHint, StringComparison.Ordinal);
        Assert.Equal(T("ContainerRunErrorEnvironmentValueRequired", "POSTGRES_PASSWORD"), password.ValueMessage);
        Assert.Contains(model.CurrentMessages, message => message.EndsWith(T("ContainerRunErrorEnvironmentValueRequired", "POSTGRES_PASSWORD"), StringComparison.Ordinal));

        password.Value = marker;

        Assert.True(model.IsRunEnabled);
        Assert.Equal("", model.ReviewHint);
        Assert.Equal("", password.ValueMessage);
    }

    [Fact]
    public void NothingMakesUpAPasswordForAnyStarter()
    {
        foreach (var item in ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Where(item => item.LaunchKind == StarterLaunchKind.Service))
        {
            var model = Filled(item.Id);

            foreach (var preset in item.RunPreset.Environment.Where(variable => variable.IsSecret))
            {
                var row = model.EnvironmentValues.Single(candidate => candidate.Name == preset.Name);
                Assert.Equal("", row.Value);
                Assert.True(row.IsHidden, item.Id);
            }
        }
    }

    [Fact]
    public void ALicenseIsNotAcceptedByTheStarterAndKeepsReviewOffUntilThePersonTicksItWithTheLicenseNamedBesideItsCheckbox()
    {
        var model = Filled("mssql-server-2022");

        var eula = model.EnvironmentValues.Single(row => row.Name == "ACCEPT_EULA");
        Assert.True(eula.HasLicense);
        Assert.False(eula.LicenseAccepted);
        Assert.Equal("", eula.Value);
        Assert.False(eula.Required);
        Assert.Equal("SQL Server 2022 (Linux)", eula.LicenseText);
        Assert.NotNull(eula.LicenseUri);
        Assert.Equal("https", eula.LicenseUri!.Scheme);
        Assert.Equal(T("ContainerRunErrorEnvironmentLicenseNotAccepted", "SQL Server 2022 (Linux)"), eula.LicenseMessage);
        Assert.Contains(T("ContainerRunErrorEnvironmentLicenseNotAccepted", "SQL Server 2022 (Linux)"), model.ReviewHint, StringComparison.Ordinal);
        Assert.False(model.IsRunEnabled);
        Assert.Null(model.Plan);
    }

    [Fact]
    public void TickingTheLicenseSetsItsValueAndNothingElseDoesAndWithdrawingTakesItBack()
    {
        var model = Filled("mssql-server-2022");
        var eula = model.EnvironmentValues.Single(row => row.Name == "ACCEPT_EULA");
        var password = model.EnvironmentValues.Single(row => row.Name == "MSSQL_SA_PASSWORD");
        password.Value = marker;
        Assert.False(model.IsRunEnabled);

        eula.LicenseAccepted = true;

        Assert.Equal("Y", eula.Value);
        Assert.True(model.IsRunEnabled);
        Assert.Equal("", eula.LicenseMessage);
        var accepted = model.Plan!.Environment.Single(variable => variable.Name == "ACCEPT_EULA");
        Assert.Equal("Y", accepted.Value.Reveal());
        Assert.Equal("SQL Server 2022 (Linux)", accepted.AcceptedLicense);

        eula.LicenseAccepted = false;

        Assert.Equal("", eula.Value);
        Assert.False(model.IsRunEnabled);
        Assert.Null(model.Plan);
    }

    [Fact]
    public void AValueThatALicenseSetsHasNoFieldToTypeInAndNoHiddenChoice()
    {
        var eula = Filled("mssql-server-2022").EnvironmentValues.Single(row => row.Name == "ACCEPT_EULA");

        Assert.True(eula.ValueIsDerived);
        Assert.False(eula.ShowsText);
        Assert.False(eula.ShowsPasswordBox);
        Assert.False(eula.ShowsHiddenChoice);
        Assert.Equal("ACCEPT_EULA is set to Y when you accept the license.", eula.DerivedValueNote);
        Assert.True(Filled("postgres-17").EnvironmentValues.All(row => row.ShowsHiddenChoice));
    }

    [Fact]
    public void AValueThatAPersonAddedByHandKeepsItsFieldsAndItsHiddenChoice()
    {
        var model = Filled("nginx-alpine");

        var row = model.AddEnvironment()!;

        Assert.False(row.ValueIsDerived);
        Assert.True(row.ShowsText);
        Assert.True(row.ShowsHiddenChoice);
        Assert.Equal("", row.DerivedValueNote);
        Assert.False(row.HasDescription);
    }

    [Fact]
    public void TheReviewSaysThatThePersonAcceptedTheLicenseAndNamesItsValueButNotThePassword()
    {
        var model = Filled("mssql-server-2022");
        model.EnvironmentValues.Single(row => row.Name == "MSSQL_SA_PASSWORD").Value = marker;
        model.EnvironmentValues.Single(row => row.Name == "ACCEPT_EULA").LicenseAccepted = true;

        var content = model.ReviewContent!;
        var environment = content.Fields.Single(field => field.Label == T("ContainerRunFieldEnvironment")).Value;

        Assert.Contains("ACCEPT_EULA=Y", environment, StringComparison.Ordinal);
        Assert.Contains(T("ContainerRunReviewEnvironmentLicense", "ACCEPT_EULA", "SQL Server 2022 (Linux)"), environment, StringComparison.Ordinal);
        Assert.Contains("MSSQL_SA_PASSWORD: hidden", environment, StringComparison.Ordinal);
        Assert.Contains("MSSQL_PID=Developer", environment, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, string.Join('\n', content.Fields.Select(field => field.Value).Append(content.Explanation).Append(content.Title)), StringComparison.Ordinal);
        Assert.DoesNotContain(marker, string.Join('\n', model.CurrentMessages), StringComparison.Ordinal);
    }

    [Fact]
    public void BothAMissingPasswordAndAnUnacceptedLicenseAreNamedBesideTheirFieldsAndInTheMessagesOfTheForm()
    {
        var model = Filled("mssql-server-2022");
        var license = T("ContainerRunErrorEnvironmentLicenseNotAccepted", "SQL Server 2022 (Linux)");
        var password = T("ContainerRunErrorEnvironmentValueRequired", "MSSQL_SA_PASSWORD");

        Assert.Equal(license, model.EnvironmentValues[0].LicenseMessage);
        Assert.Equal(password, model.EnvironmentValues[1].ValueMessage);
        Assert.Contains(model.CurrentMessages, message => message.EndsWith(license, StringComparison.Ordinal));
        Assert.Contains(model.CurrentMessages, message => message.EndsWith(password, StringComparison.Ordinal));
    }

    [Fact]
    public void TheFormOfStepTwoSaysSoInItsTitleAndItsAccessibleName()
    {
        var model = Filled("nginx-alpine");

        Assert.Equal("Step 2 of 2: Run image", model.StepTitle);
        Assert.Equal("Step 2 of 2: Run an image as a container", model.StepAutomationName);
    }

    [Fact]
    public void APlainRunFormHasNoStepAndItsReviewIsTheReviewOfToday()
    {
        var model = Create(Services());
        model.Name = "web";

        Assert.False(model.IsStarterLaunch);
        Assert.Null(model.StepTitle);
        Assert.Null(model.StepAutomationName);
        Assert.Equal("Run web?", model.ReviewContent!.Title);
        Assert.DoesNotContain(T("StarterLaunchReviewImage"), model.ReviewContent.Explanation, StringComparison.Ordinal);
        Assert.Equal("", model.HostPortNote);
        Assert.Empty(model.StarterNotes);
    }

    [Fact]
    public void TheReviewOfStepTwoSaysSoAndSaysThatTheImageIsTheOneThatStepOnePulled()
    {
        var content = Filled("nginx-alpine").ReviewContent!;

        Assert.Equal("Step 2 of 2: Run nginx-web?", content.Title);
        Assert.Contains("PodWin pulled this image in step 1. The container starts from exactly that image ID.", content.Explanation, StringComparison.Ordinal);
        Assert.Contains(T("ContainerRunConsentExplanation"), content.Explanation, StringComparison.Ordinal);
        Assert.Equal(T("ContainerRunConsentPrimary"), content.PrimaryButton);
        Assert.Equal(ConsentTone.Caution, content.Tone);
        Assert.Contains(content.Fields, field => field.Label == T("ContainerRunFieldImageId") && field.Value == ImageIdText.Shorten(ImageId));
    }

    [Fact]
    public void TheLinkFollowsTheWebPortOfTheStarterAndNeverADatabasePort()
    {
        var nginx = Filled("nginx-alpine", Services(8080));
        var rabbit = Filled("rabbitmq-4");
        rabbit.EnvironmentValues[1].Value = marker;
        var postgres = Filled("postgres-17");
        postgres.EnvironmentValues.Single(row => row.Name == "POSTGRES_PASSWORD").Value = marker;
        var plain = Create(Services());
        plain.Name = "web";
        plain.PublishPort = true;
        plain.HostPort = 5432;
        plain.ContainerPort = 5432;

        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8081, 80), nginx.LinkPort(nginx.Plan!));
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 15672, 15672), rabbit.LinkPort(rabbit.Plan!));
        Assert.Null(postgres.LinkPort(postgres.Plan!));
        // A plain Run follows its first port, as it always did.
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 5432, 5432), plain.LinkPort(plain.Plan!));
    }

    [Fact]
    public void TheLinkHasNoPortWhenThePersonTookTheWebPortAway()
    {
        var model = Filled("nginx-alpine");
        model.PublishPort = false;

        Assert.Empty(model.Plan!.Ports);
        Assert.Null(model.LinkPort(model.Plan));
    }

    [Fact]
    public void AStarterThatTheFormCannotTakeLeavesTheFormAsItWas()
    {
        var model = Create(Services());
        model.Name = "keep";
        var tooMany = Item("nginx-alpine") with
        {
            RunPreset = Item("nginx-alpine").RunPreset with
            {
                Args = [.. Enumerable.Repeat("a\nb", 1)]
            }
        };

        var result = model.ApplyStarter(tooMany, []);

        Assert.False(result.Applied);
        Assert.Equal("keep", model.Name);
        Assert.Null(model.Starter);
        Assert.False(model.IsStarterLaunch);
        Assert.Null(model.StepTitle);
    }

    [Fact]
    public void EveryServiceStarterFillsAFormThatCanBeReviewedOnceTheValuesThatItNeedsAreThere()
    {
        var services = ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Where(item => item.LaunchKind == StarterLaunchKind.Service).ToArray();
        Assert.Equal(16, services.Length);

        foreach (var item in services)
        {
            var model = Filled(item.Id);
            var needsInput = item.RunPreset.Environment.Any(variable =>
                variable.LicenseUrl is not null || variable is { Required: true, DefaultValue.Length: 0 });

            // Review is off exactly when a starter leaves a password or a license for the person, and the line says why.
            Assert.Equal(!needsInput, model.IsRunEnabled);
            Assert.Equal(needsInput, model.ReviewHint.Length > 0);

            foreach (var row in model.EnvironmentValues)
            {
                if (row.HasLicense)
                    row.LicenseAccepted = true;
                else if (row.Required && row.Value.Length == 0)
                    row.Value = marker;
            }

            Assert.True(model.IsRunEnabled, item.Id + ": " + model.ReviewHint);
            Assert.Equal("", model.ReviewHint);
            Assert.NotNull(model.Plan);
            Assert.Equal(item.RunPreset.Ports.Length, model.Plan!.Ports.Length);
            Assert.All(model.Plan.Ports, port => Assert.Equal("127.0.0.1", port.HostAddress));
            Assert.Empty(model.Plan.Mounts);
            Assert.Equal(item.RunPreset.Args.ToArray(), model.Plan.Command.ToArray());
            Assert.Equal(item.RunPreset.Environment.Length, model.Plan.Environment.Length);
            Assert.True(model.ReviewContent is not null, item.Id);
        }
    }

    [Fact]
    public void EveryServiceStarterOfTheCatalogHasItsWebPageOrNone()
    {
        var web = ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items
            .Where(item => item.LaunchKind == StarterLaunchKind.Service)
            .ToDictionary(item => item.Id, item => item.RunPreset.Ports.FirstOrDefault(port => port.BrowserScheme is not null)?.ContainerPort);

        Assert.Equal(
            ["aspire-dashboard", "caddy-alpine", "httpd-alpine", "keycloak", "nginx-alpine", "prometheus", "rabbitmq-4"],
            web.Where(pair => pair.Value is not null).Select(pair => pair.Key).Order(StringComparer.Ordinal));
    }
}
