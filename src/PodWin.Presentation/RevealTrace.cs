using System.Globalization;
using System.Text;

namespace PodWin.Presentation;

/// <summary>
/// What the reveals of one form did, so that a failure of the interface test can say why a message did not come into view: how
/// many reveals were asked for and began, what each look of the last one saw and asked for, and why it ended. The NativeSmoke
/// build publishes <see cref="ToString"/> on the viewer of the form. It holds numbers and the ids of elements and never a text
/// of the form, because a message or a field can hold a value that a person typed.
/// </summary>
public sealed class RevealTrace
{
    private readonly record struct Seen(double Offset, double? Requested, bool Refused);

    // The last moves of the focus that are kept.
    private const int moveLimit = 6;

    private readonly List<Seen> looks = [];
    private readonly Queue<string> moves = [];
    private int asked;
    private int began;
    private int missed;
    private string missedFocus = "";
    private string target = "";
    private RevealEnd ended;
    private string note = "";
    private double viewport;
    private double extent;
    private double? top;
    private double? bottom;

    /// <summary>Called after each change. Nothing is called, and nothing is made, in a build that does not publish.</summary>
    public Action? Changed { get; set; }

    /// <summary>A reveal was asked for.</summary>
    public void Ask()
    {
        asked++;
        Changed?.Invoke();
    }

    /// <summary>A reveal that was asked for found nothing to show.</summary>
    /// <param name="focus">The id of what had the focus then, or nothing.</param>
    public void Miss(string focus)
    {
        missed++;
        missedFocus = focus;
        Changed?.Invoke();
    }

    /// <summary>A reveal began for an element.</summary>
    /// <param name="element">The id of the message that it shows.</param>
    public void Begin(string element)
    {
        began++;
        target = element;
        looks.Clear();
        ended = RevealEnd.None;
        note = "";
        viewport = extent = double.NaN;
        top = bottom = null;
        Changed?.Invoke();
    }

    /// <summary>A look, with the scroll that it asked for.</summary>
    /// <param name="view">What the look saw.</param>
    /// <param name="requested">The offset that the look asked for, or null when the view was right.</param>
    /// <param name="refused">The viewer did not take the request.</param>
    public void Look(RevealView view, double? requested, bool refused)
    {
        if (looks.Count < RevealLooks.Limit)
            looks.Add(new(view.Offset, requested, refused));
        viewport = view.Viewport;
        extent = view.Extent;
        top = view.Top;
        bottom = view.Bottom;
        Changed?.Invoke();
    }

    /// <summary>The reveal that runs ended. Only the first end of a reveal counts.</summary>
    /// <param name="reason">Why it ended.</param>
    /// <param name="detail">What the reason adds, such as the id of what had the focus. Never a text of the form.</param>
    public void End(RevealEnd reason, string detail = "")
    {
        if (reason == RevealEnd.None || ended != RevealEnd.None || began == 0)
            return;
        ended = reason;
        note = detail;
        Changed?.Invoke();
    }

    /// <summary>
    /// The focus moved in the form. The last few moves are kept across reveals, because the move that explains a reveal can come
    /// before it begins or after it ended.
    /// </summary>
    /// <param name="from">The id of what had the focus.</param>
    /// <param name="to">The id of what takes it.</param>
    /// <param name="how">How it moved. Never a text of the form.</param>
    public void Move(string from, string to, string how)
    {
        if (moves.Count == moveLimit)
            moves.Dequeue();
        moves.Enqueue(string.Create(CultureInfo.InvariantCulture, $"{from}>{to}({how})@{began}.{looks.Count}"));
        Changed?.Invoke();
    }

    /// <summary>
    /// The reading on one line: <c>NativeSmokeReveal;Asked=3;Began=2;Target=ContainerRunWorkingDirectoryError;
    /// Looks=72>136,108>-;Ended=ForeignScroll;View=524/1420;Message=640..660</c>. A look is the offset that it saw, then
    /// what it asked for ("-" for nothing, and a trailing "!" when the viewer refused it). <c>;Moves=</c> follows when the focus
    /// moved. <c>Link>NetworkCreateGateway(Keyboard)@11.4</c> came after 4 looks of the reveal that was the 11th to begin.
    /// </summary>
    public override string ToString()
    {
        var text = new StringBuilder("NativeSmokeReveal;");
        text.Append(CultureInfo.InvariantCulture, $"Asked={asked};Began={began}");
        if (missed > 0)
            text.Append(CultureInfo.InvariantCulture, $";Missed={missed}(Focus={missedFocus})");
        if (began > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $";Target={target};Looks=");
            text.AppendJoin(',', looks.Select(Format));
            text.Append(";Ended=").Append(ended);
            if (note.Length > 0)
                text.Append('(').Append(note).Append(')');
            text.Append(CultureInfo.InvariantCulture, $";View={Number(viewport)}/{Number(extent)}");
            text.Append(";Message=").Append(top is { } start ? Number(start) : "?")
                .Append("..").Append(bottom is { } end ? Number(end) : "?");
        }

        if (moves.Count > 0)
            text.Append(";Moves=").AppendJoin(',', moves);
        return text.ToString();
    }

    private static string Format(Seen look) =>
        Number(look.Offset) + ">" + (look.Requested is { } asked ? Number(asked) : "-") + (look.Refused ? "!" : "");

    private static string Number(double value) =>
        double.IsFinite(value) ? value.ToString("0.#", CultureInfo.InvariantCulture) : "?";
}
