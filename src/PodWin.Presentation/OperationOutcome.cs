using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>What an operation did. Reading the list again afterwards is a separate result.</summary>
public enum OperationResult { NotStarted, Succeeded, NeedsAttention, Canceled, Failed, Unknown }

/// <summary>Whether the list was read again after the operation.</summary>
public enum InventoryRefresh { NotRun, Succeeded, Failed }

public enum OutcomeSeverity { Informational, Success, Warning, Error }

/// <param name="Title">What happened, without a final period.</param>
/// <param name="Detail">Fixed text or a code. Never runtime output.</param>
/// <param name="NothingChanged">Set it only when the operation can't have changed anything in the session.</param>
public sealed record OperationReport(
    OperationResult Result, string Title, string Detail = "", bool NothingChanged = false)
{
    public bool MayHaveChanged => Result != OperationResult.NotStarted && !NothingChanged;

    /// <summary>The runtime reported a failure, so the target may be partly changed.</summary>
    public static OperationReport Failed(IUiStrings strings, string titleKey, string target) =>
        new(OperationResult.Failed, strings.GetString(titleKey),
            string.Format(CultureInfo.CurrentCulture, strings.GetString("OutcomeFailedMessage"), target));

    /// <summary>Nobody knows what the runtime did. The text asks for a check, never for a repeat.</summary>
    public static OperationReport Unknown(IUiStrings strings, string target) =>
        new(OperationResult.Unknown, strings.GetString("OutcomeUnknownTitle"),
            string.Format(CultureInfo.CurrentCulture, strings.GetString("OutcomeUnknownMessage"), target));
}

public sealed record OutcomePresentation(
    OutcomeSeverity Severity, string Title, string Message, bool OffersRefresh);

/// <summary>The one rule for every result: what the operation did, then whether the list was read again.</summary>
public static class OutcomeRule
{
    /// <param name="refreshedText">Replaces "Inventory refreshed." when the read has more to say.</param>
    /// <param name="reconnectTo">The operation's session, when it isn't connected and so can't be read.</param>
    public static OutcomePresentation Present(
        IUiStrings strings, OperationReport report, InventoryRefresh refresh,
        string? refreshedText = null, string? reconnectTo = null)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(report);
        if (!report.MayHaveChanged)
            return new(Severity(report.Result, InventoryRefresh.NotRun), report.Title, report.Detail, false);

        var succeededWithoutRefresh =
            report.Result == OperationResult.Succeeded && refresh == InventoryRefresh.Failed;
        var title = succeededWithoutRefresh
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("OutcomeRefreshFailedTitle"), report.Title)
            : report.Title;
        var nextStep = reconnectTo is null
            ? strings.GetString("OutcomeRefreshNeeded")
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("OutcomeReconnectNeeded"), reconnectTo);
        var refreshText = refresh switch
        {
            InventoryRefresh.Succeeded => refreshedText ?? strings.GetString("OutcomeRefreshed"),
            InventoryRefresh.Failed when !succeededWithoutRefresh =>
                strings.GetString("OutcomeRefreshFailed") + " " + nextStep,
            _ => nextStep
        };
        return new(Severity(report.Result, refresh), title, Join(report.Detail, refreshText),
            refresh != InventoryRefresh.Succeeded);
    }

    private static OutcomeSeverity Severity(OperationResult result, InventoryRefresh refresh) => (result, refresh) switch
    {
        (OperationResult.NotStarted, _) => OutcomeSeverity.Informational,
        (OperationResult.Succeeded, InventoryRefresh.Failed) => OutcomeSeverity.Warning,
        (OperationResult.Succeeded, _) => OutcomeSeverity.Success,
        (OperationResult.Failed, _) => OutcomeSeverity.Error,
        _ => OutcomeSeverity.Warning
    };

    // One result per line stays one result per line.
    private static string Join(string detail, string refresh) => detail.Length == 0
        ? refresh
        : detail + (detail.Contains(Environment.NewLine, StringComparison.Ordinal) ? Environment.NewLine : " ") + refresh;
}

/// <summary>
/// A page's result banner. A page runs one operation at a time, so it has one banner and the latest result owns it.
/// The result belongs to the session that the operation used, and only that session can be read again from here.
/// </summary>
public sealed partial class OutcomeBannerViewModel(IUiStrings strings, Func<DateTimeOffset>? utcNow = null) : ObservableObject
{
    private readonly Func<DateTimeOffset> now = utcNow ?? (() => DateTimeOffset.UtcNow);
    private OperationReport? report;
    private InventoryRefresh refresh;
    private string? refreshedText;
    private DateTimeOffset settledAt;
    private bool newerReadSeen;
    private RuntimeSession? connectedSession;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    [NotifyPropertyChangedFor(nameof(Severity))]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(Message))]
    [NotifyPropertyChangedFor(nameof(OffersRefresh))]
    [NotifyPropertyChangedFor(nameof(ReportsRead))]
    public partial OutcomePresentation? Current { get; private set; }

    /// <summary>True while the operation's own session is connected.</summary>
    [ObservableProperty]
    public partial bool CanReadSession { get; private set; }

    public bool IsOpen => Current is not null;
    public OutcomeSeverity Severity => Current?.Severity ?? OutcomeSeverity.Informational;
    public string Title => Current?.Title ?? "";
    public string Message => Current?.Message ?? "";
    public bool OffersRefresh => Current?.OffersRefresh == true;

    /// <summary>
    /// The open result says how the list read went, or that it needs a read. It then speaks for the page's read
    /// lines. A result of something that can't have changed anything says nothing about the list. A read that is newer
    /// than the one the result reported ends this until the next result: the result has said what it had to say, and that
    /// read is news for the page's lines, which confirm a pressed Refresh.
    /// </summary>
    public bool ReportsRead => Current is not null && report is { MayHaveChanged: true } && !newerReadSeen;
    public RuntimeSession? Session { get; private set; }

    /// <summary>
    /// The banner was already open and its result changed, so people who listen must hear it.
    /// Opening the banner is announced by the banner itself.
    /// </summary>
    public event EventHandler? OpenResultChanged;

    public void Show(
        OperationReport report, RuntimeSession? session,
        InventoryRefresh refresh = InventoryRefresh.NotRun, string? refreshedText = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        this.report = report;
        this.refresh = refresh;
        this.refreshedText = refreshedText;
        Session = session;
        settledAt = now();
        if (newerReadSeen)
        {
            newerReadSeen = false;
            OnPropertyChanged(nameof(ReportsRead));
        }
        Update(announce: true);
    }

    public void Dismiss()
    {
        report = null;
        refresh = InventoryRefresh.NotRun;
        refreshedText = null;
        Session = null;
        newerReadSeen = false;
        Update(announce: false);
    }

    /// <summary>
    /// A list read finished. Only a read of this result's own session that is newer than the operation proves anything
    /// about it. Once that is known, a success has nothing left to say, so the next read closes it. Other results stay
    /// until they are closed, and a newer read than the one they reported is news again: they no longer speak for the page's
    /// read lines (<see cref="ReportsRead"/>), so the page confirms a pressed Refresh. A read that was the result's own
    /// first proof is said by the result itself, and the lines stay silent for it.
    /// </summary>
    /// <param name="read">The session whose list was read. A read that doesn't say which one proves nothing.</param>
    /// <param name="observed">What the new list shows about the operation, when the list can tell.</param>
    /// <returns>
    /// True when this read was the result's own first proof, the list that a failed or missing read of the operation
    /// left open, so the result now says what the list shows. A page that brings a new row into view does it then.
    /// </returns>
    public bool NoteRefreshed(RuntimeSession? read, DateTimeOffset? capturedAt, OperationReport? observed = null)
    {
        if (read is null || read != Session || report is not { MayHaveChanged: true } ||
            capturedAt is not { } captured || captured <= settledAt)
            return false;
        settledAt = captured;
        if (refresh == InventoryRefresh.Succeeded)
        {
            if (Severity == OutcomeSeverity.Success)
            {
                Dismiss();
                return false;
            }
            newerReadSeen = true;
            OnPropertyChanged(nameof(ReportsRead));
            return false;
        }
        refresh = InventoryRefresh.Succeeded;
        report = observed ?? report;
        Update(announce: true);
        return true;
    }

    /// <summary>
    /// A list read failed. A read of another session says nothing about this result, and once a read has confirmed the
    /// result a later failure says nothing new about it.
    /// </summary>
    /// <param name="read">The session whose list was read. A read that doesn't say which one proves nothing.</param>
    public void NoteRefreshFailed(RuntimeSession? read)
    {
        if (read is null || read != Session || report is not { MayHaveChanged: true } || refresh == InventoryRefresh.Succeeded)
            return;
        refresh = InventoryRefresh.Failed;
        Update(announce: true);
    }

    /// <summary>
    /// Without its session, a result that still needs a read stays and names the session to connect to. Every other
    /// result closes, so nothing is shown against a session that it doesn't describe.
    /// </summary>
    public void SetConnectedSession(RuntimeSession? session)
    {
        connectedSession = session;
        if (report is null)
            return;
        if (session != Session && (session is not null || !OffersRefresh))
            Dismiss();
        else
            Update(announce: false);
    }

    private void Update(bool announce)
    {
        var wasOpen = IsOpen;
        CanReadSession = Session is not null && Session == connectedSession;
        Current = report is null
            ? null
            : OutcomeRule.Present(strings, report, refresh, refreshedText, CanReadSession ? null : Session?.Name);
        if (announce && wasOpen && IsOpen)
            OpenResultChanged?.Invoke(this, EventArgs.Empty);
    }
}
