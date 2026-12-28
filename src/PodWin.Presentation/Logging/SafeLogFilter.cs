using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using PodWin.Core;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace PodWin.Presentation.Logging;

/// <summary>The facts about this PodWin that every event carries. None of them identifies the PC or the person.</summary>
public sealed record PodWinLogHost(string Version, string Architecture, int WindowsBuild)
{
    /// <summary>The facts about the running process, with the version of the program that the type is from.</summary>
    public static PodWinLogHost Of(Type program)
    {
        ArgumentNullException.ThrowIfNull(program);
        var version = program.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return new(
            version?.Split('+')[0] ?? "unknown",
            RuntimeInformation.ProcessArchitecture.ToString(),
            Environment.OSVersion.Version.Build);
    }
}

/// <summary>
/// Stands in front of every sink and passes on a new event that is built only from safe parts: a sentence from
/// <see cref="LogTemplates"/>, numbers, on/off values and names of enum members that the sentence asks for, and
/// <see cref="SafeExceptionFacts"/>. Two texts come through: the message of an exception, and what WSLc said about a failure,
/// only in the field <see cref="WslcMessageField"/>. The caller has already cleaned the second one with what it knows about the
/// request. This filter cleans it once more, so a caller that forgets can't put a credential or a user name in the log. An
/// image reference and a container name come through only if they have the shape of one.
/// </summary>
internal sealed class SafeLogFilter(ILogEventSink target, PodWinLogHost host) : ILogEventSink
{
    internal const string WslcMessageField = "WslcMessage";
    internal const string ImageField = "Image";
    internal const string ContainerField = "Container";

    /// <summary>The number of the event in its PodWin process. With the time and the process, it names one line of the log.</summary>
    internal const string SequenceField = "Sequence";
    private const int maxNameLength = 255;
    private const string otherSource = "Other";
    private const int maxSourceLength = 200;
    private static readonly MessageTemplateParser parser = new();
    private static readonly MessageTemplate unlisted = parser.Parse(LogTemplates.Unlisted);
    private static readonly string[] sourcePrefixes = ["PodWin.", "Microsoft.", "System.", "ModelContextProtocol."];

    // ":l" writes the code without quotation marks.
    private static readonly FrozenDictionary<string, MessageTemplate> listed = LogTemplates.All.ToFrozenDictionary(
        template => template,
        template => parser.Parse(string.Join("{HResult:l}", template.Split("{HResult}"))),
        StringComparer.Ordinal);

    private readonly LogEventProperty[] hostFacts =
    [
        new("Version", new ScalarValue(host.Version)),
        new("Architecture", new ScalarValue(host.Architecture)),
        new("WindowsBuild", new ScalarValue(host.WindowsBuild)),
        new("ProcessId", new ScalarValue(Environment.ProcessId))
    ];

    private long sequence;

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        List<LogEventProperty> properties =
        [
            new(Constants.SourceContextPropertyName, new ScalarValue(SourceOf(logEvent))),
            .. hostFacts,
            new(SequenceField, new ScalarValue(Interlocked.Increment(ref sequence)))
        ];
        if (listed.TryGetValue(logEvent.MessageTemplate.Text, out var template))
        {
            foreach (var field in template.Tokens.OfType<PropertyToken>().Select(token => token.PropertyName))
                if (logEvent.Properties.TryGetValue(field, out var value) && SafeValue(field, value) is { } safe)
                    properties.Add(new(field, safe));
        }
        else
        {
            template = unlisted;
            properties.Add(new("EventNumber", new ScalarValue(EventNumberOf(logEvent))));
        }

        if (logEvent.Exception is { } exception)
            properties.Add(new("Exception", SafeExceptionFacts.From(exception)));

        // The exception object itself stops here: a sink would write its message.
        target.Emit(new LogEvent(logEvent.Timestamp.ToUniversalTime(), logEvent.Level, exception: null, template, properties));
    }

    private static ScalarValue? SafeValue(string field, LogEventPropertyValue value) => value is not ScalarValue scalar
        ? null
        : scalar.Value switch
        {
            int number when field == "HResult" => new ScalarValue(string.Create(CultureInfo.InvariantCulture, $"0x{number:X8}")),
            string text when field == WslcMessageField => new ScalarValue(WslcErrorText.General.Clean(text) ?? OperationLog.NoText),
            string name when field is ImageField or ContainerField => new ScalarValue(NameOrNothing(name)),
            Enum member when Enum.IsDefined(member.GetType(), member) => scalar,
            int or long or bool => scalar,
            _ => null
        };

    internal static string NameOrNothing(string name) =>
        name.Length is > 0 and <= maxNameLength &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or '/' or ':' or '@') &&
        name.Split("@sha256:").All(part => !part.Contains('@', StringComparison.Ordinal))
            ? name
            : OperationLog.NoText;

    // A category is a type name of code. Anything that doesn't look like one is not written.
    private static string SourceOf(LogEvent logEvent) =>
        logEvent.Properties.TryGetValue(Constants.SourceContextPropertyName, out var value) &&
        value is ScalarValue { Value: string source } &&
        source.Length <= maxSourceLength &&
        sourcePrefixes.Any(prefix => source.StartsWith(prefix, StringComparison.Ordinal)) &&
        source.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '+' or '`')
            ? source
            : otherSource;

    private static int EventNumberOf(LogEvent logEvent) =>
        logEvent.Properties.TryGetValue("EventId", out var value) && value is StructureValue structure &&
        structure.Properties.FirstOrDefault(property => property.Name == "Id")?.Value is ScalarValue { Value: int number }
            ? number
            : 0;
}
