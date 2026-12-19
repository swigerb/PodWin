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

        Assert.Contains($"**{title}**", troubleshooting);
        Assert.Contains(
            "shell-level architecture-specific notice (shown only when PodWin cannot recognize the processor architecture) replaces the prerequisite checklist",
            troubleshooting);
        Assert.Contains("hides **Check again**", troubleshooting);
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
    public void LifecycleVerificationQualifiesPullInBothChannels()
    {
        var text = Flat(Read("docs", "session-lifecycle-verification.rst"));

        Assert.DoesNotContain("shows no **Pull unavailable** notice", text);
        Assert.DoesNotContain("shows **Pull unavailable** and", text);
        Assert.Contains("shows no **Pull unavailable** warning", text);
        Assert.Contains("In either build", text);
        Assert.DoesNotContain("A Store build cannot create", text);
    }

    [Fact]
    public void RetainedSessionGuidanceMatchesMessagesStatesAndRunbookPrecedence()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        var runbook = Flat(Read("docs", "session-lifecycle-verification.rst"));

        foreach (var key in new[]
        {
            "SessionStorageRetainedSessionExists",
            "SessionStorageRetainedSessionUnusable",
            "SessionStorageUnavailable"
        })
            Assert.Contains($"**{LocalizationTests.English.GetString(key)}**", troubleshooting);
        foreach (var state in new[] { "**None**", "**Reusable**", "**Unusable**", "**Unknown**" })
            Assert.Contains(state, guide);
        Assert.Contains("**Unusable** hides both Create session and Reconnect", guide);
        Assert.Contains("**Retained PodWin session available** with Create hidden means go to step 9", runbook);
        Assert.Contains("**Reusable** retained session hides **Create session**", runbook);
        Assert.Contains("Store validates ``PodWinStore`` under the Store root", runbook);
        Assert.Contains(
            "**Retained PodWin session data cannot be reused** means stop and report instead",
            runbook);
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
    public void GuideAndTroubleshootingDocumentRetainedSettingsAndManualRemoval()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        const string legacy = @"%LOCALAPPDATA%\PodWin\settings.json";

        Assert.Contains(@"%LOCALAPPDATA%\PodWin.Settings.Direct", guide);
        Assert.Contains(@"%LOCALAPPDATA%\PodWin.Settings.Direct", troubleshooting);
        Assert.Matches(@"(?i)do not delete[^.]*PodWin\.Sessions\.Direct", troubleshooting);
        foreach (var text in new[] { guide, troubleshooting })
        {
            for (var index = text.IndexOf(legacy, StringComparison.Ordinal); index >= 0;
                 index = text.IndexOf(legacy, index + legacy.Length, StringComparison.Ordinal))
            {
                var start = Math.Max(0, index - 120);
                Assert.Contains("legacy", text.Substring(start, index - start), StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void UserGuideDescribesTheUpdateSessionTerminationAndRetainedData()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));

        Assert.Contains(
            "PodWin-owned session will be terminated before exit, with its disk and ownership record retained for Reconnect.",
            guide,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "registration will be released for the update",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "No owned session is terminated unless you created or reconnected one in this run.",
            guide,
            StringComparison.Ordinal);
    }

    [Fact]
    public void UserGuideGivesExactChannelSessionRemovalSteps()
    {
        var guide = Read("docs", "user-guide.rst");
        var storeStart = guide.IndexOf("* **Microsoft Store:**", StringComparison.Ordinal);
        var direct = Flat(guide[..storeStart]);
        var store = Flat(guide[storeStart..]);

        AssertOrdered(
            direct,
            "To remove retained Direct session data:",
            "1. Close or uninstall PodWin.",
            "Use a read-only WSLc session list to confirm that ``PodWin`` is not registered.",
            @"remove only the ``%LOCALAPPDATA%\PodWin.Sessions.Direct`` folder.");
        AssertOrdered(
            store,
            "To remove retained Store session data:",
            "1. Close or uninstall PodWin.",
            "Use a read-only WSLc session list to confirm that ``PodWinStore`` is not registered.",
            @"remove only the ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` folder.");
        Assert.DoesNotContain(
            "first remove only the exact ``PodWinStore`` registration through the supported WSLc process",
            guide,
            StringComparison.Ordinal);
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
            "which Direct or Store file or folder to repair from the path in PodWin's error message",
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
    public void LifecycleVerificationUsesSingleSpacingBetweenSteps()
    {
        var verification = Read("docs", "session-lifecycle-verification.rst");

        Assert.Contains(
            "Choose **Connect**. **Pull image…** appears",
            verification,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Choose **Connect**.  **Pull image…** appears",
            verification,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RunBookQuotesOnlyShippedOwnedSessionResourceText()
    {
        var runbook = Flat(Read("docs", "session-lifecycle-verification.rst"));
        var resources = LocalizationTests.resources;
        string[] resourceKeys =
        [
            "OwnedSessionExitTitle",
            "OwnedSessionExitExplanation",
            "OwnedSessionExitConfirm",
            "OwnedSessionUnknownExitTitle",
            "OwnedSessionObserveTitle",
            "OwnedSessionStateStopped",
            "OwnedSessionStateRunning",
            "SessionLaunchConsentDeclined",
            "SessionLaunchWorking",
            "SessionLaunchReadyForObservation",
            "SessionLaunchOutcomeUnknown",
            "SessionLaunchOutcomeUnknownRecovery",
            "SessionLaunchTerminating",
            "SessionLaunchCreateConnectTitle",
            "SessionLaunchReconnectConnectTitle",
            "SessionLaunchTerminateTitle",
            "SessionLaunchTerminateConfirm",
            "SessionStatusWslcUnknown",
            "SessionStatusNone",
            "SessionStatusUnavailable",
            "SessionStatusCheckingWslc",
            "SessionStatusStopped",
            "SessionStatusStoppedStale",
            "SessionFlyoutBadgeDetachedStopped",
            "ImagePullDialogUnavailable.Title",
        ];

        foreach (var key in resourceKeys)
            Assert.Contains(Flat(resources[key]), runbook, StringComparison.Ordinal);

        Assert.DoesNotContain(
            "Closing releases PodWin's owner of '{0}' (ID {1})",
            runbook,
            StringComparison.Ordinal);

        var normalizedResourceValues = resources.Values
            .Select(NormalizeQuotedResourceText)
            .ToHashSet(StringComparer.Ordinal);
        var recordingLabels = new HashSet<string>(StringComparer.Ordinal)
        {
            "could not be run",
            "not applicable",
        };
        foreach (Match quote in Regex.Matches(runbook, @"""([^""\r\n]+)"""))
        {
            var text = quote.Groups[1].Value.Trim();
            if (recordingLabels.Contains(text))
                continue;
            Assert.True(
                normalizedResourceValues.Contains(NormalizeQuotedResourceText(text)),
                $"The run book quotes text absent from Resources.resw: {text}");
        }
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
    public void UserGuideUsesThreeStepSandboxRemovalPattern()
    {
        var guide = Flat(Read("docs", "user-guide.rst"));
        var storeStart = guide.IndexOf(
            "Consented agent sandboxes use separate per-sandbox directories",
            StringComparison.Ordinal);
        var generalStart = guide.IndexOf(
            "Sandbox storage is channel-specific:",
            StringComparison.Ordinal);
        Assert.True(storeStart >= 0);
        Assert.True(generalStart >= storeStart);
        var storeInstructions = guide.Substring(storeStart, generalStart - storeStart);
        var generalInstructions = guide[generalStart..];
        foreach (var instructions in new[] { storeInstructions, generalInstructions })
        {
            Assert.Contains("Close or uninstall PodWin.", instructions, StringComparison.Ordinal);
            Assert.Contains("Use a read-only WSLc session list", instructions, StringComparison.Ordinal);
            Assert.Contains("If it is still registered, do not remove any files;", instructions, StringComparison.Ordinal);
            Assert.Contains("use the supported WSLc process to remove only", instructions, StringComparison.Ordinal);
            Assert.Contains("After that exact registration is absent", instructions, StringComparison.Ordinal);
            Assert.Contains("remove only the exact", instructions, StringComparison.Ordinal);
        }

        Assert.Equal(
            2,
            Regex.Count(guide, @"sandbox's exact ``<32-hex ID>`` registration"));
        Assert.Contains(
            "If it is still registered, do not remove any files;",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "use the supported WSLc process to remove only that exact registration",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "After that exact registration is absent",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "remove only the exact",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "Never remove the whole ``.podwin`` directory",
            guide,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "remains neither active nor required",
            guide,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AboutTextDoesNotRelistAgentSandboxesAsUnavailable()
    {
        var qualified = Flat(LocalizationTests.English.GetString("AboutNotesQualifiedBody.Text"));
        var agent = Flat(LocalizationTests.English.GetString("AboutNotesAgentBody.Text"));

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
            "If it is still registered, do not remove any files;",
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
        var end = guide.IndexOf("Connect to an existing session", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var repair = guide[start..end];
        var storageError =
            LocalizationTests.English.GetString("SessionStoragePrivateRootUnavailable");

        Assert.Contains("{0}", storageError, StringComparison.Ordinal);
        Assert.Contains(
            @"For Direct, the error can name",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            @"``%LOCALAPPDATA%\PodWin.Sessions.Direct``",
            repair,
            StringComparison.Ordinal);
        Assert.Contains(
            @"For Store, it can also name",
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
            @"``%LOCALAPPDATA%\PodWin.Sessions.Direct``",
            @"``%USERPROFILE%\.podwin``",
            "Close PodWin.",
            "Properties > Security > Advanced** for **the path named in the error message**",
            "Disable inherited permissions",
            "Replace all child object permission entries with inheritable permission entries from this object",
            "keep the **Administrators** entry only if",
            "remove every **Deny** entry",
            "The validator rejects",
            "signed-in Windows account **Full control**",
            "Do not delete or replace a Direct or Store ownership record");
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
        Assert.Contains("a Store install may have no local user profile", guide,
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
    public void ReadmeDistinguishesReadOnlyAndStateChangingAgentRequests()
    {
        var readme = Flat(Read("README.rst"));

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

        Assert.Contains(
            "State-changing agent requests (create, exec, and destroy) need confirmation.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "The read-only list_sandboxes request does not need confirmation.",
            readme,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "You confirm every agent request.",
            readme,
            StringComparison.Ordinal);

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

        Assert.Contains(
            "Local agents, sandboxes, and MCP.",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "Preview scope",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "This panel does not destroy sandboxes or reclaim storage.",
            guide,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Supported scope",
            guide,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Destroy and Reclaim storage are unavailable",
            guide,
            StringComparison.Ordinal);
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
        Assert.Contains("consented Check state", combined);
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
            "| Certification notes | 3984 | PodWin ceiling 4,000; no verified Partner Center limit |",
            summary,
            StringComparison.Ordinal);

        AssertSummaryMutationRejected(
            "extra summary row",
            raw.Replace(
                "| Certification notes | 3984 | PodWin ceiling 4,000; no verified Partner Center limit |",
                "| Certification notes | 3984 | PodWin ceiling 4,000; no verified Partner Center limit |\n| Extra summary row | 1 | 1 allowed |",
                StringComparison.Ordinal));
        AssertSummaryMutationRejected(
            "renamed summary label",
            raw.Replace(
                "| Certification notes | 3984 | PodWin ceiling 4,000; no verified Partner Center limit |",
                "| Certification summary | 3984 | PodWin ceiling 4,000; no verified Partner Center limit |",
                StringComparison.Ordinal));
        AssertSummaryMutationRejected(
            "certification limit cell changed",
            raw.Replace(
                "| Certification notes | 3984 | PodWin ceiling 4,000; no verified Partner Center limit |",
                "| Certification notes | 3984 | 10,000 characters |",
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
            // The dialogs' Close-role button is labeled with ShellDialogCancel (Cancel, Abbrechen, ...).
            var (consentFocusFact, closeFocusFact, staleLabel) = locale switch
            {
                "en-US" => ("stop moving focus to Cancel three seconds after first focusing it",
                    "now open with keyboard focus on Cancel", "Close"),
                "de-DE" => ("nicht erneut auf Abbrechen, nachdem",
                    "öffnen sich jetzt mit dem Tastaturfokus auf Abbrechen", "Schließen"),
                "es-ES" => ("dejan de mover el foco a Cancelar tres segundos después de enfocar Cancelar",
                    "ahora se abren con el foco del teclado en Cancelar", "Cerrar"),
                "fr-FR" => ("cessent de déplacer le focus vers Annuler trois secondes après qu’Annuler a reçu",
                    "s’ouvrent désormais avec le focus clavier sur Annuler", "Fermer"),
                "ja-JP" => ("キャンセルボタンが初めてフォーカスを受けてから3秒後には、キャンセルボタンへフォーカスを移動しなくなります",
                    "キャンセルボタンにキーボードフォーカスがある状態で開くようになりました", "閉じる"),
                _ => throw new InvalidOperationException(locale)
            };
            Assert.Contains(consentFocusFact, whatsNew, StringComparison.Ordinal);
            Assert.Contains(closeFocusFact, whatsNew, StringComparison.Ordinal);
            Assert.DoesNotContain(staleLabel, whatsNew, StringComparison.Ordinal);
            foreach (var fact in new[] { "x64", "Arm64", "24H2", "26100", "26200", "26300",
                         "3.0.3", "3.0.4", "3.0.5" })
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

    [Fact]
    public void StoreNetworkDeleteAndUnassignedShortcutTextMatchesAllLocales()
    {
        AssertNetworkDeleteAndShortcutFacts();

        AssertNetworkTextMutationRejected(
            "English network read-only copy",
            Read("store-submission", "en-US.md"),
            Read("store-submission", "en-US.md").Replace(
                "Browse networks and delete unused networks in a running PodWin-owned session with consent",
                "List and inspect networks read-only in a running PodWin-owned session",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "English network unused wording dropped",
            Read("store-submission", "en-US.md"),
            Read("store-submission", "en-US.md").Replace(
                "Browse networks and delete unused networks",
                "Browse networks and delete networks",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "German missing Ctrl+7 and Ctrl+8 sentence",
            Read("store-submission", "de-DE.md"),
            Read("store-submission", "de-DE.md").Replace(
                "Ctrl+7 und Ctrl+8 sind nicht zugewiesen.",
                "Ctrl+7 and Ctrl+8 are unassigned.",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "Spanish read-only network copy",
            Read("store-submission", "es-ES.md"),
            Read("store-submission", "es-ES.md").Replace(
                "Examina y elimina redes no utilizadas",
                "Lista e inspecciona redes de solo lectura",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "Spanish description unused wording dropped",
            Read("store-submission", "es-ES.md"),
            Read("store-submission", "es-ES.md").Replace(
                "Examina y elimina redes no utilizadas",
                "Examina y elimina redes",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "French description unused wording dropped",
            Read("store-submission", "fr-FR.md"),
            Read("store-submission", "fr-FR.md").Replace(
                "Parcourez et supprimez les réseaux inutilisés",
                "Parcourez et supprimez les réseaux",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "Japanese description unused wording dropped",
            Read("store-submission", "ja-JP.md"),
            Read("store-submission", "ja-JP.md").Replace(
                "未使用のネットワーク",
                "ネットワーク",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "Spanish consent wording dropped",
            Read("store-submission", "es-ES.md"),
            Read("store-submission", "es-ES.md").Replace(
                "con consentimiento",
                "sin consentimiento",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "French consent wording dropped",
            Read("store-submission", "fr-FR.md"),
            Read("store-submission", "fr-FR.md").Replace(
                "avec consentement",
                "sans consentement",
                StringComparison.Ordinal));
        AssertNetworkTextMutationRejected(
            "README missing network Delete",
            Read("README.rst"),
            Read("README.rst").Replace(
                "Read networks and delete unused networks for the PodWin-owned session with consent.",
                "Read networks for the PodWin-owned session.",
                StringComparison.Ordinal));

        static void AssertNetworkTextMutationRejected(string name, string original, string mutated)
        {
            Assert.NotEqual(original, mutated);
            try
            {
                var readme = mutated == Read("README.rst") ? mutated : Read("README.rst");
                if (name is "English network read-only copy" or "English network unused wording dropped")
                {
                    AssertNetworkDeleteAndShortcutFacts(
                        mutated,
                        Read("store-submission", "de-DE.md"),
                        Read("store-submission", "es-ES.md"),
                        Read("store-submission", "fr-FR.md"),
                        Read("store-submission", "ja-JP.md"),
                        readme);
                }
                else if (name == "German missing Ctrl+7 and Ctrl+8 sentence")
                {
                    AssertNetworkDeleteAndShortcutFacts(
                        Read("store-submission", "en-US.md"),
                        mutated,
                        Read("store-submission", "es-ES.md"),
                        Read("store-submission", "fr-FR.md"),
                        Read("store-submission", "ja-JP.md"),
                        readme);
                }
                else if (name == "Spanish read-only network copy")
                {
                    AssertNetworkDeleteAndShortcutFacts(
                        Read("store-submission", "en-US.md"),
                        Read("store-submission", "de-DE.md"),
                        mutated,
                        Read("store-submission", "fr-FR.md"),
                        Read("store-submission", "ja-JP.md"),
                        readme);
                }
                else if (name.StartsWith("Spanish ", StringComparison.Ordinal))
                {
                    AssertNetworkDeleteAndShortcutFacts(
                        Read("store-submission", "en-US.md"),
                        Read("store-submission", "de-DE.md"),
                        mutated,
                        Read("store-submission", "fr-FR.md"),
                        Read("store-submission", "ja-JP.md"),
                        readme);
                }
                else if (name.StartsWith("French ", StringComparison.Ordinal))
                {
                    AssertNetworkDeleteAndShortcutFacts(
                        Read("store-submission", "en-US.md"),
                        Read("store-submission", "de-DE.md"),
                        Read("store-submission", "es-ES.md"),
                        mutated,
                        Read("store-submission", "ja-JP.md"),
                        readme);
                }
                else if (name.StartsWith("Japanese ", StringComparison.Ordinal))
                {
                    AssertNetworkDeleteAndShortcutFacts(
                        Read("store-submission", "en-US.md"),
                        Read("store-submission", "de-DE.md"),
                        Read("store-submission", "es-ES.md"),
                        Read("store-submission", "fr-FR.md"),
                        mutated,
                        readme);
                }
                else
                {
                    AssertNetworkDeleteAndShortcutFacts(
                        Read("store-submission", "en-US.md"),
                        Read("store-submission", "de-DE.md"),
                        Read("store-submission", "es-ES.md"),
                        Read("store-submission", "fr-FR.md"),
                        Read("store-submission", "ja-JP.md"),
                        mutated);
                }
            }
            catch (Xunit.Sdk.XunitException)
            {
                return;
            }
            Assert.Fail($"{name} mutation was accepted.");
        }
    }

    [Fact]
    public void LocalizedStoreVolumeTextMatchesDeleteContract()
    {
        var locales = new[]
        {
            new
            {
                File = "en-US.md",
                DeletePhrase = "unused volumes",
                FeatureDelete = "Browse volume inventory and details, and delete unused volumes with consent",
                FeatureLimits = "Keep volume creation",
                FeatureLimitsFull = "Keep volume creation, in-use removal, force removal, pruning and reclamation unavailable",
                CannotSentence = "PodWin cannot create volumes, remove in-use volumes, force-remove volumes, prune volumes, or reclaim VHDX or disk space.",
                RequirementSentence = "Volume Delete uses the CLI route and requires Windows 11 24H2 (build 26100) or later, and WSLc client 3.0.3 or later.",
                StaleDescription = "PodWin cannot create volumes, remove or reclaim volumes",
                StaleFeature = "Keep the volume inventory read-only",
                StaleVolumePhrase = "read-only volume inventory"
            },
            new
            {
                File = "de-DE.md",
                DeletePhrase = "ungenutzte Volumes",
                FeatureDelete = "Durchsuche Volumeinventare und -details und lösche ungenutzte Volumes mit Zustimmung",
                FeatureLimits = "Biete keine Volume-Erstellung",
                FeatureLimitsFull = "Biete keine Volume-Erstellung, kein Entfernen verwendeter Volumes, kein erzwungenes Entfernen, keine Bereinigung und keine Rückgewinnung an",
                CannotSentence = "PodWin kann keine Volumes erstellen, verwendete Volumes entfernen, Volumes erzwungen entfernen, Volumes bereinigen oder VHDX- bzw. Datenträgerspeicherplatz zurückfordern.",
                RequirementSentence = "Volume Delete verwendet die CLI-Route und erfordert Windows 11 24H2 (Build 26100) oder höher sowie den WSLc-Client 3.0.3 oder höher.",
                StaleDescription = "PodWin kann keine Volumes erstellen, entfernen oder zurückfordern.",
                StaleFeature = "Halte das Volumeinventar schreibgeschützt und unverändert",
                StaleVolumePhrase = "schreibgeschützte Volume"
            },
            new
            {
                File = "es-ES.md",
                DeletePhrase = "volúmenes no utilizados",
                FeatureDelete = "Examina inventarios y detalles de volúmenes y elimina volúmenes no utilizados con consentimiento",
                FeatureLimits = "No permite crear volúmenes",
                FeatureLimitsFull = "No permite crear volúmenes, quitar volúmenes en uso, forzar su eliminación, limpiar ni reclamar espacio",
                CannotSentence = "PodWin no puede crear volúmenes, quitar volúmenes en uso, forzar la eliminación de volúmenes, limpiar volúmenes ni reclamar espacio en VHDX o del disco.",
                RequirementSentence = "Volume Delete utiliza la ruta de la CLI y requiere Windows 11 24H2 (compilación 26100) o posterior, y el cliente WSLc 3.0.3 o posterior.",
                StaleDescription = "PodWin no puede crear, quitar ni reclamar volúmenes",
                StaleFeature = "Mantiene intacto el inventario de volúmenes en solo lectura",
                StaleVolumePhrase = "volúmenes de solo lectura"
            },
            new
            {
                File = "fr-FR.md",
                DeletePhrase = "volumes inutilisés",
                FeatureDelete = "Parcourir les inventaires et détails des volumes et supprimer les volumes inutilisés avec consentement",
                FeatureLimits = "Ne pas proposer la création de volumes",
                FeatureLimitsFull = "Ne pas proposer la création de volumes, la suppression de volumes en cours d'utilisation, la suppression forcée, le nettoyage ni la récupération d'espace",
                CannotSentence = "PodWin ne peut pas créer de volumes, supprimer des volumes en cours d'utilisation, supprimer de force des volumes, nettoyer les volumes ni récupérer l'espace VHDX ou disque.",
                RequirementSentence = "Volume Delete utilise la route CLI et nécessite Windows 11 24H2 (build 26100) ou ultérieur, ainsi que le client WSLc 3.0.3 ou ultérieur.",
                StaleDescription = "PodWin ne peut pas créer, supprimer ou récupérer des volumes",
                StaleFeature = "Conserver l'inventaire des volumes en lecture seule et intact",
                StaleVolumePhrase = "volumes en lecture seule"
            },
            new
            {
                File = "ja-JP.md",
                DeletePhrase = "未使用のボリューム",
                FeatureDelete = "ボリュームのインベントリと詳細を参照し、同意を得て未使用のボリュームを削除",
                FeatureLimits = "ボリュームの作成",
                FeatureLimitsFull = "ボリュームの作成、使用中のボリュームの削除、強制削除、クリーンアップ、領域の回収は提供しない",
                CannotSentence = "PodWinはボリュームの作成、使用中のボリュームの削除、ボリュームの強制削除、ボリュームのクリーンアップ、VHDXまたはディスク領域の回収を行えません。",
                RequirementSentence = "Volume DeleteはCLIルートを使用し、Windows 11 24H2（ビルド26100）以降およびWSLcクライアント3.0.3以降が必要です。",
                StaleDescription = "PodWinはボリュームを作成、削除、再利用できません",
                StaleFeature = "ボリュームインベントリを読み取り専用かつ完全な状態で維持",
                StaleVolumePhrase = "ボリュームのインベントリと詳細は読み取り専用"
            }
        };

        foreach (var locale in locales)
        {
            var raw = Read("store-submission", locale.File);
            var description = FirstTextBlock(raw, "## Description");
            var features = TextLines(FirstTextBlock(raw, "## Feature bullets"));

            Assert.Contains(locale.DeletePhrase, description);
            Assert.Contains(locale.FeatureDelete, features);
            Assert.Contains(features, feature =>
                feature.Contains(locale.FeatureLimits, StringComparison.Ordinal));
            Assert.True(features.Any(feature =>
                feature.Equals(locale.FeatureLimitsFull, StringComparison.Ordinal)),
                $"{locale.File}: Product-features limits bullet");
            Assert.True(description.Contains(locale.CannotSentence, StringComparison.Ordinal),
                $"{locale.File}: full cannot sentence");
            Assert.True(description.Contains(locale.RequirementSentence, StringComparison.Ordinal),
                $"{locale.File}: requirement wording");
            var volumeDescriptionLine = description
                .Split('\n')
                .Single(line => line.Contains(locale.DeletePhrase, StringComparison.Ordinal));
            Assert.Contains("Volume Delete", volumeDescriptionLine);
            Assert.Contains("24H2", volumeDescriptionLine);
            Assert.Contains("26100", volumeDescriptionLine);
            Assert.Contains("3.0.3", volumeDescriptionLine);
            Assert.DoesNotContain(locale.StaleDescription, description);
            Assert.DoesNotContain(locale.StaleFeature, features);
            Assert.DoesNotContain(locale.StaleVolumePhrase, description);

            Assert.True(description.Length <= 10_000,
                $"{locale.File} Description has {description.Length} characters.");
            foreach (var feature in features)
                Assert.True(feature.Length <= 200,
                    $"{locale.File} feature exceeds 200 characters: {feature}");
        }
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
        Assert.Contains("The removal steps are in the app's User Guide and on the PodWin website.",
            Flat(FirstTextBlock(raw, "### Description")), StringComparison.Ordinal);
    }

    [Fact]
    public void StoreListingScreenshotPlanUsesNativeSmokeFictionalData()
    {
        var raw = Read("docs", "distribution", "store-listing.md");
        var plan = Flat(HeadingSection(raw, "## Screenshot and asset plan"));

        Assert.Contains("fake-runtime NativeSmoke build", plan, StringComparison.Ordinal);
        Assert.Contains("1920 × 1080 PNG", plan, StringComparison.Ordinal);
        Assert.Contains("session name is \"UI smoke\"", plan, StringComparison.Ordinal);
        Assert.Contains("real-WSLc Store-build captures", plan, StringComparison.Ordinal);
        Assert.Contains("follow-up after the first submission", plan, StringComparison.Ordinal);
        AssertOrdered(
            plan,
            "containers-light.png",
            "container-logs-dark.png",
            "session-flyout-light.png",
            "images-light.png",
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
        Assert.Contains(resources["AgentSandboxesCopyConfig.Content"], notes, StringComparison.Ordinal);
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
                shortDescription.Replace("review logs;", "review logs https://x.co;",
                    StringComparison.Ordinal)));
        AssertMutationRejected("URL in feature bullet", raw,
            ReplaceBlock(raw, features,
                features.Replace("Open the built-in User Guide",
                    "Open the built-in User Guide at https://example.invalid",
                    StringComparison.Ordinal)));

        const string dockerDisclaimer =
            "This is not a Docker client: PodWin makes no Docker API, Kubernetes, or Docker compatibility claims.";
        const string flippedDisclaimer =
            "This is a Docker client: PodWin provides Docker API, Kubernetes, and Docker compatibility.";
        AssertMutationRejected("flipped Docker disclaimer", raw,
            ReplaceBlock(raw, description,
                description.Replace(dockerDisclaimer, flippedDisclaimer, StringComparison.Ordinal)));

        AssertMutationRejected("Docker replacement feature", raw,
            ReplaceBlock(raw, features,
                features + "\nUse PodWin as a Docker replacement"));

        AssertMutationRejected("URL-prefixed requirements", raw,
            ReplaceBlock(raw, description,
                description.Replace("Requirements:", "PodWin overview:", StringComparison.Ordinal)
                    .Insert(0, "https://example.invalid ")));
        AssertMutationRejected("email in description", raw,
            ReplaceBlock(raw, description,
                description + "\nContact broken@example.invalid"));
        AssertMutationRejected("requirements not first", raw,
            ReplaceBlock(raw, description,
                "PodWin is ready.\n\n" + description.Replace("Requirements:", "", StringComparison.Ordinal)));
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
        AssertMutationRejected("listener on by default", raw,
            ReplaceBlock(raw, description,
                description.Replace("The MCP listener is off by default.",
                    "The MCP listener is on by default.", StringComparison.Ordinal)));
        AssertMutationRejected("agent request treated as consent", raw,
            ReplaceBlock(raw, description,
                description.Replace("never treats an agent request as user consent",
                    "often treats an agent request as user consent", StringComparison.Ordinal)));
        AssertMutationRejected("internet-enabled sandbox feature", raw,
            ReplaceBlock(raw, features,
                features.Replace("network-disabled Agent Sandboxes",
                    "internet-enabled Agent Sandboxes", StringComparison.Ordinal)));
        AssertMutationRejected("PodWin deletes retained data", raw,
            ReplaceBlock(raw, description,
                description.Replace("PodWin never deletes them",
                    "PodWin often deletes them", StringComparison.Ordinal)));
        AssertMutationRejected("five MCP tools", raw,
            ReplaceBlock(raw, description,
                description.Replace("exposes four tools", "exposes five tools",
                    StringComparison.Ordinal)));
        AssertMutationRejected("reviewed build scope changed to later", raw,
            ReplaceBlock(raw, certification,
                certification.Replace(
                    "Windows 11 24H2 (build 26100) or later",
                    "Windows 11 24H2 (build 26400) or later", StringComparison.Ordinal)));
        AssertMutationRejected("website removal steps omitted", raw,
            ReplaceBlock(raw, description,
                description.Replace("and on the PodWin website", "only in the app",
                    StringComparison.Ordinal)));

        const string agentPermissionFeature =
            "Require fresh confirmation for MCP create, execute and destroy; agent requests never grant permission";
        var flippedAgentPermissionFeature =
            agentPermissionFeature.Replace("never", "often", StringComparison.Ordinal);
        Assert.Equal(agentPermissionFeature.Length, flippedAgentPermissionFeature.Length);
        AssertMutationRejected("feature agent requests often grant permission", raw,
            ReplaceBlock(raw, features,
                features.Replace(agentPermissionFeature, flippedAgentPermissionFeature,
                    StringComparison.Ordinal)));

        const string listenerFeature = "Keep the MCP listener off by default and require consent";
        var flippedListenerFeature =
            listenerFeature.Replace("off by", "on  by", StringComparison.Ordinal);
        Assert.Equal(listenerFeature.Length, flippedListenerFeature.Length);
        AssertMutationRejected("feature listener on by default", raw,
            ReplaceBlock(raw, features,
                features.Replace(listenerFeature, flippedListenerFeature,
                    StringComparison.Ordinal)));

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
            "What's new must not be empty for the 1.6.0 update.");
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
            "| Short description | 243 | 270 recommended; 1,000 allowed |",
            summary,
            StringComparison.Ordinal);
        Assert.Contains("| Description | 4513 | 10,000 |", summary,
            StringComparison.Ordinal);
        Assert.Contains(
            "| Product features | 20 entries; 1,473 characters without newlines |",
            summary,
            StringComparison.Ordinal);
        Assert.Contains(
            "| Keywords | 7 terms; 14 words | 7 terms; 40 per term; 21 words |",
            summary,
            StringComparison.Ordinal);
        Assert.Contains(
            "| What's new | 864 | 1,500 characters |",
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
            "| Certification notes | 3984 | PodWin ceiling 4,000; no verified Partner Center limit |",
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
        var whatsNew = FirstTextBlock(raw, "### What's new");
        var certification = FirstTextBlock(raw, "### Notes for certification");
        Assert.Equal(
            ["WSLc", "WSL containers", "container browser", "MCP server",
                "AI agent sandbox", "container logs", "OCI containers"],
            TextLines(keywords));

        var firstParagraph = description.Split("\n\n", 2)[0];
        const string requirements = "Requirements: PodWin requires Microsoft WSLc client 3.0.3 or later and has tested with WSLc 3.0.3, 3.0.4 and 3.0.5. Newer WSLc versions are not blocked. After successful discovery, PodWin shows the informational \"Newer than tested\" notice and never blocks, including when the Windows build is newer than the builds PodWin reviewed. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown. PodWin runs on x64 and Arm64 PCs with Windows 11 24H2 (build 26100) or later. Install Microsoft WSL 2.9.3 or later and the WSLc client and installed runtime separately. PodWin-owned sessions, image pull and Agent Sandboxes are SDK-owner routes that require Windows 11 build 26100 or later, and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200. On build 26300 and later, installed runtime 3.0.3 or later is required. The exact SDK package remains pinned to 3.0.3. Ordinary container actions use the SDK-owner route and keep every SDK gate, plus the WSLc client 3.0.3 or later floor. Agent Sandbox streaming also requires installed WSLc runtime 3.0.5 or later on every build. CLI-route reads and image, network and volume removal require Windows 11 24H2 (build 26100) or later, and WSLc client 3.0.3 or later.";
        Assert.Equal(requirements, firstParagraph);
        Assert.Contains("wslVersion < new Version(2, 9, 3)",
            Read("src", "PodWin.Core", "RuntimePrerequisites.cs"), StringComparison.Ordinal);
        var nativeArm64 = HostArchitecture.Map(Architecture.Arm64, Architecture.Arm64);
        Assert.Equal(RuntimeArchitecture.Arm64, nativeArm64);
        var armCapabilities = RuntimeCapabilities.Evaluate(new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", "3.0.3", 26300, nativeArm64, RuntimeChannel.Store));
        Assert.All(armCapabilities, capability =>
            Assert.DoesNotContain("architecture",
                string.Join(" ", capability.UnavailableReasons), StringComparison.OrdinalIgnoreCase));
        var unknownCapabilities = RuntimeCapabilities.Evaluate(new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", "3.0.3", 26300, RuntimeArchitecture.Unknown, RuntimeChannel.Store));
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
        Assert.Contains($"build {minVersionParts[2]}", firstParagraph, StringComparison.OrdinalIgnoreCase);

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
        Assert.Contains("PodWin refused this MCP sidecar", description,
            StringComparison.Ordinal);
        Assert.Contains("Ctrl+K opens the Command Palette from anywhere in the main window",
            description, StringComparison.Ordinal);
        Assert.Contains(
            "Use Ctrl+1 through Ctrl+6 for page navigation and Ctrl+, for Settings; Ctrl+7 and Ctrl+8 are unassigned.",
            description,
            StringComparison.Ordinal);
        Assert.Contains(
            "Navigate with Ctrl+K, Ctrl+1 through Ctrl+6, and Ctrl+,",
            features,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Ctrl+1 through Ctrl+8", defaultCopy, StringComparison.Ordinal);
        Assert.Contains("Turn Start at sign-in on or off in Settings > Updates and startup",
            description, StringComparison.Ordinal);
        Assert.Contains("Microsoft Store manages updates", description,
            StringComparison.Ordinal);
        Assert.Contains("Ctrl+1", description, StringComparison.Ordinal);
        Assert.Contains("Ctrl+6", description, StringComparison.Ordinal);
        Assert.Contains("Ctrl+,", description, StringComparison.Ordinal);
        Assert.Contains("WSLc 3.0.5", description, StringComparison.Ordinal);
        Assert.Contains(
            "From the Images page, start a container from a local image.",
            description,
            StringComparison.Ordinal);
        Assert.Contains(
            "start a local image with review and confirmation",
            features,
            StringComparison.Ordinal);
        Assert.Contains(
            "Consent dialogs stop moving focus to Cancel three seconds after first focusing it",
            whatsNew,
            StringComparison.Ordinal);
        Assert.Contains(
            "From Images, run a local image. Review and confirm in the dialog; nothing starts before confirmation, with no elevation.",
            certification,
            StringComparison.Ordinal);
        var toolCountWord = CountWord(SandboxToolSchemas.CreateTools().Count);
        Assert.Contains($"exposes {toolCountWord} tools", description, StringComparison.Ordinal);
        Assert.Contains($"Expose {toolCountWord} MCP tools", features, StringComparison.Ordinal);
        Assert.Contains("The MCP listener is off by default", description, StringComparison.Ordinal);
        Assert.Contains("PodWin never treats an agent request as user consent", description,
            StringComparison.Ordinal);
        Assert.Contains(
            $"asks \"{LocalizationTests.English.GetString("AgentSandboxesEnableDialogTitle")}\" and requires " +
            $"\"{LocalizationTests.English.GetString("AgentSandboxesEnableDialogPrimary")}\"",
            description, StringComparison.Ordinal);
        Assert.Contains("never deletes them", description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("networking disabled", description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("network-disabled Agent Sandboxes", features, StringComparison.Ordinal);
        Assert.DoesNotContain("internet-enabled", defaultCopy, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no background polling", description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("zero telemetry", Flat(raw), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("private WSLc session containers", description, StringComparison.Ordinal);
        Assert.Contains("Kill Switch stops one exact sandbox with one click and no confirmation dialog",
            description, StringComparison.Ordinal);
        Assert.Contains(
            "Keep the MCP listener off by default and require consent",
            features, StringComparison.Ordinal);
        Assert.Contains(
            "Require fresh confirmation for MCP create, execute and destroy; agent requests never grant permission",
            features, StringComparison.Ordinal);
        var sandboxCapability = LocalizationTests.English.GetString("AgentSandboxesCapability");
        var isolationCaveat = sandboxCapability.Substring(
            sandboxCapability.IndexOf("Isolation has not been independently qualified",
                StringComparison.Ordinal));
        Assert.Contains(isolationCaveat, description, StringComparison.Ordinal);
        Assert.Contains(
            "This is not a Docker client: PodWin makes no Docker API, Kubernetes, or Docker compatibility claims.",
            description, StringComparison.Ordinal);
        Assert.DoesNotContain("Docker", features, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WinUI 3", defaultCopy, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"(?i)\bmanage(?:s|d)?\s+(?:WSLc\s+)?containers\b", defaultCopy);
        Assert.Contains("browse, filter, sort and inspect containers", shortDescription,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("View bounded container logs", features, StringComparison.Ordinal);
        Assert.Contains("Open published loopback ports", features, StringComparison.Ordinal);
        Assert.Contains(
            "| Container logs and Follow | Available on Windows 11 build 26100 or later; newer WSLc versions are not blocked, and a client newer than 3.0.5 or an unreviewed Windows build shows the informational " +
            "notice after successful discovery | Describe bounded logs and Follow |",
            Flat(HeadingSection(raw, "## Accuracy review")), StringComparison.Ordinal);
        Assert.Contains(
            "| Compose files | No top-level destination; not loaded or run | " +
            "State the limitation in About and keep Compose out of paste-ready feature copy |",
            Flat(HeadingSection(raw, "## Accuracy review")), StringComparison.Ordinal);
        Assert.Contains(
            "| Page shortcuts | Ctrl+1 through Ctrl+6 and Ctrl+, are assigned; Ctrl+7 and Ctrl+8 are unassigned | " +
            "List Ctrl+K, the assigned shortcuts, and the two inert keys in the paste copy and shortcut map |",
            Flat(HeadingSection(raw, "## Accuracy review")), StringComparison.Ordinal);
        Assert.Contains(
            "| Volume inventory and Delete | Reads and Delete use WSLc 3.0.3 or later with Windows 11 24H2 (build 26100) or later | State " +
            "redacted values, unused-volume consent and confirmation, and no create, in-use removal, force removal, pruning or reclamation |",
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
        var directPaths = new[]
        {
            @"%LOCALAPPDATA%\PodWin.Sessions.Direct",
            @"%LOCALAPPDATA%\PodWin.Sandboxes.Direct"
        };

        Assert.Contains("kept outside the package", description, StringComparison.Ordinal);
        Assert.Contains("Owned-session data survives session termination, uninstall, and Reset",
            description, StringComparison.Ordinal);
        Assert.Contains("sandbox data survives Destroy, uninstall, and Reset", description,
            StringComparison.Ordinal);
        Assert.Contains("PodWin never deletes them", description, StringComparison.Ordinal);
        Assert.Contains(removal, description, StringComparison.Ordinal);
        foreach (var section in new[] { privacy, certification })
        {
            Assert.Contains("outside the package", section, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("PodWin never deletes them", section, StringComparison.Ordinal);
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
        foreach (var path in directPaths)
            Assert.Contains(path, privacy, StringComparison.Ordinal);
        foreach (var path in directPaths)
            Assert.DoesNotContain(path, certification, StringComparison.Ordinal);
        Assert.DoesNotContain("owned-session data survives Destroy", description,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("owned-session disk and ownership record survive Destroy", certification,
            StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertStoreListingCertificationNotes(string raw)
    {
        var notes = FirstTextBlock(raw, "### Notes for certification");
        var firstParagraph = notes.Split("\n\n", 2)[0];
        const string scope = "The x64 and Arm64 packages require Windows 11 24H2 (build 26100) or later. Hands-on verification covers x64 and one Arm64 device (build 28000, WSLc 3.1.0). PodWin requires WSLc 3.0.3 or later and has tested WSLc 3.0.3 through 3.0.5. PodWin does not block newer WSLc versions. After successful discovery, it shows the informational \"Newer than tested\" notice when the WSLc client is newer than 3.0.5 or the Windows build is newer than the reviewed builds; it never blocks. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown. PodWin-owned sessions, image pull, Run and Agent Sandboxes are SDK-owner routes that require Windows 11 build 26100 or later, and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200. On build 26300 and later, installed runtime 3.0.3 or later is required. The exact SDK package remains pinned to 3.0.3. PodWin never installs WSL or WSLc and never changes Windows features.";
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
            "Most user-initiated operations that change state ask for confirmation. Kill Switch is the " +
            "deliberate exception: one click stops the exact owned sandbox with no second dialog and no disk deletion.",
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
        Assert.DoesNotContain("%LOCALAPPDATA%\\PodWin.Sessions.Direct", notes, StringComparison.Ordinal);
        Assert.DoesNotContain("%LOCALAPPDATA%\\PodWin.Sandboxes.Direct", notes, StringComparison.Ordinal);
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
            Read("docs", "user-guide.rst"),
            Read("docs", "distribution", "signing-design.rst"));

        AssertS311aMutationRejected(
            "README relabel reverted",
            Read("docs", "README.rst").Replace(
                "code signing design (superseded)",
                "code signing design",
                StringComparison.Ordinal),
            Read("docs", "user-guide.rst"),
            Read("docs", "distribution", "signing-design.rst"));
        AssertS311aMutationRejected(
            "SDK-gate client floor restored",
            Read("docs", "README.rst"),
            Read("docs", "user-guide.rst").Replace(
                "a recognized architecture, Direct or Store channel, Windows 11 build 26100 or later, the exact SDK package 3.0.3, and the installed-runtime floor",
                "a recognized architecture, Direct or Store channel, Windows 11 build 26100 or later, the exact SDK package 3.0.3, the installed-runtime floor, and the WSLc client 3.0.3 or later floor",
                StringComparison.Ordinal),
            Read("docs", "distribution", "signing-design.rst"));
        AssertS311aMutationRejected(
            "Signing design superseded status removed",
            Read("docs", "README.rst"),
            Read("docs", "user-guide.rst"),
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
                if (File.ReadAllText(file).Contains("1.6.0.0", StringComparison.Ordinal))
                    pinFiles.Add(relative);
            }
        }
        pinFiles.Add("Directory.Build.props");

        var pinListStart = runbook.IndexOf("The complete 1.6.0.0 pin set is:", StringComparison.Ordinal);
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
        Assert.Contains("microsoft-store", checklist, StringComparison.Ordinal);
        Assert.Contains("AZURE_AD_TENANT_ID", checklist, StringComparison.Ordinal);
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
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        var authenticity = Flat(Read("docs", "distribution", "update-authenticity.rst"));
        var userGuide = Flat(Read("docs", "user-guide.rst"));

        Assert.Contains("Release gates: a public repository, anonymous endpoint availability, signed update manifests, and real clean-machine update verification", development, StringComparison.Ordinal);
        Assert.Contains("PodWin applies no Authenticode code signing", development, StringComparison.Ordinal);
        Assert.Contains("Direct builds are unsigned and Microsoft signs the Store package after certification", development, StringComparison.Ordinal);
        Assert.Contains("The update manifests carry their own signature", development, StringComparison.Ordinal);
        Assert.DoesNotContain("Code signing remains a gate", development, StringComparison.Ordinal);
        Assert.DoesNotContain("signed release assets", development, StringComparison.Ordinal);
        Assert.DoesNotContain("private repository", development, StringComparison.Ordinal);

        Assert.Contains("Store package signing and signed update manifest verification remain release controls", troubleshooting, StringComparison.Ordinal);
        Assert.DoesNotContain("Code signing and native update verification remain release gates", troubleshooting, StringComparison.Ordinal);

        Assert.Contains("Authenticode signing of Direct executables is out of scope", authenticity, StringComparison.Ordinal);
        Assert.Contains("The signed whole-package manifest is the package authorization and authenticity control for Direct updates", authenticity, StringComparison.Ordinal);
        Assert.Contains("Direct executables are unsigned", authenticity, StringComparison.Ordinal);
        Assert.Contains("The Microsoft Store signs the Store package after certification", authenticity, StringComparison.Ordinal);
        Assert.Contains("the signed update manifest is the authenticity control for Direct updates", authenticity, StringComparison.Ordinal);
        Assert.DoesNotContain("Authenticode remains defense in depth", authenticity, StringComparison.Ordinal);

        Assert.Contains("Store package signing and signed update manifest verification remain release controls", userGuide, StringComparison.Ordinal);
        Assert.DoesNotContain("Signing and native update verification remain release gates", userGuide, StringComparison.Ordinal);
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
        Assert.Contains("version ``v0.4.4`` is checked on the owner's first publishing run", runbook);
        Assert.Contains("updated only through a reviewed change", runbook);
        Assert.Contains("If ``store-publish.yml`` is used outside the release process, run it before staging any Partner Center listing or release-note edits.", runbook);
        Assert.Contains("``msstore publish`` discards the pending draft", runbook);
        Assert.Contains(
            "Store credentials are not stored in GitHub unless the owner completes the optional update setup, and even then the workflow can only create drafts.",
            runbook);
        Assert.Contains("The ``microsoft-store`` GitHub environment already exists.", runbook);
        Assert.Contains(
            "Both ``tools\\Test-StorePayload.ps1`` and ``tools\\New-StoreUpload.ps1`` pin",
            runbook);
        Assert.Contains("The complete 1.6.0.0 pin set is:", runbook);
        Assert.Contains("``tools\\Test-StoreStaging.ps1``", runbook);
        Assert.Contains("``tests\\PodWin.Core.Tests\\StoreManifestAssetContractTests.cs``", runbook);
        Assert.Contains("``tests\\PodWin.Core.Tests\\StoreBundleContractTests.cs``", runbook);
        Assert.Contains("``tests\\PodWin.Core.Tests\\DocsContractTests.cs``", runbook);
        Assert.Contains("``docs\\distribution\\store-listing.md``", runbook);
        Assert.Contains(
            "``store-publish.yml`` is not part of the release process until #296 aligns it with the release asset and its WACK evidence",
            runbook);
        Assert.Contains(
            "The owner must not use ``store-publish.yml`` for a release",
            runbook);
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
            "dispatch ``store-publish.yml`` or stage the manual upload",
            runbook);
        Assert.DoesNotContain(
            "Before using that route, dispatch ``wack.yml`` for the same",
            runbook);
        Assert.Contains("$identity.Version -cne '1.6.0.0'", runbook);
        Assert.Contains("bump ``<Version>`` in ``Directory.Build.props``", runbook);
        Assert.Contains("``Identity/Version``", runbook);
        Assert.Contains("``src\\PodWin.App\\Package.appxmanifest``", runbook);
        Assert.Contains("replace both ``1.6.0.0`` script pins together", runbook);
        Assert.Contains("Revision must remain ``0``.", runbook);

        Assert.Contains("<Version>1.6.0</Version>",
            Read("Directory.Build.props"), StringComparison.Ordinal);
        Assert.Contains("Version=\"1.6.0.0\"",
            Read("src", "PodWin.App", "Package.appxmanifest"), StringComparison.Ordinal);
        Assert.Contains("$identity.Version -cne '1.6.0.0'",
            Read("tools", "New-StoreUpload.ps1"), StringComparison.Ordinal);
        Assert.Contains("$identity.Version -cne '1.6.0.0'",
            Read("tools", "Test-StorePayload.ps1"), StringComparison.Ordinal);
        Assert.Contains("The workflow only creates a draft, and the owner reviews and submits it in Partner Center.", runbook);
        foreach (var workflow in new DirectoryInfo(Path.Combine(Root(), ".github", "workflows")).GetFiles("*.yml"))
        {
            if (workflow.Name != "store-publish.yml")
                Assert.DoesNotContain("msstore", File.ReadAllText(workflow.FullName), StringComparison.OrdinalIgnoreCase);
        }

        var publish = Read(".github", "workflows", "store-publish.yml");
        Assert.Matches(@"(?m)^on:\r?\n  workflow_dispatch:\r?\n    inputs:", publish);
        Assert.Matches(@"(?m)^permissions: \{\}$", publish);
        Assert.Contains("environment: microsoft-store", publish);
        Assert.Contains("if: github.ref == 'refs/heads/main' && github.actor == github.repository_owner", publish);
        Assert.Contains("if ($env:CONFIRM -cne '9P48Q1CXZ8KH')", publish);
        AssertExactStoreRunLines(publish);
        AssertStorePublisherAlwaysCreatesDraft(publish);
        Assert.DoesNotContain("${{ secrets.", publish.Split("Configure Microsoft Store Developer CLI")[0]);

        var commandMutations = new[]
        {
            ("Start-Process", "Start-Process -FilePath msstore -ArgumentList 'publish', $regated -Wait",
                "Start-Process -FilePath msstore -ArgumentList 'publish', $regated -Wait"),
            ("path-qualified", @"& 'C:\Program Files\Microsoft\msstore.exe' @arguments",
                @"& 'C:\Program Files\Microsoft\msstore.exe' @arguments"),
            ("Get-Command", "& (Get-Command msstore) @arguments",
                "& (Get-Command msstore) @arguments"),
            ("variable", "$cli = 'msstore'\n          & $cli @arguments",
                "$cli = 'msstore'"),
            ("cmd", "cmd /c msstore publish $regated -id 9P48Q1CXZ8KH --noCommit",
                "cmd /c msstore publish $regated -id 9P48Q1CXZ8KH --noCommit"),
            ("Invoke-Expression", "Invoke-Expression 'msstore publish $regated -id 9P48Q1CXZ8KH --noCommit'",
                "Invoke-Expression 'msstore publish $regated -id 9P48Q1CXZ8KH --noCommit'")
        };
        foreach (var (name, insertion, unexpected) in commandMutations)
        {
            var mutated = publish.Replace(
                "& msstore @arguments",
                "& msstore @arguments\n          " + insertion,
                StringComparison.Ordinal);
            Assert.NotEqual(publish, mutated);
            var error = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
                () => AssertExactStoreRunLines(mutated, name));
            Assert.Contains(
                $"Unexpected msstore line in {name} mutation: {NormalizeWhitespace(unexpected)}",
                error.Message,
                StringComparison.Ordinal);
        }

        var yamlMutations = new[]
        {
            ("literal-comment",
                "      - name: Add a commented literal publish\n"
                + "        run: | # note\n"
                + "          msstore publish $regated -id 9P48Q1CXZ8KH\n",
                "msstore publish $regated -id 9P48Q1CXZ8KH"),
            ("keep-literal",
                "      - name: Add a keep-literal publish\n"
                + "        run: |+\n"
                + "          msstore publish $regated -id 9P48Q1CXZ8KH\n",
                "msstore publish $regated -id 9P48Q1CXZ8KH"),
            ("literal-indent",
                "      - name: Add an indentation-indicated publish\n"
                + "        run: |2\n"
                + "          msstore publish $regated -id 9P48Q1CXZ8KH\n",
                "msstore publish $regated -id 9P48Q1CXZ8KH"),
            ("keep-folded",
                "      - name: Add a keep-folded publish\n"
                + "        run: >+\n"
                + "          msstore publish $regated -id 9P48Q1CXZ8KH\n",
                "msstore publish $regated -id 9P48Q1CXZ8KH"),
            ("plain-multiline",
                "      - name: Add a multiline plain publish\n"
                + "        run: Write-Output before\n"
                + "          msstore publish $regated -id 9P48Q1CXZ8KH\n",
                "msstore publish $regated -id 9P48Q1CXZ8KH"),
            ("flow-mapping",
                "      - { name: Add a flow-mapping publish, run: "
                + "\"msstore publish $regated -id 9P48Q1CXZ8KH\" }\n",
                "- { name: Add a flow-mapping publish, run: "
                + "\"msstore publish $regated -id 9P48Q1CXZ8KH\" }")
        };
        foreach (var (name, step, unexpected) in yamlMutations)
        {
            var mutated = publish + "\n" + step;
            Assert.NotEqual(publish, mutated);
            var error = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
                () => AssertExactStoreRunLines(mutated, name));
            Assert.Contains(
                $"Unexpected msstore line in {name} mutation: {NormalizeWhitespace(unexpected)}",
                error.Message,
                StringComparison.Ordinal);
        }

        var duplicated = publish.Replace(
            "& msstore @arguments",
            "& msstore @arguments\n          & msstore @arguments",
            StringComparison.Ordinal);
        var duplicateError = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertExactStoreRunLines(duplicated, "duplicate"));
        Assert.Contains(
            "Duplicate msstore line in duplicate mutation: & msstore @arguments",
            duplicateError.Message,
            StringComparison.Ordinal);

        void AssertExactStoreRunLines(string value, string mutation = "inventory")
        {
            string[] expected =
            [
                "msstore reconfigure --tenantId $env:TENANT_ID --sellerId $env:SELLER_ID " +
                    "--clientId $env:CLIENT_ID --clientSecret $env:CLIENT_SECRET",
                "if ($LASTEXITCODE -ne 0) { throw 'msstore reconfigure failed.' }",
                "& msstore @arguments",
                "if ($LASTEXITCODE -ne 0) { throw 'msstore publish failed.' }"
            ];
            var actual = value.ReplaceLineEndings("\n")
                .Split('\n')
                .Select(NormalizeWhitespace)
                .Where(line => line.Contains("msstore", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (actual.SequenceEqual(expected, StringComparer.Ordinal))
                return;

            var duplicate = actual
                .GroupBy(line => line, StringComparer.Ordinal)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicate is not null)
            {
                Assert.Fail(
                    "store-publish.yml must contain exactly the four approved msstore lines.\n" +
                    $"Duplicate msstore line in {mutation} mutation: {duplicate.Key}");
            }

            var unexpected = actual.FirstOrDefault(
                line => !expected.Contains(line, StringComparer.Ordinal));
            if (unexpected is null)
            {
                var missing = expected.FirstOrDefault(
                    line => !actual.Contains(line, StringComparer.Ordinal));
                Assert.Fail(
                    "store-publish.yml must contain exactly the four approved msstore lines.\n" +
                    $"Missing approved msstore line in {mutation} mutation: {missing ?? "<unknown>"}");
            }

            Assert.Fail(
                "store-publish.yml must contain exactly the four approved msstore lines.\n" +
                $"Unexpected msstore line in {mutation} mutation: {unexpected}");
        }

        static string NormalizeWhitespace(string line) =>
            Regex.Replace(line.Trim(), @"\s+", " ");
    }

    [Fact]
    public void StorePublishAssertionsStayInOwnerOnlyRunbookContract()
    {
        var source = Read("tests", "PodWin.Core.Tests", "DocsContractTests.cs");
        var ownerStart = source.IndexOf(
            "public void StoreRunbookIsOwnerOnly()",
            StringComparison.Ordinal);
        var wackStart = source.IndexOf(
            "public void ReleaseAndDevelopmentDocsDistinguishAutomatedAndPhysicalWackEvidence()",
            ownerStart,
            StringComparison.Ordinal);

        Assert.True(ownerStart >= 0 && wackStart > ownerStart);
        Assert.Contains(
            "var publish = Read(\".github\", \"workflows\", \"store-publish.yml\");",
            source[ownerStart..wackStart],
            StringComparison.Ordinal);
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

    [Theory]
    [InlineData("extra-publish", "must not contain another certification path")]
    [InlineData("bypass-arguments", "must invoke the Store draft publish as '& msstore @arguments'")]
    [InlineData("strip-noCommit", "must not be modified, filtered, or reassigned")]
    [InlineData("conditional-noCommit", "must include '--noCommit'")]
    [InlineData("list-run-publish", "must invoke the Store draft publish as '& msstore @arguments'")]
    [InlineData("quoted-msstore", "must invoke the Store draft publish as '& msstore @arguments'")]
    [InlineData("start-process", "must invoke the Store draft publish as '& msstore @arguments'")]
    [InlineData("publish-option", "must not contain another certification path")]
    public void StorePublisherRejectsCertificationBypasses(string mutation, string failure)
    {
        var publish = Read(".github", "workflows", "store-publish.yml");
        const string assignment =
            "$arguments = @('publish', $regated, '-id', '9P48Q1CXZ8KH', '--noCommit')";
        var mutated = mutation switch
        {
            "extra-publish" => publish + "\n" +
                "      - name: Add another certification path\n" +
                "        run: msstore submission publish 9P48Q1CXZ8KH\n",
            "bypass-arguments" => publish.Replace(
                "& msstore @arguments",
                "& msstore publish $regated -id 9P48Q1CXZ8KH",
                StringComparison.Ordinal),
            "strip-noCommit" => publish.Replace(
                assignment,
                assignment + "\n          $arguments = @($arguments | Where-Object { $_ -ne '--noCommit' })",
                StringComparison.Ordinal),
            "conditional-noCommit" => publish.Replace(
                assignment,
                "          $arguments = @('publish', $regated, '-id', '9P48Q1CXZ8KH')\n" +
                    "          if ($env:CREATE_DRAFT -eq 'true') { $arguments += '--noCommit' }",
                StringComparison.Ordinal),
            "list-run-publish" => publish + "\n" +
                "      - run: msstore publish $env:RUNNER_TEMP\\regate\\PodWin.msixupload -id 9P48Q1CXZ8KH\n",
            "quoted-msstore" => publish.Replace(
                "& msstore @arguments",
                "& msstore @arguments\n          & 'msstore' publish $regated -id 9P48Q1CXZ8KH",
                StringComparison.Ordinal),
            "start-process" => publish.Replace(
                "& msstore @arguments",
                "& msstore @arguments\n" +
                    "          Start-Process msstore -ArgumentList 'publish', $regated, '-id', '9P48Q1CXZ8KH' -Wait",
                StringComparison.Ordinal),
            "publish-option" => publish.Replace(
                "on:\n",
                "# The CLI's --publish option is forbidden.\non:\n",
                StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        Assert.NotEqual(publish, mutated);

        var error = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertStorePublisherAlwaysCreatesDraft(mutated));
        Assert.Contains(failure, error.Message);
    }

    private static void AssertStorePublisherAlwaysCreatesDraft(string publish)
    {
        var runBlocks = WorkflowRunBlocks(publish);
        Assert.NotEmpty(runBlocks);
        Assert.False(
            Regex.IsMatch(
                publish,
                @"(?im)\b(?:flights\s+)?submission\s+(?:publish|commit)\b|(?<!\w)--publish\b|\bcommit_submission\b"),
            "store-publish.yml must not contain another certification path.");

        var commands = runBlocks.SelectMany(StoreCommands).ToArray();
        var reconfigure = commands
            .Where(command => command.StartsWith("msstore reconfigure", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.True(reconfigure.Length == 1, "store-publish.yml must invoke msstore reconfigure exactly once.");
        var publishCommands = commands.Except(reconfigure, StringComparer.Ordinal).ToArray();
        Assert.True(
            publishCommands.Length == 1
                && publishCommands[0].Equals("& msstore @arguments", StringComparison.Ordinal),
            "store-publish.yml must invoke the Store draft publish as '& msstore @arguments'.");

        const string expectedArguments =
            "$arguments = @('publish', $regated, '-id', '9P48Q1CXZ8KH', '--noCommit')";
        var lines = runBlocks.SelectMany(block => block.Split('\n'))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();
        var assignments = lines
            .Where(line => Regex.IsMatch(line, @"(?:^|[;{}])\s*\$arguments\s*=", RegexOptions.CultureInvariant))
            .ToArray();
        Assert.True(
            assignments.Length == 1,
            "The $arguments array must not be modified, filtered, or reassigned after it is created.");
        Assert.True(
            assignments[0] == expectedArguments,
            "The single $arguments assignment must include '--noCommit'.");

        var assignmentIndex = Array.IndexOf(lines, assignments[0]);
        var laterArgumentUses = lines.Skip(assignmentIndex + 1)
            .Where(line => Regex.IsMatch(
                line,
                @"\barguments\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .ToArray();
        Assert.True(
            laterArgumentUses.SequenceEqual(["& msstore @arguments"], StringComparer.Ordinal),
            "The $arguments array must not be modified, filtered, or reassigned after it is created.");
    }

    private static string[] WorkflowRunBlocks(string workflow)
    {
        var runBlocks = new List<string>();
        foreach (var step in WorkflowText.Steps(workflow))
        {
            var lines = step.Split('\n');
            var runIndex = Array.FindIndex(
                lines,
                line => Regex.IsMatch(line, @"^[ ]+(?:- )?run:\s*"));
            if (runIndex < 0)
                continue;

            var run = Regex.Match(lines[runIndex], @"^(?<indent>[ ]+)(?:- )?run:\s*(?<value>.*)$");
            var value = run.Groups["value"].Value.Trim();
            if (value is not ("|" or "|-" or ">" or ">-"))
            {
                runBlocks.Add(value);
                continue;
            }

            var indentation = lines[runIndex].IndexOf("run:", StringComparison.Ordinal) + 2;
            var body = new List<string>();
            for (var index = runIndex + 1; index < lines.Length; index++)
            {
                var line = lines[index];
                if (line.Length == 0)
                {
                    body.Add(string.Empty);
                    continue;
                }

                var lineIndentation = line.Length - line.TrimStart(' ').Length;
                if (lineIndentation < indentation)
                    break;
                body.Add(line.Substring(indentation));
            }
            runBlocks.Add(string.Join('\n', body));
        }
        return runBlocks.ToArray();
    }

    private static string[] StoreCommands(string runBlock)
    {
        return Regex.Matches(
                runBlock,
                @"(?im)(?:^|[;{}])[ \t]*(?<command>(?:" +
                    @"(?:&[ \t]*)?(?:msstore(?:\.exe)?|'msstore(?:\.exe)?'|""msstore(?:\.exe)?"")[^\r\n;}]*|" +
                    @"Start-Process[ \t]+(?:msstore(?:\.exe)?|'msstore(?:\.exe)?'|""msstore(?:\.exe)?"")[^\r\n;}]*))" +
                @"[ \t]*(?=[;}]|$)")
            .Select(match => match.Groups["command"].Value.Trim())
            .ToArray();
    }

    private static void AssertS311aFacts(string readme, string guide, string design)
    {
        Assert.Contains(
            "`signing-design.rst <distribution/signing-design.rst>`_: code signing design (superseded)",
            Flat(readme),
            StringComparison.Ordinal);
        Assert.Contains(
            "Status: Superseded, not planned.",
            Flat(design),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "keep every SDK gate: a recognized architecture, Direct or Store channel, Windows 11 build 26100 or later, the exact SDK package 3.0.3, the installed-runtime floor, and the WSLc client 3.0.3 or later floor.",
            Flat(guide),
            StringComparison.Ordinal);
        Assert.Contains(
            "ordinary container actions use the SDK-owner route and keep every SDK gate:",
            Flat(guide),
            StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertS311aMutationRejected(
        string name,
        string readme,
        string guide,
        string design)
    {
        try
        {
            AssertS311aFacts(readme, guide, design);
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

    private static void AssertNetworkDeleteAndShortcutFacts(
        string? en = null,
        string? de = null,
        string? es = null,
        string? fr = null,
        string? ja = null,
        string? readme = null)
    {
        en ??= Read("store-submission", "en-US.md");
        de ??= Read("store-submission", "de-DE.md");
        es ??= Read("store-submission", "es-ES.md");
        fr ??= Read("store-submission", "fr-FR.md");
        ja ??= Read("store-submission", "ja-JP.md");
        readme ??= Read("README.rst");

        Assert.Contains("Browse networks and delete unused networks in a running PodWin-owned session with consent",
            en, StringComparison.Ordinal);
        Assert.Contains("Durchsuche Netzwerke und lösche ungenutzte Netzwerke in einer aktiven eigenen PodWin-Sitzung mit Zustimmung.",
            de, StringComparison.Ordinal);
        Assert.Contains("Examina y elimina redes no utilizadas en una sesión propia de PodWin en ejecución, con consentimiento",
            es, StringComparison.Ordinal);
        Assert.Contains("Parcourez et supprimez les réseaux inutilisés dans une session détenue par PodWin en cours d'exécution, avec consentement",
            fr, StringComparison.Ordinal);
        Assert.Contains("実行中のPodWin所有セッションでネットワークを一覧表示・検査し、同意を得て未使用のネットワークを削除",
            ja, StringComparison.Ordinal);

        Assert.Equal(2, Regex.Count(es,
            Regex.Escape("Examina y elimina redes no utilizadas"),
            RegexOptions.CultureInvariant));
        Assert.Equal(2, Regex.Count(fr,
            Regex.Escape("Parcourez et supprimez les réseaux inutilisés"),
            RegexOptions.CultureInvariant));
        Assert.Equal(2, Regex.Count(ja,
            Regex.Escape("未使用のネットワーク"),
            RegexOptions.CultureInvariant));
        Assert.Equal(2, Regex.Count(es,
            Regex.Escape("en una sesión propia de PodWin en ejecución, con consentimiento"),
            RegexOptions.CultureInvariant));
        Assert.Equal(2, Regex.Count(fr,
            Regex.Escape("dans une session détenue par PodWin en cours d'exécution, avec consentement"),
            RegexOptions.CultureInvariant));

        Assert.Contains("Ctrl+7 and Ctrl+8 are unassigned.", en, StringComparison.Ordinal);
        Assert.Contains("Ctrl+7 und Ctrl+8 sind nicht zugewiesen.", de, StringComparison.Ordinal);
        Assert.Contains("Ctrl+7 y Ctrl+8 no están asignados.", es, StringComparison.Ordinal);
        Assert.Contains("Ctrl+7 et Ctrl+8 ne sont pas attribués.", fr, StringComparison.Ordinal);
        Assert.Contains("Ctrl+7とCtrl+8は割り当てられていません。", ja, StringComparison.Ordinal);
        Assert.Contains("Read networks and delete unused networks for the PodWin-owned session with consent.",
            readme, StringComparison.Ordinal);

        Assert.DoesNotContain("List and inspect networks read-only", en, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Liste und prüfe Netzwerke nur lesend", de, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lista e inspecciona redes de solo lectura", es, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("réseaux en lecture seule", fr, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("読み取り専用で一覧表示", ja, StringComparison.OrdinalIgnoreCase);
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
        var lines = readme.Split('\n');
        Assert.True(lines.Length <= 250, $"README.rst has {lines.Length} lines.");

        var headings = new List<string>();
        for (var index = 1; index < lines.Length; index++)
        {
            if (lines[index].Length >= 3 && lines[index].All(c => c == '-') && lines[index - 1].Trim().Length > 0)
                headings.Add(lines[index - 1].Trim());
        }
        var expectedHeadings = new[]
        {
            "What is PodWin", "Features", "Get started", "Safety and privacy", "Documentation",
            "Roadmap", "Contributing", "Acknowledgments", "License"
        };
        Assert.Equal(expectedHeadings, headings);

        Assert.Contains("PodWin is not a Docker Engine client", readme);
        Assert.Contains("PodWin does not load or run Compose files", readme);
        Assert.Contains("Ctrl+7 and Ctrl+8 are unassigned", readme);
        Assert.Contains("Ctrl+1 through Ctrl+6", readme);
        Assert.Contains("Ctrl+, for Settings", readme);
        Assert.Contains("docs/README.rst", readme);
        Assert.Contains("docs/user-guide.rst", readme);
        Assert.Contains("docs/development.rst", readme);
        Assert.Contains("Each sandbox has a cumulative output budget counted in bytes of returned", readme);
        Assert.Contains("* Network allowlisting beyond deny-all, token metering, and owned VHDX disk", readme);
        Assert.Contains("  reclamation for agent sandboxes.", readme);
        Assert.Contains("* Completed accessibility qualification.", readme);
        Assert.DoesNotContain("Direct lifecycle qualification", readme);
        Assert.DoesNotContain("ARM64 Direct lifecycle", readme);
        Assert.DoesNotContain("* Signed Direct releases.", readme);
        Assert.DoesNotContain("Signed releases and a Microsoft Store listing.", readme);
        Assert.DoesNotContain("Arm64 runtime support", readme);
        Assert.DoesNotContain("Native ARM64 support", readme);
        Assert.DoesNotContain("* Container start, stop, restart, and remove.", readme);
        Assert.DoesNotContain("* A terminal and resource-statistics screens.", readme);
        Assert.DoesNotContain("* Volume and network management.", readme);
        Assert.DoesNotContain("* Private registry credentials.", readme);
        Assert.DoesNotContain("* Compose execution.", readme);
        Assert.Contains("docs/user-guide.rst#settings-navigation-and-keyboard", readme);
        Assert.Contains("keyboard shortcuts, navigation, and display settings", readme);
        Assert.DoesNotContain("screen reader", readme);
        Assert.False(Regex.IsMatch(readme, @"(?<![\w/&])#\d+\b"), "README.rst must not reference issues or PRs.");
        Assert.False(Regex.IsMatch(readme, @"\b[0-9a-f]{40}\b"), "README.rst must not contain commit SHAs.");
        foreach (var term in new[] { "first slice", "Remaining:", @".github\agents", "Claude", "Squad" })
            Assert.DoesNotContain(term, readme);

        var docsIndex = Read("docs", "README.rst");
        var usingIndex = docsIndex.IndexOf("Using PodWin", StringComparison.Ordinal);
        var contributorIndex = docsIndex.IndexOf("Contributing and releasing", StringComparison.Ordinal);
        Assert.True(usingIndex >= 0 && contributorIndex > usingIndex);
        var usingSection = docsIndex.Substring(usingIndex, contributorIndex - usingIndex);
        var contributorSection = docsIndex.Substring(contributorIndex);
        Assert.DoesNotContain("accessibility.rst", usingSection);
        Assert.Contains("accessibility.rst", contributorSection);
    }

    [Fact]
    public void PublicDocsStateTheClient305Scope()
    {
        const string reads = "PodWin requires WSLc 3.0.3 or later";
        const string networks = "never blocks";
        const string ownership = "After successful discovery, PodWin shows the informational";
        const string unavailable = "PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions";
        foreach (var text in new[] {
                     Flat(Read("README.rst")),
                     Flat(Read("docs", "troubleshooting.rst")),
                     Flat(Read("docs", "development.rst"))
                 })
        {
            Assert.Contains(reads, text);
            Assert.Contains(networks, text);
            Assert.Contains(ownership, text);
            Assert.Contains(unavailable, text);
        }
        var readme = Flat(Read("README.rst"));
        var troubleshooting = Flat(Read("docs", "troubleshooting.rst"));
        var guide = Flat(Read("docs", "user-guide.rst"));
        var runbook = Flat(Read("docs", "distribution", "installer-lifecycle.rst"));
        var about = Flat(LocalizationTests.English.GetString("AboutNotesQualifiedBody.Text"));
        var architecture = Flat(LocalizationTests.English.GetString("AboutNotesArchitectureBody.Text"));
        foreach (var text in new[] { readme, troubleshooting, guide, about })
        {
            Assert.Contains(
                "owned-session, image-pull and agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later",
                text);
            Assert.Contains(
                "On build 26300 and later, installed runtimes 3.0.3 or later work for those routes",
                text);
        }
        Assert.Contains("The Store bundle contains native x64 and Arm64 packages", readme);
        Assert.Contains("PodWin runs natively on both", readme);
        Assert.DoesNotContain("through emulation", readme, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("The Store bundle contains native x64 and Arm64 packages", guide);
        Assert.Contains("PodWin runs on x64 and Arm64. Hands-on verification covers x64", guide);
        Assert.DoesNotContain("every WSLc operation remains unavailable", guide);
        Assert.Contains("Store bundle has a build 26100 minimum and contains native x64 and Arm64 packages", troubleshooting);
        Assert.Contains("PodWin runs natively on Arm64. Builds newer than the reviewed set show an informational notice", troubleshooting);
        Assert.Contains("Create session and Reconnect are shown in both Direct and Store builds", guide);
        Assert.Contains("exact PodWin-owned session confirmed Running", guide);
        Assert.Contains("network reads only while that exact owned session is confirmed Running", runbook);
        Assert.Contains("after that channel-owned session is confirmed Running", about);
        Assert.Contains("The Store package requires Windows 11 24H2 (build 26100) or later on x64 or ARM64 PCs", architecture);
        Assert.Contains("PodWin runs on x64 and ARM64. Hands-on verification covers x64 and one ARM64 device", architecture);
        Assert.Contains("Newer Windows builds run with an informational notice", architecture);
    }

    [Fact]
    public void Client305CopyKeepsOneShotResourceUsageInEveryReleaseNote()
    {
        const string scope = "PodWin can read one on-demand, session-wide resource usage snapshot of the running containers in the exact PodWin-owned session after consent. This is a single snapshot with no live, auto-refreshing, or streaming stats; runtime metrics that are not reported are shown as \"Not reported\". Open Watch session events from the session status flyout in the title bar. Choose Start watching in the dialog to start the stream; events from before Start are not available. If the stream ends or fails, or the PodWin-owned session or owner changes, the dialog marks the watch disconnected and the timeline incomplete.";
        const string oldScope = "Stats and events are Core-only and are not shown in the UI.";
        string[] oldSnapshotPhrases =
        [
            "snapshot per container",
            "per-container snapshot",
            "each container's snapshot",
            "exact container row",
        ];
        (string Name, string Text)[] releaseNotes =
        [
            ("README", Read("README.rst")),
            ("user guide", Read("docs", "user-guide.rst")),
            ("troubleshooting", Read("docs", "troubleshooting.rst")),
            ("session lifecycle verification", Read("docs", "session-lifecycle-verification.rst")),
            ("development", Read("docs", "development.rst")),
            ("About", LocalizationTests.English.GetString("AboutNotesQualifiedBody.Text")),
        ];

        foreach (var releaseNote in releaseNotes)
        {
            string flat = Flat(releaseNote.Text);
            Assert.Contains(scope, flat, StringComparison.Ordinal);
            Assert.DoesNotContain(oldScope, flat, StringComparison.Ordinal);
            Assert.DoesNotContain("Events remain Core-only.", flat, StringComparison.Ordinal);
            foreach (string oldSnapshotPhrase in oldSnapshotPhrases)
                Assert.DoesNotContain(oldSnapshotPhrase, flat, StringComparison.OrdinalIgnoreCase);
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

    [Fact]
    public void DevelopmentGuideKeepsBuildHeadingsAndEveryTestStartupScenario()
    {
        var text = Read("docs", "development.rst");
        Assert.Matches(@"(?m)^Build and run$", text);
        Assert.Matches(@"(?m)^Continuous integration$", text);
        foreach (var name in new[]
                 {
                     "OwnedSession", "AltF4Close", "OwnedStartFailure", "LateTermination", "MinimumSize", "LargeInventory",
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
                     Flat(Read("README.rst")),
                     Flat(Read("docs", "troubleshooting.rst")),
                 })
        {
            Assert.Contains(logsPath, text);
            Assert.DoesNotContain("Settings > Open logs folder", text);
        }

        var startupPath = $"Settings > {SectionOf(Named("StartupContent"))} > {strings["LaunchAtSignInHeading"]}";
        foreach (var text in new[]
                 {
                     Flat(Read("README.rst")),
                     Flat(Read("docs", "user-guide.rst")),
                     Flat(Read("docs", "troubleshooting.rst")),
                     Flat(Read("docs", "distribution", "store-listing.md")),
                 })
        {
            Assert.Contains(startupPath, text);
            Assert.DoesNotContain("Settings > Start at sign-in", text);
        }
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
