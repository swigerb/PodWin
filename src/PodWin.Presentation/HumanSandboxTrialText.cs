using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public static class HumanSandboxTrialText
{
    internal static string Initial(
        IUiStrings strings, bool channelSupported, bool humanRouteAvailable, bool confirmationAvailable,
        IHumanSandboxTrialAvailability? availability) =>
        !channelSupported || !humanRouteAvailable
            ? Unavailable(strings)
            : !confirmationAvailable
                ? strings.GetString("HumanSandboxTrialConfirmationUnavailable")
            : HumanSandboxTrialQualification.UnavailableText(strings, availability)
                ?? strings.GetString("HumanSandboxTrialReady");

    internal static string Unavailable(IUiStrings strings) =>
        strings.GetString("HumanSandboxTrialUnavailable");
    // What a person is told when the one sandbox slot is not free, or null when it is. A trial's own sandbox keeps the slot until
    // PodWin lets it go, so that says to close PodWin, and "try again later" is only for a holder that can really end. The
    // stopped sandbox of the last trial is no refusal: the review names it, and a confirmed review lets it go first.
    internal static string? SlotRefusal(IUiStrings strings, HumanSandboxTrialSlotHolder holder) => holder switch
    {
        HumanSandboxTrialSlotHolder.Nobody => null,
        HumanSandboxTrialSlotHolder.TrialStopped => null,
        HumanSandboxTrialSlotHolder.TrialRunning => strings.GetString("ImagesTrialResultStillLive"),
        HumanSandboxTrialSlotHolder.TrialEnded => strings.GetString("HumanSandboxTrialSlotHeld"),
        HumanSandboxTrialSlotHolder.Other => strings.GetString("HumanSandboxTrialBusy"),
        _ => throw new ArgumentOutOfRangeException(nameof(holder), holder, null)
    };
    // The trial did not start because PodWin could not let go of the sandbox of the last trial, so that sandbox still holds the
    // slot. The second sentence says what that means and what to do.
    internal static string ReleaseFailed(IUiStrings strings) =>
        strings.GetString("HumanSandboxTrialReleaseFailed") + " " + strings.GetString("HumanSandboxTrialSlotHeld");
    // The notice for an image that is not built for this PC, or null when it is or when nothing is known. It names the
    // processors only when the image says one that PodWin names. The first sentence is the one that the Pull dialog says for the
    // same image, with the same processor names, so that the two places never say it differently. The trial adds that it offers
    // none.
    internal static string? ArchitectureNotice(
        IUiStrings strings, HumanSandboxTrialImage image, RuntimeArchitecture host)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (ImageHostSupport.For(image.Os, image.Architecture, host) != ArchitectureSupport.NotSupported)
            return null;
        var thisPc = ArchitectureName(strings, host);
        var reason = ImageHostSupport.BuiltFor(image.Os, image.Architecture) is var built && built != RuntimeArchitecture.Unknown
            ? Format(strings, "ImagePickerArchitectureNotice", ArchitectureName(strings, built), thisPc)
            : Format(strings, "ImagePickerArchitectureNoticeNone", thisPc);
        return reason + " " + strings.GetString("ImagesTrialArchitectureNoTrial");
    }
    private static string ArchitectureName(IUiStrings strings, RuntimeArchitecture architecture) =>
        strings.GetString(architecture == RuntimeArchitecture.Arm64 ? "ImagePickerArchNameArm64" : "ImagePickerArchNameX64");
    // closes names the stopped sandbox of the last trial when the review also lets it go first. The last field says so, with the
    // short ID that the list of retained sandbox data shows, and where its storage can be removed.
    internal static ConsentContent Consent(
        IUiStrings strings, SandboxConfig config, ImmutableArray<string> argv, HumanSandboxTrialSandbox? closes = null,
        SandboxPrivilegeState privileges = SandboxPrivilegeState.Unknown)
    {
        return new(
            strings.GetString("HumanSandboxTrialConsentTitle"),
            [
                new(strings.GetString("HumanSandboxTrialFieldReference"), config.Image, true),
                new(strings.GetString("HumanSandboxTrialFieldSession"),
                    strings.GetString("HumanSandboxTrialValueSession")),
                new(strings.GetString("HumanSandboxTrialFieldCommand"), string.Join(" ", argv), true),
                new(strings.GetString("HumanSandboxTrialFieldNetwork"),
                    strings.GetString("HumanSandboxTrialValueDenyAll")),
                SandboxPrivileges.Field(strings, privileges),
                new(strings.GetString("HumanSandboxTrialFieldTtl"), Format(
                    strings, "HumanSandboxTrialValueSeconds", config.Limits.RuntimeTtlSeconds)),
                new(strings.GetString("HumanSandboxTrialFieldTimeout"), Format(
                    strings, "HumanSandboxTrialValueSeconds", config.Limits.CommandTimeoutSeconds)),
                new(strings.GetString("HumanSandboxTrialFieldOutput"), Format(
                    strings, "HumanSandboxTrialValueBytes", config.Limits.OutputLimitBytes)),
                new(strings.GetString("HumanSandboxTrialFieldCumulative"), Format(
                    strings, "HumanSandboxTrialValueBytes", config.Limits.CumulativeOutputBudgetBytes)),
                .. ClosesFirst(strings, closes)
            ],
            strings.GetString("HumanSandboxTrialConsentExplanation"),
            strings.GetString("HumanSandboxTrialConsentPrimary"),
            strings.GetString("AgentSandboxConsentCancel"));
    }
    private static ImmutableArray<ConsentField> ClosesFirst(IUiStrings strings, HumanSandboxTrialSandbox? closes) =>
        closes is null
            ? []
            : [new(strings.GetString("HumanSandboxTrialFieldClosesFirst"),
                Format(strings, "HumanSandboxTrialValueClosesFirst", AgentSandboxItemViewModel.ShortId(closes.Id)))];
    internal static string Result(IUiStrings strings, ExecResult result, SandboxTrialProbe? probe = null)
    {
        // The image does not have the program, or its engine could not start it: say so plainly, as the result that it is.
        if (probe is not null && SandboxTrialProbes.IsProgramMissing(result))
            return Format(strings, "HumanSandboxTrialProbeMissing", probe.Program);
        if (probe is not null && SandboxTrialProbes.CouldNotStartProgram(result))
            return Format(strings, "HumanSandboxTrialProbeNotStarted", probe.Program);
        var status = result.ExitCode == 0
            ? strings.GetString("HumanSandboxTrialSucceeded")
            : Format(strings, "HumanSandboxTrialNonzero", result.ExitCode);
        return result.OutputTruncated
            ? status + " " + strings.GetString("HumanSandboxTrialOutputTruncated")
            : status;
    }
    // The review of one trial: the proposal for the probe that the review shows first, and a whole proposal for each other probe.
    // onChosen hears every probe that the person chooses in the review. closes is the stopped sandbox of the last trial that each
    // of the proposals names and lets go of first.
    internal static HumanSandboxTrialProposal Proposal(
        IUiStrings strings, SandboxConfig config, SandboxTrialProbe initial,
        Action<SandboxTrialProbe>? onChosen = null, HumanSandboxTrialSandbox? closes = null,
        SandboxPrivilegeState privileges = SandboxPrivilegeState.Unknown)
    {
        HumanSandboxTrialProposal Build(SandboxTrialProbe probe) =>
            new(config, probe.Argv, Consent(strings, config, probe.Argv, closes, privileges))
            { Probe = probe, OnProbeChosen = onChosen, Closes = closes };
        return Build(initial) with
        {
            Alternatives = [.. SandboxTrialProbes.All.Where(probe => probe.Id != initial.Id).Select(Build)]
        };
    }
    public static string ProbeHeader(IUiStrings strings) => strings.GetString("HumanSandboxTrialProbeHeader");
    public static string ProbeName(IUiStrings strings, SandboxTrialProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        return strings.GetString(probe.Id switch
        {
            SandboxTrialProbeId.LinuxRelease => "HumanSandboxTrialProbeLinuxRelease",
            SandboxTrialProbeId.KernelAndArchitecture => "HumanSandboxTrialProbeKernelAndArchitecture",
            SandboxTrialProbeId.CurrentUser => "HumanSandboxTrialProbeCurrentUser",
            SandboxTrialProbeId.DiskSpace => "HumanSandboxTrialProbeDiskSpace",
            SandboxTrialProbeId.TopLevelFolders => "HumanSandboxTrialProbeTopLevelFolders",
            _ => throw new ArgumentOutOfRangeException(nameof(probe))
        });
    }
    // What the list shows for a probe: its name and the exact command that it runs.
    public static string ProbeChoice(IUiStrings strings, SandboxTrialProbe probe) =>
        Format(strings, "HumanSandboxTrialProbeChoice", ProbeName(strings, probe), probe.Command);
    internal static string Canceled(
        IUiStrings strings, bool createDispatched, bool createCommitted, bool executeDispatched)
    {
        var key = executeDispatched
            ? "HumanSandboxTrialCanceledAfterExecute" : createCommitted
                ? "HumanSandboxTrialCanceledBeforeExecute" : createDispatched
                    ? "HumanSandboxTrialCanceledDuringCreate"
                : "HumanSandboxTrialCanceledBeforeCreate";
        var status = strings.GetString(key);
        return createDispatched
            ? status + " " + strings.GetString("HumanSandboxTrialStorageRetained")
            : status;
    }
    internal static string WithRetainedStorage(IUiStrings strings, string key) =>
        strings.GetString(key) + " " + strings.GetString("HumanSandboxTrialStorageRetained");
    internal static string Unexpected(IUiStrings strings, Exception failure) =>
        WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(failure)) is { } known
            ? strings.GetString(known)
            : Format(strings, "HumanSandboxTrialUnexpected", failure.HResult);
    // Reasons are English evaluator text; only the base sentence is localized.
    internal static string CapabilityRefusal(IUiStrings strings, IReadOnlyList<string>? reasons)
    {
        var status = strings.GetString("HumanSandboxTrialCapabilityUnavailable");
        var kept = (reasons ?? [])
            .Where(reason => !string.IsNullOrWhiteSpace(reason))
            .Select(reason => reason.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return kept.Length == 0 ? status : status + " " + string.Join(" ", kept);
    }
    private static string Format(IUiStrings strings, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
}
