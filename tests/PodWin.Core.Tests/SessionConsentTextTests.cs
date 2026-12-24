using System.Globalization;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionConsentTextTests
{
    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void CreateConsentIsChannelSpecificAndPointsToTheShippedGuide(RuntimeChannel channel)
    {
        var content = SessionConsentText.Create(
            LocalizationTests.English, new SessionCreationRequest("alpha-7", 2, 2048), channel);

        var expected = LocalizationTests.English.GetString(channel == RuntimeChannel.Direct
            ? "SessionLaunchCreateConnectExplanation"
            : "SessionLaunchCreateConnectExplanationStore");
        Assert.Equal(expected, content.Explanation);
        Assert.Contains("CPU, memory, and disk space", content.Explanation);
        Assert.Contains("PodWin never deletes the retained disk or ownership record", content.Explanation);
        Assert.Contains("Stored data section of the user guide", content.Explanation);
        Assert.Contains("1. create", content.Explanation);
        Assert.Contains("2. verify", content.Explanation);
        Assert.Contains("3. read", content.Explanation);
        Assert.Contains("default and external sessions are not used", content.Explanation);
        Assert.DoesNotContain("installer-lifecycle.rst", content.Explanation);
        Assert.DoesNotContain(channel == RuntimeChannel.Direct
            ? @"%USERPROFILE%\.podwin\PodWin.Sessions.Store"
            : @"%LOCALAPPDATA%\PodWin.Sessions.Direct", content.Explanation);
    }

    private static readonly SandboxConfig sandboxConsentConfig =
        new("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);

    [Fact]
    public void ConnectUsesTheSessionNameAndExactIdentity()
    {
        var content = SessionConsentText.Connect(LocalizationTests.English, new RuntimeSession(70, "alpha-7"));

        Assert.Equal("Connect to alpha-7?", content.Title);
        Assert.Equal(2, content.Fields.Length);
        Assert.Equal("Session", content.Fields[0].Label);
        Assert.Equal("alpha-7", content.Fields[0].Value);
        Assert.Equal("Session ID", content.Fields[1].Label);
        Assert.Equal("70", content.Fields[1].Value);
        Assert.True(content.Fields[1].Monospace);
        Assert.Equal(LocalizationTests.English.GetString("ShellConnectMessage"), content.Explanation);
        Assert.DoesNotContain("alpha-7", content.Explanation);
        Assert.Equal("Connect", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
    }

    [Fact]
    public void SwitchKeepsTheConnectConsentAndNamesTheConnectionItWillClear()
    {
        var target = new RuntimeSession(70, "alpha-7");
        var current = new RuntimeSession(69, "UI smoke");
        var connect = SessionConsentText.Connect(LocalizationTests.English, target);

        var content = SessionConsentText.Switch(LocalizationTests.English, target, current);

        Assert.Equal(connect.Title, content.Title);
        Assert.Equal(connect.Fields.ToArray(), content.Fields.ToArray());
        Assert.Equal(connect.PrimaryButton, content.PrimaryButton);
        Assert.Equal(connect.CloseButton, content.CloseButton);
        Assert.StartsWith("PodWin disconnects from UI smoke first.", content.Explanation);
        Assert.EndsWith(connect.Explanation, content.Explanation);
    }

    [Fact]
    public void WindowCloseConsentUsesTheCurrentOwnedSessionState()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.Contains(
            "ConfirmCloseAsync(SessionConsentText.Exit(strings, target, sessionFlow.State, openShells.Counts));",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SessionIdFollowsCurrentCultureGrouping()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var content = SessionConsentText.NetworkRead(LocalizationTests.English, new RuntimeSession(1234567, "PodWin"));

            Assert.Equal((1234567L).ToString(CultureInfo.CurrentCulture), content.Fields[1].Value);
            Assert.Equal("de-DE", CultureInfo.CurrentCulture.Name);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void NetworkReadUsesTheNetworkConfirmationWording()
    {
        var content = SessionConsentText.NetworkRead(LocalizationTests.English, new RuntimeSession(70, "alpha-7"));

        Assert.Equal(LocalizationTests.English.GetString("NetworksConfirmTitle"), content.Title);
        Assert.Equal("alpha-7", content.Fields[0].Value);
        Assert.Equal("70", content.Fields[1].Value);
        Assert.Equal(LocalizationTests.English.GetString("NetworksConfirmExplanation"), content.Explanation);
        Assert.Equal(LocalizationTests.English.GetString("NetworksConfirmRead"), content.PrimaryButton);
        Assert.Equal(LocalizationTests.English.GetString("NetworksConfirmCancel"), content.CloseButton);
    }

    [Fact]
    public void ConnectWordingIsPinnedInEnglish()
    {
        Assert.Equal("Connect to {0}?", LocalizationTests.English.GetString("ShellConnectTitle"));
        Assert.Equal(
            "PodWin will read containers, images, and volumes in this existing WSLc session. WSLc may start its VM and consume system resources. No containers will be created, started, stopped, or removed.",
            LocalizationTests.English.GetString("ShellConnectMessage"));
        Assert.Equal("Connect", LocalizationTests.English.GetString("ShellConnectConfirm"));
    }

    [Fact]
    public void PseudoLocalizedStringsReachTheConsentContent()
    {
        var pseudo = new ResourceStrings(key => LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString(key)));

        var content = SessionConsentText.Connect(pseudo, new RuntimeSession(70, "UI smoke"));
        var switched = SessionConsentText.Switch(
            pseudo, new RuntimeSession(70, "alpha-7"), new RuntimeSession(69, "UI smoke"));
        var storeCreate = SessionConsentText.Create(
            pseudo, new SessionCreationRequest("PodWinStore", 2, 2048), RuntimeChannel.Store);

        Assert.Equal(LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString("ShellConnectMessage")), content.Explanation);
        Assert.StartsWith(
            string.Format(
                CultureInfo.CurrentCulture,
                LocalizationTests.PseudoLocalize(
                    LocalizationTests.English.GetString("ShellSwitchConnectMessage")),
                "UI smoke"),
            switched.Explanation);
        Assert.Equal(LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString("ShellConnectConfirm")), content.PrimaryButton);
        Assert.Equal(LocalizationTests.PseudoLocalize(
            LocalizationTests.English.GetString(            "SessionLaunchCreateConnectExplanationStore")), storeCreate.Explanation);
    }

    [Fact]
    public void RetainedStorageErrorNamesItsRealUserGuideSection()
    {
        Assert.Equal(
            "The existing {0} path does not have the required private access policy. Choose Repair access, or open the user guide for manual steps.",
            LocalizationTests.English.GetString("SessionStoragePrivateRootUnavailable"));
        Assert.DoesNotContain(
            "troubleshooting.rst",
            LocalizationTests.English.GetString("SessionStoragePrivateRootUnavailable"),
            StringComparison.Ordinal);

        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var content = SessionConsentText.Create(
                LocalizationTests.English,
                new SessionCreationRequest("alpha-7", 2, 2048),
                channel);
            Assert.Contains("Stored data section of the user guide", content.Explanation);
        }
    }

    [Fact]
    public void EmptyRootConsentNamesExactPathAndOnlyEmptyFolderDeletion()
    {
        var path = @"C:\Users\example\AppData\Local\PodWin.Sessions.Direct";

        var content = SessionConsentText.RemoveEmptySessionRoot(
            LocalizationTests.English, path);

        Assert.Equal(path, Assert.Single(content.Fields).Value);
        Assert.Contains(path, content.Explanation);
        Assert.Contains("only the empty folder", content.Explanation);
        Assert.Contains("Nothing else will be deleted", content.Explanation);
        Assert.Equal("Remove empty folder", content.PrimaryButton);
        Assert.Equal(ConsentTone.Caution, content.Tone);
    }

    [Fact]
    public void CreateListsSessionCpuAndMemoryAsFields()
    {
        var content = SessionConsentText.Create(
            LocalizationTests.English,
            new SessionCreationRequest("alpha-7", 2, 2048),
            RuntimeChannel.Direct);

        Assert.Equal("Create & connect 'alpha-7'?", content.Title);
        Assert.Equal(
            [("Session", "alpha-7"), ("CPUs", "2"), ("Memory", "2048 MiB")],
            content.Fields.Select(field => (field.Label, field.Value)));
        Assert.DoesNotContain("alpha-7", content.Explanation);
        Assert.DoesNotContain("2048", content.Explanation);
        Assert.Equal("Create & connect", content.PrimaryButton);
        Assert.Contains("1. create", content.Explanation);
        Assert.Contains("2. verify", content.Explanation);
        Assert.Contains("3. read", content.Explanation);
    }

    [Fact]
    public void ReconnectConsentEnumeratesReopenVerifyAndInventoryRead()
    {
        var content = SessionConsentText.Reconnect(
            LocalizationTests.English, new SessionCreationRequest("PodWin", 2, 2048));

        Assert.Equal("Reconnect & connect to 'PodWin'?", content.Title);
        Assert.Equal("Reconnect & connect", content.PrimaryButton);
        Assert.Contains("1. reopen", content.Explanation);
        Assert.Contains("2. verify", content.Explanation);
        Assert.Contains("3. read", content.Explanation);
        Assert.Equal("Cancel", content.CloseButton);
    }

    [Fact]
    public void TerminateAndExitIdentifyTheExactSession()
    {
        var target = new RuntimeSession(70, "alpha-7");

        var terminate = SessionConsentText.Terminate(LocalizationTests.English, target);
        Assert.Equal(
            [("Session", "alpha-7"), ("Session ID", "70")],
            terminate.Fields.Select(field => (field.Label, field.Value)));
        Assert.Equal(ConsentTone.Caution, terminate.Tone);
        Assert.Contains("in-memory data is lost", terminate.Explanation);

        var exit = SessionConsentText.Exit(LocalizationTests.English, target, SessionState.Running);
        Assert.Equal(
            [("Session", "alpha-7"), ("Session ID", "70")],
            exit.Fields.Select(field => (field.Label, field.Value)));
        Assert.Equal(ConsentTone.Caution, exit.Tone);
        Assert.Contains("Disks are retained.", exit.Explanation);
        Assert.Contains("External sessions are not terminated.", exit.Explanation);

        var stopped = SessionConsentText.Exit(LocalizationTests.English, target, SessionState.Stopped);
        Assert.Equal(
            "This session is stopped. Closing releases PodWin's ownership of it. Disks are retained. External sessions are not terminated.",
            stopped.Explanation);
        Assert.Equal(
            LocalizationTests.English.GetString("OwnedSessionExitStoppedExplanation"),
            stopped.Explanation);
        Assert.DoesNotContain("may interrupt", stopped.Explanation, StringComparison.Ordinal);
        Assert.Equal("Close PodWin and release its session?", stopped.Title);
        Assert.Equal(ConsentTone.Caution, stopped.Tone);
        Assert.Equal("Release and close", stopped.PrimaryButton);
        Assert.Equal("Cancel", stopped.CloseButton);

        var unknown = SessionConsentText.Exit(LocalizationTests.English, target, SessionState.Unknown);
        Assert.Equal(
            LocalizationTests.English.GetString("OwnedSessionExitExplanation"),
            unknown.Explanation);
        Assert.Contains("PodWin's ownership of this session", unknown.Explanation);
    }

    [Fact]
    public void UnknownExitMarksIdentityUnconfirmed()
    {
        var content = SessionConsentText.UnknownExit(LocalizationTests.English, new SessionCreationRequest("alpha-7", 2, 2048));

        Assert.Equal("Close PodWin and release its session after an unknown outcome?", content.Title);
        Assert.Equal(
            [("Session", "alpha-7"), ("Session ID", "Not confirmed"), ("CPUs", "2"), ("Memory", "2048 MiB")],
            content.Fields.Select(field => (field.Label, field.Value)));
        Assert.StartsWith(
            "PodWin could not confirm the runtime identity or state of its requested session.",
            content.Explanation);
        Assert.Equal(ConsentTone.Caution, content.Tone);
    }

    [Fact]
    public void CheckStateUsesTheOpenerVerb()
    {
        var content = SessionConsentText.Observe(LocalizationTests.English, new RuntimeSession(70, "alpha-7"));

        Assert.Equal("Check state of alpha-7 (ID 70)?", content.Title);
        Assert.Equal(LocalizationTests.English.GetString("OwnedSessionObserveButton.Content"), content.PrimaryButton);
        Assert.Equal("Check state", content.PrimaryButton);
    }

    // A reopen was never asked to create a session, so its three texts for an unknown result say "opened" in every
    // language. Each is its own text, with the way forward of the text for a create.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void ThePairsOfTextsForAnUnknownResultDifferBetweenACreateAndAReopenInEveryLanguage(string locale)
    {
        var strings = StringsFor(locale);

        foreach (var (create, reopen) in new[]
        {
            ("FirstRunSessionResultUnknown", "FirstRunSessionResultUnknownReopen"),
            ("FirstRunSessionResultUnknownHeld", "FirstRunSessionResultUnknownReopenHeld"),
            ("SessionFlyoutGuidanceExternalHeld", "SessionFlyoutGuidanceExternalHeldReopen")
        })
        {
            Assert.False(string.IsNullOrWhiteSpace(strings.GetString(reopen)), $"{locale} {reopen}");
            Assert.NotEqual(strings.GetString(create), strings.GetString(reopen));
        }
    }

    private static ResourceStrings StringsFor(string locale)
    {
        var table = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!, StringComparer.Ordinal);
        return new ResourceStrings(key => table.TryGetValue(key, out var value) ? value : "");
    }

    // The consent that Check & connect and the switch's check replace promised that no container is touched. The two
    // that replace it keep that promise, in every language, because the person agrees to a VM start and a read of the
    // session and must know that nothing in it changes.
    [Theory]
    [InlineData("en-US", "No containers will be created, started, stopped, or removed.")]
    [InlineData("de-DE", "Es werden keine Container erstellt, gestartet, gestoppt oder entfernt.")]
    [InlineData("es-ES", "No se creará, iniciará, detendrá ni eliminará ningún contenedor.")]
    [InlineData("fr-FR", "Aucun conteneur ne sera créé, démarré, arrêté ou supprimé.")]
    [InlineData("ja-JP", "コンテナーの作成、起動、停止、削除は行いません。")]
    public void CheckAndConnectAndTheSwitchCheckPromiseThatNoContainerIsTouchedInEveryLanguage(
        string locale, string promise)
    {
        var strings = StringsFor(locale);

        foreach (var key in new[] { "SessionLaunchCheckConnectExplanation", "SessionSwitchCheckExplanation" })
            Assert.Contains(promise, strings.GetString(key), StringComparison.Ordinal);
    }

    [Fact]
    public void TheCheckAndConnectConsentAndTheSwitchReviewSayItBeforeWhatHappensWhenAStepFails()
    {
        const string promise = "No containers will be created, started, stopped, or removed.";
        var session = new RuntimeSession(70, "alpha-7");
        var check = SessionConsentText.CheckAndConnect(LocalizationTests.English, session);
        var review = SessionSwitchRules.Review(
            SessionSwitchPlan.Check, new RuntimeSession(69, "UI smoke"), null, null, session);
        var switchCheck = SessionConsentText.SwitchToPodWinSession(LocalizationTests.English, RuntimeChannel.Direct, review);

        Assert.Contains(promise, check.Explanation, StringComparison.Ordinal);
        Assert.Contains(promise, switchCheck.Explanation, StringComparison.Ordinal);
        // The promise comes before what happens when a step fails, so it is read with the list of steps.
        Assert.True(check.Explanation.IndexOf(promise, StringComparison.Ordinal) <
            check.Explanation.IndexOf("If a step fails", StringComparison.Ordinal));
        Assert.True(switchCheck.Explanation.IndexOf(promise, StringComparison.Ordinal) <
            switchCheck.Explanation.IndexOf("If a step fails", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Connect")]
    [InlineData("NetworkRead")]
    [InlineData("Create")]
    [InlineData("Reconnect")]
    [InlineData("Observe")]
    [InlineData("Terminate")]
    [InlineData("Exit")]
    [InlineData("ExitStopped")]
    [InlineData("UnknownExit")]
    [InlineData("SandboxEnable")]
    [InlineData("SandboxCreate")]
    [InlineData("SandboxExecute")]
    [InlineData("SandboxKill")]
    [InlineData("SandboxDestroy")]
    [InlineData("SandboxReclaim")]
    public void EveryConsentTitleNamesItsPrimaryVerb(string method)
    {
        var content = BuildConsent(method);

        var verb = content.PrimaryButton.Split(' ')[0];
        Assert.Contains(verb, content.Title, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Connect")]
    [InlineData("NetworkRead")]
    [InlineData("Create")]
    [InlineData("Reconnect")]
    [InlineData("Observe")]
    [InlineData("Terminate")]
    [InlineData("Exit")]
    [InlineData("ExitStopped")]
    [InlineData("UnknownExit")]
    public void ConsentTextComesFromLocalizedResources(string method)
    {
        var strings = LocalizationTests.English;
        var content = BuildConsent(method);

        Assert.False(string.IsNullOrWhiteSpace(content.Title));
        Assert.False(string.IsNullOrWhiteSpace(content.Explanation));
        Assert.False(string.IsNullOrWhiteSpace(content.PrimaryButton));
        Assert.Equal(strings.GetString(PrimaryKey(method)), content.PrimaryButton);
        Assert.Equal(strings.GetString(ExplanationKey(method)), content.Explanation);
    }

    private static ConsentContent BuildConsent(string method)
    {
        var strings = LocalizationTests.English;
        var request = new SessionCreationRequest("alpha-7", 2, 2048);
        var session = new RuntimeSession(70, "alpha-7");
        return method switch
        {
            "Connect" => SessionConsentText.Connect(strings, session),
            "NetworkRead" => SessionConsentText.NetworkRead(strings, session),
            "Create" => SessionConsentText.Create(strings, request, RuntimeChannel.Direct),
            "Reconnect" => SessionConsentText.Reconnect(strings, request),
            "Observe" => SessionConsentText.Observe(strings, session),
            "Terminate" => SessionConsentText.Terminate(strings, session),
            "Exit" => SessionConsentText.Exit(strings, session, SessionState.Running),
            "ExitStopped" => SessionConsentText.Exit(strings, session, SessionState.Stopped),
            "UnknownExit" => SessionConsentText.UnknownExit(strings, request),
            "SandboxEnable" => AgentMcpText.Enable(strings),
            "SandboxCreate" => AgentMcpText.Operation(
                strings, SandboxOperation.Create, sandboxConsentConfig, Guid.Empty, null, [],
                RuntimeChannel.Direct),
            "SandboxExecute" => AgentMcpText.Operation(
                strings, SandboxOperation.Execute, sandboxConsentConfig, Guid.Empty, "c1", ["echo"],
                RuntimeChannel.Direct),
            "SandboxKill" => AgentMcpText.Operation(
                strings, SandboxOperation.Kill, sandboxConsentConfig, Guid.Empty, "c1", [],
                RuntimeChannel.Direct),
            "SandboxDestroy" => AgentMcpText.Operation(
                strings, SandboxOperation.Destroy, sandboxConsentConfig, Guid.Empty, "c1", [],
                RuntimeChannel.Direct),
            "SandboxReclaim" => AgentMcpText.Operation(
                strings, SandboxOperation.Reclaim, sandboxConsentConfig, Guid.Empty, "c1", [],
                RuntimeChannel.Direct),
            _ => throw new ArgumentOutOfRangeException(nameof(method), method, null),
        };
    }

    private static string PrimaryKey(string method) => method switch
    {
        "Connect" => "ShellConnectConfirm",
        "NetworkRead" => "NetworksConfirmRead",
        "Create" => "SessionLaunchCreateConnectConfirm",
        "Reconnect" => "SessionLaunchReconnectConnectConfirm",
        "Observe" => "OwnedSessionObserveConfirm",
        "Terminate" => "SessionLaunchTerminateConfirm",
        _ => "OwnedSessionExitConfirm",
    };

    private static string ExplanationKey(string method) => method switch
    {
        "Connect" => "ShellConnectMessage",
        "NetworkRead" => "NetworksConfirmExplanation",
        "Create" => "SessionLaunchCreateConnectExplanation",
        "Reconnect" => "SessionLaunchReconnectConnectExplanation",
        "Observe" => "OwnedSessionObserveMessage",
        "Terminate" => "SessionLaunchTerminateExplanation",
        "Exit" => "OwnedSessionExitExplanation",
        "ExitStopped" => "OwnedSessionExitStoppedExplanation",
        _ => "OwnedSessionUnknownExitExplanation",
    };
}
