using System.Globalization;
using System.Text;
using PodWin.Core;
using PodWin.Core.Shells;

namespace PodWin.Presentation;

/// <summary>
/// Every sentence of Open shell that people read in PodWin: the reasons, the review, the result banners, the counts in the
/// confirmations, and the lines that the terminal window shows. They are all here, so that the owner can change what PodWin
/// says (or ask for a stricter rule when PodWin closes) in one place. No sentence names a cause that PodWin can't know,
/// and none carries a command, an input or an output.
/// </summary>
public static class OpenShellText
{
    private const int maxNameElements = 100;

    /// <summary>The name of a container for a sentence: no control characters, one line, and the short ID when it has no name.</summary>
    public static string DisplayName(string? name, string id)
    {
        var clean = Clean(name);
        return clean.Length > 0 ? clean : ContainersViewModel.ShortId(id);
    }

    /// <summary>
    /// Text that came from the runtime and goes into a sentence or the terminal: control, separator and format characters
    /// (for example one that flips the direction of text) become spaces, and a long text is cut at a character boundary.
    /// </summary>
    public static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        var builder = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
            builder.Append(IsSpacing(rune) ? " " : rune.ToString());
        var text = string.Join(' ', builder.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var info = new StringInfo(text);
        return info.LengthInTextElements > maxNameElements
            ? info.SubstringByTextElements(0, maxNameElements) + "…"
            : text;
    }

    private static bool IsSpacing(Rune rune) =>
        Rune.IsControl(rune) || Rune.GetUnicodeCategory(rune) is
            UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    // ---- Why the action is unavailable. These are short, because they sit in a menu.

    public static string Reason(IUiStrings strings, ShellUnavailableReason reason, string? capabilityDetail = null)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return reason switch
        {
            ShellUnavailableReason.None or ShellUnavailableReason.Hidden => "",
            ShellUnavailableReason.Identity => strings.GetString("ContainersActionUnavailableIdentity"),
            ShellUnavailableReason.NotPodWinSession => strings.GetString("ContainerShellReasonSession"),
            ShellUnavailableReason.Managed => strings.GetString("ContainerShellReasonManaged"),
            ShellUnavailableReason.NotRunning => strings.GetString("ContainerShellReasonNotRunning"),
            ShellUnavailableReason.WslcVersion => strings.GetString("ContainerShellReasonWslc"),
            ShellUnavailableReason.Capability => string.IsNullOrEmpty(capabilityDetail)
                ? strings.GetString("ContainerShellReasonHost")
                : string.Format(
                    CultureInfo.CurrentCulture, strings.GetString("ContainerShellReasonCapability"), capabilityDetail),
            ShellUnavailableReason.BrokerMissing => strings.GetString("ContainerShellReasonBrokerMissing"),
            ShellUnavailableReason.BrokerAliasOff => strings.GetString("ContainerShellReasonBrokerAlias"),
            ShellUnavailableReason.BrokerPath => strings.GetString("ContainerShellReasonBrokerPath"),
            ShellUnavailableReason.TerminalMissing => strings.GetString("ContainerShellReasonTerminalMissing"),
            ShellUnavailableReason.TerminalAliasOff => strings.GetString("ContainerShellReasonTerminalAlias"),
            _ => throw new ArgumentOutOfRangeException(nameof(reason))
        };
    }

    /// <summary>What a launcher prerequisite that is missing means for the action.</summary>
    public static ShellUnavailableReason FromPrerequisite(ShellLaunchReason reason) => reason switch
    {
        ShellLaunchReason.None => ShellUnavailableReason.None,
        ShellLaunchReason.BrokerNotPackaged => ShellUnavailableReason.BrokerMissing,
        ShellLaunchReason.BrokerAliasMissing => ShellUnavailableReason.BrokerAliasOff,
        ShellLaunchReason.BrokerPathUnsafe => ShellUnavailableReason.BrokerPath,
        ShellLaunchReason.TerminalMissing => ShellUnavailableReason.TerminalMissing,
        ShellLaunchReason.TerminalAliasOff => ShellUnavailableReason.TerminalAliasOff,
        _ => ShellUnavailableReason.Capability
    };

    // ---- The review

    public static string RunsAs(IUiStrings strings, string? user)
    {
        var clean = Clean(user);
        return clean.Length > 0 ? clean : strings.GetString("ContainerShellUserRoot");
    }

    /// <summary>
    /// The review without its shell choice, which the dialog puts between the fields and the explanation. The explanation
    /// says, in this order: what a shell can change, that closing the window doesn't stop the container, what closing PodWin
    /// first does, and that Windows Terminal may keep its own history.
    /// </summary>
    public static ConsentContent Review(
        IUiStrings strings, RuntimeSession session, string displayName, string containerId, string? user)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(session);
        return new(
            string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerShellReviewTitle"), displayName),
            [
                new(strings.GetString("ConsentFieldSession"), session.Name),
                new(strings.GetString("ContainersActionFieldContainer"), displayName),
                new(strings.GetString("ContainerShellFieldFullId"), containerId, Monospace: true),
                new(strings.GetString("ContainerShellFieldUser"), RunsAs(strings, user))
            ],
            string.Join(
                "\n\n",
                strings.GetString("ContainerShellReviewData"),
                strings.GetString("ContainerShellReviewKeepsRunning"),
                strings.GetString("ContainerShellReviewSession"),
                strings.GetString("ContainerShellReviewHistory")),
            strings.GetString("ContainerShellReviewConfirm"),
            strings.GetString("ShellDialogCancel"),
            ConsentTone.Caution);
    }

    // ---- What the terminal window shows. PodWin writes it, in the language of PodWin, because the broker has no resources.

    public static ShellBrokerTexts BrokerTexts(
        IUiStrings strings, string displayName, string sessionName, string shellPath)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return new(
            Banner: string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerShellBrokerBanner"), displayName, Clean(sessionName)),
            StartFailed: strings.GetString("ContainerShellBrokerStartFailed"),
            ShellNotFound: string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerShellBrokerShellNotFound"), Clean(shellPath)),
            EarlyExit: strings.GetString("ContainerShellBrokerEarlyExit"),
            PressEnter: strings.GetString("ContainerShellBrokerPressEnter"));
    }

    public static string DeclinedText(IUiStrings strings) => strings.GetString("ContainerShellBrokerDeclined");

    // ---- Results

    public static string OpeningStatus(IUiStrings strings) => strings.GetString("ContainerShellOpening");

    /// <summary>A shell that could not be opened before any launch started. Nothing was started in the container.</summary>
    public static OperationReport NotOpened(IUiStrings strings, string detailKey, OperationResult result = OperationResult.Failed) =>
        new(result, strings.GetString("ContainerShellResultNotOpened"), strings.GetString(detailKey), NothingChanged: true);

    public static OperationReport NotOpened(IUiStrings strings, ShellUnavailableReason reason) =>
        new(OperationResult.NeedsAttention, strings.GetString("ContainerShellResultNotOpened"), Reason(strings, reason),
            NothingChanged: true);

    /// <summary>
    /// A shell that could not be opened because PodWin could not read the container before the review. When WSLc refused the
    /// read because the organization turned off WSL containers, the result says so, as every other action does.
    /// </summary>
    public static OperationReport NotRead(IUiStrings strings, Exception? failure) =>
        failure is not null && PolicyRefusal.Report(strings, "ContainerShellResultNotOpened", failure) is { } refusal
            ? refusal
            : NotOpened(strings, "ContainerShellDetailNotRead");

    /// <summary>
    /// What PodWin can say about the end of a launch. It says only what PodWin saw: it can't tell that the shell is "in
    /// Windows Terminal", so an open shell is "opened for {name}". A shell that is still pending or running has no result
    /// yet, so this returns null for it.
    /// </summary>
    /// <param name="containerStopped">True only when PodWin read the container again and it was not running.</param>
    /// <param name="refusedByPolicy">
    /// True when WSLc refused a read that the launch rests on, the check just before the request or the read after a failed
    /// start, because the organization turned off WSL containers. PodWin then knows why no shell opened, and says so.
    /// </param>
    public static OperationReport? Report(
        IUiStrings strings, ShellLaunchResult result, string displayName, string shellPath, bool containerStopped = false,
        bool refusedByPolicy = false)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(result);
        string Text(string key) => strings.GetString(key);
        string Format(string key, string value) => string.Format(CultureInfo.CurrentCulture, Text(key), value);
        OperationReport NothingStarted(OperationResult kind, string detail) =>
            new(kind, Text("ContainerShellResultNotOpened"), detail, NothingChanged: true);

        if (refusedByPolicy && result.State is ShellLaunchState.Declined or ShellLaunchState.StartFailed)
            return NothingStarted(
                OperationResult.Failed, Text(WslcSdkFailureText.MessageKey(WslcSdkFailure.ContainersBlockedByPolicy)!));

        switch (result.State)
        {
            case ShellLaunchState.Opened:
                return new(OperationResult.Succeeded, Format("ContainerShellResultOpened", displayName), "", NothingChanged: true);
            case ShellLaunchState.Ended:
                return new(OperationResult.NotStarted, Format("ContainerShellResultEnded", displayName),
                    Text("ContainerShellResultEndedDetail"));
            case ShellLaunchState.ShellNotFound:
                return new(OperationResult.Failed, Text("ContainerShellResultNotStarted"),
                    Format("ContainerShellResultNotFoundDetail", Clean(shellPath)), NothingChanged: true);
            case ShellLaunchState.StartFailed:
                return new(OperationResult.Failed, Text("ContainerShellResultNotStarted"),
                    containerStopped
                        ? Text("ContainerShellResultStartFailedDetail") + " " + Text("ContainerShellResultStoppedDetail")
                        : Text("ContainerShellResultStartFailedDetail"),
                    NothingChanged: true);
            case ShellLaunchState.ConnectionLost or ShellLaunchState.Abandoned:
                return new(OperationResult.NeedsAttention, Format("ContainerShellResultLost", displayName),
                    Text("ContainerShellResultLostDetail"), NothingChanged: true);
            case ShellLaunchState.NoBroker:
                return NothingStarted(OperationResult.NeedsAttention, Text("ContainerShellDetailNoBroker"));
            case ShellLaunchState.TerminalNotStarted:
                return NothingStarted(OperationResult.Failed, Text("ContainerShellDetailTerminalNotStarted"));
            case ShellLaunchState.ElevationDiffers:
                return NothingStarted(OperationResult.NeedsAttention, Text("ContainerShellDetailElevation"));
            case ShellLaunchState.Refused:
                return NothingStarted(OperationResult.Failed, Text(
                    result.Reason is ShellLaunchReason.InvalidRequest or ShellLaunchReason.UnexpectedFailure
                        ? "ContainerShellDetailNotPrepared"
                        : "ContainerShellDetailRefused"));
            case ShellLaunchState.Declined:
                return NothingStarted(OperationResult.NeedsAttention, Text(
                    result.Reason == ShellLaunchReason.NotConfirmed
                        ? "ContainerShellDetailNotConfirmed"
                        : "ContainerShellDetailChanged"));
            case ShellLaunchState.Cancelled:
                return NothingStarted(OperationResult.NotStarted, Text("ContainerShellDetailCancelled"));
            case ShellLaunchState.Unavailable:
                return new(OperationResult.NeedsAttention, Text("ContainerShellResultNotOpened"),
                    result.Reason == ShellLaunchReason.PipeUnavailable
                        ? Text("ContainerShellDetailPipe")
                        : Reason(strings, FromPrerequisite(result.Reason)),
                    NothingChanged: true);
            default:
                return null;
        }
    }

    // ---- Counts in the confirmations. A shell that is still opening counts in every question. Where a sentence promises
    // ---- something that depends on the request having gone out (closing PodWin, disconnecting), it says "may", because PodWin
    // ---- can't know whether it already did.

    /// <summary>When PodWin closes. Open shells keep the session running until they end. A shell that is still opening may.</summary>
    public static string Exit(IUiStrings strings, ShellCounts counts)
    {
        ArgumentNullException.ThrowIfNull(strings);
        var sentences = new List<string>(2);
        if (counts.Open > 0)
            sentences.Add(CountText.Format(counts.Open, "ContainerShellExitOpenOne", "ContainerShellExitOpenMany", strings));
        if (counts.Opening > 0)
            sentences.Add(CountText.Format(counts.Opening, "ContainerShellExitOpeningOne", "ContainerShellExitOpeningMany", strings));
        return string.Join(" ", sentences);
    }

    /// <summary>When the PodWin session ends: every shell in it ends with it.</summary>
    public static string Terminate(IUiStrings strings, ShellCounts counts) =>
        Total(strings, counts, "ContainerShellTerminateOne", "ContainerShellTerminateMany");

    /// <summary>When a container stops, restarts or is deleted: the shells in it end.</summary>
    public static string Container(IUiStrings strings, ShellCounts counts) =>
        Total(strings, counts, "ContainerShellContainerOne", "ContainerShellContainerMany");

    /// <summary>
    /// When PodWin disconnects, or switches away, from the session that holds the shells. A shell that is open stays open
    /// and keeps the session running. A shell that is still opening may not open at all: the check just before its request
    /// sees the new connection and stops it, unless the request already went out.
    /// </summary>
    public static string Disconnect(IUiStrings strings, ShellCounts counts)
    {
        ArgumentNullException.ThrowIfNull(strings);
        var sentences = new List<string>(2);
        if (counts.Open > 0)
            sentences.Add(CountText.Format(counts.Open, "ContainerShellDisconnectOne", "ContainerShellDisconnectMany", strings));
        if (counts.Opening > 0)
            sentences.Add(CountText.Format(
                counts.Opening, "ContainerShellDisconnectOpeningOne", "ContainerShellDisconnectOpeningMany", strings));
        return string.Join(" ", sentences);
    }

    private static string Total(IUiStrings strings, ShellCounts counts, string oneKey, string manyKey)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return counts.IsNone ? "" : CountText.Format(counts.Total, oneKey, manyKey, strings);
    }

    /// <summary>The sentence that goes after an existing explanation, as its own paragraph. Empty when there is nothing to add.</summary>
    public static string Append(string explanation, string shellSentence) =>
        shellSentence.Length == 0 ? explanation : string.Concat(explanation, "\n\n", shellSentence);
}
