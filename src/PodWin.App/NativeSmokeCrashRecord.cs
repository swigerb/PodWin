using System.Globalization;
using System.Text;

namespace PodWin.App;

// What the NativeSmoke build says about its own crash, so that a journey fails with the exception and not with whatever it
// finds next: the crash dialog keeps the process alive, and a harness that only watches for an exit waits for a symptom.
// The build runs fakes, so the record holds PodWin's own exception type, HRESULT, message and stack and nothing of a user.
// The harness names the file in PODWIN_SMOKE_CRASH_RECORD. A crash that nobody asked about writes no file.
internal static class NativeSmokeCrashRecord
{
    internal const string PathVariable = "PODWIN_SMOKE_CRASH_RECORD";
    internal const string Marker = "NativeSmokeCrash; ";
    private const int maximumFieldLength = 512;
    private const int maximumStackLength = 3000;
    private const int maximumInnerExceptions = 4;
    private static string? nativeMessage;

    // The text that WinUI reports with an unhandled exception. It often says more than the exception does.
    internal static void NoteNativeMessage(string? message) => Volatile.Write(ref nativeMessage, message);

    // Writes the record where the harness asked for it, and to the error output for a log. It never throws: it runs while
    // the process is crashing.
    internal static void Write(string operation, Exception? exception) =>
        Write(operation, exception, Environment.GetEnvironmentVariable(PathVariable));

    internal static void Write(string operation, Exception? exception, string? path, TextWriter? log = null)
    {
        try
        {
            var record = Format(operation, exception, Volatile.Read(ref nativeMessage));
            try { (log ?? Console.Error).WriteLine(record); }
            catch { }
            if (!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !Directory.Exists(path))
                File.WriteAllText(path, record + Environment.NewLine, new UTF8Encoding(false));
        }
        catch
        {
        }
    }

    internal static string Format(string operation, Exception? exception, string? nativeText)
    {
        var record = new StringBuilder(Marker);
        record.Append("Event=").Append(Clean(operation, 64));
        record.Append("; Type=").Append(exception is null ? "none" : TypeName(exception));
        record.Append("; HResult=0x").Append((exception?.HResult ?? 0).ToString("X8", CultureInfo.InvariantCulture));
        var inner = Inner(exception);
        if (inner.Length > 0)
            record.Append("; Inner=").Append(inner);
        record.Append("; Message=").Append(Clean(exception?.Message, maximumFieldLength));
        var native = Clean(nativeText, maximumFieldLength);
        if (native.Length > 0 && !string.Equals(native, Clean(exception?.Message, maximumFieldLength), StringComparison.Ordinal))
            record.Append("; Native=").Append(native);
        record.Append("; Stack=").Append(Frames(exception?.StackTrace));
        var origin = Innermost(exception);
        if (origin is not null && !ReferenceEquals(origin, exception) && !string.IsNullOrWhiteSpace(origin.StackTrace))
            record.Append("; InnerStack=").Append(Frames(origin.StackTrace));
        return record.ToString();
    }

    private static string TypeName(Exception exception) => exception.GetType().FullName ?? exception.GetType().Name;

    // The chain below the exception, outermost first: the type and HRESULT of each.
    private static string Inner(Exception? exception)
    {
        var parts = new List<string>();
        for (var current = exception?.InnerException; current is not null && parts.Count < maximumInnerExceptions;
             current = current.InnerException)
            parts.Add($"{TypeName(current)}/0x{current.HResult.ToString("X8", CultureInfo.InvariantCulture)}");
        return string.Join(">", parts);
    }

    private static Exception? Innermost(Exception? exception)
    {
        var current = exception;
        for (var depth = 0; current?.InnerException is { } next && depth < 16; depth++)
            current = next;
        return current;
    }

    // One line: the frames, trimmed and joined, cut at a length that keeps the record small.
    private static string Frames(string? stack)
    {
        if (string.IsNullOrWhiteSpace(stack))
            return "none";
        var frames = stack.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return Clean(string.Join(" | ", frames), maximumStackLength);
    }

    // No line breaks and no other control characters, and no more than a given length.
    private static string Clean(string? text, int maximumLength)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var length = Math.Min(text.Length, maximumLength);
        var characters = text.ToCharArray(0, length);
        for (var index = 0; index < characters.Length; index++)
        {
            if (char.IsControl(characters[index]))
                characters[index] = ' ';
        }
        return new string(characters).Trim();
    }
}
