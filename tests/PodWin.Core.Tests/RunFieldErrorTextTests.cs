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
        Assert.Equal(20, keys.Count);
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
        Assert.Equal(21, AllKeys.Length);
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            foreach (var key in AllKeys)
                Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(key)), $"{locale} {key}");
            Assert.DoesNotContain(resources.Keys, key =>
                key.StartsWith("ContainerRunError", StringComparison.Ordinal) &&
                !key.StartsWith("ContainerRunErrors.", StringComparison.Ordinal) &&
                !AllKeys.Contains(key));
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

    [Fact]
    public void MessagesComeFromStringsNotCoreMessage()
    {
        var errors = Codes.Select(code => Error(code)).Append(new RunConfigurationError("x", "Core text", RunConfigurationErrorCode.Unspecified)).ToArray();

        var messages = RunFieldErrorText.Messages(marked, errors);

        Assert.All(messages, message =>
        {
            Assert.StartsWith("«ContainerRunError", message, StringComparison.Ordinal);
            Assert.DoesNotContain("Core", message, StringComparison.Ordinal);
        });
        Assert.Contains("«ContainerRunErrorCommandArgumentEmpty»", messages);
        Assert.Contains("«" + generic + "»", messages);
    }

    [Fact]
    public void DuplicateLocalizedMessagesAreShownOnce()
    {
        var capability = RunConfigurationErrorCode.CapabilityUnavailable;
        var repeated = RunFieldErrorText.Messages(
            marked, [Error(capability, "A"), Error(capability, "B"), Error(capability, "C")]);
        Assert.Equal(["«ContainerRunErrorCapabilityUnavailable»"], repeated);

        var sameText = new ResourceStrings(key => key is "ContainerRunErrorNameInvalid" or "ContainerRunErrorCommandArgumentEmpty" ? "same" : key);
        Assert.Equal(
            ["same", "ContainerRunErrorImageDangling"],
            RunFieldErrorText.Messages(sameText, [
                Error(RunConfigurationErrorCode.NameInvalid),
                Error(RunConfigurationErrorCode.CommandArgumentEmpty),
                Error(RunConfigurationErrorCode.ImageDangling)]));

        var differentCase = new ResourceStrings(key => key == "ContainerRunErrorNameInvalid" ? "Same" : "same");
        Assert.Equal(2, RunFieldErrorText.Messages(differentCase, [
            Error(RunConfigurationErrorCode.NameInvalid),
            Error(RunConfigurationErrorCode.CommandArgumentEmpty)]).Count);
    }

    [Fact]
    public void ErrorsKeepTheirOrderAfterDeduplication()
    {
        var result = RunFieldErrorText.Messages(marked, [
            Error(RunConfigurationErrorCode.PortsTooMany),
            Error(RunConfigurationErrorCode.ImageDangling),
            Error(RunConfigurationErrorCode.PortsTooMany),
            Error(RunConfigurationErrorCode.NameRequired)]);

        Assert.Equal(
            ["«ContainerRunErrorPortsTooMany»", "«ContainerRunErrorImageDangling»", "«ContainerRunErrorNameRequired»"],
            result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NameRequiredHidesNameInvalidInEitherOrder(bool invalidFirst)
    {
        RunConfigurationError[] both = invalidFirst
            ? [Error(RunConfigurationErrorCode.NameInvalid), Error(RunConfigurationErrorCode.NameRequired)]
            : [Error(RunConfigurationErrorCode.NameRequired), Error(RunConfigurationErrorCode.NameInvalid)];

        Assert.Equal(["«ContainerRunErrorNameRequired»"], RunFieldErrorText.Messages(marked, both));
        Assert.Equal(["«ContainerRunErrorNameInvalid»"],
            RunFieldErrorText.Messages(marked, [Error(RunConfigurationErrorCode.NameInvalid)]));
        Assert.Equal(["«ContainerRunErrorNameRequired»"],
            RunFieldErrorText.Messages(marked, [Error(RunConfigurationErrorCode.NameRequired)]));
    }

    [Theory]
    [InlineData(RunConfigurationErrorCode.PortHostAddressNotLoopback)]
    [InlineData(RunConfigurationErrorCode.PortHostPortOutOfRange)]
    [InlineData(RunConfigurationErrorCode.PortContainerPortOutOfRange)]
    [InlineData(RunConfigurationErrorCode.PortRangeNotSupported)]
    [InlineData(RunConfigurationErrorCode.PortProtocolNotSupported)]
    [InlineData(RunConfigurationErrorCode.PortsTooMany)]
    public void ASpecificPortErrorHidesPortMappingInvalid(RunConfigurationErrorCode specific)
    {
        var expected = new[] { "«" + RunFieldErrorText.Key(specific) + "»" };

        Assert.Equal(expected, RunFieldErrorText.Messages(
            marked, [Error(RunConfigurationErrorCode.PortMappingInvalid), Error(specific)]));
        Assert.Equal(expected, RunFieldErrorText.Messages(
            marked, [Error(specific), Error(RunConfigurationErrorCode.PortMappingInvalid)]));
    }

    [Fact]
    public void PortMappingInvalidAndRequiredStayWhenNoSpecificPortErrorIsPresent()
    {
        Assert.Equal(["«ContainerRunErrorPortMappingInvalid»"],
            RunFieldErrorText.Messages(marked, [Error(RunConfigurationErrorCode.PortMappingInvalid)]));
        Assert.Equal(["«ContainerRunErrorPortMappingRequired»"],
            RunFieldErrorText.Messages(marked, [Error(RunConfigurationErrorCode.PortMappingRequired)]));
        Assert.Equal(
            ["«ContainerRunErrorPortMappingInvalid»", "«ContainerRunErrorPortMappingRequired»"],
            RunFieldErrorText.Messages(marked, [
                Error(RunConfigurationErrorCode.PortMappingInvalid), Error(RunConfigurationErrorCode.PortMappingRequired)]));
        Assert.Equal(
            ["«ContainerRunErrorPortMappingRequired»", "«ContainerRunErrorPortProtocolNotSupported»"],
            RunFieldErrorText.Messages(marked, [
                Error(RunConfigurationErrorCode.PortMappingRequired), Error(RunConfigurationErrorCode.PortProtocolNotSupported)]));
        Assert.Equal(["«ContainerRunErrorNameInvalid»", "«ContainerRunErrorPortMappingInvalid»"],
            RunFieldErrorText.Messages(marked, [
                Error(RunConfigurationErrorCode.NameInvalid), Error(RunConfigurationErrorCode.PortMappingInvalid)]));
    }

    [Fact]
    public void MessagesRejectNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => RunFieldErrorText.Messages(null!, []));
        Assert.Throws<ArgumentNullException>(() => RunFieldErrorText.Messages(marked, null!));
    }

    [Fact]
    public void ViewModelRaisesErrorMessagesOnRevalidate()
    {
        var model = Create(marked);
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        model.Name = "demo";

        Assert.Contains(nameof(ContainerRunViewModel.ErrorMessages), raised);
        Assert.Contains(nameof(ContainerRunViewModel.Errors), raised);
        Assert.Empty(model.ErrorMessages);

        raised.Clear();
        model.Name = "";
        Assert.Contains(nameof(ContainerRunViewModel.ErrorMessages), raised);
        Assert.Equal(["«ContainerRunErrorNameRequired»"], model.ErrorMessages);
    }

    [Fact]
    public void ErrorMessagesAreAlreadyComputedAtConstructionAndMatchTheMapper()
    {
        var model = Create(marked);

        Assert.Equal(RunFieldErrorText.Messages(marked, model.Errors), model.ErrorMessages);
        Assert.NotEmpty(model.ErrorMessages);
    }

    [Fact]
    public void ValidFormShowsNoMessages()
    {
        var model = Create(marked);
        model.Name = "demo";

        Assert.Empty(model.ErrorMessages);
        Assert.Empty(model.Errors);
    }

    public static TheoryData<string, string[]> FormRows => new()
    {
        { "empty-name", ["ContainerRunErrorNameRequired"] },
        { "invalid-name", ["ContainerRunErrorNameInvalid"] },
        { "empty-argument", ["ContainerRunErrorCommandArgumentInvalid", "ContainerRunErrorCommandArgumentEmpty"] },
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

        Assert.Equal(keys.Select(key => "«" + key + "»"), model.ErrorMessages);
        Assert.Null(model.Plan);
        Assert.All(model.ErrorMessages, message => Assert.DoesNotContain(
            model.Errors, error => message.Contains(error.Message, StringComparison.Ordinal)));
    }

    [Fact]
    public void EnglishDialogTextIsTheEnglishResourceForEveryRow()
    {
        var english = Resources("en-US");
        var model = FormFor("only-host-port", new ResourceStrings(key => english[key]));

        Assert.Equal([english["ContainerRunErrorPortContainerPortOutOfRange"]], model.ErrorMessages);
    }

    [Fact]
    public void DialogBindsErrorMessagesNotCoreMessage()
    {
        var markup = SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml");
        var list = XDocument.Parse(markup).Descendants()
            .Single(e => (string?)e.Attribute("{http://schemas.microsoft.com/winfx/2006/xaml}Name") == "ErrorsList");
        var template = list.Descendants().Single(e => e.Name.LocalName == "DataTemplate");
        var text = template.Descendants().Single();

        Assert.Equal("{x:Bind ViewModel.ErrorMessages, Mode=OneWay}", (string?)list.Attribute("ItemsSource"));
        Assert.Equal("x:String", (string?)template.Attribute("{http://schemas.microsoft.com/winfx/2006/xaml}DataType"));
        Assert.Equal("TextBlock", text.Name.LocalName);
        Assert.Equal("{x:Bind}", (string?)text.Attribute("Text"));
        Assert.Equal("{x:Bind}", (string?)text.Attribute("AutomationProperties.Name"));
        Assert.DoesNotContain("x:Bind Message", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("RunConfigurationError", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.Errors", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void LiveRegionKeysOnErrorMessages()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml.cs");
        var start = code.IndexOf("private void ViewModel_PropertyChanged(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = code.IndexOf("private void HostPort_ValueChanged", start, StringComparison.Ordinal);
        var body = code[start..end];

        Assert.Contains(
            "if (e.PropertyName == nameof(ContainerRunViewModel.ErrorMessages))",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("nameof(ContainerRunViewModel.Errors)", body, StringComparison.Ordinal);
        Assert.Contains("FrameworkElementAutomationPeer.FromElement(ErrorsList)", body, StringComparison.Ordinal);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", body, StringComparison.Ordinal);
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
