namespace PodWin.Presentation;

/// <summary>What a result bar shows of a result: the parts that a person sees change.</summary>
public readonly record struct ShownOutcome(OutcomeSeverity Severity, string Title, string Message, bool OffersRefresh)
{
    /// <param name="result">The result that the bar is about to show.</param>
    /// <param name="showsTitle">False when the owner already shows the title, such as a dialog. A new title shows nothing then.</param>
    public static ShownOutcome Of(OutcomePresentation result, bool showsTitle)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new(result.Severity, showsTitle ? result.Title : "", result.Message, result.OffersRefresh);
    }
}

/// <summary>When a result bar brings its result into view.</summary>
public static class OutcomeReveal
{
    /// <summary>
    /// A result that opens is brought into view. So is an open result that turns into another one, however long ago it
    /// opened: whoever pressed <b>Refresh inventory</b> in it is looking for what that did, and the place that was right
    /// for the old result is not necessarily right for the new one. A change that shows nothing different is no new
    /// result, and moves nothing.
    /// </summary>
    /// <param name="shown">What the bar shows now, or null while it is closed.</param>
    /// <param name="next">What it is about to show.</param>
    public static bool IsNewResult(ShownOutcome? shown, ShownOutcome next) => shown is not { } current || current != next;
}
