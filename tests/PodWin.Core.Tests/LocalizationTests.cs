using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class LocalizationTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    internal static readonly Dictionary<string, string> resources =
        XDocument.Load(SourcePath("Resources.resw")).Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);
    private static readonly Dictionary<string, string> composeResources =
        resources.Where(pair => pair.Key.StartsWith("Compose", StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    // These are reviewed brand names, technical identifiers, shortcuts, or genuine cognates.
    private static readonly Dictionary<string, string[]> intentionallyIdenticalResourceKeys = new()
    {
        ["de-DE"] = [
            "LogLevelFilterDetails", "LogLevelInformation", "LogLevelDetails", "LogSourcePodWin", "LogSourceWslc",
            "LogFieldCode",
            "SandboxPresetNameGitHubDocs",
            "EnvironmentImagesLabel.Text", "EnvironmentVolumesLabel.Text", "EnvironmentDiagnosticsChannelStore", "VolumesColumnName.Text",
            "VolumesRowDetails.Content", "VolumesRowDetails.AutomationProperties.Name", "VolumesDeleteFieldVolume", "VolumeDetailsPropertyName",
            "VolumeDetailsLabelsLabel.Text", "SessionSetupName.PlaceholderText", "SessionSetupCpu.Header", "ShellNavImages.Content",
            "ShellNavImages.AutomationProperties.Name", "ShellNavVolumes.Content", "ShellNavVolumes.AutomationProperties.Name", "ShellNavCompose.Content",
            "ShellNavCompose.AutomationProperties.Name", "ShellPaneFooterFree.Text", "ShellPaneFooterChannelStore", "DiscoveryNoticeWithHResult", "ShellRuntimeVersion",
            "CommandPaletteImages", "CommandPaletteVolumes", "CommandPaletteCompose", "AgentSandboxIdName",
            "AgentSandboxContainerIdName", "AgentSandboxIdLabel.Text", "AgentSandboxContainerIdLabel.Text", "CommandPaletteImageTitle",
            "LaunchAtSignInConsentBadge", "AboutAppName", "AboutVersionLine", "PodWinChannelStore",
            "AboutStoreLink.Content", "AboutStoreWebLink.Content", "AboutWebsiteLink.Content", "ContainerRowDetails.Content",
            "ContainerResourceUsageContainerHeader.Text", "ContainersColumnContainer.Text", "ContainersColumnPorts.Text", "ContainerInspectorImageLabel.Text",
            "ContainerInspectorPortsLabel.Text", "ContainersActionFieldContainer", "ContainerDetailsPropertyName", "ContainerDetailsPropertyImage", "CleanupDetailImage",
            "ContainerDetailsPropertyPorts", "PublishedPortHttpScheme.Content", "PublishedPortHttpsScheme.Content", "ImagesColumnRepository.Text",
            "ImageTagTarget.PlaceholderText", "ImageDetailsOverviewTagsLabel", "ImagesMutationFieldTarget", "ImagesMutationFieldTargets",
            "ContainersRowFacts", "ContainersRowPorts", "ImagePullReference.PlaceholderText", "NetworksColumnName.Text",
            "ConsentFieldCpus", "AgentSandboxFieldContainer", "AgentSandboxFieldImage", "CommandPaletteGroupImages",
            "ImageDetailsConfigurationEntrypointLabel", "ImageDetailsConfigurationLabelsLabel", "ImageDetailsConfigurationVolumesLabel",
            "ShellUpdateDownloadSourceEffect", "ContainerRunFieldImage", "ContainerRunFieldName", "ContainerRunImageLabel.Text",
            "StorageSandboxTitle", "RetainedSandboxBatchFieldSandbox", "NetworksAttachFieldContainer", "NetworksAttachFieldAlias",
            "ImagePickerSourceMcr", "ImagePickerSourceDockerHub", "ImagePickerSourceQuay", "ImagePickerTagList.AutomationProperties.Name",
            "ImageLoadFactFormat", "ImageLoadFactSystem", "ImageLoadFactTags"
        ],
        ["es-ES"] = [
            "LogLevelError", "LogSourcePodWin", "LogSourceWslc",
            "SandboxPresetNameGitHubDocs",
            "EnvironmentDiagnosticsChannelDirect", "EnvironmentDiagnosticsChannelStore", "SessionSetupName.PlaceholderText", "SessionSetupCpu.Header",
            "ShellCommandPaletteButton.AutomationProperties.AcceleratorKey", "ShellCommandPaletteButtonShortcut.Text", "ShellNavContainers.AutomationProperties.HelpText", "ShellNavImages.AutomationProperties.HelpText",
            "ShellNavVolumes.AutomationProperties.HelpText", "ShellNavNetworks.AutomationProperties.HelpText", "ShellNavCompose.Content", "ShellNavCompose.AutomationProperties.Name",
            "ShellNavEnvironment.AutomationProperties.HelpText", "AgentSandboxesNavigation.AutomationProperties.HelpText", "ShellPaneFooterFree.Text", "ShellPaneFooterChannelDirect",
            "ShellPaneFooterChannelStore", "DiscoveryNoticeWithHResult", "ShellNavSettingsHelpText", "ShellRuntimeVersion",
            "ShellUpdateDownloadBadge", "ShellUpdateRestartBadge", "CommandPaletteCompose", "RetainedSandboxValueSize",
            "RetainedSandboxSizeBytes", "LaunchAtSignInConsentBadge", "DirectStartupConsentBadge", "AboutAppName",
            "PodWinChannelDirect", "PodWinChannelStore", "AboutLicenseName", "AboutStoreLink.Content",
            "AboutStoreWebLink.Content", "AboutWebsiteLink.Content", "PublishedPortHttpScheme.Content", "PublishedPortHttpsScheme.Content",
            "ImageTagTarget.PlaceholderText", "ImageDetailsSizeFormat", "ImagePullReference.PlaceholderText", "ConsentFieldCpus",
            "AgentSandboxValueBytes", "CommandPaletteShortcut", "CommandPaletteShortcutComma",
            "AboutLegalGroup.Text", "ShellUpdateDownloadSourceEffect", "NetworksAttachFieldAlias",
            "ImagePickerSourceMcr", "ImagePickerSourceDockerHub", "ImagePickerSourceQuay"
        ],
        ["fr-FR"] = [
            "LogViewerSourceHeader.Text", "LogViewerMessageHeader.Text", "LogLevelInformation", "LogSourcePodWin", "LogSourceWslc",
            "LogFieldSource", "LogFieldCause", "LogFieldCode", "LogFieldException",
            "SandboxPresetNameGitHubDocs",
            "EnvironmentImageCount", "EnvironmentImageCountOne", "EnvironmentImagesLabel.Text", "EnvironmentVolumesLabel.Text",
            "EnvironmentDiagnosticsChannelDirect", "EnvironmentDiagnosticsChannelStore", "VolumesColumnActions.Text", "VolumesDeleteFieldVolume",
            "VolumeDetailsOptionsLabel.Text", "SessionSetupName.PlaceholderText", "ShellCommandPaletteButton.AutomationProperties.AcceleratorKey", "ShellCommandPaletteButtonShortcut.Text", "ShellNavContainers.AutomationProperties.HelpText",
            "ShellNavImages.Content", "ShellNavImages.AutomationProperties.Name", "ShellNavImages.AutomationProperties.HelpText", "ShellNavVolumes.Content",
            "ShellNavVolumes.AutomationProperties.Name", "ShellNavVolumes.AutomationProperties.HelpText", "ShellNavNetworks.AutomationProperties.HelpText", "ShellNavCompose.Content",
            "ShellNavCompose.AutomationProperties.Name", "ShellNavEnvironment.AutomationProperties.HelpText", "AgentSandboxesNavigation.AutomationProperties.HelpText", "ShellPaneFooterFree.Text",
            "ShellPaneFooterChannelDirect", "ShellPaneFooterChannelStore", "ShellActionNotices.AutomationProperties.Name", "DiscoveryNoticeWithHResult",
            "ShellNavSettingsHelpText", "ShellSnapshotImagesOne", "ShellSnapshotImagesMany", "SessionEventsSessionLabel.Text",
            "SessionEventsTypeHeader.Text", "ShellRuntimeVersion", "ShellUpdateDownloadBadge", "ShellUpdateRestartBadge",
            "DistributionConsentImpactLabel", "CommandPaletteImages", "CommandPaletteVolumes", "CommandPaletteCompose",
            "CommandPaletteImageCountOne", "CommandPaletteImageCountMany", "LaunchAtSignInConsentBadge", "DirectStartupConsentBadge",
            "AboutAppName", "AboutVersionLine", "PodWinChannelDirect", "PodWinChannelStore",
            "AboutNoticeAction", "AboutStoreLink.Content", "AboutStoreWebLink.Content", "AboutWebsiteLink.Content",
            "SettingsDistributionTitle.Text", "ContainerLogsOptions.Header", "ContainerLogsStdoutLabel", "ContainerLogsStderrLabel",
            "ResourceUsageConsentSessionLabel", "ContainersColumnPorts.Text", "ContainersColumnActions.Text", "ContainerInspectorImageLabel.Text",
            "ContainerInspectorPortsLabel.Text", "ContainerDetailsPropertyImage", "ContainerDetailsPropertyPorts", "PublishedPortHttpScheme.Content",
            "PublishedPortHttpsScheme.Content", "ImagesColumnActions.Text", "ImageTagTarget.PlaceholderText", "ImageDetailsConfigurationTab.Text",
            "ImageDetailsOverviewArchitectureLabel", "ImageDetailsOverviewParentLabel", "ImagesMutationFieldTarget", "ImagesMutationFieldTargets",
            "ContainersRowAccessibleName", "ImagePullReference.PlaceholderText", "NetworksColumnActions.Text", "ConsentFieldSession",
            "AgentSandboxFieldImage", "CommandPaletteGroupPages", "CommandPaletteGroupActions", "CommandPaletteGroupImages",
            "CommandPaletteShortcut", "CommandPaletteShortcutComma", "ImageDetailsConfigurationVolumesLabel",
            "ShellUpdateDownloadSourceEffect", "SandboxDestinationFieldDestination", "ContainerRunFieldImage", "ContainerRunFieldCommand",
            "ContainerRunImageLabel.Text", "ContainerRunArguments.Header", "StorageTotal", "NetworksAttachFieldAlias",
            "ImagePickerSourceMcr", "ImagePickerSourceDockerHub", "ImagePickerSourceQuay",
            "ImagePickerWindowMinute", "ImagePickerWindowMinutes",
            "ImageLoadFactFormat", "ImageLoadRowSession"
        ],
        ["ja-JP"] = [
            "LogSourcePodWin", "LogSourceWslc",
            "SandboxPresetNameGitHubDocs",
            "EnvironmentDiagnosticsChannelStore", "SessionSetupName.PlaceholderText", "ShellCommandPaletteButton.AutomationProperties.AcceleratorKey", "ShellCommandPaletteButtonShortcut.Text",
            "ShellNavContainers.AutomationProperties.HelpText", "ShellNavImages.AutomationProperties.HelpText", "ShellNavVolumes.AutomationProperties.HelpText", "ShellNavNetworks.AutomationProperties.HelpText",
            "ShellNavCompose.Content", "ShellNavCompose.AutomationProperties.Name", "ShellNavEnvironment.AutomationProperties.HelpText", "AgentSandboxesNavigation.AutomationProperties.HelpText",
            "ShellPaneFooterFree.Text", "ShellPaneFooterChannelStore", "DiscoveryNoticeWithHResult", "ShellNavSettingsHelpText", "ShellRuntimeVersion",
            "CommandPaletteCompose", "LaunchAtSignInConsentBadge", "AboutAppName", "PodWinChannelStore",
            "AboutLicenseName", "AboutStoreLink.Content", "AboutStoreWebLink.Content", "AboutWebsiteLink.Content",
            "ContainerLogsStdoutLabel", "ContainerLogsStderrLabel", "PublishedPortHttpScheme.Content", "PublishedPortHttpsScheme.Content",
            "ImageTagTarget.PlaceholderText", "ImagePullReference.PlaceholderText", "CommandPaletteShortcut", "CommandPaletteShortcutComma",
            "ShellUpdateDownloadSourceEffect",
            "ImagePickerSourceMcr", "ImagePickerSourceDockerHub", "ImagePickerSourceQuay"
        ],
    };

    [Fact]
    public void TranslationResourcesMatchEnglishContracts()
    {
        var strings = Path.Combine(RepositoryRoot(), "src", "PodWin.App", "Strings");
        var englishPath = Path.Combine(strings, "en-US", "Resources.resw");
        var errors = new List<string>();
        if (!HasUtf8ByteOrderMark(englishPath))
            errors.Add("en-US: Resources.resw lacks the UTF-8 BOM.");

        var folders = Directory.EnumerateDirectories(strings)
            .Where(path => !string.Equals(Path.GetFileName(path), "qps-ploc",
                StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var folder in Directory.EnumerateDirectories(strings)
                     .Where(path => !string.Equals(Path.GetFileName(path), "en-US",
                         StringComparison.OrdinalIgnoreCase))
                     .Where(path => !string.Equals(Path.GetFileName(path), "qps-ploc",
                         StringComparison.OrdinalIgnoreCase)))
        {
            var resourcePath = Path.Combine(folder, "Resources.resw");
            if (!File.Exists(resourcePath))
            {
                errors.Add($"Language folder '{Path.GetFileName(folder)}' has no Resources.resw.");
                continue;
            }
            if (!HasUtf8ByteOrderMark(resourcePath))
                errors.Add($"{Path.GetFileName(folder)}: Resources.resw lacks the UTF-8 BOM.");
        }
        var translations = folders
            .Where(path => !string.Equals(Path.GetFileName(path), "en-US",
                StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.Combine(path, "Resources.resw"))
            .Where(File.Exists)
            .ToArray();

        // This intentionally permits the in-flight translator period with no checked-in translations.
        foreach (var translation in translations)
        {
            errors.AddRange(TranslationParityErrors(
                englishPath, translation, Path.GetFileName(Path.GetDirectoryName(translation))!));
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void TranslationIdenticalValuesMatchTheReviewedAllowlist()
    {
        var strings = Path.Combine(RepositoryRoot(), "src", "PodWin.App", "Strings");
        var english = ReadResources(Path.Combine(strings, "en-US", "Resources.resw"));

        foreach (var (locale, expected) in intentionallyIdenticalResourceKeys)
        {
            var translated = ReadResources(Path.Combine(strings, locale, "Resources.resw"));
            var actual = translated
                .Where(pair => english.TryGetValue(pair.Key, out var value) &&
                    string.Equals(pair.Value, value, StringComparison.Ordinal) &&
                    Regex.IsMatch(value, @"[A-Za-z]{4,}", RegexOptions.CultureInvariant))
                .Select(pair => pair.Key)
                .Order(StringComparer.Ordinal)
                .ToArray();

            var expectedOrdered = expected.Order(StringComparer.Ordinal).ToArray();
            Assert.True(
                expectedOrdered.SequenceEqual(actual, StringComparer.Ordinal),
                $"Unexpected identical values in {locale}; expected [{string.Join(", ", expectedOrdered)}], " +
                $"actual [{string.Join(", ", actual)}].");
        }
    }

    [Fact]
    public void SessionEventColumnHeadersAreLocalizedAndNonEmpty()
    {
        var expected = new Dictionary<string, string[]>
        {
            ["en-US"] = ["Time", "Type", "Target"],
            ["de-DE"] = ["Zeit", "Typ", "Ziel"],
            ["es-ES"] = ["Hora", "Tipo", "Destino"],
            ["fr-FR"] = ["Heure", "Type", "Cible"],
            ["ja-JP"] = ["時刻", "種類", "対象"],
        };
        var keys = new[]
        {
            "SessionEventsTimeHeader.Text",
            "SessionEventsTypeHeader.Text",
            "SessionEventsTargetHeader.Text",
        };

        foreach (var (language, translations) in expected)
        {
            var path = Path.Combine(
                RepositoryRoot(), "src", "PodWin.App", "Strings", language, "Resources.resw");
            var values = XDocument.Load(path).Root!.Elements("data")
                .Where(element => keys.Contains((string?)element.Attribute("name")))
                .ToDictionary(element => (string)element.Attribute("name")!,
                    element => element.Element("value")?.Value);
            Assert.Equal(translations.Length, values.Count);
            for (var index = 0; index < keys.Length; index++)
                Assert.Equal(translations[index], values[keys[index]]);
        }
    }

    [Fact]
    public void AgentSandboxNetworkConsentKeysAreTranslatedInEveryLocale()
    {
        var expected = new Dictionary<string, string>
        {
            ["en-US"] = "This is an agent request, not user consent. If approved, it permits only the exact host entries shown above for this sandbox.",
            ["de-DE"] = "Dies ist eine Agentenanforderung und keine Zustimmung des Benutzers. Bei Genehmigung erlaubt sie nur die oben für diese Sandbox genau aufgeführten Hosts.",
            ["es-ES"] = "Esta es una solicitud del agente, no un consentimiento del usuario. Si se aprueba, solo permite las entradas de host exactas que se muestran arriba para este espacio aislado.",
            ["fr-FR"] = "Il s'agit d'une demande d'agent, et non du consentement de l'utilisateur. Si elle est approuvée, elle autorise uniquement les entrées d'hôte exactes affichées ci-dessus pour ce bac à sable.",
            ["ja-JP"] = "これはエージェントの要求であり、ユーザーの同意ではありません。承認すると、このサンドボックスに対して上に表示された正確なホスト エントリだけが許可されます。",
        };

        foreach (var (locale, value) in expected)
        {
            var resources = XDocument.Load(Path.Combine(
                RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));
            var actual = resources.Root!.Elements("data")
                .Single(element =>
                    (string?)element.Attribute("name") == "AgentSandboxAuthorizeCreateNetworkNote")
                .Element("value")!.Value;

            Assert.Equal(value, actual);
        }
    }

    // Text that tells people to choose a button must use the name that the button shows in their language.
    [Theory]
    [InlineData("PrerequisiteCheckAgain.Content")]
    [InlineData("OwnedSessionObserveButton.Content")]
    [InlineData("SessionLaunchReconnectButton.Content")]
    [InlineData("SessionLaunchCreateButton.Content")]
    [InlineData("SessionStorageRepairAction.Content")]
    [InlineData("RetainedSandboxRemoveLabel.Text")]
    public void EveryLanguageNamesTheseButtonsAsTheyAreLabeled(string button)
    {
        Dictionary<string, string> Read(string locale) => ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));
        var english = Read("en-US");
        var instruction = new Regex(@"\b(?:[Cc]hoose|[Ss]elect|[Uu]se|then) " + Regex.Escape(english[button]) + @"\b");
        var keys = english.Where(pair => instruction.IsMatch(pair.Value)).Select(pair => pair.Key).ToArray();

        Assert.NotEmpty(keys);
        foreach (var locale in new[] { "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var translated = Read(locale);
            Assert.All(keys, key => Assert.Contains(
                translated[button], translated[key], StringComparison.CurrentCultureIgnoreCase));
        }
    }

    // The private session has one name in every language. The patterns match the retired names of that session
    // and nothing about sandboxes, folder ownership or the capability pill.
    private static readonly Dictionary<string, (Regex Retired, string Term)> podWinSessionWords = new()
    {
        ["en-US"] = (new Regex(
            @"\b(?:PodWin|Store|app)-owned\s+(?:session|environment)|\bowned[ -]sessions?\b|\bmanaged sessions?\b|\bsessions? owned by PodWin\b|\bowned,? running session|\bowned environment",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "PodWin session"),
        ["de-DE"] = (new Regex(
            @"PodWin-eigen\w*\s+(?:Sitzung|Umgebung)|\beigen\w*,?\s+(?:laufende\s+)?(?:Sitzung|Umgebung)|besessen\w*|Besitzsitzung|Sitzung(?:en)?\s+im Besitz\s+(?:von PodWin|des Store)|PodWin gehörend\w*|verwaltete Sitzung|exakten eigenen|genauen eigenen",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "PodWin-Sitzung"),
        ["es-ES"] = (new Regex(
            @"sesi(?:ón|ones)\s+(?:exacta\s+)?(?:conservada\s+)?propi(?:a|as|edad)\b|\bpropia sesión|sesión (?:administrada|gestionada)|pertenec\w*\s+a\s+PodWin|entorno\s+(?:exacto\s+)?propiedad",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "sesión de PodWin"),
        ["fr-FR"] = (new Regex(
            @"sessions?\s+(?:exacte\s+)?(?:conservée\s+)?(?:appartenant\s+(?:à\s+(?:PodWin|l'application)|au Store)|détenues?\s+par\s+PodWin|gérées?\s+par\s+PodWin)|sa propre session|session propre|environnement\s+(?:exact\s+)?appartenant",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "session PodWin"),
        ["ja-JP"] = (new Regex(
            @"所有(?:する)?(?:現在)?(?:実行中の)?(?:この)?(?:特定の)?(?:保存済み)?セッション|所有環境|管理するセッション",
            RegexOptions.CultureInvariant), "PodWin セッション"),
    };

    private static readonly string[] podWinSessionWordKeys =
    [
        "OwnedSessionStatus", "OwnedSessionStateNotice", "OwnedSessionObserveButton.AutomationProperties.Name",
        "SessionLaunchReconnectButton.AutomationProperties.Name", "SessionLaunchTerminateButton.AutomationProperties.Name",
        "ShellUpdateRestartOwned", "ResourceUsageDisconnected", "NetworksConfirmTitle", "ImagePullSignpost.Text",
        "EnvironmentNoExternalSessionsConnected", "FirstRunSetupIntro.Text", "SessionEventsAction.AutomationProperties.Name",
    ];

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryLanguageNamesThePrivateSessionOnlyWithTheOneWord(string locale)
    {
        var resources = ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));
        var (retired, term) = podWinSessionWords[locale];

        var offenders = resources
            .Where(pair => retired.IsMatch(pair.Value))
            .Select(pair => $"{pair.Key}: {retired.Match(pair.Value).Value}")
            .ToArray();
        Assert.True(offenders.Length == 0,
            $"{locale} still names the private session with a retired word: {string.Join("; ", offenders)}");

        foreach (var key in podWinSessionWordKeys)
            Assert.True(resources[key].Contains(term, StringComparison.OrdinalIgnoreCase),
                $"{locale} {key} must say '{term}': {resources[key]}");
    }

    [Theory]
    [InlineData("en-US", "No PodWin-owned session is held.")]
    [InlineData("en-US", "Inspect networks in an owned session.")]
    [InlineData("en-US", "Create session owned by PodWin")]
    [InlineData("en-US", "PodWin's managed session is shown above.")]
    [InlineData("en-US", "confirm the exact running PodWin-owned environment")]
    [InlineData("de-DE", "Die PodWin-eigene Sitzung erfordert Aufmerksamkeit")]
    [InlineData("de-DE", "Von PodWin besessene Sitzung erstellen")]
    [InlineData("de-DE", "die Sitzung im Besitz des Store")]
    [InlineData("de-DE", "Netzwerke der eigenen Sitzung lesen?")]
    [InlineData("es-ES", "Crear sesión propiedad de PodWin")]
    [InlineData("es-ES", "Inspeccione las redes de una sesión propia.")]
    [InlineData("es-ES", "La sesión administrada de PodWin se muestra arriba.")]
    [InlineData("fr-FR", "Créer une session appartenant à PodWin")]
    [InlineData("fr-FR", "La session gérée par PodWin est affichée ci-dessus.")]
    [InlineData("fr-FR", "les sessions détenues par PodWin")]
    [InlineData("ja-JP", "PodWin が所有するセッションを作成する")]
    [InlineData("ja-JP", "所有セッションのネットワークを更新")]
    [InlineData("ja-JP", "アプリが所有するセッション '{0}' を終了します。")]
    [InlineData("ja-JP", "PodWin が管理するセッションは上に表示されています。")]
    public void TheRetiredNamePatternsCatchTheOldWords(string locale, string retiredPhrase)
    {
        Assert.Matches(podWinSessionWords[locale].Retired, retiredPhrase);
    }

    [Theory]
    [InlineData("en-US", "Owned sandboxes")]
    [InlineData("en-US", "Destroy deletes the exact owned container; its ownership record is kept.")]
    [InlineData("en-US", "{0} is owned by {1}. Rename the folder in File Explorer.")]
    [InlineData("de-DE", "Im Besitz von PodWin")]
    [InlineData("es-ES", "Propiedad de PodWin")]
    [InlineData("es-ES", "una carpeta de sesión privada vacía propiedad de su cuenta")]
    [InlineData("fr-FR", "Bacs à sable appartenant à PodWin")]
    [InlineData("ja-JP", "PodWin が所有するサンドボックスの対象が見つからなくなりました。")]
    public void TheRetiredNamePatternsLeaveSandboxesAndFolderOwnershipAlone(string locale, string text)
    {
        Assert.DoesNotMatch(podWinSessionWords[locale].Retired, text);
    }

    [Fact]
    public void TranslationParityAllowsReorderedPlaceholders()
    {
        var errors = SyntheticParityErrors(
            "Removed {0} ({1})", "(ID {1}) で {0} を削除しました");

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    public void SyntheticParityErrorsCoverResourceViolations(string violation)
    {
        var english = new XDocument(new XElement("root",
            new XElement("data",
                new XAttribute("name", "Synthetic"),
                new XElement("value", "Expected"))));
        var translation = new XDocument(new XElement("root",
            new XElement("data",
                new XAttribute("name", violation == "missing" ? "Other" : "Synthetic"),
                new XElement("value", violation == "empty" ? "   " : "Esperado"))));

        var errors = TranslationParityErrors(english, translation, "es-ES");

        if (violation == "missing")
            Assert.Contains(errors, error => error.Contains("missing keys", StringComparison.Ordinal));
        else
            Assert.Contains(errors, error => error.Contains("is empty", StringComparison.Ordinal));
    }

    [Fact]
    public void SyntheticParityErrorsCoverExtraResourceKeys()
    {
        var english = SyntheticResource("Expected", "Synthetic");
        var translation = new XDocument(new XElement("root",
            new XElement("data",
                new XAttribute("name", "Synthetic"),
                new XElement("value", "Esperado")),
            new XElement("data",
                new XAttribute("name", "Orphan"),
                new XElement("value", "Huérfano"))));

        Assert.Contains(
            TranslationParityErrors(english, translation, "es-ES"),
            error => error.Contains("extra keys", StringComparison.Ordinal));
    }

    [Fact]
    public void TranslationParityRejectsDroppedPlaceholders()
    {
        var errors = SyntheticParityErrors(
            "Removed {0} ({1})", "Removed ({1})");

        Assert.Equal(
            ["es-ES: Synthetic placeholders differ; expected [{0}, {1}], actual [{1}]."],
            errors);
    }

    [Theory]
    [InlineData("General information.", "Docker compatible")]
    [InlineData("General information.", "compatible con la API de Docker")]
    [InlineData("General information.", "compatible avec Docker")]
    [InlineData("General information.", "Docker-kompatibel")]
    [InlineData("General information.", "Docker 互換")]
    [InlineData("General information.", "Docker互換")]
    [InlineData("General information.", "Kubernetes compatible")]
    [InlineData("General information.", "Compose-compatible")]
    [InlineData("General information.", "コンポーズ対応")]
    [InlineData("General information.", "クーベネティス対応")]
    [InlineData("General information.", "クベルネテス対応")]
    public void TranslationParityRejectsCompatibilityClaims(string english, string translation)
    {
        var errors = SyntheticParityErrors(english, translation);

        Assert.Contains(
            errors,
            error => error.EndsWith(
                "introduces more Docker, Kubernetes, or Compose mentions than en-US.",
                StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("PodWin unterstützt Docker.")]
    [InlineData("Docker をサポートします")]
    [InlineData("prend en charge Kubernetes")]
    [InlineData("compatible con Docker Compose")]
    [InlineData("compatible con Docker")]
    [InlineData("Docker compatible and is not slow.")]
    [InlineData("compatible con Docker; revise la guía.")]
    public void TranslationParityRejectsAdditionalCompatibilityTopicMentions(string translation)
    {
        var errors = SyntheticParityErrors("No compatibility details.", translation);

        Assert.Contains(
            errors,
            error => error.EndsWith(
                "introduces more Docker, Kubernetes, or Compose mentions than en-US.",
                StringComparison.Ordinal));
    }

    [Fact]
    public void TranslationParityAllowsNegatedCompatibilityStatement()
    {
        var statement =
            "PodWin is not a Docker Engine client. It does not provide Docker API, Kubernetes, or Compose compatibility.";

        Assert.Empty(SyntheticParityErrors(statement, statement, "en-US"));
    }

    [Theory]
    [InlineData("es-ES", "AboutNotesComposeBody.Text",
        "It is not a Docker Engine client.", "It is a Docker Engine client.")]
    [InlineData("es-ES", "AboutNotesComposeBody.Text",
        "PodWin does not load or run Compose files. It is not a Docker Engine client.",
        "PodWin carga archivos Compose. Es compatible con Docker Engine.")]
    [InlineData("en-US", "AboutNotesComposeBody.Text",
        "PodWin is not Docker compatible.",
        "PodWin is Docker compatible and is not slow.")]
    public void TranslationParityRejectsAffirmativeDisclaimerClaims(
        string language, string key, string english, string translation)
    {
        var errors = SyntheticParityErrors(english, translation, language, key);

        Assert.Contains(errors, error =>
            error.Contains("prohibited Docker, Kubernetes, or Compose compatibility claim",
                StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("de-DE", "nicht langsam und Docker-kompatibel")]
    [InlineData("es-ES", "no es lento y es compatible con Docker")]
    [InlineData("fr-FR", "n'est pas lent et compatible Docker")]
    [InlineData("ja-JP", "Docker Engine クライアントではありませんが、互換性があります")]
    [InlineData("de-DE", "Es ist eine Docker-kompatible Engine, kein Client.")]
    [InlineData("de-DE", "Es ist ein Docker-kompatibler Ersatz.")]
    [InlineData("de-DE", "Docker-kompatiblen Komponenten")]
    public void TranslationParityRejectsNegationAcrossCompatibilityPredicate(
        string language, string translation)
    {
        var errors = SyntheticParityErrors(
            "General information.", translation, language, "CompatibilityMutant");

        Assert.Contains(errors, error =>
            error.Contains("prohibited Docker, Kubernetes, or Compose compatibility claim",
                StringComparison.Ordinal));
    }

    [Fact]
    public void TranslationParityAllowsJapaneseCompatibilityWithoutDockerClaim()
    {
        Assert.Empty(SyntheticParityErrors(
            "These WSLc client versions have been reviewed for compatibility.",
            "これらの WSLc クライアント バージョンは互換性を確認済みです。",
            "ja-JP",
            "AboutNotesSupportedBody.Text"));
    }

    [Theory]
    [InlineData("F", "ア")]
    [InlineData("F", "J")]
    public void TranslationParityRejectsAccessKeyDifferentFromEnglish(
        string englishAccessKey, string translatedAccessKey)
    {
        var errors = SyntheticParityErrors(
            englishAccessKey, translatedAccessKey, "ja-JP", "SessionLaunchReconnectButton.AccessKey");

        Assert.Contains(errors, error =>
            error.Contains("access key differs from en-US", StringComparison.Ordinal));
    }

    [Fact]
    public void TranslationResourceBomCheckRejectsMissingBom()
    {
        Assert.False(HasUtf8ByteOrderMark([0x3C, 0x3F, 0x78, 0x6D, 0x6C]));
    }

    [Fact]
    public void TranslationResourceBomCheckAcceptsUtf8Bom()
    {
        Assert.True(HasUtf8ByteOrderMark([0xEF, 0xBB, 0xBF, 0x3C]));
    }

    [Fact]
    public void TranslationParityRejectsMightyBMisspelling()
    {
        var errors = SyntheticParityErrors(
            "MightyB is the publisher handle.",
            "Mighty B is the publisher handle.",
            "de-DE",
            "AboutPublisherAttribution.Text");

        Assert.Contains(errors, error =>
            error.Contains("changed technical token 'MightyB'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("es-ES",
        "PodWin does not load or run Compose files. It is not a Docker Engine client.",
        "PodWin no carga ni ejecuta archivos Compose. No es un cliente de Docker Engine.")]
    [InlineData("fr-FR",
        "PodWin does not load or run Compose files. It is not a Docker Engine client.",
        "PodWin ne charge ni n'exécute les fichiers Compose. Ce n'est pas un client Docker Engine.")]
    [InlineData("ja-JP",
        "PodWin does not load or run Compose files. It is not a Docker Engine client.",
        "PodWin は Compose ファイルの読み込みや実行を行いません。Docker Engine クライアントではありません。")]
    [InlineData("de-DE",
        "PodWin does not load or run Compose files. It is not a Docker Engine client.",
        "PodWin lädt Compose-Dateien nicht und führt sie nicht aus. Es ist kein Docker-Engine-Client.")]
    public void TranslationParityAllowsFaithfulTranslatedDisclaimers(
        string language, string english, string translation)
    {
        Assert.Empty(SyntheticParityErrors(
            english, translation, language, "AboutNotesComposeBody.Text"));
    }

    [Theory]
    [InlineData("es-ES", "Revise la compatibilidad de PodWin con archivos Compose.")]
    [InlineData("es-ES", "Revise el soporte de archivos Compose en PodWin.")]
    [InlineData("fr-FR", "Consultez la prise en charge des fichiers Compose de PodWin.")]
    [InlineData("ja-JP", "PodWin の Compose ファイル対応範囲を確認します。")]
    [InlineData("de-DE", "Compose-Dateiunterstützung in PodWin untersuchen.")]
    public void TranslationParityAllowsEnglishClaimConceptInSource(
        string language, string translation)
    {
        Assert.Empty(SyntheticParityErrors(
            "Review PodWin's Compose file support.",
            translation,
            language,
            "ShellDescriptionCompose"));
    }

    [Theory]
    [InlineData("es-ES",
        "PodWin no carga ni ejecuta archivos Compose. Es compatible con Docker Engine.")]
    [InlineData("es-ES",
        "No es un cliente de Docker Engine sino totalmente compatible.")]
    [InlineData("de-DE",
        "PodWin lädt keine Compose-Dateien aus. Es ist mit Docker Engine kompatibel, nicht langsam.")]
    [InlineData("fr-FR",
        "Ce n'est pas un client Docker Engine mais il est entièrement compatible.")]
    [InlineData("de-DE",
        "Es ist kein Docker-Engine-Client, aber voll kompatibel.")]
    public void TranslationParityRejectsCrossSentenceAndContrastClaims(
        string language, string translation)
    {
        var errors = SyntheticParityErrors(
            "PodWin does not load or run Compose files.",
            translation,
            language,
            "CompatibilityMutant");
        Assert.Contains(errors, error =>
            error.Contains("prohibited Docker, Kubernetes, or Compose compatibility claim",
                StringComparison.Ordinal));
    }

    [Fact]
    public void TranslationParityStopsChordTokenAtScriptChange()
    {
        Assert.Empty(SyntheticParityErrors(
            "Press Ctrl+K.",
            "Ctrl+Kを押します",
            "ja-JP"));
    }

    [Theory]
    [InlineData("AboutNotesActivationBody.Text", "es-ES",
        "A Docker Engine connection is not performed.",
        "Se realiza una conexión con Docker Engine.")]
    [InlineData("AboutNotesComposeBody.Text", "fr-FR",
        "It is not a Docker Engine client.",
        "C'est un client Docker Engine.")]
    [InlineData("AboutNotesActivationBody.Text", "de-DE",
        "A Docker Engine connection is not performed.",
        "Eine Docker-Engine-Verbindung wird ausgeführt.")]
    [InlineData("AboutNotesComposeBody.Text", "ja-JP",
        "It is not a Docker Engine client.",
        "Docker Engine クライアントです。")]
    public void TranslationParityRejectsDroppedNegationMarkers(
        string key, string language, string english, string translation)
    {
        Assert.Contains(
            SyntheticParityErrors(english, translation, language, key),
            error => error.Contains("negation markers", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("second-occurrence-outside-clause",
        "Elija Iniciar observación en el diálogo. Observe Iniciar observación fuera.",
        "Elija {0} en el diálogo",
        "eventos anteriores a {0}")]
    [InlineData("both-occurrences-outside-clause",
        "Iniciar observación aparece aquí. Iniciar observación aparece allá.",
        "Elija {0} en el diálogo",
        "eventos anteriores a {0}")]
    [InlineData("missing-label",
        "Elija otra acción en el diálogo.",
        "Elija {0} en el diálogo",
        "eventos anteriores a {0}")]
    [InlineData("wrong-second-clause",
        "Elija Iniciar observación en el diálogo. Eventos posteriores a Iniciar observación no están disponibles.",
        "Elija {0} en el diálogo",
        "eventos anteriores a {0}")]
    [InlineData("primary-clause-missing",
        "Observe Iniciar observación fuera.",
        "Elija {0} en el diálogo",
        "eventos anteriores a {0}")]
    [InlineData("primary-clause-duplicated",
        "Elija Iniciar observación en el diálogo. Elija Iniciar observación en el diálogo.",
        "Elija {0} en el diálogo",
        "eventos anteriores a {0}")]
    public void SyntheticAboutNotesLabelMutantsAreRejected(
        string mutant,
        string body,
        string firstClause,
        string secondClause)
    {
        const string label = "Iniciar observación";
        var qualified = AboutNotesLabelIsQualified(
            body,
            label,
            [firstClause, secondClause]);

        Assert.False(qualified, $"{mutant} must be rejected.");
    }

    private static bool AboutNotesLabelIsQualified(
        string body,
        string label,
        string[] clauses)
    {
        if (clauses.Length == 0)
        {
            return false;
        }

        var labelMatches = Regex.Matches(body, Regex.Escape(label));
        if (labelMatches.Count == 0)
        {
            return false;
        }

        var primaryPattern = Regex.Escape(clauses[0]).Replace(
            Regex.Escape("{0}"),
            Regex.Escape(label),
            StringComparison.Ordinal);
        if (Regex.Count(body, primaryPattern) != 1)
        {
            return false;
        }

        foreach (Match labelMatch in labelMatches)
        {
            var inRegisteredClause = clauses.Any(clause =>
            {
                var pattern = Regex.Escape(clause).Replace(
                    Regex.Escape("{0}"),
                    Regex.Escape(label),
                    StringComparison.Ordinal);
                return Regex.Matches(body, pattern)
                    .Cast<Match>()
                    .Any(match => match.Index <= labelMatch.Index
                        && match.Index + match.Length >= labelMatch.Index + labelMatch.Length);
            });

            if (!inRegisteredClause)
            {
                return false;
            }
        }

        return true;
    }

    [Theory]
    [InlineData("en-US", "SessionEventsAction.Content")]
    [InlineData("en-US", "SessionEventsStart")]
    [InlineData("en-US", "OwnedSessionStateRunning")]
    [InlineData("de-DE", "SessionEventsAction.Content")]
    [InlineData("de-DE", "SessionEventsStart")]
    [InlineData("de-DE", "OwnedSessionStateRunning")]
    [InlineData("es-ES", "SessionEventsAction.Content")]
    [InlineData("es-ES", "SessionEventsStart")]
    [InlineData("es-ES", "OwnedSessionStateRunning")]
    [InlineData("fr-FR", "SessionEventsAction.Content")]
    [InlineData("fr-FR", "SessionEventsStart")]
    [InlineData("fr-FR", "OwnedSessionStateRunning")]
    [InlineData("ja-JP", "SessionEventsAction.Content")]
    [InlineData("ja-JP", "SessionEventsStart")]
    [InlineData("ja-JP", "OwnedSessionStateRunning")]
    [InlineData("en-US", "ResourceUsageNotReported")]
    [InlineData("de-DE", "ResourceUsageNotReported")]
    [InlineData("es-ES", "ResourceUsageNotReported")]
    [InlineData("fr-FR", "ResourceUsageNotReported")]
    [InlineData("ja-JP", "ResourceUsageNotReported")]
    [InlineData("en-US", "RuntimeVersionNotice.Title")]
    [InlineData("de-DE", "RuntimeVersionNotice.Title")]
    [InlineData("es-ES", "RuntimeVersionNotice.Title")]
    [InlineData("fr-FR", "RuntimeVersionNotice.Title")]
    [InlineData("ja-JP", "RuntimeVersionNotice.Title")]
    public void AboutQualifiedNotesNameTheLocalesOwnControlLabels(string locale, string labelKey)
    {
        var values = ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));
        var label = values[labelKey];
        var body = values["AboutNotesQualifiedBody.Text"];

        Assert.False(string.IsNullOrWhiteSpace(label), $"{locale}: {labelKey} is empty.");
        Assert.False(string.IsNullOrWhiteSpace(body), $"{locale}: AboutNotesQualifiedBody.Text is empty.");

        // {0} is the label; each clause names a control, state or notice in the locale's own wording.
        var clauses = aboutNotesLabelClauses[(locale, labelKey)];
        Assert.True(
            AboutNotesLabelIsQualified(body, label, clauses),
            $"{locale}: every {labelKey} '{label}' occurrence must sit inside a registered clause.");
    }

    private static readonly Dictionary<(string Locale, string Key), string[]> aboutNotesLabelClauses = new()
    {
        [("en-US", "SessionEventsAction.Content")] = ["Open {0} from the session status flyout"],
        [("en-US", "SessionEventsStart")] = ["Choose {0} in the dialog to start the stream"],
        [("en-US", "OwnedSessionStateRunning")] = ["is confirmed {0}."],
        [("en-US", "ResourceUsageNotReported")] = ["are shown as \"{0}\"."],
        [("en-US", "RuntimeVersionNotice.Title")] = ["the informational \"{0}\" notice"],
        [("de-DE", "SessionEventsAction.Content")] = ["Öffnen Sie „{0}“ über das Status-Popup"],
        [("de-DE", "SessionEventsStart")] = ["Wählen Sie im Dialog „{0}“, um"],
        [("de-DE", "OwnedSessionStateRunning")] = ["als „{0}“ bestätigt wurde"],
        [("de-DE", "ResourceUsageNotReported")] = ["werden als „{0}“ angezeigt"],
        [("de-DE", "RuntimeVersionNotice.Title")] = ["Informationshinweis „{0}“,"],
        [("es-ES", "SessionEventsAction.Content")] = ["Abra {0} desde el panel emergente"],
        [("es-ES", "SessionEventsStart")] = ["Elija {0} en el diálogo", "eventos anteriores a {0}"],
        [("es-ES", "OwnedSessionStateRunning")] = ["de PodWin está {0}."],
        [("es-ES", "ResourceUsageNotReported")] = ["se muestran como «{0}»."],
        [("es-ES", "RuntimeVersionNotice.Title")] = ["aviso informativo «{0}» para"],
        [("fr-FR", "SessionEventsAction.Content")] = ["Ouvrez {0} depuis le panneau contextuel"],
        [("fr-FR", "SessionEventsStart")] = ["Choisissez {0} dans la boîte de dialogue", "événements antérieurs à {0}"],
        [("fr-FR", "OwnedSessionStateRunning")] = ["session est {0}."],
        [("fr-FR", "ResourceUsageNotReported")] = ["sont indiquées comme « {0} »."],
        [("fr-FR", "RuntimeVersionNotice.Title")] = ["avis informatif « {0} » pour"],
        [("ja-JP", "SessionEventsAction.Content")] = ["「{0}」を開きます"],
        [("ja-JP", "SessionEventsStart")] = ["ダイアログで「{0}」を選択", "「{0}」より前のイベント"],
        [("ja-JP", "OwnedSessionStateRunning")] = ["PodWin セッションが{0}であることを確認", "{0}のコンテナー"],
        [("ja-JP", "ResourceUsageNotReported")] = ["「{0}」と表示されます"],
        [("ja-JP", "RuntimeVersionNotice.Title")] = ["「{0}」という通知"],
    };

    [Theory]
    [InlineData("es-ES", "Alt+Left goes back.", "Alt+Izquierda retrocede.")]
    [InlineData("fr-FR", "Alt+Left goes back.", "Alt+Gauche revient en arrière.")]
    [InlineData("ja-JP", "Alt+Left goes back.", "Alt+左 で戻ります。")]
    [InlineData("de-DE", "Alt+Left goes back.", "Alt+Links zurück.")]
    [InlineData("de-DE", "Press Ctrl+K.", "Drücken Sie Strg+K.")]
    [InlineData("ja-JP", "Press Ctrl+K.", "Ctrl+K を押します。")]
    [InlineData("es-ES", "Press Ctrl+Shift+K.", "Presiona Control+Mayús+K.")]
    [InlineData("es-ES", "Press F5.", "Pulse F5.")]
    [InlineData("de-DE", "Press Ctrl+,.", "Drücken Sie Strg+,.")]
    [InlineData("de-DE", "Press Ctrl+.", "Drücken Sie Strg+.")]
    [InlineData("de-DE", "Press Ctrl+/.", "Drücken Sie Strg+/.")]
    [InlineData("de-DE", "Press Ctrl+;.", "Drücken Sie Strg+;.")]
    [InlineData("de-DE", "Press Ctrl+[.", "Drücken Sie Strg+[.")]
    [InlineData("de-DE", "Press Ctrl+].", "Drücken Sie Strg+].")]
    [InlineData("de-DE", "Press Ctrl+-.", "Drücken Sie Strg+-.")]
    [InlineData("de-DE", "Press Ctrl+=.", "Drücken Sie Strg+=.")]
    [InlineData("de-DE", "Press Ctrl+`.", "Drücken Sie Strg+`.")]
    public void TranslationParityAllowsLocalizedOrUnchangedShortcuts(
        string language, string english, string translation)
    {
        Assert.Empty(SyntheticParityErrors(english, translation, language));
    }

    [Theory]
    [InlineData("es-ES", "Press Ctrl+K.", "Press Ctrl+J.")]
    [InlineData("es-ES", "Press Ctrl+1.", "Press Ctrl+9.")]
    [InlineData("es-ES", "Control+K", "Control+J")]
    [InlineData("es-ES", "Press Ctrl+Shift+K.", "Press Ctrl+Shift+J.")]
    [InlineData("es-ES", "Press Ctrl+,", "Press Ctrl+")]
    [InlineData("es-ES", "Press Ctrl+K.", "Press Alt+K.")]
    [InlineData("es-ES", "Press Ctrl+1.", "Press Alt+1.")]
    [InlineData("es-ES", "Alt+Left goes back.", "Alt+Right goes back.")]
    [InlineData("es-ES", "Alt+Left goes back.", "Alt+Derecha vuelve atrás.")]
    [InlineData("fr-FR", "Alt+Left goes back.", "Alt+Droite revient.")]
    [InlineData("ja-JP", "Alt+Left goes back.", "Alt+右 で戻ります。")]
    [InlineData("de-DE", "Alt+Left goes back.", "Alt+Rechts zurück.")]
    [InlineData("es-ES", "Alt+Left goes back.", "Alt+Sides goes back.")]
    public void TranslationParityRejectsChangedShortcutKeys(
        string language, string english, string translation)
    {
        var errors = SyntheticParityErrors(english, translation, language);

        Assert.Equal(
            [$"{language}: Synthetic changed a keyboard shortcut; expected " +
             $"[{string.Join(", ", ShortcutChords(english))}]."],
            errors);
    }

    [Fact]
    public void TranslationParityNormalizesGermanShortcutAliases()
    {
        Assert.Empty(SyntheticParityErrors("Press Ctrl+K.", "Drücken Sie Strg+K.", "de-DE"));
        Assert.Equal(
            ["de-DE: Synthetic changed a keyboard shortcut; expected [Ctrl+K]."],
            SyntheticParityErrors("Press Ctrl+K.", "Drücken Sie Strg+J.", "de-DE"));
        Assert.Empty(SyntheticParityErrors(
            "Press Alt+Left.", "Drücken Sie Alt+Nach-links.", "de-DE"));
        Assert.Equal(
            ["de-DE: Synthetic changed a keyboard shortcut; expected [Ctrl+K]."],
            SyntheticParityErrors("Press Ctrl+K.", "Drücken Sie Umschalt+K.", "de-DE"));
        Assert.Equal(
            ["de-DE: Synthetic changed a keyboard shortcut; expected [Alt+Left]."],
            SyntheticParityErrors("Press Alt+Left.", "Drücken Sie Alt+Rechts.", "de-DE"));
    }

    [Fact]
    public void TranslationParityRejectsChangedTechnicalToken()
    {
        var errors = SyntheticParityErrors(
            "Connect to WSLc.", "Conectar con WSL.");

        Assert.Equal(
            ["es-ES: Synthetic changed technical token 'WSLc'."],
            errors);
    }

    internal static string[] TranslationParityErrors(
        string englishPath, string translationPath, string language)
    {
        XDocument englishDocument;
        XDocument translationDocument;
        try
        {
            englishDocument = XDocument.Load(englishPath);
            translationDocument = XDocument.Load(translationPath);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return [$"{language}: invalid XML/resource file: {ex.Message}"];
        }

        return TranslationParityErrors(englishDocument, translationDocument, language);
    }

    private static string[] TranslationParityErrors(
        XDocument englishDocument, XDocument translationDocument, string language)
    {
        var errors = new List<string>();
        foreach (var pair in DuplicateResourceKeys(translationDocument))
            errors.Add($"{language}: duplicate key '{pair}'.");
        static Dictionary<string, string> Values(XDocument document) =>
            document.Root!.Elements("data")
                .GroupBy(element => (string)element.Attribute("name")!, StringComparer.Ordinal)
                .ToDictionary(group => group.Key,
                    group => (string?)group.First().Element("value") ?? "",
                    StringComparer.Ordinal);

        var english = Values(englishDocument);
        var translation = Values(translationDocument);
        var missing = english.Keys.Except(translation.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        var extra = translation.Keys.Except(english.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        if (missing.Length != 0)
            errors.Add($"{language}: missing keys: {string.Join(", ", missing)}");
        if (extra.Length != 0)
            errors.Add($"{language}: extra keys: {string.Join(", ", extra)}");

        foreach (var pair in english)
        {
            if (!translation.TryGetValue(pair.Key, out var translated))
                continue;
            if (!string.IsNullOrEmpty(pair.Value) && string.IsNullOrWhiteSpace(translated))
                errors.Add($"{language}: {pair.Key} is empty but en-US is not.");

            var expectedPlaceholders = CompositePlaceholders(pair.Value)
                .Order(StringComparer.Ordinal).ToArray();
            var actualPlaceholders = CompositePlaceholders(translated)
                .Order(StringComparer.Ordinal).ToArray();
            if (!expectedPlaceholders.SequenceEqual(actualPlaceholders, StringComparer.Ordinal))
                errors.Add($"{language}: {pair.Key} placeholders differ; expected " +
                    $"[{string.Join(", ", expectedPlaceholders)}], actual [{string.Join(", ", actualPlaceholders)}].");

            foreach (var token in PreservedTechnicalTokens(pair.Value))
                if (!translated.Contains(token, StringComparison.Ordinal))
                    errors.Add($"{language}: {pair.Key} changed technical token '{token}'.");

            if (pair.Key.EndsWith("AccessKey", StringComparison.Ordinal) &&
                translated.EnumerateRunes().Count() != 1)
                errors.Add($"{language}: {pair.Key} must be exactly one Unicode character.");
            if (pair.Key.EndsWith("AccessKey", StringComparison.Ordinal) &&
                !string.Equals(pair.Value, translated, StringComparison.OrdinalIgnoreCase))
                errors.Add($"{language}: {pair.Key} access key differs from en-US; " +
                    $"expected '{pair.Value}', actual '{translated}'.");
            var expectedShortcuts = ShortcutChords(pair.Value);
            var actualShortcuts = ShortcutChords(translated);
            if (ShortcutChordsChanged(expectedShortcuts, actualShortcuts, language))
                errors.Add($"{language}: {pair.Key} changed a keyboard shortcut; expected " +
                    $"[{string.Join(", ", expectedShortcuts)}].");

            if (CompatibilityTopicCount(translated) > CompatibilityTopicCount(pair.Value))
                errors.Add($"{language}: {pair.Key} introduces more Docker, Kubernetes, or Compose mentions than en-US.");
            if (!ContainsCompatibilityClaim(pair.Value, "en-US") &&
                ContainsCompatibilityClaim(translated, language))
                errors.Add($"{language}: {pair.Key} makes a prohibited Docker, Kubernetes, or Compose compatibility claim.");
            var expectedNegations = EnglishTopicNegationCount(pair.Value);
            var actualNegations = LocaleNegationCount(translated, language);
            if (expectedNegations > actualNegations)
                errors.Add($"{language}: {pair.Key} has {actualNegations} negation markers; " +
                    $"expected at least {expectedNegations}.");
        }

        ValidateAccessKeySurfaces(english, translation, language, errors);
        return [.. errors];
    }

    private static string[] SyntheticParityErrors(
        string english, string translation, string language = "es-ES", string key = "Synthetic") =>
        TranslationParityErrors(
            SyntheticResource(english, key), SyntheticResource(translation, key), language);

    private static bool HasUtf8ByteOrderMark(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> bom = stackalloc byte[3];
        var read = stream.Read(bom);
        return HasUtf8ByteOrderMark([.. bom[..read]]);
    }

    private static bool HasUtf8ByteOrderMark(byte[] bytes)
    {
        return bytes.Length >= 3 &&
            bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
    }

    private static string[] DuplicateResourceKeys(XDocument document) =>
        [.. document.Root!.Elements("data")
            .Select(element => (string)element.Attribute("name")!)
            .GroupBy(name => name, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .Order(StringComparer.Ordinal)];

    private static XDocument SyntheticResource(string value, string key = "Synthetic") =>
        new(new XElement("root",
            new XElement("data",
                new XAttribute("name", key),
                new XElement("value", value))));

    private static Regex CompositePlaceholderPattern { get; } =
        new(@"(?<!\{)\{\d+(?:,-?\d+)?(?::[^{}]+)?\}(?!\})", RegexOptions.CultureInvariant);

    private static string[] CompositePlaceholders(string value) =>
        CompositePlaceholderPattern.Matches(value).Select(match => match.Value).ToArray();

    private static HashSet<string> PreservedTechnicalTokens(string value)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in new[]
                 {
                     "WSLc", "WSL", "MCP", "OCI", "VHDX", "PodWin", "MightyB", "wslc", "--session"
                 })
            if (value.Contains(token, StringComparison.Ordinal))
                tokens.Add(token);
        foreach (Match match in Regex.Matches(value,
                     @"`[^`]+`|https?://[^\s<>]+|www\.[^\s<>]+|--[A-Za-z0-9-]+(?:\s+json)?|\bF(?:1[0-2]|[1-9])\b|\b[A-Za-z0-9_-]+\.(?:vhdx|exe|json|yaml|yml|log|png|rst|msix|nupkg)\b",
                     RegexOptions.CultureInvariant))
            tokens.Add(match.Value.TrimEnd('.', ',', ';', ':', ')'));
        return tokens;
    }

    private static string[] ShortcutChords(string value) =>
        [
            .. Regex.Matches(
                    value,
                    @"(?<![\p{L}\p{N}_])" +
                    @"(?<chord>(?:[\p{L}\p{N}_←→↑↓-]+\s*(?:\+|＋)\s*)+" +
                    @"(?:[\p{L}\p{N}_←→↑↓-]+|[^\s\p{L}\p{N}_+＋]))",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)
                .Select(match => StopChordAtScriptChange(match.Groups["chord"].Value)),
            .. Regex.Matches(
                    value,
                    @"(?<![\p{L}\p{N}_])(?<key>F(?:1[0-2]|[1-9]))(?![\p{L}\p{N}])",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)
                .Select(match => match.Groups["key"].Value)
        ];

    private static string StopChordAtScriptChange(string chord)
    {
        var components = Regex.Split(chord, @"\s*(?:\+|＋)\s*");
        if (components.Length < 2)
            return chord;

        var key = components[^1];
        var keyRunes = key.EnumerateRunes().ToArray();
        var scriptStart = keyRunes.Length == 0 ? null : UnicodeScript(keyRunes[0]);
        for (var index = 1; index < keyRunes.Length; index++)
        {
            if (scriptStart == "Latin" && UnicodeScript(keyRunes[index]) == "CJK")
            {
                key = string.Concat(keyRunes[..index].Select(rune => rune.ToString()));
                break;
            }
        }
        components[^1] = key;
        return string.Join("+", components);
    }

    private static string UnicodeScript(System.Text.Rune rune)
    {
        if ((rune.Value >= 0x3040 && rune.Value <= 0x30FF) ||
            rune.Value is >= 0x3400 and <= 0x9FFF)
            return "CJK";
        if (rune.Value is (>= 0x0041 and <= 0x005A) or (>= 0x0061 and <= 0x007A))
            return "Latin";
        return "Other";
    }

    private static bool ShortcutChordsChanged(
        string[] expected, string[] actual, string language)
    {
        if (expected.Length != actual.Length)
            return true;

        for (var index = 0; index < expected.Length; index++)
            if (!string.Equals(
                    NormalizeShortcutChord(expected[index], language),
                    NormalizeShortcutChord(actual[index], language),
                    StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }

    private static string NormalizeShortcutChord(string chord, string language)
    {
        var components = Regex.Split(chord, @"\s*(?:\+|＋)\s*")
            .Select(component => component.Trim())
            .ToArray();
        if (components.Length < 2)
            return chord;

        var normalized = components.Select((component, index) =>
        {
            var value = component.ToLowerInvariant();
            if (index != components.Length - 1)
            {
                if (value is "ctrl" or "control")
                    return "Ctrl";
                if (value is "shift" or "alt")
                    return value == "alt" ? "Alt" : "Shift";
                if (language.StartsWith("de", StringComparison.OrdinalIgnoreCase) &&
                    value is "strg" or "umschalt")
                    return value == "strg" ? "Ctrl" : "Shift";
                if (language.StartsWith("es", StringComparison.OrdinalIgnoreCase) &&
                    value is "mayús" or "mayus")
                    return "Shift";
                if (language.StartsWith("fr", StringComparison.OrdinalIgnoreCase) &&
                    value == "maj")
                    return "Shift";
                return $"UnknownModifier:{component}";
            }

            if ((component.Length == 1 && char.IsAscii(component[0])) ||
                Regex.IsMatch(component, @"\AF(?:1[0-2]|[1-9])\z",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
                return component.ToUpperInvariant();

            var canonical = value switch
            {
                "left" => "Left",
                "right" => "Right",
                "up" => "Up",
                "down" => "Down",
                "esc" or "escape" => "Esc",
                "enter" => "Enter",
                "del" or "delete" => "Del",
                _ => null
            };
            if (canonical is not null)
                return canonical;

            var locale = language[..Math.Min(2, language.Length)].ToLowerInvariant();
            return locale switch
            {
                "es" => value switch
                {
                    "izquierda" => "Left",
                    "derecha" => "Right",
                    "arriba" => "Up",
                    "abajo" => "Down",
                    "entrar" or "intro" => "Enter",
                    "supr" => "Del",
                    _ => $"UnknownKey:{component}"
                },
                "fr" => value switch
                {
                    "gauche" => "Left",
                    "droite" => "Right",
                    "haut" => "Up",
                    "bas" => "Down",
                    "échapp" or "échap" => "Esc",
                    "entrée" => "Enter",
                    "suppr" => "Del",
                    _ => $"UnknownKey:{component}"
                },
                "ja" => value switch
                {
                    "左" or "←" => "Left",
                    "右" or "→" => "Right",
                    "上" or "↑" => "Up",
                    "下" or "↓" => "Down",
                    _ => $"UnknownKey:{component}"
                },
                "de" => value switch
                {
                    "nach-links" or "links" => "Left",
                    "nach-rechts" or "rechts" => "Right",
                    "nach-oben" or "oben" => "Up",
                    "nach-unten" or "unten" => "Down",
                    "eingabe" => "Enter",
                    "entf" => "Del",
                    _ => $"UnknownKey:{component}"
                },
                _ => $"UnknownKey:{component}"
            };
        });
        return string.Join('+', normalized);
    }

    private static int CompatibilityTopicCount(string value) =>
        Regex.Count(
            value,
            @"Docker(?:\s*Engine)?|Kubernetes|Compose|ドッカー|クバネティス|" +
            @"コンポーズ|クーベネティス|クベルネテス",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static bool ContainsCompatibilityClaim(string value, string language)
    {
        var product =
            @"(?:(?:Docker(?:\s*Engine)?|Kubernetes|Compose|ドッカー|クバネティス|" +
            @"コンポーズ|クーベネティス|クベルネテス)(?:\s*(?:API|Engine))?)";
        var claim = language[..Math.Min(2, language.Length)].ToLowerInvariant() switch
        {
            "es" => @"compatib(?:le|ilidad)|admit\w*|soport\w*|funciona\s+con|client\w*",
            "fr" => @"compatib(?:le|ilité)|(?:prend|prise)\s+en\s+charge|support\w*|client\w*",
            "de" => @"kompatib\w*|unterstütz\w*|client\w*",
            "ja" => @"互換(?:性)?|対応|サポート|クライアント",
            _ => @"compatib(?:le|ility)|supports?|client"
        };
        var claimPattern = new Regex(claim, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        var productPattern = new Regex(product, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        var segments = Regex.Split(value,
            @"[.;!?。！？,、，]\s*|\b(?:aber|mais|sino|pero|but|しかし|und|y|et|および)\b|(?:が|けど)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        foreach (var clause in segments)
        {
            foreach (Match claimMatch in claimPattern.Matches(clause))
            {
                var productMatch = productPattern.Matches(clause)
                    .Cast<Match>()
                    .FirstOrDefault(match =>
                        Math.Abs(match.Index - claimMatch.Index) <= 40);
                if (productMatch is null)
                {
                    var claimOffset = value.IndexOf(clause, StringComparison.Ordinal);
                    productMatch = productPattern.Matches(value)
                        .Cast<Match>()
                        .FirstOrDefault(match =>
                            claimOffset >= 0 &&
                            Math.Abs(match.Index - (claimOffset + claimMatch.Index)) <= 40);
                }
                if (productMatch is null)
                    continue;

                var relativeClaimPosition = claimMatch.Index;
                var hasNearbyNegation = HasNegationBefore(clause, relativeClaimPosition, language);
                if (language.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
                    hasNearbyNegation |= HasNegationAfter(
                        clause, relativeClaimPosition + claimMatch.Length, language);
                if (!hasNearbyNegation)
                    return true;
            }
        }

        return false;
    }

    private static bool HasNegationBefore(string value, int position, string language)
    {
        var clauseStart = value.LastIndexOfAny(
            ['.', '!', '?', ';', '。', '！', '？', '\r', '\n'], Math.Max(0, position - 1)) + 1;
        var start = Math.Max(clauseStart, position - 32);
        var prefix = value[start..position];
        foreach (Match match in Regex.Matches(
                     prefix, LocaleNegationPattern(language),
                     RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
        {
            var gap = prefix[(match.Index + match.Length)..];
            if (!gap.Contains(',') &&
                Regex.Count(gap, @"[\p{L}\p{N}]+", RegexOptions.CultureInvariant) <= 4)
                return true;
        }

        return false;
    }

    private static bool HasNegationAfter(string value, int position, string language)
    {
        var clauseEnd = value.IndexOfAny(
            ['.', '!', '?', ';', '。', '！', '？', '\r', '\n'], position);
        var end = Math.Min(clauseEnd < 0 ? value.Length : clauseEnd, position + 32);
        var suffix = value[position..end];
        foreach (Match match in Regex.Matches(
                     suffix, LocaleNegationPattern(language),
                     RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
        {
            var gap = suffix[..match.Index];
            if (!gap.Contains(',') &&
                Regex.Count(gap, @"[\p{L}\p{N}]+", RegexOptions.CultureInvariant) <= 2)
                return true;
        }

        return false;
    }

    private static int EnglishTopicNegationCount(string value)
    {
        var count = 0;
        foreach (var sentence in Regex.Split(value, @"[.!?。！？\r\n]+"))
        {
            if (!Regex.IsMatch(sentence, @"Docker|Kubernetes|Compose",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
                continue;
            count += Regex.Count(
                sentence,
                @"(?ix)\b(?:no|not|never|cannot|can't)\b|\b(?:doesn't|don't|isn't|aren't|wasn't|weren't|won't)\b",
                RegexOptions.CultureInvariant);
        }

        return count;
    }

    private static int LocaleNegationCount(string value, string language)
    {
        return Regex.Count(
            value,
            LocaleNegationPattern(language),
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    private static string LocaleNegationPattern(string language)
    {
        var locale = language[..Math.Min(2, language.Length)].ToLowerInvariant();
        return locale switch
        {
            "es" => @"(?<![\p{L}])(?:no|ni|nunca|jamás)(?![\p{L}])",
            "fr" => @"(?<![\p{L}])(?:ne|pas|aucune?|jamais|rien)(?![\p{L}])|(?<![\p{L}])n['’]",
            "de" => @"(?<![\p{L}])(?:nicht|nie|niemals|keine?|keinen|keiner|keines|keinem)(?![\p{L}])",
            "ja" => @"ない|ません|決して",
            _ => @"(?<![\p{L}])(?:no|not)(?![\p{L}])|" +
                 @"\b(?:never|cannot|can't|doesn't|don't|isn't|aren't|wasn't|weren't|won't)\b"
        };
    }

    private static void ValidateAccessKeySurfaces(
        Dictionary<string, string> english,
        Dictionary<string, string> translation,
        string language,
        List<string> errors)
    {
        var root = RepositoryRoot();
        foreach (var xamlPath in Directory.EnumerateFiles(
                     Path.Combine(root, "src", "PodWin.App"), "*.xaml", SearchOption.AllDirectories)
                 .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")))
        {
            var document = XDocument.Load(xamlPath);
            var keys = document.Descendants().Attributes(xaml + "Uid").Select(attribute =>
            {
                var uid = attribute.Value;
                return english.ContainsKey(uid + ".AccessKey") ? uid + ".AccessKey" : null;
            }).Where(key => key is not null).Cast<string>().ToArray();
            if (keys.Select(key => english[key]).Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Length)
                continue;
            var localized = keys.Where(translation.ContainsKey).Select(key => translation[key]).ToArray();
            var duplicates = localized.GroupBy(value => value, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToArray();
            if (duplicates.Length != 0)
                errors.Add($"{language}: duplicate access keys on {Path.GetRelativePath(root, xamlPath)}: " +
                    string.Join(", ", duplicates));
        }
    }

    internal static IUiStrings English { get; } = new ResourceStrings(key =>
        resources.TryGetValue(key, out var value) ? value : "");

    [Fact]
    public void ImagesUiResourcePropertiesExistOnTheirXamlElements()
    {
        var propertiesByType = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["AutoSuggestBox"] = ["PlaceholderText", "AutomationProperties.Name",
                "AutomationProperties.HelpText", "ToolTipService.ToolTip"],
            ["Border"] = ["AutomationProperties.Name"],
            ["Button"] = ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText",
                "AccessKey", "ToolTipService.ToolTip"],
            ["CheckBox"] = ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText"],
            ["ComboBox"] = ["PlaceholderText", "AutomationProperties.Name", "AutomationProperties.HelpText"],
            ["ComboBoxItem"] = ["Content"],
            ["ContentControl"] = ["AutomationProperties.Name"],
            ["ContentDialog"] = ["Title", "PrimaryButtonText", "CloseButtonText"],
            ["Grid"] = ["AutomationProperties.Name"],
            ["InfoBar"] = ["Title", "Message", "AutomationProperties.Name"],
            ["ItemsControl"] = ["AutomationProperties.Name"],
            ["MenuFlyoutItem"] = ["Text", "AutomationProperties.Name"],
            ["ProgressBar"] = ["AutomationProperties.Name"],
            ["TextBlock"] = ["Text", "AutomationProperties.Name", "AutomationProperties.HelpText"],
            ["TextBox"] = ["Header", "PlaceholderText", "AutomationProperties.Name",
                "AutomationProperties.HelpText"],
            ["ListView"] = ["AutomationProperties.Name"],
        };
        var failures = new List<string>();
        foreach (var file in new[] { "ImagesPage.xaml", "ImagePullDialog.xaml" })
        {
            var document = XDocument.Load(SourcePath(file));
            foreach (var element in document.Descendants().Where(element =>
                         element.Attribute(xaml + "Uid") is not null))
            {
                var uid = (string)element.Attribute(xaml + "Uid")!;
                var properties = propertiesByType.GetValueOrDefault(element.Name.LocalName, []);
                foreach (var key in resources.Keys.Where(key =>
                             key.StartsWith(uid + ".", StringComparison.Ordinal)))
                {
                    var property = key[(uid.Length + 1)..];
                    if (!properties.Contains(property, StringComparer.Ordinal))
                        failures.Add($"{file}: {key} targets {element.Name.LocalName}.{property}");
                }
            }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void ComposeSourceHasCompleteResourceContracts()
    {
        var page = XDocument.Load(SourcePath("ComposePage.xaml"));
        Assert.Empty(ContractErrors(page, composeResources));
        Assert.Equal(
            ["ComposeUnavailableMessage", "ComposeUnavailableTitle"],
            composeResources.Keys.Order().ToArray());
        var state = Assert.Single(page.Descendants(), e => e.Name.LocalName == "EmptyStateView");
        Assert.Equal("{x:Bind ViewModel.Title, Mode=OneWay}", (string?)state.Attribute("Title"));
        Assert.Equal("{x:Bind ViewModel.Message, Mode=OneWay}", (string?)state.Attribute("Subtitle"));
        Assert.Null(state.Attribute("ActionText"));
    }

    [Fact]
    public void EnvironmentPageUsesLocalizedLabelsAndAccessibleNames()
    {
        var page = XDocument.Load(SourcePath("EnvironmentPage.xaml"));
        Assert.Empty(LiteralResourceErrors(page, resources));
        foreach (var element in page.Descendants().Where(element => element.Attribute(xaml + "Uid") is not null))
        {
            var uid = (string)element.Attribute(xaml + "Uid")!;
            Assert.True(resources.ContainsKey(uid + ".Text") ||
                resources.ContainsKey(uid + ".AutomationProperties.Name"), uid);
        }

        Assert.True(resources.ContainsKey("EnvironmentSessionsList.AutomationProperties.Name"));
        Assert.True(resources.ContainsKey("EnvironmentCopyDiagnosticsButton.AutomationProperties.Name"));
        Assert.True(resources.ContainsKey("EnvironmentCopyDiagnosticsButton.AccessKey"));
        Assert.True(resources.ContainsKey("EnvironmentCopyDiagnosticsCopied"));
        Assert.True(resources.ContainsKey("EnvironmentSessionConnectAccessibleName"));
        Assert.True(resources.ContainsKey("EnvironmentSessionDisconnectAccessibleName"));
        Assert.True(resources.ContainsKey("EnvironmentDiscoverAccessKey"));
    }

    [Fact]
    public void OwnedSessionActionsHaveLocalizedStatusAndConfirmationText()
    {
        foreach (var key in new[]
        {
            "OwnedSessionNoTarget", "OwnedSessionStatus", "OwnedSessionStateUnknown",
            "OwnedSessionStateRunning", "OwnedSessionStateStopped", "OwnedSessionStoppedGuidance",
            "OwnedSessionObserveTitle",
            "OwnedSessionObserveMessage",
            "OwnedSessionObserveButton.Content", "OwnedSessionObserveButton.AutomationProperties.Name",
            "OwnedSessionObserveButton.AccessKey", "OwnedSessionObserveConfirm", "OwnedSessionObserveCancel",
            "OwnedSessionUnavailable", "OwnedSessionStateNotice",
            "OwnedSessionExitTitle", "OwnedSessionExitExplanation", "OwnedSessionExitStoppedExplanation",
            "OwnedSessionExitConfirm",
            "OwnedSessionExitFailedTitle", "OwnedSessionExitFailedMessage", "OwnedSessionExitConsentFailed",
            "OwnedSessionExitBusyTitle", "OwnedSessionExitBusyMessage",
            "ShutdownClosingTitle", "ShutdownClosingMessage",
            "OwnedSessionUnknownExitTitle", "OwnedSessionUnknownExitExplanation"
        })
            Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value), key);
    }

    [Fact]
    public void OwnedSessionNoticesLoadLocalizedCodeResources()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        foreach (var key in new[]
        {
            "OwnedSessionUnavailable", "OwnedSessionStateNotice", "OwnedSessionExitBusyTitle",
            "OwnedSessionExitBusyMessage", "OwnedSessionExitFailedTitle", "OwnedSessionExitFailedMessage",
            "OwnedSessionExitConsentFailed", "ShutdownClosingTitle", "ShutdownClosingMessage"
        })
            Assert.Contains($"strings.GetString(\"{key}\")", source);
    }

    [Fact]
    public void SessionLaunchControlsStatusAndConsentDialogsAreLocalizedWithDistinctAccessKeys()
    {
        foreach (var key in new[]
        {
            "SessionLaunchFlowReady", "SessionLaunchAwaitingConsent",
            "SessionLaunchConsentDeclined", "SessionLaunchWorking", "SessionLaunchReadyForObservation",
            "SessionLaunchObserving", "SessionLaunchTerminating", "SessionLaunchOutcomeUnknown",
            "SessionLaunchOutcomeUnknownRecovery", "SessionLaunchCanceled", "SessionLaunchBusy",
            "SessionStorageProfileUnavailable", "SessionStoragePrivateRootUnavailable",
            "SessionStorageRetainedSessionExists", "SessionStorageUnavailable",
            "SessionStorageRetainedSessionUnusable", "SessionStatusRetained",
            "SessionStatusRetainedUnusable", "SessionFlyoutRetainedSession",
            "SessionLaunchCreateConnectTitle", "SessionLaunchCreateConnectExplanation",
            "SessionLaunchCreateConnectExplanationStore", "SessionLaunchCreateConnectConfirm",
            "SessionLaunchReconnectConnectTitle", "SessionLaunchReconnectConnectExplanation",
            "SessionLaunchReconnectConnectConfirm",
            "SessionLaunchTerminateTitle", "SessionLaunchTerminateExplanation", "SessionLaunchTerminateConfirm",
            "ConsentFieldCpus", "ConsentFieldMemory", "ConsentValueMemory", "ConsentValueNotConfirmed"
        })
            Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value), key);

        var accessKeys = new List<string>();
        foreach (var uid in new[] { "SessionLaunchCreateButton", "SessionLaunchReconnectButton", "SessionLaunchTerminateButton" })
        {
            foreach (var property in new[] { "Content", "AutomationProperties.Name", "AccessKey" })
                Assert.True(resources.TryGetValue($"{uid}.{property}", out var value) &&
                    !string.IsNullOrWhiteSpace(value), $"{uid}.{property}");
            accessKeys.Add(resources[$"{uid}.AccessKey"]);
        }

        Assert.Equal(3, accessKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(resources["OwnedSessionObserveButton.AccessKey"], accessKeys, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void RetainedSessionGuidanceUsesEnglishAndPseudoLocaleResources()
    {
        Assert.Equal(
            "A retained PodWin session already exists on this PC. Choose Reconnect to use it. " +
            "To start a new session instead, first remove the retained session; " +
            "see the Stored data section of the user guide.",
            resources["SessionStorageRetainedSessionExists"]);
        Assert.Equal(
            "PodWin could not create or open its private session storage. " +
            "The session action did not start a session.",
            resources["SessionStorageUnavailable"]);
        Assert.Equal(
            "PodWin found retained session data or an incomplete session folder " +
            "on this PC that it can't reuse. " +
            "PodWin never deletes it. To start over, close PodWin and follow the " +
            "Stored data section of the user guide for removal steps. " +
            "Removing the folder permanently deletes every container, image, and volume in it.",
            resources["SessionStorageRetainedSessionUnusable"]);
        Assert.Equal(
            "Retained PodWin session data cannot be reused",
            resources["SessionStatusRetainedUnusable"]);

        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        var strings = new ResourceStrings(key => pseudo[key]);
        var reusable = new SessionStatusInput(
            null, false, ContainerInventoryState.Unknown, null, false, PodWin.Core.SessionState.Unknown,
            SessionStatusOperation.None, false, false, false, false, true, true, true,
            RetainedSession: RetainedSessionProbeResult.Reusable);
        var unusable = reusable with
        {
            RetainedSession = RetainedSessionProbeResult.Unusable
        };

        Assert.Equal(pseudo["SessionStatusRetained"],
            SessionStatusViewModel.Calculate(reusable, strings).Text);
        Assert.Equal(pseudo["SessionFlyoutRetainedSession"],
            SessionFlyoutState.Calculate(reusable, strings).StatusText);
        Assert.Equal(pseudo["SessionStatusRetainedUnusable"],
            SessionStatusViewModel.Calculate(unusable, strings).Text);
        Assert.Equal(pseudo["SessionStorageRetainedSessionUnusable"],
            SessionFlyoutState.Calculate(unusable, strings).StatusText);
        foreach (var key in new[]
        {
            "SessionStorageUnavailable",
            "SessionStorageRetainedSessionUnusable",
            "SessionStatusRetainedUnusable"
        })
            Assert.NotEqual(resources[key], pseudo[key]);
    }

    [Fact]
    public void SessionLaunchConsentExplanationsNameTheExactTargetAndTheirEffects()
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal("Create & connect 'PodWin'?",
            string.Format(culture, resources["SessionLaunchCreateConnectTitle"], "PodWin"));
        Assert.Contains("disk space", resources["SessionLaunchCreateConnectExplanation"]);
        Assert.Contains(
            @"%LOCALAPPDATA%\PodWin.Sessions.Direct",
            resources["SessionLaunchCreateConnectExplanation"]);
        Assert.DoesNotContain(
            @"%USERPROFILE%\.podwin\PodWin.Sessions.Store",
            resources["SessionLaunchCreateConnectExplanation"]);
        Assert.Contains(
            @"%USERPROFILE%\.podwin\PodWin.Sessions.Store",
            resources["SessionLaunchCreateConnectExplanationStore"]);
        Assert.DoesNotContain(
            @"%LOCALAPPDATA%\PodWin.Sessions.Direct",
            resources["SessionLaunchCreateConnectExplanationStore"]);
        Assert.Equal("Reconnect & connect to 'PodWin'?",
            string.Format(culture, resources["SessionLaunchReconnectConnectTitle"], "PodWin"));
        Assert.Equal("Terminate PodWin (ID 29)?",
            string.Format(culture, resources["SessionLaunchTerminateTitle"], "PodWin", 29L));
        Assert.Contains("Disks are retained", resources["SessionLaunchTerminateExplanation"]);
        Assert.Equal("{0} MiB", resources["ConsentValueMemory"]);
    }

    [Fact]
    public void ContainerRowActionsUseLocalizedTextAndAccessibleNames()
    {
        var page = EmbeddedSource("ContainersPage.xaml");
        var rowActions = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ContainerRowActions");
        Assert.False(resources.ContainsKey("ContainerRowActions.Content"));
        Assert.Null(rowActions.Attribute("Content"));
        Assert.Equal("{x:Bind local:ContainerRowText.ActionName(Name, Id)}",
            (string?)rowActions.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind local:ContainerRowText.ActionName(Name, Id)}",
            (string?)rowActions.Attribute("ToolTipService.ToolTip"));
        Assert.Single(rowActions.Descendants(), element => element.Name.LocalName == "FontIcon");
        var actions = page.Descendants().Where(element =>
            (string?)element.Attribute(xaml + "Uid") is
                "ContainerCopyIdAction" or "ContainerLogsAction" or "ContainerStartAction" or "ContainerStopAction" or
                "ContainerRestartAction" or "ContainerDeleteAction" or
                "ContainerActionUnavailableReason").ToArray();

        Assert.Equal(7, actions.Length);
        Assert.True(resources.TryGetValue("ContainerRowDetails.Content", out var detailsLabel));
        Assert.Equal("Details", detailsLabel);
        Assert.False(resources.ContainsKey("ContainerDetailsAction.Text"));
        foreach (var action in actions)
        {
            var uid = (string)action.Attribute(xaml + "Uid")!;
            Assert.True(resources.TryGetValue(uid + ".Text", out var text), uid);
            Assert.True(resources.TryGetValue(uid + ".AutomationProperties.Name", out var name), uid);
            Assert.Equal(text, name);
            var expectedId = uid switch
            {
                "ContainerCopyIdAction" => "{x:Bind local:ContainerRowText.CopyIdActionId(Id)}",
                "ContainerLogsAction" => "{x:Bind local:ContainerRowText.LogsActionId(Id)}",
                "ContainerStartAction" => "{x:Bind local:ContainerRowText.StartActionId(Id)}",
                "ContainerStopAction" => "{x:Bind local:ContainerRowText.StopActionId(Id)}",
                "ContainerRestartAction" => "{x:Bind local:ContainerRowText.RestartActionId(Id)}",
                "ContainerDeleteAction" => "{x:Bind local:ContainerRowText.DeleteActionId(Id)}",
                _ => "{x:Bind local:ContainerRowText.ActionReasonId(Id)}"
            };
            Assert.Equal(expectedId, (string?)action.Attribute("AutomationProperties.AutomationId"));
        }
    }

    [Fact]
    public void ContainerDetailsCodeResourceKeysExistAndAreNonBlank()
    {
        string[] sourceFiles = ["ContainerDetailsViewModel.cs", "ContainerDetailsDialog.xaml.cs"];
        var keys = sourceFiles
            .SelectMany(file => GetStringLiteralKeys(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", file)))
                .Select(literal => literal.Key))
            .Where(key => key.StartsWith("ContainerDetails", StringComparison.Ordinal))
            .Distinct().Order().ToArray();

        string[] expectedKeys =
        [
            "ContainerDetailsClipboardUnavailable", "ContainerDetailsCopied",
            "ContainerDetailsCopiedId", "ContainerDetailsCopiedImage", "ContainerDetailsCopiedValue",
            "ContainerDetailsCopyContainerId", "ContainerDetailsCopyImage", "ContainerDetailsFailed",
            "ContainerDetailsLoading", "ContainerDetailsNoEnvironment", "ContainerDetailsNotReported",
            "ContainerDetailsOverviewFormat", "ContainerDetailsPropertyCreated",
            "ContainerDetailsPropertyExitCode", "ContainerDetailsPropertyHealth",
            "ContainerDetailsPropertyHealthFailures", "ContainerDetailsPropertyHealthLastCheck",
            "ContainerDetailsPropertyId",
            "ContainerDetailsPropertyImage", "ContainerDetailsPropertyMountDestinations",
            "ContainerDetailsPropertyName", "ContainerDetailsPropertyNetworkMode",
            "ContainerDetailsPropertyNetworks", "ContainerDetailsPropertyPorts",
            "ContainerDetailsPropertyState", "ContainerDetailsPropertyUser",
            "ContainerDetailsPropertyWorkingDirectory", "ContainerDetailsReady",
            "ContainerDetailsRevealAccessibleName", "ContainerDetailsRevealed",
            "ContainerDetailsRevealText", "ContainerDetailsValuesRevealedAccessibleName"
        ];
        Assert.Equal(expectedKeys, keys);
        Assert.All(keys, key => Assert.True(
            resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
            $"Missing or blank code resource: {key}"));
    }

    [Fact]
    public void ContainerDetailsTabsLocalizeOnlyShippedSections()
    {
        string[] expectedIds =
        [
            "ContainerDetailsOverviewTab", "ContainerDetailsInspectTab", "ContainerDetailsLogsTab"
        ];
        var dialog = EmbeddedSource("ContainerDetailsDialog.xaml");
        var tabIds = dialog.Descendants()
            .Where(element => element.Name.LocalName == "SelectorBarItem")
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .ToArray();
        Assert.Equal(expectedIds, tabIds);
        Assert.Equal(["Overview", "Inspect", "Logs"],
            expectedIds.Select(id => resources[$"{id}.Text"]).ToArray());

        foreach (var id in expectedIds)
        {
            foreach (var suffix in new[] { ".Text", ".AutomationProperties.Name" })
            {
                var key = id + suffix;
                Assert.False(string.IsNullOrWhiteSpace(resources[key]), key);
            }
        }

        foreach (var removed in new[] { "Exec", "Stats", "Files" })
            Assert.DoesNotContain(resources.Keys,
                key => key.StartsWith($"ContainerDetails{removed}", StringComparison.Ordinal));
    }

    [Fact]
    public void LogActionsDescribeAnExplicitBoundedFollowInsteadOfASnapshotRead()
    {
        Assert.Equal("View container logs", resources["ContainerLogsAction.Text"]);
        Assert.Equal(resources["ContainerLogsAction.Text"],
            resources["ContainerLogsAction.AutomationProperties.Name"]);
        Assert.Equal(resources["ContainerLogsTail.Header"],
            resources["ContainerLogsTail.AutomationProperties.Name"]);
        Assert.Equal(resources["ContainerLogsTimestamps.Content"],
            resources["ContainerLogsTimestamps.AutomationProperties.Name"]);
        string sinceLabel = resources["ContainerLogsSince.Header"];
        Assert.Equal(sinceLabel, resources["ContainerLogsSince.AutomationProperties.Name"]);
        Assert.Contains("UTC", sinceLabel, StringComparison.Ordinal);
        string sinceHelp = resources["ContainerLogsSince.AutomationProperties.HelpText"];
        Assert.Contains("UTC", sinceHelp, StringComparison.Ordinal);
        Assert.Matches(@"\b\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z\b", sinceHelp);
        Assert.EndsWith(".", sinceHelp, StringComparison.Ordinal);
        Assert.Contains(sinceLabel, resources["ContainerLogsReadOptionsNextFollowNote.Text"],
            StringComparison.Ordinal);
    }

    [Fact]
    public void AgentSandboxScopeNoticeUsesFinalAccessibleCopy()
    {
        string title = resources["AgentSandboxesScopeInfo.Text"];
        Assert.Equal("Supported scope", title);
        Assert.Equal(title, resources["AgentSandboxesScopeInfo.AutomationProperties.Name"]);
        Assert.DoesNotContain("preview", title, StringComparison.OrdinalIgnoreCase);
        // The caption and the flyout lines are built from the action tags, so the sentence about an action exists once.
        Assert.Equal("Kill Switch: {0}", resources["AgentSandboxesScopeCaption"]);
        Assert.DoesNotContain("enforcement isn't qualified", resources["AgentSandboxesScopeCaption"], StringComparison.Ordinal);
        Assert.Contains("{0}", resources["AgentSandboxesScopeKillLine"], StringComparison.Ordinal);
        Assert.Contains("{0}", resources["AgentSandboxesScopeDestroyLine"], StringComparison.Ordinal);
        Assert.Contains("{0}", resources["AgentSandboxesScopeRemoveLine"], StringComparison.Ordinal);
        Assert.DoesNotContain(resources.Keys, key => key.StartsWith("AgentSandboxesScopeInfoMessage", StringComparison.Ordinal));
        Assert.Contains("not qualified",
            resources["AgentSandboxQualifier"], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ContainerDetailsDialogLocalizesLabelsAndUsesUniqueKeyboardActions()
    {
        var dialog = EmbeddedSource("ContainerDetailsDialog.xaml");
        foreach (var element in dialog.Descendants().Where(element => element.Attribute(xaml + "Uid") is not null))
        {
            var uid = (string)element.Attribute(xaml + "Uid")!;
            if (element.Name.LocalName == "TextBlock")
            {
                var text = (string?)element.Attribute("Text");
                if (text is null || !text.StartsWith("{x:Bind", StringComparison.Ordinal))
                    Assert.True(resources.TryGetValue(uid + ".Text", out var label) &&
                        !string.IsNullOrWhiteSpace(label), uid);
            }
            var hasBoundName = ((string?)element.Attribute("AutomationProperties.Name"))
                ?.StartsWith("{x:Bind", StringComparison.Ordinal) == true;
            if (!hasBoundName &&
                element.Name.LocalName is "Button" or "ComboBox" or "TextBox" or "SelectorBarItem")
                Assert.True(resources.TryGetValue(uid + ".AutomationProperties.Name", out var name) &&
                    !string.IsNullOrWhiteSpace(name), uid);
            if (element.Name.LocalName == "SelectorBarItem")
                Assert.True(resources.TryGetValue(uid + ".Text", out var label) &&
                    !string.IsNullOrWhiteSpace(label), uid);
            Assert.Null(element.Attribute("Foreground"));
        }
        Assert.True(resources.ContainsKey("ContainerDetailsDialog.Title"));
        Assert.True(resources.ContainsKey("ContainerDetailsDialog.CloseButtonText"));

        var accessKeys = dialog.Descendants()
            .Select(element => (string?)element.Attribute("AccessKey") ??
                resources.GetValueOrDefault((string?)element.Attribute(xaml + "Uid") + ".AccessKey"))
            .OfType<string>().ToArray();
        Assert.Equal(accessKeys.Length, accessKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(accessKeys, key => Assert.False(string.IsNullOrWhiteSpace(key)));
        Assert.Contains("ContainerDetailsJson", dialog.Descendants().Attributes(xaml + "Uid").Select(attribute => attribute.Value));
    }

    [Fact]
    public void ContainerDetailsOverviewShowsTheLiveInspectStatus()
    {
        var dialog = EmbeddedSource("ContainerDetailsDialog.xaml");
        var overviewTab = Assert.Single(dialog.Descendants(), element =>
            element.Name.LocalName == "SelectorBarItem" &&
            (string?)element.Attribute(xaml + "Uid") == "ContainerDetailsOverviewTab");
        Assert.Equal("ContainerDetailsOverviewTab", (string?)overviewTab.Attribute(xaml + "Uid"));
        var overview = Assert.Single(dialog.Descendants(), element =>
            element.Name.LocalName == "ScrollViewer" && (string?)element.Attribute(xaml + "Name") == "OverviewSection");
        var status = Assert.Single(overview.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerDetailsOverviewStatus");
        Assert.Equal("{x:Bind ViewModel.Status, Mode=OneWay}", (string?)status.Attribute("Text"));
        Assert.Equal("Polite", LiveRegionSource.Announces(status));
        Assert.DoesNotContain("ContainerDetailsStatus.AutomationProperties.Name", resources.Keys);
    }

    [Fact]
    public void PublishedPortDialogResourcesExistAndAreNonBlank()
    {
        foreach (var key in new[]
        {
            "PublishedPortHeading.Text", "PublishedPortSchemePicker.Header",
            "PublishedPortSchemePicker.PlaceholderText",
            "PublishedPortSchemePicker.AutomationProperties.Name", "PublishedPortSchemePicker.AccessKey",
            "PublishedPortHttpScheme.Content", "PublishedPortHttpsScheme.Content",
            "PublishedPortCandidates.AutomationProperties.Name",
            "PublishedPortCandidateMessage.AutomationProperties.Name",
            "PublishedPortSelectedUrl.AutomationProperties.Name",
            "PublishedPortOpen.AutomationProperties.Name", "PublishedPortOpen.AccessKey",
            "PublishedPortOpenLabel.Text"
        })
            Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value), key);
    }

    [Fact]
    public void ContainersXamlResourcesCoverEveryStaticLabelAndAccessibleName()
    {
        var page = EmbeddedSource("ContainersPage.xaml");
        Assert.Empty(ContainerContractErrors(page, resources));
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        Assert.Empty(ContainerContractErrors(page, pseudo));
        foreach (var element in page.Descendants().Where(element => element.Attribute(xaml + "Uid") is not null))
        {
            var prefix = (string)element.Attribute(xaml + "Uid")! + ".";
            foreach (var (key, value) in pseudo.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal)))
            {
                Assert.StartsWith("[!! ", value);
                Assert.True(value.Length >= resources[key].Length * 1.3, key);
                Assert.False(value == resources[key], key);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContainersResourceContractRejectsMissingResourcesAndLiteralRegressions(bool missingResource)
    {
        var page = EmbeddedSource("ContainersPage.xaml");
        var values = new Dictionary<string, string>(resources);
        if (missingResource)
            values.Remove("ContainerFilter.AutomationProperties.Name");
        else
            page.Descendants().Single(element => (string?)element.Attribute(xaml + "Uid") == "ContainerFilter")
                .SetAttributeValue("PlaceholderText", "Hard-coded filter");
        Assert.NotEmpty(ContainerContractErrors(page, values));
    }

    private static List<string> ContainerContractErrors(XDocument page, Dictionary<string, string> values)
    {
        var errors = new List<string>();
        foreach (var element in page.Descendants())
        {
            var uid = (string?)element.Attribute(xaml + "Uid");
            foreach (var attribute in element.Attributes().Where(attribute => attribute.Name.LocalName is
                "Text" or "Content" or "Header" or "PlaceholderText" or "AutomationProperties.Name"))
                if (!attribute.Value.StartsWith('{'))
                    errors.Add($"Literal {attribute.Name}");
            var required = element.Name.LocalName switch
            {
                "TextBlock" when element.Attribute("Text") is null &&
                    (string?)element.Attribute(xaml + "Name") != "ActionStatus" => new[] { "Text" },
                "AutoSuggestBox" => ["PlaceholderText", "AutomationProperties.Name", "AutomationProperties.HelpText"],
                "CheckBox" => ["Content", "AutomationProperties.Name"],
                "Button" when element.Descendants().Any(child => child.Name.LocalName == "FontIcon") => [],
                "Button" => ["Content"],
                "MenuFlyoutItem" => ["Text", "AutomationProperties.Name"],
                "ComboBoxItem" => ["Content"],
                "ComboBox" => ["PlaceholderText", "AutomationProperties.Name"],
                "Expander" => ["Header", "AutomationProperties.Name"],
                "ListView" or "ProgressBar" => ["AutomationProperties.Name"],
                _ => []
            };
            foreach (var property in required)
                if (uid is null || !values.TryGetValue(uid + "." + property, out var value) ||
                    string.IsNullOrWhiteSpace(value))
                    errors.Add($"{uid ?? element.Name.LocalName}: missing {property}");
        }
        return errors;
    }

    [Fact]
    public void ImagePageLocalizesItsLabelsAndExposesTheRequiredColumnsAndSorts()
    {
        var page = XDocument.Load(SourcePath("ImagesPage.xaml"));
        Assert.Empty(LiteralResourceErrors(page, resources));

        var values = new[] { "Repository", "Tag", "ID", "Created", "Size", "Usage", "Actions" };
        var columnLabels = page.Descendants()
            .Where(e => e.Name.LocalName == "TextBlock" &&
                ((string?)e.Attribute(xaml + "Uid") is { } uid && uid.StartsWith("ImagesColumn", StringComparison.Ordinal)))
            .Select(e => resources[((string)e.Attribute(xaml + "Uid")!) + ".Text"]);
        Assert.Equal(values, columnLabels);
        Assert.Equal(12, page.Descendants().Count(e => e.Name.LocalName == "ComboBoxItem"));
        Assert.Contains(page.Descendants().Attributes()
            .Where(a => a.Name.LocalName == "Text").Select(a => a.Value), value => value.Contains("CreatedText", StringComparison.Ordinal));
        Assert.Contains("ImagesReadFailed", resources.Keys);
        Assert.Contains("ImagesReadStale", resources.Keys);
        Assert.Equal("An image pull may have changed this inventory. Refresh to see current images.",
            resources["ImagesStaleAfterPull"]);
        Assert.All(page.Descendants(presentation + "ComboBoxItem")
            .Select(element => (string?)element.Attribute(xaml + "Uid"))
            .OfType<string>(), uid =>
            Assert.StartsWith("Sort: ", resources[uid + ".Content"]));
        Assert.Equal("Refresh", resources["ImagesRefresh.Content"]);
        Assert.Equal("Refresh images", resources["ImagesRefresh.AutomationProperties.Name"]);
        foreach (var uid in new[] { "ImageDetailsAction", "ImageCopyIdAction",
                     "ImageCopyReferenceAction", "ImageUsedByAction" })
        {
            Assert.False(string.IsNullOrWhiteSpace(resources[uid + ".Text"]));
            Assert.False(string.IsNullOrWhiteSpace(resources[uid + ".AutomationProperties.Name"]));
        }
    }

    [Fact]
    public void ImagesViewModelUsesLocalizedInventoryAndUsageMessages()
    {
        var model = new ImagesViewModel(English);
        Assert.Equal(resources["ImagesNotConnected"], model.InventoryStatus);
        model.Apply([new ImageSummary("sha256:" + new string('a', 64), "example/web", "stable", "24 MB")], []);
        Assert.Equal(resources["ImagesSnapshotCaptionSingular"], model.InventoryStatus);
        Assert.Equal(resources["ImagesNotReported"], Assert.Single(model.Items).CreatedText);
        Assert.Equal(resources["ImagesUsageUnused"], Assert.Single(model.Items).Usage);
        Assert.False(Assert.Single(model.Items).IsUsageUnknown);
        Assert.Empty(Assert.Single(model.Items).UsageHelp);

        model.Apply([new ImageSummary("sha256:" + new string('a', 64), "example/web", "stable", "24 MB")],
            [new("unknown", "legacy", "unresolved-image", "exited", "", "")]);
        var unknown = Assert.Single(model.Items);
        Assert.Equal("Usage unknown", unknown.Usage);
        Assert.Equal(resources["ImagesUsageUnknown"], unknown.Usage);
        Assert.True(unknown.IsUsageUnknown);
        Assert.Equal(resources["ImagesUsageUnknownHelp"], unknown.UsageHelp);
        Assert.Equal("Image identity could not be resolved unambiguously.", unknown.UsageHelp);
    }

    [Fact]
    public void ImagesSnapshotCaptionPluralizesAndShowsTheReadTimeOnlyWhenKnown()
    {
        var rows = new[]
        {
            new ImageSummary("sha256:" + new string('a', 64), "example/web", "stable", "24 MB"),
            new ImageSummary("sha256:" + new string('b', 64), "example/api", "stable", "18 MB"),
        };
        var captured = new DateTimeOffset(2026, 5, 4, 13, 30, 0, TimeSpan.Zero);

        var unknownTime = new ImagesViewModel(English);
        unknownTime.Apply(rows, [], null);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture,
            resources["ImagesSnapshotCaption"], 2), unknownTime.InventoryStatus);

        var knownTime = new ImagesViewModel(English);
        knownTime.Apply(rows, [], captured);
        var readTime = captured.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture,
            resources["ImagesSnapshotCaptionTimed"], string.Format(System.Globalization.CultureInfo.CurrentCulture,
                resources["ImagesSnapshotCaption"], 2), readTime), knownTime.InventoryStatus);
        Assert.Contains(readTime, knownTime.InventoryStatus, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en-US", "1,000")]
    [InlineData("de-DE", "1.000")]
    public void ImageCountsAndUsageUseCultureAwareGrouping(string cultureName, string grouped)
    {
        var prior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var rows = Enumerable.Range(0, 1000).Select(index =>
                new ImageSummary("sha256:" + index.ToString("x64", CultureInfo.InvariantCulture),
                    index == 0 ? "example/web" : $"example/image-{index}", "latest", "1 MB")).ToArray();
            var containers = Enumerable.Range(0, 1000).Select(index =>
                new ContainerSummary(index.ToString(CultureInfo.InvariantCulture), "web-" + index,
                    "example/web:latest", "exited", "", "")).ToArray();
            var model = new ImagesViewModel(English);

            model.Apply(rows, containers);

            Assert.Contains(grouped, model.InventoryStatus, StringComparison.Ordinal);
            Assert.Contains(grouped,
                model.Items.Single(row => row.Repository == "example/web").Usage, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = prior;
        }
    }

    [Fact]
    public void ImagePullControlsHaveLocalizedNamesAndFailClosedOptions()
    {
        var page = XDocument.Load(SourcePath("ImagesPage.xaml"));
        var dialog = XDocument.Load(SourcePath("ImagePullDialog.xaml"));
        var cancel = Assert.Single(page.Descendants(), element => (string?)element.Attribute(xaml + "Uid") == "ImagePullCancel");
        Assert.Equal("ImagePullCancel", (string?)cancel.Attribute("AutomationProperties.AutomationId"));
        Assert.False(string.IsNullOrWhiteSpace(resources["ImagePullCancel.AutomationProperties.Name"]));
        var referenceControl = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagePullReference");
        Assert.Equal("ImagePullReference",
            (string?)referenceControl.Attribute("AutomationProperties.AutomationId"));
        Assert.False(string.IsNullOrWhiteSpace(resources["ImagePullReference.AutomationProperties.Name"]));
        Assert.Equal("{x:Bind ViewModel.HasRunningOwner, Mode=OneWay}",
            (string?)referenceControl.Attribute("Visibility"));
        Assert.DoesNotContain(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagePullAllTags");
        var dialogCode = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "ImagePullDialog.xaml.cs"));
        Assert.Contains("\"ImagePullStart\"", dialogCode, StringComparison.Ordinal);
        Assert.Equal("Review pull…", resources["ImagePullDialog.PrimaryButtonText"]);
        Assert.Equal("Pull unavailable", resources["ImagePullDialogUnavailable.Title"]);
        // The bar opens together with the dialog, so WinUI never says it and a screen reader hears only what has the
        // focus. Its accessible name therefore carries the reason and is bound from the view model. A fixed resource
        // name would replace that binding, so none exists, and the button carries the reason as its help text too.
        Assert.DoesNotContain("ImagePullDialogUnavailable.AutomationProperties.Name", resources.Keys);
        var unavailable = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagePullDialogUnavailable");
        Assert.Equal("{x:Bind SessionSwitch.PullName, Mode=OneWay}",
            (string?)unavailable.Attribute("AutomationProperties.Name"));
        Assert.Equal("Pull unavailable. {0}", resources["ImagePullUnavailableName"]);
        Assert.Contains("needs the PodWin session", new ImagesViewModel(English).Pull.Status);
        Assert.False(new ImagesViewModel(English).Pull.CanPull);
        Assert.Equal("Refresh inventory", resources["OutcomeRefresh.Content"]);
        Assert.Equal("Pulling…", resources["ImagesPullOpenPullingLabel"]);
        Assert.Equal("{0}: latest layer {1} / {2} (not overall progress)",
            resources["ImagePullProgressKnownFormatted"]);
        Assert.Equal("{0}: latest layer {1}; total unknown",
            resources["ImagePullProgressUnknownFormatted"]);
        Assert.DoesNotContain(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagePullDialogIntro");
        var reference = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagePullReference");
        var signpost = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagePullSignpost");
        Assert.Equal("ImagePullReference", (string?)reference.Attribute(xaml + "Uid"));
        Assert.Equal(reference.ElementsAfterSelf().First(), signpost);
        Assert.Equal("{x:Bind ViewModel.HasRunningOwner, Mode=OneWay}",
            (string?)signpost.Attribute("Visibility"));
        Assert.Equal("Close", (string?)dialog.Root!.Attribute("DefaultButton"));
        Assert.Equal("ImagePullSignpost",
            (string?)signpost.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("Next, you'll confirm the image and the PodWin session. Nothing downloads until you confirm.",
            resources["ImagePullSignpost.Text"]);
        Assert.Equal(resources["ImagePullSignpost.Text"],
            resources["ImagePullReference.AutomationProperties.HelpText"]);
        var openSession = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagePullOpenSessionControls");
        // The unavailable bar offers the same label and accessible name as every other entry point.
        Assert.Equal("{x:Bind SessionSwitch.ActionText, Mode=OneWay}", (string?)openSession.Attribute("Content"));
        Assert.Equal("{x:Bind SessionSwitch.ActionName, Mode=OneWay}",
            (string?)openSession.Attribute("AutomationProperties.Name"));
        // The focused button is what a screen reader reads when the dialog opens, so it gives the reason as help text.
        Assert.Equal("{x:Bind SessionSwitch.PullMessage, Mode=OneWay}",
            (string?)openSession.Attribute("AutomationProperties.HelpText"));
        Assert.Equal("OpenSessionControls_Click", (string?)openSession.Attribute("Click"));
        Assert.Equal("Switch to PodWin session", resources["SessionSwitchActionText"]);
        Assert.Equal(resources["SessionSwitchActionText"], resources["SessionSwitchActionName"]);
        Assert.Equal(resources["SessionSwitchActionText"], resources["SessionSwitchButton.Content"]);
        Assert.Equal(resources["SessionSwitchActionText"],
            resources["SessionSwitchButton.AutomationProperties.Name"]);
        foreach (var stage in Enum.GetNames<PodWin.Core.ImagePullStage>())
            Assert.False(string.IsNullOrWhiteSpace(resources["ImagePullStage" + stage]));
    }

    [Fact]
    public void ImagePullSectionOrdersStatusCancelAndProgress()
    {
        var page = XDocument.Load(SourcePath("ImagesPage.xaml"));
        var section = Assert.Single(page.Descendants(), element => element.Name.LocalName == "Border" &&
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesPullSection");
        Assert.Equal(
            "{x:Bind local:ImagesPage.ImagePullVisibility(ShowsImagePull, ViewModel.Pull.IsPulling), Mode=OneWay}",
            (string?)section.Attribute("Visibility"));
        var panel = Assert.Single(section.Elements());
        var children = panel.Elements().ToList();
        var ids = children.Select(element => (string?)element.Attribute("AutomationProperties.AutomationId")).ToList();
        Assert.Equal(new[] { null, "ImagesPullInventoryStatus" }, ids);
        Assert.DoesNotContain(page.Descendants(), element => (string?)element.Attribute(xaml + "Uid") == "ImagesPullPanelHeading");

        var running = children[0];
        var runningParts = Assert.Single(running.Elements()).Elements().ToArray();
        Assert.Equal(2, runningParts.Length);
        var statusRow = runningParts[0];
        var status = Assert.Single(statusRow.Elements(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagePullStatus");
        Assert.Equal("{x:Bind ViewModel.Pull.Status, Mode=OneWay}", (string?)status.Attribute("Text"));
        Assert.Equal("Polite", LiveRegionSource.Announces(status));
        // The text carries a byte count, so the line is read when the step changes and not for every count.
        Assert.Equal("{x:Bind ViewModel.Pull.StatusPhase, Mode=OneWay}", LiveRegionSource.Phase(status));
        var cancel = Assert.Single(statusRow.Elements(), element => (string?)element.Attribute(xaml + "Uid") == "ImagePullCancel");
        Assert.Equal("{x:Bind ViewModel.Pull.CanCancel, Mode=OneWay}", (string?)cancel.Attribute("IsEnabled"));
        Assert.DoesNotContain(section.Descendants(), element => element.Name.LocalName == "ProgressRing");

        var progress = runningParts[1];
        Assert.Equal("ImagePullProgress", (string?)progress.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("True", (string?)progress.Attribute("IsIndeterminate"));

        var inventoryStatus = children[1];
        Assert.Equal("{x:Bind ViewModel.IsPullInventoryStatusVisible, Mode=OneWay}",
            (string?)inventoryStatus.Attribute("Visibility"));
        Assert.Equal("{x:Bind ViewModel.InventoryStatus, Mode=OneWay}",
            (string?)inventoryStatus.Attribute("Text"));
        Assert.Equal("{StaticResource PodWinCaptionStyle}",
            (string?)inventoryStatus.Attribute("Style"));
        Assert.Equal("Wrap", (string?)inventoryStatus.Attribute("TextWrapping"));
        Assert.Equal("Polite", LiveRegionSource.Announces(inventoryStatus));

        Assert.False(string.IsNullOrWhiteSpace(resources["ImagePullBusy.AutomationProperties.Name"]));
        Assert.False(string.IsNullOrWhiteSpace(resources["OutcomeBar.AutomationProperties.Name"]));
    }

    [Fact]
    public void ImagePageAccessKeysDoNotCollideWithShellOrSettingsNavigation()
    {
        var page = XDocument.Load(SourcePath("ImagesPage.xaml"));
        var shell = EmbeddedSource("MainWindow.xaml");
        var shellKeys = shell.Descendants().Attributes("AccessKey").Select(attribute => attribute.Value).Append("S");
        var pageKeys = page.Descendants().Select(element =>
            (string?)element.Attribute("AccessKey") ??
            resources.GetValueOrDefault((string?)element.Attribute(xaml + "Uid") + ".AccessKey"))
            .OfType<string>().ToArray();

        Assert.Contains("P", pageKeys);
        Assert.Contains(resources["ImagePullCancel.AccessKey"], pageKeys);
        Assert.All(pageKeys, key => Assert.False(string.IsNullOrWhiteSpace(key)));
        Assert.Equal(pageKeys.Length, pageKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Empty(pageKeys.Intersect(shellKeys, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void ImagesInventoryKeepsAVisibleRegionWhenPullControlsNeedMoreHeight()
    {
        var page = XDocument.Load(SourcePath("ImagesPage.xaml"));
        var grid = Assert.Single(page.Root!.Elements(presentation + "Grid"));
        var rows = grid.Element(presentation + "Grid.RowDefinitions")!.Elements(presentation + "RowDefinition").ToArray();
        Assert.Equal(["Auto", "*"], rows.Select(row => (string?)row.Attribute("Height")));

        var controls = Assert.Single(grid.Elements(presentation + "ScrollViewer"));
        Assert.Equal("0", (string?)controls.Attribute("Grid.Row"));
        var pull = controls.Descendants(presentation + "Border").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesPullSection");
        Assert.Equal(
            "{x:Bind local:ImagesPage.ImagePullVisibility(ShowsImagePull, ViewModel.Pull.IsPulling), Mode=OneWay}",
            (string?)pull.Attribute("Visibility"));
        Assert.Equal("ImagesPullSection", (string?)pull.Attribute(xaml + "Uid"));
        Assert.Equal("Image pull status", resources["ImagesPullSection.AutomationProperties.Name"]);

        var results = Assert.Single(grid.Elements(presentation + "Grid"),
            element => (string?)element.Attribute(xaml + "Name") == "ImagesInventoryResults");
        var inventory = Assert.Single(results.Elements(presentation + "ListView"));
        Assert.Equal("1", (string?)inventory.Attribute("Grid.Row"));
        Assert.Equal("ImagesList", (string?)inventory.Attribute(xaml + "Uid"));
        Assert.Equal("WSLc images", resources["ImagesList.AutomationProperties.Name"]);
    }

    [Fact]
    public void ContractCheckRejectsHardCodedComposeCopyInActualSource()
    {
        var page = XDocument.Load(SourcePath("ComposePage.xaml"));
        var state = page.Descendants().First(e => e.Name.LocalName == "EmptyStateView");
        state.SetAttributeValue("Title", "Accidentally hard-coded");
        Assert.Contains(ContractErrors(page, composeResources), e => e.Contains("literal Title", StringComparison.Ordinal));
    }

    [Fact]
    public void ExpandedAccentedResourcesReachEveryComposeTextAndViewModel()
    {
        var pseudo = composeResources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        var model = new ComposeViewModel(new ResourceStrings(key => pseudo[key]));
        Assert.Equal(pseudo["ComposeUnavailableTitle"], model.Title);
        Assert.Equal(pseudo["ComposeUnavailableMessage"], model.Message);
        var page = XDocument.Load(SourcePath("ComposePage.xaml"));
        Assert.Empty(ContractErrors(page, pseudo));
        var state = Assert.Single(page.Descendants(), e => e.Name.LocalName == "EmptyStateView");
        Assert.Equal("{x:Bind ViewModel.Title, Mode=OneWay}", (string?)state.Attribute("Title"));
        Assert.Equal("{x:Bind ViewModel.Message, Mode=OneWay}", (string?)state.Attribute("Subtitle"));
        foreach (var (key, value) in pseudo)
        {
            Assert.StartsWith("[!! ", value);
            Assert.Contains('é', value);
            Assert.True(value.Length >= resources[key].Length * 1.3, key);
        }
    }

    [Fact]
    public async Task SettingsNoticesAndVolumeStatesComeFromLocalizedResources()
    {
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        var strings = new ResourceStrings(key => pseudo[key]);
        var volumes = new VolumesViewModel(strings);
        Assert.Equal(pseudo["VolumesEmptyTitleNotConnected"], volumes.EmptyStateTitle);
        Assert.Equal(pseudo["VolumesEmptySubtitleNotConnected"], volumes.EmptyStateSubtitle);
        volumes.SetSessionConnected(true);
        Assert.Equal(pseudo["VolumesEmptyTitleNotRead"], volumes.EmptyStateTitle);
        Assert.Equal(pseudo["VolumesEmptySubtitleNotRead"], volumes.EmptyStateSubtitle);

        var settings = new SettingsViewModel(new SandboxTestSettings { FailSave = true }, strings);
        await settings.LoadAsync(CancellationToken.None);
        await settings.SetAppearanceAsync(Appearance.Light, CancellationToken.None);
        Assert.Equal(pseudo["SettingsAppearanceNotSaved"], settings.Notice);
        await settings.SetAgentSandboxSettingsAsync(AgentSandboxSettings.DisabledDefaults, CancellationToken.None);
        Assert.Equal(pseudo["SettingsAgentSandboxesNotSaved"], settings.Notice);
    }

    [Theory]
    [InlineData(SettingsLoadNotice.UnsupportedSchema, new[] { "SettingsLoadUnsupportedSchema" })]
    [InlineData(SettingsLoadNotice.Invalid, new[] { "SettingsLoadInvalid" })]
    [InlineData(SettingsLoadNotice.Unreadable, new[] { "SettingsLoadUnreadable" })]
    [InlineData(SettingsLoadNotice.PlacementIgnored, new[] { "SettingsLoadPlacementIgnored" })]
    [InlineData(SettingsLoadNotice.AgentSandboxesIgnored, new[] { "SettingsLoadAgentSandboxesIgnored" })]
    [InlineData(SettingsLoadNotice.PlacementIgnored | SettingsLoadNotice.AgentSandboxesIgnored,
        new[] { "SettingsLoadPlacementIgnored", "SettingsLoadAgentSandboxesIgnored" })]
    [InlineData(SettingsLoadNotice.None, new string[0])]
    public async Task SettingsLoadNoticesComeFromLocalizedResourcesInAFixedOrder(SettingsLoadNotice notice, string[] keys)
    {
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        var settings = new SettingsViewModel(new RecordingSettingsStore(new(new(), notice)), new ResourceStrings(key => pseudo[key]));
        await settings.LoadAsync(CancellationToken.None);
        Assert.Equal(keys.Length == 0 ? null : string.Join(' ', keys.Select(key => pseudo[key])), settings.Notice);
    }

    [Fact]
    public async Task ContainerInventoryTextKeepsItsEnglishWording()
    {
        var capturedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        string P(string key, params object[] values) => string.Format(CultureInfo.CurrentCulture, resources[key], values);
        Assert.Equal(
            ExpectedContainerInventoryText(new ResourceFormatter(P), capturedAt),
            await WalkContainerInventoryText(English, capturedAt));
        Assert.Equal("Connect a WSLc session", English.GetString("ContainersEmptyTitleNotConnected"));
    }

    [Fact]
    public async Task ContainerInventoryTextComesFromLocalizedResources()
    {
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        string P(string key, params object[] values) => string.Format(CultureInfo.CurrentCulture, pseudo[key], values);
        var capturedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        Assert.Equal(
            ExpectedContainerInventoryText(new ResourceFormatter(P), capturedAt),
            await WalkContainerInventoryText(new ResourceStrings(key => pseudo[key]), capturedAt));
    }

    private delegate string ResourceFormatter(string key, params object[] values);

    private static string[] ExpectedContainerInventoryText(ResourceFormatter p, DateTimeOffset capturedAt)
    {
        string Timed(string count) => p("ContainersSnapshotCaptionTimed",
            p("ContainersSnapshotCaption", count),
            capturedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
        var readyEmpty = Timed(p("ContainersCount", 0, 0));
        var lastKnownEmpty = Timed(p("ContainersCountLastKnown", p("ContainersCount", 0, 0)));
        var filtered = Timed(p("ContainersCountSingular", 0, 1));
        var filteredLastKnown = Timed(p("ContainersCountLastKnown", p("ContainersCountSingular", 0, 1)));
        var readySingle = Timed(p("ContainersCountSingular", 1, 1));
        string notConnected = p("ContainersNotConnected");
        string notConnectedTitle = p("ContainersEmptyTitleNotConnected");
        string notConnectedSubtitle = p("ContainersEmptySubtitleNotConnected");
        string countUnknown = p("ContainersCountUnknown");
        return
        [
            notConnected, notConnectedTitle, notConnectedSubtitle, countUnknown,
            p("ContainersLoadingInitial"), p("ContainersEmptyTitleLoading"), p("ContainersEmptySubtitleLoading"), countUnknown,
            p("ContainersReadFailed"), p("ContainersEmptyTitleUnavailable"), p("ContainersEmptySubtitleUnavailable"), countUnknown,
            readyEmpty, p("ContainersEmptyTitleNoItems"), p("ContainersEmptySubtitleNoItems"), readyEmpty,
            p("ContainersLoadingRefresh"), p("ContainersEmptyTitleLoading"), p("ContainersEmptySubtitleLoading"), lastKnownEmpty,
            "", p("ContainersEmptyTitleStale"), p("ContainersEmptySubtitleStale"), lastKnownEmpty,
            filtered, p("ContainersEmptyTitleNoMatches"), p("ContainersEmptySubtitleNoMatches"), filtered,
            p("ContainersLoadingRefresh"), p("ContainersEmptyTitleLoading"), p("ContainersEmptySubtitleLoading"), filteredLastKnown,
            "", p("ContainersEmptyTitleStale"), p("ContainersEmptySubtitleStaleFiltered"), filteredLastKnown,
            readySingle, "",
            p("ContainersSummaryFormat", "c1", "web", "nginx", p("ContainersStateRunning"), "Up", p("ContainersNotReported")),
            p("ContainersSummaryFormat", "c1", "web", "nginx", p("ContainersStateRunning"), "Up", p("ContainersNotReported")),
            p("ContainersSelectionTarget", "web"),
            notConnected, notConnectedTitle, notConnectedSubtitle, countUnknown,
        ];
    }

    private static async Task<string[]> WalkContainerInventoryText(IUiStrings strings, DateTimeOffset capturedAt)
    {
        var model = new ContainersViewModel(strings);
        var row = new ContainerSummary("c1", "web", "nginx", "running", "Up", "");
        List<string> text = [];
        void Capture() => text.AddRange([model.InventoryStatus, model.EmptyStateTitle, model.EmptyStateSubtitle, model.ItemCountText]);
        async Task CaptureFailedRead()
        {
            var pending = new TaskCompletionSource<Inventory>();
            var read = model.ReadInventoryAsync(_ => pending.Task, CancellationToken.None);
            Capture();
            pending.SetException(new OperationCanceledException());
            await Assert.ThrowsAsync<OperationCanceledException>(() => read);
            Capture();
        }

        Capture();
        await CaptureFailedRead();
        model.Apply([], capturedAt);
        Capture();
        await CaptureFailedRead();
        model.Apply([row], capturedAt);
        model.SearchText = "absent";
        Capture();
        await CaptureFailedRead();
        model.Apply([row], capturedAt);
        model.SearchText = "";
        model.SetSelection([row]);
        text.AddRange([model.ItemCountText, model.SelectionCountText, model.SelectedDetails, model.SelectionPaneText, model.SelectionTargetText]);
        model.Apply(null);
        Capture();
        return [.. text];
    }

    [Fact]
    public void ContainerRowAccessibleNameUsesVisibleFieldsAndNotReported()
    {
        var row = new ContainerSummary("c1-0123456789ab", "smoke-web", "smoke:latest", "running", "Up", "");
        Assert.Equal("smoke-web, Running, Up, image smoke:latest", ContainersViewModel.RowAccessibleName(row, English));
        Assert.Equal(
            "smoke-web, Running, Up, image smoke:latest, last-known snapshot; stale",
            ContainersViewModel.RowAccessibleName(row, English, isSnapshotStale: true));

        var empty = new ContainerSummary("c2-0123456789ab", "", " ", "", "", "");
        Assert.Equal("Not reported, Not reported, Not reported, image Not reported",
            ContainersViewModel.RowAccessibleName(empty, English));
    }

    [Fact]
    public void ContainerRowTextKeepsItsEnglishWording() => Assert.Equal(
    [
        "web", "Not reported", "Not reported",
        "More actions for web, container ID c1", "More actions for Not reported, container ID Not reported",
        "Not reported", "Not reported · Not reported · c1",
        "Details for web, container ID c1", "Details for Not reported, container ID Not reported",
        "Running · Up", "Image: nginx · Ports: Not reported"
    ], WalkContainerRowText(English));

    [Fact]
    public void ContainerRowTextComesFromLocalizedResources()
    {
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        string P(string key, params object[] values) => string.Format(CultureInfo.CurrentCulture, pseudo[key], values);
        var missing = pseudo["ContainersNotReported"];
        Assert.Equal(
        [
            "web", missing, missing,
            P("ContainersRowActionName", "web", "c1"), P("ContainersRowActionName", missing, missing),
            missing, P("CommandPaletteContainerDetails", missing, missing, "c1"),
            P("ContainersRowDetailsName", "web", "c1"), P("ContainersRowDetailsName", missing, missing),
            P("ContainersRowSummary", pseudo["ContainersStateRunning"], "Up"), P("ContainersRowFacts", "nginx", missing)
        ], WalkContainerRowText(new ResourceStrings(key => pseudo[key])));
    }

    [Fact]
    public void ImageRowActionNameComesFromLocalizedResources()
    {
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        var strings = new ResourceStrings(key => pseudo[key]);
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, pseudo["ImagesRowActionName"], "web", "stable", "abc"),
            ImagesViewModel.RowActionName("web", "stable", "abc", strings));
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, pseudo["ImagesRowActionName"], "web", pseudo["ContainersNotReported"], "abc"),
            ImagesViewModel.RowActionName("web", " ", "abc", strings));
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, pseudo["ImagesRowActionTooltip"], "web", "stable"),
            ImagesViewModel.RowActionTooltip("web", "stable", strings));
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, pseudo["ImagesRowActionTooltip"], "web", pseudo["ContainersNotReported"]),
            ImagesViewModel.RowActionTooltip("web", " ", strings));
    }

    [Fact]
    public void ImageRowActionTooltipExistsInEveryShippedLocaleWithMatchingPlaceholders()
    {
        var strings = Path.Combine(RepositoryRoot(), "src", "PodWin.App", "Strings");
        foreach (var locale in new[] { "de-DE", "en-US", "es-ES", "fr-FR", "ja-JP" })
        {
            var resource = XDocument.Load(Path.Combine(strings, locale, "Resources.resw"));
            var value = (string?)resource.Root!.Elements("data")
                .Single(element => (string?)element.Attribute("name") == "ImagesRowActionTooltip")
                .Element("value");
            Assert.False(string.IsNullOrWhiteSpace(value), locale);
            Assert.Equal(["{0}", "{1}"], CompositePlaceholders(value!), StringComparer.Ordinal);
        }
    }

    // The only test that hands strings to the static row-template wrapper, so it cannot race another caller.
    [Fact]
    public void ContainerRowTemplateFunctionsUseTheHandedOverStrings()
    {
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        PodWin.App.ContainerRowText.Use(new ResourceStrings(key => pseudo[key]));
        Assert.Equal(
        [
            "web", pseudo["ContainersNotReported"],
            string.Format(CultureInfo.CurrentCulture, pseudo["ContainersRowActionName"], "web", "c1"),
            string.Format(CultureInfo.CurrentCulture, pseudo["ContainersRowDetailsName"], "web", "c1"),
            string.Format(CultureInfo.CurrentCulture, pseudo["ContainersRowSummary"], pseudo["ContainersStateRunning"], "Up"),
            string.Format(CultureInfo.CurrentCulture, pseudo["ContainersRowFacts"], "nginx", pseudo["ContainersNotReported"]),
            pseudo["ContainersStateRunning"], "Up"
        ],
        [
            PodWin.App.ContainerRowText.Display("web"), PodWin.App.ContainerRowText.Display(" "),
            PodWin.App.ContainerRowText.ActionName("web", "c1"),
            PodWin.App.ContainerRowText.DetailsName("web", "c1"),
            PodWin.App.ContainerRowText.Summary("running", "Up"),
            PodWin.App.ContainerRowText.Facts("nginx", " "),
            PodWin.App.ContainerRowText.StateLabel("running"),
            PodWin.App.ContainerRowText.StateStatus("running", "Up")
        ]);
    }

    private static readonly ImmutableArray<string> consentArgv = ["sh", "-c", "echo \"hi\" > /tmp/x"];

    private const string ttlAndBudgetNotice =
        "TTL or an observed token-budget limit automatically stops the owned workload. " +
        "When the output budget is spent, later commands are refused; the sandbox keeps running until TTL, Kill Switch, or Destroy. " +
        "Cancellation may leave an uncertain outcome. ";

    // Consent text must not drift: the expected values are the English wording, copied verbatim.
    [Fact]
    public void AgentMcpTextKeepsItsEnglishWording()
    {
        var capability = English.GetString("AgentSandboxesCapability");
        Assert.Equal(new ConsentContent("Enable agent MCP for this launch?",
            [new ConsentField("Applies to", "This PodWin launch only")],
            "This opens a current-user local pipe for the App-issued stdio sidecar. Each create, execute, and destroy " +
            "request still requires fresh, specific confirmation. A saved preference never starts this listener. " +
            "Disabling cancels pending requests. Closing PodWin makes the sidecar unavailable; it never auto-launches PodWin.\n\n" +
            capability, "Enable for this launch", "Cancel"), AgentMcpText.Enable(English));

        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);
        Assert.Equal(new ConsentContent("Run a command for a local agent?",
            [
                new ConsentField("Requested by", "A local agent over MCP"),
                new ConsentField("Sandbox ID", id.ToString("D"), true),
                new ConsentField("Container", "c1", true),
                new ConsentField("Image", "alpine:3.20", true),
                new ConsentField("Resources", "1 CPUs · 512 MiB"),
                new ConsentField("Allowed hosts", "None (deny-all)"),
                new ConsentField("Timeouts", "300 seconds TTL · 30 seconds per command"),
                new ConsentField("Output", "65536 bytes per command · 4 MB total"),
                new ConsentField("Token budget", "disabled (usage unavailable)"),
                new ConsentField("Command (exact argv, not a shell)", """["echo","hi"]""", true),
            ],
            ttlAndBudgetNotice + capability, "Run command", "Cancel"),
            AgentMcpText.Operation(
                English, SandboxOperation.Execute, config, id, "c1", ["echo", "hi"], RuntimeChannel.Direct));

        Assert.Equal(new ConsentContent("Create a sandbox for a local agent?",
            [
                new ConsentField("Requested by", "A local agent over MCP"),
                new ConsentField("Sandbox ID", id.ToString("D"), true),
                new ConsentField("Container", "not created"),
                new ConsentField("Image", "alpine:3.20", true),
                new ConsentField("Resources", "1 CPUs · 512 MiB"),
                new ConsentField("Linux privileges (capabilities)", "Removed only with WSLc 3.1.0 or later. PodWin doesn't know the version on this PC yet."),
                new ConsentField("Allowed hosts", "None (deny-all)"),
                new ConsentField("Timeouts", "300 seconds TTL · 30 seconds per command"),
                new ConsentField("Output", "65536 bytes per command · 4 MB total"),
                new ConsentField("Token budget", "disabled (usage unavailable)"),
            ],
            ttlAndBudgetNotice + "Create pulls this image from its registry into a new private WSLc session and starts " +
            "one container with networking disabled. " + capability, "Create sandbox", "Cancel"),
            AgentMcpText.Operation(
                English, SandboxOperation.Create, config, id, null, [], RuntimeChannel.Direct));

        foreach (var operation in new[] { SandboxOperation.Kill, SandboxOperation.Reclaim })
        {
            var actual = AgentMcpText.Operation(
                English, operation, config, id, "c1", [], RuntimeChannel.Direct);
            Assert.DoesNotContain("Requested by", actual.Fields.Select(field => field.Label));
            Assert.Equal(ttlAndBudgetNotice + capability, actual.Explanation);
        }

        // Release is the person's own action (the review of a new trial names it), so no agent can ask for it and there is no agent
        // consent text for it, which AgentMcpText refuses as it does for any operation it has no wording for.
        foreach (var operation in Enum.GetValues<SandboxOperation>().Where(operation => operation != SandboxOperation.Release))
            Assert.EndsWith(capability, AgentMcpText.Operation(
                English, operation, config, id, "c1", consentArgv, RuntimeChannel.Direct).Explanation);
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentMcpText.Operation(
            English, SandboxOperation.Release, config, id, "c1", consentArgv, RuntimeChannel.Direct));

        Assert.Equal(
            ["Listener serving for this launch.", "Listener disabled for this launch.", "PipeAccessDenied"],
            [
                AgentMcpText.ListenerStatus(English, true, null), AgentMcpText.ListenerStatus(English, false, null),
                AgentMcpText.ListenerStatus(English, false, "PipeAccessDenied")
            ]);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void DestroyConsentNamesTheRetainedChannelStoragePath(RuntimeChannel channel)
    {
        const string directNote =
            @"Destroy deletes the exact owned container; it is not the Kill Switch action. Its VHDX disk and ownership record are kept at %LOCALAPPDATA%\PodWin.Sandboxes.Direct\<id>, where <id> is the 32-character sandbox ID shown above without hyphens. Destroy never deletes that retained storage. After the sandbox stops, you can remove it with Remove retained data on the Agent Sandboxes page, which asks you to confirm; agents can't request it. {0}";
        const string storeNote =
            @"Destroy deletes the exact owned container; it is not the Kill Switch action. Its VHDX disk and ownership record are kept at %USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<id>, where <id> is the 32-character sandbox ID shown above without hyphens. Destroy never deletes that retained storage. After the sandbox stops, you can remove it with Remove retained data on the Agent Sandboxes page, which asks you to confirm; agents can't request it. {0}";
        var expectedNote = channel == RuntimeChannel.Direct ? directNote : storeNote;
        var expectedPath = channel == RuntimeChannel.Direct
            ? @"%LOCALAPPDATA%\PodWin.Sandboxes.Direct\<id>"
            : @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<id>";
        var otherPath = channel == RuntimeChannel.Direct
            ? @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<id>"
            : @"%LOCALAPPDATA%\PodWin.Sandboxes.Direct\<id>";
        var key = channel == RuntimeChannel.Direct
            ? "AgentSandboxAuthorizeDestroyNote"
            : "AgentSandboxAuthorizeDestroyNoteStore";
        var config = new SandboxConfig(
            "alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        var content = AgentMcpText.Operation(
            English, SandboxOperation.Destroy, config, id, "c1", [], channel);

        Assert.Equal(expectedNote, English.GetString(key));
        Assert.Equal(
            ttlAndBudgetNotice +
            string.Format(
                CultureInfo.CurrentCulture,
                expectedNote,
                English.GetString("AgentSandboxesCapability")),
            content.Explanation);
        Assert.Contains(expectedPath, content.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(otherPath, content.Explanation, StringComparison.Ordinal);
        Assert.Contains("32-character sandbox ID shown above without hyphens", content.Explanation);
        Assert.Contains("Destroy never deletes that retained storage", content.Explanation);
        Assert.Contains("Remove retained data on the Agent Sandboxes page", content.Explanation);
        Assert.Contains("agents can't request it", content.Explanation, StringComparison.OrdinalIgnoreCase);

        var owner = SourceTree.Read(@"src\PodWin.App\AgentSandboxes\SdkSandboxOwner.cs");
        Assert.Contains(
            "Path.Combine(sandboxDirectory, sandboxId.ToString(\"N\"))",
            owner,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AgentMcpTextComesFromLocalizedResources()
    {
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        var strings = new ResourceStrings(key => pseudo[key]);
        string P(string key, params object?[] values) => string.Format(CultureInfo.CurrentCulture, pseudo[key], values);
        var capability = pseudo["AgentSandboxesCapability"];
        var cancel = pseudo["AgentSandboxConsentCancel"];
        Assert.Equal(new ConsentContent(pseudo["AgentSandboxesEnableDialogTitle"],
            [new ConsentField(pseudo["AgentSandboxFieldScope"], pseudo["AgentSandboxValueThisLaunch"])],
            P("AgentSandboxesEnableDialogContent", capability), pseudo["AgentSandboxesEnableDialogPrimary"], cancel),
            AgentMcpText.Enable(strings));

        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);
        var requester = new ConsentField(pseudo["AgentSandboxFieldRequester"], pseudo["AgentSandboxValueRequester"]);
        var limitFields = new[]
        {
            new ConsentField(pseudo["AgentSandboxFieldImage"], "alpine:3.20", true),
            new ConsentField(
                pseudo["AgentSandboxFieldResources"],
                P(
                    "AgentSandboxValueResources",
                    "1",
                    pseudo["ConsentFieldCpus"],
                    P("ConsentValueMemory", 512))),
            new ConsentField(
                pseudo["AgentSandboxFieldAllowedHosts"],
                P("AgentSandboxValueNoAllowedHosts")),
            new ConsentField(
                pseudo["AgentSandboxFieldTimeouts"],
                P(
                    "AgentSandboxValueTimeouts",
                    P("ConsentValueSeconds", 300),
                    P("ConsentValueSeconds", 30))),
            new ConsentField(
                pseudo["AgentSandboxFieldOutput"],
                P(
                    "AgentSandboxValueOutput",
                    P("AgentSandboxValueBytes", 65536),
                    BinarySizeFormatter.Format(
                        SandboxLimits.DefaultCumulativeOutputBudgetBytes, CultureInfo.CurrentCulture))),
            new ConsentField(pseudo["AgentSandboxFieldTokenBudget"], pseudo["AgentSandboxTokenBudgetDisabled"]),
        };
        var idField = new ConsentField(pseudo["AgentSandboxFieldId"], id.ToString("D"), true);

        ImmutableArray<string> argv = ["echo", "hi"];
        Assert.Equal(new ConsentContent(pseudo["AgentSandboxAuthorizeExecuteTitle"],
            [
                requester, idField, new ConsentField(pseudo["AgentSandboxFieldContainer"], "c1", true), .. limitFields,
                new ConsentField(pseudo["AgentSandboxFieldCommand"], JsonSerializer.Serialize(argv), true),
            ],
            P("AgentSandboxAuthorizeExplanation", capability), pseudo["AgentSandboxAuthorizeExecutePrimary"], cancel),
            AgentMcpText.Operation(
                strings, SandboxOperation.Execute, config, id, "c1", argv, RuntimeChannel.Store));

        Assert.Equal(new ConsentContent(pseudo["AgentSandboxAuthorizeCreateTitle"],
            [
                requester, idField, new ConsentField(pseudo["AgentSandboxFieldContainer"], pseudo["AgentSandboxContainerNotCreated"]),
                .. limitFields[..2],
                new ConsentField(pseudo["SandboxFieldPrivileges"], pseudo["SandboxValuePrivilegesUnknown"]),
                .. limitFields[2..],
            ],
            P("AgentSandboxAuthorizeExplanation", P("AgentSandboxAuthorizeCreateNote", capability)),
            pseudo["AgentSandboxAuthorizeCreatePrimary"], cancel),
            AgentMcpText.Operation(
                strings, SandboxOperation.Create, config, id, null, [], RuntimeChannel.Store));

        foreach (var operation in new[] { SandboxOperation.Kill, SandboxOperation.Reclaim, SandboxOperation.Destroy })
        {
            var content = AgentMcpText.Operation(
                strings, operation, config, id, "c1", [], RuntimeChannel.Store);
            var key = operation.ToString();
            Assert.Equal(pseudo[$"AgentSandboxAuthorize{key}Title"], content.Title);
            Assert.Equal(pseudo[$"AgentSandboxAuthorize{key}Primary"], content.PrimaryButton);
        }

        var destroy = AgentMcpText.Operation(
            strings, SandboxOperation.Destroy, config, id, "c1", [], RuntimeChannel.Store);
        Assert.Equal(
            P("AgentSandboxAuthorizeExplanation",
                P("AgentSandboxAuthorizeDestroyNoteStore", capability)),
            destroy.Explanation);

        Assert.Contains(pseudo["AgentSandboxTokenBudgetDisabled"],
            AgentMcpText.Operation(
                strings, SandboxOperation.Execute, config, id, "c1", ["echo", "hi"], RuntimeChannel.Store)
                .Fields.Select(field => field.Value));
        Assert.Equal([pseudo["AgentSandboxesListenerServing"], pseudo["AgentSandboxesListenerDisabled"]],
            [AgentMcpText.ListenerStatus(strings, true, null), AgentMcpText.ListenerStatus(strings, false, null)]);
    }

    private static string ExecuteCommandField(ImmutableArray<string> argv)
    {
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);
        var content = AgentMcpText.Operation(
            English, SandboxOperation.Execute, config, Guid.Empty, "c1", argv, RuntimeChannel.Direct);
        return content.Fields.Single(field => field.Label == English.GetString("AgentSandboxFieldCommand")).Value;
    }

    private static void AssertRoundTripsWithoutRawControls(string command, string[] expected)
    {
        Assert.Equal(expected, JsonSerializer.Deserialize<string[]>(command));
        using var document = JsonDocument.Parse(command);
        foreach (var element in document.RootElement.EnumerateArray())
        {
            Assert.DoesNotMatch(@"[\p{Cc}\p{Cf}]", element.GetRawText());
        }
    }

    [Fact]
    public void ExecuteCommandShowsOrdinaryTextAndAmpersandsVerbatim()
    {
        var command = ExecuteCommandField(["print-label", "caf\u00E9 && \u6771\u4EAC"]);
        Assert.Contains("caf\u00E9 && \u6771\u4EAC", command, StringComparison.Ordinal);
    }

    [Fact]
    public void ExecuteCommandEscapesQuotesAsNormalJson()
    {
        var command = ExecuteCommandField(["print-label", "say \"hello\""]);
        Assert.Contains("say \\\"hello\\\"", command, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u0022", command, StringComparison.Ordinal);
    }

    [Fact]
    public void ExecuteCommandRoundTripsEveryArgvBoundaryExactly()
    {
        string[] argv =
        [
            "print-label", "", "word with spaces", "say \"hello\"", "caf\u00E9 && \u6771\u4EAC",
            "C:\\Samples\\notes",
        ];
        AssertRoundTripsWithoutRawControls(ExecuteCommandField(argv.ToImmutableArray()), argv);
    }

    [Fact]
    public void ExecuteCommandKeepsRealAndLiteralControlsDistinct()
    {
        string[] argv = ["printf", "line\nnext\tend", "line\\nnext\\tend", "line\\u000Anext"];
        AssertRoundTripsWithoutRawControls(ExecuteCommandField(argv.ToImmutableArray()), argv);
    }

    [Fact]
    public void ExecuteCommandEscapesFormatCharactersInsteadOfShowingThemRaw()
    {
        int[] codePoints = [0x200B, 0x200C, 0x200D, 0x200E, 0x200F, 0x202E, 0x2066, 0x2069];
        string[] argv = codePoints
            .SelectMany(codePoint => new[] { $"L{(char)codePoint}R", $"L\\u{codePoint:X4}R" })
            .ToArray();
        AssertRoundTripsWithoutRawControls(ExecuteCommandField(argv.ToImmutableArray()), argv);
    }

    [Fact]
    public void DiscoveryNoticeTextComesFromLocalizedResources()
    {
        var pseudo = resources.ToDictionary(pair => pair.Key, pair => PseudoLocalize(pair.Value));
        var strings = new ResourceStrings(key => pseudo[key]);
        string P(string key, params object?[] values) => string.Format(CultureInfo.CurrentCulture, pseudo[key], values);
        DiscoveryNotice N(string stem, bool isError, bool retry) => new(pseudo[$"DiscoveryNotice{stem}Title"],
            pseudo[$"DiscoveryNotice{stem}Message"], isError, pseudo[retry ? "DiscoveryNoticeRetry" : "DiscoveryNoticeDiscover"]);

        Assert.Equal(N("Initial", false, false), DiscoveryNotice.Initial(strings));
        Assert.Equal(N("Checking", false, false), DiscoveryNotice.Checking(strings));
        Assert.Equal(N("Canceled", false, true), DiscoveryNotice.Canceled(strings));
        Assert.Equal(N("Unreviewed", false, true), DiscoveryNotice.FromEnvironment(strings, new("3.0.2", "3.0.2", [])));
        Assert.Equal(N("NoSessions", false, true), DiscoveryNotice.FromEnvironment(strings, new("3.0.4", "3.0.4", [])));
        Assert.Equal(N("ChooseSession", false, true),
            DiscoveryNotice.FromEnvironment(strings, new("3.0.4", "3.0.4", [new(1, "existing")])));
        foreach (var (error, stem) in new (Exception, string)[]
        {
            (new FileNotFoundException(), "NotFound"), (new UnauthorizedAccessException(), "AccessDenied"),
            (new TimeoutException(), "Timeout"), (new JsonException(), "Unreadable"),
            (new WslcCommandException(1, "x"), "RuntimeFailed"), (new IOException(), "Unknown")
        })
            Assert.Equal(N(stem, true, true), DiscoveryNotice.FromFailure(strings, error));
        Assert.Equal(
            new DiscoveryNotice(pseudo["DiscoveryNoticeContainersBlockedTitle"], pseudo["WslcFailureContainersBlocked"],
                true, pseudo["DiscoveryNoticeRetry"]) { ContainersRefused = true },
            DiscoveryNotice.FromFailure(strings,
                new WslcCommandException(1, "Error code: WSLC_E_CONTAINER_DISABLED")));

        var helpLabels = pseudo.Where(pair => pair.Key.StartsWith("DiscoveryHelp", StringComparison.Ordinal))
            .Select(pair => pair.Value).ToArray();
        foreach (var failure in Enum.GetValues<PrerequisiteFailure>())
        {
            var notice = DiscoveryNotice.FromPrerequisites(strings, new([new(failure)]));
            Assert.Equal(pseudo[failure == PrerequisiteFailure.UnsupportedArchitecture
                ? "DiscoveryRuntimeUnavailableTitle"
                : "DiscoveryPrerequisiteChecklistTitle"], notice.Title);
            Assert.Equal(pseudo[failure == PrerequisiteFailure.UnsupportedArchitecture
                ? "DiscoveryRuntimeUnavailableSummary"
                : "DiscoveryPrerequisiteChecklistSummaryOne"], notice.Message);
            var item = Assert.Single(notice.Checklist);
            Assert.Equal(pseudo[$"DiscoveryPrerequisite{failure}Title"], item.Title);
            Assert.Equal(pseudo[$"DiscoveryPrerequisite{failure}Message"], item.Detail);
            if (failure == PrerequisiteFailure.UnsupportedArchitecture)
            {
                Assert.Equal(pseudo["DiscoveryNoticeDiscover"], notice.ActionLabel);
                Assert.False(notice.CanRetryPrerequisites);
                Assert.False(notice.HasHelpLink);
                Assert.False(item.HasHelpLink);
                Assert.Equal(pseudo["PrerequisiteStatusUnavailable"], item.Status);
                Assert.False(notice.IsError);
            }
            else
            {
                Assert.Equal(pseudo["DiscoveryNoticeRetry"], notice.ActionLabel);
                Assert.True(notice.CanRetryPrerequisites);
                Assert.Contains(notice.HelpLabel, helpLabels);
            }
        }

        var composed = DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.WslcMissing, HResult: 5), new(PrerequisiteFailure.Configuration, "detail")]));
        Assert.Equal(P("DiscoveryPrerequisiteChecklistSummaryMany", 2), composed.Message);
        Assert.Equal(2, composed.Checklist.Count);
        Assert.Equal(P("DiscoveryNoticeWithHResult", pseudo["DiscoveryPrerequisiteWslcMissingMessage"], 5),
            composed.Checklist[0].Detail);
        Assert.Equal(P("DiscoveryNoticeConfigurationDetail", "detail"), composed.Checklist[1].Detail);
    }

    [Fact]
    public void SettingsPageTextComesFromResourcesWithItsEnglishWording()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml"));
        var storeUpdates = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\StoreUpdates\StoreUpdatesCard.xaml"));
        foreach (var source in new[] { page, storeUpdates })
        {
            Assert.Empty(ContractErrors(source, resources));
            Assert.Empty(LiteralResourceErrors(source, resources));
            foreach (var uid in source.Descendants().Attributes(xaml + "Uid").Select(a => a.Value))
                Assert.True(resources.Keys.Any(key => key.StartsWith(uid + ".", StringComparison.Ordinal)), uid);
        }
        Assert.DoesNotContain("SettingsStoreUpdatesManaged", resources.Keys);
        foreach (var (key, english) in new (string, string)[]
        {
            ("SettingsDistributionTitle.Text", "Distribution"),
            ("StoreUpdatesHeader.Text", "Microsoft Store updates"),
            ("StoreUpdatesDescription.Text", "Microsoft Store manages updates for this channel. PodWin does not check for, download, or install updates itself."),
            ("SettingsPrivacyTitle.Text", "Privacy and environment"),
            ("SettingsDiagnosticsNote.Text", "The logs hold WSLc's error messages with real folder paths, IDs and names, but without passwords, environment values, Run arguments or your Windows user name. Files are kept for up to 14 days; nothing is uploaded."),
            ("SettingsPrivacyNote.Text", "PodWin does not send telemetry or retain container logs. Container output may contain secrets; review it before sharing."),
        })
            Assert.Equal(english, resources[key]);
        Assert.DoesNotContain("SettingsActivationNote", resources.Keys);
        Assert.DoesNotContain("SettingsCompatibilityNote", resources.Keys);
    }

    // The expected English values are the removed UpdatesSection.xaml literals, copied verbatim.
    [Fact]
    public void DirectUpdatesSectionTextComesFromResourcesWithItsEnglishWording()
    {
        var section = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\DirectUpdates\UpdatesSection.xaml"));
        Assert.DoesNotContain(section.Descendants().Attributes(), a => (a.Name.LocalName is "Text" or "Content" or "Header"
            or "AutomationProperties.Name" or "ToolTipService.ToolTip" or "AccessKey") && !a.Value.StartsWith('{'));
        Assert.Empty(LiteralResourceErrors(section, resources));
        var expected = new (string Key, string English)[]
        {
            ("UpdatesTitle.Text", "Direct channel updates"),
            ("UpdatesDescription.Text", "Checks optional unsigned Direct release assets on GitHub Releases; Microsoft Store is the only supported distribution channel. A Velopack installation is required, and unpackaged development builds cannot update."),
            ("UpdatesCheck.Content", "Check for updates"),
            ("UpdatesCheck.AutomationProperties.Name", "Check for updates on GitHub Releases"),
            ("UpdatesCheck.AccessKey", "U"),
            ("UpdatesDownload.Content", "Download update"),
            ("UpdatesDownload.AutomationProperties.Name", "Download update after confirmation"),
            ("UpdatesDownloadProgress.AutomationProperties.Name", "Update download percent"),
            ("UpdatesApply.Content", "Restart and apply update"),
            ("UpdatesApply.AutomationProperties.Name", "Restart and apply update after confirmation"),
            ("UpdatesCancelCheck.Content", "Cancel check"),
            ("UpdatesCancelCheck.AutomationProperties.Name", "Cancel check for updates"),
            ("UpdatesCancelDownload.Content", "Cancel download"),
            ("UpdatesCancelDownload.AutomationProperties.Name", "Cancel download of the update"),
        };
        var uids = section.Descendants().Attributes(xaml + "Uid").Select(a => a.Value).ToArray();
        Assert.Equal(expected.Select(e => e.Key).Order(StringComparer.Ordinal),
            resources.Keys.Where(key => uids.Any(uid => key.StartsWith(uid + ".", StringComparison.Ordinal))).Order(StringComparer.Ordinal));
        foreach (var (key, english) in expected)
            Assert.Equal(english, resources[key]);

        var ids = section.Descendants().Attributes("AutomationProperties.AutomationId").Select(a => a.Value);
        Assert.Equal(["CheckUpdates", "DownloadUpdate", "UpdatesCancelCheck", "ApplyUpdate", "UpdatesCancelDownload", "UpdatesStatus"], ids);
        var status = section.Descendants().Single(e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "UpdatesStatus");
        Assert.Equal("{x:Bind ViewModel.Status, Mode=OneWay}", (string?)status.Attribute("Text"));
        Assert.Equal("Polite", LiveRegionSource.Announces(status));

        var shell = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml"));
        string[] settingsPageKeys = ["SettingsAppearancePicker.AccessKey", "SettingsOpenLogsFolder.AccessKey",
            "AboutLicenseAccessKey", "AboutNoticeAccessKey", "AboutThirdPartyNoticesAccessKey",
            "DirectStartupToggleAccessKey"];
        var otherKeys = shell.Descendants().Attributes("AccessKey").Select(a => a.Value).Append("S")
            .Concat(settingsPageKeys.Select(key => resources[key]));
        Assert.DoesNotContain(resources["UpdatesCheck.AccessKey"], otherKeys, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnglishTextUsesSentenceCaseInsteadOfAllCapitals()
    {
        string[] acronyms = ["HTTP", "HTTPS", "JSON", "VHDX", "LOCALAPPDATA", "USERPROFILE", "CNCF", "AMQP", "OIDC", "UNIX"];
        var shouted = resources
            .SelectMany(pair => Regex.Matches(pair.Value, @"\b\p{Lu}{4,}\b")
                .Where(match => !acronyms.Contains(match.Value))
                .Select(match => $"{pair.Key}: {match.Value}"))
            .ToArray();
        Assert.Empty(shouted);
    }

    // The expected English values are the removed MainWindow.xaml literals, copied verbatim.
    [Fact]
    public void ShellTextComesFromResourcesWithItsEnglishWording()
    {
        var shell = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml"));
        // The Window Title and the TitleBar Title keep the literal product name "PodWin"
        // (Window does not support x:Uid), so exactly those two are the only literal errors.
        var literalErrors = LiteralResourceErrors(shell, resources);
        Assert.Equal(2, literalErrors.Count);
        Assert.Contains("Window: missing resource for Title", literalErrors);
        Assert.Contains("ShellTitleBar: missing resource for Title", literalErrors);

        var expected = new (string Key, string English)[]
        {
            ("ShellTitleBar.Subtitle", "WSLc container manager"),
            ("ShellCommandPaletteButton.AutomationProperties.Name", "Search or jump to"),
            ("ShellCommandPaletteButton.AutomationProperties.AcceleratorKey", "Control+K"),
            ("ShellCommandPaletteButton.ToolTipService.ToolTip", "Search or jump to (Ctrl+K)"),
            ("ShellCommandPaletteButton.AccessKey", "O"),
            ("ShellCommandPaletteButtonLabel.Text", "Search or jump to…"),
            ("ShellCommandPaletteButtonShortcut.Text", "Ctrl+K"),
            ("ShellNavContainers.Content", "Containers"),
            ("ShellNavContainers.AutomationProperties.Name", "Containers"),
            ("ShellNavContainers.AutomationProperties.HelpText", "Ctrl+1"),
            ("ShellNavImages.Content", "Images"),
            ("ShellNavImages.AutomationProperties.Name", "Images"),
            ("ShellNavImages.AutomationProperties.HelpText", "Ctrl+2"),
            ("ShellNavVolumes.Content", "Volumes"),
            ("ShellNavVolumes.AutomationProperties.Name", "Volumes"),
            ("ShellNavVolumes.AutomationProperties.HelpText", "Ctrl+3"),
            ("ShellNavNetworks.Content", "Networks"),
            ("ShellNavNetworks.AutomationProperties.Name", "Networks"),
            ("ShellNavNetworks.AutomationProperties.HelpText", "Ctrl+4"),
            ("ShellNavCompose.Content", "Compose"),
            ("ShellNavCompose.AutomationProperties.Name", "Compose"),
            ("ShellNavCompose.AutomationProperties.HelpText", "Not available in this version of PodWin"),
            ("ShellNavEnvironment.Content", "Environment"),
            ("ShellNavEnvironment.AutomationProperties.Name", "Environment"),
            ("ShellNavEnvironment.AutomationProperties.HelpText", "Ctrl+5"),
            ("AgentSandboxesNavigation.AutomationProperties.HelpText", "Ctrl+6"),
            ("ShellPaneFooterFree.Text", "Microsoft Store"),
            ("ShellPageTitle.Text", "Containers"),
            ("ShellPageDescription.Text", "Your WSLc environment."),
            ("ShellSessionStatusButton.AutomationProperties.Name", "WSLc session status"),
            ("ShellSessionStatusButton.AccessKey", "Q"),
            ("ShellSessionFlyoutHeading.Text", "WSLc session"),
            ("SessionPickerHeaderText", "Existing WSLc session"),
            ("ShellDiscoverButton.AutomationProperties.HelpText", "Discover existing WSLc sessions without opening a session."),
            ("ShellConnectButton.Content", "Connect"),
            ("ShellConnectButton.AutomationProperties.Name", "Connect to selected session"),
            ("ShellDisconnectButton.Content", "Disconnect"),
            ("ShellDisconnectButton.AutomationProperties.Name", "Disconnect from the session"),
            ("ShellDisconnectButton.AutomationProperties.HelpText", "Clears PodWin's connection only. Nothing is read, stopped, or changed in the session."),
            ("ShellDisconnectButton.AccessKey", "Z"),
            ("ShellSettingsNotice.Title", "Settings"),
            ("ShellDiscoveryNotice.Title", "Discovery only"),
            ("ShellDiscoveryNotice.Message", "Discover checks WSLc without opening a session. No inventory has been read."),
            ("ShellBusyRing.AutomationProperties.Name", "WSLc operation in progress"),
        };
        foreach (var (key, english) in expected)
            Assert.Equal(english, resources[key]);

        var expectedKeySets = new (string Uid, string[] Keys)[]
        {
            ("ShellTitleBar", ["Subtitle"]),
            ("ShellCommandPaletteButton",
                ["AccessKey", "AutomationProperties.AcceleratorKey", "AutomationProperties.Name",
                    "ToolTipService.ToolTip"]),
            ("ShellCommandPaletteButtonLabel", ["Text"]),
            ("ShellCommandPaletteButtonShortcut", ["Text"]),
            ("ShellNavContainers", ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText"]),
            ("ShellNavImages", ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText"]),
            ("ShellNavVolumes", ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText"]),
            ("ShellNavNetworks", ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText"]),
            ("ShellNavCompose", ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText"]),
            ("ShellNavEnvironment", ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText"]),
            ("AgentSandboxesNavigation", ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText"]),
            ("ShellPaneFooterFree", ["Text"]),
            ("ShellPageTitle", ["Text"]),
            ("ShellPageDescription", ["Text"]),
            ("ShellSessionStatusButton", ["AccessKey", "AutomationProperties.Name"]),
            ("ShellSessionFlyoutHeading", ["Text"]),
            ("ShellDiscoverButton", ["AutomationProperties.HelpText"]),
            ("ShellConnectButton", ["Content", "AutomationProperties.Name"]),
            ("ShellSwitchSessionButton", ["Content", "AutomationProperties.Name", "AccessKey"]),
            ("SessionSwitchButton", ["Content", "AutomationProperties.Name"]),
            ("SessionSwitchConnectAction", ["Content", "AutomationProperties.Name"]),
            ("ShellDisconnectButton", ["Content", "AutomationProperties.Name", "AutomationProperties.HelpText", "AccessKey"]),
            ("ShellActionNotices", ["AutomationProperties.Name"]),
            ("ShellSettingsNotice", ["Title"]),
            ("RuntimeVersionNotice", ["Title"]),
            ("ShellDiscoveryNotice", ["Title", "Message"]),
            ("ShellBusyRing", ["AutomationProperties.Name"]),
            ("Arm64LearnAboutSupport", ["Content", "AutomationProperties.Name"]),
            ("Arm64SupportSettings", ["Content"]),
            ("Arm64SupportUserGuide", ["Content"]),
            ("RuntimeUnavailableActions", ["AutomationProperties.Name"]),
            ("FirstRunSetupCard", ["AutomationProperties.Name"]),
            ("FirstRunCopyPath", ["Content", "AutomationProperties.Name", "ToolTipService.ToolTip"]),
        };
        foreach (var (uid, keys) in expectedKeySets)
        {
            Assert.Single(shell.Descendants(), element => (string?)element.Attribute(xaml + "Uid") == uid);
            var actual = resources.Keys.Where(key => key.StartsWith(uid + ".", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).ToArray();
            var expectedKeys = keys.Select(suffix => uid + "." + suffix)
                .Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(expectedKeys, actual);
        }

        string[] literalValues = shell.Descendants().Attributes()
            .Where(a => a.Name.LocalName is "Text" or "Content" or "Header" or "Title" or "PlaceholderText"
                or "AutomationProperties.Name" or "AutomationProperties.HelpText" or "ToolTipService.ToolTip")
            .Where(a => !a.Value.StartsWith('{'))
            .Select(a => a.Value).ToArray();
        string[] expectedLiterals = ["PodWin", "PodWin"];
        Assert.Equal(expectedLiterals, literalValues);

        // "SessionFlyout" is set by the FlyoutPresenter style setter (not an attribute), and the footer StackPanel
        // has no UIA peer, so neither is asserted here.
        string[] expectedAutomationIds = ["CommandPaletteButton", "SessionStatusButton",
            "SessionFlyoutScroll", "SessionFlyoutHeading",
            "SessionFlyoutStatusBadge", "SessionCapabilityText", "SessionPickerHeader", "SessionPicker",
            "RuntimeText",
            "SessionFlyoutGuidance", "SwitchToPodWinSessionButton", "RetainedSessionStatusText",
            "OwnedSessionStatusText",
            "OwnedSessionRecoveryText", "ConnectButton", "SwitchSessionButton",
            "ObserveOwnedSessionButton", "DisconnectButton", "CreateOwnedSessionButton", "RemoveEmptySessionRoot",
            "ReconnectOwnedSessionButton", "CheckAgainButton",
            "DiscoverButton", "TerminateOwnedSessionButton", "WatchSessionEventsButton",
            "ShellNavigation", "NavigateContainers", "NavigateImages", "NavigateVolumes", "NavigateNetworks",
            "NavigateCompose", "NavigateEnvironment", "NavigateAgentSandboxes", "NavigateHelp",
            "PaneFooterContext", "PageTitle", "PageDescription", "ShellActionNotices", "SessionStorageRepairAction",
            "PrerequisiteChecklist", "{x:Bind HelpAutomationId}",
            "NoticeHelpLink", "SessionStorageUserGuideLink", "SessionSwitchConnectAction",
            "RuntimeUnavailableActions",
            "Arm64LearnAboutSupport", "RuntimeUnavailableSettingsLink",
            "RuntimeUnavailableUserGuideLink", "PrerequisiteCheckAgain",
            "RuntimeVersionNotice",
            "FirstRunSetupCard", "FirstRunSetupGuide", "FirstRunPrerequisiteStatus",
            "FirstRunCheckAgain", "FirstRunStorageStatus", "FirstRunStorageAction",
            "FirstRunSessionStatus", "FirstRunBlockingStoragePath", "FirstRunCopyPath",
            "FirstRunSessionAction", "FirstRunConnectedStatus",
            "PageContent", "LogsButton"];
        var automationIds = shell.Descendants().Attributes("AutomationProperties.AutomationId")
            .Select(a => a.Value).ToArray();
        Assert.Equal(expectedAutomationIds, automationIds);
    }

    [Fact]
    public void RuntimeVersionNoticeHasExactEnglishWording()
    {
        Assert.Equal("Newer than tested", resources["RuntimeVersionNotice.Title"]);
        Assert.Equal(
            "WSLc {0} is newer than 3.1.0, the latest version tested with PodWin. You can keep using PodWin. If something doesn't work as expected, check for a PodWin update.",
            resources["RuntimeVersionNewerThanTestedMessage"]);
        Assert.Equal(
            "PodWin has not been tested on Windows build {0}. You can keep using PodWin, but some features may behave differently. If something doesn't work as expected, check for a PodWin update.",
            resources["RuntimeWindowsBuildNewerThanTestedMessage"]);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void ClientVersionNoticeAndAboutAgreeOnLatestTestedClient(string locale)
    {
        var values = ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));
        var message = string.Format(CultureInfo.InvariantCulture,
            values["RuntimeVersionNewerThanTestedMessage"], "3.1.1");
        Assert.Contains("WSLc 3.1.1", message, StringComparison.Ordinal);
        Assert.Contains("3.1.0", message, StringComparison.Ordinal);
        Assert.DoesNotContain("3.0.5", message, StringComparison.Ordinal);
        Assert.Contains("3.1.0", values["AboutNotesSupportedBody.Text"], StringComparison.Ordinal);
        Assert.Contains("3.1.0", values["AboutNotesQualifiedBody.Text"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("de-DE", "nicht getestet")]
    [InlineData("es-ES", "no se ha probado")]
    [InlineData("fr-FR", "n'a pas été testé")]
    [InlineData("ja-JP", "テストされていません")]
    public void WindowsBuildNoticeIsLocalizedWithTheBuildPlaceholderAndTheNotTestedMeaning(
        string locale, string notTestedPhrase)
    {
        var values = ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));
        var message = values["RuntimeWindowsBuildNewerThanTestedMessage"];

        Assert.Equal(1, Regex.Count(message, Regex.Escape("{0}")));
        Assert.Contains(notTestedPhrase, message, StringComparison.Ordinal);
        Assert.Contains("PodWin", message, StringComparison.Ordinal);
        Assert.NotEqual(resources["RuntimeWindowsBuildNewerThanTestedMessage"], message);
    }

    [Fact]
    public void SessionCapabilityAndGuidanceUsePinnedEnglishResources()
    {
        Assert.Equal("External · Read-only", resources["SessionCapabilityExternal"]);
        Assert.Equal("PodWin-owned", resources["SessionCapabilityOwned"]);
        Assert.Equal("{0}. {1}", resources["SessionCapabilityBadgeName"]);
        Assert.Equal(
            "Pull, Load, Run, and Networks need the PodWin session. PodWin will create it when you switch.",
            resources["SessionFlyoutGuidanceExternalCreate"]);
        Assert.Equal(
            "Pull, Load, Run, and Networks need the PodWin session. PodWin will reopen it when you switch.",
            resources["SessionFlyoutGuidanceExternalReconnect"]);
        Assert.Equal(
            "Pull, Load, Run, and Networks need the PodWin session. PodWin can't reuse its retained session. Disconnect to see how to fix it.",
            resources["SessionFlyoutGuidanceExternalUnusable"]);
        Assert.Equal(
            "Pull, Load, Run, and Networks need the PodWin session. Switch to it. This connection keeps running.",
            resources["SessionFlyoutGuidanceOwned"]);
        Assert.Equal(
            "Pull, Load, Run, and Networks need the PodWin session. PodWin must check for it first. Disconnect, then choose Check again.",
            resources["SessionFlyoutGuidanceExternalCheck"]);
    }

    [Fact]
    public void ShellCodeTextComesFromResourcesWithItsEnglishWording()
    {
        var expected = new (string Key, string English)[]
        {
            ("ShellNavSettingsName", "Settings"),
            ("ShellNavSettingsHelpText", "Ctrl+,"),
            ("ShellNavigationPaneOpened", "Navigation pane opened"),
            ("ShellNavigationPaneClosed", "Navigation pane closed"),
            ("ShellRuntimeVersion", "WSLc {0}"),
            ("ShellDisconnectHelp", "Clears PodWin's connection only. Nothing is read, stopped, or changed in the session."),
            ("ShellDisconnectedMessage", "PodWin cleared its connection. Nothing was read, stopped, or changed in the session. Choose Connect to read a session again."),
            ("ShellSessionsChoose", "Choose a session"),
            ("ShellDialogCancel", "Cancel"),
            ("ShellUpdateBusyTitle", "Update in progress"),
            ("ShellUpdateBusyMessage", "Finish or cancel the update action before using WSLc."),
            ("ShellSnapshotStale", "Last known snapshot: {0:g}. The last refresh failed."),
            ("ShellSnapshotContainersOne", "1 container"),
            ("ShellSnapshotContainersMany", "{0:N0} containers"),
            ("ShellSnapshotImagesOne", "1 image"),
            ("ShellSnapshotImagesMany", "{0:N0} images"),
            ("ShellSnapshotRead", "Read {0:g}"),
            ("ShellStatusSeparator", " · "),
            ("ShellPaneFooterChannelDirect", "Direct"),
            ("ShellPaneFooterChannelStore", "Microsoft Store"),
            ("ShellSnapshotStaleAfterPull", "Last known snapshot: {0:g}. Refresh to include changes from the image pull."),
            ("ShellConnectedTitle", "Connected to {0}"),
            ("ShellConnectedEmpty", "The selected session contains no containers. This is a successful empty inventory, not an error."),
            ("ShellConnectedMessage", "Inventory is a point-in-time read. Select a container to view its logs."),
            ("ShellNotConnectedTitle", "Not connected"),
            ("ShellNotConnectedMessage", "Choose Connect to read the selected session. Connecting can activate its VM."),
            ("ShellUpdateDownloadTitle", "Download PodWin {0}?"),
            ("ShellUpdateDownloadMessage", "Download this stable release from GitHub Releases? GitHub receives the request and your network address. No account or token is sent. Downloading does not install or restart PodWin."),
            ("ShellUpdateDownloadConfirm", "Download"),
            ("ShellUpdateRestartNoOwned", "No PodWin session is held. External WSLc sessions will not be stopped."),
            ("ShellUpdateRestartOwned", "The PodWin session '{0}' (ID {1}) and its workloads will be terminated before exit. Disks are retained. External sessions will not be stopped."),
            ("ShellUpdateRestartTitle", "Restart and apply PodWin {0}?"),
            ("ShellUpdateRestartMessage", "PodWin will close, apply the downloaded update, and restart. This is not a container-by-container graceful shutdown."),
            ("ShellUpdateRestartConfirm", "Restart and apply"),
            ("ShellDescriptionContainers", "Inspect containers and logs."),
            ("ShellDescriptionImages", "Inspect images in the connected session."),
            ("ShellDescriptionVolumes", "Browse volumes, create new ones, and delete unused volumes."),
            ("ShellDescriptionNetworks", "Create networks and connect containers in the PodWin session."),
            ("ShellDescriptionCompose", "Review PodWin's Compose file support."),
            ("ShellDescriptionEnvironment", "Discovered runtime versions, sessions, and last-known inventory."),
            ("ShellDescriptionSettings", "Appearance, sandbox defaults, updates, and privacy."),
            ("ShellLogsFolderTitle", "Logs folder unavailable"),
            ("ShellLogsFolderMessage", "PodWin could not open its local logs folder. Check local storage permissions and File Explorer."),
        };
        foreach (var (key, english) in expected)
            Assert.Equal(english, resources[key]);

        var source =
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs") +
            SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs") +
            SourceTree.Read(@"src\PodWin.App\SessionLaunchFlowViewModel.cs") +
            SourceTree.Read(@"src\PodWin.Presentation\ShellFooterText.cs") +
            SourceTree.Read(@"src\PodWin.Presentation\CountText.cs") +
            SourceTree.Read(@"src\PodWin.Presentation\PaneFooterText.cs");
        var factorySource = SourceTree.Read(@"src\PodWin.Presentation\DistributionConsentText.cs");
        foreach (var (key, english) in expected)
        {
            var isDistributionKey = key.StartsWith("ShellUpdateDownload", StringComparison.Ordinal)
                || key.StartsWith("ShellUpdateRestart", StringComparison.Ordinal)
                || key == "ShellDialogCancel";
            Assert.Contains($"\"{key}\"", isDistributionKey ? factorySource : source);
            if (!english.Contains('{'))
                Assert.DoesNotContain($"\"{english}\"", source);
        }
        Assert.Contains("DistributionConsentText.DirectDownload(strings, version)", source);
        Assert.Contains("DistributionConsentText.DirectRestart(strings, version, target)", source);
        Assert.Contains("strings.GetString($\"CommandPalette{page}\")", source);
        string[] destinations = ["Containers", "Images", "Volumes", "Networks", "Compose", "Environment", "Settings", "AgentSandboxes"];
        foreach (var destination in destinations)
            Assert.True(resources.ContainsKey("CommandPalette" + destination));
    }

    [Fact]
    public void CommandPaletteActionTextComesFromLocalizedResources()
    {
        Assert.Equal("Actions", resources["CommandPaletteGroupActions"]);
        Assert.Equal(
            "Open session controls",
            resources["CommandPaletteActionOpenSessionControls"]);
        Assert.Equal(
            "Open user guide",
            resources["CommandPaletteActionOpenUserGuide"]);
        Assert.Equal(
            "Refresh inventory",
            resources["CommandPaletteActionRefreshInventory"]);
        var source = SourceTree.Read(@"src\PodWin.Presentation\CommandPaletteViewModel.cs");
        Assert.Contains("CommandPaletteGroupActions", source);
        Assert.Contains("CommandPaletteActionOpenSessionControls", source);
        Assert.Contains("CommandPaletteActionOpenUserGuide", source);
        Assert.Contains("CommandPaletteActionRefreshInventory", source);
        Assert.DoesNotContain("\"Open session controls\"", source);
        Assert.DoesNotContain("\"Open user guide\"", source);
        Assert.DoesNotContain("\"Refresh inventory\"", source);
    }

    [Fact]
    public void CommandPaletteKeyboardLegendStaysCompactAndFullyAccessibleInEveryLocale()
    {
        var strings = Path.Combine(RepositoryRoot(), "src", "PodWin.App", "Strings");
        var english = ReadResources(Path.Combine(strings, "en-US", "Resources.resw"));
        foreach (var locale in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var localized = ReadResources(Path.Combine(strings, locale, "Resources.resw"));
            var legend = localized["CommandPaletteKeyboardLegend.Text"];
            var help = localized["CommandPaletteSearch.AutomationProperties.HelpText"];
            var tooltip = localized["CommandPaletteKeyboardLegend.ToolTipService.ToolTip"];

            Assert.False(string.IsNullOrWhiteSpace(legend), locale);
            Assert.False(string.IsNullOrWhiteSpace(help), locale);
            Assert.False(string.IsNullOrWhiteSpace(tooltip), locale);
            Assert.Equal(help, tooltip);
            Assert.DoesNotContain(
                "CommandPaletteResults.AutomationProperties.HelpText", localized.Keys);
            Assert.Contains("↑↓", legend, StringComparison.Ordinal);
            Assert.Contains("·", legend, StringComparison.Ordinal);
            Assert.DoesNotContain("。", legend, StringComparison.Ordinal);
            Assert.DoesNotContain(".", legend, StringComparison.Ordinal);
            Assert.DoesNotContain("!", legend, StringComparison.Ordinal);
            Assert.DoesNotContain("?", legend, StringComparison.Ordinal);
            Assert.DoesNotContain("！", legend, StringComparison.Ordinal);
            Assert.DoesNotContain("？", legend, StringComparison.Ordinal);
            Assert.True(legend.Length < help.Length, $"{locale}: compact legend must be shorter than help.");
            if (locale != "en-US")
            {
                Assert.NotEqual(english["CommandPaletteKeyboardLegend.Text"], legend);
                Assert.NotEqual(
                    english["CommandPaletteSearch.AutomationProperties.HelpText"], help);
                Assert.NotEqual(
                    english["CommandPaletteKeyboardLegend.ToolTipService.ToolTip"], tooltip);
            }
        }
    }

    [Fact]
    public void CommandPaletteKeyboardHelpIsExposedExactlyOnceOnTheFocusedSearchBox()
    {
        var root = RepositoryRoot();
        var dialog = XDocument.Load(Path.Combine(
            root, "src", "PodWin.App", "CommandPaletteDialog.xaml"));
        var uids = dialog.Descendants()
            .Select(element => (string?)element.Attribute(XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml")))
            .Where(uid => uid is not null)
            .ToArray();
        var uiaProperties = new[]
        {
            "AutomationProperties.HelpText",
            "AutomationProperties.Name",
            "AutomationProperties.FullDescription",
        };

        foreach (var locale in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var localized = ReadResources(Path.Combine(
                root, "src", "PodWin.App", "Strings", locale, "Resources.resw"));
            var sentence = localized["CommandPaletteKeyboardLegend.ToolTipService.ToolTip"];
            var occurrences = uids
                .SelectMany(uid => uiaProperties.Select(property =>
                    (Uid: uid!, Property: property, Key: $"{uid}.{property}")))
                .Where(item => localized.TryGetValue(item.Key, out var value) && value == sentence)
                .ToArray();
            var literalOccurrences = dialog.Descendants()
                .SelectMany(element => uiaProperties
                    .Where(property => (string?)element.Attribute(property) == sentence)
                    .Select(property => (Uid: (string?)element.Attribute(XName.Get(
                        "Uid", "http://schemas.microsoft.com/winfx/2006/xaml")) ?? element.Name.LocalName,
                        Property: property)))
                .ToArray();

            Assert.True(occurrences.Length + literalOccurrences.Length == 1,
                $"{locale}: the keyboard sentence must have exactly one UIA exposure.");
            Assert.Empty(literalOccurrences);
            var occurrence = occurrences[0];
            Assert.Equal("CommandPaletteSearch", occurrence.Uid);
            Assert.Equal("AutomationProperties.HelpText", occurrence.Property);
        }
    }

    [Fact]
    public void ShellSessionStatusTextComesFromResourcesWithItsEnglishWording()
    {
        var expected = new (string Key, string English)[]
        {
            ("SessionStatusConnected", "Connected · {0}"),
            ("SessionStatusConnectedStale", "Connected · {0} (stale)"),
            ("ShellSessionStatusUnknown", "Session state unknown"),
            ("ShellSessionStatusAttention", "Session needs attention"),
            ("ShellSessionStatusName", "WSLc session details: {0}"),
            ("ShellSessionStatusOwnedAttention", "{0}. The PodWin session needs attention; see the session panel."),
        };
        foreach (var (key, english) in expected)
            Assert.Equal(english, resources[key]);

        foreach (var key in new[] { "SessionStatusConnected", "SessionStatusConnectedStale", "ShellSessionStatusName", "ShellSessionStatusOwnedAttention" })
            Assert.Contains("{0}", resources[key]);
        foreach (var key in new[] { "ShellSessionStatusUnknown", "ShellSessionStatusAttention" })
            Assert.DoesNotContain("{0}", resources[key]);
    }

    private static string[] WalkContainerRowText(IUiStrings strings)
    {
        var palette = new CommandPaletteViewModel(strings);
        palette.Search("c1", ContainerInventoryState.Ready, [new ContainerSummary("c1", "", " ", "", "Up", "")], null);
        var result = Assert.Single(palette.Results, item => item.Kind == CommandPaletteResultKind.Container);
        return
        [
            ContainersViewModel.Display("web", strings), ContainersViewModel.Display(null, strings),
            ContainersViewModel.Display(" ", strings),
            ContainersViewModel.RowActionName("web", "c1", strings), ContainersViewModel.RowActionName(null, " ", strings),
            result.Title, result.Detail,
            ContainersViewModel.RowDetailsName("web", "c1", strings), ContainersViewModel.RowDetailsName(null, " ", strings),
            ContainersViewModel.RowSummary("running", "Up", strings), ContainersViewModel.RowFacts("nginx", "", strings)
        ];
    }

    [Fact]
    public void LoaderFailsVisiblyInsteadOfReturningBlankOrMaskingErrors()
    {
        var missing = new ResourceStrings(_ => "");
        Assert.Contains("MissingKey", Assert.Throws<InvalidOperationException>(
            () => missing.GetString("MissingKey")).Message);
        var failure = new InvalidOperationException("Resource index unavailable");
        var broken = new ResourceStrings(_ => throw failure);
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => broken.GetString("Key")));
        Assert.Throws<InvalidOperationException>(() => new ComposeViewModel(missing));
    }

    [Fact]
    public void AboutTextUsesCompleteLocalizedResources()
    {
        var expectedKeys = new[]
        {
            "AboutAppName", "AboutVersionLine", "AboutVersionNotReported",
            "AboutLicenseName", "AboutPublisherAttribution.Text", "AboutLicenseAction", "AboutNoticeAction",
            "AboutThirdPartyNoticesAction", "AboutLicenseAccessKey", "AboutNoticeAccessKey",
            "AboutThirdPartyNoticesAccessKey", "AboutStatusTitle",
            "AboutDocumentMissing",
            "AboutDocumentLaunchFailed",
            "AboutCopyVersion.AutomationProperties.Name", "AboutCopyVersion.ToolTipService.ToolTip",
            "AboutVersionCopied", "AboutVersionCopyFailed",
            "AboutHelpGroup.Text", "AboutLegalGroup.Text", "AboutResourcesGroup.Text",
            "AboutStoreLink.Content", "AboutStoreLink.AutomationProperties.Name",
            "AboutStoreWebLink.Content", "AboutStoreWebLink.AutomationProperties.Name",
            "AboutWebsiteLink.Content", "AboutWebsiteLink.AutomationProperties.Name",
            "AboutSupportLink.Content", "AboutSupportLink.AutomationProperties.Name",
            "AboutUserGuideLabel.Text", "AboutUserGuideLink.AutomationProperties.Name",
            "AboutWslcSetupLink.Content", "AboutWslcSetupLink.AutomationProperties.Name",
            "AboutFeedbackLink.Content", "AboutFeedbackLink.AutomationProperties.Name",
            "AboutReleaseNotes.Header", "AboutReleaseNotes.AutomationProperties.Name",
            "AboutNotesSupportedHeader.Text", "AboutNotesSupportedBody.Text",
            "AboutNotesQualifiedHeader.Text", "AboutNotesQualifiedBody.Text",
            "AboutNotesUnsupportedHeader.Text", "AboutNotesUnsupportedBody.Text",
            "AboutNotesArchitectureHeader.Text", "AboutNotesArchitectureBody.Text",
            "AboutNotesActivationHeader.Text", "AboutNotesActivationBody.Text",
            "AboutNotesAgentHeader.Text", "AboutNotesAgentBody.Text", "AboutNotesAgentBodyDestinations.Text",
            "AboutNotesComposeHeader.Text", "AboutNotesComposeBody.Text",
            "AboutNotesPrivacyHeader.Text", "AboutNotesPrivacyBody.Text",
            "AboutNotesUpdatesHeader.Text", "AboutNotesUpdatesBody.Text"
        };
        Assert.Equal(expectedKeys.Order(), resources.Keys
            .Where(key => key.StartsWith("About", StringComparison.Ordinal)).Order());
        Assert.Equal("Direct", resources["PodWinChannelDirect"]);
        Assert.Equal("Microsoft Store", resources["PodWinChannelStore"]);
        var page = XDocument.Load(SourcePath("AboutSection.xaml"));
        Assert.Equal(presentation + "StackPanel", page.Root!.Elements().Single().Name);
        Assert.DoesNotContain(page.Root!.Descendants(), element =>
            (string?)element.Attribute("Style") == "{StaticResource PodWinCardStyle}");
        foreach (var button in page.Descendants(presentation + "HyperlinkButton")
            .Where(element => ((string?)element.Attribute("AutomationProperties.AutomationId"))?.StartsWith(
                "AboutLicenseButton", StringComparison.Ordinal) == true
                || (string?)element.Attribute("AutomationProperties.AutomationId") is
                    "AboutNoticeButton" or "AboutThirdPartyNoticesButton"))
        {
            Assert.StartsWith("{x:Bind ViewModel.", (string?)button.Attribute("Content"));
            Assert.StartsWith("{x:Bind ViewModel.", (string?)button.Attribute("AutomationProperties.Name"));
        }
        Assert.DoesNotContain(page.Descendants().Attributes(), attribute =>
            (attribute.Name.LocalName is "Text" or "Content" or "Title" or "Message")
            && !attribute.Value.StartsWith('{'));
        _ = new AboutViewModel(English, new NoOpLegalDocumentLauncher(),
            AboutVersionChannel.Direct, null, null);
    }

    [Fact]
    public void AboutPublisherAttributionMatchesReadmeAndIsAccessible()
    {
        const string sentence =
            "MightyB is the Microsoft Store publisher handle for Brian Swiger (mightybs.com).";
        var readmeLine = Assert.Single(
            File.ReadLines(Path.Combine(SourceTree.Root(), "README.rst")),
            line => line.Trim() == sentence);
        var sourceResources = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"));
        var attributionResource = sourceResources.Root!.Elements("data").Single(element =>
            (string?)element.Attribute("name") == "AboutPublisherAttribution.Text")
            .Element("value")!.Value;
        var page = XDocument.Load(SourcePath("AboutSection.xaml"));
        var attribution = page.Descendants(presentation + "TextBlock").Single(element =>
            (string?)element.Attribute(xaml + "Uid") == "AboutPublisherAttribution");

        Assert.Equal(sentence, readmeLine);
        Assert.Equal(readmeLine, attributionResource);
        Assert.Equal("AboutPublisherAttribution",
            (string?)attribution.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)attribution.Attribute("Style"));
        Assert.Equal("Wrap", (string?)attribution.Attribute("TextWrapping"));
    }

    [Fact]
    public void AboutLinksAndCollapsedReleaseNotesFollowTheP3Layout()
    {
        var page = XDocument.Load(SourcePath("AboutSection.xaml"));
        Assert.Equal(
            ["AboutHelpGroup", "AboutResourcesGroup", "AboutLegalGroup"],
            page.Descendants(presentation + "TextBlock")
                .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
                .Where(id => id is "AboutHelpGroup" or "AboutResourcesGroup" or "AboutLegalGroup"));
        var copy = page.Descendants(presentation + "Button").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AboutCopyVersion");
        Assert.Equal("AboutCopyVersion", (string?)copy.Attribute(xaml + "Uid"));
        Assert.Equal("{x:Bind ViewModel.CopyVersionCommand}", (string?)copy.Attribute("Command"));
        Assert.Equal("&#xE8C8;", copy.Descendants(presentation + "FontIcon").Single().Attribute("Glyph")?.Value
            .Replace("\uE8C8", "&#xE8C8;"));

        var userGuide = page.Descendants(presentation + "HyperlinkButton").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AboutUserGuideLink");
        Assert.Equal("UserGuide_Click", (string?)userGuide.Attribute("Click"));
        Assert.Null(userGuide.Attribute("NavigateUri"));
        Assert.Contains(resources["AboutUserGuideLabel.Text"],
            resources["AboutUserGuideLink.AutomationProperties.Name"], StringComparison.OrdinalIgnoreCase);
        Assert.Equal("&#xE82D;", userGuide.Descendants(presentation + "FontIcon").Single().Attribute("Glyph")?.Value
            .Replace("\uE82D", "&#xE82D;"));
        Assert.Equal("AboutUserGuideLabel",
            (string?)userGuide.Descendants(presentation + "TextBlock").Single().Attribute(xaml + "Uid"));

        var destinations = page.Descendants(presentation + "HyperlinkButton")
            .Where(link => (string?)link.Attribute(xaml + "Uid") is not null)
            .ToDictionary(
                link => (string)link.Attribute(xaml + "Uid")!,
                link => (string?)link.Attribute("NavigateUri"));
        Assert.Equal("ms-windows-store://pdp/?productid=9P48Q1CXZ8KH", destinations["AboutStoreLink"]);
        Assert.Equal("https://apps.microsoft.com/detail/9P48Q1CXZ8KH", destinations["AboutStoreWebLink"]);
        Assert.Equal("https://podwin.app", destinations["AboutWebsiteLink"]);
        Assert.Equal("https://podwin.app/privacy#support", destinations["AboutSupportLink"]);
        Assert.Equal(
            "https://github.com/swigerb/PodWin/issues/new/choose",
            destinations["AboutFeedbackLink"]);

        var wslcLink = page.Descendants(presentation + "HyperlinkButton").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AboutWslcSetupLink");
        Assert.Equal("{x:Bind presentation:DiscoveryNotice.SetupUri}", (string?)wslcLink.Attribute("NavigateUri"));
        Assert.Contains(resources["AboutWslcSetupLink.Content"],
            resources["AboutWslcSetupLink.AutomationProperties.Name"], StringComparison.Ordinal);
        Assert.Equal("https", DiscoveryNotice.SetupUri.Scheme);
        Assert.True(DiscoveryNotice.SetupUri.Host is "microsoft.com" || DiscoveryNotice.SetupUri.Host.EndsWith(".microsoft.com", StringComparison.Ordinal));

        var linkOrder = page.Descendants(presentation + "HyperlinkButton")
            .Select(link => (string?)link.Attribute("AutomationProperties.AutomationId"))
            .Where(id => id is not null)
            .ToArray();
        var userGuideIndex = Array.IndexOf(linkOrder, "AboutUserGuideLink");
        var setupIndex = Array.IndexOf(linkOrder, "AboutWslcSetupLink");
        var storeIndex = Array.IndexOf(linkOrder, "AboutStoreLink");
        Assert.True(userGuideIndex >= 0 && userGuideIndex < setupIndex && setupIndex < storeIndex);
        var store = page.Descendants(presentation + "HyperlinkButton").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AboutStoreLink");
        var storeWeb = page.Descendants(presentation + "HyperlinkButton").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AboutStoreWebLink");
        Assert.Equal("{x:Bind ViewModel.ShowsStoreInstallLink}", (string?)store.Attribute("Visibility"));
        Assert.Equal("{x:Bind ViewModel.ShowsStoreWebListingLink}", (string?)storeWeb.Attribute("Visibility"));

        var headings = page.Descendants(presentation + "TextBlock")
            .Where(element => (string?)element.Attribute("AutomationProperties.AutomationId") is
                "AboutHelpGroup" or "AboutResourcesGroup" or "AboutLegalGroup").ToArray();
        Assert.Equal(3, headings.Length);
        Assert.All(headings, heading => Assert.Equal("Level3",
            (string?)heading.Attribute("AutomationProperties.HeadingLevel")));

        var releaseNotes = page.Descendants(presentation + "Expander").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AboutReleaseNotes");
        Assert.Equal("False", (string?)releaseNotes.Attribute("IsExpanded"));
        var bodies = releaseNotes.Descendants().Select(element => (string?)element.Attribute(xaml + "Uid")).ToHashSet();
        foreach (var uid in new[] { "AboutNotesSupportedHeader", "AboutNotesActivationBody", "AboutNotesArchitectureBody", "AboutNotesComposeBody", "AboutNotesPrivacyBody", "AboutNotesUpdatesBody" })
            Assert.Contains(uid, bodies);
        var updates = releaseNotes.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AboutReleaseNotesUpdates");
        Assert.Equal("{x:Bind ViewModel.ShowsDirectUpdateNotes}", (string?)updates.Attribute("Visibility"));
        Assert.Contains("3.0.3", resources["AboutNotesSupportedHeader.Text"], StringComparison.Ordinal);
        Assert.Contains("or later", resources["AboutNotesSupportedHeader.Text"], StringComparison.Ordinal);
        Assert.Contains("x64", resources["AboutNotesArchitectureBody.Text"], StringComparison.Ordinal);
        Assert.Contains("ARM64", resources["AboutNotesArchitectureBody.Text"], StringComparison.Ordinal);
        Assert.Equal("Compose files", resources["AboutNotesComposeHeader.Text"]);
        Assert.Equal(
            "PodWin does not load or run Compose files. It is not a Docker Engine client.",
            resources["AboutNotesComposeBody.Text"]);
    }

    [Theory]
    [InlineData("en-US", "ordinary Run", "only supported distribution channel",
        "optional unsigned Direct", "unused volumes", "remove volumes")]
    [InlineData("de-DE", "reguläres Ausführen", "einzige unterstützte Vertriebskanal",
        "optionale unsignierte Direct", "nicht verwendete Volumes",
        "Volumes aus der verbundenen Sitzung entfernen")]
    [InlineData("es-ES", "ejecución normal", "único canal de distribución compatible",
        "archivos opcionales de versiones Direct sin firmar", "volúmenes sin usar",
        "quite volúmenes de la sesión conectada")]
    [InlineData("fr-FR", "exécution normale de conteneurs", "seul canal de distribution pris en charge",
        "ressources de versions Direct non signées et facultatives", "volumes inutilisés",
        "supprimez des volumes de la session connectée")]
    [InlineData("ja-JP", "通常のコンテナー実行", "唯一サポートされている配布チャネル",
        "オプションの未署名 Direct", "使用されていないボリューム",
        "確認し、ボリュームを削除します")]
    public void CurrentProductClaimsStayAccurateInEveryLocale(
        string locale, string runPhrase, string supportedChannelPhrase,
        string optionalDirectPhrase, string unusedVolumePhrase,
        string unqualifiedVolumePhrase)
    {
        var values = ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));

        Assert.Contains("ARM64", values["AboutNotesArchitectureBody.Text"],
            StringComparison.Ordinal);
        Assert.DoesNotContain(runPhrase, values["AboutNotesArchitectureBody.Text"],
            StringComparison.Ordinal);
        Assert.Contains(supportedChannelPhrase, values["AboutNotesUpdatesBody.Text"],
            StringComparison.Ordinal);
        Assert.Contains(optionalDirectPhrase, values["UpdatesDescription.Text"],
            StringComparison.Ordinal);
        Assert.Contains(unusedVolumePhrase, values["ShellDescriptionVolumes"],
            StringComparison.Ordinal);
        Assert.DoesNotContain(unqualifiedVolumePhrase, values["ShellDescriptionVolumes"],
            StringComparison.Ordinal);
    }

    // The page region of a destination (from the end of its description to the status row) has to stay above half of the
    // 900 x 640 window at 200% text in the pseudo-locale, and every line that the description wraps to takes 33 pixels of it.
    // The pseudo-locale is 40 percent longer, and its closing run of tildes can't break, so a description of 104 characters
    // took four lines and left the page exactly half (the hosted run of 5f62352f). A longer English description needs a
    // measurement of its lines in that run.
    [Fact]
    public void ShellDescriptionsAreShortEnoughToLeaveThePageMoreThanHalfOfTheSmallestWindow()
    {
        var english = ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"));

        var descriptions = english.Where(pair => pair.Key.StartsWith("ShellDescription", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(descriptions);
        foreach (var (key, value) in descriptions)
            Assert.True(value.Length <= 70, $"{key} has {value.Length} characters: {value}");
    }

    [Fact]
    public void FrenchDestinationAddExplanationKeepsOnlyYouMeaning()
    {
        var english = ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"));
        var french = ReadResources(Path.Combine(
            RepositoryRoot(), "src", "PodWin.App", "Strings", "fr-FR", "Resources.resw"));

        Assert.Contains("only you can", english["SandboxDestinationAddExplanation"],
            StringComparison.Ordinal);
        Assert.Contains("vous êtes la seule personne",
            french["SandboxDestinationAddExplanation"], StringComparison.Ordinal);
        Assert.DoesNotContain("depuis cette page",
            french["SandboxDestinationAddExplanation"], StringComparison.Ordinal);
    }

    [Fact]
    public void AboutUserGuideLinkOpensTheLocalDialogWithoutAnExternalLauncher()
    {
        var code = SourceTree.Read(@"src\PodWin.App\AboutSection.xaml.cs");
        var handler = Regex.Match(code, @"(?ms)^    private async void UserGuide_Click\(.*?^    \}").Value;
        Assert.Contains("new UserGuideDialog(", handler, StringComparison.Ordinal);
        Assert.DoesNotMatch("Launcher|Process|https?:", handler);
    }

    [Fact]
    public void SettingsPrivacySectionNoLongerHoldsRuntimeOrCompatibilityText()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml"));
        var privacy = page.Descendants(presentation + "Expander").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "SettingsPrivacyDetails");
        Assert.DoesNotContain(privacy.Descendants().Select(element => (string?)element.Attribute(xaml + "Uid")), uid =>
            uid is not null && (uid.StartsWith("SettingsActivation", StringComparison.Ordinal)
                || uid.StartsWith("SettingsCompatibility", StringComparison.Ordinal)));
    }

    [Fact]
    public void SettingsSectionTitlesAndSandboxDefaultNoteUseLocalizedTextBlocks()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml"));
        var expected = new[]
        {
            ("SettingsDistributionDetails", "SettingsDistributionDetailsTitle"),
            ("SettingsSandboxDetails", "SettingsSandboxDetailsTitle"),
            ("SettingsPrivacyDetails", "SettingsPrivacyDetailsTitle"),
            ("SettingsAboutDetails", "SettingsAboutDetailsTitle")
        };
        foreach (var (sectionId, titleId) in expected)
        {
            var section = page.Descendants(presentation + "Expander").Single(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == sectionId);
            Assert.False(resources.ContainsKey(sectionId + ".Header"));
            var title = section.Element(presentation + "Expander.Header")!
                .Descendants(presentation + "TextBlock").Single();
            Assert.Equal(titleId, (string?)title.Attribute(xaml + "Uid"));
            Assert.Equal(resources[$"{sectionId}.AutomationProperties.Name"], resources[$"{titleId}.Text"]);
        }
        Assert.Equal(
            "Defaults apply to new agent sandboxes only. Running sandboxes and the PodWin session aren't resized.",
            resources["AgentSandboxSettingsDefaultsNote.Text"]);
    }

    [Fact]
    public void SettingsDescriptionsAreAtMostTwoSentences()
    {
        string[] keys =
        {
            "UpdatesDescription.Text", "StoreUpdatesDescription.Text",
            "AgentSandboxSettingsCpuDescription.Text", "AgentSandboxSettingsMemoryDescription.Text",
            "AgentSandboxSettingsOutputBudgetDescription.Text",
            "AgentSandboxSettingsDisclosure.Text", "SettingsPrivacyNote.Text", "SettingsDiagnosticsNote.Text",
            "LaunchAtSignInDescription", "DirectStartupDescription"
        };
        foreach (var key in keys)
            Assert.True(SentenceCount(resources[key]) <= 2, key);
    }

    private static int SentenceCount(string text) => Regex.Count(text, @"[.!?](?=\s|$)");

    [Fact]
    public void AgentSandboxesPageNamesAreLocalized()
    {
        var page = XDocument.Load(SourcePath("AgentSandboxesPage.xaml"));
        Assert.DoesNotContain(page.Descendants().Attributes(), a =>
            a.Name.LocalName == "AutomationProperties.Name" && !a.Value.StartsWith('{'));
        Assert.DoesNotContain(page.Descendants().Where(e => e.Name.LocalName == "TextBlock"), e =>
            e.Attribute("Text") is { } text && !text.Value.StartsWith('{'));
        foreach (var uid in page.Descendants().Attributes(xaml + "Uid").Select(a => a.Value))
            Assert.True(resources.Keys.Any(key => key.StartsWith(uid + ".", StringComparison.Ordinal)), uid);
        foreach (var uid in new[]
        {
            "AgentSandboxesClientConfiguration", "AgentSandboxesList", "AgentSandboxesRetainedList"
        })
            Assert.False(string.IsNullOrWhiteSpace(resources[uid + ".AutomationProperties.Name"]), uid);
        foreach (var key in new[]
        {
            "AgentSandboxIdName", "AgentSandboxContainerIdName", "AgentSandboxStateName",
            "AgentSandboxCopyIdName", "AgentSandboxCopyContainerIdName", "AgentSandboxCaptionDeadline",
            "AgentSandboxesContainerIdCopied"
        })
            Assert.False(string.IsNullOrWhiteSpace(resources[key]), key);
        Assert.Equal("Kill Switch", resources["AgentSandboxKillLabel.Text"]);
        Assert.Equal("Sandbox", resources["AgentSandboxIdLabel.Text"]);
        Assert.Equal("Container", resources["AgentSandboxContainerIdLabel.Text"]);
        foreach (var key in new[]
        {
            "AgentSandboxKillHelp", "AgentSandboxKillRetryHelp", "AgentSandboxKillProgressName",
            "AgentSandboxCaptionAllowlist", "AgentSandboxCaptionAllowlistEmpty",
            "AgentSandboxCaptionAllowlistSeparator", "AgentSandboxCaptionAllowlistMore"
        })
            Assert.False(string.IsNullOrWhiteSpace(resources[key]), key);
        Assert.Equal("MCP setup guide", resources["AgentSandboxesMcpSetupGuideLink"]);
        Assert.Contains("connect a local MCP client",
            resources["AgentSandboxesEmptySubtitleDisabled"], StringComparison.Ordinal);
        Assert.Contains("Copy a configuration", resources["AgentSandboxesEmptySubtitleServing"],
            StringComparison.Ordinal);
    }
    [Fact]
    public void GetStringLiteralKeysAreResourceLoaderSafeAndExistInEnglishResources()
    {
        var root = RepositoryRoot();
        var usages = scannedProjects
            .SelectMany(project => new DirectoryInfo(Path.Combine(root, "src", project))
                .EnumerateFiles("*.cs", SearchOption.AllDirectories))
            .Where(file => !file.FullName.Split(Path.DirectorySeparatorChar).Any(s => s is "obj" or "bin"))
            .SelectMany(file =>
            {
                var source = File.ReadAllText(file.FullName);
                var relativePath = Path.GetRelativePath(root, file.FullName);
                return GetStringLiteralKeys(source)
                    .Select(literal => (
                        Location: $"{relativePath}:{source[..literal.Offset].Count(character => character == '\n') + 1}:{literal.Key}",
                        literal.Key));
            })
            .ToArray();

        var distinctKeys = usages.Select(usage => usage.Key).Distinct(StringComparer.Ordinal).ToArray();
        Assert.True(distinctKeys.Length > 50, $"Expected more than 50 GetString keys, found {distinctKeys.Length}.");

        var dottedOrSlashed = usages
            .Where(usage => usage.Key.Contains('.') || usage.Key.Contains('/'))
            .Select(usage => usage.Location).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(dottedOrSlashed.Length == 0,
            "ResourceLoader.GetString keys must not contain '.' or '/' (x:Uid property keys cannot be resolved). " +
            "Offenders: " + string.Join(", ", dottedOrSlashed));

        var resourceNames = XDocument.Load(Path.Combine(root, "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data").Select(element => (string)element.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
        var missing = usages
            .Where(usage => !resourceNames.Contains(usage.Key))
            .Select(usage => usage.Location).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(missing.Length == 0,
            "GetString keys missing from Strings\\en-US\\Resources.resw: " + string.Join(", ", missing));
    }

    [Fact]
    public void DetailsDialogsUseNeutralSharedSensitiveValueResources()
    {
        var root = RepositoryRoot();
        var image = File.ReadAllText(Path.Combine(root, "src", "PodWin.Presentation", "ImageDetailsViewModel.cs"));
        var volume = File.ReadAllText(Path.Combine(root, "src", "PodWin.Presentation", "VolumeDetailsViewModel.cs"));
        var container = File.ReadAllText(Path.Combine(
            root, "src", "PodWin.Presentation", "ContainerDetailsViewModel.cs"));
        string[] sources = [image, volume, container];
        string[] dialogs =
        [
            File.ReadAllText(Path.Combine(root, "src", "PodWin.App", "ImageDetailsDialog.xaml")),
            File.ReadAllText(Path.Combine(root, "src", "PodWin.App", "VolumeDetailsDialog.xaml")),
            File.ReadAllText(Path.Combine(root, "src", "PodWin.App", "ContainerDetailsDialog.xaml"))
        ];

        Assert.All(sources, source =>
            Assert.Contains("\"SensitiveValuesRevealedLabel\"", source, StringComparison.Ordinal));
        Assert.Contains("\"SensitiveValueRedacted\"", image, StringComparison.Ordinal);
        Assert.Contains("\"SensitiveValueRedacted\"", volume, StringComparison.Ordinal);
        Assert.All(sources, source =>
        {
            Assert.DoesNotContain("\"VolumeDetailsValuesRevealedLabel\"", source, StringComparison.Ordinal);
            Assert.DoesNotContain("\"ContainerDetailsValuesRevealedLabel\"", source, StringComparison.Ordinal);
            Assert.DoesNotContain("\"VolumeDetailsRedactedValue\"", source, StringComparison.Ordinal);
            Assert.DoesNotContain("\"<redacted>\"", source, StringComparison.Ordinal);
        });
        Assert.All(dialogs, source =>
        {
            Assert.DoesNotContain("VolumeDetailsValuesRevealedLabel", source, StringComparison.Ordinal);
            Assert.DoesNotContain("ContainerDetailsValuesRevealedLabel", source, StringComparison.Ordinal);
            Assert.DoesNotContain("VolumeDetailsRedactedValue", source, StringComparison.Ordinal);
            Assert.DoesNotContain("<redacted>", source, StringComparison.Ordinal);
        });

        var resourceFile = XDocument.Load(Path.Combine(
            root, "src", "PodWin.App", "Strings", "en-US", "Resources.resw"));
        var resources = resourceFile.Root!.Elements("data").ToDictionary(
            element => (string)element.Attribute("name")!, element => (string?)element.Element("value"));
        Assert.Equal("<redacted>", resources["SensitiveValueRedacted"]);
        Assert.Equal("Values revealed", resources["SensitiveValuesRevealedLabel"]);
        Assert.DoesNotContain("VolumeDetailsRedactedValue", resources.Keys);
        Assert.DoesNotContain("VolumeDetailsValuesRevealedLabel", resources.Keys);
        Assert.DoesNotContain("ContainerDetailsValuesRevealedLabel", resources.Keys);
    }

    [Fact]
    public void GetStringLiteralKeysDetectConditionalBranches()
    {
        var literals = GetStringLiteralKeys("""strings.GetString(x ? "Ok" : "Foo.Text")""");

        Assert.Equal(["Ok", "Foo.Text"], literals.Select(literal => literal.Key));
    }

    [Fact]
    public void GetStringLiteralKeysDetectThrowLine()
    {
        var literals = GetStringLiteralKeys("""throw new IOException(strings.GetString("Foo.Text"));""");

        Assert.Equal(["Foo.Text"], literals.Select(literal => literal.Key));
    }

    [Fact]
    public void GetStringLiteralKeysDetectNestedSwitchAndMethodConditionArms()
    {
        var literals = GetStringLiteralKeys(
            """strings.GetString(state switch { Ready => "ReadyKey.Text", _ => (x.Equals(true) ? "Nested.Text" : "Other") })""");

        Assert.Equal(["ReadyKey.Text", "Nested.Text", "Other"], literals.Select(literal => literal.Key));
    }

    [Fact]
    public void GetStringLiteralKeysSkipSwitchPatternLiterals()
    {
        var literals = GetStringLiteralKeys(
            """strings.GetString(row.Key switch { "Id" => "CopiedId", "Image" => "CopiedImage", _ => "CopiedValue" })""");

        Assert.Equal(["CopiedId", "CopiedImage", "CopiedValue"], literals.Select(literal => literal.Key));
    }

    private static List<(int Offset, string Key)> GetStringLiteralKeys(string source)
    {
        var literals = new List<(int Offset, string Key)>();
        for (var index = 0; index < source.Length; index++)
        {
            if (!source.AsSpan(index).StartsWith("GetString", StringComparison.Ordinal) ||
                (index > 0 && (char.IsLetterOrDigit(source[index - 1]) || source[index - 1] == '_')))
                continue;

            var open = index + "GetString".Length;
            while (open < source.Length && char.IsWhiteSpace(source[open]))
                open++;
            if (open >= source.Length || source[open] != '(')
                continue;

            var close = ScanGetStringArgument(source, open, literals);
            if (close > index)
                index = close;
        }
        return literals;
    }

    private static int ScanGetStringArgument(
        string source,
        int open,
        List<(int Offset, string Key)> literals)
    {
        var depth = 1;
        for (var index = open + 1; index < source.Length && depth > 0; index++)
        {
            var captureLiteral = depth == 1 || IsConditionalLiteral(source, open, index);
            if (TrySkipTriviaOrString(source, ref index, captureLiteral, out var literal))
            {
                if (literal.HasValue)
                    literals.Add(literal.Value);
                continue;
            }

            if (source[index] == '(')
                depth++;
            else if (source[index] == ')' && --depth == 0)
                return index;
        }
        return open;
    }

    private static bool IsConditionalLiteral(string source, int open, int index)
    {
        var expression = source.AsSpan((open + 1)..index);
        return expression.IndexOf('?') >= 0 ||
            expression.Contains(" switch ", StringComparison.Ordinal) ||
            expression.IndexOf("=>", StringComparison.Ordinal) >= 0;
    }

    private static bool TrySkipTriviaOrString(
        string source,
        ref int index,
        bool captureLiteral,
        out (int Offset, string Key)? literal)
    {
        literal = null;
        if (index + 1 < source.Length && source[index] == '/' && source[index + 1] == '/')
        {
            var lineEnd = source.IndexOf('\n', index + 2);
            index = lineEnd < 0 ? source.Length - 1 : lineEnd;
            return true;
        }
        if (index + 1 < source.Length && source[index] == '/' && source[index + 1] == '*')
        {
            var commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
            index = commentEnd < 0 ? source.Length - 1 : commentEnd + 1;
            return true;
        }
        if (source[index] == '\'')
        {
            index = SkipQuoted(source, index, '\'');
            return true;
        }

        var quote = index;
        var interpolated = source[index] is '$' && index + 1 < source.Length && source[index + 1] == '"';
        var verbatim = !interpolated && source[index] == '@' &&
            quote + 1 < source.Length && source[quote + 1] == '"';
        if (interpolated)
        {
            index = SkipQuoted(source, index + 1, '"');
            return true;
        }
        if (verbatim)
            quote++;
        else if (source[index] != '"')
            return false;

        var end = verbatim
            ? SkipVerbatimString(source, quote)
            : SkipQuoted(source, quote, '"');
        var raw = source.Substring(quote + 1, Math.Max(0, end - quote - 1));
        var expressionPrefix = source[..quote];
        var lastArm = Math.Max(
            expressionPrefix.LastIndexOf("=>", StringComparison.Ordinal),
            expressionPrefix.LastIndexOf('\n'));
        var armPrefix = expressionPrefix[(lastArm + 1)..];
        var next = end + 1;
        while (next < source.Length && char.IsWhiteSpace(source[next]))
            next++;
        var concatenated = next < source.Length && source[next] == '+';
        var previous = quote - 1;
        while (previous >= 0 && char.IsWhiteSpace(source[previous]))
            previous--;
        concatenated |= previous >= 0 && source[previous] == '+';
        var value = verbatim ? raw.Replace("\"\"", "\"", StringComparison.Ordinal) : Regex.Unescape(raw);
        var isSwitchPattern = next + 1 < source.Length && source[next] == '=' && source[next + 1] == '>';
        if (captureLiteral && !concatenated && !isSwitchPattern &&
            Regex.IsMatch(value, @"\A[A-Za-z0-9_./-]+\z", RegexOptions.CultureInvariant))
            literal = (quote, value);
        index = end;
        return true;
    }

    private static int SkipQuoted(string source, int quote, char delimiter)
    {
        var index = quote + 1;
        while (index < source.Length)
        {
            if (source[index] == '\\')
            {
                index += 2;
                continue;
            }
            if (source[index++] == delimiter)
                return index - 1;
        }
        return source.Length - 1;
    }

    private static int SkipVerbatimString(string source, int quote)
    {
        var index = quote + 1;
        while (index < source.Length)
        {
            if (source[index] != '"')
            {
                index++;
                continue;
            }
            if (index + 1 < source.Length && source[index + 1] == '"')
            {
                index += 2;
                continue;
            }
            return index;
        }
        return source.Length - 1;
    }

    private static readonly string[] scannedProjects = ["PodWin.App", "PodWin.Presentation"];

    private static Dictionary<string, string> ReadResources(string path) =>
        XDocument.Load(path).Root!.Elements("data").ToDictionary(
            element => (string)element.Attribute("name")!,
            element => (string)element.Element("value")!);

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }

    private static List<string> ContractErrors(XDocument page, Dictionary<string, string> values)
    {
        var errors = new List<string>();
        foreach (var element in page.Descendants())
        {
            var uid = (string?)element.Attribute(xaml + "Uid");
            foreach (var attribute in element.Attributes().Where(a => a.Name.LocalName is
                "Text" or "Title" or "Message" or "Content" or "Header" or "PlaceholderText"
                or "AutomationProperties.Name" or "ToolTipService.ToolTip"))
                if (!attribute.Value.StartsWith('{'))
                    errors.Add($"{uid ?? element.Name.LocalName}: literal {attribute.Name}");
            if (element.Name.LocalName != "TextBlock") continue;
            if (uid is null || !values.TryGetValue(uid + ".Text", out var value) || string.IsNullOrWhiteSpace(value))
                errors.Add($"{uid ?? "TextBlock"}: missing Text resource");
        }
        return errors;
    }

    private static List<string> LiteralResourceErrors(XDocument page, Dictionary<string, string> values)
    {
        var errors = new List<string>();
        foreach (var element in page.Descendants())
        {
            var uid = (string?)element.Attribute(xaml + "Uid");
            foreach (var attribute in element.Attributes().Where(a => a.Name.LocalName is
                "Text" or "Title" or "Message" or "Content" or "Header" or "PlaceholderText"
                or "AutomationProperties.Name" or "ToolTipService.ToolTip"))
            {
                if (attribute.Value.StartsWith('{'))
                    continue;
                var key = $"{uid}.{attribute.Name.LocalName}";
                if (uid is null || !values.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                    errors.Add($"{uid ?? element.Name.LocalName}: missing resource for {attribute.Name}");
            }
        }
        return errors;
    }

    internal static string PseudoLocalize(string value) =>
        "[!! " + value.Replace('a', 'á').Replace('e', 'é').Replace('i', 'í').Replace('o', 'ó')
        + new string('~', (value.Length + 2) / 3) + " !!]";

    private static string SourcePath(string name) => Path.Combine(AppContext.BaseDirectory, "Localization", name);

    private sealed class NoOpLegalDocumentLauncher : ILegalDocumentLauncher
    {
        public Task<LegalDocumentLaunchResult> LaunchAsync(
            LegalDocument document,
            CancellationToken cancellationToken) =>
            Task.FromResult(LegalDocumentLaunchResult.Opened);
    }

    private static XDocument EmbeddedSource(string name)
    {
        using var stream = typeof(LocalizationTests).Assembly.GetManifestResourceStream("PodWin.UiSource." + name)
            ?? throw new InvalidOperationException($"Missing embedded UI source: {name}");
        return XDocument.Load(stream);
    }
}
