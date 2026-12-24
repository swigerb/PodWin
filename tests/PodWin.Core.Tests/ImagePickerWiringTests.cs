using System.Reflection;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.Core.Catalog;
using PodWin.Core.Policy;
using PodWin.Core.Tests.Catalog;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// How the Pull image dialog is put together: what the app and the NativeSmoke build give it, what the page gets from the
// main view model, and what its source may and may not contain. The dialog's behavior is in ImagePickerViewModelTests.
[SupportedOSPlatform("windows")]
public sealed class ImagePickerWiringTests
{
    private static ImagePickerServices Services(ImageShortListsKeeper keeper, IWslPolicyRegistry? policy = null) => new(
        keeper,
        _ => Task.FromResult(ShippedSafeStartersCatalogTests.Shipped()),
        () => new WslPolicyReader(policy ?? new FakePolicyRegistry(_ => null)).Read(),
        RuntimeArchitecture.X64);

    [Fact]
    public async Task TheImagesPageMakesAPickerThatFillsInTheReferenceOfTheItsPullModelAndNothingElse()
    {
        var store = new FakeShortListsStore();
        var images = new ImagesViewModel(LocalizationTests.English, picker: Services(new ImageShortListsKeeper(store)));
        images.Pull.HasRunningOwner = true;

        using var picker = images.CreatePicker();
        await picker.LoadAsync(CancellationToken.None);
        picker.Choose(picker.Rows[0]);

        Assert.Equal(picker.Rows[0].Reference, images.Pull.Reference);
        Assert.False(images.Pull.IsPulling);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task APullThatFinishesThroughTheImagesPageIsRememberedInTheListsTheDialogShows()
    {
        var keeper = new ImageShortListsKeeper(new FakeShortListsStore());
        var images = new ImagesViewModel(LocalizationTests.English, picker: Services(keeper));
        images.Pull.HasRunningOwner = true;
        images.Pull.Reference = "alpine:latest";

        await images.Pull.RunAsync(new RuntimeSession(70, "PodWin"), (_, _) => Task.CompletedTask, CancellationToken.None);
        await keeper.WhenSavedAsync();
        using var picker = images.CreatePicker();
        await picker.LoadAsync(CancellationToken.None);
        picker.SelectPill(picker.Pills.Single(pill => pill.Id == "recent"));

        Assert.Equal(["alpine:latest"], picker.Rows.Select(row => row.Reference));
    }

    [Fact]
    public void AnImagesPageWithoutPickerServicesSaysSoInsteadOfOpeningAnEmptyDialog()
    {
        var images = new ImagesViewModel(LocalizationTests.English);

        Assert.Throws<InvalidOperationException>(() => images.CreatePicker());
    }

    // The picker offers the trial from the images that the page lists, whatever its search hides, and only while their identity is
    // usable and a trial is on for this PC. A picker that was not given the gate offers none.
    [Fact]
    public async Task TheImagesPageGivesThePickerItsOwnImagesAndWhetherATrialIsOn()
    {
        var alpine = new ImageSummary("sha256:" + new string('a', 64), "alpine", "latest", "8 MB");
        // An image whose ID is not a full digest has no identity to start a trial from, so the link never names it.
        var unusable = new ImageSummary("abc123", "alpine", "latest", "8 MB");
        var images = new ImagesViewModel(
            LocalizationTests.English, picker: Services(new ImageShortListsKeeper(new FakeShortListsStore()))) { CanRefresh = true };
        images.Apply([unusable, alpine], []);
        images.SearchText = "nothing matches this";
        Assert.Empty(images.Items);
        var trialOn = true;

        using var picker = images.CreatePicker(() => trialOn);
        await picker.LoadAsync(CancellationToken.None);
        var row = picker.Rows.Single(candidate => candidate.IdSuffix == "alpine-latest");

        Assert.True(row.ShowsTrial);
        var started = Assert.IsType<ImageListItem>(picker.TrialImageFor(row));
        Assert.Same(alpine, started.Image);
        Assert.True(images.CanUseIdentity(started.Image));

        using var withoutTheGate = images.CreatePicker();
        await withoutTheGate.LoadAsync(CancellationToken.None);
        Assert.All(withoutTheGate.Rows, candidate => Assert.False(candidate.ShowsTrial));

        trialOn = false;
        picker.Filter = "library/alpine:latest";
        Assert.False(picker.Rows.Single().ShowsTrial);

        trialOn = true;
        images.CanRefresh = false;
        picker.Filter = "alpine:latest";
        Assert.False(picker.Rows.Single().ShowsTrial);
        Assert.Null(picker.TrialImageFor(picker.Rows.Single()));
    }

    [Fact]
    public async Task TheMainViewModelGivesItsImagesPageTheServicesItWasBuiltWith()
    {
        var main = new MainViewModel(new WslcClient(new NeverRunnerForPickerTests()), NullLogger<MainViewModel>.Instance,
            LocalizationTests.English, new FakeRuntimePrerequisites(), imagePicker: Services(new ImageShortListsKeeper(new FakeShortListsStore())));

        using var picker = main.Images.CreatePicker();
        await picker.LoadAsync(CancellationToken.None);

        Assert.Equal(31, picker.Rows.Count);
    }

    [Fact]
    public async Task TheAppRegistersTheCatalogTheListsThePolicyAndThisPcWithoutTouchingAnythingOnOpening()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PodWinPickerWiring-" + Guid.NewGuid().ToString("N"));
        using var provider = new ServiceCollection()
            .AddImagePickerServices(new ChannelStoragePaths(directory, "", "", "", ""))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var services = provider.GetRequiredService<ImagePickerServices>();
        await services.Lists.LoadAsync(CancellationToken.None);

        Assert.IsType<JsonImageShortListsStore>(provider.GetRequiredService<IImageShortListsStore>());
        Assert.Same(provider.GetRequiredService<ImageShortListsKeeper>(), services.Lists);
        Assert.Equal(HostArchitecture.Current(), services.Host);
        Assert.Equal(ImageShortListsNotice.None, services.Lists.Notice);
        Assert.False(Directory.Exists(directory));
        Assert.EndsWith(Path.Combine("Assets", "Catalog", "safe-starters.json"), AppServices.SafeStartersCatalogPath, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Assets", "Catalog", "safe-starters.json")));
    }

    // Closing PodWin disposes the services of the app. A save of the lists that runs at that moment ends first, so what the person
    // just pinned or took back is in the file.
    [Fact]
    public async Task ClosingTheAppLetsARunningSaveOfTheListsEndBeforeTheServicesGo()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PodWinPickerClose-" + Guid.NewGuid().ToString("N"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new FakeShortListsStore
        {
            OnSave = async _ =>
            {
                started.TrySetResult();
                await release.Task;
            }
        };
        var collection = new ServiceCollection().AddImagePickerServices(new ChannelStoragePaths(directory, "", "", "", ""));
        // The last registration wins, so the app's own keeper gets a file whose save waits for the test.
        collection.AddSingleton<IImageShortListsStore>(store);
        var provider = collection.BuildServiceProvider();
        var pinning = provider.GetRequiredService<ImageShortListsKeeper>().PinAsync("alpine:latest", CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var closing = provider.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        release.SetResult();
        await closing.WaitAsync(TimeSpan.FromSeconds(10));
        await pinning.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal<string>(["alpine:latest"], Assert.Single(store.Saved).Pinned);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task NativeSmokeAnswersEverythingFromMemoryAndAnOrdinaryRunSeesWhatImagePullNeeds()
    {
        using var provider = NativeSmokeImagePicker
            .Register(new ServiceCollection(), ShippedCatalogPath(), [])
            .BuildServiceProvider();
        var services = provider.GetRequiredService<ImagePickerServices>();

        var catalog = await services.LoadCatalog(CancellationToken.None);
        await services.Lists.LoadAsync(CancellationToken.None);
        var policy = services.ReadPolicy();

        Assert.True(catalog.IsLoaded);
        Assert.Equal(ImageShortListsNotice.None, services.Lists.Notice);
        Assert.True(services.Lists.CanSave);
        Assert.Equal(HostArchitecture.Current(), services.Host);
        Assert.All(registries,
            registry => Assert.Equal(RegistryAccess.Allowed, policy.EvaluateRegistry(registry)));
    }

    [Fact]
    public async Task TheImagePickerScenarioStartsWithADamagedFileBlocksQuayAndIsAnArm64Pc()
    {
        using var provider = NativeSmokeImagePicker
            .Register(new ServiceCollection(), ShippedCatalogPath(), [NativeSmokeImagePicker.ScenarioArgument])
            .BuildServiceProvider();
        var services = provider.GetRequiredService<ImagePickerServices>();

        await services.Lists.LoadAsync(CancellationToken.None);
        await services.Lists.PinAsync("alpine:latest", CancellationToken.None);
        var policy = services.ReadPolicy();

        Assert.Equal(ImageShortListsNotice.Damaged, services.Lists.Notice);
        Assert.False(services.Lists.CanSave);
        Assert.Empty(services.Lists.Lists.Pinned);
        Assert.Equal(RuntimeArchitecture.Arm64, services.Host);
        Assert.Equal(RegistryAccess.Allowed, policy.EvaluateRegistry("mcr.microsoft.com"));
        Assert.Equal(RegistryAccess.Allowed, policy.EvaluateRegistry("docker.io"));
        Assert.Equal(RegistryAccess.Blocked, policy.EvaluateRegistry("quay.io"));

        await services.Lists.StartNewListAsync(CancellationToken.None);
        await services.Lists.PinAsync("alpine:latest", CancellationToken.None);
        await services.Lists.WhenSavedAsync();

        Assert.Equal(ImageShortListsNotice.None, services.Lists.Notice);
        Assert.Equal(["alpine:latest"], services.Lists.Lists.Pinned.ToArray());
    }

    [Fact]
    public void NothingThatTheDialogOrItsViewModelsUseCanReachTheNetworkOrTheRuntime()
    {
        var forbidden = new[]
        {
            "HttpClient", "HttpMessageHandler", "System.Net", "Process.Start", "ProcessStartInfo", "ICommandRunner", "CommandRunner",
            "WslcClient", "RegistryLookup", "Registry.GetValue", "Microsoft.Win32"
        };
        var files = new[]
        {
            @"src\PodWin.App\ImagePullDialog.xaml.cs", @"src\PodWin.App\ImagePullDialog.xaml",
            @"src\PodWin.Presentation\ImagePickerViewModel.cs", @"src\PodWin.Presentation\ImagePickerModels.cs",
            @"src\PodWin.Presentation\ImagePickerServices.cs", @"src\PodWin.Presentation\ImageShortListsKeeper.cs"
        };

        foreach (var file in files)
        {
            var source = SourceTree.Read(file);
            foreach (var word in forbidden)
                Assert.False(source.Contains(word, StringComparison.Ordinal), $"{file} mentions {word}");
        }
        var constructor = Assert.Single(typeof(ImagePickerViewModel).GetConstructors());
        Assert.All(constructor.GetParameters(), parameter =>
            Assert.DoesNotMatch("Http|Runner|Client|Registry", parameter.ParameterType.Name));
    }

    [Fact]
    public void OnlyTheProductionRegistrationReadsTheRealFilesAndTheRegistry()
    {
        var registration = SourceTree.Read(@"src\PodWin.App\AppServices.ImagePicker.cs").ReplaceLineEndings("\n");
        var smoke = registration[registration.IndexOf("#if PODWIN_UI_SMOKE", StringComparison.Ordinal)..registration.IndexOf("#else", StringComparison.Ordinal)];
        var production = registration[registration.IndexOf("#else", StringComparison.Ordinal)..registration.IndexOf("#endif", StringComparison.Ordinal)];

        Assert.Contains("NativeSmokeImagePicker.Register(", smoke, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonImageShortListsStore", smoke, StringComparison.Ordinal);
        Assert.DoesNotContain("WindowsPolicyRegistry", smoke, StringComparison.Ordinal);
        Assert.Contains("new JsonImageShortListsStore(storagePaths.SettingsDirectory)", production, StringComparison.Ordinal);
        Assert.Contains("new WslPolicyReader(new WindowsPolicyRegistry())", production, StringComparison.Ordinal);
        var smokeSource = SourceTree.Read(@"src\PodWin.App\NativeSmokeImagePicker.cs");
        Assert.DoesNotContain("JsonImageShortListsStore", smokeSource, StringComparison.Ordinal);
        Assert.DoesNotContain("WindowsPolicyRegistry", smokeSource, StringComparison.Ordinal);
        Assert.Contains("services.AddImagePickerServices(storagePaths);",
            SourceTree.Read(@"src\PodWin.App\AppServices.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSmokeFileIsInTheSmokeBuildOnlyAndTheGateKnowsTheRealAdaptersAndTheSmokeTypes()
    {
        var project = SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj");
        var start = project.IndexOf("<ItemGroup Condition=\"'$(Configuration)' != 'NativeSmoke'\">", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var notSmoke = project[start..project.IndexOf("</ItemGroup>", start, StringComparison.Ordinal)];
        var gate = SourceTree.Read(@"tools\Test-UiSmokePayload.ps1");

        Assert.Contains("<Compile Remove=\"NativeSmokeImagePicker.cs\" />", notSmoke, StringComparison.Ordinal);
        Assert.Contains("<Compile Remove=\"NativeSmokeRegistries.cs\" />", notSmoke, StringComparison.Ordinal);
        Assert.Contains("'NativeSmokeImagePicker'", gate, StringComparison.Ordinal);
        Assert.Contains("'NativeSmokeRegistries'", gate, StringComparison.Ordinal);
        Assert.Contains("'NativeSmokeSearchRegistry'", gate, StringComparison.Ordinal);
        Assert.Contains("'NativeSmokeDockerHub'", gate, StringComparison.Ordinal);
        Assert.Contains("'JsonImageShortListsStore'", gate, StringComparison.Ordinal);
        Assert.Contains("'WindowsPolicyRegistry'", gate, StringComparison.Ordinal);
        Assert.Contains("'RegistryLookups'", gate, StringComparison.Ordinal);
        Assert.Contains("'RegistryLookups'", SourceTree.Read(@"tools\Test-UiSmokePayloadGate.ps1"), StringComparison.Ordinal);
    }

    // The smoke build has no network code path: the registries that its dialog gets are fakes that answer from memory, and no
    // HTTP client and no real lookup is reachable from anything that the dialog is given. The app's graph is the control: the
    // same walk finds the HTTP client there, so the proof is not an empty search.
    [Fact]
    public void NoHttpClientIsInTheSmokeBuildsObjectGraphWhileTheAppsGraphHasOne()
    {
        using var smoke = NativeSmokeImagePicker
            .Register(new ServiceCollection(), ShippedCatalogPath(), [NativeSmokeImagePicker.ScenarioArgument])
            .BuildServiceProvider();
        var smokeServices = smoke.GetRequiredService<ImagePickerServices>();
        var smokeRegistries = Assert.IsType<ImageRegistries>(smokeServices.Registries!());

        Assert.NotNull(smokeServices.Registries);
        Assert.Null(FindInGraph(smokeRegistries, IsNetworkType));
        Assert.Null(FindInGraph(smokeServices with { Registries = null }, IsNetworkType));
        Assert.All(new object[] { smokeRegistries.Mcr, smokeRegistries.DockerHub, smokeRegistries.Quay },
            registry => Assert.StartsWith("PodWin.App.NativeSmoke", registry.GetType().FullName, StringComparison.Ordinal));

        var directory = Path.Combine(Path.GetTempPath(), "PodWinPickerGraph-" + Guid.NewGuid().ToString("N"));
        using var app = new ServiceCollection()
            .AddImagePickerServices(new ChannelStoragePaths(directory, "", "", "", ""))
            .BuildServiceProvider();
        var appRegistries = app.GetRequiredService<ImagePickerServices>().Registries!();

        Assert.NotNull(FindInGraph(appRegistries, IsNetworkType));
        Assert.False(Directory.Exists(directory));
    }

    private static bool IsNetworkType(Type type) =>
        type.Namespace is "System.Net.Http" ||
        type.Namespace is "PodWin.Core.RegistryLookup" && type.Name is "RegistryLookups" or "RegistryHttp";

    // Walks every field that can be reached from the root, through arrays and the targets of delegates, and names the first
    // object that the test rejects.
    private static string? FindInGraph(object root, Func<Type, bool> rejects)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<(object Value, string Path)>();
        queue.Enqueue((root, root.GetType().Name));
        while (queue.Count > 0 && seen.Count < 200_000)
        {
            var (value, path) = queue.Dequeue();
            var type = value.GetType();
            if (!type.IsValueType && !seen.Add(value))
                continue;
            if (rejects(type))
                return $"{path}: {type.FullName}";
            if (type.IsPrimitive || type.IsEnum || value is string or Type or MemberInfo or Assembly or Module)
                continue;
            if (value is Delegate { Target: { } target })
                queue.Enqueue((target, path + ".Target"));
            if (value is Array array)
            {
                foreach (var item in array)
                {
                    if (item is not null)
                        queue.Enqueue((item, path + "[]"));
                }
                continue;
            }
            for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
            {
                foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPointer || field.FieldType.IsByRefLike)
                        continue;
                    object? child;
                    try
                    {
                        child = field.GetValue(value);
                    }
                    catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or TargetException)
                    {
                        continue;
                    }
                    if (child is not null)
                        queue.Enqueue((child, $"{path}.{field.Name}"));
                }
            }
        }
        return null;
    }

    [Fact]
    public void TheLivePanelLivesInTheScrollingAreaAndEveryLookupStartsFromAButtonOrEnterInAFieldAndNeverFromTyping()
    {
        var dialog = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        var scroll = ById(dialog, "ImagePickerScroll");
        foreach (var id in new[]
                 {
                     "ImagePickerLiveQuery", "ImagePickerLiveSearch", "ImagePickerLiveCancel", "ImagePickerAllow", "ImagePickerNotNow",
                     "ImagePickerTakeBack", "ImagePickerRepositoryList", "ImagePickerTagList", "ImagePickerTagFilter", "ImagePickerExactTag",
                     "ImagePickerApplyFilter", "ImagePickerLookUpTag", "ImagePickerLiveBack", "ImagePickerRepositoriesMore", "ImagePickerTagsMore"
                 })
            Assert.Contains(scroll, ById(dialog, id).Ancestors());

        // A text box only writes its text into the picker, which starts nothing. A lookup starts from a click or from Enter.
        foreach (var (id, binding) in new[]
                 {
                     ("ImagePickerLiveQuery", "Picker.LiveQuery"), ("ImagePickerTagFilter", "Picker.TagFilter"), ("ImagePickerExactTag", "Picker.ExactTag")
                 })
            Assert.StartsWith($"{{x:Bind {binding}, Mode=TwoWay", (string?)ById(dialog, id).Attribute("Text"), StringComparison.Ordinal);
        var notice = ById(dialog, "ImagePickerFirstUse");
        var buttons = notice.Descendants().Where(element => element.Name.LocalName == "Button").ToArray();
        Assert.Equal(["ImagePickerNotNow", "ImagePickerAllow"], buttons.Select(button => (string?)button.Attribute("AutomationProperties.AutomationId")));

        // The keys are decided in ImagePickerKeyboard, where tests drive them. Every key handler of the dialog asks it, and none
        // reads the key on its own.
        var code = SourceTree.Read(@"src\PodWin.App\ImagePullDialog.xaml.cs").ReplaceLineEndings("\n");
        var handlers = Regex.Matches(code, @"private (?:async )?void (?<name>\w+_PreviewKeyDown)\(")
            .Select(match => match.Groups["name"].Value).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(
            [
                "Dialog_PreviewKeyDown", "ExactTag_PreviewKeyDown", "Filter_PreviewKeyDown", "LiveQuery_PreviewKeyDown",
                "Pills_PreviewKeyDown", "RepositoryList_PreviewKeyDown", "StarterList_PreviewKeyDown", "TagFilter_PreviewKeyDown",
                "TagList_PreviewKeyDown"
            ],
            handlers);
        Assert.All(handlers, name =>
        {
            var body = Body(code, $"void {name}(");
            Assert.Contains("ImagePickerKeyboard.", body, StringComparison.Ordinal);
            Assert.DoesNotContain("args.Key", body, StringComparison.Ordinal);
        });

        // A key that is held down is reported again and again. Every handler that does something for Enter or Space passes on
        // whether the report is a repeat, so that the decision can take it. Only the pills leave it out: the arrow keys walk.
        Assert.All(handlers.Where(name => name != "Pills_PreviewKeyDown"), name =>
            Assert.Contains("IsRepeat(args)", Body(code, $"void {name}("), StringComparison.Ordinal));
        Assert.Contains("args.KeyStatus.WasKeyDown", code, StringComparison.Ordinal);
        Assert.DoesNotContain("IsRepeat", Body(code, "private void Pills_PreviewKeyDown("), StringComparison.Ordinal);

        // The buttons are covered by one handler on the dialog, which is there while the dialog is open and gone after.
        var dialogKeys = Body(code, "private void Dialog_PreviewKeyDown(");
        Assert.Contains("ImagePickerKeyTarget.Button", dialogKeys, StringComparison.Ordinal);
        Assert.Contains("AddHandler(PreviewKeyDownEvent", Body(code, "private void AttachDialogKeys("), StringComparison.Ordinal);
        Assert.Contains("RemoveHandler(PreviewKeyDownEvent", Body(code, "private void DetachDialogKeys("), StringComparison.Ordinal);
        Assert.Contains("AttachDialogKeys();", Body(code, "private void Dialog_Opened("), StringComparison.Ordinal);
        Assert.Contains("DetachDialogKeys();", Body(code, "private void Detach()"), StringComparison.Ordinal);
    }

    // An InfoBar says its own words when it opens, so a notice that can open while the dialog is open would be said twice: once by
    // the InfoBar and once by the dialog. The one InfoBar that stays is open before the dialog shows and never changes.
    [Fact]
    public void NoNoticeThatCanOpenWhileTheDialogIsOpenIsAnInfoBar()
    {
        var dialog = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));

        var infoBars = dialog.Descendants().Where(element => element.Name.LocalName == "InfoBar").ToArray();

        Assert.Equal(["ImagePullUnavailable"], infoBars.Select(bar => (string?)bar.Attribute("AutomationProperties.AutomationId")));
        Assert.DoesNotContain(dialog.Descendants(), element => element.Attributes().Any(attribute => attribute.Name.LocalName.EndsWith("LiveSetting", StringComparison.Ordinal)));
    }

    // A name that a resource fixes for a control that shows a changing text hides that text from a screen reader, which reads the
    // name instead. A text box is different: its name is its label, and what it shows is its value.
    [Fact]
    public void NoControlThatShowsAChangingTextHasAFixedAccessibleName()
    {
        var dialog = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\Strings\en-US\Resources.resw")).Root!.Elements("data")
            .Select(data => (string)data.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        string[] shownTexts = ["Text", "Content", "Message", "Title"];
        string[] withChangingText = ["TextBlock", "Button", "InfoBar", "HyperlinkButton", "RadioButton"];

        var changing = dialog.Descendants()
            .Where(element => withChangingText.Contains(element.Name.LocalName))
            .Where(element => shownTexts.Any(name => ((string?)element.Attribute(name))?.StartsWith("{x:Bind", StringComparison.Ordinal) == true))
            .ToArray();

        Assert.NotEmpty(changing);
        Assert.All(changing, element =>
        {
            var uid = (string?)element.Attribute(xaml + "Uid");
            Assert.True(uid is null || !resources.Contains($"{uid}.AutomationProperties.Name"), $"{uid} fixes the name of a changing text.");
        });
    }

    // A name reaches a screen reader through an automation peer. A panel has none, so a name on a Grid, a StackPanel or a Border is
    // not heard. A group is named on the list or the control that holds it.
    [Fact]
    public void NoNameIsGivenToAPanelThatHasNoAutomationPeer()
    {
        var dialog = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\Strings\en-US\Resources.resw")).Root!.Elements("data")
            .Select(data => (string)data.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        string[] panels = ["Grid", "StackPanel", "Border", "Canvas", "RelativePanel", "WrapRow", "ItemsStackPanel"];

        var named = dialog.Descendants()
            .Where(element => panels.Contains(element.Name.LocalName))
            .Where(element => element.Attribute("AutomationProperties.Name") is not null ||
                (string?)element.Attribute(xaml + "Uid") is { } uid && resources.Contains($"{uid}.AutomationProperties.Name"))
            .Select(element => $"{element.Name.LocalName} {(string?)element.Attribute("AutomationProperties.AutomationId")}")
            .ToArray();

        Assert.Empty(named);
        // The group of pills is named: the name is in the resources, on the list.
        Assert.Contains("ImagePickerPills.AutomationProperties.Name", resources);
    }

    [Fact]
    public void TheDialogKeepsTheReviewLineAndTheButtonsOutsideTheScrollingAreaAndTheListInsideIt()
    {
        var dialog = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        var scroll = ById(dialog, "ImagePickerScroll");
        var review = ById(dialog, "ImagePickerReview");
        var body = dialog.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == "DialogBody");

        Assert.Contains(scroll, ById(dialog, "ImagePickerList").Ancestors());
        Assert.Contains(scroll, ById(dialog, "ImagePickerFilter").Ancestors());
        Assert.Contains(scroll, ById(dialog, "ImagePickerPills").Ancestors());
        Assert.Contains(scroll, ById(dialog, "ImagePullReference").Ancestors());
        Assert.DoesNotContain(scroll, review.Ancestors());
        Assert.DoesNotContain(review, scroll.Descendants());
        Assert.Equal("2", (string?)review.Attribute("Grid.Row"));
        Assert.Equal("1", (string?)scroll.Attribute("Grid.Row"));
        Assert.Equal(body, review.Parent);
        Assert.Equal("{x:Bind Picker.CanReview, Mode=OneWay}", (string?)dialog.Root!.Attribute("IsPrimaryButtonEnabled"));
        Assert.Equal("Close", (string?)dialog.Root.Attribute("DefaultButton"));
    }

    [Fact]
    public void ThePillsAreOneRadioGroupTheListChoosesOnClickOnlyAndEveryRowHasItsOwnPinButton()
    {
        var dialog = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        var pill = Assert.Single(dialog.Descendants("{http://schemas.microsoft.com/winfx/2006/xaml/presentation}RadioButton"),
            element => (string?)element.Attribute("GroupName") == "ImagePickerPills");
        var list = ById(dialog, "ImagePickerList");
        var pin = Assert.Single(dialog.Descendants("{http://schemas.microsoft.com/winfx/2006/xaml/presentation}Button"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") == "{x:Bind PinAutomationId}");

        Assert.Equal("{x:Bind AutomationId}", (string?)pill.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind PositionInSet, Mode=OneWay}", (string?)pill.Attribute("AutomationProperties.PositionInSet"));
        Assert.Equal("{x:Bind SizeOfSet, Mode=OneWay}", (string?)pill.Attribute("AutomationProperties.SizeOfSet"));
        Assert.Equal("Pill_Checked", (string?)pill.Attribute("Checked"));

        // The pills are one tab stop: the list is entered once, on the chosen pill, and the arrow keys walk the rest. The list is the
        // element with the group's name, because it has an automation peer, and the pills sit in it.
        var pills = ById(dialog, "ImagePickerPills");
        Assert.Equal("ItemsControl", pills.Name.LocalName);
        Assert.Equal("ImagePickerPills", (string?)pills.Attribute(xaml + "Uid"));
        Assert.Equal("Once", (string?)pills.Attribute("TabFocusNavigation"));
        Assert.Equal("False", (string?)pills.Attribute("IsTabStop"));
        Assert.Equal("{x:Bind IsSelected, Mode=OneWay}", (string?)pill.Attribute("IsTabStop"));
        Assert.Contains(pills, pill.Ancestors());
        Assert.Equal("Pills_PreviewKeyDown", (string?)pills.Attribute("PreviewKeyDown"));
        Assert.Equal("None", (string?)list.Attribute("SelectionMode"));
        Assert.Equal("True", (string?)list.Attribute("IsItemClickEnabled"));
        Assert.Equal("{x:Bind PinName, Mode=OneWay}", (string?)pin.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind PinName, Mode=OneWay}", (string?)pin.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("Pin_Click", (string?)pin.Attribute("Click"));
        Assert.Empty(dialog.Descendants("{http://schemas.microsoft.com/winfx/2006/xaml/presentation}ToggleButton"));
        Assert.Contains(list, pin.Ancestors());
    }

    // The link under a starter is a button of its own in the row: a click on the row only chooses it. The link closes the dialog and
    // names the image of this PC, and the page starts the trial from it after the dialog is gone. Nothing is pulled from it.
    [Fact]
    public void TheTrialLinkUnderAStarterClosesTheDialogAndLeavesTheTrialAndEveryPullToThePage()
    {
        var dialog = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        var link = Assert.Single(dialog.Descendants("{http://schemas.microsoft.com/winfx/2006/xaml/presentation}Button"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") == "{x:Bind TrialAutomationId}");
        var notice = Assert.Single(dialog.Descendants("{http://schemas.microsoft.com/winfx/2006/xaml/presentation}TextBlock"),
            element => (string?)element.Attribute("Text") == "{x:Bind TrialNotice, Mode=OneWay}");

        Assert.Contains(ById(dialog, "ImagePickerList"), link.Ancestors());
        Assert.Equal("ImagePickerTryInSandbox", (string?)link.Attribute(xaml + "Uid"));
        Assert.Equal("TryInSandbox_Click", (string?)link.Attribute("Click"));
        Assert.Equal("{x:Bind}", (string?)link.Attribute("Tag"));
        Assert.Equal("{x:Bind ShowsTrial, Mode=OneWay}", (string?)link.Attribute("Visibility"));
        Assert.Equal("{x:Bind TrialName, Mode=OneWay}", (string?)link.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind ShowsTrialNotice, Mode=OneWay}", (string?)notice.Attribute("Visibility"));

        var code = SourceTree.Read(@"src\PodWin.App\ImagePullDialog.xaml.cs").ReplaceLineEndings("\n");
        var click = Body(code, "private void TryInSandbox_Click(");
        Assert.Contains("Picker.TrialImageFor(row) is not { } image", click, StringComparison.Ordinal);
        Assert.Contains("TrialRequested = image;", click, StringComparison.Ordinal);
        Assert.Contains("Accepted = false;", click, StringComparison.Ordinal);
        Assert.Contains("Hide();", click, StringComparison.Ordinal);
        Assert.DoesNotContain("PullImage", click, StringComparison.Ordinal);

        var page = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs").ReplaceLineEndings("\n");
        var pull = Body(page, "private async void Pull_Click(");
        var branch = pull[pull.IndexOf("dialog is { TrialRequested:", StringComparison.Ordinal)..];
        branch = branch[..(branch.IndexOf("return;", StringComparison.Ordinal) + "return;".Length)];
        Assert.Contains("HumanSandboxTrialQualification.IsQualified(pages.HumanSandboxTrialAvailability)", pull, StringComparison.Ordinal);
        Assert.Contains("ViewModel.CreatePicker(", pull, StringComparison.Ordinal);
        Assert.True(pull.IndexOf("dialog is { Accepted: true }", StringComparison.Ordinal) <
            pull.IndexOf("dialog is { TrialRequested:", StringComparison.Ordinal));
        Assert.Contains("ViewModel.CanUseIdentity(trialImage.Image)", branch, StringComparison.Ordinal);
        Assert.Contains("await StartTrialAsync(trialImage);", branch, StringComparison.Ordinal);
        Assert.DoesNotContain("PullImageAsync", branch, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(pull, "PullImageAsync", RegexOptions.CultureInvariant));
        // The menu of the row and the link in the dialog start the same trial the same way.
        Assert.Contains("await StartTrialAsync(row);", Body(page, "private async void TryInSandbox_Click("), StringComparison.Ordinal);
        var start = Body(page, "private async Task StartTrialAsync(");
        Assert.Contains("trialResult.RefreshAsync(", start, StringComparison.Ordinal);
        Assert.Contains("trialResult.IsRunning", start, StringComparison.Ordinal);
        Assert.Contains("trialEntryPoint.TryRunAsync(() => TryInSandboxAsync(row))", start, StringComparison.Ordinal);
    }

    // The window and the text size change while the dialog is open, so the dialog fits its body again each time. How much it
    // fits is decided in DialogBodyLayout, where tests drive it. A pull is dispatched solely by the page, after the review.
    [Fact]
    public void TheDialogFitsItsBodyAgainWhenTheWindowOrTheTextSizeChangesAndNeverStartsAPull()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ImagePullDialog.xaml.cs").ReplaceLineEndings("\n");
        var fit = Body(code, "internal void FitToWindow()");
        var click = Body(code, "private void Dialog_PrimaryButtonClick(");

        Assert.Contains("DialogBodyLayout.Fit(", fit, StringComparison.Ordinal);
        Assert.DoesNotContain("DialogBodyLayout.Bounds(", fit, StringComparison.Ordinal);
        Assert.Contains("XamlRoot_Changed", code, StringComparison.Ordinal);
        Assert.Contains("TextScaleFactorChanged += TextScaleFactor_Changed", code, StringComparison.Ordinal);
        Assert.DoesNotContain("PullImage", click, StringComparison.Ordinal);
        Assert.DoesNotContain("RunAsync", code, StringComparison.Ordinal);
    }

    // The one short note about the chosen image has two places and one text: under the reference in the line above the buttons, and at
    // the top of the scrolling area for a window that leaves the list less than one whole row. Code shows one of them, so both start
    // collapsed, and the digest and the sentence in full are in neither: they are in the review.
    [Fact]
    public void TheShortNoticeHasTwoPlacesBoundToTheSameTextAndCodeShowsOneOfThem()
    {
        var dialog = XDocument.Load(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        var line = ById(dialog, "ImagePickerNotice");
        var list = ById(dialog, "ImagePickerNoticeInList");
        var review = ById(dialog, "ImagePickerReview");
        var scroll = ById(dialog, "ImagePickerScroll");

        Assert.Contains(review, line.Ancestors());
        Assert.DoesNotContain(scroll, line.Ancestors());
        Assert.Contains(scroll, list.Ancestors());
        Assert.DoesNotContain(review, list.Ancestors());
        Assert.Equal("NoticeLine", (string?)line.Attribute(xaml + "Name"));
        Assert.Equal("NoticeInList", (string?)list.Attribute(xaml + "Name"));
        foreach (var notice in new[] { line, list })
        {
            Assert.Equal("{x:Bind Picker.ReviewNotice, Mode=OneWay}", (string?)notice.Attribute("Text"));
            Assert.Equal("Collapsed", (string?)notice.Attribute("Visibility"));
            Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)notice.Attribute("Style"));
        }
        // Nothing else in the dialog says the sentence or the digest.
        var source = File.ReadAllText(Path.Combine(SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        Assert.DoesNotContain("ReviewNotices", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Digest", source, StringComparison.Ordinal);
    }

    // Where the note goes is decided from what is on screen after the layout pass that changed a height, and the pass runs only while the
    // window is open and the dialog is in it.
    [Fact]
    public void TheDialogPlacesTheNoticeFromWhatIsOnScreenAfterEachLayoutAndNotWhileTheWindowCloses()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ImagePullDialog.xaml.cs").ReplaceLineEndings("\n");
        var place = Body(code, "private void PlaceNotice()");
        var queue = Body(code, "private void QueueNoticePlacement()");

        Assert.Contains("DialogBodyLayout.PlaceNotice(noticePlace, ContentScroll.ActualHeight, space, WholeRowHeight())", place, StringComparison.Ordinal);
        Assert.Contains("DispatcherQueuePriority.Low", queue, StringComparison.Ordinal);
        Assert.Contains("AppShutdown.Run(DialogBody, PlaceNotice)", queue, StringComparison.Ordinal);
        Assert.Contains(
            "NoticeLayoutElements() => [ContentScroll, NoticeLine, NoticeInList, StarterList, RepositoryList, TagList];",
            code,
            StringComparison.Ordinal);
        Assert.Contains("element.SizeChanged += NoticeLayout_SizeChanged", Body(code, "private void AttachNoticeLayout()"), StringComparison.Ordinal);
        Assert.Contains("element.SizeChanged -= NoticeLayout_SizeChanged", Body(code, "private void DetachNoticeLayout()"), StringComparison.Ordinal);
        Assert.Contains("DetachNoticeLayout();", Body(code, "private void Detach()"), StringComparison.Ordinal);
        Assert.Contains("AttachNoticeLayout();", Body(code, "private void Dialog_Opened("), StringComparison.Ordinal);
        Assert.Contains("case nameof(ImagePickerViewModel.ReviewNotice):", code, StringComparison.Ordinal);
    }

    // The first focus is handed on from From to the box that the person starts in. A dialog that opens without that box, because no
    // session runs yet, tells the first focus so when it opens, so a later move to From is not taken for the dialog's own.
    [Fact]
    public void TheDialogTellsTheFirstFocusWhenItOpensWhetherThereIsAControlToStartIn()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ImagePullDialog.xaml.cs").ReplaceLineEndings("\n");

        Assert.Contains(
            "firstFocus.Opened(hasControlToStartIn: FirstControl() is not null);", Body(code, "private void Dialog_Opened("), StringComparison.Ordinal);
    }

    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] registries = ["mcr.microsoft.com", "docker.io", "quay.io"];

    private static XElement ById(XDocument document, string automationId) =>
        document.Descendants().Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);

    private static string ShippedCatalogPath() =>
        Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Assets", "Catalog", "safe-starters.json");

    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[open..(index + 1)];
        }
        throw new InvalidOperationException(signature);
    }

    private sealed class NeverRunnerForPickerTests : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The picker makes no runtime call.");
    }
}
