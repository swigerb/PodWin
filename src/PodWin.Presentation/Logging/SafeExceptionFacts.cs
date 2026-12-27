using System.Diagnostics;
using Serilog.Events;

namespace PodWin.Presentation.Logging;

/// <summary>
/// The parts of an exception that hold no runtime text: its type, its HRESULT and the names of the methods it went through.
/// <see cref="Exception.Message"/>, <see cref="Exception.Data"/> and file names are never read. This is the one place that
/// decides what an exception leaves in the log.
/// </summary>
internal static class SafeExceptionFacts
{
    internal const int MaxFrames = 40;
    internal const int MaxDepth = 5;

    internal static StructureValue From(Exception exception) => From(exception, 1);

    private static StructureValue From(Exception exception, int depth)
    {
        List<LogEventProperty> facts =
        [
            new("Type", new ScalarValue(TypeName(exception.GetType()))),
            new("HResult", new ScalarValue($"0x{exception.HResult:X8}")),
            new("Stack", new SequenceValue(Frames(exception).Select(frame => new ScalarValue(frame))))
        ];
        if (exception.InnerException is { } inner && depth < MaxDepth)
            facts.Add(new("Inner", From(inner, depth + 1)));
        return new StructureValue(facts);
    }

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
