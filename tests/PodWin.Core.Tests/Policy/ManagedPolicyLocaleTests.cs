using System.Xml.Linq;
using PodWin.App;
using PodWin.Core.Policy;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Policy;

/// <summary>
/// What a person reads on a managed PC, in each of the five languages. The policy messages and the section are written
/// for people, so each language has to say the same plain things and none may suggest a way around the policy.
/// </summary>
public sealed class ManagedPolicyLocaleTests
{
    private const int containersBlocked = unchecked((int)0x8004060C);
    private const int registryBlocked = unchecked((int)0x8004060D);

    // The display name of "Allow WSL container" in the ADML file of each language (microsoft/WSL, intune/<locale>/WSL.adml).
    public static TheoryData<string, string, string> Locales => new()
    {
        { "en-US", "Allow WSL container", "administrator" },
        { "de-DE", "WSL-Container zulassen", "Administrator" },
        { "es-ES", "Permitir contenedor WSL", "administrador" },
        { "fr-FR", "Autoriser le conteneur WSL", "administrateur" },
        { "ja-JP", "WSL コンテナーを許可する", "管理者" }
    };

    // Words that suggest a way around the policy, in the language of each file. The words of each stem are enough.
    private static readonly Dictionary<string, string[]> waysAround = new()
    {
        ["en-US"] = ["bypass", "circumvent", "work around", "workaround", "override"],
        ["de-DE"] = ["umgehen", "umgehung", "überschreib", "workaround"],
        ["es-ES"] = ["eludir", "sortear", "omitir", "puentear"],
        ["fr-FR"] = ["contourn", "outrepass", "passer outre"],
        ["ja-JP"] = ["回避", "迂回", "バイパス", "上書き"]
    };

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string?)element.Element("value") ?? "");

    private static ResourceStrings Strings(string locale)
    {
        var values = Resources(locale);
        return new ResourceStrings(key => values.GetValueOrDefault(key, ""));
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void TheFourStatesHaveFourDifferentWordsInEveryLanguage(string locale, string policyName, string administrator)
    {
        Assert.NotEmpty(policyName);
        Assert.NotEmpty(administrator);
        var strings = Strings(locale);

        var words = new[] { WslPolicyState.Allowed, WslPolicyState.Blocked, WslPolicyState.NotConfigured, WslPolicyState.CouldNotRead }
            .Select(state => ManagedPolicyText.State(strings, state))
            .ToArray();

        Assert.Equal(4, words.Distinct(StringComparer.CurrentCultureIgnoreCase).Count());
        Assert.All(words, word => Assert.False(string.IsNullOrWhiteSpace(word)));
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public async Task BothPolicyRefusalsSayPlainlyWhatToDoOnEverySurfaceInEveryLanguage(
        string locale, string policyName, string administrator)
    {
        Assert.NotEmpty(policyName);
        var strings = Strings(locale);
        var containers = strings.GetString("WslcFailureContainersBlocked");
        var registry = strings.GetString("WslcFailureRegistryBlocked");

        Assert.NotEqual(containers, registry);
        foreach (var (hresult, expected) in new[] { (containersBlocked, containers), (registryBlocked, registry) })
        {
            Assert.Contains(administrator, expected, StringComparison.Ordinal);

            var outcome = new OutcomeBannerViewModel(strings);
            await new ImagePullViewModel(strings, outcome).RunAsync(new(70, "PodWin"),
                (_, _) => Task.FromException(new ImagePullException(hresult)), CancellationToken.None);
            AssertPlain(outcome.Message);
            Assert.Equal(OutcomeSeverity.Error, outcome.Severity);
            Assert.False(outcome.OffersRefresh);

            AssertPlain(OperationErrorBoundary.OperationFailureNotice(new ImagePullException(hresult), strings).Message);

            var run = ContainerRunOutcomePresenter.Report(strings, new(
                OrdinaryContainerRunOutcome.CreatedStartFailed, OrdinaryContainerRunFailure.Unclassified, "abc123", null, hresult));
            Assert.Contains(expected, run.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("0x", run.Detail, StringComparison.OrdinalIgnoreCase);

            void AssertPlain(string message)
            {
                Assert.Equal(expected, message);
                Assert.DoesNotContain("0x", message, StringComparison.OrdinalIgnoreCase);
            }
        }

        // WSLc's CLI names the same refusal by its code name, and discovery says it in the language of the person.
        var notice = DiscoveryNotice.FromFailure(strings,
            new WslcCommandException(1, "Error code: WSLC_E_CONTAINER_DISABLED"));
        Assert.Equal(containers, notice.Message);
        Assert.Equal(strings.GetString("DiscoveryNoticeContainersBlockedTitle"), notice.Title);
        Assert.True(notice.ContainersRefused);
        Assert.DoesNotContain("0x", notice.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void TheSetupMessageNamesThePolicyTheAdministratorAndTheButtonInEveryLanguage(
        string locale, string policyName, string administrator)
    {
        var resources = Resources(locale);
        var message = resources["ManagedSetupContainersBlocked"];

        Assert.Contains(policyName, message, StringComparison.Ordinal);
        Assert.Contains(administrator, message, StringComparison.Ordinal);
        Assert.Contains(resources["PrerequisiteCheckAgain.Content"], message, StringComparison.Ordinal);
        Assert.Contains("WSL", message, StringComparison.Ordinal);
        Assert.Contains("PodWin", message, StringComparison.Ordinal);
        // The card says this text and no other one, and it is in the language of the person.
        var notice = new ManagedSetupNotice(new ManagedPolicy(ManagedPolicy.NothingSet), Strings(locale));
        Assert.Equal(message, notice.Message);
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void TheNameOfEachManagedButtonContainsItsVisibleLabelInEveryLanguage(
        string locale, string policyName, string administrator)
    {
        Assert.NotEmpty(policyName);
        Assert.NotEmpty(administrator);
        var resources = Resources(locale);

        // WCAG 2.5.3: the contract test of the names reads English only, and these two names are not in its form. A name
        // contains its label as whole words, and Japanese has no spaces between words, so there the characters count.
        foreach (var (label, name) in new[]
                 {
                     ("ManagedPolicyRefresh", "ManagedPolicyRefreshName"),
                     ("ManagedPolicyCopyList", "ManagedPolicyCopyListName")
                 })
            Assert.True(
                locale == "ja-JP"
                    ? Squash(resources[name]).Contains(Squash(resources[label]), StringComparison.Ordinal)
                    : LabelInNameContractTests.Normalize(resources[name]).Contains(
                        LabelInNameContractTests.Normalize(resources[label]), StringComparison.Ordinal),
                $"{locale}: the name '{resources[name]}' lacks the visible label '{resources[label]}'.");
    }

    private static string Squash(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    [Theory]
    [MemberData(nameof(Locales))]
    public async Task EverySurfaceThatMeetsTheRefusalWhileConnectedSaysItInTheLanguageOfThePerson(
        string locale, string policyName, string administrator)
    {
        Assert.NotEmpty(policyName);
        var strings = Strings(locale);
        var expected = strings.GetString("WslcFailureContainersBlocked");
        Assert.Contains(administrator, expected, StringComparison.Ordinal);

        // The banners of the page actions: the four container actions, two image actions, and the volume and network
        // actions: delete, create, connect and disconnect.
        var banners = new List<OutcomePresentation>();
        foreach (var action in Enum.GetValues<ContainerMutationAction>())
            banners.Add(await (await RefusedPc.OpenAsync(strings)).ContainerAsync(action));
        banners.Add(await (await RefusedPc.OpenAsync(strings)).ImageAsync(prune: false));
        banners.Add(await (await RefusedPc.OpenAsync(strings)).ImageAsync(prune: true));
        banners.Add(await (await RefusedPc.OpenAsync(strings)).VolumeAsync());
        banners.Add(await (await RefusedPc.OpenAsync(strings)).NetworkAsync());
        banners.Add(await (await RefusedPc.OpenAsync(strings)).VolumeCreateAsync());
        banners.Add(await (await RefusedPc.OpenAsync(strings)).NetworkCreateAsync());
        foreach (var action in Enum.GetValues<NetworkAttachmentAction>())
            banners.Add(await (await RefusedPc.OpenAsync(strings)).NetworkAttachmentAsync(action));

        Assert.Equal(12, banners.Count);
        Assert.All(banners, banner =>
        {
            Assert.Equal(expected, banner.Message);
            Assert.Equal(OutcomeSeverity.Error, banner.Severity);
            Assert.False(banner.OffersRefresh);
            Assert.False(string.IsNullOrWhiteSpace(banner.Title));
            Assert.NotEqual(strings.GetString("OutcomeUnknownTitle"), banner.Title);
            Assert.DoesNotContain(strings.GetString("OutcomeRefreshNeeded"), banner.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("0x", banner.Message, StringComparison.OrdinalIgnoreCase);
        });

        // The dialogs that read, the Networks page, and the streams of the resource usage, once and as a live run.
        var dialogs = new[]
        {
            await (await RefusedPc.OpenAsync(strings)).ContainerDetailsAsync(),
            await (await RefusedPc.OpenAsync(strings)).ImageDetailsAsync(),
            await (await RefusedPc.OpenAsync(strings)).VolumeDetailsAsync(),
            await (await RefusedPc.OpenAsync(strings)).LogsAsync(),
            await (await RefusedPc.OpenAsync(strings)).NetworkReadAsync(),
            await (await RefusedPc.OpenAsync(strings)).UsageAsync(),
            (await RefusedPc.OpenAsync(strings)).LiveUsage()
        };
        Assert.All(dialogs, line => Assert.Equal(expected, line));

        // Open shell reads the container before its review, just before its request, and after a failed start.
        var shells = new[]
        {
            await (await RefusedPc.OpenAsync(strings)).OpenShellAsync(goodReads: 0, startFails: false),
            await (await RefusedPc.OpenAsync(strings)).OpenShellAsync(goodReads: 1, startFails: false),
            await (await RefusedPc.OpenAsync(strings)).OpenShellAsync(goodReads: 2, startFails: true)
        };
        Assert.All(shells, shell =>
        {
            Assert.Equal(expected, shell.Banner.Message);
            Assert.Equal(OutcomeSeverity.Error, shell.Banner.Severity);
            Assert.False(shell.Banner.OffersRefresh);
            Assert.NotEqual(strings.GetString("OutcomeUnknownTitle"), shell.Banner.Title);
        });

        // Pull & run ends in one banner that holds the reason of a refused run.
        Assert.Contains(expected, RefusedPc.PullAndRunBannerOfARefusedRun(strings).Detail, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void NoLanguageShowsARegistryPathOrSuggestsEditingThePolicy(string locale, string policyName, string administrator)
    {
        Assert.NotEmpty(policyName);
        Assert.NotEmpty(administrator);
        var resources = Resources(locale);
        var keys = resources.Keys.Where(key =>
            key.StartsWith("ManagedPolicy", StringComparison.Ordinal) || key.StartsWith("ManagedSetup", StringComparison.Ordinal) ||
            key.StartsWith("EnvironmentDiagnosticsPolicy", StringComparison.Ordinal) ||
            key is "WslcFailureContainersBlocked" or "WslcFailureRegistryBlocked").ToArray();

        Assert.True(keys.Length >= 30, "The policy texts were not found.");
        foreach (var key in keys)
        {
            foreach (var forbidden in new[] { "regedit", "gpedit", "gpupdate", "HKLM", @"Software\Policies", "AllowWSLContainer", "PowerShell", "Intune" })
                Assert.DoesNotContain(forbidden, resources[key], StringComparison.OrdinalIgnoreCase);
            // A way around the policy, in the words of the language of the file.
            foreach (var word in waysAround[locale])
                Assert.DoesNotContain(word, resources[key], StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task AReferenceThatPodWinAllowsButWslcRefusesEndsInWslcsRefusalAndIsNotRemembered()
    {
        var registry = new FakePolicyRegistry().Key(WslPolicyReader.RegistryAllowlistKeyName, FakePolicyRegistry.Text("1", "docker.io"));
        var fixture = await PickerFixture.OpenAsync(policyRegistry: registry);
        fixture.Pull.Reference = "docker.io/library/nginx:alpine";
        Assert.True(fixture.Picker.CanReview);

        await fixture.Pull.RunAsync(new(70, "PodWin"),
            (_, _) => Task.FromException(new ImagePullException(registryBlocked)), CancellationToken.None);
        await fixture.Keeper.WhenSavedAsync();

        Assert.Equal(OutcomeSeverity.Error, fixture.Outcome.Severity);
        Assert.Equal(fixture.Strings.GetString("WslcFailureRegistryBlocked"), fixture.Outcome.Message);
        Assert.Empty(fixture.Keeper.Lists.Recent);
        Assert.Empty(fixture.Store.Saved);
    }

    [Fact]
    public async Task APolicyThatCouldNotBeReadDisablesNoRegistrySoWslcDecides()
    {
        var registry = new FakePolicyRegistry().Fails(WslPolicyReader.RegistryAllowlistKeyName, new UnauthorizedAccessException());
        var fixture = await PickerFixture.OpenAsync(policyRegistry: registry);
        fixture.Pull.Reference = "quay.io/prometheus/prometheus:latest";

        Assert.True(fixture.Picker.CanReview);
        Assert.Equal("", fixture.Picker.ReviewReason);
    }
}
