using System.Collections.Immutable;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    private static readonly RuntimeSession runTarget = new(70, "PodWin");
    private static readonly OrdinaryRunPort loopbackPort = new("127.0.0.1", 8080, 80);
    private const string unlistedRunReference = "example.invalid/podwin/run-unlisted:fixture";

    private static (NativeSmokeRuntime Fake, IContainerRunOwner Owner) RunFixture(bool containerRun = true)
    {
        var fake = new NativeSmokeRuntime(
            ownedScenario: NativeSmokeOwnedScenario.Succeed, containerRun: containerRun,
            containerRunTimeProvider: new InstantRunTimeProvider());
        fake.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        return (fake, Assert.IsAssignableFrom<IContainerRunOwner>(owner));
    }

    private static Task<OrdinaryContainerRunResult> RunSyntheticAsync(
        IContainerRunOwner owner, string reference, OrdinaryRunPort? port = null) =>
        owner.RunContainerAsync(
            new OrdinaryContainerRunPlan(
                runTarget, reference,
                reference == unlistedRunReference ? "sha256:" + new string('9', 64) : NativeSmokeRuntime.RunImageId(reference),
                "smoke-run", ImmutableArray<string>.Empty, port),
            default);

    private static int RunTraceCount(NativeSmokeRuntime fake, string entry) =>
        fake.Trace.Split(',').Count(item => item == entry);

    [Theory]
    [InlineData(NativeSmokeRuntime.RunRunningReference, OrdinaryContainerRunOutcome.Running,
        OrdinaryContainerRunFailure.None, true, null, null)]
    [InlineData(NativeSmokeRuntime.RunLoopbackReference, OrdinaryContainerRunOutcome.Running,
        OrdinaryContainerRunFailure.None, true, null, null)]
    [InlineData(NativeSmokeRuntime.RunWildcardReference, OrdinaryContainerRunOutcome.Running,
        OrdinaryContainerRunFailure.None, true, null, null)]
    [InlineData(NativeSmokeRuntime.RunRefreshFailedReference, OrdinaryContainerRunOutcome.Running,
        OrdinaryContainerRunFailure.None, true, null, null)]
    [InlineData(NativeSmokeRuntime.RunQuickExitReference, OrdinaryContainerRunOutcome.ExitedQuickly,
        OrdinaryContainerRunFailure.None, true, null, null)]
    [InlineData(NativeSmokeRuntime.RunShellReference, OrdinaryContainerRunOutcome.ExitedQuickly,
        OrdinaryContainerRunFailure.None, true, null, null)]
    [InlineData(NativeSmokeRuntime.RunNameConflictReference, OrdinaryContainerRunOutcome.CreateFailed,
        OrdinaryContainerRunFailure.NameConflict, false, null, 0x800700B7L)]
    [InlineData(NativeSmokeRuntime.RunCreateFailureReference, OrdinaryContainerRunOutcome.CreateFailed,
        OrdinaryContainerRunFailure.Unclassified, false, null, 0x80004005L)]
    [InlineData(NativeSmokeRuntime.RunCreateLeftoverReference, OrdinaryContainerRunOutcome.CreateFailed,
        OrdinaryContainerRunFailure.Unclassified, false, null, 0x80004005L)]
    [InlineData(NativeSmokeRuntime.RunCreateUnreadReference, OrdinaryContainerRunOutcome.CreateFailed,
        OrdinaryContainerRunFailure.Unclassified, false, null, 0x80004005L)]
    [InlineData(NativeSmokeRuntime.RunPortConflictReference, OrdinaryContainerRunOutcome.CreatedStartFailed,
        OrdinaryContainerRunFailure.PortConflict, true, null, 0x80072740L)]
    [InlineData(NativeSmokeRuntime.RunStartFailureReference, OrdinaryContainerRunOutcome.CreatedStartFailed,
        OrdinaryContainerRunFailure.Unclassified, true, null, 0x80004005L)]
    [InlineData(NativeSmokeRuntime.RunSessionLostReference, OrdinaryContainerRunOutcome.Unknown,
        OrdinaryContainerRunFailure.SessionLost, true, null, 0x800706BAL)]
    [InlineData(NativeSmokeRuntime.RunListFailureReference, OrdinaryContainerRunOutcome.Refused,
        OrdinaryContainerRunFailure.Unclassified, false, null, 0x80131620L)]
    [InlineData(NativeSmokeRuntime.RunImageChangedReference, OrdinaryContainerRunOutcome.ImageChanged,
        OrdinaryContainerRunFailure.ImageChanged, false, null, null)]
    [InlineData(NativeSmokeRuntime.RunImageMissingReference, OrdinaryContainerRunOutcome.ImageChanged,
        OrdinaryContainerRunFailure.ImageMissing, false, null, null)]
    [InlineData(unlistedRunReference, OrdinaryContainerRunOutcome.Refused,
        OrdinaryContainerRunFailure.CapabilityUnavailable, false, null, null)]
    public async Task ContainerRunScenarioYieldsTheExactResultOfTheRealExecutor(
        string reference, OrdinaryContainerRunOutcome outcome, OrdinaryContainerRunFailure failure,
        bool hasId, int? exitCode, long? hresult)
    {
        var (_, owner) = RunFixture();

        var result = await RunSyntheticAsync(owner, reference);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(failure, result.Failure);
        Assert.Equal(hasId, result.ContainerId is not null);
        if (hasId)
            Assert.Matches("^[0-9a-f]{64}$", result.ContainerId!);
        Assert.Equal(exitCode, result.ExitCode);
        Assert.Equal(hresult is null ? (int?)null : unchecked((int)hresult.Value), result.NativeHResult);
        // WSLc said something about each failed create and start. A list that can't be read before the create has no such text here.
        Assert.Equal(
            hresult is null || outcome == OrdinaryContainerRunOutcome.Refused ? null : NativeSmokeRuntime.ShownRunWslcText(reference),
            result.WslcMessage);
    }

    // The journey proves with this that the arguments arrive exactly as they were typed.
    [Theory]
    [InlineData("sleep|300", OrdinaryContainerRunOutcome.Running)]
    [InlineData("sleep 300", OrdinaryContainerRunOutcome.ExitedQuickly)]
    [InlineData("sleep|300|", OrdinaryContainerRunOutcome.ExitedQuickly)]
    public async Task TheShellImageKeepsRunningOnlyWithExactlyTheSuggestedArguments(string typed, OrdinaryContainerRunOutcome expected)
    {
        var (_, owner) = RunFixture();

        var result = await owner.RunContainerAsync(new OrdinaryContainerRunPlan(
            runTarget, NativeSmokeRuntime.RunShellReference, NativeSmokeRuntime.RunImageId(NativeSmokeRuntime.RunShellReference),
            "smoke-run", [.. typed.Split('|')], port: null), default);

        Assert.Equal(expected, result.Outcome);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.RunListFailureReference)]
    [InlineData(NativeSmokeRuntime.RunImageChangedReference)]
    [InlineData(NativeSmokeRuntime.RunImageMissingReference)]
    [InlineData(unlistedRunReference)]
    public async Task ContainerRunRefusalsAndPreCreateFailuresHaveZeroNativeEffects(string reference)
    {
        var (fake, owner) = RunFixture();
        var before = fake.Trace;

        await RunSyntheticAsync(owner, reference);

        Assert.Equal(0, fake.ContainerRunCreates);
        Assert.DoesNotContain("owned:run-create", fake.Trace);
        Assert.DoesNotContain("owned:run-start", fake.Trace);
        Assert.DoesNotContain(
            (await new WslcClient(fake).ReadInventoryAsync(runTarget, default)).Containers,
            container => container.Name == "smoke-run");
        Assert.StartsWith(before, fake.Trace, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.RunRunningReference)]
    [InlineData(NativeSmokeRuntime.RunLoopbackReference)]
    [InlineData(NativeSmokeRuntime.RunWildcardReference)]
    [InlineData(NativeSmokeRuntime.RunRefreshFailedReference)]
    [InlineData(NativeSmokeRuntime.RunQuickExitReference)]
    [InlineData(NativeSmokeRuntime.RunNameConflictReference)]
    [InlineData(NativeSmokeRuntime.RunCreateFailureReference)]
    [InlineData(NativeSmokeRuntime.RunCreateLeftoverReference)]
    [InlineData(NativeSmokeRuntime.RunCreateUnreadReference)]
    [InlineData(NativeSmokeRuntime.RunPortConflictReference)]
    [InlineData(NativeSmokeRuntime.RunStartFailureReference)]
    [InlineData(NativeSmokeRuntime.RunSessionLostReference)]
    public async Task DispatchedContainerRunCreatesExactlyOnceAndNeverDeletesOrRetries(string reference)
    {
        var (fake, owner) = RunFixture();

        await RunSyntheticAsync(owner, reference, loopbackPort);

        Assert.Equal(1, fake.ContainerRunCreates);
        Assert.Equal(1, RunTraceCount(fake, "owned:run-create"));
        Assert.True(RunTraceCount(fake, "owned:run-start") <= 1);
        Assert.Equal(0, fake.ContainerMutations);
        Assert.Equal(0, fake.InventoryReads);
        Assert.Equal(0, fake.ImageMutations);
        Assert.DoesNotContain("delete", fake.Trace, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("remove", fake.Trace, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("container-rm", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerRunAddsOnlyANewSyntheticContainerAndNeverTouchesExistingRows()
    {
        var (fake, owner) = RunFixture();
        var client = new WslcClient(fake);
        var before = (await client.ReadInventoryAsync(runTarget, default)).Containers;
        Assert.NotEmpty(before);

        var result = await RunSyntheticAsync(owner, NativeSmokeRuntime.RunRunningReference);

        var after = (await client.ReadInventoryAsync(runTarget, default)).Containers;
        Assert.Equal(before, after.Where(container => container.Id != result.ContainerId));
        Assert.Equal(before.Count + 1, after.Count);
        var created = Assert.Single(after, container => container.Id == result.ContainerId);
        Assert.Equal("smoke-run", created.Name);
        Assert.NotEqual(NativeSmokeRuntime.ContainerActionsId, created.Id);
        Assert.Equal(0, fake.ContainerMutations);
    }

    [Fact]
    public async Task SyntheticRunImagesAppearInTheOwnedInventoryOnlyForTheRunScenario()
    {
        var (fake, _) = RunFixture();
        var images = (await new WslcClient(fake).ReadInventoryAsync(runTarget, default)).Images;
        foreach (var reference in new[]
        {
            NativeSmokeRuntime.RunRunningReference, NativeSmokeRuntime.RunLoopbackReference,
            NativeSmokeRuntime.RunWildcardReference, NativeSmokeRuntime.RunQuickExitReference,
            NativeSmokeRuntime.RunNameConflictReference, NativeSmokeRuntime.RunPortConflictReference,
            NativeSmokeRuntime.RunStartFailureReference, NativeSmokeRuntime.RunSessionLostReference,
            NativeSmokeRuntime.RunListFailureReference, NativeSmokeRuntime.RunImageChangedReference,
            NativeSmokeRuntime.RunImageMissingReference
        })
        {
            var separator = reference.LastIndexOf(':');
            var image = Assert.Single(images, item =>
                item.Repository == reference[..separator] && item.Tag == reference[(separator + 1)..]);
            Assert.Equal(NativeSmokeRuntime.RunImageId(reference), image.Id);
            Assert.StartsWith("example.invalid/podwin/", image.Repository, StringComparison.Ordinal);
        }
        Assert.Equal(images.Count, images.Select(item => item.Id).Distinct().Count());

        var (plain, _) = RunFixture(containerRun: false);
        Assert.Empty((await new WslcClient(plain).ReadInventoryAsync(runTarget, default)).Images);
    }

    [Fact]
    public async Task OnlyAnObservedExplicitLoopbackBindProducesALink()
    {
        var (fake, owner) = RunFixture();
        var client = new WslcClient(fake);

        var loopback = await RunSyntheticAsync(owner, NativeSmokeRuntime.RunLoopbackReference, loopbackPort);
        var link = PublishedPortLinkBuilder.BuildObservedExplicitLoopback(
            await client.InspectContainerAsync(runTarget, loopback.ContainerId!, default), loopbackPort);
        Assert.NotNull(link);
        Assert.True(link.CanOpen);
        Assert.Equal("http://127.0.0.1:8080/", link.Url!.AbsoluteUri);

        var wildcard = await RunSyntheticAsync(owner, NativeSmokeRuntime.RunWildcardReference, loopbackPort);
        var wildcardInspect = await client.InspectContainerAsync(runTarget, wildcard.ContainerId!, default);
        var binding = Assert.Single(wildcardInspect.Ports["80/tcp"]!);
        Assert.Equal("0.0.0.0", binding!.HostIp);
        Assert.Null(PublishedPortLinkBuilder.BuildObservedExplicitLoopback(wildcardInspect, loopbackPort));

        var plain = await RunSyntheticAsync(owner, NativeSmokeRuntime.RunRunningReference);
        var plainInspect = await client.InspectContainerAsync(runTarget, plain.ContainerId!, default);
        Assert.Empty(plainInspect.Ports);
        Assert.Null(PublishedPortLinkBuilder.BuildObservedExplicitLoopback(plainInspect, loopbackPort));
    }

    [Fact]
    public async Task CreatedButNotStartedContainerIsListedWithoutALinkAndNameConflictIsNotListed()
    {
        var (fake, owner) = RunFixture();
        var client = new WslcClient(fake);

        var portConflict = await RunSyntheticAsync(owner, NativeSmokeRuntime.RunPortConflictReference, loopbackPort);
        var nameConflict = await RunSyntheticAsync(owner, NativeSmokeRuntime.RunNameConflictReference);

        var containers = (await client.ReadInventoryAsync(runTarget, default)).Containers;
        var created = Assert.Single(containers, container => container.Id == portConflict.ContainerId);
        Assert.NotEqual("running", created.State);
        Assert.Null(nameConflict.ContainerId);
        Assert.DoesNotContain(containers, container => container.Image == NativeSmokeRuntime.RunNameConflictReference);
        Assert.Null(PublishedPortLinkBuilder.BuildObservedExplicitLoopback(
            await client.InspectContainerAsync(runTarget, portConflict.ContainerId!, default), loopbackPort));
    }

    [Fact]
    public async Task WithoutTheRunScenarioTheOwnerStillRefusesWithCapabilityUnavailable()
    {
        var (fake, owner) = RunFixture(containerRun: false);

        var result = await RunSyntheticAsync(owner, NativeSmokeRuntime.RunRunningReference);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.CapabilityUnavailable, result.Failure);
        Assert.Equal(0, fake.ContainerRunCreates);
    }

    [Fact]
    public async Task ContainerRunArgumentTurnsRunModeOnThroughFromArguments()
    {
        var run = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerRunArgument]);
        run.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        run.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath).Start();
        var images = (await new WslcClient(run).ReadInventoryAsync(runTarget, default)).Images;
        Assert.Contains(images, image => image.Id == NativeSmokeRuntime.RunImageId(NativeSmokeRuntime.RunRunningReference));
        Assert.Contains(images, image => image.Id == NativeSmokeRuntime.RunImageId(NativeSmokeRuntime.RunImageMissingReference));

        var plain = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument]);
        plain.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        plain.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath).Start();
        Assert.Empty((await new WslcClient(plain).ReadInventoryAsync(runTarget, default)).Images);
    }

    [Fact]
    public void ContainerRunArgumentSelectsTheOwnedSucceedScenarioAndRunsAlone()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerRunArgument]);
        fake.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        Assert.IsAssignableFrom<IContainerRunOwner>(
            fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerRunArgument, NativeSmokeRuntime.LargeInventoryArgument]));
    }

    [Fact]
    public void ScenarioCapabilityContextIsSyntheticX64AndUnknownArchitectureIsHonestlyUnavailable()
    {
        var x64 = new NativeSmokeRuntime(containerRun: true)
            .ContainerRunCapabilityContext(RuntimeChannel.Direct);
        Assert.Equal(
            new RuntimeCapabilityContext("3.1.1", "3.1.1", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct),
            x64);
        Assert.Equal(NativeSmokeRuntime.RunSmokeWslcVersion, x64.ClientVersion);
        Assert.True(RuntimeCapabilities.Evaluate(x64, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable);
        Assert.True(OrdinaryRunRouter.IsCliRouteAvailable(x64));

        var unknown = new NativeSmokeRuntime(unknownArchitecture: true).ContainerRunCapabilityContext(RuntimeChannel.Direct);
        Assert.Equal(RuntimeArchitecture.Unknown, unknown.Architecture);
        var capability = RuntimeCapabilities.Evaluate(unknown, RuntimeOperation.ContainerCreateStartStopDelete);
        Assert.False(capability.IsAvailable);
        Assert.Contains(capability.UnavailableReasons, reason => reason.Contains("architecture", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunFormRejectsBlankArgumentLinesAndRunsValidWinUiMultilineArgumentsAgainstTheFixture()
    {
        var (fake, owner) = RunFixture();
        var context = fake.ContainerRunCapabilityContext(RuntimeChannel.Store);
        var image = new ImageSummary(
            NativeSmokeRuntime.RunImageId(NativeSmokeRuntime.RunRunningReference),
            "example.invalid/podwin/run-running", "fixture", "2 MB");
        var model = new PodWin.Presentation.ContainerRunViewModel(
            LocalizationTests.English, image, runTarget, context) { Name = "smoke-arguments" };

        foreach (string blank in new[] { "sh\r\r-c", "sh\r\n\r\n-c", "sh\n\n-c", "sh\r\r\n-c" })
        {
            model.ArgumentsText = blank;
            Assert.Null(model.Plan);
            Assert.False(model.IsRunEnabled);
            Assert.Equal("Line 2 is blank. Enter an argument or remove the line.", model.Messages.Arguments);
        }

        model.ArgumentsText = "sh\r-c\r  echo ok  ";
        Assert.True(model.IsRunEnabled);
        Assert.Equal(new PodWin.Presentation.RunFormMessages(), model.Messages);
        Assert.Collection(model.Plan!.Command,
            argument => Assert.Equal("sh", argument),
            argument => Assert.Equal("-c", argument),
            argument => Assert.Equal("  echo ok  ", argument));

        var result = await owner.RunContainerAsync(model.Plan, default);
        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
    }
    // The journey types a short name and a folder that Windows can't place. The form must treat them as the real folders would be
    // treated: the review shows the path that Windows gave, and the folder that can't be placed is refused with its own text.
    [Fact]
    public void AShortNameInTheRunFormIsReviewedAsTheRealFolderAndAnUnplacedFolderIsRefusedWithItsOwnText()
    {
        var (fake, _) = RunFixture();
        var image = new ImageSummary(
            NativeSmokeRuntime.RunImageId(NativeSmokeRuntime.RunRunningReference),
            "example.invalid/podwin/run-running", "fixture", "2 MB");
        var services = new PodWin.Presentation.RunFormServices
        {
            Ports = fake.RunPortReader,
            Folders = fake.RunFolderChecker
        };
        var model = new PodWin.Presentation.ContainerRunViewModel(
            LocalizationTests.English, image, runTarget, fake.ContainerRunCapabilityContext(RuntimeChannel.Direct),
            services: services) { Name = "smoke-alias" };
        var row = model.AddFolder()!;
        row.ContainerPath = "/data";

        row.Source = NativeSmokeRuntime.RunSmokeAliasFolder;

        Assert.Equal(NativeSmokeRuntime.RunSmokeFolder, Assert.Single(model.Plan!.Mounts).Source);
        var shown = model.ReviewContent!.Fields.Single(field => field.Label == "Folders and volumes").Value;
        Assert.Contains(NativeSmokeRuntime.RunSmokeFolder, shown, StringComparison.Ordinal);
        Assert.DoesNotContain("SMOKED~1", shown, StringComparison.Ordinal);

        row.Source = NativeSmokeRuntime.RunSmokeUnplacedFolder;

        Assert.Null(model.Plan);
        Assert.Equal(RunFormFixtures.T("ContainerRunErrorMountFolderRealPathUnknown"), row.SourceMessage);
    }

    // The Volumes list reads every container in one call, and the fixed endpoint container is one of them. Without it the list
    // would say that it can't tell what uses a volume, and a Run form that opens a volume row needs the list.
    [Fact]
    public async Task TheVolumesListOfTheRunScenarioNamesTheSmokeVolumeAndKnowsItsUsage()
    {
        var (fake, owner) = RunFixture();
        await RunSyntheticAsync(owner, NativeSmokeRuntime.RunRunningReference);

        var inventory = await new WslcClient(fake).ReadVolumeInventoryAsync(
            runTarget, fake.ContainerRunCapabilityContext(RuntimeChannel.Direct), default);

        var volume = Assert.Single(inventory.Items);
        Assert.Equal(NativeSmokeRuntime.SmokeVolumeName, volume.Volume.Name);
        Assert.Null(inventory.UsageUnavailableReason);
        Assert.Equal(0, volume.ReferencingContainerCount);
    }

    // What the journey's form holds when it is reviewed: it must run against the fixture, and the review must name the hidden
    // value without ever showing it.
    [Fact]
    public async Task ARunFormWithEveryGroupRunsAgainstTheFixtureAndItsReviewNeverShowsTheHiddenValue()
    {
        var (fake, owner) = RunFixture();
        const string secret = "smoke-secret-9c41f7";
        var model = GroupsFormModel(fake, secret);

        var plan = model.Plan!;
        Assert.Equal(OrdinaryRunRoute.Cli, plan.Route);
        var review = PodWin.Presentation.ContainerRunConsentText.Review(LocalizationTests.English, plan);
        string shown = string.Join('\n', review.Fields.Select(field => field.Value).Append(review.Explanation));
        Assert.Contains("API_TOKEN: hidden", shown, StringComparison.Ordinal);
        Assert.Contains("MODE=smoke", shown, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, shown, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, model.ReviewHint, StringComparison.Ordinal);

        var result = await owner.RunContainerAsync(plan, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(1, fake.ContainerRunCreates);
    }

    // UI Automation names the environment values of the review as one text, line breaks included, because the review shows them in
    // one box. The run of 5f62352f waited 30 seconds, at every text size, for the one line "API_TOKEN: hidden" in the review of the
    // applied preset, and no element has that name. The journey asks for the text that the review builds.
    [Fact]
    public async Task TheJourneyLooksForTheEnvironmentBoxOfTheReviewByTheWholeTextThatTheReviewBuilds()
    {
        var (fake, _) = RunFixture();
        var review = PodWin.Presentation.ContainerRunConsentText.Review(
            LocalizationTests.English, GroupsFormModel(fake, "smoke-secret-9c41f7").Plan!);
        var box = Assert.Single(
            review.Fields, field => field.Label == LocalizationTests.English.GetString("ContainerRunFieldEnvironment"));
        Assert.Equal(2, box.Value.ReplaceLineEndings("\n").Split('\n').Length);
        string visible = LocalizationTests.English.GetString("ContainerRunReviewEnvironmentVisible").Replace("'", "''");
        string hidden = LocalizationTests.English.GetString("ContainerRunReviewEnvironmentHidden").Replace("'", "''");

        var run = await RunExtractedHarnessFunctionsAsync(["Get-ContainerRunReviewEnvironmentText"], $$"""
            function Get-ResourceValue([string] $Key) {
                switch ($Key) {
                    'ContainerRunReviewEnvironmentVisible' { '{{visible}}' }
                    'ContainerRunReviewEnvironmentHidden' { '{{hidden}}' }
                    default { throw "Unexpected resource $Key" }
                }
            }
            Get-ContainerRunReviewEnvironmentText
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        Assert.Equal(box.Value.ReplaceLineEndings("\n"), run.Output.ReplaceLineEndings("\n").TrimEnd('\n'));

        // Both reviews of the form ask for that text, and nothing asks for one line of it.
        string source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        foreach (string name in new[] { "Assert-ContainerRunFormReview", "Assert-ContainerRunFormPreset" })
        {
            var journey = Regex.Match(source, @"(?ms)^function " + Regex.Escape(name) + @"\b.*?^}").Value;
            Assert.Contains("(Get-ContainerRunReviewEnvironmentText)", journey, StringComparison.Ordinal);
        }

        // Other journeys build the box of their own review with their own names, so only the names of this form are counted.
        Assert.Equal(1, Regex.Count(source, @"'ContainerRunReviewEnvironmentHidden'\) -f 'API_TOKEN'"));
        Assert.Equal(1, Regex.Count(source, @"'ContainerRunReviewEnvironmentVisible'\) -f 'MODE'"));
    }

    // The form that the journey fills in with every group, as the review and the fixture's Run take it.
    private static PodWin.Presentation.ContainerRunViewModel GroupsFormModel(NativeSmokeRuntime fake, string secret)
    {
        var image = new ImageSummary(
            NativeSmokeRuntime.RunImageId(NativeSmokeRuntime.RunRunningReference),
            "example.invalid/podwin/run-running", "fixture", "2 MB");
        var services = new PodWin.Presentation.RunFormServices
        {
            Ports = fake.RunPortReader,
            Folders = fake.RunFolderChecker,
            FolderPicker = fake.RunFolderPicker,
            CurrentVolumeNames = () => [NativeSmokeRuntime.SmokeVolumeName]
        };
        var model = new PodWin.Presentation.ContainerRunViewModel(
            LocalizationTests.English, image, runTarget, fake.ContainerRunCapabilityContext(RuntimeChannel.Direct),
            services: services);

        var applied = model.Apply(new RunFormValues
        {
            Name = "smoke-groups",
            Ports = [new("8085", "8085"), new("8086", "8086")],
            WorkingDirectory = "/app",
            Restart = OrdinaryRestartPolicy.Always,
            Environment =
            [
                new("MODE", new RunSecretText("smoke")),
                new("API_TOKEN", new RunSecretText(secret), Hidden: true)
            ],
            Mounts =
            [
                new(OrdinaryRunMountKind.WindowsFolder, NativeSmokeRuntime.RunSmokeFolder, "/data", false),
                new(OrdinaryRunMountKind.Volume, NativeSmokeRuntime.SmokeVolumeName, "/vol", false)
            ]
        });

        Assert.True(applied.Applied, applied.Problem);
        Assert.True(model.IsRunEnabled, model.ReviewHint);
        return model;
    }

    // Advances its own clock by each requested delay so the executor's observation window completes instantly.
    private sealed class InstantRunTimeProvider : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref timestamp);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan)
                Interlocked.Add(ref timestamp, dueTime.Ticks);
            ThreadPool.QueueUserWorkItem(_ => callback(state));
            return new InstantTimer();
        }

        private sealed class InstantTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
