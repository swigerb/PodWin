using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RunFieldErrorTextTests
{
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];
    private const string generic = "ContainerRunErrorGeneric";

    private static readonly ResourceStrings marked = new(key => $"«{key}»");

    private static RunConfigurationErrorCode[] Codes =>
        [.. Enum.GetValues<RunConfigurationErrorCode>().Where(c => c != RunConfigurationErrorCode.Unspecified)];

    private static string[] AllKeys => [.. Codes.Select(RunFieldErrorText.Key), generic];

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);

    private static RunConfigurationError Error(RunConfigurationErrorCode code, string field = "Field") =>
        new(field, "Core English message for " + code, code);

    [Fact]
    public void EveryCodeMapsToANonGenericKeyExceptUnspecified()
    {
        var keys = new List<string>();
        foreach (var code in Codes)
        {
            var key = RunFieldErrorText.Key(code);
            Assert.NotEqual(generic, key);
            Assert.Equal("ContainerRunError" + code, key);
            keys.Add(key);
        }

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(48, keys.Count);
        Assert.Equal(generic, RunFieldErrorText.Key(RunConfigurationErrorCode.Unspecified));
    }

    [Theory]
    [InlineData(999)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void UnknownCodeFallsBackToGeneric(int value) =>
        Assert.Equal(generic, RunFieldErrorText.Key((RunConfigurationErrorCode)value));

    [Fact]
    public void EveryMappedKeyExistsWithTextInEveryLocale()
    {
        Assert.Equal(49, AllKeys.Length);
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            foreach (var key in AllKeys)
                Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(key)), $"{locale} {key}");
            Assert.DoesNotContain(resources.Keys, key =>
                key.StartsWith("ContainerRunError", StringComparison.Ordinal) && !AllKeys.Contains(key));
        }
    }

    [Fact]
    public void EveryLocaleTextKeepsTechnicalTokensAndNegation()
    {
        var english = Resources("en-US");
        foreach (var locale in locales.Skip(1))
        {
            var resources = Resources(locale);
            foreach (var key in AllKeys)
            {
                foreach (var token in new[] { "127.0.0.1", "65535", "TCP", "sha256", "WSLc", "PodWin" })
                    if (english[key].Contains(token, StringComparison.Ordinal))
                        Assert.Contains(token, resources[key], StringComparison.Ordinal);
                if (Regex.IsMatch(english[key], @"\b(?:no|not|can't|isn't|aren't|hasn't)\b"))
                    Assert.True(
                        Regex.IsMatch(resources[key], NegationPattern(locale), RegexOptions.IgnoreCase),
                        $"{locale} {key} drops the negation");
                Assert.Equal(
                    Regex.Matches(english[key], @"\(.\)").Select(m => m.Value),
                    Regex.Matches(resources[key], @"\(.\)").Select(m => m.Value));
            }
        }
    }

    [Fact]
    public void EveryLocaleTextDiffersFromEnglishAndFromEveryOtherLocale()
    {
        var all = locales.ToDictionary(locale => locale, Resources);
        foreach (var key in AllKeys)
            Assert.Equal(locales.Length, locales.Select(l => all[l][key]).Distinct(StringComparer.Ordinal).Count());
    }

    private static string NegationPattern(string locale) => locale switch
    {
        "de-DE" => @"(?<![\p{L}])(?:nicht|nie|keine?|keinen|keiner|keinem)(?![\p{L}])",
        "es-ES" => @"(?<![\p{L}])(?:no|ni)(?![\p{L}])",
        "fr-FR" => @"(?<![\p{L}])(?:ne|pas|ni)(?![\p{L}])|(?<![\p{L}])n[’']",
        _ => @"ない|ません"
    };

    public static TheoryData<RunConfigurationErrorCode, string> FieldOfEveryCode
    {
        get
        {
            var fields = new TheoryData<RunConfigurationErrorCode, string>();
            foreach (var code in Codes)
                fields.Add(code, code switch
                {
                    RunConfigurationErrorCode.NameRequired or RunConfigurationErrorCode.NameInvalid or
                        RunConfigurationErrorCode.NameInUse =>
                        nameof(RunFormMessages.Name),
                    RunConfigurationErrorCode.CommandArgumentEmpty or RunConfigurationErrorCode.CommandArgumentInvalid =>
                        nameof(RunFormMessages.Arguments),
                    RunConfigurationErrorCode.PortContainerPortOutOfRange => nameof(RunFormMessages.ContainerPort),
                    RunConfigurationErrorCode.WorkingDirectoryInvalid => nameof(RunFormMessages.WorkingDirectory),
                    RunConfigurationErrorCode.RestartPolicyUnavailable => nameof(RunFormMessages.Restart),
                    _ when code.ToString().StartsWith("Port", StringComparison.Ordinal) => nameof(RunFormMessages.HostPort),
                    _ => nameof(RunFormMessages.General)
                });
            return fields;
        }
    }

    [Theory]
    [MemberData(nameof(FieldOfEveryCode))]
    public void EveryErrorAppearsBesideItsOwnFieldInEveryLocale(RunConfigurationErrorCode code, string field)
    {
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            var messages = RunFieldErrorText.ByField(
                new ResourceStrings(key => resources[key]), [Error(code) with { Index = 2 }]);
            var shown = typeof(RunFormMessages).GetProperties()
                .Where(property => property.PropertyType == typeof(string) && property.Name != nameof(RunFormMessages.First))
                .Select(property => (property.Name, Text: (string)property.GetValue(messages)!))
                .Where(item => item.Text.Length > 0);

            var (name, text) = Assert.Single(shown);
            Assert.Equal(field, name);
            Assert.Equal(text, messages.First);
            Assert.DoesNotContain("Core English", text, StringComparison.Ordinal);
            Assert.DoesNotContain("{0}", text, StringComparison.Ordinal);
            if (code == RunConfigurationErrorCode.CommandArgumentEmpty)
                Assert.Contains("3", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void UnknownErrorsUseTheGenericMessageAboveTheFields() =>
        Assert.Equal(new RunFormMessages(General: "«" + generic + "»"),
            RunFieldErrorText.ByField(marked, [Error(RunConfigurationErrorCode.Unspecified)]));

    // A refused bind says "access denied" both for a range that Windows reserves and for a port that another program or
    // account holds for itself, and nothing tells the two apart. So the text may say no more than "reserved or held by another
    // program", and it names the port.
    [Theory]
    [InlineData("en-US", "reserved", "another program", "reserved by Windows")]
    [InlineData("de-DE", "reserviert", "anderen Programm", "von Windows reserviert")]
    [InlineData("es-ES", "reservado", "otro programa", "Windows reserva")]
    [InlineData("fr-FR", "réservé", "autre programme", "Windows réserve")]
    [InlineData("ja-JP", "予約", "別のプログラム", "Windows によって予約")]
    public void APortThatWindowsDoesNotLetPodWinUseIsNeverCalledReservedByWindowsAlone(
        string locale, string reserved, string held, string falseClaim)
    {
        var resources = Resources(locale);
        var text = resources["ContainerRunErrorPortHostPortReserved"];

        Assert.Contains(reserved, text, StringComparison.Ordinal);
        Assert.Contains(held, text, StringComparison.Ordinal);
        Assert.DoesNotContain(falseClaim, text, StringComparison.Ordinal);
        Assert.Contains("PodWin", text, StringComparison.Ordinal);
        Assert.Contains("{0}", text, StringComparison.Ordinal);

        var shown = RunFieldErrorText.ByField(
            new ResourceStrings(key => resources[key]),
            [Error(RunConfigurationErrorCode.PortHostPortReserved) with { Subject = "50001" }]).HostPort;
        Assert.Contains("50001", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEnglishTextOfAPortThatWindowsDoesNotLetPodWinUseIsExact() =>
        Assert.Equal(
            "Windows doesn't let PodWin use port {0}. It's reserved or held by another program. Enter a different host port.",
            Resources("en-US")["ContainerRunErrorPortHostPortReserved"]);

    // German, Spanish and French use the formal address. These are the forms of the informal address that a text of the Run
    // form slipped into once: the pronouns anywhere, and an imperative at the start of a sentence, such as "Revísala de nuevo".
    // The formal imperative is another word: "Revísela", "Prüfen Sie", "Vérifiez". A button that is an infinitive, such as
    // "Revisar", is neither.
    public static TheoryData<string, string> InformalAddress => new()
    {
        {
            "es-ES",
            @"(?<![\p{L}])(?:tu|tus|tú|ti|contigo|puedes|quieres|necesitas|debes|tienes)(?![\p{L}])|" +
            @"(?:^|[.!?¿¡:]\s+)(?:revisa|revísal[aeo]s?|elige|elígel[aeo]s?|escribe|quita|quítal[aeo]s?|actualiza|vuelve|" +
            @"comprueba|selecciona|intenta|inténtal[aeo]s?|pulsa|haz|etiquétal[aeo]s?|déjal[aeo]s?|abre|cierra|usa|acepta|" +
            @"elimina)(?![\p{L}])"
        },
        {
            "de-DE",
            @"(?<![\p{L}])(?:du|dich|dir|dein\w*|musst|kannst|willst|hast|bist)(?![\p{L}])|" +
            @"(?:^|[.!?:]\s+)(?:gib|wähle|prüfe|entferne|lösche|öffne|schließe|versuche|beachte|aktiviere|aktualisiere|" +
            @"akzeptiere|verwende|bestätige|lass|beginne|überprüfe)(?![\p{L}])"
        },
        {
            "fr-FR",
            @"(?<![\p{L}])(?:tu|toi|ton|ta|tes|peux|veux|dois)(?![\p{L}])|" +
            @"(?:^|[.!?:]\s+)(?:saisis|vérifie|choisis|supprime|essaie|réessaie|utilise|accepte|sélectionne|actualise|laisse|" +
            @"mets|ajoute|ferme|ouvre|entre|active|commence)(?![\p{L}])"
        }
    };

    [Theory]
    [MemberData(nameof(InformalAddress))]
    public void TheTextsOfTheRunFormUseTheFormalAddress(string locale, string informal)
    {
        var runTexts = Resources(locale).Where(item => item.Key.StartsWith("ContainerRun", StringComparison.Ordinal)).ToArray();

        Assert.True(runTexts.Length > 100, "The Run texts are missing.");
        Assert.All(runTexts, item => Assert.False(
            Regex.IsMatch(item.Value, informal, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            $"{locale} {item.Key} uses the informal address: {item.Value}"));
    }

    [Fact]
    public void SeveralProblemsWithOneFieldAreListedOnceEach()
    {
        var general = RunFieldErrorText.ByField(marked, [
            Error(RunConfigurationErrorCode.ImageDangling), Error(RunConfigurationErrorCode.CapabilityUnavailable, "A"),
            Error(RunConfigurationErrorCode.CapabilityUnavailable, "B")]).General;

        Assert.Equal("«ContainerRunErrorImageDangling»\n«ContainerRunErrorCapabilityUnavailable»", general);
    }

    [Theory]
    [InlineData(RunConfigurationErrorCode.NameRequired, RunConfigurationErrorCode.NameInvalid)]
    [InlineData(RunConfigurationErrorCode.CommandArgumentEmpty, RunConfigurationErrorCode.CommandArgumentInvalid)]
    [InlineData(RunConfigurationErrorCode.PortHostAddressNotLoopback, RunConfigurationErrorCode.PortMappingInvalid)]
    [InlineData(RunConfigurationErrorCode.PortHostPortOutOfRange, RunConfigurationErrorCode.PortMappingInvalid)]
    [InlineData(RunConfigurationErrorCode.PortContainerPortOutOfRange, RunConfigurationErrorCode.PortMappingInvalid)]
    [InlineData(RunConfigurationErrorCode.PortRangeNotSupported, RunConfigurationErrorCode.PortMappingInvalid)]
    [InlineData(RunConfigurationErrorCode.PortProtocolNotSupported, RunConfigurationErrorCode.PortMappingInvalid)]
    [InlineData(RunConfigurationErrorCode.PortsTooMany, RunConfigurationErrorCode.PortMappingInvalid)]
    public void APreciseMessageHidesTheGeneralOneInEitherOrder(
        RunConfigurationErrorCode precise, RunConfigurationErrorCode general)
    {
        var expected = RunFieldErrorText.ByField(marked, [Error(precise)]);

        Assert.Equal(expected, RunFieldErrorText.ByField(marked, [Error(precise), Error(general)]));
        Assert.Equal(expected, RunFieldErrorText.ByField(marked, [Error(general), Error(precise)]));
        Assert.NotEqual(new RunFormMessages(), RunFieldErrorText.ByField(marked, [Error(general)]));
    }

    [Fact]
    public void ByFieldRejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => RunFieldErrorText.ByField(null!, []));
        Assert.Throws<ArgumentNullException>(() => RunFieldErrorText.ByField(marked, null!));
    }

    [Fact]
    public void AnUntouchedFieldShowsOnlyTheReviewHint()
    {
        var model = Create(marked);
        Assert.Equal(new RunFormMessages(), model.Messages);
        Assert.Equal("«ContainerRunErrorNameRequired»", model.ReviewHint);

        model.Name = "demo";
        Assert.Equal(("", true), (model.ReviewHint, model.IsRunEnabled));

        model.Name = "";
        Assert.Equal("«ContainerRunErrorNameRequired»", model.Messages.Name);

        model.Name = "demo";
        model.PublishPort = true;
        Assert.Equal(new RunFormMessages(), model.Messages);
        Assert.Equal("«ContainerRunErrorPortHostPortOutOfRange»", model.ReviewHint);

        model.HostPort = 8080;
        Assert.Equal(new RunFormMessages(), model.Messages);
        Assert.Equal("«ContainerRunErrorPortContainerPortOutOfRange»", model.ReviewHint);

        model.HostPort = null;
        Assert.Equal(new RunFormMessages(HostPort: "«ContainerRunErrorPortHostPortOutOfRange»"), model.Messages);

        model.PublishPort = false;
        model.PublishPort = true;
        Assert.Equal(new RunFormMessages(), model.Messages);
    }

    [Theory]
    [InlineData("\n", 1)]
    [InlineData("sh\r\r-c", 2)]
    [InlineData("sh\r\n-c\r\n\r\necho ok\r\n\r\n", 3)]
    public void ABlankArgumentNamesItsLineAndClearsWhenItIsFixed(string arguments, int line)
    {
        var model = Create(LocalizationTests.English);
        model.Name = "demo";

        model.ArgumentsText = arguments;
        var expected = $"Line {line} is blank. Enter an argument or remove the line.";
        Assert.Equal(new RunFormMessages(Arguments: expected), model.Messages);
        Assert.Equal(expected, model.ReviewHint);

        model.ArgumentsText = "sh";
        Assert.Equal((new RunFormMessages(), ""), (model.Messages, model.ReviewHint));
    }

    [Fact]
    public void AnUnavailableRunExplainsItselfNextToTheDisabledButton()
    {
        var model = new ContainerRunViewModel(marked, image, target, capabilities, isAvailable: false, "Not on this PC.");
        Assert.Equal("Not on this PC.", model.ReviewHint);

        model.Name = "demo";
        Assert.False(model.IsRunEnabled);
        Assert.Equal("Not on this PC.", model.ReviewHint);
    }

    [Fact]
    public void TypingOnRaisesNoChangeWhileTheMessageStaysTheSame()
    {
        var model = Create(marked);
        model.Name = "demo";
        model.ArgumentsText = "sh\n\n";
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        model.ArgumentsText = "sh\n\n-c";
        Assert.DoesNotContain(nameof(ContainerRunViewModel.Messages), raised);
        Assert.DoesNotContain(nameof(ContainerRunViewModel.ReviewHint), raised);

        model.ArgumentsText = "sh\n-c";
        Assert.Contains(nameof(ContainerRunViewModel.Messages), raised);
        Assert.Contains(nameof(ContainerRunViewModel.ReviewHint), raised);
    }

    [Fact]
    public void ASettledMessageIsAnnouncedOnceUntilItClearsOrChanges()
    {
        var announcement = new SettledAnnouncement("shown when the form opened");

        Assert.False(announcement.IsNew("shown when the form opened"));
        Assert.True(announcement.IsNew("line 2"));
        Assert.False(announcement.IsNew("line 2"));
        Assert.True(announcement.IsNew("line 3"));
        Assert.False(announcement.IsNew(""));
        Assert.True(announcement.IsNew("line 3"));
    }

    [Fact]
    public void EachNewMessageInASettledSetIsAnnouncedOnceAndAgainOnlyAfterItClears()
    {
        var announcement = new SettledAnnouncement(["shown when the form opened"]);

        Assert.Empty(announcement.NewAmong(["shown when the form opened", ""]));
        Assert.Equal(["line 2"], announcement.NewAmong(["shown when the form opened", "line 2"]));
        Assert.Equal(["line 3", "line 4"], announcement.NewAmong(["line 2", "line 3", "line 4", "line 3"]));
        Assert.Empty(announcement.NewAmong(["line 4", "line 3"]));
        Assert.Empty(announcement.NewAmong([]));
        Assert.Equal(["line 3"], announcement.NewAmong(["line 3"]));
    }

    [Fact]
    public void ABlankArgumentIsAnnouncedWhileTheNameIsStillMissing()
    {
        const string name = "Enter a container name.";
        const string blank = "Line 1 is blank. Enter an argument or remove the line.";
        var model = Create(LocalizationTests.English);
        var announcement = new SettledAnnouncement(model.CurrentMessages);
        // The name is untouched, so only the Review hint asks for it.
        Assert.Equal([name], model.CurrentMessages);

        model.ArgumentsText = "\n";

        // The hint stays on the first message in the form. The new one is beside Arguments, and it has to be heard too.
        Assert.Equal(name, model.ReviewHint);
        Assert.Equal([blank], announcement.NewAmong(model.CurrentMessages));
        Assert.True(model.IsInReviewHint(name));
        Assert.False(model.IsInReviewHint(blank));
        Assert.Empty(announcement.NewAmong(model.CurrentMessages));

        // More typing doesn't repeat it, and it is new again after it cleared.
        model.ArgumentsText = "\n\n";
        Assert.Empty(announcement.NewAmong(model.CurrentMessages));
        model.ArgumentsText = "sh";
        Assert.Empty(announcement.NewAmong(model.CurrentMessages));
        model.ArgumentsText = "\n";
        Assert.Equal([blank], announcement.NewAmong(model.CurrentMessages));
    }

    public static TheoryData<string, string[]> FormRows => new()
    {
        { "empty-name", ["ContainerRunErrorNameRequired"] },
        { "invalid-name", ["ContainerRunErrorNameInvalid"] },
        { "empty-argument", ["ContainerRunErrorCommandArgumentEmpty"] },
        { "dangling-image", ["ContainerRunErrorImageReferenceInvalid", "ContainerRunErrorImageDangling"] },
        { "host-port-out-of-range", ["ContainerRunErrorPortHostPortOutOfRange"] },
        { "container-port-out-of-range", ["ContainerRunErrorPortContainerPortOutOfRange"] },
        { "only-host-port", ["ContainerRunErrorPortContainerPortOutOfRange"] },
        { "only-container-port", ["ContainerRunErrorPortHostPortOutOfRange"] },
        { "capability-refusal", ["ContainerRunErrorCapabilityUnavailable"] },
        { "unreviewed-client", ["ContainerRunErrorClientVersionUnreviewed"] }
    };

    [Theory]
    [MemberData(nameof(FormRows))]
    public void FormReachableRowsShowTheExactLocalizedKey(string row, string[] keys)
    {
        var model = FormFor(row);

        Assert.Equal(string.Join('\n', keys.Select(key => "«" + key + "»")), model.ReviewHint);
        Assert.Null(model.Plan);
        Assert.All(model.Errors, error =>
            Assert.DoesNotContain(error.Message, model.ReviewHint, StringComparison.Ordinal));
    }

    private static readonly ImageSummary image = new(
        "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
        "synthetic/run", "latest", "1");
    private static readonly RuntimeSession target = new(7, "owned");
    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static ContainerRunViewModel Create(
        IUiStrings strings, ImageSummary? row = null, RuntimeCapabilityContext? context = null) =>
        new(strings, row ?? image, target, context ?? capabilities);

    private static ContainerRunViewModel FormFor(string row, IUiStrings? strings = null)
    {
        strings ??= marked;
        var model = row switch
        {
            "dangling-image" => Create(strings, new ImageSummary(image.Id, "<none>", "<none>", "1")),
            "capability-refusal" => Create(strings, context: capabilities with { WindowsBuild = 100 }),
            "unreviewed-client" => Create(strings, context: capabilities with { ClientVersion = "3.0.2" }),
            _ => Create(strings)
        };
        model.Name = row == "empty-name" ? "" : row == "invalid-name" ? "-bad" : "demo";
        switch (row)
        {
            case "empty-argument":
                model.ArgumentsText = "\n";
                break;
            case "host-port-out-of-range":
                model.PublishPort = true;
                model.HostPort = 70000;
                model.ContainerPort = 80;
                break;
            case "container-port-out-of-range":
                model.PublishPort = true;
                model.HostPort = 8080;
                model.ContainerPort = 70000;
                break;
            case "only-host-port":
                model.PublishPort = true;
                model.HostPort = 8080;
                break;
            case "only-container-port":
                model.PublishPort = true;
                model.ContainerPort = 80;
                break;
        }

        return model;
    }
}
