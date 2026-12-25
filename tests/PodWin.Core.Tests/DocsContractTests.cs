using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DocsContractTests
{
    [Fact]
    public void TroubleshootingPinsTheUnrecognizedArchitectureBehavior()
    {
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        var title = LocalizationTests.English.GetString(
            "DiscoveryRuntimeUnavailableTitle");

        Assert.Contains($"**{title}:**", troubleshooting);
        Assert.Contains("could not recognize this PC's processor architecture", troubleshooting);
        Assert.DoesNotContain("runs natively on this Arm64 PC", troubleshooting);
    }

    [Fact]
    public void TroubleshootingPinsReliableWindowCloseAndShippedNotices()
    {
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        var coordinator = Read("src", "PodWin.App", "WindowCloseCoordinator.cs");
        var lifetime = Read("src", "PodWin.App", "AppServiceLifetime.cs");

        Assert.Contains("close request is remembered rather than dropped", troubleshooting);
        Assert.Contains("**Operation in progress**", troubleshooting);
        Assert.Contains("resumes automatically", troubleshooting);
        Assert.Contains("owner operation is still in flight", troubleshooting);
        Assert.Contains("without a release dialog", troubleshooting);
        Assert.Contains("**Closing PodWin**", troubleshooting);
        Assert.Contains("**Shutdown incomplete**", troubleshooting);
        Assert.Contains("Close other dialogs and try again", troubleshooting);
        Assert.Contains("provider disposal is bounded", troubleshooting);
        Assert.DoesNotContain("Finish or cancel an active shell operation before trying to close", troubleshooting);
        Assert.DoesNotContain("may require restarting PodWin", troubleshooting);

        foreach (var key in new[]
                 {
                     "OwnedSessionExitBusyTitle", "OwnedSessionExitBusyMessage",
                     "ShutdownClosingTitle", "ShutdownClosingMessage",
                     "OwnedSessionExitFailedTitle", "OwnedSessionExitFailedMessage",
                     "OwnedSessionExitConsentFailed"
                 })
        {
            Assert.Contains(LocalizationTests.English.GetString(key), troubleshooting);
        }

        Assert.Contains("deferred = true", coordinator);
        Assert.Contains("if (tearingDown && lifetime.OwnerPhaseCompleted)", coordinator);
        Assert.Contains("pending.WaitAsync(disposalBound)", lifetime);
    }

    [Fact]
    public void DiagnosticsDocsDescribeClosedFixedEventNames()
    {
        foreach (var (relative, phrase) in new[]
                 {
                     (new[] { "docs", "user-guide.rst" },
                         "Event names cover discovery, crashes, startup and shutdown, sandboxes, placement, settings migration, and retained-sandbox storage."),
                     (new[] { "docs", "troubleshooting.rst" },
                         "Event names cover discovery, crash, startup and shutdown, sandbox, placement, settings-migration, and retained-sandbox-storage events."),
                     (new[] { "docs", "development.rst" },
                         "Event names cover discovery, crash, startup and shutdown, sandbox, placement, settings migration, and retained-sandbox storage."),
                     (new[] { "docs", "distribution", "store-listing.md" },
                         "Event names cover discovery, crash, startup and shutdown, sandbox, placement, settings-migration, and retained-sandbox storage.")
                 })
        {
            var text = Flat(Read(relative));
            Assert.Contains("fixed event names from a closed list", text);
            Assert.Contains("numeric HRESULT", text);
            Assert.Contains(phrase, text, StringComparison.Ordinal);
            Assert.DoesNotContain("fixed discovery, crash, and shutdown event names", text);
        }
    }

    [Fact]
    public void KillSwitchDocsDescribeCancelAndConfirmActionsNotAConsentDialog()
    {
        var development = Flat(Read("docs", "development.rst"));
        var harness = HarnessSource.ReadSource();

        Assert.Contains("leaves the focused Kill Switch action uninvoked or cancels it", development);
        Assert.Contains("confirms exactly that row by keyboard", development);
        Assert.Contains("$phase = 'Agent Sandbox Kill Switch action journey'", harness);
        Assert.DoesNotContain("$phase = 'Agent Sandbox Kill Switch consent journey'", harness);
        Assert.DoesNotContain("declining the Kill Switch", development);
    }

    [Fact]
    public void RuntimeArchitectureEmptyStatesMatchTheUi()
    {
        var architecture = Flat(Read("docs", "runtime-architecture.rst"));

        Assert.Contains("Page-specific empty states show their own status text", architecture);
        Assert.Contains("**Connect WSLc session** action", architecture);
        Assert.DoesNotContain("Page-specific empty-state help directs users", architecture);
    }

    [Fact]
    public void RuntimeArchitectureDoesNotAdvertiseCoreOnlyEventWiring()
    {
        var architecture = Read("docs", "runtime-architecture.rst");

        Assert.DoesNotContain(
            "Live event subscription (Core only)",
            architecture,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "There is still no App binding",
            architecture,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "no App wiring or live/stale UI",
            architecture,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeArchitecturePinsInspectBatchingAndBatchSize()
    {
        var architecture = Flat(Read("docs", "runtime-architecture.rst"));
        var batchInspect = Read("src", "PodWin.Core", "WslcBatchInspect.cs");

        Assert.Contains("Inspect batching and per-read revalidation", architecture);
        Assert.Contains("batches container and network inspect IDs in chunks of 32", architecture);
        Assert.Contains("internal const int InspectBatchSize = 32;", batchInspect);
    }

    [Fact]
    public void UserGuideDocumentsKeyboardReachableDetailControls()
    {
        var text = Flat(Read("docs", "user-guide.rst"));

        Assert.DoesNotContain("column header explains", text);
        Assert.Contains("About image usage counts", text);
        Assert.Contains("endpoint-count button opens", text);
        Assert.Contains("copy-container-ID button", text);
        Assert.Contains("local TTL deadline in visible text", text);
    }

    [Fact]
    public void UserGuideImageAndFigurePathsExist()
    {
        var guide = Read("docs", "user-guide.rst");
        var docsFolder = Path.Combine(Root(), "docs");

        Assert.Contains(".. figure:: images/synthetic/volumes-light.png", guide);
        foreach (Match directive in Regex.Matches(guide, @"^\.\. (?:image|figure):: ([^\s]+)", RegexOptions.Multiline))
        {
            var relative = directive.Groups[1].Value;
            Assert.True(File.Exists(Path.Combine(docsFolder, relative)), $"{relative} does not exist.");
        }
    }

    [Fact]
    public void SettingsAboutDocumentationMatchesTheShippedGroupsAndActions()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var listing = Flat(Read("docs", "distribution", "store-listing.md"));

        foreach (var text in new[]
        {
            "**Copy version**", "**Help**", "**User guide**", "**Release notes**",
            "**Microsoft WSLc setup**", "**Resources**", "**podwin.app**",
            "**Privacy and support**", "**Report a problem**", "**Microsoft Store**",
            "**Legal**", "**License**", "**Attribution**", "**Third-party notices**"
        })
            Assert.Contains(text, guide, StringComparison.Ordinal);
        Assert.DoesNotContain("Compatibility & Release Notes", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("Official Microsoft WSLc setup", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("Compatibility & Release Notes", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerDetailsDocsNameOnlyTheShippedTabs()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var development = Flat(Read("docs", "development.rst"));

        Assert.Contains(
            "**Details** opens the **Overview**, **Inspect**, and **Logs** tabs.",
            guide);
        Assert.Contains(
            "container details on the **Overview**, **Inspect**, and **Logs** tabs",
            development);
        foreach (var removed in new[] { "Exec", "Stats", "Files" })
        {
            Assert.DoesNotContain($"**{removed}** tab", guide, StringComparison.Ordinal);
            Assert.DoesNotContain($"**{removed}** tab", development, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void GuideUsesVisiblePullWarningAndOmitsUnavailableMeterLabels()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));

        Assert.Contains("the dialog shows a **Pull unavailable** warning", guide);
        Assert.Contains("Token usage appears only when a meter reports it; otherwise it is omitted.", guide);
        Assert.DoesNotContain("shows **Unavailable** when no meter", guide);
    }

    [Fact]
    public void RetainedSessionGuidanceMatchesMessagesStatesAndRunbookPrecedence()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));

        foreach (var key in new[]
        {
            "SessionStorageRetainedSessionExists",
            "SessionStorageRetainedSessionUnusable",
            "SessionStorageUnavailable"
        })
            Assert.Contains($"**{LocalizationTests.English.GetString(key)}**", troubleshooting);
        foreach (var state in new[] { "**None:**", "**Reusable:**", "**Unusable**", "**Unknown:**" })
            Assert.Contains(state, guide);
        Assert.Contains("**Unusable** hides both Create session and Reconnect", guide);
        Assert.DoesNotContain(
            "report the message with local diagnostic evidence",
            troubleshooting);
    }

    [Fact]
    public void InstallerLifecycleDescribesTheWiredStartupCleanup()
    {
        var text = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));

        Assert.DoesNotContain("not currently wired", text);
        Assert.DoesNotContain("If the Direct startup backend is wired", text);
        Assert.Contains("opt-in, consent-gated", text);
        Assert.Contains("has not been qualified by a real uninstall", text);
    }

    [Fact]
    public void InstallerLifecycleNamesTheRegisteredUninstallCallback()
    {
        var text = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));

        Assert.Contains("OnBeforeUninstallFastCallback", Read("src", "PodWin.App", "Program.cs"));
        Assert.Contains("OnBeforeUninstallFastCallback", text);
        Assert.DoesNotContain("registers no install, first-run, update, restart, or uninstall callbacks", text);
    }

    [Fact]
    public void InstallerLifecycleMatchesTheStorePlatformFloors()
    {
        var text = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));

        Assert.Contains(
            "The Store manifest separately sets ``MinVersion`` to 10.0.26100.0 (Windows 11 24H2) " +
            "and ``MaxVersionTested`` to 10.0.26300.0.",
            text);
        Assert.DoesNotContain("10.0.26300.0 for both", text);
    }

    [Fact]
    public void InstallerLifecycleKeepsRetentionUnqualified()
    {
        var raw = Read("docs", "distribution", "installer-lifecycle.rst");

        Assert.Contains("%LOCALAPPDATA%\\PodWin.Settings.Direct\\settings.json", Flat(raw));
        Assert.Contains("implemented in code but not qualified by a real uninstall", Flat(raw));
        Assert.DoesNotContain("[x]", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("optional unsigned Direct package", Flat(raw));
        Assert.Contains("Windows SmartScreen behavior", Flat(raw));
        Assert.DoesNotContain("Once code signing", raw);
        Assert.DoesNotContain("install the signed Direct package", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("signature state", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InstallerLifecycleUsesTheEarliestStoreRetainedIdentityObservation()
    {
        var text = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));

        Assert.Contains(
            "It anchors each retained identity to its earliest pre-update observation, " +
            "using ``AfterFirstRun`` when the identity first appears there; an identity change " +
            "made during first run, before the upgrade, can therefore fail the comparison.",
            text);
    }

    [Fact]
    public void RetentionDocsSeparateRegistrationFromDiskAndOwnership()
    {
        var installer = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));
        var architecture = Flat(Read("docs", "runtime-architecture.rst"));
        var development = Flat(Read("docs", "development.rst"));
        var guide = Flat(Read("docs", "user-guide.rst"));

        foreach (var text in new[] { installer, architecture, development, guide })
        {
            Assert.Contains("registration", text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Reconnect", text);
            Assert.DoesNotMatch(@"\bS1[34](?:a|b)?\b", text);
        }
        Assert.Contains("VHDX/disks", installer);
        Assert.Contains("re-registers", installer);
        Assert.Contains("PodWin.Sandboxes.Direct", development);
        Assert.Contains("PodWin.Sandboxes.Store", development);
        Assert.Contains("ExcludeProfileDirs", installer);
        Assert.Contains("only one PodWin Store package", installer);
    }

    [Fact]
    public void TheGuideAndTroubleshootingSayWhatAnUninstallKeeps()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));

        Assert.Contains("Windows removes them when you uninstall or reset PodWin", guide);
        Assert.Contains("They stay when you uninstall or reset PodWin", guide);
        Assert.Contains("Windows removes both when you uninstall or reset PodWin", troubleshooting);
        Assert.Contains(@"Do not delete ``%USERPROFILE%\.podwin`` as a settings reset, because it holds those disks.",
            troubleshooting);
    }

    [Fact]
    public void UserGuideGivesExactSessionRemovalSteps()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));

        AssertOrdered(
            guide,
            "To remove your PodWin session's data:",
            "1. Close or uninstall PodWin.",
            "Run ``wslc info`` in a terminal.",
            "If it is still registered, do not remove any files.",
            "Restart Windows and run ``wslc info`` again.",
            "If your session is still listed after the restart, keep the folder and",
            @"remove only the ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` folder.",
            "Never remove the whole ``.podwin`` directory.");

        // People look for the session by name, so the guide must use the names that the app gives it.
        var setup = new SessionSetupViewModel(LocalizationTests.English, SessionResourceLimits.Persistence, []);
        Assert.Contains($"Its name is ``{setup.Name}`` unless you chose another one.", guide);
        Assert.Contains(
            $"A session from an early version is named ``{PodWinChannelCapabilities.Store.LegacyOwnedSessionName}``.", guide);
    }

    [Fact]
    public void TroubleshootingPointsToTheShippedGuideForStorageAccessRepair()
    {
        var raw = Read("docs", "troubleshooting.rst");
        var troubleshooting = Flat(raw);

        Assert.Contains(
            "user-guide.rst#retained-session-storage-access-repair",
            raw,
            StringComparison.Ordinal);
        Assert.Contains(
            "for the complete permission-repair steps",
            troubleshooting,
            StringComparison.Ordinal);
        Assert.Contains(
            "The path in PodWin's message tells you which file or folder to repair.",
            troubleshooting,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Properties > Security > Advanced",
            troubleshooting,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Disable inherited permissions",
            troubleshooting,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Replace all child object permission entries",
            troubleshooting,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ResourceDocReferencesPointOnlyToShippedGuideSections()
    {
        var guide = Read("docs", "user-guide.rst");
        var resourceDocument = XDocument.Parse(
            Read("src", "PodWin.App", "Strings", "en-US", "Resources.resw"));
        var resources = resourceDocument.Root!.Elements("data").ToDictionary(
            element => (string)element.Attribute("name")!,
            element => (string)element.Element("value")!);
        var lines = guide.Replace("\r\n", "\n").Split('\n');
        var headings = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index + 1 < lines.Length; index++)
        {
            var title = lines[index].Trim();
            var underline = lines[index + 1].Trim();
            if (title.Length > 0
                && underline.Length == title.Length
                && underline.All(character => character is '=' or '-' or '~' or '^'))
                headings.Add(title);
        }

        foreach (var resource in resources)
        {
            foreach (Match rst in Regex.Matches(resource.Value, @"(?<![\w.-])([A-Za-z0-9._-]+\.rst)\b",
                         RegexOptions.IgnoreCase))
            {
                Assert.True(
                    string.Equals("user-guide.rst", rst.Groups[1].Value, StringComparison.Ordinal),
                    $"{resource.Key} may only reference the shipped user-guide.rst.");
            }

            foreach (Match reference in Regex.Matches(resource.Value,
                         @"(?i)(?:see|follow)\s+(?:the\s+)?(?<title>[A-Za-z][A-Za-z0-9 &+-]+)\s+section\b"))
            {
                var title = reference.Groups["title"].Value.Trim();
                Assert.True(headings.Contains(title),
                    $"{resource.Key} references a guide section that does not exist: {title}");
            }
        }
    }

    [Fact]
    public void UserGuideGivesExactSandboxRemovalSteps()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));

        AssertOrdered(
            guide,
            "Retained sandbox data ~~~",
            "If PodWin can't verify an item, you can remove its folder yourself:",
            "1. Close or uninstall PodWin.",
            "Run ``wslc info`` in a terminal.",
            "Confirm that the sandbox's exact ``<32-hex ID>`` is not in the list.",
            "If it is still registered, do not remove any files.",
            "Restart Windows and run ``wslc info`` again.",
            "If the ID is still listed after the restart, keep the folder and",
            @"remove only the exact ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<32-hex ID>`` folder.",
            "Never remove the whole ``.podwin`` directory.");
        Assert.Equal(1, Regex.Count(guide, Regex.Escape("``<32-hex ID>`` is not in the list")));
    }

    // One procedure everywhere: look with wslc info, restart Windows if the session is listed, and keep the folder
    // and ask for help if the restart does not clear it. WSLc keeps its session list in memory, so a restart does clear it.
    [Fact]
    public void EveryRemovalProcedureGivesTheSameSafeSteps()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        string Between(string text, string start, string end)
        {
            var from = text.IndexOf(start, StringComparison.Ordinal);
            Assert.True(from >= 0, $"Missing: {start}");
            var to = text.IndexOf(end, from, StringComparison.Ordinal);
            Assert.True(to > from, $"Missing: {end}");
            return text[from..to];
        }

        var procedures = new Dictionary<string, string>
        {
            ["the guide's session steps"] = Between(guide, "To remove your PodWin session's data:", "Never remove the whole"),
            ["the guide's sandbox steps"] = Between(
                guide, "If PodWin can't verify an item, you can remove its folder yourself:", "Never remove the whole"),
            ["troubleshooting"] = Flat(Read("docs", "troubleshooting.rst")),
            ["the installer lifecycle"] = Flat(Read("docs", "distribution", "installer-lifecycle.rst")),
        };
        foreach (var (name, text) in procedures)
        {
            Assert.True(text.Contains("``wslc info``", StringComparison.Ordinal), $"{name} must name wslc info.");
            Assert.True(text.Contains("restart Windows", StringComparison.OrdinalIgnoreCase),
                $"{name} must say to restart Windows.");
            Assert.True(
                text.Contains("still listed after the restart, keep the folder and", StringComparison.OrdinalIgnoreCase),
                $"{name} must say what to do when the restart does not help.");
            Assert.True(text.Contains("ask for help", StringComparison.OrdinalIgnoreCase),
                $"{name} must say where to get help.");
            Assert.DoesNotMatch(@"(?i)supported (?:WSLc )?process|read-only WSLc session list|remove (?:only )?that (?:exact )?(?:sandbox )?registration", text);
        }

        // Nobody removes anything before the restart step and the way out.
        foreach (var name in new[] { "the guide's session steps", "the guide's sandbox steps" })
            AssertOrdered(procedures[name], "Restart Windows", "still listed after the restart", "remove only the");
    }

    // PodWin shows these messages when it cannot verify a folder. The folder can hold the person's session or sandbox
    // disks, so the advice is to rename it, which keeps every file. Windows refuses a rename while a disk is in use.
    [Fact]
    public void FolderRepairAdviceSaysRenameAndNeverDelete()
    {
        string[] keys =
        [
            "SessionStorageRepairOwnerMessage", "SessionStorageRepairReparseMessage", "SessionStorageRepairNotDirectoryMessage"
        ];
        var advice = new Dictionary<string, string[]>
        {
            ["en-US"] =
            [
                "Rename the folder in File Explorer, then choose Retry.",
                "Rename the link in File Explorer, then choose Retry.",
                "Rename that item in File Explorer, then choose Retry."
            ],
            ["de-DE"] =
            [
                "Benennen Sie den Ordner im Datei-Explorer um, und wählen Sie dann „Erneut versuchen“.",
                "Benennen Sie die Verknüpfung im Datei-Explorer um, und wählen Sie dann „Erneut versuchen“.",
                "Benennen Sie dieses Element im Datei-Explorer um, und wählen Sie dann „Erneut versuchen“."
            ],
            ["es-ES"] =
            [
                "Cambie el nombre de la carpeta en el Explorador de archivos y, a continuación, elija Reintentar.",
                "Cambie el nombre del vínculo en el Explorador de archivos y, a continuación, elija Reintentar.",
                "Cambie el nombre de ese elemento en el Explorador de archivos y, a continuación, elija Reintentar."
            ],
            ["fr-FR"] =
            [
                "Renommez le dossier dans l'Explorateur de fichiers, puis choisissez Réessayer.",
                "Renommez le lien dans l'Explorateur de fichiers, puis choisissez Réessayer.",
                "Renommez cet élément dans l'Explorateur de fichiers, puis choisissez Réessayer."
            ],
            ["ja-JP"] =
            [
                "エクスプローラーでフォルダーの名前を変更してから、[再試行] を選択してください。",
                "エクスプローラーでリンクの名前を変更してから、[再試行] を選択してください。",
                "エクスプローラーでこの項目の名前を変更してから、[再試行] を選択してください。"
            ],
        };
        foreach (var (locale, sentences) in advice)
        {
            var values = XDocument.Parse(Read("src", "PodWin.App", "Strings", locale, "Resources.resw")).Root!
                .Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);
            for (var index = 0; index < keys.Length; index++)
                Assert.True(values[keys[index]].Contains(sentences[index], StringComparison.Ordinal),
                    $"{locale} {keys[index]} must tell people to rename it and nothing else: {values[keys[index]]}");
        }

        foreach (var (name, text) in new[]
                 {
                     ("The user guide", Flat(Read("docs", "user-guide.rst"))),
                     ("Troubleshooting", Flat(Read("docs", "troubleshooting.rst")))
                 })
        {
            Assert.DoesNotMatch(@"(?i)rename or (?:delete|remove)", text);
            Assert.True(text.Contains("rename the folder in File Explorer, for example by adding ``.old`` to its name",
                StringComparison.OrdinalIgnoreCase), $"{name} must say how to rename the folder.");
            Assert.True(text.Contains("Don't delete the renamed folder", StringComparison.Ordinal),
                $"{name} must say not to delete the renamed folder.");
            Assert.True(text.Contains("won't let you rename it, ask the PC's administrator", StringComparison.Ordinal),
                $"{name} must say what to do when Windows refuses the rename.");
        }
    }

    [Theory]
    [InlineData("AboutNotesAgentBody.Text")]
    [InlineData("AboutNotesAgentBodyDestinations.Text")]
    public void AboutTextDoesNotRelistAgentSandboxesAsUnavailable(string agentNoteKey)
    {
        var qualified = Flat(LocalizationTests.English.GetString("AboutNotesQualifiedBody.Text"));
        var agent = Flat(LocalizationTests.English.GetString(agentNoteKey));

        Assert.Contains("use the Agent Sandbox route", qualified, StringComparison.Ordinal);
        Assert.Contains("Agent MCP is available", agent, StringComparison.Ordinal);
        Assert.False(
            Regex.IsMatch(
                qualified + " " + agent,
                @"(?i)\bagent(?:[- ]+)sandboxes?\b.{0,50}\bunavailable\b",
                RegexOptions.CultureInvariant));
        Assert.False(
            Regex.IsMatch(
                qualified + " " + agent,
                @"(?i)\bunavailable\b.{0,50}\bagent(?:[- ]+)sandboxes?\b",
                RegexOptions.CultureInvariant));
    }

    [Fact]
    public void SandboxRemovalGuardPinsDoNotRemoveFiles()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));

        Assert.Contains(
            "If it is still registered, do not remove any files.",
            guide,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "remove the folder anyway",
            guide,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "remove the exact folder even if",
            guide,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AclRepairUsesTheFolderNamedByTheStorageError()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var start = guide.IndexOf("Retained session storage access repair", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = guide.IndexOf("Sessions --------", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var repair = guide[start..end];
        var storageError =
            LocalizationTests.English.GetString("SessionStoragePrivateRootUnavailable");

        Assert.Contains("{0}", storageError, StringComparison.Ordinal);
        Assert.Contains(
            @"The message can name ``%USERPROFILE%\.podwin``",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            @"``%USERPROFILE%\.podwin\PodWin.Sessions.Store``",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            @"``storage\storage.vhdx``",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            "For a VHDX file named in the error, keep the **Administrators** entry only if",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            "remove every **Deny** entry",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            "The validator rejects",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            "any Deny entry",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            "For a folder or ``owner-v2.json``, remove every other access entry",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            "repair only the file or folder the message names",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            "for **the path named in the error message**",
            repair,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            @"for ``%USERPROFILE%\.podwin``",
            repair,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AclRepairPinsClearedChildPermissionCheckbox()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));

        AssertOrdered(
            guide,
            "The retained session path named by PodWin does not have the required private access policy.",
            @"``%USERPROFILE%\.podwin``",
            "Close PodWin.",
            "Properties > Security > Advanced** for **the path named in the error message**",
            "Disable inherited permissions",
            "Replace all child object permission entries with inheritable permission entries from this object",
            "keep the **Administrators** entry only if",
            "remove every **Deny** entry",
            "The validator rejects",
            "signed-in Windows account **Full control**",
            "Do not delete, rename, or replace an ownership record or a VHDX to repair access.");
        Assert.Contains(
            "Leave **Replace all child object permission entries with inheritable permission entries from this object** cleared.",
            guide,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Replace all child object permission entries with inheritable permission entries from this object** selected",
            guide,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GuidePinsDestroyRetentionNotDeletion()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));

        Assert.DoesNotContain(
            "Destroy deletes the sandbox directory",
            guide,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "Destroy deletes sandbox storage",
            guide,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "Destroy deletes the sandbox storage",
            guide,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "Destroy deletes the container, then releases the retained sandbox owner;",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "it does not delete the sandbox directory, ownership record, or VHDX",
            guide,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RetainedSandboxPublicDocsMatchShippedUiAndMcpIsolation()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        var mcp = Flat(Read("docs", "mcp-integration.rst"));
        var installer = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));
        var qualification = Flat(Read("docs", "distribution", "rc-qualification.rst"));

        foreach (var label in new[]
                 {
                     "Retained sandbox data",
                     "Remove retained data",
                     "Remove permanently",
                     "Cancel",
                     "Retained",
                     "Partially removed",
                     "In use",
                     "Can't verify",
                     "Couldn't read",
                     "Kill Switch"
                 })
        {
            Assert.Contains(label, guide, StringComparison.Ordinal);
        }

        Assert.Contains("This list reads only PodWin's sandbox storage folder", guide,
            StringComparison.Ordinal);
        Assert.Contains("is always shown", guide, StringComparison.Ordinal);
        Assert.Contains("empty state", guide, StringComparison.Ordinal);
        Assert.Contains("unavailable notice", guide, StringComparison.Ordinal);
        Assert.Contains("unavailable on this launch", guide, StringComparison.Ordinal);
        Assert.Contains("Windows may have no local user profile", guide,
            StringComparison.Ordinal);
        Assert.Contains("If the folder exists but PodWin can't read it", guide,
            StringComparison.Ordinal);
        Assert.Contains("does not read WSLc", guide, StringComparison.Ordinal);
        Assert.Contains("WSLc no longer lists", guide, StringComparison.Ordinal);
        Assert.Contains("unexpected content or another verification problem", guide,
            StringComparison.Ordinal);
        Assert.Contains("changes to **Can't verify** instead", guide,
            StringComparison.Ordinal);
        Assert.Contains("Recycle Bin", guide, StringComparison.Ordinal);
        Assert.Contains("can't be undone", guide, StringComparison.Ordinal);
        Assert.Contains("Agents can't request this action", guide, StringComparison.Ordinal);
        Assert.Contains("no MCP tool removes retained data", guide, StringComparison.Ordinal);
        Assert.Contains("Disk space", guide, StringComparison.Ordinal);
        Assert.Contains("Last used", guide, StringComparison.Ordinal);

        foreach (var message in new[]
                 {
                     "WSLc still lists sandbox",
                     "PodWin couldn't confirm with WSLc",
                     "Something is using retained data",
                     "Can't verify",
                     "Retained data changed after PodWin measured it",
                     "Removal of retained data didn't finish",
                     "PodWin couldn't remove retained data",
                     "Removal canceled. Nothing was removed.",
                     "Retained data for sandbox",
                     "PodWin's sandbox storage folder is unavailable",
                     "PodWin couldn't check retained data"
                 })
        {
            Assert.Contains(message, troubleshooting, StringComparison.Ordinal);
        }
        Assert.Contains("refuses data that is in use or still registered with WSLc",
            troubleshooting, StringComparison.Ordinal);
        Assert.DoesNotContain("not still registered", troubleshooting,
            StringComparison.Ordinal);
        Assert.Contains("available from the card's **Cancel** button",
            troubleshooting, StringComparison.Ordinal);
        Assert.DoesNotContain("available only on the focused **Cancel** button",
            troubleshooting, StringComparison.Ordinal);
        Assert.DoesNotContain("Escape** or **Enter** while **Checking",
            troubleshooting, StringComparison.Ordinal);

        Assert.Contains("fixed event names from a closed list",
            troubleshooting, StringComparison.Ordinal);
        Assert.Contains("Event names cover discovery, crash, startup and shutdown, sandbox, placement, settings-migration, and retained-sandbox-storage events.",
            troubleshooting, StringComparison.Ordinal);
        foreach (var eventName in new[]
                 {
                     "SandboxStorageInventoryFailed",
                     "SandboxStorageRemoved",
                     "SandboxStorageRemovalIncomplete",
                     "SandboxStorageRemovalFailed"
                 })
        {
            Assert.Contains(eventName, troubleshooting, StringComparison.Ordinal);
            Assert.Contains(eventName, installer, StringComparison.Ordinal);
        }
        Assert.Contains(
            "every retained-sandbox-storage line in ``diagnostics.log`` is one of these four fixed event names",
            installer,
            StringComparison.Ordinal);
        Assert.Contains("HResult value (``none`` on success)", installer,
            StringComparison.Ordinal);
        Assert.Contains("no sandbox ID, path, or size", installer,
            StringComparison.Ordinal);
        Assert.DoesNotContain("records only the four fixed retained-sandbox",
            installer,
            StringComparison.Ordinal);

        Assert.Contains("MCP has no remove or reclaim tool", mcp, StringComparison.Ordinal);
        Assert.Contains("agent request cannot start it", mcp, StringComparison.Ordinal);
        Assert.Contains("Removing retained data is not exposed", mcp, StringComparison.Ordinal);
        Assert.Contains("MCP-initiated retained-data removal is intentionally unsupported",
            mcp, StringComparison.Ordinal);
        Assert.Contains("only the consent-gated", mcp, StringComparison.Ordinal);
        Assert.Contains("aren't available yet", mcp, StringComparison.Ordinal);
        Assert.DoesNotContain("not available with the pinned SDK", mcp,
            StringComparison.Ordinal);
        Assert.Contains("For mutations, use only the PodWin-owned session or synthetic fixture.",
            qualification, StringComparison.Ordinal);
        Assert.DoesNotContain("Use only the PodWin-owned session or synthetic fixture",
            qualification, StringComparison.Ordinal);
        Assert.Contains(@"%LOCALAPPDATA%\PodWin.Sandboxes.Direct\<32-hex ID>",
            installer, StringComparison.Ordinal);
        Assert.Contains(@"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<32-hex ID>",
            installer, StringComparison.Ordinal);

        foreach (var source in new[]
                 {
                     Read("docs", "user-guide.rst"),
                     Read("docs", "troubleshooting.rst"),
                     Read("docs", "mcp-integration.rst")
                 })
        {
            Assert.DoesNotMatch(@"(?<![\w/&])#\d+\b", source);
        }
    }

    [Fact]
    public void AgentSandboxCancellationDocsPinTheInContainerKillAndHonestFallback()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var mcp = Flat(Read("docs", "mcp-integration.rst"));
        var manager = Read("src", "PodWin.Core", "WslcSandboxManager.cs");

        Assert.Contains("preserves the exact argv", guide, StringComparison.Ordinal);
        Assert.Contains("preserves the exact argv array", mcp, StringComparison.Ordinal);
        Assert.Contains("wrapper uses ``exec \"$@\"``", mcp, StringComparison.Ordinal);
        Assert.Contains("one of two modes", guide, StringComparison.Ordinal);
        Assert.Contains("one of two modes", mcp, StringComparison.Ordinal);
        Assert.Contains("Process-group mode", guide, StringComparison.Ordinal);
        Assert.Contains("Process-group mode", mcp, StringComparison.Ordinal);
        Assert.Contains("PID-only mode", guide, StringComparison.Ordinal);
        Assert.Contains("PID-only mode", mcp, StringComparison.Ordinal);
        Assert.Contains("foreground ``setsid sh -c``", guide, StringComparison.Ordinal);
        Assert.Contains("foreground ``setsid sh -c``", mcp, StringComparison.Ordinal);
        Assert.Contains("without ``-w`` or a background job", guide, StringComparison.Ordinal);
        Assert.Contains("without ``-w`` or a background job", mcp, StringComparison.Ordinal);
        Assert.Contains("preserves stdin", guide, StringComparison.Ordinal);
        Assert.Contains("preserves stdin", mcp, StringComparison.Ordinal);
        Assert.Contains("default SIGINT and SIGQUIT dispositions", guide, StringComparison.Ordinal);
        Assert.Contains("default SIGINT and SIGQUIT dispositions", mcp, StringComparison.Ordinal);
        Assert.Contains("including 128+signal for a signal death", guide, StringComparison.Ordinal);
        Assert.Contains("including 128+signal for a signal death", mcp, StringComparison.Ordinal);
        Assert.Contains("group ID equals the tracked PID", guide, StringComparison.Ordinal);
        Assert.Contains("group ID equals the tracked PID", mcp, StringComparison.Ordinal);
        Assert.Contains("own process group", guide, StringComparison.Ordinal);
        Assert.Contains("own process group", mcp, StringComparison.Ordinal);
        Assert.Contains("never interpolated into a shell program", guide,
            StringComparison.Ordinal);
        Assert.Contains("never interpolated into a shell program", mcp,
            StringComparison.Ordinal);
        Assert.DoesNotContain("exec --", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("exec --", mcp, StringComparison.Ordinal);
        Assert.Contains("does not wrap an argv whose first element starts with ``-``",
            mcp, StringComparison.Ordinal);
        Assert.Contains("fresh in-container shell", guide, StringComparison.Ordinal);
        Assert.Contains("fresh in-container ``sh`` exec", mcp, StringComparison.Ordinal);
        Assert.Contains("process group, then the PID", guide, StringComparison.Ordinal);
        Assert.Contains("process group first and falls back to the PID", mcp,
            StringComparison.Ordinal);
        Assert.Contains("unconfirmed failure", guide, StringComparison.Ordinal);
        Assert.Contains("unconfirmed failure", mcp, StringComparison.Ordinal);
        Assert.Contains("does not silently stop the whole container", guide,
            StringComparison.Ordinal);
        Assert.Contains("does not silently stop the whole container", mcp,
            StringComparison.Ordinal);
        Assert.Contains("means that the tracked process exited", guide,
            StringComparison.Ordinal);
        Assert.Contains("means only that the tracked process exited", mcp,
            StringComparison.Ordinal);
        Assert.Contains("best-effort stop for well-behaved commands", guide,
            StringComparison.Ordinal);
        Assert.Contains("best-effort stop for well-behaved commands", mcp,
            StringComparison.Ordinal);
        Assert.Contains("not containment against a hostile workload", guide,
            StringComparison.Ordinal);
        Assert.Contains("not containment against a hostile workload", mcp,
            StringComparison.Ordinal);
        Assert.Contains("child that leaves the group can remain", guide,
            StringComparison.Ordinal);
        Assert.Contains("children that left that group stopped", mcp,
            StringComparison.Ordinal);
        Assert.Contains("PID-only mode confirms nothing beyond the tracked process",
            guide, StringComparison.Ordinal);
        Assert.Contains("PID-only mode confirms only the tracked process", mcp,
            StringComparison.Ordinal);
        Assert.Contains("only Kill Switch or Destroy", guide,
            StringComparison.Ordinal);
        Assert.Contains("only Kill Switch or Destroy", mcp,
            StringComparison.Ordinal);
        Assert.Contains("TTL expiry also stops survivors", guide, StringComparison.Ordinal);
        Assert.Contains("TTL expiry also stops survivors", mcp, StringComparison.Ordinal);
        Assert.DoesNotContain("Detached process-group mode", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("Detached process-group mode", mcp, StringComparison.Ordinal);
        Assert.DoesNotContain("setsid -w", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("setsid -w", mcp, StringComparison.Ordinal);
        Assert.DoesNotContain("no shell is involved", manager, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentSandboxExitStatusDocsPinMissingCommandAndNoShebang()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var mcp = Flat(Read("docs", "mcp-integration.rst"));

        foreach (var text in new[] { guide, mcp })
        {
            Assert.Contains("missing command exits with status 127", text,
                StringComparison.Ordinal);
            Assert.Contains("script file without a shebang", text,
                StringComparison.Ordinal);
            Assert.Contains("POSIX shell rules", text, StringComparison.Ordinal);
            Assert.Contains("sandbox's ``/bin/sh``", text, StringComparison.Ordinal);
            Assert.Contains("including 128+signal for a signal death", text,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void McpGuideDistinguishesReadOnlyAndStateChangingAgentRequests()
    {
        var listTool = SourceTree.Read(@"src\PodWin.McpServer\SandboxMcpTools.cs");
        var consent = SourceTree.Read(@"src\PodWin.App\AgentSandboxes\WinUiSandboxConsent.cs");
        Assert.Contains("case \"list_sandboxes\":", listTool, StringComparison.Ordinal);
        Assert.DoesNotContain("AuthorizeAsync", listTool, StringComparison.Ordinal);
        Assert.Contains("case \"create_sandbox\":", listTool, StringComparison.Ordinal);
        Assert.Contains("case \"exec_command\":", listTool, StringComparison.Ordinal);
        Assert.Contains("case \"destroy_sandbox\":", listTool, StringComparison.Ordinal);
        Assert.Contains("ConfirmOperationAsync(SandboxOperation operation,", consent, StringComparison.Ordinal);
        Assert.Contains("session.Revision", SourceTree.Read(@"src\PodWin.Presentation\AgentSandboxConsent.cs"),
            StringComparison.Ordinal);

        var guide = Flat(Read("docs", "mcp-integration.rst"));
        Assert.Contains("* ``list_sandboxes``", guide, StringComparison.Ordinal);
        Assert.Contains("Create, execute, and destroy each need UI confirmation.", guide, StringComparison.Ordinal);

        var readme = Flat(Read("README.rst"));
        Assert.Contains("You approve each sandbox and every command", readme, StringComparison.Ordinal);
        Assert.DoesNotContain("You confirm every agent request.", readme, StringComparison.Ordinal);

        Assert.Contains(
            "case \"list_sandboxes\":",
            SourceTree.Read(@"src\PodWin.McpServer\SandboxMcpTools.cs"),
            StringComparison.Ordinal);
        Assert.Contains(
            "dialog",
            SourceTree.Read(@"src\PodWin.App\AgentSandboxes\WinUiSandboxConsent.cs"),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AgentSandboxesFigureAltTextMatchesTheCurrentImage()
    {
        var guide = Read("docs", "user-guide.rst");
        var alt = Regex.Match(guide, @"\.\. figure:: images/synthetic/agentsandboxes-light\.png\s+:alt: (?<alt>[^\r\n]+)")
            .Groups["alt"].Value;

        Assert.NotEmpty(alt);
        foreach (var shown in new[]
                 { "Local agents, sandboxes, and MCP.", "Owned sandboxes", "Kill Switch: Stops now. Keeps data.", "Running", "Stopped" })
            Assert.Contains(shown, alt, StringComparison.Ordinal);
        foreach (var gone in new[] { "Preview scope", "Supported scope", "NativeSmoke", "fake only", "UI smoke", "No agent sandboxes are active" })
            Assert.DoesNotContain(gone, guide, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Destroy and Reclaim storage are unavailable",
            guide,
            StringComparison.Ordinal);
    }

    // The pictures show the listing scenario: a snapshot caption reads "N of N" (the count of what is shown, and of what is
    // there), and the Environment page has one Runtime versions card.
    [Fact]
    public void VolumesNetworksAndEnvironmentFigureAltTextsSayWhatTheirPicturesShow()
    {
        var guide = Read("docs", "user-guide.rst");
        string Alt(string picture) =>
            Regex.Match(guide, @"\.\. figure:: images/synthetic/" + picture + @"\s+:alt: (?<alt>[^\r\n]+)").Groups["alt"].Value;

        var volumes = PodWin.App.NativeSmokeRuntime.ListingVolumeNames.Count;
        Assert.Contains($"Snapshot · {volumes} of {volumes} volumes", Alt("volumes-light.png"), StringComparison.Ordinal);
        var networks = PodWin.App.NativeSmokeRuntime.ListingNetworkNames.Count;
        Assert.Contains($"Snapshot · {networks} of {networks} networks", Alt("networks-light.png"), StringComparison.Ordinal);
        var environment = Alt("environment-light.png");
        Assert.Contains("a Runtime versions card", environment, StringComparison.Ordinal);
        Assert.DoesNotContain("Runtime versions cards", environment, StringComparison.Ordinal);
    }

    [Fact]
    public void NoDocOrStringClaimsNoBuildCanProveRunning()
    {
        var combined = Flat(string.Join('\n',
            Read("docs", "user-guide.rst"),
            Read("docs", "troubleshooting.rst"),
            LocalizationTests.English.GetString("ImagePullUnavailable"),
            LocalizationTests.English.GetString("NetworksOwnerRequired")));

        Assert.DoesNotContain("no current build", combined);
        Assert.DoesNotContain("cannot yet prove", combined);
        Assert.DoesNotContain("not an enabled pull feature", combined);
        Assert.Contains("only after a check that you confirmed", combined);
    }

    [Fact]
    public void GuidePinsAgreeAndArchitectureNoLongerAwaitsSdkOwnership()
    {
        var guide = Read("docs", "user-guide.rst");
        var pins = Regex.Matches(guide + Read("docs", "troubleshooting.rst"), @"\b[0-9a-f]{40}\b")
            .Select(match => match.Value).Distinct().ToArray();

        Assert.Empty(pins);
        Assert.DoesNotContain("github.com/swigerb/PodWin/tree/", guide + Read("docs", "troubleshooting.rst"));
        Assert.DoesNotContain("requires owner verification", Read("docs", "troubleshooting.rst"),
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("must be revised when SDK ownership actually ships", Read("docs", "runtime-architecture.rst"));
        Assert.Contains("\nLimits\n------\n", guide);
    }

    [Fact]
    public void GuideDescribesShippedSelectionRetentionSettingsCardsAndCloseDialog()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));

        Assert.DoesNotContain("Refresh and connection changes clear selection", guide);
        Assert.Contains("A successful refresh keeps unchanged rows selected", guide);
        foreach (var key in new[]
        {
            "SettingsAppearanceHeader.Text", "SettingsDistributionDetailsTitle.Text", "SettingsSandboxDetailsTitle.Text",
            "AgentSandboxSettingsCpuHeader.Text", "AgentSandboxSettingsMemoryHeader.Text",
            "SettingsPrivacyDetailsTitle.Text", "SettingsAboutDetailsTitle.Text", "ShellSessionFlyoutHeading.Text"
        })
        {
            var label = LocalizationTests.English.GetString(key);
            Assert.False(string.IsNullOrEmpty(label), key);
            Assert.Contains($"**{label}**", guide);
        }
        foreach (var key in new[] { "OwnedSessionUnknownExitTitle", "OwnedSessionExitConfirm" })
            Assert.Contains($"**{LocalizationTests.English.GetString(key)}**", troubleshooting);
    }

    [Fact]
    public void CharacterCountSummaryMutantsAreRejected()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        AssertStoreListingLimits(raw);
        var summary = HeadingSection(raw, "## Character count summary");
        Assert.Equal(
            [
                "Short description",
                "Description",
                "Product features",
                "Keywords",
                "What's new",
                "Website",
                "Support email",
                "Privacy policy URL",
                "Restricted capability justification (runFullTrust)",
                "Certification notes"
            ],
            CharacterCountSummaryLabels(summary));
        Assert.Contains(
            "| Certification notes | 3987 | PodWin ceiling 4,000; no verified Partner Center limit |",
            summary,
            StringComparison.Ordinal);

        AssertSummaryMutationRejected(
            "extra summary row",
            raw.Replace(
                "| Certification notes | 3987 | PodWin ceiling 4,000; no verified Partner Center limit |",
                "| Certification notes | 3987 | PodWin ceiling 4,000; no verified Partner Center limit |\n| Extra summary row | 1 | 1 allowed |",
                StringComparison.Ordinal));
        AssertSummaryMutationRejected(
            "renamed summary label",
            raw.Replace(
                "| Certification notes | 3987 | PodWin ceiling 4,000; no verified Partner Center limit |",
                "| Certification summary | 3987 | PodWin ceiling 4,000; no verified Partner Center limit |",
                StringComparison.Ordinal));
        AssertSummaryMutationRejected(
            "certification limit cell changed",
            raw.Replace(
                "| Certification notes | 3987 | PodWin ceiling 4,000; no verified Partner Center limit |",
                "| Certification notes | 3987 | 10,000 characters |",
                StringComparison.Ordinal));
    }

    [Fact]
    public void StoreListingPasteReadyBlocksMeetPartnerCenterLimits()
    {
        AssertStoreListingLimits(Read("docs", "distribution", "store-listing.md"));
    }

    [Fact]
    public void StoreListingPasteReadyContentMatchesStoreBuild()
    {
        AssertStoreListingContent(Read("docs", "distribution", "store-listing.md"));
    }

    [Fact]
    public void OneSixReleaseNotesNameTheCancelButtonForDialogFocus()
    {
        var notes = Read("release-notes", "1.6.0.md").Replace("\r\n", "\n");
        Assert.Contains(
            "Consent dialogs stop trying to move focus to Cancel three seconds after Cancel first receives focus",
            notes, StringComparison.Ordinal);
        Assert.Contains(
            "now open with keyboard focus on Cancel, the safe default, instead of sometimes landing on the scrollable dialog text (#305, #317)",
            notes, StringComparison.Ordinal);
        Assert.DoesNotContain("focus on Close", notes, StringComparison.Ordinal);
        Assert.DoesNotContain("focus to Close", notes, StringComparison.Ordinal);
    }

    [Fact]
    public void OneSixReleaseNotesDescribeRunArgumentLineBoundaries()
    {
        var notes = Read("release-notes", "1.6.0.md").Replace("\r\n", "\n");
        Assert.Contains("a blank line is rejected with an error before Review", notes, StringComparison.Ordinal);
    }

    [Fact]
    public void LocalizedStoreSubmissionsMatchCanonicalStoreFacts()
    {
        var canonical = Read("docs", "distribution", "store-listing.md");
        var english = Read("store-submission", "en-US.md");

        Assert.Equal(
            FirstTextBlock(canonical, "### Short description"),
            FirstTextBlock(english, "## Short description"));
        Assert.Equal(
            FirstTextBlock(canonical, "### Description"),
            FirstTextBlock(english, "## Description"));
        Assert.Equal(
            TextLines(FirstTextBlock(canonical, "### Product features")),
            TextLines(FirstTextBlock(english, "## Feature bullets")));
        Assert.Equal(
            FirstTextBlock(canonical, "### What's new"),
            FirstTextBlock(english, "## What's new"));

        foreach (var locale in new[] { "en-US", "es-ES", "de-DE", "fr-FR", "ja-JP" })
        {
            var listing = Read("store-submission", $"{locale}.md");
            var description = FirstTextBlock(listing, "## Description");
            var whatsNew = FirstTextBlock(listing, "## What's new");

            AssertNoRetiredChannelNames(whatsNew, $"{locale}.md What's new");
            AssertNoRetiredChannelNames(description, $"{locale}.md Description");
            Assert.False(string.IsNullOrWhiteSpace(whatsNew),
                $"{locale}.md What's new must not be empty.");
            Assert.True(whatsNew.Length <= 1500,
                $"{locale}.md What's new exceeds 1,500 characters.");
            foreach (var fact in new[] { "x64", "Arm64", "24H2", "26100", "3.0.3", "3.0.4", "3.0.5" })
            {
                Assert.Contains(fact, description);
            }

            Assert.DoesNotContain("22H2", listing, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("x64-only", listing, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("x64 only", listing, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Direct-only", listing, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Direct x64 build", listing, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Direct-x64", listing, StringComparison.OrdinalIgnoreCase);
            foreach (var unsupported in new[]
                     {
                         "full support", "fully supported", "compatibilidad completa",
                         "compatibilidad limitada", "prise en charge complète",
                         "prise en charge limitée", "vollständig unterstützt",
                         "vollständige Unterstützung", "完全サポート", "完全サポートです",
                         "限定的にサポート"
                     })
            {
                Assert.DoesNotContain(unsupported, listing, StringComparison.OrdinalIgnoreCase);
            }
        }

        var project = Read("src", "PodWin.App", "PodWin.App.csproj");
        Assert.Contains("win-x64", project, StringComparison.Ordinal);
        Assert.Contains("win-arm64", project, StringComparison.Ordinal);
        Assert.Contains("10.0.26100.0", project, StringComparison.Ordinal);
    }

    // Each language states these facts in this order: WSL is separate, networking is off, every sandbox and command is
    // approved, an agent request is not consent, agent access is off by default, isolation is unverified, disks stay
    // after uninstall or Reset, no telemetry, reading only when asked or while live usage is on, not a Docker client.
    private static readonly (string Locale, string RequirementsHeading, string[] Facts)[] storeSafetyFacts =
    [
        ("en-US", "SYSTEM REQUIREMENTS",
        [
            "WSL comes from Microsoft and is installed separately.",
            "with networking turned off", "You approve every sandbox and every command",
            "never counts as your consent", "Agent access is off by default",
            "Sandbox isolation has not been independently verified.",
            "stay on your PC if you uninstall or reset PodWin", "sends no telemetry",
            "reads your containers only when you ask, or while you keep live usage on",
            "PodWin is not a Docker client. It does not support the Docker API or Kubernetes."
        ]),
        ("de-DE", "SYSTEMANFORDERUNGEN",
        [
            "WSL stammt von Microsoft und wird separat installiert.",
            "mit deaktiviertem Netzwerk", "Sie genehmigen jede Sandbox und jeden Befehl",
            "gilt nie als Ihre Zustimmung", "Der Agentenzugriff ist standardmäßig ausgeschaltet",
            "Die Isolation der Sandboxes wurde nicht unabhängig geprüft.",
            "bleiben auf Ihrem PC, wenn Sie PodWin deinstallieren oder zurücksetzen", "sendet keine Telemetrie",
            "liest Ihre Container nur, wenn Sie es verlangen, oder solange Sie die Live-Nutzung eingeschaltet lassen",
            "PodWin ist kein Docker-Client. Die Docker-API und Kubernetes werden nicht unterstützt."
        ]),
        ("es-ES", "REQUISITOS DEL SISTEMA",
        [
            "WSL es de Microsoft y se instala por separado.",
            "con la red desactivada", "Usted aprueba cada espacio aislado y cada comando",
            "nunca cuenta como su consentimiento",
            "El acceso de los agentes está desactivado de forma predeterminada",
            "El aislamiento de estos espacios no se ha verificado de forma independiente.",
            "permanecen en su equipo si desinstala o restablece PodWin", "no envía telemetría",
            "solo lee sus contenedores cuando usted lo pide o mientras mantenga activado el uso en vivo",
            "PodWin no es un cliente de Docker. No es compatible con la API de Docker ni con Kubernetes."
        ]),
        ("fr-FR", "CONFIGURATION SYSTÈME REQUISE",
        [
            "WSL est fourni par Microsoft et s’installe séparément.",
            "dont le réseau est désactivé", "Vous approuvez chaque bac à sable et chaque commande",
            "ne vaut jamais consentement de votre part", "L’accès des agents est désactivé par défaut",
            "L’isolement des bacs à sable n’a pas été vérifié de manière indépendante.",
            "restent sur votre PC si vous désinstallez ou réinitialisez PodWin", "n’envoie aucune télémétrie",
            "ne lit vos conteneurs que lorsque vous le demandez ou tant que vous gardez l’utilisation en temps réel activée",
            "PodWin n’est pas un client Docker. Il ne prend en charge ni l’API Docker ni Kubernetes."
        ]),
        ("ja-JP", "システム要件",
        [
            "WSLはMicrosoftが提供しており、別途インストールが必要です。",
            "ネットワークを無効にした独立したLinuxコンテナー",
            "サンドボックスの作成もコマンドの実行も、毎回ユーザーが承認します",
            "ユーザーの同意とみなされることはありません", "エージェントのアクセスは既定でオフです",
            "サンドボックスの分離は、独立した検証を受けていません。",
            "アンインストールまたはリセットしても、セッションとサンドボックスのディスクはPCに残ります",
            "テレメトリを送信せず",
            "コンテナーを読み取るのは、ユーザーが依頼したときと、ライブ使用状況をオンにしている間だけです",
            "PodWinはDockerクライアントではありません。Docker APIとKubernetesには対応していません。"
        ]),
    ];

    // PodWin reads on a timer while live usage is on, so no listing may promise that nothing runs in the background.
    // The owner's original copy at the end of store-listing.md is history, and says so.
    [Fact]
    public void StoreTextNoLongerPromisesThatNothingRunsInTheBackground()
    {
        var retired = new (string Locale, string[] Phrases)[]
        {
            ("en-US", ["in the background", "background polling"]),
            ("de-DE", ["im Hintergrund"]),
            ("es-ES", ["en segundo plano"]),
            ("fr-FR", ["en arrière-plan"]),
            ("ja-JP", ["バックグラウンド"]),
        };
        foreach (var (locale, phrases) in retired)
        {
            var listing = Read("store-submission", $"{locale}.md");
            foreach (var phrase in phrases)
                Assert.DoesNotContain(phrase, listing, StringComparison.OrdinalIgnoreCase);
        }

        var canonical = Read("docs", "distribution", "store-listing.md");
        var history = canonical.IndexOf("## Owner's original copy (for reference)", StringComparison.Ordinal);
        Assert.True(history > 0, "The owner's original copy section moved.");
        foreach (var phrase in retired[0].Phrases)
            Assert.DoesNotContain(phrase, canonical[..history], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StoreDescriptionsLeadWithThePurposeAndEndWithRequirements()
    {
        foreach (var (locale, requirementsHeading, _) in storeSafetyFacts)
            AssertStoreDescriptionShape(StoreDescription(locale), requirementsHeading, locale);
    }

    [Fact]
    public void StoreListingsKeepTheSameFactsAndStructureInEveryLanguage()
    {
        var outline = Outline(StoreDescription("en-US"));
        foreach (var (locale, _, facts) in storeSafetyFacts)
        {
            var description = StoreDescription(locale);
            foreach (var fact in facts)
                Assert.True(description.Contains(fact, StringComparison.Ordinal), $"{locale}: missing '{fact}'.");
            // Only the disclaimer above names Docker. Anywhere else would read as a compatibility claim.
            Assert.Equal(2, Regex.Count(Read("store-submission", $"{locale}.md"), "Docker"));
            // The same paragraphs and bullets in the same places, so a translation can't fall behind the English text.
            Assert.Equal(outline, Outline(description));

            var features = TextLines(FirstTextBlock(Read("store-submission", $"{locale}.md"), "## Feature bullets"));
            // tools\New-StoreListingImport.ps1 requires exactly 20.
            Assert.Equal(20, features.Count);
            foreach (var feature in features)
                Assert.True(feature.Length <= 100, $"{locale}: keep features to a few words: {feature}");
        }
    }

    [Fact]
    public void ScreenshotCaptionsNameTheKillSwitchButtonAsTheAppDoes()
    {
        foreach (var (locale, _, _) in storeSafetyFacts)
        {
            var label = XDocument.Parse(Read("src", "PodWin.App", "Strings", locale, "Resources.resw"))
                .Descendants("data").Single(data => data.Attribute("name")?.Value == "AgentSandboxKillLabel.Text")
                .Element("value")!.Value;
            var caption = Read("store-submission", "screenshot-captions", $"{locale}.txt").TrimEnd().Split('\n')[^1];
            Assert.True(caption.Replace('’', '\'').Contains(label.Replace('’', '\''), StringComparison.Ordinal),
                $"{locale}: '{caption}' doesn't name '{label}'.");
        }
    }

    [Fact]
    public void StoreDescriptionShapeRejectsRequirementsFirstAndInternalDetail()
    {
        const string heading = "SYSTEM REQUIREMENTS";
        const string dependency = " WSL comes from Microsoft and is installed separately.";
        var description = StoreDescription("en-US");
        AssertStoreDescriptionShape(description, heading, "en-US");

        foreach (var (name, mutant) in new[]
                 {
                     ("requirements first",
                         "Requirements: Windows 11 24H2 (build 26100) or later.\n\n" + description),
                     ("opening without the WSL dependency",
                         "PodWin is a free, native Windows 11 app for Linux containers.\n\n" + description),
                     ("version rules in the opening",
                         description.Replace(dependency, dependency + " Tested with 3.0.3 and 3.0.4.",
                             StringComparison.Ordinal)),
                     ("requirements before the features",
                         description.Replace("RUN AND MANAGE CONTAINERS", "WINDOWS 11 24H2",
                             StringComparison.Ordinal)),
                     ("internal terms",
                         description.Replace("Run with ports", "Run with loopback ports", StringComparison.Ordinal)),
                     ("a tested version that reads as a ceiling", description + " Tested with 3.1.0."),
                     ("the WSL version that some features need left out",
                         description.Replace(" Some features need WSL 3.1.0 or later.", "", StringComparison.Ordinal)),
                     ("bullets merged into a wall of text",
                         description.Replace("\n• ", " ", StringComparison.Ordinal)),
                 })
        {
            Assert.NotEqual(description, mutant);
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertStoreDescriptionShape(mutant, heading, name));
        }
    }

    private static void AssertStoreDescriptionShape(string description, string requirementsHeading, string name)
    {
        var opening = description.Split("\n\n", 2)[0];
        Assert.StartsWith("PodWin", opening, StringComparison.Ordinal);
        // Store policy 10.2.4: disclose the separately installed dependency at the beginning of the description.
        Assert.Contains("WSL", opening, StringComparison.Ordinal);
        // The Store can show up to 500 characters of this paragraph on its own.
        Assert.True(opening.Length <= 500, $"{name}: the opening has {opening.Length} characters.");
        Assert.DoesNotMatch(@"\d+\.\d", opening);

        var requirements = description.IndexOf($"\n{requirementsHeading}\n", StringComparison.Ordinal);
        Assert.True(requirements > description.Length / 2, $"{name}: put '{requirementsHeading}' near the end.");
        Assert.True(description.Length - requirements <= 450, $"{name}: keep the requirements to a few lines.");
        foreach (var fact in new[] { "24H2", "26100", "Arm64", "3.0.3", "3.0.5" })
        {
            Assert.True(description.IndexOf(fact, StringComparison.OrdinalIgnoreCase) > requirements,
                $"{name}: '{fact}' belongs under '{requirementsHeading}'.");
        }

        // Networks, volumes and restart policies are off below WSL 3.1.0, and "wsl --update" can bring an older one, so the
        // requirements say it once, as a minimum. Anywhere else the newest tested version reads like a ceiling, and PodWin never
        // blocks newer versions.
        var minimum = Assert.Single(someFeaturesNeed, sentence => description.Contains(sentence, StringComparison.Ordinal));
        Assert.True(description.IndexOf(minimum, StringComparison.Ordinal) > requirements,
            $"{name}: '{minimum}' belongs under '{requirementsHeading}'.");
        Assert.DoesNotContain("3.1.0", description.Replace(minimum, "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\b(?:SDK|CLI|VHDX|OCI|HRESULT)\b|loopback|sidecar|PodWin-owned|malformed", description);
        foreach (var line in description.Split('\n'))
            Assert.True(line.Length <= 300, $"{name}: split this paragraph: {line}");
    }

    private static readonly string[] someFeaturesNeed =
    [
        "Some features need WSL 3.1.0 or later.",
        "Einige Funktionen erfordern WSL 3.1.0 oder neuer.",
        "Algunas funciones requieren WSL 3.1.0 o posterior.",
        "Certaines fonctionnalités nécessitent WSL 3.1.0 ou version ultérieure.",
        "一部の機能にはWSL 3.1.0以降が必要です。",
    ];

    private static string StoreDescription(string locale) =>
        FirstTextBlock(Read("store-submission", $"{locale}.md"), "## Description");

    private static string Outline(string description) => string.Concat(description.Split('\n').Select(line =>
        line.Length == 0 ? '_' : line.StartsWith("• ", StringComparison.Ordinal) ? '*' : 'P'));

    // The README and the listing each name one WSL version: the first that enables every general feature on every
    // reviewed Windows build. They also name the two older versions that still work with limits.
    private static void AssertWslVersionMatchesTheCode(string text)
    {
        var match = Regex.Match(text, @"WSL (?<minor>\d+\.\d+)\.(?<patch>\d+) or later");
        Assert.True(match.Success, "Name the version as 'WSL x.y.z or later'.");
        var minor = match.Groups["minor"].Value;
        var patch = int.Parse(match.Groups["patch"].Value, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var build in new[] { 26100, 26200, 26300, 28000 })
        {
            foreach (var operation in new[]
                     {
                         RuntimeOperation.Inventory, RuntimeOperation.Logs, RuntimeOperation.PullImage,
                         RuntimeOperation.ContainerCreateStartStopDelete, RuntimeOperation.ImageRemove,
                         RuntimeOperation.NetworkRemove, RuntimeOperation.VolumeRemove,
                         RuntimeOperation.SandboxStreamProcess
                     })
                Assert.True(Available($"{minor}.{patch}", build, operation), $"{operation} on build {build}");
            Assert.False(Available($"{minor}.{patch - 1}", build, RuntimeOperation.SandboxStreamProcess));
        }

        Assert.Contains("WSL 3.0.3 and 3.0.4", text, StringComparison.Ordinal);
        Assert.True(Available("3.0.3", 26100, RuntimeOperation.Inventory));
        Assert.False(Available("3.0.2", 26100, RuntimeOperation.Inventory));

        static bool Available(string version, int build, RuntimeOperation operation) =>
            RuntimeCapabilities.Evaluate(new RuntimeCapabilityContext(
                version, version, WslcSdk.PackageVersion, build, RuntimeArchitecture.X64, RuntimeChannel.Store), operation).IsAvailable;
    }

    [Fact]
    public void TroubleshootingSeparatesOffAndOnByPolicyForStoreStartup()
    {
        const string onByPolicy =
            "On by policy. An administrator policy can start PodWin when you sign in. " +
            "You can ask Windows to turn it off; if the policy requires it, Windows keeps it on " +
            "and PodWin shows what Windows reports.";
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));

        Assert.Equal(
            onByPolicy,
            LocalizationTests.English.GetString("LaunchAtSignInStatusEnabledByPolicy"));
        Assert.Contains(
            "* **Off by policy.** Windows reports that an administrator policy, or this device, " +
            "does not allow PodWin to start at sign-in.",
            troubleshooting);
        Assert.Contains(
            "* **On by policy.** An administrator policy can start PodWin when you sign in. " +
            "You can ask Windows to turn it off; if the policy requires it, Windows keeps it on " +
            "and PodWin shows what Windows reports.",
            troubleshooting);
        Assert.DoesNotContain("PodWin offers no override", troubleshooting);
    }

    [Fact]
    public void StoreDistributionDocsPinTheDualArchitectureBundleAndArm64RuntimeGate()
    {
        var runbook = Flat(Read("docs", "distribution", "store-submission-runbook.rst"));
        var development = Flat(Read("docs", "development.rst"));
        var ciCost = Flat(Read("docs", "ci-cost.rst"));
        var installer = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));

        Assert.Contains(
            "``build-and-test.yml`` builds unsigned x64 and ARM64 packages, gates each one, bundles them",
            runbook);
        Assert.Contains(
            "Both Store payload jobs build and gate their architecture, and the bundle job downloads and bundles the gated x64 and ARM64 packages.",
            ciCost);
        Assert.Contains(
            "restores/builds unsigned Store packages for both architectures. Both payloads are gated and combined with MakeAppx",
            development);
        Assert.Contains("The Store bundle contains x64 and ARM64 packages.", installer);
        Assert.Contains("Native ARM64 install and launch evidence is recorded in #75", ciCost);
        Assert.Contains("Store packaged SDK activation and PodWin-owned sessions are qualified", development);
        Assert.Contains(
            "Windows 11 24H2, 25H2 or 26H2 (builds 26100, 26200 or 26300), x64 with WSLc 3.0.5",
            development);
        Assert.Contains(
            "owned-session, image-pull and agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later",
            development);
        Assert.Contains(
            "On build 26300 and later, installed runtimes 3.0.3 or later work for those routes",
            development);
        Assert.Contains("Hands-on verification covers x64", development);
        Assert.Contains("Native ARM64 install and launch", development);
    }

    [Fact]
    public void StoreListingKeepsRepositoryVisibilityAsAnOwnerReviewedStep()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        var checklist = Flat(HeadingSection(raw, "## Owner checklist before submitting"));

        Assert.Contains("After the repository is public", checklist,
            StringComparison.Ordinal);
        Assert.DoesNotContain("`PODWIN_CI_RUNNER` repository variable", checklist,
            StringComparison.Ordinal);
        Assert.DoesNotContain("private self-hosted runner", checklist,
            StringComparison.Ordinal);
        Assert.Contains("approved open-source wording only", checklist,
            StringComparison.Ordinal);
        Assert.Contains("legal review", checklist,
            StringComparison.Ordinal);
        Assert.DoesNotContain("**BLOCKING:** Complete the runner", checklist,
            StringComparison.Ordinal);
        Assert.DoesNotContain("before changing repository visibility", checklist,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StoreListingPublishesRetainedDataRemovalStepsBeforeSubmission()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        var checklist = Flat(HeadingSection(raw, "## Owner checklist before submitting"));

        Assert.Contains(
            "**BLOCKING:** Merge the `swigerb/podwin.app` pull request that updates",
            checklist, StringComparison.Ordinal);
        Assert.Contains("https://podwin.app/privacy", checklist,
            StringComparison.Ordinal);
        Assert.Contains("publishes the retained-data removal steps", checklist,
            StringComparison.Ordinal);
        Assert.Contains("verify both pages are live", checklist,
            StringComparison.Ordinal);
        Assert.Contains("The owner approved shipping the x64 and Arm64 packages on November 25", checklist,
            StringComparison.Ordinal);
        Assert.Contains("Arm64 runs natively; hands-on verification covers one Arm64 device", checklist,
            StringComparison.Ordinal);
        Assert.Contains("Do not advertise Arm64 verification beyond it", checklist,
            StringComparison.Ordinal);
        Assert.DoesNotContain("**OWNER DECISION:**", checklist,
            StringComparison.Ordinal);
        Assert.Contains("Set Pricing to Free", checklist,
            StringComparison.Ordinal);
        Assert.Contains("Complete the live IARC questionnaire", checklist,
            StringComparison.Ordinal);
        Assert.Contains("Paste the restricted-capability justification for `runFullTrust`",
            checklist, StringComparison.Ordinal);
        Assert.Contains("Paste the Notes for certification in full", checklist,
            StringComparison.Ordinal);
        Assert.Contains("Run WACK on the final x64 and ARM64 MSIX packages", checklist,
            StringComparison.Ordinal);
        Assert.Contains("ARM64 package's static tests run on an x64 VM", checklist,
            StringComparison.Ordinal);
        Assert.Contains("After uploading `PodWin.msixupload`", checklist,
            StringComparison.Ordinal);
        Assert.Contains("SHA-256", checklist,
            StringComparison.Ordinal);
        Assert.Contains("The owner clicks Submit", checklist,
            StringComparison.Ordinal);
        Assert.Contains("The built-in User Guide and the PodWin website explain how to remove them.",
            Flat(FirstTextBlock(raw, "### Description")), StringComparison.Ordinal);
    }

    [Fact]
    public void StoreListingScreenshotPlanUsesNativeSmokeFictionalData()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        var plan = Flat(HeadingSection(raw, "## Screenshot and asset plan"));

        Assert.Contains("fake-runtime NativeSmoke build", plan, StringComparison.Ordinal);
        // The pictures are 1366 × 768, the size that the capture tool makes with -Store, and no other size is promised.
        Assert.Contains("1366 × 768 PNG", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("1920 × 1080 PNG", plan, StringComparison.Ordinal);
        Assert.Contains("are made up; do not present them as a real WSLc session", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("UI smoke", plan, StringComparison.Ordinal);
        Assert.Contains("real-WSLc Store-build captures", plan, StringComparison.Ordinal);
        Assert.Contains("follow-up after the first submission", plan, StringComparison.Ordinal);
        AssertOrdered(
            plan,
            "containers-light.png",
            "pull-image-light.png",
            "run-container-light.png",
            "live-usage-dark.png",
            "networks-light.png",
            "agentsandboxes-dark.png");
        Assert.Contains("Do not show personal names", plan, StringComparison.Ordinal);
    }

    [Fact]
    public void StoreListingJustifiesEveryDeclaredRestrictedCapability()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        XNamespace restricted = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";
        var declared = XDocument.Parse(Read("src", "PodWin.App", "Package.appxmanifest"))
            .Descendants(restricted + "Capability")
            .Select(element => (string)element.Attribute("Name")!)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var justified = Regex.Matches(raw,
                @"(?m)^### Restricted capability justification \(([^)]+)\)$")
            .Select(match => match.Groups[1].Value)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(declared, justified);
        Assert.NotEmpty(declared);
        foreach (var capability in declared)
        {
            var justification = FirstTextBlock(raw,
                $"### Restricted capability justification ({capability})");
            Assert.False(string.IsNullOrWhiteSpace(justification), capability);
            Assert.DoesNotMatch(@"https?://|www\.", justification);
            Assert.Contains("No elevation", justification, StringComparison.Ordinal);
        }

        var runFullTrust = FirstTextBlock(raw,
            "### Restricted capability justification (runFullTrust)");
        Assert.Contains("desktop (Win32) app", runFullTrust, StringComparison.Ordinal);
        Assert.Contains("Microsoft wslc CLI", runFullTrust, StringComparison.Ordinal);
        Assert.Contains("WSLc SDK", runFullTrust, StringComparison.Ordinal);
        Assert.Contains("local container sessions", runFullTrust, StringComparison.Ordinal);
        Assert.Contains("second full-trust executable, PodWin.McpServer.exe",
            runFullTrust, StringComparison.Ordinal);
        Assert.Contains("podwin-mcp.exe execution alias", runFullTrust, StringComparison.Ordinal);
        Assert.Contains("user's MCP client launches that sidecar", runFullTrust,
            StringComparison.Ordinal);
        Assert.Contains("current-user local named pipe", runFullTrust, StringComparison.Ordinal);
        Assert.Contains("No elevation is requested for normal use", runFullTrust,
            StringComparison.Ordinal);
        Assert.Contains("must match PodWin's Windows account and elevation", runFullTrust,
            StringComparison.Ordinal);
        Assert.Contains("mismatch is refused before MCP data is sent", runFullTrust,
            StringComparison.Ordinal);
        Assert.DoesNotContain("host the local MCP sidecar", runFullTrust, StringComparison.Ordinal);
    }

    [Fact]
    public void StoreListingCertificationNotesMatchTheUi()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        var notes = FirstTextBlock(raw, "### Notes for certification");
        AssertStoreListingCertificationNotes(raw);
        var resources = XDocument.Parse(
                Read("src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!,
                element => (string)element.Element("value")!);

        Assert.Contains(resources["PrerequisiteCheckAgain.Content"], notes, StringComparison.Ordinal);
        Assert.DoesNotContain("Recheck", notes, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(resources["AgentSandboxesNavigation.Content"], notes, StringComparison.Ordinal);
        Assert.Contains("top-level Agent Sandboxes page (Ctrl+6)", notes, StringComparison.Ordinal);
        Assert.DoesNotContain("in Settings on the Agent", notes, StringComparison.OrdinalIgnoreCase);
        var enableAction = resources["AgentSandboxesEnable.Content"];
        var enableTitle = resources["AgentSandboxesEnableDialogTitle"];
        var enablePrimary = resources["AgentSandboxesEnableDialogPrimary"];
        Assert.Contains(
            $"select {enableAction}. PodWin then asks \"{enableTitle}\" and requires \"{enablePrimary}\".",
            notes, StringComparison.Ordinal);
        Assert.True(notes.IndexOf(enableAction, StringComparison.Ordinal) <
                    notes.IndexOf(enableTitle, StringComparison.Ordinal));
        Assert.True(notes.IndexOf(enableTitle, StringComparison.Ordinal) <
                    notes.IndexOf(enablePrimary, StringComparison.Ordinal));
        Assert.Contains("Enablement applies only to that launch", notes, StringComparison.Ordinal);
        Assert.Contains(resources["AgentSandboxesCopyJson.Content"], notes, StringComparison.Ordinal);
        Assert.Contains("podwin-mcp.exe alias", notes, StringComparison.Ordinal);
        Assert.Contains("Use a stdio MCP client", notes, StringComparison.Ordinal);
        Assert.Contains(
            "Each create, execute, and destroy request still requires fresh, specific confirmation in PodWin.",
            notes, StringComparison.Ordinal);
        var createNote = resources["AgentSandboxAuthorizeCreateNote"]
            .Replace(" {0}", "", StringComparison.Ordinal);
        Assert.Contains($"The create confirmation says, \"{createNote}\"", notes,
            StringComparison.Ordinal);
        var sidecarProgram = Read("src", "PodWin.McpServer", "Program.cs");
        Assert.Contains("Console.OpenStandardInput()", sidecarProgram);
        Assert.Contains("Console.OpenStandardOutput()", sidecarProgram);
        var expectedTools = SandboxToolSchemas.CreateTools().Select(tool => tool.Name).ToArray();
        Assert.Equal(["create_sandbox", "exec_command", "list_sandboxes", "destroy_sandbox"], expectedTools);
        Assert.Contains($"Exercise the {CountWord(expectedTools.Length)} MCP tools.", notes,
            StringComparison.Ordinal);
    }

    [Fact]
    public void StoreListingMutationProbesRejectBadPasteBlocks()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        var shortDescription = FirstTextBlock(raw, "### Short description");
        var description = FirstTextBlock(raw, "### Description");
        var features = FirstTextBlock(raw, "### Product features");
        var certification = FirstTextBlock(raw, "### Notes for certification");
        AssertStoreListingLimits(raw);
        AssertStoreListingContent(raw);

        AssertMutationRejected("URL in short description", raw,
            ReplaceBlock(raw, shortDescription,
                shortDescription.Replace("follow logs,", "follow logs https://x.co,",
                    StringComparison.Ordinal)));
        AssertMutationRejected("URL in feature bullet", raw,
            ReplaceBlock(raw, features,
                features.Replace("Built-in User Guide that works offline",
                    "Built-in User Guide at https://example.invalid",
                    StringComparison.Ordinal)));

        // Equal-length edits, so the content checks have to reject them and not the character counts.
        foreach (var (name, original, flipped) in new[]
                 {
                     ("flipped Docker disclaimer", "is not a Docker client", "is now a Docker client"),
                     ("agent access on by default", "access is off by default", "access is on  by default"),
                     ("agent request treated as consent", "never counts as your consent",
                         "often counts as your consent"),
                     ("unapproved commands", "every sandbox and every command", "every sandbox but never command"),
                     ("sandbox networking on", "with networking turned off", "with networking turned on "),
                     ("PodWin deletes retained data", "stay on your PC if", "go from your PC if"),
                     ("website removal steps omitted", "the PodWin website explain", "no external source explain"),
                 })
        {
            Assert.Equal(original.Length, flipped.Length);
            AssertMutationRejected(name, raw, ReplaceBlock(raw, description,
                description.Replace(original, flipped, StringComparison.Ordinal)));
        }

        AssertMutationRejected("Docker replacement feature", raw,
            ReplaceBlock(raw, features,
                features + "\nUse PodWin as a Docker replacement"));

        AssertMutationRejected("URL-prefixed description", raw,
            ReplaceBlock(raw, description, "https://example.invalid " + description));
        AssertMutationRejected("email in description", raw,
            ReplaceBlock(raw, description,
                description + "\nContact broken@example.invalid"));
        AssertMutationRejected("Compose claim", raw,
            ReplaceBlock(raw, description,
                description + "\nPodWin supports Compose files."));
        AssertMutationRejected("PENDING marker", raw,
            ReplaceBlock(raw, shortDescription,
                shortDescription + "\nPENDING"));
        AssertMutationRejected("mixed-case WinGet in certification notes", raw,
            ReplaceBlock(raw, certification,
                certification + "\nWinGet is not a supported channel."));
        AssertMutationRejected("newer WSLc blocked", raw,
            ReplaceBlock(raw, certification,
                certification.Replace("PodWin does not block newer WSLc versions.",
                    "PodWin blocks newer WSLc versions.", StringComparison.Ordinal)));
        AssertMutationRejected("reviewed build scope changed to later", raw,
            ReplaceBlock(raw, certification,
                certification.Replace(
                    "Windows 11 24H2 (build 26100) or later",
                    "Windows 11 24H2 (build 26400) or later", StringComparison.Ordinal)));
        foreach (var (name, original, flipped) in new[]
                 {
                     ("feature without approval", "approve every command", "approve never command"),
                     ("feature with networking on", "with networking off", "with networking on "),
                 })
        {
            Assert.Equal(original.Length, flipped.Length);
            AssertMutationRejected(name, raw, ReplaceBlock(raw, features,
                features.Replace(original, flipped, StringComparison.Ordinal)));
        }

        var privacy = HeadingSection(raw,
            "## Privacy facts the published policy must match (Store build)");
        const string confirmationFact =
            "Most user-initiated operations that change state are confirmation-gated.";
        var flippedConfirmationFact =
            confirmationFact.Replace("Most", "None", StringComparison.Ordinal);
        Assert.Equal(confirmationFact.Length, flippedConfirmationFact.Length);
        AssertMutationRejected("privacy fact says no state changes are confirmation-gated", raw,
            ReplaceBlock(raw, privacy,
                privacy.Replace(confirmationFact, flippedConfirmationFact,
                    StringComparison.Ordinal)));
    }

    [Fact]
    public void StoreListingPrivacyFactsMatchStoreBuild()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        AssertStoreListingRetentionDisclosure(raw);
        var status = Flat(raw);
        Assert.Contains("Next-release status", raw, StringComparison.Ordinal);
        Assert.Contains("Sections changed after `main` commit `e002479`",
            status, StringComparison.Ordinal);
        Assert.Contains("describe the next release",
            status, StringComparison.Ordinal);
        Assert.Contains("The 1.0.0 submission uses the `e002479` text",
            raw, StringComparison.Ordinal);
        var checklist = Flat(HeadingSection(raw,
            "## Privacy facts the published policy must match (Store build)"));
        Assert.Contains($"schema v{JsonSettingsStore.CurrentSchemaVersion}", checklist);
        Assert.Contains("LocalFolder", checklist);
        Assert.Contains("no telemetry", checklist, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LocalFolder\\logs", checklist, StringComparison.Ordinal);
        Assert.Contains("fixed event names from a closed list", checklist,
            StringComparison.Ordinal);
        Assert.Contains("numeric HRESULTs", checklist, StringComparison.Ordinal);
        Assert.Contains("sandbox", checklist, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("placement", checklist, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("settings-migration", checklist, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("retained-sandbox", checklist, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("explicit user action", checklist, StringComparison.Ordinal);
        Assert.Contains("off by default", checklist, StringComparison.Ordinal);
        Assert.Contains("sidecar under a different Windows account or elevation",
            checklist, StringComparison.Ordinal);
        Assert.Contains("Windows startup-task", checklist, StringComparison.Ordinal);
        Assert.Contains(
            "Store build lets the user ask Windows to turn the setting off; policy may keep it on",
            checklist, StringComparison.Ordinal);
        Assert.Contains("default browser", checklist, StringComparison.Ordinal);
        Assert.Contains("Microsoft Store manages updates", checklist, StringComparison.Ordinal);
        Assert.Contains("no in-app update check", checklist, StringComparison.Ordinal);
        Assert.Contains("reset or uninstall", checklist, StringComparison.Ordinal);
        Assert.Contains("roams with classic roaming profiles", checklist, StringComparison.Ordinal);
        Assert.Contains("ExcludeProfileDirs", checklist, StringComparison.Ordinal);
        Assert.Contains(
            "Most user-initiated operations that change state are confirmation-gated.",
            checklist, StringComparison.Ordinal);
    }

    private static void AssertStoreListingLimits(string raw)
    {
        var shortDescription = FirstTextBlock(raw, "### Short description");
        var description = FirstTextBlock(raw, "### Description");
        var features = TextLines(FirstTextBlock(raw, "### Product features"));
        var keywords = TextLines(FirstTextBlock(raw, "### Keywords"));
        var whatsNew = FirstTextBlock(raw, "### What's new");
        var website = FirstTextBlock(raw, "### Website");
        var support = FirstTextBlock(raw, "### Support contact / email");
        var privacy = FirstTextBlock(raw, "### Privacy policy URL");
        var justification = FirstTextBlock(raw,
            "### Restricted capability justification (runFullTrust)");
        var certification = FirstTextBlock(raw, "### Notes for certification");

        Assert.True(shortDescription.Length <= 270,
            $"Short description has {shortDescription.Length} characters.");
        Assert.True(description.Length <= 10_000,
            $"Description has {description.Length} characters.");
        Assert.True(certification.Length <= 4_000,
            $"Certification notes have {certification.Length} characters.");
        Assert.True(features.Count <= 20,
            $"Product features has {features.Count} entries.");
        foreach (var feature in features)
            Assert.True(feature.Length <= 200,
                $"Product feature exceeds 200 characters: {feature}");

        Assert.True(keywords.Count <= 7,
            $"Keywords has {keywords.Count} entries.");
        foreach (var keyword in keywords)
        {
            Assert.True(keyword.Length <= 40,
                $"Keyword exceeds 40 characters: {keyword}");
        }
        var keywordWordCount = keywords.Sum(keyword =>
            Regex.Count(keyword, @"[\p{L}\p{N}]+"));
        Assert.True(keywordWordCount <= 21,
            $"Keywords contain {keywordWordCount} words.");

        Assert.False(string.IsNullOrWhiteSpace(whatsNew),
            "What's new must not be empty for the 2.0.1 update.");
        Assert.True(whatsNew.Length <= 1500,
            $"What's new exceeds 1,500 characters: {whatsNew.Length}.");
        Assert.Equal("https://podwin.app", website);
        Assert.Equal("support@podwin.app", support);
        Assert.Equal("https://podwin.app/privacy", privacy);

        AssertNoUrl(shortDescription, "short description");
        AssertNoUrl(description, "description");
        foreach (var feature in features)
            AssertNoUrl(feature, "product feature");
        AssertNoUrl(justification, "restricted capability justification");
        AssertNoUrl(certification, "certification notes");

        AssertReportedCount(raw, "### Short description", shortDescription.Length);
        AssertReportedCount(raw, "### Description", description.Length);
        AssertReportedCount(raw, "### What's new", whatsNew.Length);
        AssertNoRetiredChannelNames(description, "Description");
        AssertNoRetiredChannelNames(whatsNew, "What's new");
        AssertNoRetiredChannelNames(certification, "Notes for certification");
        AssertReportedCount(raw, "### Website", website.Length);
        AssertReportedCount(raw, "### Support contact / email", support.Length);
        AssertReportedCount(raw, "### Privacy policy URL", privacy.Length);
        AssertReportedCount(raw,
            "### Restricted capability justification (runFullTrust)", justification.Length);
        AssertReportedCount(raw, "### Notes for certification", certification.Length);
        var featureCharacterCount = features.Sum(feature => feature.Length)
            .ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains(
            $"{features.Count} entries; {featureCharacterCount} characters total without newlines",
            HeadingSection(raw, "### Product features"), StringComparison.Ordinal);
        var featureSection = HeadingSection(raw, "### Product features");
        foreach (var feature in features)
            Assert.Contains($"| {feature} | {feature.Length} |", featureSection,
                StringComparison.Ordinal);
        var keywordSection = HeadingSection(raw, "### Keywords");
        foreach (var keyword in keywords)
            Assert.Contains($"| {keyword} | {keyword.Length} |", keywordSection,
                StringComparison.Ordinal);
        var summary = HeadingSection(raw, "## Character count summary");
        Assert.Contains($"| Short description | {shortDescription.Length} |",
            summary, StringComparison.Ordinal);
        Assert.Contains($"| Description | {description.Length} |",
            summary, StringComparison.Ordinal);
        Assert.Contains(
            $"| Product features | {features.Count} entries; {featureCharacterCount} characters without newlines |",
            summary, StringComparison.Ordinal);
        Assert.Contains(
            $"| Keywords | {keywords.Count} terms; {keywordWordCount} words |",
            summary, StringComparison.Ordinal);
        Assert.Contains($"| What's new | {whatsNew.Length} |",
            summary, StringComparison.Ordinal);
        Assert.Contains($"| Website | {website.Length} |",
            summary, StringComparison.Ordinal);
        Assert.Contains($"| Support email | {support.Length} |",
            summary, StringComparison.Ordinal);
        Assert.Contains($"| Privacy policy URL | {privacy.Length} |",
            summary, StringComparison.Ordinal);
        Assert.Contains(
            $"| Restricted capability justification (runFullTrust) | {justification.Length} |",
            summary, StringComparison.Ordinal);
        Assert.Contains($"| Certification notes | {certification.Length} |",
            summary, StringComparison.Ordinal);
        var summaryLabels = CharacterCountSummaryLabels(summary);
        Assert.Equal(
            [
                "Short description",
                "Description",
                "Product features",
                "Keywords",
                "What's new",
                "Website",
                "Support email",
                "Privacy policy URL",
                "Restricted capability justification (runFullTrust)",
                "Certification notes"
            ],
            summaryLabels);
        Assert.Contains(
            $"| Short description | {shortDescription.Length} | 270 recommended; 1,000 allowed |",
            summary,
            StringComparison.Ordinal);
        Assert.Contains($"| Description | {description.Length} | 10,000 |", summary,
            StringComparison.Ordinal);
        Assert.Contains(
            $"| Product features | {features.Count} entries; {featureCharacterCount} characters without newlines | 20 entries; 200 per entry |",
            summary,
            StringComparison.Ordinal);
        Assert.Contains(
            "| Keywords | 7 terms; 14 words | 7 terms; 40 per term; 21 words |",
            summary,
            StringComparison.Ordinal);
        Assert.Contains(
            "| What's new | 1023 | 1,500 characters |",
            summary,
            StringComparison.Ordinal);
        Assert.Contains("| Website | 18 | Exact field value |", summary,
            StringComparison.Ordinal);
        Assert.Contains("| Support email | 18 | Exact field value |", summary,
            StringComparison.Ordinal);
        Assert.Contains("| Privacy policy URL | 26 | Exact field value |", summary,
            StringComparison.Ordinal);
        Assert.Contains(
            "| Restricted capability justification (runFullTrust) | 533 | Plain text; one per declared restricted capability |",
            summary,
            StringComparison.Ordinal);
        Assert.Contains(
            "| Certification notes | 3987 | PodWin ceiling 4,000; no verified Partner Center limit |",
            summary,
            StringComparison.Ordinal);
        foreach (var duplicateLabel in summaryLabels
                     .GroupBy(label => label, StringComparer.Ordinal)
                     .Where(group => group.Count() != 1)
                     .Select(group => group.Key))
        {
            Assert.Fail($"Character count summary label occurs more than once: {duplicateLabel}");
        }

        foreach (var pasteBlock in new[]
                 {
                     shortDescription, description, FirstTextBlock(raw, "### Product features"),
                     FirstTextBlock(raw, "### Keywords"), whatsNew, website, support, privacy,
                     justification, certification
                 })
            Assert.DoesNotContain("PENDING", pasteBlock, StringComparison.OrdinalIgnoreCase);

        foreach (var noEmail in new[]
                 {
                     shortDescription, description, FirstTextBlock(raw, "### Product features"),
                     justification, certification
                 })
            Assert.DoesNotMatch(@"[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}", noEmail);
    }

    private static void AssertStoreListingContent(string raw)
    {
        var shortDescription = FirstTextBlock(raw, "### Short description");
        var description = FirstTextBlock(raw, "### Description");
        var features = FirstTextBlock(raw, "### Product features");
        var keywords = FirstTextBlock(raw, "### Keywords");
        var certification = FirstTextBlock(raw, "### Notes for certification");
        Assert.Equal(
            ["WSLc", "WSL containers", "container browser", "MCP server",
                "AI agent sandbox", "container logs", "OCI containers"],
            TextLines(keywords));

        AssertStoreDescriptionShape(description, "SYSTEM REQUIREMENTS", "store-listing.md");
        AssertWslVersionMatchesTheCode(description);
        Assert.StartsWith("PodWin is a free, native Windows 11 app", description, StringComparison.Ordinal);
        Assert.Contains("installed separately", description.Split("\n\n", 2)[0], StringComparison.Ordinal);
        Assert.Contains("Requires WSL", shortDescription, StringComparison.Ordinal);
        var nativeArm64 = HostArchitecture.Map(Architecture.Arm64, Architecture.Arm64);
        Assert.Equal(RuntimeArchitecture.Arm64, nativeArm64);
        var armCapabilities = RuntimeCapabilities.Evaluate(new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, nativeArm64, RuntimeChannel.Store));
        Assert.All(armCapabilities, capability =>
            Assert.DoesNotContain("architecture",
                string.Join(" ", capability.UnavailableReasons), StringComparison.OrdinalIgnoreCase));
        var unknownCapabilities = RuntimeCapabilities.Evaluate(new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.Unknown, RuntimeChannel.Store));
        Assert.All(unknownCapabilities, capability => Assert.False(capability.IsAvailable));
        var fieldMap = Flat(HeadingSection(raw, "## Partner Center field map"));
        Assert.Contains(
            "| Package architecture | Exact for the first upload | Native x64 and Arm64 packages |",
            fieldMap, StringComparison.Ordinal);

        var csproj = XDocument.Parse(Read("src", "PodWin.App", "PodWin.App.csproj"));
        var storeFamily = csproj.Descendants()
            .Single(element =>
                element.Name.LocalName == "TargetDeviceFamily" &&
                (string?)element.Attribute("Include") == "Windows.Desktop" &&
                element.Descendants().Any(child =>
                    child.Name.LocalName == "TargetPlatformMinVersion"));
        var minVersion = storeFamily.Descendants()
            .Single(element => element.Name.LocalName == "TargetPlatformMinVersion")
            .Value;
        Assert.Contains(minVersion, raw, StringComparison.Ordinal);
        var minVersionParts = minVersion.Split('.');
        Assert.True(minVersionParts.Length >= 3, $"Unexpected Store MinVersion: {minVersion}");
        Assert.Contains($"(build {minVersionParts[2]}) or later", description, StringComparison.Ordinal);

        Assert.DoesNotContain("http", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("www.", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".com", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".app", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".org", description, StringComparison.OrdinalIgnoreCase);

        var defaultCopy = shortDescription + "\n" + description + "\n" + features + "\n" + keywords;
        Assert.DoesNotContain("Compose", defaultCopy, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("free", shortDescription, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("open-source", defaultCopy, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("open source", defaultCopy, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Apache", defaultCopy, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pending legal/listing review", Flat(HeadingSection(raw, "## Accuracy review")),
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("paste-ready copy omits open-source", Flat(HeadingSection(raw, "## Accuracy review")),
            StringComparison.OrdinalIgnoreCase);
        var originalCopy = HeadingSection(raw, "## Owner's original copy (for reference)");
        Assert.Contains("Free, open-source, native Windows 11 desktop manager",
            originalCopy, StringComparison.Ordinal);
        Assert.Contains("PodWin is an open-source project licensed under Apache 2.0",
            originalCopy, StringComparison.Ordinal);
        Assert.Contains("podwin-mcp.exe", FirstTextBlock(raw, "### Notes for certification"),
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(Ctrl+K)", description, StringComparison.Ordinal);
        Assert.Contains(
            "From Images, run a local image. Review and confirm in the dialog; nothing starts before confirmation, with no elevation.",
            certification,
            StringComparison.Ordinal);
        foreach (var fact in storeSafetyFacts.Single(entry => entry.Locale == "en-US").Facts)
            Assert.Contains(fact, description, StringComparison.Ordinal);
        Assert.Contains("approve every command", features, StringComparison.Ordinal);
        Assert.Contains("in a sandbox with networking off", features, StringComparison.Ordinal);
        Assert.DoesNotContain("internet-enabled", defaultCopy, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("zero telemetry", Flat(raw), StringComparison.OrdinalIgnoreCase);
        // The listing repeats the app's own caveat in plain words. Review both if the app's statement changes.
        Assert.Contains("Isolation has not been independently qualified",
            LocalizationTests.English.GetString("AgentSandboxesCapability"), StringComparison.Ordinal);
        Assert.DoesNotContain("Docker", features, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WinUI 3", defaultCopy, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "| Container logs and Follow | Available on Windows 11 build 26100 or later; newer WSLc versions are not blocked, and a client newer than 3.1.0 or an unreviewed Windows build shows the informational " +
            "notice after successful discovery | Describe following, searching and saving logs |",
            Flat(HeadingSection(raw, "## Accuracy review")), StringComparison.Ordinal);
        Assert.Contains(
            "| Compose files | No top-level destination; not loaded or run | " +
            "State the limitation in About and keep Compose out of paste-ready feature copy |",
            Flat(HeadingSection(raw, "## Accuracy review")), StringComparison.Ordinal);
        Assert.Contains(
            "| Page shortcuts | Ctrl+1 through Ctrl+6 and Ctrl+, are assigned; Ctrl+7 and Ctrl+8 are unassigned | " +
            "Name Ctrl+K only. The shortcut map has the rest |",
            Flat(HeadingSection(raw, "## Accuracy review")), StringComparison.Ordinal);
        Assert.Contains(
            "| Volume inventory and Delete | Reads and Delete use WSLc 3.0.3 or later with Windows 11 24H2 (build 26100) or later | Say " +
            "that unused volumes can be removed. Keep the unavailable operations in the user guide |",
            Flat(HeadingSection(raw, "## Accuracy review")), StringComparison.Ordinal);

        Assert.Contains("consent", Flat(defaultCopy), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("User Guide", Flat(defaultCopy), StringComparison.Ordinal);
        Assert.Contains("support@podwin.app", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("brian@mightybs.com", raw, StringComparison.OrdinalIgnoreCase);

        var emailAddresses = Regex.Matches(raw, @"[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}")
            .Select(match => match.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Assert.Equal(["support@podwin.app"], emailAddresses);
    }

    private static void AssertStoreListingRetentionDisclosure(string raw)
    {
        var description = Flat(FirstTextBlock(raw, "### Description"));
        var privacy = Flat(HeadingSection(raw,
            "## Privacy facts the published policy must match (Store build)"));
        var certification = Flat(FirstTextBlock(raw, "### Notes for certification"));
        var removal = "The removal steps are in the app's User Guide and on the PodWin website";
        var storePaths = new[]
        {
            @"%USERPROFILE%\.podwin\PodWin.Sessions.Store",
            @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store"
        };
        Assert.Contains("Your session and sandbox disks stay on your PC if you uninstall or reset PodWin.",
            description, StringComparison.Ordinal);
        Assert.Contains("The built-in User Guide and the PodWin website explain how to remove them.",
            description, StringComparison.Ordinal);
        foreach (var section in new[] { privacy, certification })
        {
            Assert.Contains("outside the package", section, StringComparison.OrdinalIgnoreCase);
            // Not "never deletes them": Remove retained data deletes one sandbox's disk after its own confirmation.
            Assert.Contains("PodWin never deletes them on its own.", section, StringComparison.Ordinal);
            Assert.DoesNotContain(@"%LOCALAPPDATA%\PodWin.", section, StringComparison.Ordinal);
            Assert.Contains(removal, section, StringComparison.Ordinal);
            Assert.Contains("ownership records", section, StringComparison.Ordinal);
            Assert.Contains("WSLc registration", section, StringComparison.Ordinal);
            foreach (var path in storePaths)
                Assert.Contains(path, section, StringComparison.Ordinal);
        }
        Assert.Contains("session termination and uninstall", privacy, StringComparison.Ordinal);
        Assert.Contains("Store data also survives Reset", privacy, StringComparison.Ordinal);
        Assert.Contains("Agent Sandbox disks and ownership records survive Destroy and uninstall",
            privacy, StringComparison.Ordinal);
        Assert.Contains(
            "Most user-initiated operations that change state are confirmation-gated.",
            privacy, StringComparison.Ordinal);
        Assert.Contains(
            "and survive session termination, uninstall, and Reset. Agent Sandbox disks and ownership records",
            certification, StringComparison.Ordinal);
        Assert.Contains("roams with classic roaming profiles", privacy, StringComparison.Ordinal);
        Assert.Contains("ExcludeProfileDirs", privacy, StringComparison.Ordinal);
        Assert.DoesNotContain("owned-session disk and ownership record survive Destroy", certification,
            StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertStoreListingCertificationNotes(string raw)
    {
        var notes = FirstTextBlock(raw, "### Notes for certification");
        var firstParagraph = notes.Split("\n\n", 2)[0];
        const string scope = $"The x64 and Arm64 packages require Windows 11 24H2 (build 26100) or later. Hands-on verification covers x64 and one Arm64 device (build 28000, WSLc 3.1.0). PodWin requires WSLc 3.0.3 or later. Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0. PodWin does not block newer WSLc versions. After successful discovery, it shows the informational \"Newer than tested\" notice when the WSLc client is newer than 3.1.0 or the Windows build is unreviewed; it never blocks. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown. PodWin-owned sessions, image pull, Run and Agent Sandboxes are SDK-owner routes that require Windows 11 build 26100 or later, and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200. On build 26300 and later, installed runtime 3.0.3 or later is required. The exact SDK package remains pinned to {WslcSdk.PackageVersion}. PodWin never installs WSL or WSLc and never changes Windows features.";
        Assert.Equal(scope, firstParagraph);
        Assert.Contains(
            "On a host without a qualified WSLc runtime, launch PodWin",
            notes, StringComparison.Ordinal);
        Assert.Contains("shows prerequisite guidance", notes, StringComparison.Ordinal);
        Assert.Contains("remains usable", notes, StringComparison.Ordinal);
        Assert.Contains("without crashing", notes, StringComparison.Ordinal);
        Assert.Contains("No runtime setup action is required from the tester",
            notes, StringComparison.Ordinal);
        Assert.DoesNotContain("If WSLc is missing", notes,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("install only 3.0.3", notes,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("update beyond 3.0.5", notes,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("On a qualified host, use session discovery.",
            notes, StringComparison.Ordinal);
        Assert.Contains("No account or login is required", notes, StringComparison.Ordinal);
        Assert.Contains("image inventory and pull consent", notes, StringComparison.Ordinal);
        Assert.Contains(
            "From Images, run a local image. Review and confirm in the dialog; nothing starts before confirmation, with no elevation.",
            notes,
            StringComparison.Ordinal);
        Assert.Contains(
            "Most user-initiated operations that change state ask for confirmation. Kill Switch and Stop sandbox are " +
            "the exceptions: one click stops the exact owned sandbox with no second dialog and no disk deletion.",
            notes, StringComparison.Ordinal);
        Assert.DoesNotContain("Features that change state ask for consent", notes,
            StringComparison.Ordinal);
        Assert.Contains("Use a stdio MCP client", notes, StringComparison.Ordinal);
        Assert.Contains(
            "Each create, execute, and destroy request still requires fresh, specific confirmation in PodWin.",
            notes, StringComparison.Ordinal);
        Assert.Contains(
            "The create confirmation says, \"Create pulls this image from its registry into a new private " +
            "WSLc session and starts one container with networking disabled.\"",
            notes, StringComparison.Ordinal);
        Assert.Contains("Test only the Store build", notes, StringComparison.Ordinal);
        Assert.Contains("PodWin never installs WSL or WSLc", notes, StringComparison.Ordinal);
        Assert.Contains("PodWin refused this MCP sidecar", notes,
            StringComparison.Ordinal);
        Assert.Contains("Ctrl+K from anywhere in the main window", notes,
            StringComparison.Ordinal);
        Assert.Contains("Start at sign-in can be turned on or off", notes,
            StringComparison.Ordinal);
        Assert.Contains("Microsoft Store manages updates", notes,
            StringComparison.Ordinal);
        Assert.Contains("PodWin performs no in-app update check", notes,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SecurityPolicyCoversSandboxMcpAndPrivateAdvisoryRoute()
    {
        var security = Read("SECURITY.md");
        var flatSecurity = Flat(security);
        var support = Read("SUPPORT.rst");
        var flatSupport = Flat(support);
        var contributing = Read("CONTRIBUTING.rst");
        var flatContributing = Flat(contributing);
        var issueConfig = Read(".github", "ISSUE_TEMPLATE", "config.yml");
        var flatIssueConfig = Flat(issueConfig);
        const string advisoryUrl =
            "https://github.com/swigerb/PodWin/security/advisories/new";

        Assert.Contains("## Security-relevant scope", security);
        Assert.Contains("MCP request handling", security);
        Assert.Contains(advisoryUrl, security);
        Assert.True(security.Split('\n')
            .Count(line => line.Contains(advisoryUrl, StringComparison.OrdinalIgnoreCase)) >= 2);
        Assert.DoesNotContain("PLACEHOLDER", security, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "This security policy is not a production-readiness claim. It does not promise supported release lines, security-update lifetimes, or response and remediation deadlines.",
            flatSecurity);
        Assert.Contains("Do not send reports to guessed email addresses or unverified reporting links.",
            security);
        Assert.Contains(advisoryUrl, support);
        Assert.Contains("We aim to acknowledge reports within 5 business days.", flatSecurity);
        Assert.Contains("We target coordinated disclosure within 90 days.", flatSecurity);
        Assert.Contains("These are goals, not guaranteed response or remediation deadlines.", flatSecurity);
        Assert.DoesNotMatch(@"[\w.+-]+@[\w-]+\.[\w.]+", security);
        Assert.DoesNotContain("security@", security, StringComparison.OrdinalIgnoreCase);
        foreach (var text in new[] { flatSecurity, flatSupport, flatContributing, flatIssueConfig })
        {
            Assert.DoesNotContain("No confidential reporting route is set up yet", text,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Once a route is verified", text,
                StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("owner-verification", flatIssueConfig,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("support@", flatIssueConfig,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Never upload credentials", security);
        Assert.Contains("environment files or values", security);
        Assert.Contains("inspect payloads", security);
        Assert.Contains("application/container logs", security);
        Assert.Contains("whether MCP was enabled for that launch", Flat(Read("SUPPORT.rst")));
        Assert.Contains("whether MCP was enabled for that launch", Read(".github", "ISSUE_TEMPLATE", "bug_report.yml"));
        Assert.Contains("whether MCP was enabled for that launch", Read(".github", "ISSUE_TEMPLATE", "support_question.yml"));
    }

    [Fact]
    public void SupportGuideMatchesStoreListingSupportAddress()
    {
        var support = Read("SUPPORT.rst");
        var listing = Read("docs", "distribution", "store-listing.md");
        var field = Regex.Match(listing,
            @"(?ms)^### Support contact / email\s*```text\s*(?<address>[^`\r\n]+)\s*```");

        Assert.True(field.Success);
        var address = field.Groups["address"].Value.Trim();
        var supportAddresses = Regex.Matches(support, @"[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}")
            .Select(match => match.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.Equal([address], supportAddresses);
        Assert.DoesNotContain("foundation preview", support,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PublicDocumentationHasNoDecisionHistoryDirectory()
    {
        var root = Root();
        Assert.False(Directory.Exists(Path.Combine(root, "docs", "decisions")));
        Assert.DoesNotContain("docs/decisions/",
            File.ReadAllText(Path.Combine(root, ".gitattributes")));

        var publicDocs = Directory.EnumerateFiles(Path.Combine(root, "docs"), "*",
                SearchOption.AllDirectories)
            .Concat([Path.Combine(root, "README.rst"), Path.Combine(root, "SUPPORT.rst"),
                Path.Combine(root, "CONTRIBUTING.rst"), Path.Combine(root, "SECURITY.md")])
            .Where(path => Path.GetExtension(path) is ".rst" or ".md");

        foreach (var path in publicDocs)
        {
            var text = File.ReadAllText(path);
            Assert.DoesNotContain("docs/decisions", text);
            Assert.DoesNotContain("PodWin-owner-decisions", text);
            Assert.DoesNotContain("owner-approval", text);
        }
    }

    [Fact]
    public void UsingAndReferenceDocumentationDoesNotCiteIssues()
    {
        var docsIndex = Read("docs", "README.rst");
        var usingIndex = docsIndex.IndexOf("Using PodWin", StringComparison.Ordinal);
        var referenceIndex = docsIndex.IndexOf("Reference", StringComparison.Ordinal);
        var contributorIndex = docsIndex.IndexOf("Contributing and releasing", StringComparison.Ordinal);

        Assert.True(usingIndex >= 0 && referenceIndex > usingIndex && contributorIndex > referenceIndex);
        var usingSection = docsIndex.Substring(usingIndex, referenceIndex - usingIndex);
        var referenceSection = docsIndex.Substring(referenceIndex, contributorIndex - referenceIndex);
        var sections = usingSection + "\n" + referenceSection;

        Assert.DoesNotMatch(@"(?<![\w/&])#\d+\b", sections);
        Assert.DoesNotContain("/issues/", sections);
        Assert.DoesNotContain("/pull/", sections);

        var targets = Regex.Matches(sections, @"<(?<target>[^>]+\.rst)(?:#[^>]*)?>")
            .Select(match => match.Groups["target"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        foreach (var target in targets)
        {
            var text = Read("docs", target);
            Assert.DoesNotMatch(@"(?<![\w/&])#\d+\b", text);
            Assert.DoesNotContain("/issues/", text);
            Assert.DoesNotContain("/pull/", text);
        }
    }

    [Theory]
    [InlineData("arm64-results-template.rst", 12,
        "The Store bundle ships the native ARM64 package; WSLc runtime operations run on ARM64 and one device has been verified by hand")]
    [InlineData("wack-evidence-template.rst", 8, "Passing WACK is not certification assurance")]
    public void EvidenceTemplatesRecordNoResults(string name, int rows, string disclaimer)
    {
        var text = Read("docs", "distribution", name);
        Assert.Contains("This is an empty template.", text);
        Assert.Contains(disclaimer, Flat(text));
        Assert.Equal(rows, Regex.Count(text, @"(?m)^     - Not run$"));
        Assert.DoesNotMatch(@"(?m)^\s+- (?:Pass|Fail)\b", text);
        if (name == "arm64-results-template.rst")
        {
            Assert.Contains(
                "ARM64 claims stay limited to the rows that pass on ARM64 hardware with virtualization",
                Flat(text),
                StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("release tracking issue", text, StringComparison.Ordinal);
            Assert.Contains("fill it in there for the release", text, StringComparison.Ordinal);
            Assert.DoesNotContain("#78", text, StringComparison.Ordinal);
            Assert.DoesNotContain("#309", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void StaleSigningAndSdkGateWordingIsRejected()
    {
        AssertS311aFacts(
            Read("docs", "README.rst"),
            Read("docs", "distribution", "signing-design.rst"));

        AssertS311aMutationRejected(
            "README relabel reverted",
            Read("docs", "README.rst").Replace(
                "code signing design (superseded)",
                "code signing design",
                StringComparison.Ordinal),
            Read("docs", "distribution", "signing-design.rst"));
        AssertS311aMutationRejected(
            "Signing design superseded status removed",
            Read("docs", "README.rst"),
            Read("docs", "distribution", "signing-design.rst").Replace(
                "Status: Superseded, not planned.",
                "Status: Proposed.",
                StringComparison.Ordinal));
    }

    [Fact]
    public void SigningDesignIsHonestAndReleaseKeepsOneOidcGrant()
    {
        var design = Flat(Read("docs", "distribution", "signing-design.rst"));
        Assert.Contains("Status: Superseded, not planned.", design);
        Assert.Contains(
            "The 2026-12-15 Store-only decision makes Microsoft Store signing the only supported signing;",
            design);
        Assert.Contains(
            "the optional GitHub Velopack release is unsigned;",
            design);
        Assert.Contains("Authenticode signing (#73) is out of scope.", design);
        Assert.Contains(
            "`signing-design.rst <distribution/signing-design.rst>`_: code signing design (superseded)",
            Flat(Read("docs", "README.rst")));
        Assert.Contains("Nothing is configured.", design);
        Assert.Contains("--azureTrustedSignFile", design);
        Assert.Contains("--signTemplate", design);
        Assert.Contains("--signExclude", design);
        Assert.Contains("--signParallel", design);
        Assert.Contains("--signParams, -n", design);
        Assert.Contains(
            "The regular ``vpk pack --help`` output hides ``--signExclude`` and ``--signParallel``",
            design);
        Assert.Contains(
            "This list was captured from ``vpk pack --vhelp`` for vpk 1.2.161 and must be rechecked " +
            "when the vpk pin changes.",
            design);
        Assert.DoesNotContain("Flag names are to be confirmed", design);
        Assert.Contains("Signing does not give instant SmartScreen trust.", design);
        var release = Read(".github", "workflows", "release.yml");
        Assert.Matches(@"(?m)^permissions: \{\}$", release);
        Assert.Equal(1, Regex.Count(release, "id-token: write"));
        Assert.DoesNotContain("azureTrustedSignFile", release);
        Assert.DoesNotContain("signParams", release);
        Assert.DoesNotContain("signTemplate", release);
        Assert.DoesNotContain("signExclude", release);
        Assert.DoesNotContain("signParallel", release);
        Assert.Contains("Signing is not configured.", Read("tools", "Package-Direct.ps1"));
    }

    [Fact]
    public void StoreVersionPinListIsComplete()
    {
        var runbook = Read("docs", "distribution", "store-submission-runbook.rst");
        var root = Root();
        // The identity version on its own. "192.0.0.0" and the package full name in the path of an installed package
        // (MightyB.PodWin_2.0.1.0_x64__...) only look like a pin.
        var pin = new Regex(@"(?<![0-9.])(?<!PodWin_)2\.0\.1\.0(?![0-9])", RegexOptions.CultureInvariant);
        var pinFiles = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in new[] { "tools", "tests", "src", "docs" })
        {
            foreach (var file in SourceFiles(Path.Combine(root, directory), "*"))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Equals("src/PodWin.App/app.manifest", StringComparison.OrdinalIgnoreCase) ||
                    relative.Equals("tools/Test-InstallLifecycleEvidenceGate.ps1", StringComparison.OrdinalIgnoreCase) ||
                    relative.Equals("docs/distribution/store-submission-runbook.rst", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (pin.IsMatch(File.ReadAllText(file)))
                    pinFiles.Add(relative);
            }
        }
        pinFiles.Add("Directory.Build.props");

        var pinListStart = runbook.IndexOf("The complete 2.0.1.0 pin set is:", StringComparison.Ordinal);
        Assert.True(pinListStart >= 0, "Missing the complete Store version pin list.");
        var pinListEnd = runbook.IndexOf("Change every pin together.", pinListStart, StringComparison.Ordinal);
        Assert.True(pinListEnd > pinListStart, "Missing the end of the Store version pin list.");
        var pinBlock = runbook.Substring(pinListStart, pinListEnd - pinListStart);
        var listedFiles = Regex.Matches(pinBlock, @"(?m)^\* ``(?<path>[^`]+)``")
            .Select(match => match.Groups["path"].Value.Replace('\\', '/'))
            .ToArray();
        var listedSet = new SortedSet<string>(listedFiles, StringComparer.OrdinalIgnoreCase);

        Assert.Equal(pinFiles.ToArray(), listedSet.ToArray());
    }

    [Fact]
    public void RcQualificationPinsConsolidatedOwnerActions()
    {
        var checklist = Flat(Read("docs", "distribution", "rc-qualification.rst"));

        foreach (var heading in new[]
        {
            "Before submitting a Store update",
            "Native checks only the owner can run",
            "Repository and CI administration",
        })
        {
            Assert.Contains(heading, checklist, StringComparison.Ordinal);
        }

        Assert.Contains("team has completed the version bump", checklist, StringComparison.Ordinal);
        Assert.Contains("Complete the live IARC questionnaire", checklist, StringComparison.Ordinal);
        Assert.Contains("Prepare the podwin.app 1.0 refresh", checklist, StringComparison.Ordinal);
        Assert.Contains("merge it only when the Store listing is live", checklist, StringComparison.Ordinal);
        Assert.Contains("retained-sandbox privacy disclosure", checklist, StringComparison.Ordinal);
        Assert.Contains("five cases", checklist, StringComparison.Ordinal);
        Assert.Contains("physical ARM64 hardware with virtualization", checklist, StringComparison.Ordinal);
        Assert.Contains("24H2/26100", checklist, StringComparison.Ordinal);
        Assert.Contains("25H2/26200", checklist, StringComparison.Ordinal);
        Assert.Contains("Accessibility Insights", checklist, StringComparison.Ordinal);
        Assert.Contains("Store Reset", checklist, StringComparison.Ordinal);
        Assert.Contains("security mailbox", checklist, StringComparison.Ordinal);
        Assert.Contains("Restore Actions artifact storage", checklist, StringComparison.Ordinal);
        Assert.Contains("runner isolation", checklist, StringComparison.Ordinal);
        Assert.Contains("PR routing", checklist, StringComparison.Ordinal);
        Assert.DoesNotContain("microsoft-store", checklist, StringComparison.Ordinal);
        Assert.DoesNotContain("AZURE_AD_TENANT_ID", checklist, StringComparison.Ordinal);
        Assert.DoesNotContain("unsigned-manifest verification", checklist, StringComparison.Ordinal);
        Assert.DoesNotContain("unsigned update manifests", checklist, StringComparison.Ordinal);
        Assert.DoesNotContain("unsigned-package SmartScreen observations", checklist, StringComparison.Ordinal);
        Assert.DoesNotContain("After artifact storage is restored", checklist, StringComparison.Ordinal);
        Assert.DoesNotContain("verify signed Direct", checklist, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exact signed package", checklist, StringComparison.Ordinal);
    }

    [Fact]
    public void ScoutPhaseBRecordsStoreUpdateResetAndRetention()
    {
        var physical = Flat(Read("docs", "distribution", "physical-release-validation.rst"));
        Assert.Contains(
            "Update in place from the previously certified Store version",
            physical);
        Assert.Contains(
            "Settings > Apps > PodWin > Reset",
            physical);
        Assert.Contains(
            "confirm that the owned-session disk and settings survive",
            physical);

        var installer = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));
        Assert.Contains(
            "The Store channel is the only supported channel; the Direct sections describe the optional unsigned build.",
            installer);
    }

    [Fact]
    public void SigningClaimsDoNotBecomeProductGates()
    {
        foreach (var file in Directory.GetFiles(
                     Path.Combine(Root(), "docs"),
                     "*.rst",
                     SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(Root(), file).Replace('\\', '/');
            if (relative.EndsWith("distribution/signing-design.rst", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith("distribution/update-authenticity.rst",
                    StringComparison.OrdinalIgnoreCase))
                continue;

            var text = Flat(File.ReadAllText(file));
            AssertNoSigningReleaseGateClaim(text);
        }

        var readme = Flat(Read("README.rst"));
        AssertNoSigningReleaseGateClaim(readme);

        AssertSigningMutantRejected(
            "README release-gate claim",
            readme,
            readme + "\nCode signing is a release gate.");

        var userGuide = Flat(Read("docs", "user-guide.rst"));
        AssertSigningMutantRejected(
            "Direct build signing requirement",
            userGuide,
            userGuide + "\nDirect builds require code signing.");
    }

    private static void AssertNoSigningReleaseGateClaim(string text)
    {
        Assert.DoesNotMatch(
            @"(?i)\b(?:code signing|authenticode(?: signing)?)\b.{0,80}\b(?:is|remains|becomes?|are|requires?|must)\b.{0,80}\b(?:gate|requirement|required)\b",
            text);
        Assert.DoesNotMatch(
            @"(?i)\b(?:direct builds?|direct executables?)\b.{0,80}\b(?:requires?|must use|must)\b.{0,80}\b(?:code signing|authenticode)\b",
            text);
    }

    private static void AssertSigningMutantRejected(string name, string original, string mutant)
    {
        Assert.NotEqual(original, mutant);
        try
        {
            AssertNoSigningReleaseGateClaim(mutant);
        }
        catch (Xunit.Sdk.XunitException)
        {
            return;
        }
        Assert.Fail($"{name} mutant was accepted.");
    }

    [Fact]
    public void SigningClaimsStayStoreOnly()
    {
        var development = Flat(Read("docs", "development.rst"));
        var authenticity = Flat(Read("docs", "distribution", "update-authenticity.rst"));

        Assert.Contains("Release gates: a public repository, anonymous endpoint availability, signed update manifests, and real clean-machine update verification", development, StringComparison.Ordinal);
        Assert.Contains("PodWin applies no Authenticode code signing", development, StringComparison.Ordinal);
        Assert.Contains("Direct builds are unsigned and Microsoft signs the Store package after certification", development, StringComparison.Ordinal);
        Assert.Contains("The update manifests carry their own signature", development, StringComparison.Ordinal);
        Assert.DoesNotContain("Code signing remains a gate", development, StringComparison.Ordinal);
        Assert.DoesNotContain("signed release assets", development, StringComparison.Ordinal);
        Assert.DoesNotContain("private repository", development, StringComparison.Ordinal);

        Assert.Contains("Authenticode signing of Direct executables is out of scope", authenticity, StringComparison.Ordinal);
        Assert.Contains("The signed whole-package manifest is the package authorization and authenticity control for Direct updates", authenticity, StringComparison.Ordinal);
        Assert.Contains("Direct executables are unsigned", authenticity, StringComparison.Ordinal);
        Assert.Contains("The Microsoft Store signs the Store package after certification", authenticity, StringComparison.Ordinal);
        Assert.Contains("the signed update manifest is the authenticity control for Direct updates", authenticity, StringComparison.Ordinal);
        Assert.DoesNotContain("Authenticode remains defense in depth", authenticity, StringComparison.Ordinal);
    }

    [Fact]
    public void StoreRunbookIsOwnerOnly()
    {
        var runbook = Flat(Read("docs", "distribution", "store-submission-runbook.rst"));
        Assert.Contains("Every Store submission is owner-only. No agent submits,", runbook);
        Assert.Contains("The first submission is made manually in Partner Center.", runbook);
        Assert.Contains(
            "WACK is a mandatory ``release.yml`` gate.",
            runbook);
        Assert.Contains(
            "compares their SHA-256 values with that run's release package artifacts",
            runbook);
        Assert.Contains("ARM64 package's static tests run on the x64 host", runbook);
        Assert.Contains("The release tracking issue holds this release's evidence", runbook);
        Assert.DoesNotContain("#309", runbook, StringComparison.Ordinal);
        Assert.DoesNotContain("tracked Azure VM evidence in #78", runbook);
        Assert.Contains("exact ``PodWin.msixupload`` produced by ``store-upload``", runbook);
        Assert.Contains("The Store upload for a release is the ``PodWin.msixupload`` release asset", runbook);
        Assert.Contains("``store-msixbundle`` artifact of ``build-and-test.yml`` is a different build", runbook);
        Assert.DoesNotContain("failed to sign", runbook, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Record passing WACK evidence for both final x64 and ARM64 MSIX packages", runbook);
        Assert.Contains("Passing WACK is not certification assurance.", runbook);
        Assert.Contains("msixupload verification", runbook);
        Assert.Contains("Run ``tools\\Test-StoreUpload.ps1``", runbook);
        Assert.Contains("physical-release-validation.rst", runbook);
        Assert.Contains("For historical packages, pass the package source commit as ``-SourceRoot``.", runbook);
        Assert.Contains(
            "Both ``tools\\Test-StorePayload.ps1`` and ``tools\\New-StoreUpload.ps1`` pin",
            runbook);
        Assert.Contains("The complete 2.0.1.0 pin set is:", runbook);
        Assert.Contains("``tools\\Test-StoreStaging.ps1``", runbook);
        Assert.Contains("``tests\\PodWin.Core.Tests\\StoreManifestAssetContractTests.cs``", runbook);
        Assert.Contains("``tests\\PodWin.Core.Tests\\StoreBundleContractTests.cs``", runbook);
        Assert.Contains("``tests\\PodWin.Core.Tests\\DocsContractTests.cs``", runbook);
        Assert.Contains("``docs\\distribution\\store-listing.md``", runbook);
        Assert.Contains(
            "``wack.yml`` cannot validate that build because its run-ID mode expects the ``release-store-upload`` and ``release-store-package-*`` artifacts",
            runbook);
        Assert.Contains(
            "The Store upload for a release is the manual upload in Partner Center of the ``PodWin.msixupload`` release asset",
            runbook);
        Assert.Contains(
            "rerun ``release.yml`` and its ``wack`` job, then stage the manual upload of the release asset",
            runbook);
        Assert.DoesNotContain(
            "Before using that route, dispatch ``wack.yml`` for the same",
            runbook);
        Assert.Contains("$identity.Version -cne '2.0.1.0'", runbook);
        Assert.Contains("bump ``<Version>`` in ``Directory.Build.props``", runbook);
        Assert.Contains("``Identity/Version``", runbook);
        Assert.Contains("``src\\PodWin.App\\Package.appxmanifest``", runbook);
        Assert.Contains("replace both ``2.0.1.0`` script pins together", runbook);
        Assert.Contains("Revision must remain ``0``.", runbook);

        Assert.Contains("<Version>2.0.1</Version>",
            Read("Directory.Build.props"), StringComparison.Ordinal);
        Assert.Contains("Version=\"2.0.1.0\"",
            Read("src", "PodWin.App", "Package.appxmanifest"), StringComparison.Ordinal);
        Assert.Contains("$identity.Version -cne '2.0.1.0'",
            Read("tools", "New-StoreUpload.ps1"), StringComparison.Ordinal);
        Assert.Contains("$identity.Version -cne '2.0.1.0'",
            Read("tools", "Test-StorePayload.ps1"), StringComparison.Ordinal);
    }

    [Fact]
    public void StorePublishWorkflowIsRetired()
    {
        var workflows = new DirectoryInfo(Path.Combine(Root(), ".github", "workflows"));
        Assert.False(
            File.Exists(Path.Combine(workflows.FullName, "store-publish.yml")),
            "store-publish.yml is retired; Store submission is a manual owner step in Partner Center.");
        foreach (var workflow in workflows.GetFiles("*.yml"))
        {
            var text = File.ReadAllText(workflow.FullName);
            foreach (var forbidden in new[] { "msstore", "store-publish", "microsoft-store-apppublisher", "devcenter.microsoft.com" })
                Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }

        var runbook = Flat(Read("docs", "distribution", "store-submission-runbook.rst"));
        Assert.Contains("Store submission is a manual owner step in Partner Center.", runbook);
        Assert.Contains("No workflow in this repository publishes to the Store", runbook);
        Assert.Contains("the Store submission API is not used", runbook);
        Assert.Contains("microsoft/CsWinRT#2562", runbook);
        Assert.Contains("Builds are not claimed to be bit-identical.", runbook);
    }

    [Fact]
    public void ReleaseAndDevelopmentDocsDistinguishAutomatedAndPhysicalWackEvidence()
    {
        var release = Flat(Read("docs", "distribution", "release-runbook.rst"));
        var store = Flat(Read("docs", "distribution", "store-submission-runbook.rst"));
        var development = Flat(Read("docs", "development.rst"));
        var qualification = Flat(Read("docs", "distribution", "rc-qualification.rst"));

        Assert.Contains("mandatory ``wack`` job must have passed", release);
        Assert.Contains("WACK run URL", release);
        Assert.Contains("``store-msixbundle`` artifact from ``build-and-test.yml`` is a different build", release);
        Assert.Contains("does not retain the extracted MSIX copies", qualification);
        Assert.Contains("WACK is an automated release gate", development);
        Assert.Contains("ARM64 package receives the kit's static tests", development);
        Assert.Contains("``docs\\distribution\\physical-release-validation.rst``", development);
        Assert.Contains("mandatory ``wack.yml`` gate", qualification);
        Assert.Contains("Passing this gate does not replace separate physical x64 and ARM64", qualification);
        Assert.Contains(
            "Re-run all jobs for a failed release run, or delete the draft first",
            release);
        Assert.Contains(
            "Re-running only the failed ``wack`` job can collide with the existing ``wack-evidence`` artifact name",
            release);
        Assert.Contains(
            "``Publish-GuardedDraft.ps1`` sets the draft body only when it creates the draft",
            release);
        Assert.Contains(
            "The draft job trusts the same-run ``wack-summary.json`` written by ``tools\\Invoke-WackValidation.ps1``",
            release);
        Assert.Contains(
            "re-verifies the package and upload SHA-256 values against the release assets",
            release);
        Assert.Contains(
            "the summary's per-package ``overallResult``, ``failedTestNames``, ``cleanupErrors``, and the presence of both XML reports",
            release);
        Assert.Contains(
            "It does not re-parse the XML reports",
            release);
        Assert.Contains(
            "The owner can dispatch ``wack.yml`` for a published release tag",
            store);
        Assert.Contains(
            "A draft release is not visible to the workflow's read-only token",
            store);
        Assert.Contains(
            "For a draft, use the ID of the ``release.yml`` run while it retains its ``release-store-upload`` and ``release-store-package-*`` artifacts",
            store);
        Assert.Contains(
            "Run-ID mode accepts only the ``release-store-upload`` artifact",
            store);
        Assert.Contains(
            "A push to ``dev`` that changes ``wack.yml`` or the WACK tools validates the latest published release's upload",
            store);
        Assert.Contains(
            "Do not push changes to ``wack.yml``, ``tools\\Test-StoreUpload.ps1``, ``tools\\Test-WackEvidence.ps1``, ``tools\\Test-StorePayload.ps1`` or ``tools\\Invoke-WackValidation.ps1`` on ``dev`` while the release is deleted, unpublished or still a draft",
            store);
        Assert.Contains(
            "With no published release, the push-mode run fails closed",
            store);
        Assert.Contains(
            "With an older published release, the push-mode run tests that release's upload",
            store);
        Assert.DoesNotContain("published or draft release tag", store);
    }

    private static void AssertS311aFacts(string readme, string design)
    {
        Assert.Contains(
            "`signing-design.rst <distribution/signing-design.rst>`_: code signing design (superseded)",
            Flat(readme),
            StringComparison.Ordinal);
        Assert.Contains(
            "Status: Superseded, not planned.",
            Flat(design),
            StringComparison.Ordinal);
    }

    private static void AssertS311aMutationRejected(
        string name,
        string readme,
        string design)
    {
        try
        {
            AssertS311aFacts(readme, design);
        }
        catch (Xunit.Sdk.XunitException)
        {
            return;
        }
        Assert.Fail($"{name} mutation was accepted.");
    }

    private static string[] CharacterCountSummaryLabels(string summary)
    {
        return summary.Split('\n')
            .Where(line => line.StartsWith("| ", StringComparison.Ordinal))
            .Skip(1)
            .Select(line =>
            {
                var columns = line.Split('|');
                return columns.Length >= 3 ? columns[1].Trim() : string.Empty;
            })
            .Where(label => !string.IsNullOrEmpty(label)
                && !label.All(character => character == '-' || char.IsWhiteSpace(character)))
            .ToArray();
    }

    private static void AssertSummaryMutationRejected(string name, string mutant)
    {
        try
        {
            AssertStoreListingLimits(mutant);
        }
        catch (Xunit.Sdk.XunitException)
        {
            return;
        }
        Assert.Fail($"{name} mutation was accepted.");
    }

    private static void AssertMutationRejected(string name, string original, string mutated)
    {
        Assert.NotEqual(original, mutated);
        try
        {
            AssertStoreListingLimits(mutated);
            AssertStoreListingContent(mutated);
            AssertStoreListingRetentionDisclosure(mutated);
            AssertStoreListingCertificationNotes(mutated);
        }
        catch (Xunit.Sdk.XunitException)
        {
            return;
        }
        Assert.Fail($"Mutation unexpectedly passed: {name}");
    }

    private static string CountWord(int count) => count switch
    {
        0 => "zero",
        1 => "one",
        2 => "two",
        3 => "three",
        4 => "four",
        5 => "five",
        6 => "six",
        7 => "seven",
        8 => "eight",
        9 => "nine",
        10 => "ten",
        _ => count.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };

    private static string ReplaceBlock(string raw, string original, string replacement)
    {
        Assert.NotEqual(original, replacement);
        Assert.Contains(original, raw, StringComparison.Ordinal);
        return raw.Replace(original, replacement, StringComparison.Ordinal);
    }

    private static void AssertNoUrl(string text, string field)
    {
        Assert.False(
            Regex.IsMatch(text,
                @"(?i)\b(?:https?://|www\.)\S+|(?:\b[\w-]+\.)+(?:com|org|net|io|app)\b"),
            $"{field} contains a URL.");
    }

    private static void AssertNoRetiredChannelNames(string text, string field)
    {
        Assert.False(
            Regex.IsMatch(text, @"(?<![A-Za-z])Direct(?![A-Za-z])", RegexOptions.IgnoreCase),
            $"{field} names Direct.");
        Assert.False(text.Contains("Velopack", StringComparison.OrdinalIgnoreCase),
            $"{field} names Velopack.");
        Assert.False(text.Contains("winget", StringComparison.OrdinalIgnoreCase),
            $"{field} names winget.");
    }

    private static void AssertReportedCount(string raw, string heading, int count)
    {
        var section = HeadingSection(raw, heading);
        Assert.Contains($"**Character count:** {count}.", section, StringComparison.Ordinal);
    }

    [Fact]
    public void DocsIndexLinksEveryDistributionDocument()
    {
        var index = Read("docs", "README.rst");
        var documents = new DirectoryInfo(Path.Combine(Root(), "docs", "distribution")).GetFiles();
        Assert.Equal(11, documents.Length);
        foreach (var document in documents)
            Assert.Contains($"<distribution/{document.Name}>`_", index);

        foreach (var relative in new[] { "README.rst", "docs/README.rst", "docs/development.rst", "docs/mcp-integration.rst" })
        {
            var folder = Path.GetDirectoryName(relative)!;
            foreach (Match link in Regex.Matches(Read(relative.Split('/')), @"<([^>\s]+)>`_"))
            {
                var target = link.Groups[1].Value;
                if (target.StartsWith("http://", StringComparison.Ordinal)
                    || target.StartsWith("https://", StringComparison.Ordinal)
                    || target.StartsWith("ms-windows-store:", StringComparison.Ordinal)
                    || target.StartsWith("mailto:", StringComparison.Ordinal))
                    continue;
                var path = target.Split('#')[0];
                if (path.Length == 0)
                    continue;
                Assert.True(File.Exists(Path.Combine(Root(), folder, path)), $"{relative} links to missing {target}");
            }
        }
    }

    [Fact]
    public void ReadmeIsAConciseOverviewWithoutDecisionHistory()
    {
        var readme = Read("README.rst");
        AssertReadmeShape(readme);
        AssertWslVersionMatchesTheCode(Flat(readme));

        Assert.Contains("PodWin is not a Docker Engine client", readme);
        Assert.Contains("Kubernetes, or Compose files", readme);
        foreach (var link in new[]
                 {
                     "docs/README.rst", "docs/user-guide.rst#compatibility", "docs/troubleshooting.rst",
                     "docs/mcp-integration.rst", "docs/development.rst", "CONTRIBUTING.rst", "SUPPORT.rst", "SECURITY.md",
                     "docs/user-guide.rst#settings-navigation-and-keyboard"
                 })
            Assert.Contains($"<{link}>`_", readme);

        foreach (var (name, mutant) in new[]
                 {
                     ("version matrix in the requirements",
                         readme.Replace("\nWSL 3.0.3 and", "\n" + new string('x', 400) + " WSL 3.0.3 and",
                             StringComparison.Ordinal)),
                     ("internal terms", readme + "\nOrdinary actions use the SDK-owner route.\n"),
                     ("retired channel", readme + "\nUnsigned Velopack packages are optional.\n"),
                     ("issue reference", readme + "\nSee #123.\n"),
                 })
        {
            Assert.NotEqual(readme, mutant);
            Assert.True(Record.Exception(() => AssertReadmeShape(mutant)) is Xunit.Sdk.XunitException,
                $"{name} was accepted.");
        }

        var docsIndex = Read("docs", "README.rst");
        var usingIndex = docsIndex.IndexOf("Using PodWin", StringComparison.Ordinal);
        var contributorIndex = docsIndex.IndexOf("Contributing and releasing", StringComparison.Ordinal);
        Assert.True(usingIndex >= 0 && contributorIndex > usingIndex);
        var usingSection = docsIndex.Substring(usingIndex, contributorIndex - usingIndex);
        var contributorSection = docsIndex.Substring(contributorIndex);
        Assert.DoesNotContain("accessibility.rst", usingSection);
        Assert.Contains("accessibility.rst", contributorSection);
    }

    private static void AssertReadmeShape(string readme)
    {
        var lines = readme.Split('\n');
        Assert.True(lines.Length <= 130, $"README.rst has {lines.Length} lines.");

        var headings = new List<string>();
        for (var index = 1; index < lines.Length; index++)
        {
            if (lines[index].Length >= 3 && lines[index].All(c => c == '-') && lines[index - 1].Trim().Length > 0)
                headings.Add(lines[index - 1].Trim());
        }
        Assert.Equal(
            [
                "What you can do", "Requirements", "Get started", "Privacy and safety", "Documentation", "Roadmap",
                "Help and contributing", "License and credits"
            ],
            headings);

        // A long paragraph or list item means that detail is moving here from the user guide.
        foreach (var block in Regex.Split(readme, @"\n\s*\n|\n(?=(?:\*|\d+\.) )"))
            Assert.True(Flat(block).Trim().Length <= 320, $"Shorten this README paragraph: {Flat(block).Trim()}");

        Assert.DoesNotMatch(
            @"\b(?:SDK|CLI|VHDX|OCI|Direct|Velopack|SmartScreen|Claude|Squad)\b|loopback|sidecar|PodWin-owned|malformed",
            readme);
        Assert.False(Regex.IsMatch(readme, @"(?<![\w/&])#\d+\b"), "README.rst must not reference issues or PRs.");
        Assert.False(Regex.IsMatch(readme, @"\b[0-9a-f]{40}\b"), "README.rst must not contain commit SHAs.");
    }

    [Fact]
    public void PublicDocsStateTheClient305Scope()
    {
        foreach (var text in new[] {
                     Flat(Read("docs", "troubleshooting.rst")),
                     Flat(Read("docs", "development.rst"))
                 })
        {
            Assert.Contains("PodWin requires WSLc 3.0.3 or later", text);
            Assert.Contains("After successful discovery, PodWin shows the", text);
            Assert.Contains("PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions", text);
        }
        var runbook = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));
        var about = Flat(LocalizationTests.English.GetString("AboutNotesQualifiedBody.Text"));
        var architecture = Flat(LocalizationTests.English.GetString("AboutNotesArchitectureBody.Text"));
        Assert.Contains(
            "PodWin session, image-pull and agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later", about);
        Assert.Contains("On build 26300 and later, installed runtimes 3.0.3 or later work for those routes", about);
        Assert.Contains("network reads only while that exact owned session is confirmed Running", runbook);
        Assert.Contains("after that session is confirmed Running", about);
        Assert.Contains("The Store package requires Windows 11 24H2 (build 26100) or later on x64 or ARM64 PCs", architecture);
        Assert.Contains("PodWin runs on x64 and ARM64. Hands-on verification covers x64 and one ARM64 device", architecture);
        Assert.Contains("Newer Windows builds run with an informational notice", architecture);
        // The guide, About and the documents for contributors name the same hands-on tests on ARM64.
        foreach (var text in new[] { architecture, Flat(Read("docs", "user-guide.rst")), Flat(Read("docs", "development.rst")),
                     Flat(Read("docs", "mcp-integration.rst")) })
            Assert.Contains("image pull and removal, Run, Start, Stop, Restart, Delete, inspect, logs, resource usage, " +
                            "session events and Agent Sandbox", text);
    }

    // The guide's Compatibility section in the code's terms. If a gate moves, the section must change too.
    [Theory]
    [InlineData(26100, "3.0.3", false, false)]
    [InlineData(26200, "3.0.4", false, false)]
    [InlineData(26300, "3.0.3", true, false)]
    [InlineData(28000, "3.0.4", true, false)]
    [InlineData(26100, "3.0.5", true, true)]
    [InlineData(26200, "3.1.0", true, true)]
    public void TheGuidesCompatibilitySectionMatchesTheGates(int build, string version, bool createsAndRuns, bool streams)
    {
        var context = new RuntimeCapabilityContext(
            version, version, WslcSdk.PackageVersion, build, RuntimeArchitecture.X64, RuntimeChannel.Store);
        bool Available(RuntimeOperation operation) => RuntimeCapabilities.Evaluate(context, operation).IsAvailable;

        Assert.All(new[]
        {
            RuntimeOperation.Discover, RuntimeOperation.Inventory, RuntimeOperation.Inspect, RuntimeOperation.Logs,
            RuntimeOperation.ImageRemove, RuntimeOperation.VolumeRemove
        }, operation => Assert.True(Available(operation), operation.ToString()));
        Assert.All(new[]
        {
            RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage,
            RuntimeOperation.ContainerCreateStartStopDelete
        }, operation => Assert.Equal(createsAndRuns, Available(operation)));
        Assert.Equal(streams, Available(RuntimeOperation.SandboxStreamProcess));

        var guide = Flat(Read("docs", "user-guide.rst"));
        AssertOrdered(
            guide,
            "Compatibility -------------",
            $"PodWin is built with WSLc SDK {WslcSdk.PackageVersion}.",
            "**Tested WSLc versions:** 3.0.3, 3.0.4, 3.0.5 and 3.1.0.",
            "x64 PCs with Windows 11 builds 26100, 26200 and 26300, and one Arm64 PC",
            "**WSLc 3.0.5 or later:** Every feature is available",
            "**WSLc 3.0.3 and 3.0.4 on builds 26100 and 26200:** You can connect to existing sessions, read their containers, images, volumes and logs, and remove images and volumes.",
            "Your PodWin session, image pull, networks, Run, container actions and agent sandboxes need 3.0.5 or later.",
            "**WSLc 3.0.3 and 3.0.4 on build 26300 or later:** Only streaming output from agent sandboxes is missing.");
    }

    // The private session has one name in the guide, the troubleshooting page, the accessibility notes and the README.
    [Theory]
    [InlineData("docs/user-guide.rst")]
    [InlineData("docs/troubleshooting.rst")]
    [InlineData("docs/accessibility.rst")]
    [InlineData("README.rst")]
    public void UserDocsNameThePrivateSessionOnlyWithTheOneWord(string path)
    {
        var retired = new Regex(
            @"\b(?:PodWin|Store|app)-owned\s+(?:session|environment)|\bowned[ -]sessions?\b|\bmanaged sessions?\b|\bsessions? owned by PodWin\b|\bowned environment",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var text = Flat(Read(path.Split('/')));

        Assert.DoesNotMatch(retired, text);
        foreach (var mutant in new[]
                 {
                     "Choose the PodWin-owned session.", "Connect to an owned session.", "Open the owned-session root.",
                     "PodWin's managed session is shown above.", "Create a session owned by PodWin.",
                 })
            Assert.Matches(retired, text + " " + mutant);
    }

    // Everything that the Store app bundles or links to describes only the Microsoft Store app.
    [Theory]
    [InlineData("docs/user-guide.rst")]
    [InlineData("docs/troubleshooting.rst")]
    [InlineData("docs/mcp-integration.rst")]
    [InlineData("README.rst")]
    [InlineData("SUPPORT.rst")]
    [InlineData("SECURITY.md")]
    public void DocsForStoreUsersDescribeOnlyTheStoreApp(string path)
    {
        var text = Read(path.Split('/'));

        AssertStoreOnly(text);
        foreach (var mutant in new[]
                 {
                     "Optional unsigned Velopack Direct Setup and Portable assets are published for x64 and Arm64.",
                     "Optional unsigned Direct Setup and Portable packages are published for x64 and Arm64 on GitHub Releases.",
                     "In the Direct build, use ``PodWin.McpServer.exe`` from the Direct distribution.",
                     "Direct start at sign-in",
                     "Optional Setup assets are published on the releases page.",
                     @"The disk is under ``%LOCALAPPDATA%\PodWin.Sessions.Direct``.",
                     @"PodWin writes its logs to ``%LOCALAPPDATA%\PodWin\logs``.",
                     "Or run ``winget install PodWin``.",
                     "WinGet install PodWin",
                     "The community WinGet package updates PodWin.",
                 })
            Assert.True(Record.Exception(() => AssertStoreOnly(text + "\n" + mutant)) is Xunit.Sdk.XunitException, mutant);
    }

    // Ordinary sentences that share a word with the Direct text: direct, Directory, setup and Setup.
    [Theory]
    [InlineData("Follow the official WSLc setup guide.")]
    [InlineData("Setup is complete when the **Set up PodWin** card closes.")]
    [InlineData("The Windows setup installer for WSL is not part of PodWin.")]
    [InlineData("Open the web page directly in your browser, or check the working directory.")]
    public void TheStoreDocsCheckLeavesOrdinarySentencesAlone(string sentence) => AssertStoreOnly(sentence);

    // The word Direct names the unpublished channel. Everything else here is something only that channel had.
    // Setup names its installer only with a capital S next to a word for a download. The lowercase noun is ordinary.
    // The one WinGet command a Store user may see installs from the Store source.
    private static void AssertStoreOnly(string text)
    {
        var direct = Regex.Match(
            text,
            @"\bDirect\b|\bSetup (?:assets?|packages?|installers?)\b" +
            @"|(?i:velopack|\bportable\b|\bsetup\.exe\b|\bGitHub Releases\b|%LOCALAPPDATA%\\PodWin\b)");
        Assert.False(direct.Success, $"This text describes the Direct distribution: '{direct.Value}'.");
        var winget = Regex.Match(text, @"(?i)\bwinget\b(?! install --id 9P48Q1CXZ8KH --source msstore)");
        Assert.False(winget.Success, $"This text names WinGet outside the Store command: '{winget.Value}'.");
    }

    // A contributor's development build has no alias, so the guide keeps the command that publishes the sidecar.
    [Fact]
    public void McpGuideSaysHowToPublishTheSidecarFromASourceBuild()
    {
        var mcp = Flat(Read("docs", "mcp-integration.rst"));
        var project = Read("src", "PodWin.McpServer", "PodWin.McpServer.csproj");

        Assert.Contains(
            @"dotnet publish src\PodWin.McpServer\PodWin.McpServer.csproj -c Release -p:PublishMcpSidecar=true -o artifacts\mcp",
            mcp, StringComparison.Ordinal);
        Assert.Contains("keep the whole publish output together", mcp, StringComparison.Ordinal);
        Assert.Contains("full path of the published ``PodWin.McpServer.exe``", mcp, StringComparison.Ordinal);
        Assert.Contains("PublishMcpSidecar", project, StringComparison.Ordinal);
    }

    [Fact]
    public void Client305CopyKeepsTheResourceUsageScopeInEveryReleaseNote()
    {
        // The scope in the code's own numbers: the intervals and the inactivity limit are not retyped here.
        string snapshotScope = "PodWin can read one on-demand, session-wide resource usage snapshot of the running containers in the exact PodWin session after consent.";
        string liveScope = "Live usage is a separate switch in that dialog. It is off by default, asks its own consent, and repeats the same read about every " +
            $"{ContainerResourceUsageViewModel.ShortLiveIntervalSeconds} or {ContainerResourceUsageViewModel.LongLiveIntervalSeconds} seconds only until you stop it, close the dialog, minimize the window, change the session or give no input for {(int)LiveStatsSession.InactivityLimit.TotalMinutes} minutes, or until a reading fails; " +
            "runtime metrics that are not reported are shown as \"Not reported\".";
        string eventsScope = "Open Watch session events from the session status flyout in the title bar. Choose Start watching in the dialog to start the stream; events from before Start are not available.";
        string endScope = "If the stream ends or fails, or the PodWin session or owner changes, the dialog marks the watch disconnected and the timeline incomplete.";
        const string oldScope = "Stats and events are Core-only and are not shown in the UI.";
        string[] oldSnapshotPhrases =
        [
            "snapshot per container",
            "per-container snapshot",
            "each container's snapshot",
            "exact container row",
        ];
        // Live usage exists, so no note may still say that nothing live or streaming is available.
        string[] retiredNoLiveClaims =
        [
            "single snapshot with no live",
            "does not live-update or stream stats",
            "no live statistics",
            "no live, auto-refreshing, or streaming stats",
        ];
        // The user guide has its own words for this: one bullet about resource usage and a section about events.
        (string Name, string Text, string[] Facts)[] releaseNotes =
        [
            ("user guide", Read("docs", "user-guide.rst"),
            [
                "The dialog keeps that one snapshot until you turn on **Live usage**", "**Not reported**",
                "**Watch session events** in the session flyout", "Select **Start watching** to begin.",
                "Earlier events are not available.", "the dialog says that the list is incomplete"
            ]),
            ("development", Read("docs", "development.rst"), [snapshotScope, liveScope, eventsScope, endScope]),
            ("About", LocalizationTests.English.GetString("AboutNotesQualifiedBody.Text"),
                [snapshotScope, liveScope, eventsScope, endScope]),
        ];

        foreach (var releaseNote in releaseNotes)
        {
            string flat = Flat(releaseNote.Text);
            Assert.All(releaseNote.Facts, fact => Assert.Contains(fact, flat, StringComparison.Ordinal));
            Assert.DoesNotContain(oldScope, flat, StringComparison.Ordinal);
            Assert.DoesNotContain("Events remain Core-only.", flat, StringComparison.Ordinal);
            foreach (string oldSnapshotPhrase in oldSnapshotPhrases)
                Assert.DoesNotContain(oldSnapshotPhrase, flat, StringComparison.OrdinalIgnoreCase);
            foreach (string retired in retiredNoLiveClaims)
                Assert.DoesNotContain(retired, flat, StringComparison.OrdinalIgnoreCase);
            foreach (string sentence in Regex.Split(flat, @"(?<=[.!?])\s+"))
            {
                bool mentionsLive = sentence.Contains("live", StringComparison.OrdinalIgnoreCase);
                bool mentionsStats = sentence.Contains("stats", StringComparison.OrdinalIgnoreCase)
                    || sentence.Contains("statistics", StringComparison.OrdinalIgnoreCase);
                bool mentionsEvents = sentence.Contains("event", StringComparison.OrdinalIgnoreCase);
                Assert.False(mentionsLive && mentionsStats && mentionsEvents,
                    $"{releaseNote.Name} claims live stats and events are available: {sentence}");
            }
        }
    }

    // The messages that the troubleshooting guide quotes are the app's own first sentences, so a reworded message
    // in the app fails here until the guide says it too.
    [Fact]
    public void TroubleshootingQuotesTheLiveUsageMessagesAsTheAppSaysThem()
    {
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        var quoted = new[]
        {
            "ResourceUsageLiveStoppedDialogClosed", "ResourceUsageLiveStoppedMinimized",
            "ResourceUsageLiveStoppedSessionChanged", "ResourceUsageLiveStoppedInactive",
            "ResourceUsageLiveStoppedFailed", "ResourceUsageLiveBusyNote",
            "ResourceUsageLiveRefreshOff"
        };

        foreach (var key in quoted)
        {
            var message = string.Format(
                System.Globalization.CultureInfo.InvariantCulture, LocalizationTests.English.GetString(key),
                (int)LiveStatsSession.InactivityLimit.TotalMinutes);
            var firstSentence = message[..(message.IndexOf(". ", StringComparison.Ordinal) is var end and >= 0
                ? end + 1
                : message.Length)];
            Assert.Contains($"**{firstSentence}**", troubleshooting, StringComparison.Ordinal);
        }

        // A reading that hangs fails after the limit of the read itself, so the guide names that number.
        var seconds = (int)OwnedRuntimeTelemetry.StatsReadLimit.TotalSeconds;
        Assert.Contains($"took longer than {seconds} seconds", troubleshooting, StringComparison.Ordinal);
        Assert.Contains($"takes longer than {seconds} seconds", Flat(Read("docs", "user-guide.rst")), StringComparison.Ordinal);
    }

    [Fact]
    public void DevelopmentGuideKeepsBuildHeadingsAndEveryTestStartupScenario()
    {
        var text = Read("docs", "development.rst");
        Assert.Matches(@"(?m)^Build and run$", text);
        Assert.Matches(@"(?m)^Continuous integration$", text);
        foreach (var name in new[]
                 {
                     "OwnedSession", "SessionSwitch", "AltF4Close", "OwnedStartFailure", "LateTermination", "MinimumSize", "LargeInventory",
                     "ImagePull", "Volumes", "AgentSandboxes", "AgentSandboxKill", "AgentSandboxMcpEnable",
                     "RetainedStorage",
                     "RetainedReusablePlainClose", "RetainedReusableClose", "RetainedReusableSettingsClose",
                     "RetainedReusableCancelRaceClose", "CommandPalette", "AccessKeyTips", "DialogGeometry", "PseudoLocale",
                     "OffscreenPlacement", "TitleBar", "ConsentPreview", "UpdateRestart", "UpdateRestartFailure",
                     "AgentOperationConsent", "MissingGuide",
                     "CrashPreview", "Maximize", "ExpectDisplayScale", "ExpectTextScale", "ExpectHighContrast"
                 })
        {
            Assert.Contains($"``-{name}``", text);
        }
        Assert.Contains("D (**In use**) and E (**Can't verify**) offer no Remove action and E shows its link detail", text);
        Assert.Contains("Image details are exercised on all five tabs rather than skipped", text);
        Assert.Contains("the image-pull check opens the unavailable warning", text);
        Assert.Contains("``volume-delete-confirm-dark.png``", text);
        Assert.Contains("dispatches a volume mutation", text);
        Assert.Contains("``network-delete-confirm-dark.png``", text);
        Assert.Contains("Cancel records no network mutation", text);
        Assert.DoesNotContain("Image details, image pull, and every session create, terminate, network read, and exit consent are skipped",
            text);
    }

    [Fact]
    public void DevelopmentGuideHasNoIssueReferencesOrStatusNarrative()
    {
        var text = Read("docs", "development.rst");
        Assert.False(Regex.IsMatch(text, @"(?<![\w/&])#\d+\b"), "development.rst must not reference issues or PRs.");
        Assert.DoesNotContain("Remaining for", text);
        Assert.DoesNotContain("stays open", text);
    }

    [Fact]
    public void SettingsGuidanceNamesTheSectionsThatHostLogsAndStartup()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var page = XDocument.Parse(Read("src", "PodWin.App", "SettingsPage.xaml"));
        var strings = XDocument.Parse(Read("src", "PodWin.App", "Strings", "en-US", "Resources.resw")).Root!
            .Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);
        XElement Named(string name) => page.Descendants().Single(e => (string?)e.Attribute(x + "Name") == name);
        string SectionOf(XElement control)
        {
            var section = control.Ancestors().First(element => element.Name.LocalName == "Expander");
            var titleUid = section.Element(XName.Get("Expander.Header", section.Name.NamespaceName))!
                .Descendants().Single(element => element.Name.LocalName == "TextBlock")
                .Attribute(x + "Uid")!.Value;
            return strings[$"{titleUid}.Text"];
        }

        var logsButton = Named("OpenLogsFolderButton");
        var logsPath = $"Settings > {SectionOf(logsButton)} > {strings[$"{logsButton.Attribute(x + "Uid")!.Value}.Content"]}";
        foreach (var text in new[]
                 {
                     Read("src", "PodWin.Presentation", "CrashGuidance.cs"),
                     Flat(Read("docs", "troubleshooting.rst")),
                 })
        {
            Assert.Contains(logsPath, text);
            Assert.DoesNotContain("Settings > Open logs folder", text);
        }

        var startupPath = $"Settings > {SectionOf(Named("StartupContent"))} > {strings["LaunchAtSignInHeading"]}";
        foreach (var text in new[]
                 {
                     Flat(Read("docs", "user-guide.rst")),
                     Flat(Read("docs", "troubleshooting.rst")),
                     Flat(Read("docs", "distribution", "store-listing.md")),
                 })
        {
            Assert.Contains(startupPath, text);
            Assert.DoesNotContain("Settings > Start at sign-in", text);
        }
    }

    [Fact]
    public void RunConfigurationDatesTheClientRestartAndCapabilityFlagsTo305()
    {
        var text = Flat(Read("docs", "run-configuration.rst"));

        Assert.Contains(
            "The WSLc client has ``--restart``, ``--cap-add`` and ``--cap-drop`` on ``run`` and ``create`` from 3.0.5 on. " +
            "3.0.3 and 3.0.4 do not have them, and none of 3.0.3 to 3.1.0 has ``--privileged``.",
            text,
            StringComparison.Ordinal);
        Assert.DoesNotContain("The WSLc 3.1.0 client has", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Earlier clients do not", text, StringComparison.Ordinal);
        // The evidence names the 3.0.5 and 3.1.0 tags that define the options.
        Assert.Contains("e7ef9a88db1e5e5745ed93bdce3eb9d8ee5f8aee", text, StringComparison.Ordinal);
        Assert.Contains("abb47e97b490c78ceefb931a824c52c3d0a47fb7", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TroubleshootingNamesTheNoticeThatAPolicyBlockShows()
    {
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));

        Assert.Contains(
            $"**{LocalizationTests.English.GetString("DiscoveryNoticeContainersBlockedTitle")}:** A Windows policy",
            troubleshooting,
            StringComparison.Ordinal);
        Assert.Contains("choose **Retry discovery**", troubleshooting, StringComparison.Ordinal);
        Assert.Contains("**Create session** and **Reconnect** show the same reason.", troubleshooting,
            StringComparison.Ordinal);
        Assert.DoesNotContain("or does not allow images from a registry:", troubleshooting, StringComparison.Ordinal);
    }

    [Fact]
    public void TroubleshootingNamesThePodWinUpdateNoticeInsteadOfTheOldSdkTitle()
    {
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        var title = LocalizationTests.English.GetString("DiscoveryPrerequisiteSdkNeedsUpdateTitle");
        var message = LocalizationTests.English.GetString("DiscoveryPrerequisiteSdkNeedsUpdateMessage");
        var reason = message[..(message.IndexOf(". ", StringComparison.Ordinal) + 1)];

        Assert.Equal("PodWin needs an update", title);
        Assert.Contains($"**{title}**,", troubleshooting, StringComparison.Ordinal);
        Assert.Contains($"**{title}:** {reason}", troubleshooting, StringComparison.Ordinal);
        Assert.DoesNotContain("WSLc SDK needs attention", troubleshooting, StringComparison.Ordinal);
    }

    private static string Read(params string[] relative) =>
        File.ReadAllText(Path.Combine([Root(), .. relative])).Replace("\r\n", "\n");

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");

    private static string NormalizeQuotedResourceText(string text) =>
        Regex.Replace(
            Flat(text).Trim(),
            @"\{(?<index>[0-9]+)[^}]*\}",
            match => $"{{{match.Groups["index"].Value}}}");

    private static void AssertOrdered(string text, params string[] fragments)
    {
        var position = -1;
        foreach (var fragment in fragments)
        {
            var next = text.IndexOf(fragment, position + 1, StringComparison.Ordinal);
            Assert.True(next >= 0, $"Missing '{fragment}'.");
            Assert.True(next > position, $"'{fragment}' is out of order.");
            position = next;
        }
    }

    private static string FirstTextBlock(string text, string heading)
    {
        var headingIndex = text.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(headingIndex >= 0, $"Missing heading: {heading}");
        var blockIndex = text.IndexOf("```text\n", headingIndex, StringComparison.Ordinal);
        Assert.True(blockIndex >= 0, $"Missing text block after: {heading}");
        blockIndex += "```text\n".Length;
        if (text.Substring(blockIndex).StartsWith("```", StringComparison.Ordinal))
            return "";
        var endIndex = text.IndexOf("\n```", blockIndex, StringComparison.Ordinal);
        Assert.True(endIndex >= blockIndex, $"Missing text block terminator after: {heading}");
        return text.Substring(blockIndex, endIndex - blockIndex);
    }

    private static List<string> TextLines(string block) =>
        block.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();

    private static string HeadingText(string text, string sectionHeading, string subsectionHeading)
    {
        var sectionIndex = text.IndexOf(sectionHeading, StringComparison.Ordinal);
        Assert.True(sectionIndex >= 0, $"Missing section: {sectionHeading}");
        var subsectionIndex = text.IndexOf(subsectionHeading, sectionIndex, StringComparison.Ordinal);
        Assert.True(subsectionIndex >= 0, $"Missing subsection: {subsectionHeading}");
        var sectionRest = text.Substring(sectionIndex + sectionHeading.Length);
        var sectionNext = Regex.Match(sectionRest, @"(?m)^## ");
        var sectionEnd = sectionNext.Success
            ? sectionIndex + sectionHeading.Length + sectionNext.Index
            : text.Length;
        Assert.True(subsectionIndex < sectionEnd, $"Subsection falls outside section: {subsectionHeading}");
        var subsectionRest = text.Substring(subsectionIndex + subsectionHeading.Length,
            sectionEnd - subsectionIndex - subsectionHeading.Length);
        var nextHeading = Regex.Match(subsectionRest, @"(?m)^#{2,3} ");
        var endIndex = nextHeading.Success
            ? subsectionIndex + subsectionHeading.Length + nextHeading.Index
            : sectionEnd;
        var subsection = text.Substring(subsectionIndex, endIndex - subsectionIndex);
        var blockMatch = Regex.Match(subsection, @"```text\n(.*?)\n```",
            RegexOptions.Singleline);
        Assert.True(blockMatch.Success, $"Missing text block under: {subsectionHeading}");
        return blockMatch.Groups[1].Value;
    }

    private static string HeadingSection(string text, string heading)
    {
        var headingIndex = text.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(headingIndex >= 0, $"Missing heading: {heading}");
        var level = heading.Length - heading.TrimStart('#').Length;
        var after = text.Substring(headingIndex + heading.Length);
        var nextHeading = Regex.Match(after, @"(?m)^#{1," + level + @"} ");
        var endIndex = nextHeading.Success
            ? headingIndex + heading.Length + nextHeading.Index
            : text.Length;
        return text.Substring(headingIndex, endIndex - headingIndex);
    }

    private static string[] SourceFiles(string root, string searchPattern)
    {
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.TryPop(out var directory))
        {
            files.AddRange(Directory.EnumerateFiles(
                directory, searchPattern, SearchOption.TopDirectoryOnly));

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                var name = Path.GetFileName(child);
                if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("obj", StringComparison.OrdinalIgnoreCase))
                    continue;

                pending.Push(child);
            }
        }

        return files.ToArray();
    }

    [Fact]
    public void WindowsBuildThresholdAndReviewedBuildLiteralsLiveOnlyInRuntimeCapabilities()
    {
        var root = Root();
        var literal = new Regex(@"(?<![\d.])(26100|26200|26300|28000)(?!\d)", RegexOptions.CultureInvariant);
        // Explicit smoke fakes that pin a fixture host build; they gate nothing.
        var smokeFixtures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"src\PodWin.App\NativeSmokeRuntime.cs",
            @"src\PodWin.App\NativeSmokeSdkPrerequisiteProbe.cs"
        };
        var offenders = new List<string>();
        var core = Path.Combine("src", "PodWin.Core", "RuntimeCapabilities.cs");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file);
            var segments = relative.Split(Path.DirectorySeparatorChar);
            if (segments.Contains("bin") || segments.Contains("obj") ||
                relative.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                relative.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(relative, core, StringComparison.OrdinalIgnoreCase) || smokeFixtures.Contains(relative))
                continue;
            if (literal.IsMatch(SourceTree.StripCommentsAndLiterals(File.ReadAllText(file))))
                offenders.Add(relative);
        }

        Assert.True(offenders.Count == 0,
            "Windows build literals must be defined only in RuntimeCapabilities: " + string.Join(", ", offenders));
        Assert.Matches(literal, SourceTree.ReadCode(core));
    }

    private static string Root()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }
}
