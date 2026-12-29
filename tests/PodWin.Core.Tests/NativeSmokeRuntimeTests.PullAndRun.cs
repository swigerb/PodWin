using System.Collections.Immutable;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Core.Catalog;
using PodWin.Core.Tests.Catalog;

namespace PodWin.Core.Tests;

// The fixture and the harness of the Pull & run journey. The journey itself is in tools\Test-Startup.PullAndRun.ps1 and runs in the QA
// VM; what is proven here is the part that needs no window: each starter ends the way that its journey expects, and the script
// uses only ids, texts and starters that exist.
public sealed partial class NativeSmokeRuntimeTests
{
    private const string pullAndRunScript = @"tools\Test-Startup.PullAndRun.ps1";

    private static readonly string[] pullAndRunReferences =
    [
        "docker.io/library/nginx:alpine", "docker.io/library/caddy:alpine", "docker.io/library/httpd:alpine",
        "quay.io/prometheus/prometheus:latest", "docker.io/library/redis:7-alpine", "docker.io/valkey/valkey:8-alpine",
        "docker.io/library/memcached:alpine", "docker.io/library/postgres:17-alpine"
    ];

    // The pull of this starter ends without an answer. It is apart from the others because it throws where they succeed.
    private const string pullAndRunUnknownReference = "docker.io/library/mongo:8";

    private static IEnumerable<string> PullAndRunAllReferences => pullAndRunReferences.Append(pullAndRunUnknownReference);

    private static (NativeSmokeRuntime Fake, IImagePullOwner Pull, IContainerRunOwner Run) PullAndRunFixture()
    {
        var fake = new NativeSmokeRuntime(
            ownedScenario: NativeSmokeOwnedScenario.Succeed, pullAndRun: true,
            containerRunTimeProvider: new InstantRunTimeProvider());
        fake.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        return (fake, Assert.IsAssignableFrom<IImagePullOwner>(owner), Assert.IsAssignableFrom<IContainerRunOwner>(owner));
    }

    private static Task PullStarterAsync(IImagePullOwner owner, string reference) =>
        owner.PullImageAsync(new ImagePullRequest(reference), new Progress<ImagePullProgress>(), default);

    private static async Task<Inventory> PullAndRunInventoryAsync(NativeSmokeRuntime fake) =>
        await new WslcClient(fake).ReadInventoryAsync(runTarget, default);

    // The name that Docker lists for a pull reference: an official image of Docker Hub by its short name.
    private static (string Repository, string Tag) PullAndRunListedName(string reference)
    {
        var name = reference.StartsWith("docker.io/library/", StringComparison.Ordinal) ? reference["docker.io/library/".Length..]
            : reference.StartsWith("docker.io/", StringComparison.Ordinal) ? reference["docker.io/".Length..]
            : reference;
        var split = name.LastIndexOf(':');
        return (name[..split], name[(split + 1)..]);
    }

    private static ImageSummary? PullAndRunListed(Inventory inventory, string reference)
    {
        var (repository, tag) = PullAndRunListedName(reference);
        return inventory.Images.SingleOrDefault(image => image.Repository == repository && image.Tag == tag);
    }

    private static Task<OrdinaryContainerRunResult> PullAndRunRunAsync(IContainerRunOwner owner, ImageSummary image) =>
        owner.RunContainerAsync(
            new OrdinaryContainerRunPlan(
                runTarget, $"{image.Repository}:{image.Tag}", image.Id, "smoke-starter", ImmutableArray<string>.Empty, null),
            default);

    [Fact]
    public void PullAndRunArgumentTurnsTheScenarioOnAndRunsAlone()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.PullAndRunArgument]);
        fake.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);

        Assert.IsAssignableFrom<IImagePullOwner>(owner);
        Assert.IsAssignableFrom<IContainerRunOwner>(owner);
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.PullAndRunArgument, NativeSmokeRuntime.LargeInventoryArgument]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.PullAndRunArgument, NativeSmokeRuntime.ContainerRunArgument]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.PullAndRunArgument, NativeSmokeRuntime.UnknownArchitectureArgument]));
    }

    // The fixture refuses any reference that is not one of its starters, so a journey can't pull something else by mistake. Each one is
    // a service starter of the shipped catalog, because the picker offers Pull & run only for those.
    [Fact]
    public void PullAndRunEveryStarterOfTheFixtureIsAServiceStarterOfTheShippedCatalog()
    {
        var items = ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.ToDictionary(item => item.PullReference);

        Assert.All(PullAndRunAllReferences, reference =>
        {
            Assert.True(items.TryGetValue(reference, out var item), $"The shipped catalog has no starter for {reference}.");
            Assert.Equal(StarterLaunchKind.Service, item!.LaunchKind);
        });
    }

    [Fact]
    public async Task PullAndRunAnUnknownReferenceIsRefusedAndNothingIsPulled()
    {
        var (fake, pull, _) = PullAndRunFixture();

        await Assert.ThrowsAsync<InvalidOperationException>(() => PullStarterAsync(pull, "docker.io/library/alpine:3"));

        Assert.DoesNotContain("owned:image-pull", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PullAndRunNothingOfTheStartersIsListedAndNoContainerExistsBeforeThePull()
    {
        var (fake, _, _) = PullAndRunFixture();

        var inventory = await PullAndRunInventoryAsync(fake);

        Assert.All(pullAndRunReferences, reference => Assert.Null(PullAndRunListed(inventory, reference)));
        Assert.DoesNotContain(inventory.Containers, container => container.Name == "nginx-web");
        Assert.Equal(0, fake.ContainerRunCreates);
    }

    // Every starter is listed by its short name, with a full digest of its own, and only once it was pulled. Two rows that are not
    // the image of a starter are in the list as well: a tag of the same repository as NGINX, and a base image.
    [Fact]
    public async Task PullAndRunAPulledStarterIsListedByItsShortNameWithAFullDigestOfItsOwn()
    {
        var (fake, pull, _) = PullAndRunFixture();
        var pulled = pullAndRunReferences.Where(reference =>
            !reference.Contains("prometheus", StringComparison.Ordinal) && !reference.Contains("redis", StringComparison.Ordinal)).ToArray();
        foreach (var reference in pulled)
            await PullStarterAsync(pull, reference);

        var read = await PullAndRunInventoryAsync(fake);
        var listed = pullAndRunReferences.Select(reference => PullAndRunListed(read, reference)).OfType<ImageSummary>().ToArray();

        Assert.All(listed, image => Assert.Matches("^sha256:[0-9a-f]{64}$", image.Id));
        Assert.Equal(listed.Length, listed.Select(image => image.Id).Distinct().Count());
        // Valkey is pulled and is not listed, and Prometheus and Redis were not pulled here.
        Assert.Null(PullAndRunListed(read, "docker.io/valkey/valkey:8-alpine"));
        Assert.Null(PullAndRunListed(read, "quay.io/prometheus/prometheus:latest"));
        Assert.Equal(pulled.Length - 1, listed.Length);
        Assert.Equal(listed.Length + 2, read.Images.Count);
        Assert.Contains(read.Images, image => image.Repository == "alpine" && image.Tag == "3");
        var stable = Assert.Single(read.Images, image => image.Repository == "nginx" && image.Tag == "stable");
        Assert.NotEqual(PullAndRunListed(read, "docker.io/library/nginx:alpine")!.Id, stable.Id);
    }

    // The name of the form of NGINX is taken once a starter was pulled, so the form of the journey numbers it.
    [Fact]
    public async Task PullAndRunAContainerNamedLikeTheNginxPresetExistsOnceAStarterWasPulled()
    {
        var (fake, pull, _) = PullAndRunFixture();
        await PullStarterAsync(pull, "docker.io/library/caddy:alpine");

        var inventory = await PullAndRunInventoryAsync(fake);

        var existing = Assert.Single(inventory.Containers, container => container.Name == "nginx-web");
        Assert.NotEqual("running", existing.State);
        Assert.Equal(0, fake.ContainerRunCreates);
    }

    [Fact]
    public async Task PullAndRunTheTraceCountsEveryPullAndEveryFailedPullAndNothingIsCreatedByPulling()
    {
        var (fake, pull, _) = PullAndRunFixture();

        foreach (var reference in pullAndRunReferences)
        {
            if (reference.Contains("prometheus", StringComparison.Ordinal))
                await Assert.ThrowsAsync<ImagePullException>(() => PullStarterAsync(pull, reference));
            else
                await PullStarterAsync(pull, reference);
        }

        var trace = fake.Trace.Split(',');
        Assert.Equal(pullAndRunReferences.Length - 1, trace.Count(entry => entry == "owned:image-pull"));
        Assert.Equal(1, trace.Count(entry => entry == "owned:image-pull-fail"));
        Assert.Equal(0, fake.ContainerRunCreates);
        Assert.DoesNotContain("owned:run-create", trace);
        Assert.DoesNotContain("owned:run-start", trace);
    }

    // The pull of MongoDB ends without an answer, as a pull does when the runtime stops answering: it throws a timeout, which the pull
    // reports as unknown. The image did arrive and is in the next list, so a flow that took an unknown pull for a success would find it.
    [Fact]
    public async Task PullAndRunAPullThatEndsWithoutAnAnswerIsUnknownAndLeavesTheImageInTheListAndCreatesNothing()
    {
        var (fake, pull, _) = PullAndRunFixture();

        await Assert.ThrowsAsync<TimeoutException>(() => PullStarterAsync(pull, pullAndRunUnknownReference));

        var trace = fake.Trace.Split(',');
        Assert.Contains("owned:image-pull-unknown", trace);
        Assert.DoesNotContain("owned:image-pull", trace);
        Assert.DoesNotContain("owned:image-pull-fail", trace);
        var listed = PullAndRunListed(await PullAndRunInventoryAsync(fake), pullAndRunUnknownReference);
        Assert.NotNull(listed);
        Assert.Matches("^sha256:[0-9a-f]{64}$", listed!.Id);
        Assert.Equal(0, fake.ContainerRunCreates);
    }

    [Fact]
    public async Task PullAndRunAFailedPullLeavesNoImageInTheList()
    {
        var (fake, pull, _) = PullAndRunFixture();

        await Assert.ThrowsAsync<ImagePullException>(() => PullStarterAsync(pull, "quay.io/prometheus/prometheus:latest"));

        Assert.Null(PullAndRunListed(await PullAndRunInventoryAsync(fake), "quay.io/prometheus/prometheus:latest"));
        var trace = fake.Trace.Split(',');
        Assert.DoesNotContain("owned:image-pull", trace);
        Assert.Contains("owned:image-pull-fail", trace);
    }

    // The pull of Redis works and the read of the list that follows it fails once. The next read works and lists the image.
    [Fact]
    public async Task PullAndRunTheListThatFollowsThePullOfRedisFailsOnceAndThenWorks()
    {
        var (fake, pull, _) = PullAndRunFixture();
        await PullStarterAsync(pull, "docker.io/library/redis:7-alpine");

        await Assert.ThrowsAnyAsync<Exception>(() => PullAndRunInventoryAsync(fake));
        var inventory = await PullAndRunInventoryAsync(fake);

        Assert.NotNull(PullAndRunListed(inventory, "docker.io/library/redis:7-alpine"));
    }

    public static TheoryData<string, OrdinaryContainerRunOutcome, OrdinaryContainerRunFailure, int, int?> PullAndRunRuns => new()
    {
        { "docker.io/library/nginx:alpine", OrdinaryContainerRunOutcome.Running, OrdinaryContainerRunFailure.None, 1, null },
        { "docker.io/library/postgres:17-alpine", OrdinaryContainerRunOutcome.Running, OrdinaryContainerRunFailure.None, 1, null },
        { "docker.io/library/caddy:alpine", OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, 1, null },
        { "docker.io/library/httpd:alpine", OrdinaryContainerRunOutcome.CreatedStartFailed, OrdinaryContainerRunFailure.PortConflict, 1, null },
        { "docker.io/library/memcached:alpine", OrdinaryContainerRunOutcome.ImageChanged, OrdinaryContainerRunFailure.ImageChanged, 0, null }
    };

    // The run uses the full ID that the list gave for the pulled image. Each starter then ends the way that the journey expects, and the
    // image whose ID changes between the list and the run is refused before anything is created.
    [Theory]
    [MemberData(nameof(PullAndRunRuns))]
    public async Task PullAndRunAStarterRunsFromTheIdThatTheListGaveAndEndsInItsOwnWay(
        string reference, OrdinaryContainerRunOutcome outcome, OrdinaryContainerRunFailure failure, int creates, int? exitCode)
    {
        var (fake, pull, run) = PullAndRunFixture();
        await PullStarterAsync(pull, reference);
        var image = PullAndRunListed(await PullAndRunInventoryAsync(fake), reference)!;

        var result = await PullAndRunRunAsync(run, image);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(failure, result.Failure);
        Assert.Equal(creates, fake.ContainerRunCreates);
        Assert.Equal(exitCode, result.ExitCode);
        Assert.Equal(creates, fake.Trace.Split(',').Count(entry => entry == "owned:run-create"));
    }

    // Before the pull the image is not in the list of the run executor, so a run that came first would create nothing.
    [Fact]
    public async Task PullAndRunAnImageThatWasNotPulledCannotBeRun()
    {
        var (fake, pull, run) = PullAndRunFixture();
        await PullStarterAsync(pull, "docker.io/library/caddy:alpine");
        var caddy = PullAndRunListed(await PullAndRunInventoryAsync(fake), "docker.io/library/caddy:alpine")!;
        var notPulled = new ImageSummary("sha256:" + new string('1', 64), "nginx", "alpine", caddy.Size);

        var result = await PullAndRunRunAsync(run, notPulled);

        Assert.NotEqual(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(0, fake.ContainerRunCreates);
    }

    // Port 8080 is in use on the fixture's PC, so the forms of the web starters move to 8081, and a port that is free stays.
    [Fact]
    public void PullAndRunPort8080IsInUseSoTheNextFreePortIsChosen()
    {
        var (fake, _, _) = PullAndRunFixture();
        var snapshot = fake.RunPortReader.Read();

        Assert.True(snapshot.IsInUse(8080));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 8081), snapshot.Choose(8080));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.AsRequested, 5432), snapshot.Choose(5432));
    }

    [Fact]
    public void PullAndRunSwitchIsDispatchedOnlyWithTheExactLaunchArgumentAndEntryPoint()
    {
        var startup = File.ReadAllText(HarnessSource.SourceEntry).ReplaceLineEndings("\n");
        var flat = Regex.Replace(startup, @"\s+", " ");

        Assert.Contains("    [switch] $PullAndRun,\n", startup, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(startup,
            @"(?m)^    if \(\$PullAndRun\) \{ \$startInfo\.Arguments = '" + Regex.Escape(NativeSmokeRuntime.PullAndRunArgument) + @"' \}$"));
        Assert.Equal(1, Regex.Count(startup, @"\bAssert-PullAndRunJourney\b"));
        Assert.Contains("if ($PullAndRun) { $phase = 'synthetic pull and run' Assert-PullAndRunJourney return }", flat, StringComparison.Ordinal);
        Assert.Contains("if ($PullAndRun -and $Maximize) { throw 'PullAndRun cannot be combined with Maximize.' }", flat, StringComparison.Ordinal);
        // The app accepts the argument alone, so the resolver refuses what the app would not take, before any journey runs.
        Assert.Contains(
            "if ($boundScenarios -contains 'PullAndRun' -and $BoundParameters.ContainsKey('UnknownArchitecture')) { throw 'Invalid native smoke scenario combination: -PullAndRun -UnknownArchitecture.' }",
            flat, StringComparison.Ordinal);
        Assert.Contains("-or $LateTermination -or $ContainerRun -or $PullAndRun ", flat, StringComparison.Ordinal);
    }

    [Fact]
    public void PullAndRunScriptUsesOnlyAutomationIdsAndTextsThatExist()
    {
        var script = SourceTree.Read(pullAndRunScript);
        var app = string.Join('\n', Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.App"), "*.*", SearchOption.AllDirectories)
            .Where(file => (file.EndsWith(".xaml", StringComparison.Ordinal) || file.EndsWith(".cs", StringComparison.Ordinal)) &&
                !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(File.ReadAllText));
        var resources = SourceTree.Read(@"src\PodWin.App\Strings\en-US\Resources.resw");
        var ids = Regex.Matches(script, @"(?:By-Id|Invoke-Button)\s+'(?<id>[A-Za-z_]+)'")
            .Select(match => match.Groups["id"].Value).Distinct(StringComparer.Ordinal).ToArray();
        var keys = Regex.Matches(script, @"Get-ResourceValue\s+'(?<key>[A-Za-z0-9_.]+)'").Select(match => match.Groups["key"].Value)
            .Concat(Regex.Matches(script, @"Texts = @\((?<list>[^)]*)\)")
                .SelectMany(match => Regex.Matches(match.Groups["list"].Value, @"'([A-Za-z0-9]+)'").Select(item => item.Groups[1].Value)))
            .Distinct(StringComparer.Ordinal).ToArray();

        Assert.Contains("ImagePullAndRun", ids);
        Assert.Contains("ImagePullStart", ids);
        Assert.NotEmpty(keys);
        // OutcomeBar names its button after the banner.
        Assert.All(ids.Select(id => Regex.Replace(id, "(?<=Outcome)Refresh$", "")), id => Assert.True(
            app.Contains($"\"{id}\"", StringComparison.Ordinal) || app.Contains($"AutomationId=\"{id}", StringComparison.Ordinal),
            $"Unknown AutomationId in the Pull and run journey: {id}"));
        Assert.All(keys, key => Assert.True(
            resources.Contains($"<data name=\"{key}\"", StringComparison.Ordinal), $"Unknown resource text in the Pull and run journey: {key}"));
    }

    // Every starter that the script names is a starter of the fixture, and the journey ends every exit in the banner that names both facts.
    [Fact]
    public void PullAndRunScriptDrivesEveryStarterOfTheFixtureAndEveryExitOfTheFlow()
    {
        var script = SourceTree.Read(pullAndRunScript);
        var named = Regex.Matches(script, @"Get-PullAndRunStarter\s+'(?<reference>[^']+)'").Select(match => match.Groups["reference"].Value)
            .ToArray();

        Assert.Equal(PullAndRunAllReferences.Order(StringComparer.Ordinal), named.Order(StringComparer.Ordinal));
        foreach (var key in new[]
        {
            "StarterLaunchOutcomeDeclinedTitle", "StarterLaunchOutcomeStartedTitle", "StarterLaunchOutcomeExitedTitle",
            "StarterLaunchOutcomeNotStartedTitle", "StarterLaunchOutcomeNotIdentifiedTitle", "ImagePullOutcomeFailedTitle",
            "OutcomeUnknownTitle"
        })
            Assert.Contains($"'{key}'", script, StringComparison.Ordinal);
        // Every launch is followed by the trace: the creates must be as the exit says, and the starts follow the creates.
        Assert.True(Regex.Count(script, @"Assert-PullAndRunCounts\s+\d") >= 12);
        Assert.Contains("owned:run-create", script, StringComparison.Ordinal);
        Assert.Contains("owned:run-start", script, StringComparison.Ordinal);
    }

    [Fact]
    public void PullAndRunScriptNeverStartsAProgramAndNeverPrintsAHiddenValue()
    {
        var script = SourceTree.Read(pullAndRunScript);
        var code = string.Join('\n', script.ReplaceLineEndings("\n").Split('\n').Where(line => !line.TrimStart().StartsWith('#')));

        Assert.DoesNotMatch(@"(?i)(?<![\w.-])(wsl|wslc|docker|podman)(\.exe)?(?![\w.-])", code);
        Assert.DoesNotMatch(@"(?i)\b(Start-Process|Invoke-Expression|Invoke-WebRequest|Invoke-RestMethod|iex)\b", code);
        Assert.DoesNotMatch(@"(?i)(Set-Content|Out-File|Add-Content|New-Item|Remove-Item)", code);
        // The hidden value goes into the password box and is looked for in the window. It is never printed or built into a message.
        Assert.All(Regex.Matches(code, @"[^\r\n]*\$secret[^\r\n]*").Select(match => match.Value), line =>
        {
            Assert.DoesNotMatch(@"Write-Host|Write-Output|Write-Error|throw|\[Console\]", line);
        });
    }

    // The From choice is a ComboBox, which has no Value pattern to read, so the picker journey reads it through its selected item (the
    // choice is read by Read-ImagePickerSource). This journey chooses it through that helper and never reads a Value pattern itself.
    [Fact]
    public void PullAndRunScriptChoosesTheFromChoiceThroughThePickerHelperAndReadsNoValuePattern()
    {
        var code = PullAndRunCode();
        var picker = HarnessFunction(HarnessSource.ReadSource().ReplaceLineEndings("\n"), "Read-ImagePickerSource");

        Assert.Contains("Select-ImagePickerSource 'ImagePickerSourceDirect'", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Select-PullAndRunSource", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ValuePattern", code, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()", picker, StringComparison.Ordinal);
        Assert.DoesNotContain("ValuePattern", picker, StringComparison.Ordinal);
    }

    // The script without its comment lines, with LF line ends.
    private static string PullAndRunCode() =>
        string.Join('\n', SourceTree.Read(pullAndRunScript).ReplaceLineEndings("\n").Split('\n').Where(line => !line.TrimStart().StartsWith('#')));

    // Identifiers in the XAML of the app that belong to an element that only lays out (a Border, a Grid, a StackPanel) and has no name.
    // Such an element has no UI Automation element, so a journey that asks for it by its identifier waits for nothing at any text size.
    private static HashSet<string> XamlIdsWithoutUiAutomationElement()
    {
        string[] layoutOnly = ["Border", "Grid", "StackPanel", "RelativePanel", "Canvas", "controls:WrapRow"];
        var resources = SourceTree.Read(@"src\PodWin.App\Strings\en-US\Resources.resw");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.App"), "*.xaml", SearchOption.AllDirectories)
                     .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                         !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            foreach (Match tag in Regex.Matches(
                File.ReadAllText(file), @"<(?<type>[A-Za-z][\w.:]*)(?<attributes>(?:\s+[^\s=<>/]+\s*=\s*(?:""[^""]*""|'[^']*'))*)\s*/?>"))
            {
                var attributes = tag.Groups["attributes"].Value;
                var id = Regex.Match(attributes, @"AutomationProperties\.AutomationId=""(?<id>[^""{][^""]*)""");
                if (!id.Success || !layoutOnly.Contains(tag.Groups["type"].Value))
                    continue;
                var uid = Regex.Match(attributes, @"x:Uid=""(?<uid>[^""]+)""");
                var named = attributes.Contains("AutomationProperties.Name=", StringComparison.Ordinal) ||
                    (uid.Success && resources.Contains($"<data name=\"{uid.Groups["uid"].Value}.AutomationProperties.Name\"", StringComparison.Ordinal));
                if (!named)
                    ids.Add(id.Groups["id"].Value);
            }
        }
        return ids;
    }

    // The line above the buttons of the Pull image dialog is a Border, and the journey once waited for it by its identifier: it has no UI
    // Automation element, so the wait never ended, at any text size. No identifier in the script may be one that has no element.
    [Fact]
    public void PullAndRunScriptLooksUpNoElementThatOnlyLaysOutAndHasNoName()
    {
        var mentioned = Regex.Matches(PullAndRunCode(), @"'(?<id>[A-Z][A-Za-z0-9_]+)'").Select(match => match.Groups["id"].Value)
            .ToHashSet(StringComparer.Ordinal);
        var withoutElement = XamlIdsWithoutUiAutomationElement();

        Assert.Contains("ImagePickerReview", withoutElement);
        Assert.Empty(mentioned.Intersect(withoutElement));
    }

    // The line is what its texts cover, as the picker journey reads it. A layout wait returns a read only when it is whole and its rectangles
    // equal those of the read before it, which has to be whole too, and one that never ends names the parts that are missing, wrong or
    // still moving.
    [Fact]
    public void PullAndRunLayoutIsReadThroughTheTextsOfTheLineAndStandsStillBetweenTwoWholeReads()
    {
        var code = PullAndRunCode();
        var measure = HarnessFunction(code, "Measure-PullAndRunLayout");
        var assert = HarnessFunction(code, "Assert-PullAndRunLayout");

        Assert.Contains("Get-ImagePickerLineBounds", measure, StringComparison.Ordinal);
        foreach (var button in new[] { "'ImagePullAndRun'", "'ImagePullStart'", "'CloseButton'" })
            Assert.Contains(button, measure, StringComparison.Ordinal);
        Assert.Contains("$missing.Add(", measure, StringComparison.Ordinal);
        Assert.Contains("Get-PullAndRunLayoutProblems $read $window.Current.BoundingRectangle", assert, StringComparison.Ordinal);
        Assert.Contains("Get-PullAndRunLayoutMoves $previous $read", assert, StringComparison.Ordinal);
        Assert.Contains("$seen.Reason -join '; '", assert, StringComparison.Ordinal);
        Assert.Contains("PullAndRunLayoutFailed", assert, StringComparison.Ordinal);
        Assert.DoesNotContain("ImagePickerReview", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-PullAndRunLayoutSettled", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Get-PullAndRunLayoutRects", code, StringComparison.Ordinal);
    }

    // The buttons wrap and the body is laid out after them, so a layout that is right before it settles can pass a check that returns at the
    // first whole read. The function of the journey runs against scripted reads: it returns the second of two whole reads that are the same, it
    // goes on while a whole read differs from the one before, a read with a problem forgets the read before it, and a part that is missing or
    // that keeps moving is named.
    [Fact]
    public async Task PullAndRunLayoutReturnsOnlyAWholeReadThatEqualsTheWholeReadBeforeIt()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-PullAndRunLayout", "Get-PullAndRunLayoutProblems", "Get-PullAndRunLayoutMoves", "Test-RectInside"], """
            Add-Type -AssemblyName WindowsBase
            $window = [pscustomobject] @{ Current = [pscustomobject] @{ BoundingRectangle = [System.Windows.Rect]::new(0, 0, 1200, 800) } }
            function Box([double] $x, [double] $y, [double] $w, [double] $h) { [System.Windows.Rect]::new($x, $y, $w, $h) }
            function Whole([double] $runWidth = 220) {
                [pscustomobject] @{ Missing = @(); Offscreen = @(); Rects = [ordered] @{
                    Card = (Box 100 100 700 600); Line = (Box 110 500 680 34)
                    ImagePullAndRun = (Box 100 600 $runWidth 47); ImagePullStart = (Box 330 600 220 47); CloseButton = (Box 560 600 240 47) } }
            }
            function NoLine {
                [pscustomobject] @{ Missing = @('the line above the buttons (a text of it on screen)'); Offscreen = @(); Rects = [ordered] @{
                    Card = (Box 100 100 700 600)
                    ImagePullAndRun = (Box 100 600 220 47); ImagePullStart = (Box 330 600 220 47); CloseButton = (Box 560 600 240 47) } }
            }
            function StartOffScreen { $measure = Whole; $measure.Offscreen = @('ImagePullStart'); $measure }
            function Measure-PullAndRunLayout {
                $script:reads++
                $item = $script:plan[[Math]::Min($script:reads, $script:plan.Count) - 1]
                & $item $script:reads
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($attempt = 0; $attempt -lt 10; $attempt++) { $result = & $Condition; if ($result) { return $result } }
                throw 'Native UI assertion timed out.'
            }
            function Try-Layout([string] $Name, [scriptblock[]] $Plan) {
                $script:reads = 0
                $script:plan = $Plan
                try { Assert-PullAndRunLayout 'test' *> $null; "RESULT $Name; passed; reads=$($script:reads)" }
                catch { "RESULT $Name; failed; reads=$($script:reads); $($_.Exception.Message)" }
            }
            Try-Layout 'equal' @({ Whole 220 }, { Whole 220 })
            Try-Layout 'settles' @({ Whole 220 }, { Whole 225 }, { Whole 225 })
            Try-Layout 'forgets' @({ Whole }, { StartOffScreen }, { Whole }, { Whole })
            Try-Layout 'moves' @({ param($n) Whole (200 + $n) })
            Try-Layout 'missing' @({ NoLine })
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var results = run.Output.ReplaceLineEndings("\n").Split('\n').Where(line => line.StartsWith("RESULT ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(5, results.Length);
        Assert.Equal("RESULT equal; passed; reads=2", results[0]);
        // The first whole read is not enough: the second one differs, and only the third equals it.
        Assert.Equal("RESULT settles; passed; reads=3", results[1]);
        // A read with a problem forgets the whole read before it, so the whole read after it needs one more to equal.
        Assert.Equal("RESULT forgets; passed; reads=4", results[2]);
        Assert.StartsWith("RESULT moves; failed; reads=10; The test dialog never had", results[3], StringComparison.Ordinal);
        Assert.Contains("standing still: ImagePullAndRun moved from", results[3], StringComparison.Ordinal);
        Assert.StartsWith("RESULT missing; failed; reads=10; The test dialog never had", results[4], StringComparison.Ordinal);
        Assert.Contains("the line above the buttons (a text of it on screen) was not found", results[4], StringComparison.Ordinal);
        var failures = run.Error.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, failures.Length);
        Assert.All(failures, line => Assert.StartsWith("PullAndRunLayoutFailed; Label=test; ", line, StringComparison.Ordinal));
    }

    // Every banner is read for its title, its severity and each part of its message, and a banner that never has them all names the ones
    // that it lacks. The title has to be inside its scrolling area, and the journey does not scroll to it: the result of an operation
    // brings itself into view, so a title that is not in view is a finding about the app, said with both rectangles.
    [Fact]
    public void PullAndRunBannerIsReadForEveryPartAndItsTitleMustBeInViewWithoutTheJourneyScrolling()
    {
        var code = PullAndRunCode();
        var missing = HarnessFunction(code, "Get-PullAndRunBannerMissing");
        var view = HarnessFunction(code, "Get-PullAndRunBannerViewProblem");
        var assert = HarnessFunction(code, "Assert-PullAndRunBanner");

        Assert.Contains("Test-ElementText $bar $Title", missing, StringComparison.Ordinal);
        Assert.Contains("Test-OutcomeSeverity $bar $Severity", missing, StringComparison.Ordinal);
        Assert.Contains("Test-PullAndRunBannerPart $bar $part", missing, StringComparison.Ordinal);
        Assert.Contains("Get-ViewportChain $bar", missing, StringComparison.Ordinal);
        Assert.Contains("Get-PullAndRunBannerViewProblem (Find-DescendantByExactName $bar $Title) $view $Title", missing, StringComparison.Ordinal);
        Assert.Contains("Test-VisibleBounds $TitleElement $View", view, StringComparison.Ordinal);
        Assert.Contains("$seen.Missing -join '; '", assert, StringComparison.Ordinal);
        Assert.Contains("PullAndRunBannerFailed", assert, StringComparison.Ordinal);
        Assert.Contains("Get-PullAndRunBannerMissing $Severity $Title $MessageParts $Label", assert, StringComparison.Ordinal);
        // Nothing of the banner check scrolls or asks for the focus.
        foreach (var scroll in new[]
        {
            "Wait-InViewport", "Scroll-ElementIntoView", "ScrollIntoView", "ScrollPattern", "SetScrollPercent", "ScrollVertical", "Show-Element", "SetFocus"
        })
            Assert.All(new[] { missing, view, assert }, body => Assert.DoesNotContain(scroll, body, StringComparison.Ordinal));
    }

    // The banner function of the journey runs against scripted reads, with every way to scroll replaced by one that fails. It passes when the
    // title is inside its area at once, and when the page brings it there by itself between two reads. It never scrolls, and a title that
    // is never inside its area is a failure that says so and gives both rectangles.
    [Fact]
    public async Task PullAndRunBannerWaitsForThePageToBringItsTitleIntoViewAndNeverScrollsToIt()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-PullAndRunBanner", "Get-PullAndRunBannerMissing", "Get-PullAndRunBannerViewProblem"], """
            Add-Type -AssemblyName WindowsBase
            $script:scrolls = 0
            $script:reads = 0
            $script:insideFrom = 1
            function Wait-InViewport { $script:scrolls++; throw 'the journey scrolled' }
            function Scroll-ElementIntoView { $script:scrolls++; throw 'the journey scrolled' }
            function Show-Element { $script:scrolls++; throw 'the journey scrolled' }
            function Test-UiElementUnavailable($Exception) { $false }
            function Set-OutcomeSeen { }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($attempt = 0; $attempt -lt 8; $attempt++) { $result = & $Condition; if ($result) { return $result } }
                throw 'Native UI assertion timed out.'
            }
            $bar = [pscustomobject] @{ Name = 'bar' }
            function By-Id([string] $Id) { if ($Id -ceq 'ImagesOutcome') { $bar } }
            function Test-ElementText($element, [string] $text) { $true }
            function Test-OutcomeSeverity($Bar, [string] $Severity) { $true }
            function Test-PullAndRunBannerPart($Bar, [string] $Part) { $true }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label = 'viewport chain') {
                [pscustomobject] @{ Rect = [System.Windows.Rect]::new(0, 100, 1000, 500) }
            }
            function Find-DescendantByExactName($Root, [string] $Name) {
                $script:reads++
                $top = if ($script:reads -ge $script:insideFrom) { 150 } else { 700 }
                [pscustomobject] @{ Current = [pscustomobject] @{
                    IsOffscreen = $false; BoundingRectangle = [System.Windows.Rect]::new(10, $top, 400, 30) } }
            }
            function Test-VisibleBounds($Element, $View) {
                -not $Element.Current.IsOffscreen -and $View.Contains($Element.Current.BoundingRectangle)
            }
            function Try-Banner([string] $Name, [int] $InsideFrom) {
                $script:scrolls = 0
                $script:reads = 0
                $script:insideFrom = $InsideFrom
                try {
                    Assert-PullAndRunBanner 'Success' 'Image pulled' @('Inventory refreshed.') 'test' *> $null
                    "RESULT $Name; passed; reads=$($script:reads); scrolls=$($script:scrolls)"
                }
                catch { "RESULT $Name; failed; reads=$($script:reads); scrolls=$($script:scrolls); $($_.Exception.Message)" }
            }
            Try-Banner 'inside' 1
            Try-Banner 'by-itself' 3
            Try-Banner 'never' 99
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var results = run.Output.ReplaceLineEndings("\n").Split('\n').Where(line => line.StartsWith("RESULT ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, results.Length);
        Assert.Equal("RESULT inside; passed; reads=1; scrolls=0", results[0]);
        Assert.Equal("RESULT by-itself; passed; reads=3; scrolls=0", results[1]);
        Assert.StartsWith("RESULT never; failed; reads=8; scrolls=0; The test banner never had all that it was asked for", results[2], StringComparison.Ordinal);
        Assert.Contains("the title 'Image pulled' inside its scrolling area, which the page should have scrolled to by itself (the title is at ", results[2], StringComparison.Ordinal);
        Assert.Contains(", the area is ", results[2], StringComparison.Ordinal);
        var failure = Assert.Single(run.Error.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith("PullAndRunBannerFailed; Label=test; Missing=the title 'Image pulled' inside its scrolling area", failure, StringComparison.Ordinal);
    }

    // A form that opens with a refusal in a group shows the message beside its field in the part of the form that scrolls, below the fields
    // above it, and the Run journey asks for that message on screen. The journey scrolls to it first, and asks for it in no other way.
    [Fact]
    public void PullAndRunScriptScrollsToTheMessageBesideAFieldBeforeItAsksForItOnScreen()
    {
        var code = PullAndRunCode();
        var wrapper = HarnessFunction(code, "Assert-PullAndRunRefusal");

        var scroll = wrapper.IndexOf("Wait-ContainerRunFormElement $MessageId", StringComparison.Ordinal);
        Assert.True(scroll >= 0, "The refusal does not scroll to its message first.");
        Assert.True(wrapper.IndexOf("Assert-ContainerRunRefusal $MessageId", StringComparison.Ordinal) > scroll);
        Assert.Equal(1, Regex.Count(code, @"Assert-ContainerRunRefusal\b"));
        Assert.Contains("Assert-PullAndRunRefusal (Get-ContainerRunRowId 'EnvValueError' 1)", code, StringComparison.Ordinal);
    }

    // Runs one function of the journey in Windows PowerShell, as strict as the harness is, on a starter of the shipped catalog, with the English
    // text of the resources that it asks for. What it prints is what the journey would look for in the window.
    private static async Task<string> RunPullAndRunFunctionAsync(string function, string call, string starterId, params string[] resourceKeys)
    {
        var script = $$"""
            Set-StrictMode -Version Latest
            $ErrorActionPreference = 'Stop'
            $texts = $env:PODWIN_TEST_RESOURCES | ConvertFrom-Json
            function Get-ResourceValue([string] $Key) { $texts.$Key }
            {{function}}
            $catalog = Get-Content -LiteralPath $env:PODWIN_TEST_CATALOG -Raw -Encoding UTF8 | ConvertFrom-Json
            $starter = @($catalog.items | Where-Object { $_.id -ceq $env:PODWIN_TEST_STARTER })[0]
            [Console]::Out.Write(({{call}}))
            """;
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        start.Environment["PODWIN_TEST_RESOURCES"] = System.Text.Json.JsonSerializer.Serialize(
            resourceKeys.ToDictionary(key => key, key => LocalizationTests.English.GetString(key)));
        start.Environment["PODWIN_TEST_CATALOG"] = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Assets", "Catalog", "safe-starters.json");
        start.Environment["PODWIN_TEST_STARTER"] = starterId;
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        Assert.True(process.ExitCode == 0, await error);
        return await output;
    }

    // The review shows the environment of PostgreSQL as one block with a line for each value, and an element is looked for by its whole
    // name. The journey once looked for one line ("POSTGRES_PASSWORD: hidden"), an element that does not exist, and waited 30 seconds
    // for it. What the journey builds from the catalog is what the app shows, and the typed password is in neither.
    [Fact]
    public async Task PullAndRunScriptExpectsTheEnvironmentOfTheReviewAsTheOneBlockThatTheAppShows()
    {
        var strings = LocalizationTests.English;
        var postgres = ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Single(item => item.Id == "postgres-17");
        var model = RunFormFixtures.Create(new PodWin.Presentation.RunFormServices
        {
            Ports = new RunFormFixtures.FakePorts([]),
            Folders = new RunFormFixtures.FakeFolders(_ => RunFolderProblem.None),
            CurrentVolumeNames = () => []
        });
        var applied = model.ApplyStarter(postgres, []);
        Assert.True(applied.Applied, applied.Problem);
        const string typed = "typed-by-the-test";
        model.EnvironmentValues.Single(row => row.Name == "POSTGRES_PASSWORD").Value = typed;
        Assert.True(model.IsRunEnabled, model.ReviewHint);
        var review = PodWin.Presentation.ContainerRunConsentText.Review(strings, model.Plan!, afterPull: true);
        var shown = review.Fields.Single(field => field.Label == strings.GetString("ContainerRunFieldEnvironment")).Value;

        var built = await RunPullAndRunFunctionAsync(
            HarnessFunction(PullAndRunCode(), "Get-PullAndRunEnvironmentReviewText"), "Get-PullAndRunEnvironmentReviewText $starter",
            postgres.Id, "ContainerRunReviewEnvironmentHidden", "ContainerRunReviewEnvironmentVisible");

        Assert.Equal(3, shown.ReplaceLineEndings("\n").Split('\n').Length);
        Assert.Equal(shown.ReplaceLineEndings("\n"), built.ReplaceLineEndings("\n"));
        Assert.DoesNotContain(typed, shown, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainerRunReviewTexts @((Get-PullAndRunEnvironmentReviewText $postgres))", PullAndRunCode(), StringComparison.Ordinal);
    }

    // A failure saves the window as it was, except from the moment that the password is typed until a scan of the window finds it in no text
    // of UI Automation. The capture comes back right after that scan, so a failure of any wait that follows is captured.
    [Fact]
    public void PullAndRunScriptGivesTheFailureCaptureBackRightAfterTheScanThatFindsThePasswordNowhere()
    {
        var lines = PullAndRunCode().Split('\n').Select(line => line.Trim()).ToArray();
        var typed = Array.FindIndex(lines, line => line.StartsWith("Send-ContainerRunHiddenValue ", StringComparison.Ordinal));

        Assert.True(typed >= 0, "The journey never types the password.");
        Assert.Equal(1, lines.Count(line => line.StartsWith("Send-ContainerRunHiddenValue ", StringComparison.Ordinal)));
        var scan = Array.FindIndex(lines, typed, line => line.StartsWith("Assert-NoSecretInWindow $secret", StringComparison.Ordinal));
        Assert.True(scan > typed, "No scan of the window follows the typing.");
        Assert.Equal("Resume-FailureCapture", lines[scan + 1]);
        Assert.Equal(1, lines.Count(line => line == "Resume-FailureCapture"));
    }

    [Fact]
    public void PullAndRunScriptIsAPartWithItsByteOrderMarkAndCrlfLineEndings()
    {
        var bytes = File.ReadAllBytes(Path.Combine(SourceTree.Root(), pullAndRunScript));
        var text = System.Text.Encoding.UTF8.GetString(bytes);

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal(0, Regex.Count(text, @"(?<!\r)\n"));
        Assert.EndsWith("}\r\n", text, StringComparison.Ordinal);
    }
}
