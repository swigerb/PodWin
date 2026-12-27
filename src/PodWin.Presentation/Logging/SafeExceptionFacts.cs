using System.Diagnostics;
using System.Text.Json;
using PodWin.Core;
using Serilog.Events;

namespace PodWin.Presentation.Logging;

/// <summary>
/// What an exception leaves in the log: its type, its HRESULT, its message after <see cref="WslcErrorText"/> took the private
/// parts out, and the names of the methods it went through. <see cref="Exception.Data"/> is never read. This is the one place
/// that decides it.
/// </summary>
internal static class SafeExceptionFacts
{
    internal const int MaxFrames = 40;
    internal const int MaxDepth = 5;
    internal const int MaxInner = 5;
    private const int maxSearchDepth = 50;

    internal static StructureValue From(Exception exception) => From(exception, 1, CanHoldMessages(exception, 0));

    private static StructureValue From(Exception exception, int depth, bool withMessage)
    {
        List<LogEventProperty> facts =
        [
            new("Type", new ScalarValue(TypeName(exception.GetType()))),
            new("HResult", new ScalarValue($"0x{exception.HResult:X8}")),
            new("Stack", new SequenceValue(Frames(exception).Select(frame => new ScalarValue(frame))))
        ];
        // The message of an AggregateException only repeats the inner ones.
        if (withMessage && exception is not AggregateException && WslcErrorText.General.Clean(exception.Message) is { } message)
            facts.Add(new("Message", new ScalarValue(message)));
        if (depth < MaxDepth && exception is AggregateException { InnerExceptions: { Count: > 1 } several })
        {
            facts.Add(new("Count", new ScalarValue(several.Count)));
            facts.Add(new("Inner", new SequenceValue(several.Take(MaxInner).Select(item => From(item, depth + 1, withMessage)))));
        }
        else if (depth < MaxDepth && exception.InnerException is { } inner)
            facts.Add(new("Inner", From(inner, depth + 1, withMessage)));
        return new StructureValue(facts);
    }

    // These messages can repeat what must never be here: the output of a container, inspect data, or the environment values and
    // arguments of a Run. The words of WSLc come separately, from the code that knows the request. An exception around one of
    // these can repeat its message, so then the whole chain goes without.
    private static bool CanHoldMessages(Exception exception, int depth) =>
        exception is not (WslcCommandException or OrdinaryRunNativeException or JsonException or FormatException) &&
        (exception is AggregateException { InnerExceptions: var all }
            ? depth < maxSearchDepth && all.All(inner => CanHoldMessages(inner, depth + 1))
            : exception.InnerException is not { } cause || (depth < maxSearchDepth && CanHoldMessages(cause, depth + 1)));

    // The frames are read without file information, so no path of the PC that built PodWin or runs it is there to leak.
    private static IEnumerable<string> Frames(Exception exception) =>
        new StackTrace(exception, fNeedFileInfo: false).GetFrames()
            .Take(MaxFrames)
            .Select(frame => frame.GetMethod())
            .Select(method => method is null
                ? "?"
                : method.DeclaringType is { } type ? $"{TypeName(type)}.{method.Name}" : method.Name);

    private static string TypeName(Type type) =>
        (type.IsGenericType ? type.GetGenericTypeDefinition().FullName : type.FullName) ?? type.Name;
}
