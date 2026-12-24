using System.Globalization;
using System.Reflection;
using PodWin.Core.Policy;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Policy;

public sealed class ManagedPolicyViewModelTests
{
    private const string allowlistKey = WslPolicyReader.RegistryAllowlistKeyName;
    private static readonly IUiStrings english = LocalizationTests.English;

    // Four DNS labels of 63, 63, 63 and 61 characters: the longest name that DNS allows.
    private static readonly string longestName =
        string.Join('.', new string('a', 63), new string('b', 63), new string('c', 63), new string('d', 61));

    private static (ManagedPolicy Policy, ManagedPolicyViewModel Model) Open(
        FakePolicyRegistry registry, Func<DateTimeOffset>? now = null)
    {
        var policy = new ManagedPolicy(() => new WslPolicyReader(registry).Read());
        return (policy, new ManagedPolicyViewModel(english, policy, now));
    }

    private static ManagedPolicyRow Row(ManagedPolicyViewModel model, ManagedPolicyKind kind) =>
        Assert.Single(model.Rows, row => row.Kind == kind);

    [Fact]
    public void NothingIsReadUntilSomeoneAsksAndNothingSetKeepsTheSectionAway()
    {
        var registry = new FakePolicyRegistry();
        var (policy, model) = Open(registry);

        Assert.Empty(registry.Reads);
        Assert.False(model.IsVisible);
        Assert.Empty(model.Rows);
        Assert.Null(model.Diagnostics);

        model.Refresh(report: false);

        Assert.Equal(["", allowlistKey], registry.Reads);
        Assert.Equal(1, policy.Reads);
        Assert.False(model.IsVisible);
        Assert.All(model.Rows, row => Assert.Equal(WslPolicyState.NotConfigured, row.State));
        Assert.Equal("", model.Status);
    }

    [Theory]
    [InlineData("AllowWSLContainer", ManagedPolicyKind.Containers)]
    [InlineData("AllowWSLContainerPrivileged", ManagedPolicyKind.PrivilegedContainers)]
    public void EachSwitchShowsFourStatesInFourDifferentWords(string valueName, ManagedPolicyKind kind)
    {
        var cases = new (FakePolicyRegistry Registry, WslPolicyState State, string Word)[]
        {
            (new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord(valueName, 1)), WslPolicyState.Allowed, "Allowed"),
            (new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord(valueName, 0)), WslPolicyState.Blocked, "Blocked"),
            (new FakePolicyRegistry(), WslPolicyState.NotConfigured, "Not configured"),
            (new FakePolicyRegistry().Key("", FakePolicyRegistry.Text(valueName, "1")), WslPolicyState.CouldNotRead, "Couldn't read")
        };

        var words = new List<string>();
        foreach (var (registry, state, word) in cases)
        {
            var (_, model) = Open(registry);
            model.Refresh(report: false);
            var row = Row(model, kind);

            Assert.Equal(state, row.State);
            Assert.Equal(word, row.StateText);
            Assert.StartsWith($"{row.Label}: {word}", row.AccessibleName, StringComparison.Ordinal);
            words.Add(row.StateText);
            // The other switch reads nothing of this key's value, so it stays on its own state.
            var other = Row(model, kind == ManagedPolicyKind.Containers ? ManagedPolicyKind.PrivilegedContainers : ManagedPolicyKind.Containers);
            Assert.Equal(WslPolicyState.NotConfigured, other.State);
        }
        Assert.Equal(4, words.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void ABlockedContainersRowSaysWhatThatMeansAndWhomToAsk()
    {
        var (_, model) = Open(new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0)));
        model.Refresh(report: false);

        var row = Row(model, ManagedPolicyKind.Containers);

        Assert.True(model.IsVisible);
        Assert.Equal("WSL containers", row.Label);
        Assert.Equal("Your organization turned off WSL containers. Contact your administrator if you need them.", row.Detail);
        Assert.Equal("WSL containers: Blocked. " + row.Detail, row.AccessibleName);
    }

    [Fact]
    public void ANotConfiguredSwitchIsNeitherAllowedNorBlockedAndSaysWhatWslDoes()
    {
        var (_, model) = Open(new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainerPrivileged", 0)));
        model.Refresh(report: false);

        var containers = Row(model, ManagedPolicyKind.Containers);

        Assert.Equal(WslPolicyState.NotConfigured, containers.State);
        Assert.Equal("Not configured", containers.StateText);
        Assert.Equal("No rule is set, so WSL allows containers.", containers.Detail);
        // PodWin starts no privileged container, whatever that policy says.
        Assert.Equal("PodWin never starts privileged containers.", Row(model, ManagedPolicyKind.PrivilegedContainers).Detail);
        Assert.Equal("Blocked", Row(model, ManagedPolicyKind.PrivilegedContainers).StateText);
    }

    [Theory]
    [InlineData("denied", "Windows refused access to it.")]
    [InlineData("wrong type", "Its value has the wrong type.")]
    [InlineData("two", "Its value is not 0 or 1.")]
    [InlineData("broken", "Windows couldn't read it.")]
    public void ASwitchThatCouldNotBeReadSaysWhyAndLeavesTheDecisionToWslc(string cause, string reason)
    {
        var registry = new FakePolicyRegistry();
        switch (cause)
        {
            case "denied":
                registry.Fails("", new UnauthorizedAccessException());
                break;
            case "wrong type":
                registry.Key("", FakePolicyRegistry.Text("AllowWSLContainer", "1"));
                break;
            case "two":
                registry.Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 2));
                break;
            default:
                registry.Fails("", new IOException());
                break;
        }
        var (_, model) = Open(registry);
        model.Refresh(report: false);

        var row = Row(model, ManagedPolicyKind.Containers);

        Assert.Equal(WslPolicyState.CouldNotRead, row.State);
        Assert.Equal("Couldn't read", row.StateText);
        Assert.Equal($"PodWin couldn't read this policy. WSLc decides what happens. {reason}", row.Detail);
        Assert.True(model.IsVisible);
    }

    [Fact]
    public void TheRegistryRowHasNoBlockedStateBecauseAnEmptyListRestrictsNothing()
    {
        var notSet = Open(new FakePolicyRegistry());
        var emptyKey = Open(new FakePolicyRegistry().Key(allowlistKey));
        var onlyEmpty = Open(new FakePolicyRegistry().Key(allowlistKey,
            FakePolicyRegistry.Text("AllowedRegistry1", ""), FakePolicyRegistry.Text("AllowedRegistry2", "\0hidden.example")));
        var listed = Open(new FakePolicyRegistry().Key(allowlistKey, FakePolicyRegistry.Text("AllowedRegistry1", "docker.io")));
        var unreadable = Open(new FakePolicyRegistry().Fails(allowlistKey, new UnauthorizedAccessException()));

        var states = new List<WslPolicyState>();
        foreach (var (_, model) in new[] { notSet, emptyKey, onlyEmpty, listed, unreadable })
        {
            model.Refresh(report: false);
            states.Add(Row(model, ManagedPolicyKind.Registries).State);
        }

        Assert.Equal(
            [WslPolicyState.NotConfigured, WslPolicyState.NotConfigured, WslPolicyState.NotConfigured,
                WslPolicyState.Allowed, WslPolicyState.CouldNotRead],
            states);
        Assert.DoesNotContain(WslPolicyState.Blocked, states);
        Assert.False(notSet.Model.IsVisible);
        Assert.False(emptyKey.Model.IsVisible);
        Assert.False(onlyEmpty.Model.IsVisible);
        Assert.Equal("No list is set, so WSL pulls images from any registry.", Row(emptyKey.Model, ManagedPolicyKind.Registries).Detail);
        Assert.Empty(emptyKey.Model.Registries);
        Assert.False(emptyKey.Model.HasRegistries);
    }

    [Fact]
    public void AListThatIsSetShowsItsRegistriesInTheOrderOfTheirValueNamesAndNeverTheNames()
    {
        var registry = new FakePolicyRegistry().Key(allowlistKey,
            FakePolicyRegistry.Text("B-second", "Quay.io:443"),
            FakePolicyRegistry.Text("A-first", "mcr.microsoft.com"),
            FakePolicyRegistry.Other("C-ignored"));
        var (_, model) = Open(registry);
        model.Refresh(report: false);

        var row = Row(model, ManagedPolicyKind.Registries);

        Assert.True(model.IsVisible);
        Assert.Equal(["mcr.microsoft.com", "Quay.io:443"], model.Registries);
        Assert.True(model.HasRegistries);
        Assert.Equal(WslPolicyState.Allowed, row.State);
        Assert.Equal("Allowed", row.StateText);
        Assert.Equal("WSL pulls images only from these 2 registries.", row.Detail);
        Assert.DoesNotContain("A-first", row.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void OneRegistryIsSaidInTheSingular()
    {
        var (_, model) = Open(new FakePolicyRegistry().Key(allowlistKey, FakePolicyRegistry.Text("1", "docker.io")));
        model.Refresh(report: false);

        Assert.Equal("WSL pulls images only from this registry.", Row(model, ManagedPolicyKind.Registries).Detail);
    }

    [Fact]
    public void MixedStatesStayOnTheirOwnRows()
    {
        var registry = new FakePolicyRegistry()
            .Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0), FakePolicyRegistry.Text("AllowWSLContainerPrivileged", "yes"))
            .Fails(allowlistKey, new UnauthorizedAccessException());
        var (_, model) = Open(registry);
        model.Refresh(report: false);

        Assert.Equal(
            [("WSL containers", "Blocked"), ("Privileged containers", "Couldn't read"), ("Allowed registries", "Couldn't read")],
            model.Rows.Select(row => (row.Label, row.StateText)));
        Assert.Equal(
            ["EnvironmentManagedContainers", "EnvironmentManagedPrivileged", "EnvironmentManagedRegistries"],
            model.Rows.Select(row => row.PolicyAutomationId));
        Assert.Equal(
            [WslPolicyState.Blocked, WslPolicyState.CouldNotRead, WslPolicyState.CouldNotRead],
            model.Rows.Select(row => row.State));
    }

    [Theory]
    [InlineData("containers allowed")]
    [InlineData("privileged unreadable")]
    [InlineData("registries unreadable")]
    [InlineData("registries listed")]
    public void AnyOnePolicyThatIsSetOrUnreadableBringsTheSectionBack(string what)
    {
        var registry = new FakePolicyRegistry();
        switch (what)
        {
            case "containers allowed":
                registry.Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 1));
                break;
            case "privileged unreadable":
                registry.Key("", FakePolicyRegistry.DWord("AllowWSLContainerPrivileged", 9));
                break;
            case "registries unreadable":
                registry.Fails(allowlistKey, new IOException());
                break;
            default:
                registry.Key(allowlistKey, FakePolicyRegistry.Text("1", "docker.io"));
                break;
        }
        var (_, model) = Open(registry);

        model.Refresh(report: false);

        Assert.True(model.IsVisible);
    }

    [Fact]
    public void TwoHundredRegistriesAreAllListedAndCopiedWithTheLongestNameWhole()
    {
        var names = Enumerable.Range(1, 200)
            .Select(number => number == 1 ? longestName : $"registry-{number:D3}.contoso.invalid")
            .ToArray();
        var registry = new FakePolicyRegistry().Key(allowlistKey,
            names.Select((name, index) => FakePolicyRegistry.Text($"AllowedRegistry{index + 1:D3}", name)).ToArray());
        var (_, model) = Open(registry);
        model.Refresh(report: false);
        var clipboard = new RecordingClipboard();

        var copied = model.CopyList(clipboard);

        Assert.Equal(253, longestName.Length);
        Assert.Equal(names, model.Registries);
        Assert.Equal("WSL pulls images only from these 200 registries.", Row(model, ManagedPolicyKind.Registries).Detail);
        Assert.True(copied);
        Assert.Equal(string.Join(Environment.NewLine, names), clipboard.Text);
        Assert.Equal(200, clipboard.Text!.Split(Environment.NewLine).Length);
        Assert.Contains(longestName, clipboard.Text, StringComparison.Ordinal);
        Assert.Equal(ClipboardWriteOptions.Private, clipboard.Options);
        Assert.Equal("Copied the list of allowed registries.", model.Status);
        Assert.True(model.IsStatusVisible);
    }

    [Fact]
    public void ACopyThatFailsSaysSoAndCopyListHasNothingToDoWithoutAList()
    {
        var withList = Open(new FakePolicyRegistry().Key(allowlistKey, FakePolicyRegistry.Text("1", "docker.io")));
        withList.Model.Refresh(report: false);
        var rejecting = new RecordingClipboard { Accept = false };

        Assert.False(withList.Model.CopyList(rejecting));
        Assert.Equal("Couldn't copy the list.", withList.Model.Status);
        Assert.Equal(1, rejecting.Writes);

        var withoutList = Open(new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0)));
        withoutList.Model.Refresh(report: false);
        var untouched = new RecordingClipboard();

        Assert.False(withoutList.Model.CopyList(untouched));
        Assert.Equal(0, untouched.Writes);
        Assert.Equal("", withoutList.Model.Status);
    }

    [Fact]
    public void RefreshReadsAgainOnlyWhenAskedAndSaysWhen()
    {
        var clock = new DateTimeOffset(2026, 12, 23, 15, 42, 7, TimeSpan.Zero);
        var registry = new FakePolicyRegistry();
        var (policy, model) = Open(registry, () => clock);
        model.Refresh(report: false);

        // The administrator changes the policy. Nothing watches it, so nothing happens until someone asks.
        registry.Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        Assert.False(model.IsVisible);
        Assert.Equal(1, policy.Reads);
        Assert.Equal(2, registry.Reads.Count);

        model.Refresh();

        Assert.True(model.IsVisible);
        Assert.Equal(2, policy.Reads);
        Assert.Equal(4, registry.Reads.Count);
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, "Last read: {0}.", clock.ToString("T", CultureInfo.CurrentCulture)),
            model.Status);

        // A page that opens reads without saying so.
        model.Refresh(report: false);
        Assert.Equal("", model.Status);
        Assert.False(model.IsStatusVisible);
    }

    [Fact]
    public void ARefreshSaysItsTimeUntilAnotherPartOfTheAppReadsThePolicyAndAnAnswerOfWslcChangesNothing()
    {
        var clock = new DateTimeOffset(2026, 12, 23, 15, 42, 7, TimeSpan.Zero);
        var registry = new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        var (policy, model) = Open(registry, () => clock);
        model.Refresh();
        var said = model.Status;
        Assert.StartsWith("Last read: ", said, StringComparison.Ordinal);

        // What WSLc answered is no read of the policy, so the line is still true.
        policy.NoteAnswer(WslcContainersAnswer.Refused);
        Assert.Equal(said, model.Status);

        // Discovery reads the policy too (the main model does, at startup, on Check again and on Retry discovery). The
        // line would name a read that is no longer the last one, so it goes.
        policy.Refresh();
        Assert.Equal("", model.Status);
        Assert.False(model.IsStatusVisible);

        // The next press says its own time again, also when the line was already there.
        model.Refresh();
        Assert.Equal(said, model.Status);
        model.Refresh();
        Assert.Equal(said, model.Status);
    }

    [Fact]
    public void ACopyConfirmationSurvivesAnotherReadBecauseItIsNotAboutTheRead()
    {
        var registry = new FakePolicyRegistry().Key(allowlistKey, FakePolicyRegistry.Text("1", "docker.io"));
        var (policy, model) = Open(registry);
        model.Refresh(report: false);
        Assert.True(model.CopyList(new RecordingClipboard()));
        var said = model.Status;
        Assert.Equal("Copied the list of allowed registries.", said);

        policy.Refresh();

        Assert.Equal(said, model.Status);
    }

    [Fact]
    public void AReadThatFailsAfterAGoodOneShowsCouldNotReadOnEveryRowAndNeverTheOldState()
    {
        var failing = false;
        var good = new WslPolicyReader(new FakePolicyRegistry()
            .Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 1))
            .Key(allowlistKey, FakePolicyRegistry.Text("1", "docker.io"))).Read();
        var policy = new ManagedPolicy(() => failing ? throw new IOException("the key is gone") : good);
        var model = new ManagedPolicyViewModel(english, policy);
        model.Refresh(report: false);
        Assert.Equal(WslPolicyState.Allowed, Row(model, ManagedPolicyKind.Containers).State);
        Assert.Equal(["docker.io"], model.Registries);

        failing = true;
        model.Refresh();

        Assert.All(model.Rows, row => Assert.Equal(WslPolicyState.CouldNotRead, row.State));
        Assert.Empty(model.Registries);
        Assert.False(model.HasRegistries);
        Assert.True(model.IsVisible);
    }

    [Fact]
    public void ABlockThatTheAdministratorLiftsDisappearsOnTheNextRead()
    {
        var registry = new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        var (_, model) = Open(registry);
        model.Refresh(report: false);
        Assert.True(model.IsVisible);

        registry.Key("");
        model.Refresh();

        Assert.False(model.IsVisible);
        Assert.All(model.Rows, row => Assert.Equal(WslPolicyState.NotConfigured, row.State));
    }

    [Fact]
    public void AReadThatThrowsIsNeverShownAsNothingSet()
    {
        var policy = new ManagedPolicy(() => throw new InvalidOperationException("the key is gone"));
        var model = new ManagedPolicyViewModel(english, policy);

        model.Refresh(report: false);

        Assert.True(model.IsVisible);
        Assert.All(model.Rows, row =>
        {
            Assert.Equal(WslPolicyState.CouldNotRead, row.State);
            Assert.Equal("Couldn't read", row.StateText);
        });
        Assert.Empty(model.Registries);
        Assert.Equal(WslPolicyState.CouldNotRead, Assert.IsType<WslPolicySnapshot>(policy.Snapshot).Containers.State);
    }

    [Fact]
    public void DiagnosticsCarryTheStateOfEachPolicyAndNeitherARegistryNorACount()
    {
        const string secret = "secret-registry.corp.example";
        var registry = new FakePolicyRegistry()
            .Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0))
            .Key(allowlistKey, FakePolicyRegistry.Text("1", secret), FakePolicyRegistry.Text("2", "other.corp.example"));
        var environment = new EnvironmentViewModel(english, new ManagedPolicyViewModel(english,
            new ManagedPolicy(() => new WslPolicyReader(registry).Read())));
        var beforeTheRead = environment.BuildDiagnosticsText();

        environment.Managed.Refresh(report: false);
        var text = environment.BuildDiagnosticsText();

        Assert.DoesNotContain("containers policy", beforeTheRead, StringComparison.Ordinal);
        Assert.Contains("- WSL containers policy: Blocked", text, StringComparison.Ordinal);
        Assert.Contains("- Privileged containers policy: Not configured", text, StringComparison.Ordinal);
        Assert.Contains("- Registry allowlist policy: Configured", text, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("other.corp", text, StringComparison.Ordinal);
        Assert.DoesNotContain("2 registries", text, StringComparison.Ordinal);
        // The type that reaches the builder cannot hold a name: every one of its properties is a state.
        Assert.All(
            typeof(PolicyDiagnostics).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.Name != "EqualityContract"),
            property => Assert.True(property.PropertyType.IsEnum, property.Name));
    }

    [Fact]
    public void ARecordOfTheListPrintsNoRegistryName()
    {
        var snapshot = new WslPolicyReader(new FakePolicyRegistry()
            .Key(allowlistKey, FakePolicyRegistry.Text("1", "secret-registry.corp.example"))).Read();

        Assert.DoesNotContain("secret-registry", snapshot.Registries.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret-registry", snapshot.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnEnvironmentModelWithoutARegistryReadsNothingAndShowsNothing()
    {
        var environment = new EnvironmentViewModel(english);

        environment.Managed.Refresh();

        Assert.False(environment.Managed.IsVisible);
        Assert.All(environment.Managed.Rows, row => Assert.Equal(WslPolicyState.NotConfigured, row.State));
    }

    private sealed class RecordingClipboard : IClipboardTextWriter
    {
        public bool Accept { get; init; } = true;
        public string? Text { get; private set; }
        public ClipboardWriteOptions? Options { get; private set; }
        public int Writes { get; private set; }

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Writes++;
            Text = text;
            Options = options;
            return Accept;
        }
    }
}
