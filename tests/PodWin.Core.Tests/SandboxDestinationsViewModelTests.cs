using System.Globalization;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;
using Xunit;

namespace PodWin.Core.Tests;

public sealed class SandboxDestinationsViewModelTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(false, false)]
    public async Task AddRequiresConsentForTheExactProposal(bool? result, bool saves)
    {
        var h = await Harness.Create();
        if (result.HasValue) h.Confirmation.Result = result.Value;
        h.Vm.AttachConfirmation(result.HasValue ? h.Confirmation : null);
        h.Vm.Input = "example.com";
        await h.Vm.AddAsync(CancellationToken.None);
        Assert.Equal(saves ? 1 : 0, h.Store.Saves.Count);
        Assert.Equal("Nothing was added.", h.Vm.Status);
    }

    [Fact]
    public async Task DifferentEqualProposalThrowsBeforeSave()
    {
        var h = await Harness.Create();
        var proposal = new DestinationProposal("example.com",
            SandboxDestinationText.AddConsent(h.Strings, "example.com"));
        var equal = proposal with { };

        Assert.Equal(proposal, equal);
        Assert.NotSame(proposal, equal);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            h.Vm.SaveConfirmedAsync(proposal, equal, CancellationToken.None));
        Assert.Empty(h.Store.Saves);
    }

    [Theory]
    [MemberData(nameof(Classifications))]
    public async Task InputClassification(string input, string expected)
    {
        var h = await Harness.Create(hosts:
            input == "covered.example.com" ? ["*.example.com"] :
            input == "pypi.org" ? ["pypi.org"] :
            input == "full.example" ? Enumerable.Range(0, 64).Select(i => $"h{i}.example.com").ToArray() : []);
        Task? blockedSave = null;
        TaskCompletionSource? gate = null;
        if (input == "busy.example")
        {
            gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            h.Store.SaveGate = gate;
            blockedSave = h.Settings.SetAppearanceAsync(Appearance.Dark, CancellationToken.None);
            while (!h.Settings.IsSaving) await Task.Yield();
        }
        h.Confirmation.Result = true;
        h.Vm.AttachConfirmation(h.Confirmation);
        h.Vm.Input = input;
        await h.Vm.AddAsync(CancellationToken.None);
        gate?.SetResult();
        if (blockedSave is not null) await blockedSave;
        if (input == "busy.example") h.Store.Saves.Clear();
        var expectedText = expected switch
        {
            "SandboxDestinationErrorDuplicate" => string.Format(CultureInfo.CurrentCulture,
                h.Strings.GetString(expected), input.Trim()),
            "SandboxDestinationErrorFull" => string.Format(CultureInfo.CurrentCulture,
                h.Strings.GetString(expected), NetworkPolicy.MaxAllowedHosts),
            _ => h.Strings.GetString(expected),
        };
        Assert.Equal(expectedText, h.Vm.InputError);
        Assert.Empty(h.Confirmation.Calls);
        Assert.Empty(h.Store.Saves);
    }

    public static TheoryData<string, string> Classifications => new()
    {
        { " ", "SandboxDestinationErrorEmpty" },
        { "https://example.com/path", "SandboxDestinationErrorUrl" },
        { "example.com?x=1", "SandboxDestinationErrorUrl" },
        { "example.com#fragment", "SandboxDestinationErrorUrl" },
        { "user@example.com", "SandboxDestinationErrorUrl" },
        { "127.0.0.1", "SandboxDestinationErrorIpAddress" },
        { "[::1]", "SandboxDestinationErrorIpAddress" },
        { "example.com:443", "SandboxDestinationErrorPort" },
        { "münich.example", "SandboxDestinationErrorNonAscii" },
        { "*.com", "SandboxDestinationErrorWildcard" },
        { "foo.*.example.com", "SandboxDestinationErrorWildcard" },
        { "*.*.example.com", "SandboxDestinationErrorWildcard" },
        { "localhost", "SandboxDestinationErrorInvalid" },
        { "pypi.org", "SandboxDestinationErrorDuplicate" },
        { "covered.example.com", "SandboxDestinationErrorDuplicate" },
        { "full.example", "SandboxDestinationErrorFull" },
        { "busy.example", "SandboxDestinationErrorBusy" },
    };

    [Theory]
    [InlineData("example.com", false)]
    [InlineData("*.example.com", true)]
    public void ConsentContentIsExact(string entry, bool wildcard)
    {
        var h = Harness.ResourceHarness();
        var content = SandboxDestinationText.AddConsent(h.Strings, entry);
        var subject = wildcard ? "example.com" : entry;
        Assert.Equal(string.Format(CultureInfo.CurrentCulture,
            h.Strings.GetString(wildcard
                ? "SandboxDestinationAddWildcardTitle" : "SandboxDestinationAddTitle"), subject),
            content.Title);
        Assert.Collection(content.Fields,
            field => Assert.Equal(h.Strings.GetString("SandboxDestinationFieldDestination"), field.Label),
            field => Assert.Equal(h.Strings.GetString("SandboxDestinationFieldMatches"), field.Label),
            field => Assert.Equal(h.Strings.GetString("SandboxDestinationFieldProtocol"), field.Label),
            field => Assert.Equal(h.Strings.GetString("SandboxDestinationFieldAppliesTo"), field.Label));
        Assert.Equal(entry, content.Fields[0].Value);
        Assert.True(content.Fields[0].Monospace);
        Assert.Equal(wildcard
            ? string.Format(CultureInfo.CurrentCulture,
                h.Strings.GetString("SandboxDestinationValueWildcard"), subject)
            : h.Strings.GetString("SandboxDestinationValueExact"), content.Fields[1].Value);
        var explanation = h.Strings.GetString("SandboxDestinationAddExplanation");
        if (wildcard)
            explanation += "\n\n" + string.Format(CultureInfo.CurrentCulture,
                h.Strings.GetString("SandboxDestinationWildcardWarning"), subject);
        Assert.Equal(explanation, content.Explanation);
        Assert.Equal(h.Strings.GetString(wildcard
            ? "SandboxDestinationAddWildcardPrimary" : "SandboxDestinationAddPrimary"), content.PrimaryButton);
        Assert.Equal(h.Strings.GetString("AgentSandboxConsentCancel"), content.CloseButton);
    }

    [Fact]
    public void ConsentEnglishWordingIsExact()
    {
        var content = SandboxDestinationText.AddConsent(
            LocalizationTests.English, "*.example.com");

        Assert.Equal("Allow agent sandboxes to reach every subdomain of example.com?",
            content.Title);
        Assert.Equal(
        [
            "Destination|*.example.com|True",
            "Matches|Any host name that ends in .example.com, at any depth, but not example.com itself|False",
            "Protocol and port|HTTPS (TLS) on port 443 only|False",
            "Applies to|Agent sandboxes created after you allow it|False",
        ], content.Fields.Select(field => $"{field.Label}|{field.Value}|{field.Monospace}").ToArray());
        Assert.Equal("Programs in those sandboxes will be able to exchange data with this destination through PodWin. PodWin checks the host name and the TLS server name, looks the name up on this PC, and refuses private, loopback, and other non-public addresses. Anything a sandbox can read could be sent there. Agents can't add destinations; only you can.\n\nA wildcard also allows host names you haven't seen, including names created later by whoever controls example.com. PodWin doesn't check whether example.com is a shared suffix such as co.uk. Allow it only if you trust everyone who can publish under that domain.",
            content.Explanation);
        Assert.Equal("Allow wildcard", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
    }

    [Fact]
    public async Task RemoveSavesWithoutDialogAndKeepsOrder()
    {
        var h = await Harness.Create(hosts: ["first.example", "middle.example", "last.example"]);
        h.Vm.Refresh();
        await h.Vm.RemoveAsync("middle.example", CancellationToken.None);
        Assert.Empty(h.Confirmation.Calls);
        Assert.Single(h.Store.Saves);
        Assert.Equal(["first.example", "last.example"],
            h.Store.Saves[0].AgentSandboxes!.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(["first.example", "last.example"], h.Vm.Items.Select(item => item.Entry).ToArray());
    }

    [Fact]
    public async Task ConcurrentAddSeesFreshList()
    {
        var h = await Harness.Create();
        h.Vm.Input = "example.com";
        h.Confirmation.OnConfirm = async () =>
        {
            Assert.True(await h.Settings.SetAgentSandboxNetworkPolicyAsync(
                new NetworkPolicy(["example.com"]), CancellationToken.None));
        };
        h.Vm.AttachConfirmation(h.Confirmation);

        await h.Vm.AddAsync(CancellationToken.None);

        Assert.Single(h.Store.Saves);
        Assert.Equal("example.com is already allowed.", h.Vm.Status);
        Assert.Empty(h.Vm.InputError);
        Assert.Equal(["example.com"], h.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
    }

    [Fact]
    public async Task ReporterGetsOnlyDestinationAdded()
    {
        var h = await Harness.Create(reporter: new RecordingReporter());
        h.Vm.AttachConfirmation(h.Confirmation);
        h.Vm.Input = "example.com";
        h.Confirmation.Result = false;
        await h.Vm.AddAsync(CancellationToken.None);
        h.Confirmation.Result = true;
        await h.Vm.AddAsync(CancellationToken.None);
        await h.Vm.RemoveAsync("example.com", CancellationToken.None);
        h.Store.SaveError = new IOException("no");
        h.Vm.Input = "failure.example";
        await h.Vm.AddAsync(CancellationToken.None);
        Assert.Equal([(SandboxNetworkEvent.DestinationAdded, null)], h.Reporter!.Events);
    }

    [Fact]
    public async Task AddPreservesSettingsAndReportsCommittedOrder()
    {
        var h = await Harness.Create(hosts: ["first.example"], enabled: true);
        await h.Settings.SetAppearanceAsync(Appearance.Dark, CancellationToken.None);
        h.Store.Saves.Clear();
        h.Vm.AttachConfirmation(h.Confirmation);
        h.Confirmation.Result = true;
        h.Vm.Input = "second.example";

        await h.Vm.AddAsync(CancellationToken.None);

        Assert.Equal(["first.example", "second.example"],
            h.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
        var saved = Assert.Single(h.Store.Saves);
        Assert.Equal(Appearance.Dark, saved.Appearance);
        Assert.Equal(3u, saved.AgentSandboxes!.CpuCount);
        Assert.Equal(3072u, saved.AgentSandboxes.MemorySizeInMB);
        Assert.Equal(0, h.Vm.Input.Length);
        Assert.Equal("second.example is allowed for new agent sandboxes.", h.Vm.Status);
        Assert.Equal(["first.example", "second.example"],
            h.Vm.Items.Select(item => item.Entry).ToArray());
        Assert.Equal("2 of 64 destinations", h.Vm.CountText);
    }

    [Fact]
    public async Task PersistenceFailureUsesNoticeAndNeverReportsSuccess()
    {
        var h = await Harness.Create(reporter: new RecordingReporter());
        h.Vm.AttachConfirmation(h.Confirmation);
        h.Confirmation.Result = true;
        h.Store.SaveError = new IOException("no");
        h.Vm.Input = "example.com";
        await h.Vm.AddAsync(CancellationToken.None);
        Assert.Equal(h.Settings.Notice, h.Vm.Status);
        Assert.Empty(h.Reporter!.Events);
        Assert.Equal("example.com", h.Vm.Input);
    }

    [Fact]
    public async Task SuggestionsOnlyFill()
    {
        var h = await Harness.Create(hosts: ["api.nuget.org"]);
        h.Vm.UpdateSuggestions();
        Assert.Equal(
        [
            "registry.npmjs.org", "pypi.org", "files.pythonhosted.org", "crates.io",
            "index.crates.io", "static.crates.io", "github.com", "codeload.github.com",
        ], h.Vm.Suggestions);
        h.Vm.Input = "crate";
        h.Vm.UpdateSuggestions();
        Assert.Equal(["crates.io", "index.crates.io", "static.crates.io"], h.Vm.Suggestions);
        h.Vm.ChooseSuggestion(h.Vm.Suggestions[1]);
        Assert.Equal("index.crates.io", h.Vm.Input);
        Assert.Empty(h.Confirmation.Calls);
        Assert.Empty(h.Store.Saves);
    }

    // The Go mirror and pkg.go.dev can fetch from any origin that a module path names, so they are not suggested. A person
    // who wants Go can still type them, and the add goes through the same confirmation as any other host.
    [Theory]
    [InlineData("proxy.golang.org")]
    [InlineData("sum.golang.org")]
    public async Task AGoHostIsNotSuggestedButCanStillBeTypedAndConfirmed(string host)
    {
        var h = await Harness.Create();
        h.Vm.AttachConfirmation(h.Confirmation);
        h.Vm.Input = "golang";
        h.Vm.UpdateSuggestions();
        Assert.Empty(h.Vm.Suggestions);
        h.Vm.Input = "go.dev";
        h.Vm.UpdateSuggestions();
        Assert.Empty(h.Vm.Suggestions);

        h.Vm.Input = host;
        await h.Vm.AddAsync(CancellationToken.None);

        Assert.Empty(h.Vm.InputError);
        var asked = Assert.Single(h.Confirmation.Calls);
        Assert.Equal(host, asked.Fields[0].Value);
        Assert.Equal([host], h.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
    }

    [Fact]
    public async Task AddAndRemoveAreDisabledDuringFlow()
    {
        var h = await Harness.Create(hosts: ["old.example"]);
        h.Vm.Refresh();
        var addNotifications = 0;
        var removeNotifications = 0;
        h.Vm.AddCommand.CanExecuteChanged += (_, _) => addNotifications++;
        h.Vm.Items[0].RemoveCommand.CanExecuteChanged += (_, _) => removeNotifications++;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Confirmation.OnConfirmAsync = async () => { await gate.Task; return true; };
        h.Vm.AttachConfirmation(h.Confirmation);
        h.Vm.Input = "new.example";
        var add = h.Vm.AddAsync(CancellationToken.None);
        while (!h.Vm.IsBusy) await Task.Yield();
        Assert.True(addNotifications > 0);
        Assert.True(removeNotifications > 0);
        Assert.False(h.Vm.AddCommand.CanExecute(null));
        Assert.False(h.Vm.Items[0].RemoveCommand.CanExecute(null));
        gate.SetResult();
        await add;

        addNotifications = 0;
        h.Vm.AddCommand.CanExecuteChanged += (_, _) => addNotifications++;
        h.Store.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var remove = h.Vm.RemoveAsync("old.example", CancellationToken.None);
        while (!h.Vm.IsBusy) await Task.Yield();
        Assert.True(addNotifications > 0);
        Assert.False(h.Vm.AddCommand.CanExecute(null));
        Assert.True(h.Vm.Items.All(item => !item.RemoveCommand.CanExecute(null)));
        h.Store.SaveGate.SetResult();
        await remove;
    }

    [Fact]
    public async Task ConcurrentAddSeesFullListWithoutThrowing()
    {
        var h = await Harness.Create(hosts:
            Enumerable.Range(0, 63).Select(i => $"h{i}.example.com").ToArray());
        h.Vm.Input = "new.example";
        h.Confirmation.OnConfirm = async () =>
        {
            var hosts = h.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts;
            Assert.True(await h.Settings.SetAgentSandboxNetworkPolicyAsync(
                new NetworkPolicy([.. hosts, "other.example"]), CancellationToken.None));
        };
        h.Vm.AttachConfirmation(h.Confirmation);

        var exception = await Record.ExceptionAsync(() => h.Vm.AddAsync(CancellationToken.None));

        Assert.Null(exception);
        Assert.Equal("You can allow up to 64 destinations. Remove one first.", h.Vm.Status);
        Assert.Empty(h.Vm.InputError);
        Assert.Single(h.Store.Saves);
    }

    [Fact]
    public async Task FailedStaleRemoveDoesNotReportRemoval()
    {
        var h = await Harness.Create(hosts: ["stale.example", "current.example"]);
        h.Vm.Refresh();
        h.Store.SaveError = new IOException("no");

        await h.Vm.RemoveAsync("missing.example", CancellationToken.None);

        Assert.Equal(h.Settings.Notice, h.Vm.Status);
        Assert.NotEqual("missing.example was removed. Running sandboxes keep their destinations until they stop.", h.Vm.Status);
    }

    [Fact]
    public async Task AddClearsEarlierStatusBeforeValidation()
    {
        var h = await Harness.Create();
        h.Vm.AttachConfirmation(h.Confirmation);
        h.Vm.Input = "first.example";
        await h.Vm.AddAsync(CancellationToken.None);
        Assert.NotEmpty(h.Vm.Status);

        h.Vm.Input = " ";
        await h.Vm.AddAsync(CancellationToken.None);

        Assert.Empty(h.Vm.Status);
        Assert.NotEmpty(h.Vm.InputError);
    }

    [Theory]
    [InlineData("example.com", "example_com")]
    [InlineData("api.example.com", "api_example_com")]
    [InlineData("*.example.com", "wildcard_example_com")]
    public void AutomationIdsMapEntriesExactlyAndInjectively(string entry, string key)
    {
        var ids = new[]
        {
            SandboxDestinationItemViewModel.EntryAutomationId(entry),
            SandboxDestinationItemViewModel.WildcardAutomationId(entry),
            SandboxDestinationItemViewModel.RemoveAutomationId(entry),
        };
        Assert.Equal(
        [
            "SettingsSandboxDestination_" + key,
            "SettingsSandboxDestinationWildcard_" + key,
            "SettingsSandboxDestinationRemove_" + key,
        ], ids);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        string[] entries = ["example.com", "*.example.com", "example-com.example"];
        var entryIds = entries.Select(SandboxDestinationItemViewModel.EntryAutomationId);
        Assert.Equal(entries.Length, entryIds.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task CancellationDoesNotSaveOrReport()
    {
        var h = await Harness.Create();
        using var source = new CancellationTokenSource();
        h.Confirmation.OnConfirmAsync = () => { source.Cancel(); source.Token.ThrowIfCancellationRequested(); return Task.FromResult(true); };
        h.Vm.AttachConfirmation(h.Confirmation);
        h.Vm.Input = "example.com";
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Vm.AddAsync(source.Token));
        Assert.Empty(h.Store.Saves);
    }

    [Fact]
    public void OnlyTheDestinationsViewModelChangesTheHostsInForce()
    {
        var root = RepositoryRoot();
        string[] writers = ["SetAgentSandboxNetworkPolicyAsync(", "SetAgentSandboxDestinationsAsync("];
        var callers = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(path => (path, File.ReadAllText(path)))
            .Where(pair => !pair.path.EndsWith("SettingsViewModel.cs", StringComparison.Ordinal) &&
                writers.Any(writer => pair.Item2.Contains(writer, StringComparison.Ordinal)))
            .Select(pair => Path.GetRelativePath(root, pair.path))
            .ToArray();
        Assert.Equal([@"src\PodWin.Presentation\SandboxDestinationsViewModel.cs"], callers);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, ".git")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class Harness
    {
        public required RecordingSettingsStore Store { get; init; }
        public required SettingsViewModel Settings { get; init; }
        public required ResourceStrings Strings { get; init; }
        public required SandboxDestinationsViewModel Vm { get; init; }
        public required Confirmation Confirmation { get; init; }
        public RecordingReporter? Reporter { get; init; }

        // Hosts that the test passes are hosts that the person typed: Custom Approved Hosts.
        public static async Task<Harness> Create(string[]? hosts = null, bool enabled = false,
            RecordingReporter? reporter = null)
        {
            var sandbox = new AgentSandboxSettings(enabled, new NetworkPolicy(hosts ?? []),
                new SandboxLimits(), 3, 3072, hosts is { Length: > 0 } ? SandboxDestinationSelection.Custom : null);
            var store = new RecordingSettingsStore(new(new AppSettings(
                Appearance.Light, null, sandbox)));
            var strings = LocalizationTests.English;
            var settings = new SettingsViewModel(store, strings);
            await settings.LoadAsync(CancellationToken.None);
            return new Harness
            {
                Store = store, Settings = settings, Strings = (ResourceStrings)strings,
                Confirmation = new Confirmation(), Reporter = reporter,
                Vm = new SandboxDestinationsViewModel(settings, strings, reporter),
            };
        }

        public static Harness ResourceHarness()
        {
            var strings = new ResourceStrings(key =>
                LocalizationTests.PseudoLocalize(LocalizationTests.resources[key]));
            return new Harness
            {
                Store = null!, Settings = null!, Strings = strings, Confirmation = null!,
                Vm = null!,
            };
        }
    }

    private sealed class Confirmation : IDestinationConfirmation
    {
        public bool Result { get; set; } = true;
        public List<ConsentContent> Calls { get; } = [];
        public Func<Task>? OnConfirm { get; set; }
        public Func<Task<bool>>? OnConfirmAsync { get; set; }
        public async Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token)
        {
            Calls.Add(content);
            if (OnConfirmAsync is not null) return await OnConfirmAsync();
            if (OnConfirm is not null) await OnConfirm();
            return Result;
        }
    }

    private sealed class RecordingReporter : ISandboxNetworkReporter
    {
        public List<(SandboxNetworkEvent, int?)> Events { get; } = [];
        public void Report(SandboxNetworkEvent networkEvent, int? errorCode) =>
            Events.Add((networkEvent, errorCode));
    }
}
