using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NetworkCreateViewModelTests
{
    private static readonly RuntimeSession session = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeCapabilityContext older = new(
        "3.0.4", null, null, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Fact]
    public void AFreshFormAsksForANameAndSaysNothingBesideUntouchedFields()
    {
        var form = Form("alpha");

        Assert.False(form.IsReviewEnabled);
        Assert.Equal("Enter a network name.", form.ReviewHint);
        Assert.Equal(new NetworkCreateMessages(), form.Messages);
        Assert.Equal(new NetworkCreateRequest(""), form.Request);
        Assert.Null(form.ReviewContent);
        Assert.Equal(["Enter a network name."], form.CurrentMessages);
        Assert.Equal(FormField.Name, form.Review.Field);
        Assert.Equal("Go to field: Network name", form.Review.LinkName);
    }

    [Fact]
    public void ANameThatWslcAcceptsEnablesReviewWithNothingElseFilledIn()
    {
        var form = Form("alpha");

        form.Name = "data-1.v2_x";

        Assert.True(form.IsReviewEnabled);
        Assert.Equal("", form.ReviewHint);
        Assert.False(form.Review.HasLink);
        Assert.Equal(new NetworkCreateRequest("data-1.v2_x"), form.Request);
        Assert.Equal("Create network data-1.v2_x?", Assert.IsType<ConsentContent>(form.ReviewContent).Title);
    }

    [Theory]
    [InlineData("-data")]
    [InlineData(".data")]
    [InlineData("_data")]
    [InlineData("da ta")]
    [InlineData("data/x")]
    [InlineData("daté")]
    [InlineData("data\n")]
    public void ANameThatWslcRefusesIsExplainedBesideTheNameField(string name)
    {
        var form = Form("alpha");

        form.Name = name;

        const string message = "Start the name with a letter or digit. Use only the letters a to z and A to Z, digits, underscores (_), periods (.) or hyphens (-).";
        Assert.False(form.IsReviewEnabled);
        Assert.Equal(message, form.Messages.Name);
        Assert.Equal("To continue, check this field: Network name", form.ReviewHint);
        Assert.Equal(FormField.Name, form.Review.Field);
        // The reason is said once: beside the field, and not again beside Review.
        Assert.Single(form.CurrentMessages, line => line == message);
        Assert.Equal("", form.Messages.Subnet + form.Messages.Gateway + form.Messages.Options);
        Assert.Null(form.ReviewContent);
    }

    [Theory]
    [InlineData("bridge")]
    [InlineData("host")]
    [InlineData("none")]
    [InlineData("default")]
    public void TheNamesThatWslcKeepsForItselfAreSaidSoAndNotCalledExisting(string name)
    {
        var form = Form("bridge", "host", "none");

        form.Name = name;

        Assert.False(form.IsReviewEnabled);
        Assert.Equal($"WSLc keeps the name {name} for its own networks. Choose another name.", form.Messages.Name);
    }

    [Fact]
    public void ANameOver255CharactersAndAnExistingNameAreRefusedWithTheirOwnMessages()
    {
        var form = Form("alpha", "Beta");

        form.Name = new string('a', 256);
        Assert.Equal("Use at most 255 characters.", form.Messages.Name);
        form.Name = new string('a', 255);
        Assert.True(form.IsReviewEnabled);

        form.Name = "alpha";
        Assert.False(form.IsReviewEnabled);
        Assert.Equal("A network named alpha already exists. Choose another name.", form.Messages.Name);

        // WSLc tells names apart by their capitals, so this is another network.
        form.Name = "beta";
        Assert.True(form.IsReviewEnabled);
    }

    [Fact]
    public void EachSubnetAndGatewayProblemIsSaidBesideItsOwnFieldAndTheReviewHintNamesTheFirstField()
    {
        var form = Form();
        form.Name = "data";

        form.Subnet = "10.0.0.0";
        Assert.Equal("Enter the subnet as an address and prefix length, for example 10.20.0.0/24 or fd00:1::/64.", form.Messages.Subnet);
        Assert.Equal("", form.Messages.Gateway);

        form.Subnet = "10.0.0.5/24";
        Assert.Equal(
            "The subnet has host bits set. Use the network address, for example 10.20.0.0/24 instead of 10.20.0.5/24.",
            form.Messages.Subnet);
        Assert.Equal("To continue, check this field: Subnet", form.ReviewHint);
        Assert.Equal(FormField.Subnet, form.Review.Field);
        Assert.Single(form.CurrentMessages, line => line == form.Messages.Subnet);
        // The hint follows the form order, whichever field was changed last.
        form.OptionsText = "broken";
        Assert.Equal(FormField.Subnet, form.Review.Field);
        form.Subnet = "";
        Assert.Equal("To continue, check this field: Driver options", form.ReviewHint);
        Assert.Equal(FormField.Options, form.Review.Field);
        form.OptionsText = "";

        form.Subnet = "fd00::/64";
        Assert.Equal("An IPv6 subnet needs IPv6. Select Enable IPv6 or enter an IPv4 subnet.", form.Messages.Subnet);
        form.IPv6 = true;
        Assert.Equal("", form.Messages.Subnet);
        Assert.True(form.IsReviewEnabled);

        form.Subnet = "10.0.0.0/24";
        form.Gateway = "10.0.1.1";
        Assert.Equal("The gateway must be an address inside the subnet 10.0.0.0/24.", form.Messages.Gateway);
        Assert.Equal("To continue, check this field: Gateway", form.ReviewHint);
        Assert.Equal(FormField.Gateway, form.Review.Field);
        Assert.Equal("", form.Messages.Subnet);

        form.Gateway = "gateway";
        Assert.Equal("Enter an IP address, for example 10.20.0.1.", form.Messages.Gateway);

        form.Subnet = "";
        form.Gateway = "10.0.0.1";
        Assert.Equal("A gateway needs a subnet. Enter the subnet first.", form.Messages.Gateway);
        Assert.False(form.IsReviewEnabled);

        form.Subnet = "10.0.0.0/24";
        Assert.Equal("", form.Messages.Gateway);
        Assert.True(form.IsReviewEnabled);
    }

    [Fact]
    public void AnAdvancedMessageIsReportedSoThatThePageCanOpenTheAdvancedGroup()
    {
        var form = Form();
        form.Name = "data";
        Assert.False(form.Messages.HasAdvanced);

        form.Subnet = "nope";
        Assert.True(form.Messages.HasAdvanced);
        form.Subnet = "";
        Assert.False(form.Messages.HasAdvanced);

        form.OptionsText = "broken";
        Assert.True(form.Messages.HasAdvanced);

        // A problem with the name is not inside the group.
        form.OptionsText = "";
        form.Name = "-";
        Assert.False(form.Messages.HasAdvanced);
    }

    [Fact]
    public void TheMessagesFollowTheOrderOfTheForm()
    {
        var messages = new NetworkCreateMessages(General: "g", Name: "n1\nn2", Subnet: "s", Gateway: "w", Options: "o");

        Assert.Equal(["g", "n1", "n2", "s", "w", "o"], messages.ToLines().ToArray());
    }

    [Fact]
    public void TheAddressFieldsAreSentWithoutTheirOuterSpacesAndTheReviewShowsWhatIsSent()
    {
        var form = Form();
        form.Name = "data";
        form.Subnet = "  10.20.0.0/24 ";
        form.Gateway = "\t10.20.0.1  ";

        Assert.True(form.IsReviewEnabled);
        Assert.Equal(new NetworkCreateRequest("data", "10.20.0.0/24", "10.20.0.1"), form.Request);
        var review = Assert.IsType<ConsentContent>(form.ReviewContent);
        Assert.Contains(new ConsentField("Subnet", "10.20.0.0/24"), review.Fields.ToArray());
        Assert.Contains(new ConsentField("Gateway", "10.20.0.1"), review.Fields.ToArray());
    }

    [Theory]
    [InlineData("a=1\nb=2", new[] { "a=1", "b=2" })]
    [InlineData("a=1\r\nb=2", new[] { "a=1", "b=2" })]
    [InlineData("a=1\rb=2", new[] { "a=1", "b=2" })]
    [InlineData("\n  a=1  \n\n\t\nb = 2\n", new[] { "a=1", "b = 2" })]
    [InlineData("", new string[0])]
    [InlineData(" \n \r\n ", new string[0])]
    public void DriverOptionsAreTheLinesOfTheBoxTrimmedAndWithoutEmptyLines(string text, string[] expected)
    {
        var form = Form();
        form.Name = "data";

        form.OptionsText = text;

        Assert.Equal(expected, form.Request.Options);
    }

    [Fact]
    public void AnOptionMessageNamesTheLineThatThePersonSeesInTheBox()
    {
        var form = Form();
        form.Name = "data";

        form.OptionsText = "a=1\n\nbroken";
        Assert.Equal(
            "Line 3: use key=value. The key starts with a letter or digit and uses only letters, digits and the characters . _ : - (up to 128). The value has up to 256 characters and no control characters.",
            form.Messages.Options);
        Assert.False(form.IsReviewEnabled);

        form.OptionsText = "a=1\nb=2\n\n   \na=3";
        Assert.Equal("Line 5: the key a is already used on an earlier line.", form.Messages.Options);

        form.OptionsText = string.Join('\n', Enumerable.Range(0, 11).Select(index => $"k{index}=v"));
        Assert.Equal("Use at most 10 driver options.", form.Messages.Options);
        form.OptionsText = string.Join('\n', Enumerable.Range(0, 10).Select(index => $"k{index}=v"));
        Assert.Equal("", form.Messages.Options);
        Assert.True(form.IsReviewEnabled);
    }

    [Fact]
    public void AnOlderClientSaysItOnceForTheWholeFormAndBlocksReview()
    {
        var form = new NetworkCreateViewModel(LocalizationTests.English, Inventory("alpha"), older);

        form.Name = "data";

        Assert.False(form.IsReviewEnabled);
        Assert.Equal("", form.Messages.General);
        Assert.Equal(["Creating networks needs WSLc 3.1.0 or later."], form.CurrentMessages);
        Assert.False(form.Review.HasLink);
        Assert.Equal("", form.Messages.Name);
        Assert.Equal("Creating networks needs WSLc 3.1.0 or later.", form.ReviewHint);
    }

    [Fact]
    public void EveryChangeOfAFieldChangesTheRequestAndTellsTheBindings()
    {
        var form = Form();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)form).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        form.Name = "data";
        form.Subnet = "10.0.0.0/24";
        form.Gateway = "10.0.0.1";
        form.IsInternal = true;
        form.IPv6 = true;
        form.OptionsText = "a=1";

        Assert.Equal(new NetworkCreateRequest("data", "10.0.0.0/24", "10.0.0.1", true, true, ["a=1"]), form.Request);
        Assert.Equal(6, changed.Count(name => name == nameof(NetworkCreateViewModel.Plan)));
        Assert.Contains(nameof(NetworkCreateViewModel.IsReviewEnabled), changed);
        Assert.Contains(nameof(NetworkCreateViewModel.ReviewContent), changed);
    }

    [Fact]
    public void TheReviewNamesTheSessionTheExactNameAndEveryOptionThatIsSent()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var form = Form("alpha");
            form.Name = "data";

            var open = Assert.IsType<ConsentContent>(form.ReviewContent);
            Assert.Equal(
                [
                    new("Session", "PodWin"), new("Network", "data"), new("Driver", "bridge"),
                    new("Subnet", "Chosen by WSLc"), new("Gateway", "Chosen by WSLc"),
                    new("Internal only", "No"), new("IPv6", "No"), new("Driver options", "None")
                ],
                open.Fields.ToArray());
            Assert.Equal("Containers on this network can reach your network and the internet.", open.Explanation);
            Assert.Equal(ConsentTone.Informational, open.Tone);
            Assert.Equal("Create network", open.PrimaryButton);
            Assert.Equal("Cancel", open.CloseButton);

            form.Subnet = "fd00:1::/64";
            form.Gateway = "fd00:1::1";
            form.IsInternal = true;
            form.IPv6 = true;
            form.OptionsText = "com.docker.network.driver.mtu=1400\nb=two words";
            var full = Assert.IsType<ConsentContent>(form.ReviewContent);
            Assert.Equal(
                [
                    new("Session", "PodWin"), new("Network", "data"), new("Driver", "bridge"),
                    new("Subnet", "fd00:1::/64"), new("Gateway", "fd00:1::1"),
                    new("Internal only", "Yes"), new("IPv6", "Yes"),
                    new("Driver options", "com.docker.network.driver.mtu=1400\nb=two words")
                ],
                full.Fields.ToArray());
            Assert.Equal("Internal only is on. Containers on this network can't reach other networks.", full.Explanation);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void TheModelCanCreateOnlyFromACurrentListOfTheOwnedSessionWithAClientThatCan()
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader(), () => true);
        Assert.False(model.CanCreate);

        model.SetSessionConnected(session);
        model.UpdateAvailability();
        Assert.False(model.CanCreate);
        Assert.Equal("Read the networks first, so PodWin can check the name.", model.CreateUnavailableReason);
        Assert.Null(model.CreateForm());
        Assert.Equal("", model.CreateNotice);

        model.Apply(Inventory("alpha"), capable);
        Assert.True(model.CanCreate);
        Assert.Equal("", model.CreateUnavailableReason);
        Assert.Equal(session, Assert.IsType<NetworkCreateViewModel>(model.CreateForm()).Session);

        model.Apply(Inventory("alpha"), older);
        Assert.False(model.CanCreate);
        Assert.Equal("Creating networks needs WSLc 3.1.0 or later.", model.CreateUnavailableReason);
        Assert.Equal("Creating networks needs WSLc 3.1.0 or later.", model.CreateNotice);
        Assert.True(model.IsCreateNoticeVisible);

        model.Apply(Inventory("alpha"), capable with { Architecture = RuntimeArchitecture.Unknown });
        Assert.Equal("Create is unavailable for the current device or WSLc capability.", model.CreateNotice);

        model.Apply(Inventory("alpha"), capable);
        model.SetSessionConnected(null);
        Assert.False(model.CanCreate);
        Assert.Equal("Connect to the exact session before creating a network.", model.CreateNotice);
    }

    [Fact]
    public async Task AnOwnerThatRunsWhileAnotherSessionIsConnectedSaysToConnectToItAndAReadDoesNotChangeThat()
    {
        var networks = Inventory("alpha").Items.Select(item => item.Network).ToArray();
        var model = new NetworksViewModel(LocalizationTests.English, new ObservingReader(networks), () => true);
        model.SetSessionConnected(new RuntimeSession(71, "Other"));
        model.UpdateAvailability();
        const string connect = "Connect to the exact session before creating a network.";

        // The page reads the networks of the owner. That list is only an observation, so it can't make Create current,
        // and "Read the networks first" would send a person in a circle.
        Assert.False(model.CanCreate);
        Assert.Equal(connect, model.CreateUnavailableReason);
        Assert.Equal(connect, model.CreateNotice);
        Assert.True(model.IsCreateNoticeVisible);
        await model.RefreshAsync(capable, new Consent(true),
            (_, _, _) => throw new InvalidOperationException("Only the connected session is read for a change."), default);
        Assert.Equal(NetworkInventoryState.Ready, model.State);
        Assert.Single(model.Items);
        Assert.False(model.CanCreate);
        Assert.Equal(connect, model.CreateUnavailableReason);
        Assert.Equal(connect, model.CreateNotice);
        Assert.Null(model.CreateForm());

        // Connected to the owner, the list still has to be read for a change, and the page says that instead.
        model.SetSessionConnected(session);
        Assert.Equal("Read the networks first, so PodWin can check the name.", model.CreateUnavailableReason);
        Assert.Equal("", model.CreateNotice);
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha")), default);
        Assert.True(model.CanCreate);
        Assert.Equal("", model.CreateNotice);
    }

    [Fact]
    public void AnExternalSessionHasNoOwnerToCreateIn()
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Target = null }, () => true);

        model.UpdateAvailability();

        Assert.Equal(NetworkInventoryState.ExternalSession, model.State);
        Assert.False(model.CanCreate);
        Assert.Equal("Creating a network needs a running session that PodWin created.", model.CreateUnavailableReason);
        Assert.Null(model.CreateForm());
    }

    [Fact]
    public async Task EveryActionOfThePageWaitsForAnotherOperationOfTheWindowButTheFlowsStillRun()
    {
        var model = ReadyModel("alpha");
        var row = Assert.Single(model.Items);
        Assert.True(model.CanCreate);
        Assert.True(model.CanRead);
        Assert.True(model.CanStartDelete(row));
        var changed = new List<string?>();
        ((INotifyPropertyChanged)model).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.IsOperationRunning = true;

        Assert.False(model.CanCreate);
        Assert.False(model.CanRead);
        Assert.False(model.CanStartDelete(row));
        Assert.Equal("", model.CreateUnavailableReason);
        Assert.Equal("", model.CreateNotice);
        Assert.Null(model.CreateForm());
        Assert.Contains(nameof(NetworksViewModel.CanCreate), changed);
        Assert.Contains(nameof(NetworksViewModel.CanRead), changed);

        // The operation that holds the flag is the flow itself, so the flow can't wait for it.
        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha", "beta")),
            capable, default);
        Assert.True(created);
        Assert.False(model.CanCreate);

        model.IsOperationRunning = false;
        Assert.True(model.CanCreate);
        Assert.True(model.CanRead);
    }

    [Fact]
    public async Task ACreatedNetworkIsReviewedCreatedOnceAndTheListIsReadOnceThenShown()
    {
        var model = ReadyModel("alpha");
        var events = new List<string>();
        NetworkCreatePlan? planned = null;
        NetworkCreateConsent? consented = null;
        ConsentContent? reviewed = null;
        model.CreatedRowShown += (_, row) => events.Add("shown:" + row.Name);
        var request = new NetworkCreateRequest("beta", "10.9.0.0/24", "10.9.0.1", true, false, ["a=1", "b=2"]);

        var created = await model.CreateAsync(
            request,
            (content, _) =>
            {
                events.Add("review");
                reviewed = content;
                return Task.FromResult(true);
            },
            (plan, consent, _) =>
            {
                events.Add("create");
                planned = plan;
                consented = consent;
                return Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta"));
            },
            _ =>
            {
                events.Add("read");
                return Task.FromResult(Inventory("alpha", "beta"));
            },
            capable, default);

        Assert.True(created);
        Assert.Equal(["review", "create", "read", "shown:beta"], events);
        Assert.Equal(session, planned!.Session);
        Assert.Equal(request, planned.Request);
        Assert.Equal(request, consented!.Request);
        Assert.Equal(session, consented.Session);
        Assert.Equal("Create network beta?", reviewed!.Title);
        Assert.Equal(request.Options, planned.Request.Options);
        Assert.Equal(new(OutcomeSeverity.Success, "Network beta created", "Inventory refreshed.", false),
            model.Outcome.Current);
        Assert.Equal(2, model.Items.Count);
    }

    [Fact]
    public async Task ACreatedNetworkThatAFilterHidesClearsTheFilterAndIsShown()
    {
        var model = ReadyModel("alpha");
        model.SearchText = "alpha";
        Assert.Single(model.Items);
        NetworkListItem? shown = null;
        model.CreatedRowShown += (_, row) => shown = row;

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha", "beta")),
            capable, default);

        Assert.True(created);
        Assert.Equal("", model.SearchText);
        Assert.Equal(2, model.Items.Count);
        Assert.Contains(shown!, model.Items, ReferenceEqualityComparer.Instance);
        Assert.Equal("beta", shown!.Name);
    }

    [Fact]
    public async Task CancelInTheReviewChangesNothingReadsNothingAndLeavesNoResult()
    {
        var model = ReadyModel("alpha");
        var reads = 0;

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(false),
            (_, _, _) => throw new InvalidOperationException("Nothing may run after Cancel."),
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory("alpha"));
            },
            capable, default);

        Assert.False(created);
        Assert.Equal(0, reads);
        Assert.False(model.Outcome.IsOpen);
    }

    [Theory]
    [InlineData("alpha", "A network named alpha already exists. PodWin changed nothing.")]
    [InlineData("-bad", "Nothing was changed.")]
    [InlineData("bridge", "Nothing was changed.")]
    public async Task ARequestThatTheListRefusesIsRefusedBeforeAnyReviewOrCommand(string name, string detail)
    {
        var model = ReadyModel("alpha");

        var created = await model.CreateAsync(
            new(name),
            (_, _) => throw new InvalidOperationException("The review must not open."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default);

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Informational, "Network not created", detail, false), model.Outcome.Current);
    }

    [Theory]
    [InlineData("10.0.0.5/24", "")]
    [InlineData("10.0.0.0/24", "10.0.1.1")]
    [InlineData("", "10.0.0.1")]
    public async Task ABadSubnetOrGatewayIsRefusedBeforeAnyReviewOrCommand(string subnet, string gateway)
    {
        var model = ReadyModel("alpha");

        var created = await model.CreateAsync(
            new("beta", subnet, gateway),
            (_, _) => throw new InvalidOperationException("The review must not open."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default);

        Assert.False(created);
        Assert.Equal("Network not created", model.Outcome.Title);
        Assert.Equal("Nothing was changed.", model.Outcome.Message);
    }

    [Fact]
    public async Task AnOlderClientIsRefusedBeforeAnyReviewOrCommand()
    {
        var model = ReadyModel("alpha");

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => throw new InvalidOperationException("The review must not open."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            older, default);

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Informational, "Network not created",
            "Creating networks needs WSLc 3.1.0 or later.", false), model.Outcome.Current);
    }

    [Fact]
    public async Task AStaleListIsRefusedBeforeAnyReviewOrCommand()
    {
        var model = ReadyModel("alpha");
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => throw new IOException(), default);
        Assert.False(model.CanCreate);
        Assert.Equal("Read the networks first, so PodWin can check the name.", model.CreateUnavailableReason);

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => throw new InvalidOperationException("The review must not open."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default);

        Assert.False(created);
        Assert.Equal("Network not created", model.Outcome.Title);
        Assert.Equal("The network list isn't current. Nothing was changed.", model.Outcome.Message);
    }

    [Fact]
    public async Task ASessionSwitchedAfterTheReviewStopsTheCommand()
    {
        var model = ReadyModel("alpha");

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) =>
            {
                model.SetSessionConnected(new RuntimeSession(71, "Other"));
                return Task.FromResult(true);
            },
            (_, _, _) => throw new InvalidOperationException("The other session must not get the command."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default);

        Assert.False(created);
        Assert.Equal("Network not created", model.Outcome.Title);
        Assert.Equal("The network list isn't current. Nothing was changed.", model.Outcome.Message);
    }

    [Fact]
    public async Task AnOwnerThatWentAwayAfterTheReviewStopsTheCommand()
    {
        var source = new Reader();
        var model = ReadyModel(source, "alpha");

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) =>
            {
                source.Target = null;
                return Task.FromResult(true);
            },
            (_, _, _) => throw new InvalidOperationException("Nothing may run without the owner."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default);

        Assert.False(created);
        Assert.Equal("Network not created", model.Outcome.Title);
    }

    [Fact]
    public async Task WslcSayingItExistsIsReportedAsNothingChangedAndNotAsSuccess()
    {
        var model = ReadyModel("alpha");
        var reads = 0;

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.AlreadyExists, false, "")),
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory("alpha", "beta"));
            },
            capable, default);

        Assert.False(created);
        Assert.Equal(1, reads);
        Assert.Equal(new(OutcomeSeverity.Error, "Network not created",
            "A network named beta already exists. PodWin changed nothing.", false), model.Outcome.Current);
    }

    [Fact]
    public async Task AFailedCreateIsNeverReportedAsSuccess()
    {
        var model = ReadyModel("alpha");

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Failed, false, "")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default);

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Error, "Network not created",
            "WSLc reported a failure for beta. Its state may have changed. Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task ACreateThatEndedBeforeItsCommandSaysNothingRanAndNeverBlamesWslc()
    {
        var model = ReadyModel("alpha");

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.NotAttempted, false, "")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default);

        Assert.False(created);
        Assert.Equal("Network not created", model.Outcome.Title);
        Assert.Equal("Nothing was changed.", model.Outcome.Message);
        Assert.DoesNotContain("WSLc reported", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CommandNotStartedReason.Connection,
        "PodWin ran no command, because the connection to the session changed. Nothing was changed.")]
    [InlineData(CommandNotStartedReason.Requirements,
        "PodWin ran no command, because this PC or WSLc no longer meets a requirement. Nothing was changed.")]
    public async Task ACheckThatStopsTheCreateBeforeItsCommandSaysThatNothingRanAndWhyAndReadsNothing(
        CommandNotStartedReason reason, string message)
    {
        var model = ReadyModel("alpha");

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new CommandNotStartedException(reason, new IOException()),
            _ => throw new InvalidOperationException("Nothing ran, so there is nothing to read again."),
            capable, default);

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Informational, "Network not created", message, false), model.Outcome.Current);
        Assert.Equal(NetworkInventoryState.Ready, model.State);
        Assert.DoesNotContain(model.Items, row => row.Name == "beta");
    }

    [Fact]
    public async Task AnExecutorThatThrowsLeavesTheResultUnknownAfterTheListIsRead()
    {
        var model = ReadyModel("alpha");
        var reads = 0;

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new InvalidOperationException("Executor failed."),
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory("alpha"));
            },
            capable, default);

        Assert.False(created);
        Assert.Equal(1, reads);
        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.DoesNotContain("Executor failed", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACreateThatSucceededButWhoseListReadFailedNamesBothResultsAndShowsNothing()
    {
        var model = ReadyModel("alpha");
        var shown = 0;
        model.CreatedRowShown += (_, _) => shown++;

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => throw new IOException("Inventory refresh failed."),
            capable, default);

        Assert.False(created);
        Assert.Equal(0, shown);
        Assert.Equal(new(OutcomeSeverity.Warning, "Network beta created. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.Equal(NetworkInventoryState.Failed, model.State);
        Assert.False(model.CanCreate);
        Assert.Empty(model.Items);
    }

    [Fact]
    public async Task ACanceledRunIsNotReportedAsAResult()
    {
        var model = ReadyModel("alpha");
        using var source = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, token) =>
            {
                source.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta"));
            },
            _ => Task.FromResult(Inventory("alpha", "beta")),
            capable, source.Token));

        Assert.False(model.Outcome.IsOpen);
    }

    [Fact]
    public async Task StartingAnotherCreateClosesThePreviousResult()
    {
        var model = ReadyModel("alpha");
        await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha", "beta")),
            capable, default);
        Assert.True(model.Outcome.IsOpen);

        await model.CreateAsync(
            new("gamma"),
            (_, _) => Task.FromResult(false),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default);

        Assert.False(model.Outcome.IsOpen);
    }

    [Fact]
    public async Task ANetworkThatWslcCreatedButTheListDoesNotShowYetIsNeverCalledPlainlyCreated()
    {
        var clock = new Clock();
        var model = ReadyModel(clock, "alpha");

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default);

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Warning, "Network beta created. The list doesn't show it yet.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);

        // The list catches up on the next read, and the result says so.
        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha", "beta")), default);
        Assert.Equal(new(OutcomeSeverity.Success, "Network beta created", "Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task AListThatStillLacksTheNetworkKeepsTheWarningAfterTheNextRead()
    {
        var clock = new Clock();
        var model = ReadyModel(clock, "alpha");
        await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default);

        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha")), default);

        Assert.Equal(new(OutcomeSeverity.Warning, "Network beta created. The list doesn't show it yet.",
            "Inventory refreshed.", false), model.Outcome.Current);
    }

    // The page scrolls to a new row only when it is told. A create whose list read worked at once tells it, and so does the
    // read that settles a create whose list read failed.
    [Fact]
    public async Task TheReadThatSettlesACreateWhoseListReadFailedShowsTheNewRowOnceAndFromTheFinalList()
    {
        var clock = new Clock();
        var model = ReadyModel(clock, "alpha");
        var shown = new List<NetworkListItem>();
        model.CreatedRowShown += (_, row) => shown.Add(row);
        await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => throw new IOException("Inventory refresh failed."),
            capable, default);
        Assert.Empty(shown);

        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha", "beta")), default);

        // The page is asked about a row of the list that is on screen now, not about one that the last pass replaced.
        var row = Assert.Single(shown);
        Assert.Equal("beta", row.Name);
        Assert.Contains(row, model.Items, ReferenceEqualityComparer.Instance);
        Assert.Equal(new(OutcomeSeverity.Success, "Network beta created", "Inventory refreshed.", false),
            model.Outcome.Current);

        // A read after that is no news about the create.
        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha", "beta")), default);
        Assert.Single(shown);
    }

    // A filter that was already there when the result appeared is cleared, as it is when the list is read at once: the person
    // has not changed anything since, so the new row must not stay hidden.
    [Fact]
    public async Task TheReadThatSettlesACreateClearsAFilterThatWasThereBeforeTheResultAndHidesTheNewRow()
    {
        var clock = new Clock();
        var model = ReadyModel(clock, "alpha");
        model.SearchText = "alpha";
        NetworkListItem? shown = null;
        model.CreatedRowShown += (_, row) => shown = row;
        await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => throw new IOException("Inventory refresh failed."),
            capable, default);

        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha", "beta")), default);

        Assert.Equal("", model.SearchText);
        Assert.Equal(2, model.Items.Count);
        Assert.Equal("beta", shown!.Name);
        Assert.Contains(shown, model.Items, ReferenceEqualityComparer.Instance);
    }

    [Fact]
    public async Task AReadThatDoesNotSettleACreateAsCreatedShowsNoRow()
    {
        var clock = new Clock();
        var model = ReadyModel(clock, "alpha");
        var shown = 0;
        model.CreatedRowShown += (_, _) => shown++;

        // The list that lags still lacks the network when it is read again.
        await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default);
        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha")), default);
        Assert.Equal(0, shown);

        // A result that WSLc left unknown is never called created, also when the list shows the network.
        await model.CreateAsync(
            new("gamma"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new TimeoutException(),
            _ => throw new IOException("Inventory refresh failed."),
            capable, default);
        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha", "gamma")), default);
        Assert.Equal(0, shown);
    }

    // After a late list the person may filter or sort before they press Refresh. The read that settles the result then takes
    // nothing back from them: it clears no filter and moves no list. The result still says what the list shows.
    [Theory]
    [InlineData("filter")]
    [InlineData("sort")]
    [InlineData("neither")]
    public async Task APersonWhoFiltersOrSortsAfterALateListIsNotMovedByTheReadThatSettlesTheResult(string change)
    {
        var clock = new Clock();
        var model = ReadyModel(clock, "alpha");
        var shown = new List<NetworkListItem>();
        model.CreatedRowShown += (_, row) => shown.Add(row);
        await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default);
        Assert.Equal("Network beta created. The list doesn't show it yet.", model.Outcome.Title);
        if (change == "filter")
            model.SearchText = "alpha";
        else if (change == "sort")
            model.SortIndex = 1;

        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha", "beta")), default);

        Assert.Equal(new(OutcomeSeverity.Success, "Network beta created", "Inventory refreshed.", false), model.Outcome.Current);
        if (change == "neither")
        {
            Assert.Equal("beta", Assert.Single(shown).Name);
            return;
        }

        Assert.Empty(shown);
        Assert.Equal(change == "filter" ? "alpha" : "", model.SearchText);
        Assert.Equal(change == "sort" ? 1 : 0, model.SortIndex);
        string[] visible = change == "filter" ? ["alpha"] : ["beta", "alpha"];
        Assert.Equal(visible, model.Items.Select(row => row.Name));
    }

    [Theory]
    [InlineData(true, "PodWin couldn't confirm whether WSLc created beta. The list shows it. Inventory refreshed.")]
    [InlineData(false, "PodWin couldn't confirm whether WSLc created beta. The list doesn't show it. Inventory refreshed.")]
    public async Task AnUnknownResultSaysWhatTheListShowedAndTheCommandRunsOnlyOnce(bool listed, string message)
    {
        var model = ReadyModel("alpha");
        var commands = 0;

        var created = await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) =>
            {
                commands++;
                return Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Unknown, false, ""));
            },
            _ => Task.FromResult(listed ? Inventory("alpha", "beta") : Inventory("alpha")),
            capable, default);

        Assert.False(created);
        Assert.Equal(1, commands);
        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown", message, false), model.Outcome.Current);
    }

    [Fact]
    public async Task AnUnknownResultWhoseListReadFailedSaysWhatTheNextReadFinds()
    {
        var clock = new Clock();
        var model = ReadyModel(clock, "alpha");

        await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new TimeoutException(),
            _ => throw new IOException("The list could not be read."),
            capable, default);

        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown",
            "PodWin couldn't confirm what happened to beta. Check the list before you continue. " +
            "Inventory refresh failed. Refresh inventory to see the current list.", true), model.Outcome.Current);

        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("alpha", "beta")), default);

        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown",
            "PodWin couldn't confirm whether WSLc created beta. The list shows it. Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task ADeleteAfterAnUnsettledCreateKeepsItsOwnResultOnTheNextRead()
    {
        var clock = new Clock();
        var model = ReadyModel(clock, "alpha");
        await model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default);

        await model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new NetworkMutationExecutionResult(NetworkMutationStatus.Succeeded, false, "")),
            _ => throw new IOException("The list could not be read."),
            capable, default);
        Assert.Equal("Network deleted. Inventory refresh failed.", model.Outcome.Title);

        clock.Advance();
        await model.RefreshAsync(capable, new Consent(true), (_, _, _) => Task.FromResult(Inventory("beta")), default);

        Assert.Equal(new(OutcomeSeverity.Success, "Network deleted", "Inventory refreshed.", false), model.Outcome.Current);
    }

    private static NetworkCreateViewModel Form(params string[] names) =>
        new(LocalizationTests.English, Inventory(names), capable);

    private static NetworksViewModel ReadyModel(params string[] names) => ReadyModel(new Reader(), names);

    private static NetworksViewModel ReadyModel(Clock clock, params string[] names) =>
        ReadyModel(new Reader(), clock, names);

    private static NetworksViewModel ReadyModel(Reader reader, params string[] names) =>
        ReadyModel(reader, new Clock(), names);

    private static NetworksViewModel ReadyModel(Reader reader, Clock clock, params string[] names)
    {
        var model = new NetworksViewModel(LocalizationTests.English, reader, () => true, () => clock.Now);
        model.SetSessionConnected(session);
        model.UpdateAvailability();
        model.Apply(Inventory(names), capable);
        return model;
    }

    private static NetworkMutationInventory Inventory(params string[] names) =>
        new(session, names.Select((name, index) => new NetworkMutationInventoryItem(new NetworkInspect
        {
            Id = (name + new string((char)('a' + index), 64))[..64].Replace('-', 'a'), Name = name, Created = "",
            Driver = "bridge", Scope = "local", EnableIPv4 = true, EnableIPv6 = false, Internal = false,
            Attachable = false, Ingress = false, ConfigOnly = false, ConfigFrom = new() { Network = "" },
            IPAM = new() { Driver = "default", Options = [] }, Options = [], Labels = [], Containers = [],
            Status = JsonSerializer.SerializeToElement(new { })
        }, 0)).ToArray());

    // The window and the banner read the same clock, so a later read can be told apart from the result it settles.
    private sealed class Clock
    {
        public DateTimeOffset Now { get; private set; } = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        public void Advance() => Now = Now.AddMinutes(5);
    }

    private sealed class Reader : INetworkReader
    {
        public RuntimeSession? Target { get; set; } = session;

        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext capability, CancellationToken token) =>
            throw new InvalidOperationException("The create flow reads through the mutation inventory.");
    }

    // What the page reads from the owner when the window is connected to another session.
    private sealed class ObservingReader(IReadOnlyList<NetworkInspect> networks) : INetworkReader
    {
        public RuntimeSession? Target => session;

        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext capability, CancellationToken token) =>
            Task.FromResult(networks);
    }

    private sealed class Consent(bool accept) : INetworkReadConsent
    {
        public Task<bool> ConfirmAsync(RuntimeSession exactTarget, CancellationToken token) => Task.FromResult(accept);
    }
}
